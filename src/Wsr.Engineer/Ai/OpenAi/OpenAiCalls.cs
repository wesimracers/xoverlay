using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>The way to api.openai.com for one kind of login: adds the key, and every failure comes back as an <see cref="AiException"/>.</summary>
internal sealed class OpenAiCalls(IWeb web, ICredentials keys, bool plan, TimeProvider clock)
{
    private const int MostTries = 3;
    /// <summary>After this the driver has given up on the question, or a backup has answered it.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(8);

    public string Provider { get; } = plan ? OpenAiModels.Plan : OpenAiModels.Key;

    /// <summary>A key with a line break or a letter from another script would only fail later, and confusingly.</summary>
    public async ValueTask<string> KeyAsync(CancellationToken stop)
    {
        var key = (await keys.GetAsync(Provider, stop).ConfigureAwait(false)).Trim();
        return key.Length > 0 && !key.AsSpan().ContainsAnyExceptInRange('!', '~') ? key : throw Failed(plan ? OpenAiErrors.SignInAgain : OpenAiErrors.NoKey);
    }

    public static WebHeader With(string key) => new("Authorization", $"Bearer {key}");

    /// <summary>Returns only good answers.</summary>
    public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
    {
        for (var renewed = false; ; renewed = true)
        {
            var key = await KeyAsync(stop).ConfigureAwait(false);
            WebAnswer answer;
            try
            {
                answer = await web.SendAsync(call with { Headers = [.. call.Headers, With(key)] }, stop).ConfigureAwait(false);
            }
            catch (WebFault fault)
            {
                throw Failed(OpenAiErrors.From(fault, plan));
            }
            if (answer.Good) return answer;
            using (answer)
            {
                if (answer.Status == 401 && plan && !renewed)
                {
                    // Only a new sign-in would help if this fails too, and nobody can do that during a race.
                    keys.Refused(Provider, key);
                    continue;
                }
                ReadOnlyMemory<byte> body = default;
                try
                {
                    body = await answer.ReadAllAsync(stop, most: 1 << 16).ConfigureAwait(false);
                }
                catch (WebFault)
                {
                    // The status alone has to do.
                }
                var error = OpenAiErrors.From(OpenAiErrors.Read(body), answer.Status, plan, OpenAiErrors.Wait(answer, clock.GetUtcNow()));
                throw Failed(answer.Header("x-should-retry") == "false" ? error with { Retryable = false } : error);
            }
        }
    }

    /// <summary>
    /// Waits before the next try, for as long as the caller still wants the answer. False when another try makes no sense:
    /// the fault will not go away by itself, or the wait would be longer than the driver's patience.
    /// </summary>
    public async ValueTask<bool> WaitAsync(AiError error, int tries, CancellationToken stop)
    {
        if (!error.Retryable || tries >= MostTries) return false;
        var wait = error.RetryAfter ?? TimeSpan.FromSeconds((error.Kind == AiErrorKind.Network ? 0.2 : 0.7) * tries * (1 + (Random.Shared.NextDouble() * 0.3)));
        if (wait > LongestWait) return false;
        await Task.Delay(wait, clock, stop).ConfigureAwait(false);
        return true;
    }

    /// <summary>Notes kind and code, never what was asked or answered.</summary>
    public static AiException Failed(AiError error)
    {
        Log.Warn($"OpenAI: {error.Kind}, {error.Code}");
        return new AiException(error);
    }
}
