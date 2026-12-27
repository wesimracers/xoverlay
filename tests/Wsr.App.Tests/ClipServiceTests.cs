using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Clips;
using Wsr.App.Native;
using Wsr.App.Sound;
using Wsr.Core.Clips;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>When the film of the last seconds runs, what a press does, and what happens when the recorder falls.</summary>
public sealed class ClipServiceTests : WithFolder
{
    private const string Screen = @"\\.\DISPLAY1";
    private readonly FakeTime _clock = new();
    private readonly AppSettings _settings = new() { Clip = { On = true } };
    private readonly List<Recorder> _started = [];
    private readonly List<string> _told = [], _opened = [];
    private readonly ClipService _service;
    private bool _session, _cannotStart;

    private sealed class Recorder(ClipOrder order, Action<string?> heard) : IClipHelper
    {
        public ClipOrder Order { get; } = order;
        public List<string> Asked { get; } = [];
        public bool IsGone { get; private set; }
        public void Say(string? line) => heard(line);
        public void Save(string path) => Asked.Add(path);
        public void Finish(TimeSpan patience) => Asked.Add($"finish in {patience.TotalSeconds} s");
        public (TimeSpan, float) Cost => (TimeSpan.FromSeconds(1), 150);
        public void Dispose() => IsGone = true;
    }

    public ClipServiceTests() => _service = new ClipService(new ClipSurroundings
    {
        HasSession = () => _session, Where = static () => "Road America", Videos = _folder, Screen = static _ => (Screen, 3440, 1440), Post = static work => work(), Tell = _told.Add, Open = _opened.Add, Changed = static () => { }, Clock = _clock,
        Start = (order, heard) =>
        {
            if (_cannotStart) throw new Win32Exception(5);
            _started.Add(new Recorder(order, heard));
            return _started[^1];
        },
    });

    private void Pass(double seconds)
    {
        _service.Apply(_settings.Copy());
        for (var i = 0; i < seconds; i++)
        {
            _service.Check();
            _clock.Advance(1);
        }
    }

    /// <summary>The part of the screen that he has chosen goes to the recorder, and what a film costs is counted for that part.</summary>
    [Fact]
    public void It_films_the_part_of_the_screen_that_he_has_chosen()
    {
        (_settings.Clip.Part, _session) = (FilmPart.Middle, true);
        Pass(2);
        Assert.Equal(new ClipArea(1146, 0, 1146, 1440), Assert.Single(_started).Order.Area);
        Assert.Equal(((1146, 1440), (3440, 1440)), (_service.Size, _service.Screen));
        // Another part is another film: the recorder begins anew.
        (_settings.Clip.Part, _settings.Clip.PartX, _settings.Clip.PartY) = (FilmPart.Own, 760, 360);
        Pass(40);
        Assert.Equal((2, true, new ClipArea(760, 360, 1920, 1080)), (_started.Count, _started[0].IsGone, _started[^1].Order.Area));
        Assert.Equal((1920, 1080), _service.Size);
    }

    /// <summary>He may send the log to somebody, and his name stands in the way to his videos.</summary>
    [Fact]
    public void Where_his_videos_lie_does_not_stand_in_the_log()
    {
        var log = new ConcurrentQueue<string>();
        void Read(string line)
        {
            if (line.Contains("clip:", StringComparison.Ordinal)) log.Enqueue(line);
        }
        Log.Written += Read;
        try
        {
            _session = true;
            Pass(2);
            foreach (var word in (string[])[ClipOrder.Ready, ClipOrder.Failed, "else", ClipOrder.Wrong]) _started[^1].Say($@"{word} Access to the path 'C:\Users\someone\Videos\clip.mp4' is denied.");
        }
        finally
        {
            Log.Written -= Read;
        }
        Assert.Equal(4, log.Count(static line => line.Contains("denied", StringComparison.Ordinal)));
        Assert.DoesNotContain(log, static line => line.Contains("someone", StringComparison.Ordinal));
    }

    [Fact]
    public void It_films_beside_a_session_and_a_press_saves_the_last_seconds()
    {
        Pass(10);
        Assert.Empty(_started);
        Assert.Equal((ClipPhase.Waiting, Health.Waiting), (_service.Now.Phase, _service.State.Health));
        _session = true;
        Pass(2);
        Assert.Equal(new ClipOrder(30, 30, ClipQuality.Normal, true, false, Screen), Assert.Single(_started).Order);
        // One that saves itself says nothing when there is no film.
        Assert.True(_service.Handle(new AppCommand(CommandKind.SaveClip, "incident")));
        Assert.Empty(_told);
        Assert.True(_service.Handle(new AppCommand(CommandKind.SaveClip)));
        Assert.Equal(["No film yet"], _told);
        _started[0].Say("ready NVENC on a card");
        Assert.Equal((ClipPhase.Filming, "Films the last 30 seconds"), (_service.Now.Phase, _service.State.Text));
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        // Whoever presses twice wants one film.
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        var path = Assert.Single(_started[0].Asked);
        Assert.Equal(Path.Combine(_folder, "wesimracers"), Path.GetDirectoryName(path));
        Assert.EndsWith(" Road America.mp4", path, StringComparison.Ordinal);
        Assert.True(_service.Now.IsSaving);
        _started[0].Say($"saved 30.4 {path}");
        Assert.Equal((path, false, "Clip saved"), (_service.Now.Last, _service.Now.IsSaving, _told[^1]));
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        Assert.Equal(2, _started[0].Asked.Count);
        _started[0].Say("failed The drive is full.");
        Assert.Contains("The drive is full.", _service.State.Text, StringComparison.Ordinal);
        Assert.Equal("The clip could not be saved", _told[^1]);

        // The next session comes in a moment, and the film goes on.
        _session = false;
        Pass(20);
        _session = true;
        Pass(5);
        Assert.False(_started[0].IsGone);
        _session = false;
        Pass(40);
        Assert.True(_started[0].IsGone);
        Assert.Single(_started);
        Assert.Equal(default, _service.Cost);
    }

    [Fact]
    public void What_he_changes_counts_at_once_and_off_is_off()
    {
        _session = true;
        Pass(2);
        _started[0].Say("ready it");
        (_settings.Clip.Seconds, _settings.Clip.Folder) = (60, Path.Combine(_folder, "own"));
        Pass(1);
        Assert.Equal((true, 2, 60), (_started[0].IsGone, _started.Count, _started[1].Order.Seconds));
        // Another folder needs no other film.
        _settings.Clip.Folder = Path.Combine(_folder, "other");
        Pass(1);
        Assert.Equal(2, _started.Count);
        _started[1].Say("ready it");
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        Assert.StartsWith(Path.Combine(_folder, "other"), _started[1].Asked[0], StringComparison.Ordinal);
        _settings.Clip.On = false;
        Pass(1);
        Assert.Equal((true, ClipPhase.Off, ""), (_started[1].IsGone, _service.Now.Phase, _service.State.Text));
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        Assert.Equal("The clip is switched off", _told[^1]);
        // The last words of one that is gone change nothing.
        _started[1].Say("wrong too late");
        Assert.Equal("", _service.Now.Text);
    }

    [Fact]
    public void A_recorder_that_falls_comes_back_but_not_for_ever_at_once()
    {
        _session = true;
        Pass(2);
        _started[0].Say(null);
        Pass(3);
        Assert.Single(_started);
        Pass(4);
        Assert.Equal(2, _started.Count);
        for (var i = 0; i < 600; i++)
        {
            if (!_started[^1].IsGone) _started[^1].Say("wrong This graphics card has no encoder for films.");
            Pass(1);
        }
        Assert.InRange(_started.Count, 5, 9);
        Assert.Equal((Health.Attention, "This graphics card has no encoder for films."), (_service.State.Health, _service.State.Text));
        // A new size of the screen is no failure.
        Pass(400);
        _started[^1].Say("ready it");
        Pass(100);
        var before = _started.Count;
        _started[^1].Say("again The screen has another size.");
        Pass(1);
        Assert.Equal((before + 1, ""), (_started.Count, _service.State.Health == Health.Attention ? _service.State.Text : ""));
        _started[^1].Say("ready it");
        _started[^1].Say("again The screen has another size.");
        Pass(2);
        Assert.Equal(before + 1, _started.Count);
    }

    /// <summary>A driver can hang for ever. And whoever closes the app right after a press still wants his film.</summary>
    [Fact]
    public void A_recorder_that_says_nothing_is_replaced_and_a_film_on_its_way_is_waited_for()
    {
        _session = true;
        Pass(29);
        Assert.False(Assert.Single(_started).IsGone);
        Pass(10);
        Assert.True(_started[0].IsGone);
        Assert.Contains("did not answer", _service.State.Text, StringComparison.Ordinal);
        Pass(10);
        _started[^1].Say("ready it");
        Assert.Equal("", _service.Now.Text);
        Pass(200);
        Assert.False(_started[^1].IsGone);
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        Pass(35);
        Assert.True(_started[1].IsGone);
        Assert.DoesNotContain("finish in 3 s", _started[1].Asked);
        Pass(20);
        _started[^1].Say("ready it");
        _service.Handle(new AppCommand(CommandKind.SaveClip));
        _service.Dispose();
        Assert.Equal(("finish in 3 s", true), (_started[^1].Asked[^1], _started[^1].IsGone));
    }

    [Fact]
    public void It_says_why_it_cannot_begin()
    {
        (_session, _cannotStart) = (true, true);
        Pass(2);
        Assert.Contains("could not be started", _service.Now.Text, StringComparison.Ordinal);
        _cannotStart = false;
        Pass(10);
        Assert.Single(_started);
        // A film of two minutes needs more than he gives.
        (_settings.Limits.MaxMemoryMb, _settings.Clip.Seconds, _settings.Clip.PerSecond) = (300, 120, 60);
        Pass(10);
        Assert.Single(_started);
        Assert.Contains("your limit on the page General is 300 MB", _service.Now.Text, StringComparison.Ordinal);
        Assert.Equal(ClipPhase.Stopped, _service.Now.Phase);
        _service.OpenFolder();
        Assert.Equal([Path.Combine(_folder, "wesimracers")], _opened);
        Assert.True(Directory.Exists(_opened[0]));
    }

    /// <summary>The real program as helper. On a PC without a graphics card it says so, with one it films: both within seconds, and it goes when we hang up.</summary>
    [Fact]
    public void The_real_recorder_answers_and_goes_with_us()
    {
        var program = Path.Combine(AppContext.BaseDirectory, "wesimracers.exe");
        Assert.True(File.Exists(program));
        var heard = new ConcurrentQueue<string>();
        using var answer = new ManualResetEventSlim();
        int id;
        using (var helper = new ClipProcess(new ClipOrder(5, 30, ClipQuality.Normal, true, false, ""), line =>
        {
            if (line is null) return;
            heard.Enqueue(line);
            if (line.StartsWith(ClipOrder.Ready, StringComparison.Ordinal) || line.StartsWith(ClipOrder.Wrong, StringComparison.Ordinal)) answer.Set();
        }, program))
        {
            id = helper.Id;
            Assert.True(answer.Wait(30_000), string.Join(" | ", heard));
            Assert.True(heard.First().Length > 10, heard.First());
        }
        Assert.True(SpinWait.SpinUntil(() => IsGone(id), 10_000));

        static bool IsGone(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                return process.HasExited;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }
    }

    /// <summary>The encoder for sound is a part of Windows: what it makes is a line of pieces without a gap, and says of itself that it is ordinary AAC in stereo.</summary>
    [Fact]
    public void Windows_makes_the_sound_small()
    {
        var pieces = new List<(int Length, long Time)>();
        // An edition of Windows without the parts for films has nothing to try.
        if (!NativeLibrary.TryLoad("mfplat.dll", out _)) return;
        Com.Check(Film32.MFStartup(0x20070, 1));
        using (var encoder = new SoundEncoder(70_000_000, (data, time, _) => pieces.Add((data.Length, time))))
        {
            Assert.Equal([0x11, 0x90], encoder.Setup.Take(2));
            var piece = new short[SoundEncoder.PerPiece * 2];
            for (var i = 0; i < 200; i++)
            {
                for (var at = 0; at < piece.Length; at++) piece[at] = (short)(8000 * Math.Sin(((i * SoundEncoder.PerPiece) + (at / 2)) * 440 * Math.Tau / SoundEncoder.Rate));
                encoder.Give(piece);
            }
        }
        Assert.InRange(pieces.Count, 195, 200);
        Assert.Equal(70_000_000, pieces[0].Time);
        Assert.All(pieces.Zip(pieces.Skip(1)), static pair => Assert.InRange(pair.Second.Time - pair.First.Time, 213_333, 213_334));
        // 160 kbit/s are 427 bytes for each.
        Assert.InRange(pieces.Skip(10).Average(static piece => piece.Length), 200, 500);
        Assert.NotEqual("", CoreAudio.Usual(ofSpeakers: true) + "asked without a fault");
    }
}
