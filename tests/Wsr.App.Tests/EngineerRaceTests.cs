using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Games;
using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.App.Sound;
using Wsr.Core.Demo;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Talk;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.App.Tests;

/// <summary>A whole race keeps a processor busy. It runs after the tests that wait for a real clock, or those would miss their moment.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WholeRace
{
    public const string Name = "race";
}

/// <summary>
/// The engineer on the real thread of the race, with the real voices of Windows and a speaker that leads nowhere. What he does
/// there is timed frame by frame. WSR_RACE_SECONDS=90 looks longer and prints more.
/// </summary>
[Collection(WholeRace.Name)]
public sealed class EngineerRaceTests(ITestOutputHelper output)
{
    private static readonly string[] Questions = ["fuel", "gap-ahead", "position", "last-lap", "tyres", "gap-behind", "weather", "pit", "damage"];

    [Fact]
    public void He_talks_and_the_race_goes_on_undisturbed()
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("WSR_RACE_SECONDS"), out var chosen) ? chosen : 4;
        var folder = Directory.CreateTempSubdirectory("wsr-engineer-").FullName;
        var said = new ConcurrentQueue<string>();
        void Read(string line)
        {
            if (line.Contains("engineer:", StringComparison.Ordinal) || line.Contains(" error ", StringComparison.Ordinal)) said.Enqueue(line.Trim());
        }

        var worker = new Worker();
        var overlays = new OverlayHost(AllOverlays.Create());
        var loop = new RaceLoop([new DemoReader(DemoScript.Busy)], NoKnowledge.Instance, worker, overlays);
        var race = new TimedRace(loop);
        var secrets = new SecretStore(folder);
        var settings = new AppSettings { Engineer = { WarningAccepted = EngineerPage.WarningVersion, TalkLevel = TalkLevel.Talkative } };
        var logins = new EngineerLogins(secrets, new ChatGptSignIn(new FakeWeb(), secrets, _ => { }));
        var engineer = new EngineerService(new EngineerSurroundings
        {
            Race = race, Screen = overlays.Context, Pits = new IRacingPitCommands(loop), Worker = worker, Folder = folder, Change = _ => { }, Send = _ => { },
            Lab = new SetupLab(NoKnowledge.Instance, NoCars.Instance, worker), Cars = NoCars.Instance, Manual = _ => "", Races = new RaceMemory(folder, worker), Drives = () => loop.Status.Driving,
        }, new NoSound(), new LocalVoice(() => new WinRtVoices(), () => new SapiVoices()), new FakeWeb(), logins, folder);
        Log.Written += Read;
        try
        {
            loop.Start();
            for (var watch = Stopwatch.StartNew(); !loop.Status.Driving || loop.Status.FramesPerSecond > 100; Thread.Sleep(100)) Assert.True(watch.Elapsed.TotalSeconds < 60, "the race does not begin");
            Thread.Sleep(1500);
            var without = Worst(loop, seconds);
            engineer.Apply(settings);
            var with = Worst(loop, seconds, second =>
            {
                engineer.Check();
                if (second % 4 == 0) engineer.Handle(new AppCommand(CommandKind.QuickAsk, Questions[second / 4 % Questions.Length]));
            });
            // On a busy PC the voice of Windows takes its time to wake up.
            for (var watch = Stopwatch.StartNew(); !said.Any(line => line.Contains("engineer: answer.", StringComparison.Ordinal)); Thread.Sleep(50)) Assert.True(watch.Elapsed.TotalSeconds < 40, "he never says a word");

            var frames = race.Frames.OrderBy(frame => frame.Microseconds).ToArray();
            var free = frames.Count(frame => frame.Bytes == 0);
            output.WriteLine($"worst step of the race thread per second, without him: {without}");
            output.WriteLine($"with him: {with}");
            output.WriteLine($"his part of a frame in microseconds: {frames.Length} frames, half of them below {Share(0.5):F1}, 99 % below {Share(0.99):F0}, 99.9 % below {Share(0.999):F0}, the longest {frames[^1].Microseconds:F0}");
            output.WriteLine($"{free * 100.0 / frames.Length:F1} % of his frames allocate nothing, on average {frames.Average(frame => frame.Bytes):F0} bytes");
            output.WriteLine($"questions on the race thread: {race.Questions.Count}, the longest {race.Questions.DefaultIfEmpty().Max():F0} microseconds");
            foreach (var line in said) output.WriteLine(line);

            Assert.DoesNotContain(said, line => line.Contains(" error ", StringComparison.Ordinal));
            // A frame of 120 pictures per second has 8,333 microseconds for everybody.
            Assert.True(Share(0.5) < 200, "he costs too much in every frame");

            double Share(double part) => frames[(int)(frames.Length * part)].Microseconds;
        }
        finally
        {
            Log.Written -= Read;
            engineer.Dispose();
            loop.Dispose();
            worker.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>"Gap ahead?", then the thread hangs, then "fuel?": the gap must not come as the answer to that.</summary>
    [Fact]
    public async Task A_question_that_was_given_up_is_not_answered_when_the_thread_of_the_race_comes_back()
    {
        using var worker = new Worker();
        using var loop = new RaceLoop([], NoKnowledge.Instance, worker, new OverlayHost(AllOverlays.Create()));
        loop.Start();
        using var hung = new ManualResetEventSlim();
        loop.Post(hung.Wait);
        IRaceAccess race = loop;
        using var stop = new CancellationTokenSource();
        var isAsked = false;
        var question = race.AskAsync(_ => isAsked = true, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => question);
        hung.Set();
        Assert.False(await race.AskAsync(_ => isAsked, CancellationToken.None));
    }

    /// <summary>The worst step of every second in milliseconds, the longest first.</summary>
    private static string Worst(RaceLoop loop, int seconds, Action<int>? everySecond = null)
    {
        var worst = new List<double>();
        for (var second = 0; second < seconds; second++)
        {
            everySecond?.Invoke(second);
            Thread.Sleep(1000);
            worst.Add(loop.Status.WorstStepMs);
        }
        worst.Sort((a, b) => b.CompareTo(a));
        return $"{string.Join(", ", worst.Take(5).Select(step => $"{step:F2}"))} ms, half of them below {worst[worst.Count / 2]:F2}";
    }

    /// <summary>The real loop with a stopwatch around everything the engineer does there.</summary>
    private sealed class TimedRace(RaceLoop loop) : IRaceAccess
    {
        private readonly IRaceAccess _loop = loop;

        public List<(double Microseconds, long Bytes)> Frames { get; } = new(100_000);
        public ConcurrentQueue<double> Questions { get; } = new();
        public double Clock => _loop.Clock;

        public void Follow(Action<RaceState>? everyFrame) => _loop.Follow(everyFrame is null ? null : race =>
        {
            var (start, before) = (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
            everyFrame(race);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Frames.Add((Stopwatch.GetElapsedTime(start).TotalMicroseconds, bytes));
        });

        public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop) => _loop.AskAsync(race =>
        {
            var start = Stopwatch.GetTimestamp();
            var answer = question(race);
            Questions.Enqueue(Stopwatch.GetElapsedTime(start).TotalMicroseconds);
            return answer;
        }, stop);
    }
}
