using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>Knowledge that goes through real JSON and stays in memory: what one evening learns, the next one finds.</summary>
internal sealed class Notebook : IKnowledge
{
    public readonly Dictionary<KnowledgeKey, byte[]> Pages = [];

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => Pages.TryGetValue(key, out var page) ? JsonSerializer.Deserialize(page, type) : null;

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => Pages[key] = JsonSerializer.SerializeToUtf8Bytes(document, type);
}

/// <summary>A stage with a tank and tyres in car 0, both used up by the metres it drives.</summary>
internal sealed class ResourcesStage
{
    public readonly LapsStage Stage;
    /// <summary>Litres, litres per lap, and what is used in one half of the lap more than in the other.</summary>
    public float Fuel, PerLap = 3, Capacity = 90, Uneven;
    /// <summary>Tread left on each wheel, tread lost per lap, and what the game shows of it.</summary>
    public readonly float[] Tread = [1, 1, 1, 1], Wear = [0.01f, 0.01f, 0.01f, 0.01f], Shown = [1, 1, 1, 1];
    public float Temp = 40, ShownTemp = 40;
    /// <summary>LMU and rFactor 2 show tyres all the time, iRacing only what the crew measures when the car has come to a stand.</summary>
    public bool Live, InTheCar = true;
    public PitService Wishes;
    public bool Service;
    /// <summary>Laps of the race, 0 = nobody knows.</summary>
    public int RaceLaps;
    private double _at;

    public ResourcesStage(float fuel, int cars = 1, Sim sim = Sim.IRacing, IKnowledge? knowledge = null, SessionKind kind = SessionKind.Race)
    {
        Fuel = fuel;
        Live = sim != Sim.IRacing;
        Stage = new LapsStage(cars, kind, sim, at: -0.3, knowledge: knowledge) { Step = 0.5, Cockpit = Fill, Known = KnownFacts.PitRequest };
        Stage.Info = Stage.Info with
        {
            PlayerCar = new PlayerCarInfo { Path = "car", TankLitres = Capacity, FuelKgPerLitre = 0.75f },
            // iRacing has a reference lap for every car, so that the length of a race is known before the first lap.
            Drivers = [.. Stage.Info.Drivers.Select(driver => driver! with { ReferenceLap = Live ? float.NaN : (float)Stage.Cars[0].LapTime })],
        };
        _at = Stage.Cars[0].Distance;
    }

    public RaceState Race => Stage.Race;
    public double Distance => Stage.Cars[0].Distance;

    /// <summary>Formation lap, then green: the car reaches the line some seconds later.</summary>
    public ResourcesStage Start()
    {
        Stage.Run(8);
        Stage.Phase = SessionPhase.Racing;
        return this;
    }

    public void RunTo(double distance) => Stage.RunTo(distance);

    /// <summary>In, box, out. The crew measures the tyres first, then changes those that were asked for and fills up.</summary>
    public void Stop(float litres = 0, PitService tyres = PitService.None, double seconds = 30)
    {
        var lap = Math.Floor(Distance);
        Stage.RunTo(lap + 0.94);
        var before = Fuel;
        Stage.Stop(0, 4, Measure);
        // LapsStage has let the car roll on: back into the box for the work itself.
        void Measure()
        {
            Tread.CopyTo(Shown, 0);
            ShownTemp = Temp;
            Wishes = tyres | (litres > 0 ? PitService.Fuel : PitService.None);
            Service = true;
            Stage.Run(1);
            Wishes = litres > 0 ? PitService.Fuel : PitService.None;
            for (var wheel = 0; wheel < 4; wheel++)
                if ((tyres & (PitService)(1 << wheel)) != 0) Tread[wheel] = 1;
            Stage.Run(seconds, () => Fuel = (float)Math.Min(before + litres, Fuel + (litres / seconds * Stage.Step)));
            Fuel = Math.Max(Fuel, before + litres - PerLap);
            Wishes = PitService.None;
            Stage.Run(1);
            Service = false;
        }
    }

    private void Fill(PlayerSample player)
    {
        var (from, to) = (_at, Distance);
        _at = to;
        if (to > from && to - from < 0.5)
        {
            Fuel = Math.Max(0, Fuel - (PerLap * (float)(Amount(to) - Amount(from))));
            for (var wheel = 0; wheel < 4; wheel++) Tread[wheel] -= Wear[wheel] * (float)(to - from);
        }
        if (Live) (Shown[0], Shown[1], Shown[2], Shown[3], ShownTemp) = (Tread[0], Tread[1], Tread[2], Tread[3], Temp);
        if (RaceLaps > 0) Stage.Frame.LapLimit = RaceLaps;
        player.Driving = InTheCar;
        // iRacing goes on showing what it has measured last.
        for (var zone = 0; zone < PlayerSample.Zones && (InTheCar || !Live); zone++) (player.TyreWear[zone], player.CarcassTemp[zone]) = (Shown[zone / 3] + (zone % 3 * 0.01f), ShownTemp + (zone % 3));
        if (InTheCar) (player.FuelLitres, player.FuelFraction, player.PitRequest, player.PitServiceActive) = (Fuel, Fuel / Capacity, Wishes, Service);
    }

    /// <summary>Laps' worth of fuel used up to a place.</summary>
    private double Amount(double distance) => distance + (Uneven * Math.Sin(distance * Math.Tau));
}
