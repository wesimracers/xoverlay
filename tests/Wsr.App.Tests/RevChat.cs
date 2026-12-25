using System.Runtime.InteropServices;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>Only for the check of this branch, never committed: everything that can happen around the chat, in any order, with the real windows.</summary>
[Collection(Alone.Name)]
public sealed partial class RevChat
{
    [LibraryImport("user32")] private static partial int IsWindowVisible(nint window);

    private static bool Sees(string title) => User32.FindWindow("wesimracers.overlay", "wesimracers " + title) is not 0 and var window && IsWindowVisible(window) != 0;

    [Fact]
    public void In_any_order()
    {
        for (var seed = 1; seed <= 12; seed++) Evening(seed);
    }

    private static void Evening(int seed)
    {
        var random = new Random(seed);
        var (chat, relative, heart) = (new ChatOverlay(), new RelativeOverlay(), new HeartOverlay());
        using var host = new OverlayHost([chat, relative, heart]);
        var race = new RaceState(NoKnowledge.Instance);
        host.Attach(race);
        host.Context.Chat = SampleRace.Chat;
        host.Context.Heart = new HeartRate(140, 0);
        var settings = new AppSettings();
        settings.Meet(Sim.IRacing);
        settings.Meet(Sim.LeMansUltimate);
        foreach (var overlay in (Overlay[])[chat, relative, heart])
        {
            settings.Switch(overlay.Spec, true);
            foreach (var sim in (Sim[])[Sim.IRacing, Sim.LeMansUltimate]) settings.Change(overlay.Spec, sim, now => now.ShowInGarage = true);
        }
        settings.Layouts.Add(new LayoutSettings { Name = "Night" });
        host.Apply(settings.Copy());
        var (game, simulators, frames) = (Sim.None, new Dictionary<Sim, RaceSimulator>(), new Dictionary<Sim, Frame>());
        var (film, filmFrame, filmRace) = ((RaceState?)null, new Frame(), new RaceSimulator(DemoScript.Dry));
        var (drives, hasCar, inStall, clock, story) = (true, true, false, 1.0, new List<string>());
        bool? byButton = null;
        var before = (Layout: "", On: true);
        for (var i = 0; i < 250; i++)
        {
            var what = random.Next(24);
            switch (what)
            {
                case 0 or 1 or 2: game = random.Next(2) == 0 ? Sim.IRacing : Sim.LeMansUltimate; story.Add($"{game} runs"); break;
                case 3 or 4: game = Sim.None; race.GoSilent(); story.Add("the game goes"); break;
                case 5: drives = !drives; story.Add($"drives {drives}"); break;
                case 6: hasCar = !hasCar; story.Add($"car {hasCar}"); break;
                case 7: inStall = !inStall; story.Add($"stall {inStall}"); break;
                case 8 or 9: host.Context.Chat = new ChatPanel([new ChatLine("Twitch", "", "lucy", $"hello {i}", false, false)], "", false, "", ""); story.Add("a message"); break;
                case 10: host.Context.Chat = ChatPanel.Empty; story.Add("signs out"); break;
                case 11: Set(now => now.On = !now.On, "switch of the overlay"); break;
                case 12: Set(now => now.ShowInGarage = !now.ShowInGarage, "garage"); break;
                case 13:
                    var on = settings.Overlay(chat.Spec, Layout(), Game()).On;
                    settings.Switch(chat.Spec, !on);
                    host.Apply(settings.Copy());
                    story.Add($"page Chat {!on}");
                    break;
                case 14: host.Toggle("chat"); byButton = !(byButton ?? OnBySettings()); story.Add($"button {byButton}"); break;
                case 15: host.Hidden = !host.Hidden; story.Add($"hidden {host.Hidden}"); break;
                case 16: settings.Look.HideInPitBox = !settings.Look.HideInPitBox; host.Apply(settings.Copy()); story.Add($"hide in the box {settings.Look.HideInPitBox}"); break;
                case 17 or 18: host.Edit(!host.Editing, ""); story.Add($"arranging {host.Editing}"); break;
                case 19:
                    settings.FixedLayout = settings.FixedLayout.Length == 0 ? "Night" : "";
                    host.Apply(settings.Copy());
                    byButton = null;
                    story.Add($"layout {settings.FixedLayout}");
                    break;
                case 20 or 21 when game == Sim.None:
                    film = film is null ? new RaceState(NoKnowledge.Instance) { IsPast = true } : null;
                    if (film is { } past) for (var n = 0; n < 6; n++) Play(past, filmRace, filmFrame, 0.2);
                    host.Follow(film ?? race, late: false, watched: -1);
                    story.Add($"film {film is not null}");
                    break;
            }
            if (game != Sim.None && film is not null) { film = null; host.Follow(race, late: false, watched: -1); }
            Go(3);
            var expected = On() && (host.Editing || (!host.Hidden && !ReferenceEquals(host.Context.Chat, ChatPanel.Empty) && !(settings.Look.HideInPitBox && race.Frame.Player.InPitStall)
                && (Now().ShowInGarage ? game != Sim.None || film is not null : game != Sim.None && drives && hasCar)));
            Assert.True(expected == Sees("Chat"), $"seed {seed}, step {i}: the chat should be {(expected ? "there" : "away")} after\n{string.Join('\n', story.TakeLast(14))}");
            if (game == Sim.None && film is null && !host.Editing) Assert.True(!Sees("Relative") && !Sees("Heart rate"), $"seed {seed}, step {i}: something else is still there after\n{string.Join('\n', story.TakeLast(14))}");
        }

        void Go(int steps)
        {
            for (var n = 0; n < steps; n++)
            {
                if (game != Sim.None)
                {
                    if (!simulators.TryGetValue(game, out var simulator)) simulators[game] = simulator = new RaceSimulator(DemoScript.Busy with { Sim = game, Field = [(DemoScript.Gt3, 6)], Player = 2, Incidents = [] });
                    if (!frames.TryGetValue(game, out var frame)) frames[game] = frame = new Frame();
                    var kind = race.Session.Kind;
                    Play(race, simulator, frame, 0.05);
                }
                host.Step(clock);
                clock += 0.05;
            }
        }

        void Play(RaceState into, RaceSimulator simulator, Frame frame, double step)
        {
            simulator.Step(step, frame);
            if (ReferenceEquals(into, race))
            {
                if (!drives) (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
                if (!hasCar) frame.PlayerIndex = -1;
                frame.Player.InPitStall = inStall;
            }
            else (frame.Player.Driving, frame.Player.InReplay) = (false, true);
            var session = _kind;
            into.Update(frame, simulator.Info);
            // Another session: what a button has done is over.
            if (ReferenceEquals(into, race) && race.Session.Kind != session) (_kind, byButton) = (race.Session.Kind, null);
        }

        LayoutSettings? Layout() => settings.Layouts.Find(known => known.Name == settings.FixedLayout);
        Sim Game() => host.Game;
        OverlaySettings Now() => settings.Overlay(chat.Spec, Layout(), Game());
        bool OnBySettings() => Now().On;
        bool On()
        {
            // The last word counts: when the settings say something else than before, they have it.
            var now = (Layout()?.Name ?? "", OnBySettings());
            if (now != before) (before, byButton) = (now, byButton is not null && now.Item1 == before.Layout && now.Item2 != before.On ? null : byButton);
            return byButton ?? OnBySettings();
        }

        void Set(Action<OverlaySettings> change, string name)
        {
            settings.Change(chat.Spec, Game(), change, Layout());
            host.Apply(settings.Copy());
            story.Add($"{name}: on {Now().On}, garage {Now().ShowInGarage}");
        }
    }

    [ThreadStatic] private static SessionKind _kind;

    /// <summary>The same with the real loop and in real time: how long does it take until the chat has gone and is back?</summary>
    [Fact]
    public void With_the_real_loop()
    {
        var (game, chat) = (new Pretended(), new ChatOverlay());
        var overlays = new OverlayHost([chat]);
        using var loop = new RaceLoop([game], NoKnowledge.Instance, new AtOnce(), overlays);
        overlays.Context.Chat = SampleRace.Chat;
        var settings = new AppSettings { Overlays = { [chat.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = true } } };
        loop.Post(() => overlays.Apply(settings.Copy()));
        loop.Start();
        var random = new Random(7);
        var (how, on, garage, story) = (Pretended.Gone, true, true, new List<string>());
        game.How = how;
        Thread.Sleep(600);
        Assert.False(Sees("Chat"));
        for (var i = 0; i < 26; i++)
        {
            switch (random.Next(8))
            {
                case 0 or 1: game.How = how = Pretended.Runs; break;
                case 2: game.How = how = Pretended.Silent; break;
                case 3: game.How = how = Pretended.Gone; break;
                case 4: on = !on; settings.Overlays[chat.Spec.Id].On = on; loop.Post(() => overlays.Apply(settings.Copy())); break;
                case 5: garage = !garage; settings.Overlays[chat.Spec.Id].ShowInGarage = garage; loop.Post(() => overlays.Apply(settings.Copy())); break;
                case 6: overlays.Context.Chat = new ChatPanel([new ChatLine("Twitch", "", "lucy", $"hello {i}", false, false)], "", false, "", ""); break;
                default: game.Drives = !game.Drives; break;
            }
            var expected = how == Pretended.Runs && on && (garage || game.Drives);
            story.Add($"{how}, on {on}, garage {garage}, drives {game.Drives}");
            var (began, tooLate) = (Environment.TickCount64, 5000);
            while (Sees("Chat") != expected && Environment.TickCount64 - began < tooLate) Thread.Sleep(10);
            story[^1] += $": {(expected ? "there" : "away")} after {Environment.TickCount64 - began} ms";
            Assert.True(Sees("Chat") == expected, string.Join('\n', story.TakeLast(8)));
            Thread.Sleep(250);
            Assert.True(Sees("Chat") == expected, "and then it has changed its mind\n" + string.Join('\n', story.TakeLast(8)));
        }
        Console.WriteLine(string.Join('\n', story));
        System.IO.File.WriteAllLines(Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.Combine(Path.GetTempPath(), "chat.txt"), story);
    }

    private sealed class AtOnce : Wsr.Core.Util.IWorker
    {
        public void Run(Action job) => job();
    }

    private sealed class Pretended : Wsr.Core.Games.IGameReader
    {
        public const string Runs = "runs", Silent = "silent", Gone = "gone";
        private readonly RaceSimulator _race = new(DemoScript.Busy with { Field = [(DemoScript.Gt3, 6)], Player = 2, Incidents = [] });
        private long _last = System.Diagnostics.Stopwatch.GetTimestamp();
        public volatile string How = Gone;
        public volatile bool Drives = true;
        public Sim Sim => Sim.IRacing;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public string? Problem => null;
        public RaceInfo Info => _race.Info;

        public Wsr.Core.Games.ReadResult Read(Frame frame)
        {
            if (How == Gone) return Wsr.Core.Games.ReadResult.NoGame;
            var passed = System.Diagnostics.Stopwatch.GetElapsedTime(_last).TotalSeconds;
            if (How == Silent || passed < 1 / 60.0) return Wsr.Core.Games.ReadResult.Nothing;
            _last = System.Diagnostics.Stopwatch.GetTimestamp();
            _race.Step(Math.Min(passed, 0.25), frame);
            if (!Drives) (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
            return Wsr.Core.Games.ReadResult.Fresh;
        }

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }
}
