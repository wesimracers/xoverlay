using System.Diagnostics;
using System.Text;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Lab;

/// <summary>
/// Plays what the switch "Debug" or tools/look-at-game.ps1 has written down beside a real game into our readers, as if the game ran here, and tells what they
/// make of it. For a new version of a game, and for a fault that shows only on the PC of a driver. Cars have numbers here, no names.
/// </summary>
internal static class LookReport
{
    public static int Run(string file, double every, string list)
    {
        using var game = new LookStage(file, new CarLibrary(Path.Combine(Path.GetTempPath(), "wsr-no-cars.json")));
        var (reader, folder) = (game.Reader, Directory.CreateTempSubdirectory("wsr-look-").FullName);
        var (frame, race, replay) = (new Frame(), new RaceState(NoKnowledge.Instance), new ReplayRace(new Recorder(folder, RunAtOnce.Instance), RunAtOnce.Instance, new Clock(() => game.Clock)));
        var (next, looks, fresh, problem) = (0.0, 0, 0, "");
        Console.WriteLine($"{game.Title}, {game.Block.Length / 1024} KB");
        while (game.Next())
        {
            looks++;
            if (list.Length > 0 && looks == 1) List(game.Block, list);
            if (reader.Read(frame) == ReadResult.Fresh)
            {
                fresh++;
                frame.Clock = game.Clock;
                race.Update(frame, reader.Info);
            }
            replay.Follow(reader.Replay, reader.Picture);
            if (reader.Problem is { } now && now != problem) Console.WriteLine($"{game.Clock - 100,6:F1} s  PROBLEM {problem = now}");
            if (game.Clock < next) continue;
            next = game.Clock + every;
            Tell(game.Clock - 100, replay.Race ?? race, replay.Race is not null ? replay.IsBehind ? "replay, on its way" : "replay" : "live");
        }
        Console.WriteLine($"{looks} looks, {fresh} with news, {game.Clock - 100:F0} s");
        Directory.Delete(folder, recursive: true);
        return 0;
    }

    private static void Tell(double at, RaceState race, string kind)
    {
        var (frame, player) = (race.Frame, race.Frame.Player);
        Console.WriteLine($"{at,6:F1} s  {kind}: {race.Info.Track.Name}, {race.Session.Name} {race.Session.Phase}, clock {frame.SessionTime:F1}, left {race.Session.TimeLeft:F0}, {frame.CarCount} cars, I am {race.Me} in {race.Info.PlayerCar.Name}, driving {player.Driving}");
        if (race.Me < 0) return;
        ref readonly var me = ref frame.Cars[race.Me];
        Console.WriteLine($"          lap {me.Lap} at {me.LapFraction:P1}, P{me.ClassPosition}, last {me.LastLap:F3}, best {me.BestLap:F3}, {player.Speed * 3.6:F0} km/h, gear {player.Gear}, {player.Rpm:F0} rpm, throttle {player.Throttle:P0}, brake {player.Brake:P0}, fuel {player.FuelLitres:F1} L"
            + $", air {frame.Weather.AirTemp:F0}, track {frame.Weather.TrackTemp:F0}, wet {frame.Weather.Wetness}");
        var near = race.Relative.Ahead.ToArray().Reverse().Select(row => $"+{row.Interval:F1} #{Number(row.Car)}").Append("ME").Concat(race.Relative.Behind.ToArray().Select(row => $"{row.Interval:F1} #{Number(row.Car)}"));
        Console.WriteLine($"          relative: {string.Join("  ", near)}");
        foreach (var table in race.Standings.Classes)
            Console.WriteLine($"          {table.Name}: {string.Join("  ", table.Rows.ToArray().Take(8).Select(row => $"{row.ClassPosition} #{Number(row.Car)} {(row.LapsDown > 0 ? $"L{row.LapsDown}" : $"{row.GapToLeader:F1}")}"))}");

        string Number(int car) => race.Info.Driver(car)?.CarNumber ?? "?";
    }

    /// <summary>The variables of iRacing with these words in their names, and what is in them.</summary>
    private static void List(byte[] block, string words)
    {
        var (count, start) = (BitConverter.ToInt32(block, 24), BitConverter.ToInt32(block, 28));
        for (var i = 0; i < count; i++)
        {
            var entry = block.AsSpan(start + (i * 144), 144);
            var name = Encoding.ASCII.GetString(entry.Slice(16, 32)).TrimEnd('\0');
            if (words == "all" || words.Split(',').Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))) Console.WriteLine($"  {name} x{BitConverter.ToInt32(entry[8..])}: {Encoding.ASCII.GetString(entry.Slice(48, 64)).TrimEnd('\0')}");
        }
    }

    private sealed class Clock(Func<double> seconds) : TimeProvider
    {
        public override long GetTimestamp() => (long)(seconds() * Stopwatch.Frequency);
    }
}
