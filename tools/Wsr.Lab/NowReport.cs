using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Demo;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>
/// Plays a race, invented or recorded, and prints everything the Now panel and the alerts would have shown, with the time and
/// how long it stayed: to read it as a driver and ask whether he would have wanted it. Prints no names.
/// </summary>
internal static class NowReport
{
    public static int Run(string[] sources, string scene, double until, int player)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var context = new OverlayContext(race);
        var (now, alerts) = (new Watched(new NowOverlay()), new Watched(new AlertsOverlay()));
        var (minutes, before, lost) = (0.0, double.NaN, StopLoss.Unknown);
        var script = OverlaySheet.Script(scene);
        if (player >= 0) script = script with { Player = player };
        foreach (var (frame, info) in sources is ["demo"] ? Demo(script, until) : sources.SelectMany(path => new OldRecording(path).Read()))
        {
            race.Update(frame, info);
            if (race.Now - before is > 0 and < 2 and var step && frame.Player.Driving) minutes += step / 60;
            before = race.Now;
            if (race.Epoch == 0 || !frame.Player.Driving)
            {
                now.End(race);
                alerts.End(race);
                continue;
            }
            now.Look(context, race.Moment.Topic.Kind.ToString());
            alerts.Look(context, "alert");
            if (race.Pits.Lost == lost) continue;
            lost = race.Pits.Lost;
            if (float.IsNaN(lost.Total)) continue;
            Console.WriteLine($"{TimeSpan.FromSeconds(race.Now):h\\:mm\\:ss}          this stop has cost {lost.Total:F1} s too much: "
                + $"{lost.Approach:F1} on the way in, {lost.Wait:F1} waiting, {lost.Exit:F1} on the way out");
        }
        now.End(race);
        alerts.End(race);
        Console.WriteLine($"{minutes:F0} minutes in the car");
        now.Print("panel", minutes);
        alerts.Print("alerts", minutes);
        foreach (var stop in race.Me < 0 ? [] : race.Pits[race.Me].Stops.ToArray())
            Console.WriteLine($"stop on lap {stop.Lap}: lane {stop.LaneSeconds:F1} s, standing {stop.StandSeconds:F1} s, waited {stop.WaitSeconds:F1} s");
        return 0;
    }

    private static IEnumerable<(Frame, RaceInfo)> Demo(DemoScript script, double until)
    {
        var simulator = new RaceSimulator(script);
        var frame = new Frame();
        while (simulator.Time < until && simulator.Phase < SessionPhase.CoolDown)
        {
            simulator.Step(1 / 10.0, frame);
            yield return (frame, simulator.Info);
        }
    }

    /// <summary>One overlay with what it has shown so far.</summary>
    private sealed class Watched(Overlay overlay)
    {
        private readonly Dictionary<string, (int Count, double Seconds)> _kinds = [];
        private readonly DirtyRegion _dirty = new();
        private DisplayList _now = new(), _before = new();
        private RaceInfo? _info;
        private OverlayStyle? _style;
        private string _kind = "", _text = "", _words = "";
        private double _since, _shortest = double.PositiveInfinity;
        private int _paints, _paintsWhileBraking;
        private bool _hasPedals;
        private long _pixels, _boxes;

        public void Look(OverlayContext context, string kind)
        {
            var race = context.Race;
            _hasPedals |= race.Frame.Player.Brake > 0;
            if (_style is null || !ReferenceEquals(_info, race.Info)) (_info, _style) = (race.Info, CockpitStage.Dress(overlay, race.Info));
            (_now, _before) = (_before, _now);
            var (width, height) = overlay.Measure(context, _style);
            _now.Begin(width, height, _style.Background);
            overlay.Compose(context, _style, _now);
            _dirty.Compare(_before, _now);
            if (!_dirty.IsEmpty)
            {
                _paints++;
                _paintsWhileBraking += race.Track.Load == 3 ? 1 : 0;
                _pixels += _dirty.Area;
                _boxes += _dirty.Count;
            }
            var text = CockpitStage.TextsOf(_now);
            // The numbers run down; what it began with is enough to judge it.
            var words = string.Concat(text.Where(letter => !char.IsDigit(letter) && letter is not '.' and not ' '));
            var story = kind == "alert" ? words : kind;
            if (story == _kind)
            {
                // A stop is told step by step.
                if (kind == nameof(NowKind.PitLane) && words != _words) _text += $"\n{"",26}{text}";
                _words = words;
                return;
            }
            _words = words;
            End(race);
            (_kind, _text, _since) = (story, $"{(race.Me < 0 ? 0 : race.Frame.PlayerCar.Lap),3}  {(kind == "alert" ? "ALERT " : "")}{text}", race.Now);
        }

        public void End(RaceState race)
        {
            if (_text.Length > 0 && _kind is not ("" or "None"))
            {
                var (seconds, name) = (race.Now - _since, _kind);
                Console.WriteLine($"{TimeSpan.FromSeconds(_since):h\\:mm\\:ss} {seconds,5:F1} s  lap {_text}");
                var (count, sum) = _kinds.GetValueOrDefault(name);
                _kinds[name] = (count + 1, sum + seconds);
                _shortest = Math.Min(_shortest, seconds);
            }
            (_kind, _text) = ("", "");
        }

        public void Print(string title, double minutes)
        {
            var (lit, paints) = (_kinds.Sum(kind => kind.Value.Seconds), Math.Max(1.0, _paints));
            Console.WriteLine($"{title}: lit {lit / minutes / 0.6:F0}% of the time, the shortest {_shortest:F1} s");
            var braking = _hasPedals ? $"{_paintsWhileBraking} of {_paints} while he braked" : "nobody knows how many while he braked: there are no pedals in it";
            Console.WriteLine($"  {_paints / minutes:F1} repaints a minute ({braking}), {_boxes / paints:F1} places and {_pixels / paints:F0} pixels each");
            foreach (var (kind, (count, seconds)) in _kinds.OrderByDescending(kind => kind.Value.Seconds))
                Console.WriteLine($"  {kind,-22} {count,4} times, {count / minutes * 60,5:F1} an hour, {seconds / count,5:F1} s each");
        }
    }
}
