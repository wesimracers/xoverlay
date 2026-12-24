using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>
/// A whole race in which much goes wrong, and everything he says in it. When this table changes, read it like a driver: is every line worth
/// hearing, right, short, at the right place and said once? "wsr-lab engineer scene=trouble" prints it with everything he kept to himself.
/// </summary>
public sealed class DirectorEveningTests
{
    private const string Heard =
        """
        nothing yet
        """;

    [Fact]
    public void Half_an_hour_with_traps_a_slippery_place_a_bad_stop_and_a_penalty()
    {
        var race = new DirectorRace(Planted.Trouble, knowledge: new TestShelf()) { Alone = false };
        race.Modules = Planted.Strategy;
        var (said, spoke, from) = (new StringBuilder(), false, "");
        race.Then = state =>
        {
            var speaks = race.Line.State == LineState.Speaking;
            if (speaks && !spoke) from = $"{state.Frame.PlayerCar.Lap,2} {PlaceOf(state),-10}";
            if (!speaks && spoke) said.AppendLine($"{from} {race.Line.Heard[^1].Text}");
            // Whatever can wait is not said into a braking zone.
            if (speaks && race.Line.Heard.Count >= 0 && state.Track.Load >= 3 && race.Director.Calls.All.LastOrDefault(remark => remark.Fate == Fate.Speaks) is { } now) Assert.True(IsUrgent(now.Call), $"{now.Call} on lap {now.Lap}");
            spoke = speaks;
        };
        race.Run(2350, 0.1);
        var table = said.ToString().ReplaceLineEndings("\n").TrimEnd();
        Assert.True(table == Heard.ReplaceLineEndings("\n"), "This is what he says now. Would you leave him on?\n" + table);
    }

    private static bool IsUrgent(string call) => Wsr.Engineer.Words.Phrases.Find(call).Urgency == 0;

    private static string PlaceOf(RaceState race) => race.Track.PlaceAt(race.Frame.PlayerCar.LapFraction) is var place && place.Kind == PlaceKind.Unknown ? "" : place.Kind == PlaceKind.Turn ? $"T{place.Turn}" : $"after T{place.Turn}";
}
