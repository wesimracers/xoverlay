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
        """
         4 after T9   Many make mistakes in turn eleven today.
         7 after T1   Stop any time from lap eight to lap twelve.
         7 after T4   One point five off.
         7 after T11  Next car ahead, four seconds.
         8 after T3   Thirty-four two, four tenths better.
         9 after T1   Car ahead, four point one.
         9 after T6   Push. The car behind is a threat.
        10 after T9   Car behind drops back, two point one.
        11 after T1   Thirty-three litres and slicks. Press confirm.
        11 after T4   Car ahead, four point two.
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
        14 after T4   Car ahead, two point two.
        15 after T1   You're P eleven now, one place up.
        15 after T6   Low grip from the straight after turn six.
        16 after T1   Car behind is back out, a tenth.
        16 after T11  Car behind, one point nine.
<<<<<<< HEAD
        18 after T3   One point five off.
=======
        18 after T3   One point five off your best.
>>>>>>> b/eng-talk
        18 after T11  Next car behind, four seconds.
        19 after T1   We have a penalty: black flag.
        19 after T6   Turn seven, more speed in the middle.
        20 after T1   One point four ahead, you're closing.
        20 after T6   Black flag. Box this lap.
        21 after T1   Penalty served. Back to your pace.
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
