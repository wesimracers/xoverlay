using System.Text;
using Wsr.Core.Race;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>
/// A whole race in which much goes wrong, and everything he says in it. When this table changes, read it like a driver: is every line worth
/// hearing, right, short, at the right place and said once? "wsr-lab engineer scene=trouble" prints it with everything he kept to himself.
/// </summary>
public sealed class DirectorEveningTests
{
    private const string Table =
         // 9 after T1   Car ahead, four point one.  // 261231-193552 CLA
         // removed  261231-193552 CLA
         // 9 after T6   Push. The car behind is a threat.  // 261231-193552 CLA
        // 10 after T1   One point two behind, you pull away.  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // 11 after T1   Car ahead two point eight, you're closing.  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // 11 after T4   Thirty-three litres and slicks. Press confirm.  // 261231-193552 CLA
        // 11 after T6   Your best, thirty-four flat.  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // 18 after T3   Next car behind, four seconds.  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // 20 after T1   Next one ahead, one point four.  // 261231-193552 CLA
        // removed  261231-193552 CLA
        """
         2 after T3   P four now, three places up.
         3 after T4   P five. One place down.
         4 after T6   That's P seven now, down two places.
         4 after T9   Many make mistakes in turn eleven today.
         6 after T6   P eight. One place down.
         7 after T1   Stop any time from lap eight to lap twelve.
         8 after T3   Your best, thirty-four two.
         8 after T6   P seven. One place up.
         9 after T1   Push. The car behind is a threat.
        10 after T1   Three tenths off, thirty-four five.
        11 after T1   Thirty-three litres and slicks. Press confirm.
        12 after T3   Fuel for this lap only. Box.
        12 after T9   Fuel for this lap only. Box.
        12 after T11  Three.
        12 after T11  Two.
        12 after T11  One.
        12 after T11  Eleven laps to go, sixteen minutes on the clock.
        12 after T11  Go, go, go.
        13 after T1   Out in P fourteen.
        13 after T6   You lost eight seconds waiting at the box.
        14 after T1   Car behind is back out, four point eight.
        15 after T1   That's P eleven, up three places.
        15 after T6   Low grip from the straight after turn six.
        16 after T1   Car behind is back out, a tenth.
        19 after T1   We have a penalty: black flag.
        20 after T6   Black flag. Box this lap.
        21 after T1   Penalty served. Back to your pace.
        22 after T3   That's P twelve now.
        23 after T1   Last lap. Bring it home.
        24 after T11  That's the flag. We finish P twelve.
        24 after T1   Fifty seconds behind the winner. Pace cost you the most, thirty-nine seconds.
        """;

    [Fact]
    public void Half_an_hour_with_traps_a_slippery_place_a_bad_stop_and_a_penalty()
    {
        var race = new DirectorRace(Planted.Trouble, settings => settings.Engineer.SilentKinds.Clear(), new KeptKnowledge()) { Alone = false };
        race.Modules = Planted.Strategy;
        var (said, spoke, from) = (new StringBuilder(), false, "");
        race.Then = state =>
        {
            var speaks = race.Line.State == LineState.Speaking;
            if (speaks && !spoke) from = $"{state.Frame.PlayerCar.Lap,2} {PlaceOf(state),-10}";
            if (!speaks && spoke) said.AppendLine($"{from} {race.Line.Heard[^1].Text}");
            // Whatever can wait is not said into a braking zone. After the flag there is none.
            if (speaks && state.Track.Load >= 3 && !state.Finish.Finished && race.Director.Calls.All.LastOrDefault(remark => remark.Fate == Fate.Speaks) is { } now) Assert.True(Phrases.Find(now.Call).Urgency == 0, $"{now.Call} on lap {now.Lap}");
            spoke = speaks;
        };
        race.Run(2480, 0.1);
        var table = said.ToString().ReplaceLineEndings("\n").TrimEnd();
        Assert.True(table == Table.ReplaceLineEndings("\n"), "This is what he says now. Would you leave him on?\n" + table);
    }

    private static string PlaceOf(RaceState race) => race.Track.PlaceAt(race.Frame.PlayerCar.LapFraction) is var place && place.Kind == PlaceKind.Unknown ? "" : place.Kind == PlaceKind.Turn ? $"T{place.Turn}" : $"after T{place.Turn}";
}
