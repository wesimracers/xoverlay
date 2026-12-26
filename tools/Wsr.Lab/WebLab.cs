using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Web;

namespace Wsr.Lab;

/// <summary>Plays an invented race in real time and serves the pages of the app, so that a browser can look at them. A word typed in changes what happens.</summary>
internal static class WebLab
{
    private const string Code = "lab";
    private static readonly ConcurrentQueue<Action> Posts = new();

    private static double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public static int Run(int port, DemoScript script, string word)
    {
        var frame = new Frame();
        var simulator = new RaceSimulator(script);
        var race = new RaceState(NoKnowledge.Instance);
        simulator.RunUntil(900, 1 / 20.0, frame, moment => race.Update(moment, simulator.Info));
        var context = new OverlayContext(race) { Heart = new HeartRate(142, race.Now) };
        var pages = new WebPages(Overlays, context, Posts.Enqueue, () => Clock, () => word != "close");
        pages.Apply(new StreamSettings { GarageCover = true, Page = Everything(), Phone = Everything() }, new LookSettings());
        using var here = new LocalServer(IPAddress.Loopback, port, pages.AnswerHere);
        Console.WriteLine($"http://127.0.0.1:{port}/garage-cover");
        foreach (var overlay in Overlays()) Console.WriteLine($"http://127.0.0.1:{port}/overlay/{overlay.Spec.Id}");
        var address = (HomeNetwork.Address() ?? IPAddress.Parse("127.0.0.2")).ToString();
        using var home = new LocalServer(IPAddress.Parse(address), port, request => pages.AnswerHome(request, address, Code, Code));
        Console.WriteLine($"http://{address}:{port}/wall/{Code}");
        Console.WriteLine($"http://{address}:{port}/door/{Code}");
        Console.WriteLine("drive, garage, stand (the race stands still), freeze (the game says nothing), close (no game), test (cover for 10 s), example, quit");
        Task.Run(() =>
        {
            while (Console.ReadLine() is { } line) Posts.Enqueue(() => word = line.Trim());
        });
        for (var last = Clock; word != "quit"; Thread.Sleep(8))
        {
            while (Posts.TryDequeue(out var post)) post();
            if (word is "test" or "example")
            {
                if (word == "test") pages.TestCover();
                else pages.ShowExample();
                word = "close";
            }
            var passed = Clock - last;
            if (passed < 1 / 60.0) continue;
            last += passed;
            if (word is "freeze" or "close")
            {
                if (Clock - race.Now > 2 || word == "close") race.GoSilent();
                continue;
            }
            if (word != "stand") simulator.Step(Math.Min(passed, 0.25), frame);
            frame.Player.GarageScreenVisible = word == "garage";
            frame.Player.Driving = word != "garage";
            frame.Clock = Clock;
            race.Update(frame, simulator.Info);
            pages.Step();
        }
        return 0;
    }

    private static IReadOnlyList<Overlay> Overlays() => [.. AllOverlays.Create(), new TestCard()];

    private static OutputSettings Everything() => new() { On = true, Overlays = Overlays().ToDictionary(overlay => overlay.Spec.Id, _ => new OverlaySettings { On = true }) };
}
