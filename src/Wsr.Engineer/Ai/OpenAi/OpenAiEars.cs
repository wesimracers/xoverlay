using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// Understands what the driver said while the button was down. The sound is kept until the button is up and then sent in
/// one piece: that is the most exact way at OpenAI, and a lost connection costs nothing but a second try.
/// </summary>
public sealed class OpenAiEars(IWeb web, ICredentials keys, ISpending spending, TimeProvider? clock = null) : ISpeechToText
{
    private const int Rate = 16_000, MostWords = 100;
    private readonly OpenAiCalls _calls = new(web, keys, plan: false, clock ?? TimeProvider.System);

    public string Provider => _calls.Provider;
    public int SampleRate => Rate;

    public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) =>
        spending.MaySpend ? Task.FromResult<ISpeechToTextSession>(new Session(this, model.Length > 0 ? model : OpenAiModels.Ears, language, words)) : throw OpenAiCalls.Failed(OpenAiErrors.OwnLimit);

    private async Task<string> UnderstandAsync(ReadOnlyMemory<byte> form, string contentType, string model, double seconds, CancellationToken stop)
    {
        for (var tries = 1; ; tries++)
        {
            WebAnswer? answer = null;
            try
            {
                var call = new WebCall("POST", "https://api.openai.com/v1/audio/transcriptions") { Body = form, ContentType = contentType, Patience = TimeSpan.FromSeconds(15) };
                answer = await _calls.SendAsync(call, stop).ConfigureAwait(false);
                using var text = JsonDocument.Parse(await answer.ReadAllAsync(stop).ConfigureAwait(false));
                return text.RootElement.Text("text").Trim();
            }
            catch (Exception error) when (error is AiException or WebFault or JsonException)
            {
                var fault = error is AiException known ? known.Error : OpenAiErrors.CutOff;
                if (!await _calls.WaitAsync(fault, tries, stop).ConfigureAwait(false)) throw new AiException(fault);
            }
            finally
            {
                answer?.Dispose();
                if (answer is not null || stop.IsCancellationRequested) spending.Add(OpenAiModels.Priced(new AiUsage(Provider, model, Seconds: seconds)));
            }
        }
    }

    private sealed class Session(OpenAiEars ears, string model, string language, IReadOnlyList<string> words) : ISpeechToTextSession
    {
        /// <summary>A button that is stuck must not fill the memory: five minutes, half of what OpenAI takes at once.</summary>
        private const int MostBytes = Rate * 2 * 300;
        private readonly ConcurrentQueue<byte[]> _sound = [];
        private int _bytes;

        public void Send(ReadOnlySpan<byte> pcm)
        {
            if (_bytes + pcm.Length > MostBytes) return;
            _bytes += pcm.Length;
            _sound.Enqueue(pcm.ToArray());
        }

        /// <summary>Empty when nothing was said.</summary>
        public Task<string> FinishAsync(CancellationToken stop)
        {
            var sound = _sound.ToArray();
            var bytes = sound.Sum(piece => piece.Length);
            var seconds = bytes / (double)(Rate * 2);
            if (seconds < 0.1) return Task.FromResult("");
            var border = $"wsr-{Guid.NewGuid():N}";
            return ears.UnderstandAsync(Form(border, sound, bytes), $"multipart/form-data; boundary={border}", model, seconds, stop);
        }

        private ReadOnlyMemory<byte> Form(string border, byte[][] sound, int bytes)
        {
            var form = new ArrayBufferWriter<byte>(bytes + 2048);
            Field("model", model);
            Field("languages[]", language.Split('-')[0]);
            // OpenAI refuses the whole call because of one word with a sign like this.
            foreach (var word in words.Select(word => word.Trim()).Where(word => word.Length is > 0 and <= 60 && word.AsSpan().IndexOfAny("<>\r\n") < 0).Take(MostWords)) Field("keywords[]", word);
            Write($"--{border}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"question.wav\"\r\nContent-Type: audio/wav\r\n\r\n");
            WriteWaveHead(form.GetSpan(44), bytes);
            form.Advance(44);
            foreach (var piece in sound) form.Write(piece);
            Write($"\r\n--{border}--\r\n");
            return form.WrittenMemory;

            void Field(string name, string value) => Write($"--{border}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n");
            void Write(string text) => form.Write(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>16 bit, one channel.</summary>
        private static void WriteWaveHead(Span<byte> head, int bytes)
        {
            "RIFF"u8.CopyTo(head);
            BinaryPrimitives.WriteInt32LittleEndian(head[4..], 36 + bytes);
            "WAVEfmt "u8.CopyTo(head[8..]);
            BinaryPrimitives.WriteInt32LittleEndian(head[16..], 16);
            BinaryPrimitives.WriteInt16LittleEndian(head[20..], 1);
            BinaryPrimitives.WriteInt16LittleEndian(head[22..], 1);
            BinaryPrimitives.WriteInt32LittleEndian(head[24..], Rate);
            BinaryPrimitives.WriteInt32LittleEndian(head[28..], Rate * 2);
            BinaryPrimitives.WriteInt16LittleEndian(head[32..], 2);
            BinaryPrimitives.WriteInt16LittleEndian(head[34..], 16);
            "data"u8.CopyTo(head[36..]);
            BinaryPrimitives.WriteInt32LittleEndian(head[40..], bytes);
        }

        public ValueTask DisposeAsync() => default;
    }
}
