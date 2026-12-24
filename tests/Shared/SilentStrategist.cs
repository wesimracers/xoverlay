using System.Reflection;
using Wsr.Core.Race;

namespace Wsr.Tests;

/// <summary>The strategist sleeps: in his place a test says what he says, and nothing changes behind its back.</summary>
internal static class SilentStrategist
{
    public static RaceState WithoutStrategist(this RaceState race)
    {
        var modules = (RaceModule[])typeof(RaceState).GetField("_modules", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(race)!;
        var place = Array.IndexOf(modules, race.Strategy);
        if (place >= 0) modules[place] = new Asleep(race);
        return race;
    }

    private sealed class Asleep(RaceState race) : RaceModule(race)
    {
        public override void Reset()
        {
        }

        public override void Update()
        {
        }
    }
}
