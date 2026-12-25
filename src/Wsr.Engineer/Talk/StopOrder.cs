using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>What the driver has to know about the fuel before he says yes.</summary>
internal enum FuelLimit : byte
{
    None,
    /// <summary>More than the tank holds: it is filled up instead.</summary>
    Tank,
    /// <summary>Clearly more than it takes to the end, and clearly less although no other stop is planned.</summary>
    TooMuch, TooLittle,
    /// <summary>To the end not even a full tank is enough. Or nothing at all is needed.</summary>
    TooFar, NoNeed,
}

/// <summary>
/// What the driver orders for his next stop, settled to litres and wheels. It grows with every word: "twenty litres", "and no tyres", "no,
/// thirty". What is null he has not named: that stays as the game has it.
/// </summary>
internal sealed record StopOrder
{
    /// <summary>The questions back, and what can not be.</summary>
    public const string WhichTyres = "pit.which", HowMuch = "pit.how-much", NoSuchTyre = "pit.no-such-tyre", NoFastRepair = "pit.no-fast-repair";

    private const float LitresPerGallon = 3.785412f;
    /// <summary>Litres and laps: so much more than needed is what a careful driver takes. Laps that are worth a word when they are missing.</summary>
    private const float Careful = 3, WorthTelling = 0.3f;

    private static readonly (PitService Wheel, string Word)[] Wheels = [(PitService.LeftFront, "lf"), (PitService.RightFront, "rf"), (PitService.LeftRear, "lr"), (PitService.RightRear, "rr")];

    /// <summary>Litres, 0 = none.</summary>
    public float? Fuel { get; init; }
    /// <summary>How he has said it: "to the end" is read back like that.</summary>
    public StopFuel How { get; init; }
    /// <summary>"Fuel for ten laps", else 0.</summary>
    public float Laps { get; init; }
    public FuelLimit Limit { get; init; }
    /// <summary>He has heard about the limit. Of the same amount he does not hear it again.</summary>
    public bool KnowsLimit { get; init; }
    /// <summary>He has spoken of litres or of gallons himself: then he hears the same. Null = as he reads it.</summary>
    public bool? IsMetric { get; init; }
    public PitService? Tyres { get; init; }
    /// <summary>As in <see cref="TyreMark"/>, '\0' = the kind that is chosen in the game.</summary>
    public char Kind { get; init; }
    public bool? Windscreen { get; init; }
    public bool? FastRepair { get; init; }
    /// <summary>"Cancel the stop."</summary>
    public bool IsNothing { get; init; }

    public bool IsEmpty => this is { Fuel: null, Tyres: null, Windscreen: null, FastRepair: null };

    /// <summary>What the strategist has proposed, for a driver who wants it a little different.</summary>
    public static StopOrder Of(PitOrder order, IReadOnlyList<char> marks) => new()
    {
        Fuel = order.FuelLitres ?? ((order.Services & PitService.Fuel) == 0 ? 0 : null), How = order.FuelLitres > 0 ? StopFuel.Amount : StopFuel.Nothing,
        Tyres = order.Services & PitService.AllTyres, Kind = order is { TyreIndex: { } index, Services: { } services } && (services & PitService.AllTyres) != 0 && (uint)index < (uint)marks.Count ? marks[index] : '\0',
    };

    /// <summary>The same with what he has said now.</summary>
    /// <returns>And what he has to be asked or told before there is an order, by its name in Words/Data. Empty = nothing.</returns>
    public (StopOrder Order, string Open) With(StopWish wish, RaceState race, Units units)
    {
        if (wish.Nothing) return (WithFuel(new StopOrder { IsNothing = true, Tyres = PitService.None, Windscreen = false, FastRepair = false }, wish with { Fuel = StopFuel.Nothing }, race, units), "");
        var (order, open) = (this with { IsNothing = false }, "");
        if (wish.Fuel != StopFuel.Unsaid)
        {
            order = WithFuel(order, wish, race, units);
            if (float.IsNaN(order.Fuel!.Value)) (order, open) = (order with { Fuel = null }, HowMuch);
        }
        if (wish.IsTwo) open = WhichTyres;
        if (wish.Tyres is not null || wish.Keeps != 0) order = order with { Tyres = (wish.Tyres ?? Tyres ?? race.Frame.Player.PitRequest & PitService.AllTyres) & ~wish.Keeps, Kind = wish.Tyres == PitService.None ? '\0' : Kind };
        if (wish.Kind != '\0')
        {
            var marks = race.Info.PlayerCar.TyreMarks;
            if (IndexOf(wish.Kind, marks) < 0) return (order with { Tyres = Tyres, Kind = Kind }, NoSuchTyre);
            // Nobody drives on two kinds.
            order = order with { Kind = wish.Kind, Tyres = TyreMark.KindOf(wish.Kind) == race.Tyres.Kind(race.Me) ? wish.Tyres : PitService.AllTyres };
        }
        if (wish.Windscreen is { } screen) order = order with { Windscreen = screen };
        if (wish.FastRepair is { } repair) order = order with { FastRepair = repair };
        return order.FastRepair == true && race.Frame.Player.FastRepairsLeft == 0 ? (order with { FastRepair = null }, open.Length > 0 ? open : NoFastRepair) : (order, open);
    }

    /// <summary>His amount in litres. NaN when nobody can say what it comes to.</summary>
    private StopOrder WithFuel(StopOrder order, StopWish wish, RaceState race, Units units)
    {
        var tank = race.Fuel;
        var player = race.Frame.Player;
        var litres = wish.Fuel switch
        {
            StopFuel.Nothing => 0,
            StopFuel.FullTank => tank.Capacity,
            StopFuel.ToTheEnd => tank.ToAdd,
            // "Fuel and tyres": what the plan wants, else what it takes, else what he has set himself.
            StopFuel.Some => race.Strategy.Plan is { Stops: [{ Fuel: > 0 } next, ..] } ? next.Fuel : tank.ToAdd > 0 ? tank.ToAdd : player.PitFuelRequest > 0 ? player.PitFuelRequest : float.NaN,
            _ => wish.Amount * wish.Unit switch { StopUnit.Laps => tank.PerLap, StopUnit.Percent => tank.Capacity / 100, StopUnit.Gallons => LitresPerGallon, StopUnit.Own when !(IsMetric ?? units.Metric) => LitresPerGallon, _ => 1 },
        };
        if (wish.Unit is StopUnit.Laps or StopUnit.Percent) litres = MathF.Ceiling(litres - 0.05f);
        var before = Fuel ?? ((player.PitRequest & PitService.Fuel) != 0 ? player.PitFuelRequest : 0);
        if (wish.Change != 0) litres = Math.Max(0, float.MaxNumber(before, 0) + (wish.Change * litres));
        var limit = litres > tank.Capacity + 0.5f ? FuelLimit.Tank : FuelLimit.None;
        if (limit == FuelLimit.Tank) litres = tank.Capacity;
        var how = limit == FuelLimit.Tank ? StopFuel.FullTank : wish.Fuel is StopFuel.Some || litres == 0 ? litres > 0 ? StopFuel.Amount : StopFuel.Nothing : wish.Fuel;
        // "A full tank" to the end.
        if (wish.Fuel == StopFuel.ToTheEnd && tank.ToAddIsFullTank) (how, limit, litres) = (StopFuel.FullTank, FuelLimit.TooFar, tank.Capacity);
        else if (wish.Fuel == StopFuel.ToTheEnd && litres == 0) limit = FuelLimit.NoNeed;
        else if (limit == FuelLimit.None && wish.Fuel != StopFuel.ToTheEnd) limit = LimitOf(litres, race);
        return order with
        {
            Fuel = litres, How = how, Limit = limit, KnowsLimit = false, Laps = wish is { Unit: StopUnit.Laps, Change: 0, Fuel: StopFuel.Amount } && limit != FuelLimit.Tank ? wish.Amount : 0,
            IsMetric = wish.Unit switch { StopUnit.Litres => true, StopUnit.Gallons => false, _ => order.IsMetric },
        };
    }

    /// <summary>Only for a race that ends with what is in the tank then: with another stop to come he may take what he likes.</summary>
    private static FuelLimit LimitOf(float litres, RaceState race)
    {
        var tank = race.Fuel;
        if (!race.Session.IsRace || !(tank.ToAdd >= 0) || tank.ToAddIsFullTank) return FuelLimit.None;
        if (litres > tank.ToAdd + Math.Max(tank.PerLap, Careful)) return FuelLimit.TooMuch;
        return race.Strategy.Plan is not { Stops.Count: > 1 } && LapsShort(litres, tank) > WorthTelling ? FuelLimit.TooLittle : FuelLimit.None;
    }

    private static float LapsShort(float litres, ResourcePlan tank) => -(tank.Margin + (litres / tank.PerLap));

    private static int IndexOf(char kind, IReadOnlyList<char> marks)
    {
        for (var i = 0; i < marks.Count; i++) if (marks[i] == kind) return i;
        // Whose dry tyres are softs and hards means those that are not for rain.
        for (var i = 0; i < marks.Count && kind == 'D'; i++) if (TyreMark.KindOf(marks[i]) == TyreKind.Dry) return i;
        return -1;
    }

    public PitOrder ToOrder(RaceState race)
    {
        var about = (Tyres is null ? 0 : PitService.AllTyres) | (Windscreen is null ? 0 : PitService.Windscreen) | (FastRepair is null ? 0 : PitService.FastRepair);
        var on = (Tyres ?? PitService.None) | (Windscreen == true ? PitService.Windscreen : 0) | (FastRepair == true ? PitService.FastRepair : 0);
        return new PitOrder(Fuel, about == 0 ? null : on, Kind != '\0' && Tyres is not (null or PitService.None) && IndexOf(Kind, race.Info.PlayerCar.TyreMarks) is >= 0 and var index ? index : null) { About = about };
    }

    /// <summary>The game has all of it already. With its automatic fuel nobody knows for how long.</summary>
    public bool IsSet(RaceState race)
    {
        if (PitState.Of(race) is not { } now) return false;
        var order = ToOrder(race);
        var isOn = (now.Services & PitService.Fuel) != 0;
        return (order.Services is not { } services || ((services ^ now.Services) & order.About) == 0) && (order.TyreIndex is not { } kind || now.Tyre == kind)
            && (Fuel is not { } litres || ((now.Services & PitService.AutoFuel) == 0 && (litres > 0 ? isOn && now.Fuel >= litres - 0.05f && now.Fuel <= litres + 1 : !isOn)));
    }

    /// <summary>For reading it back, by the names "pit." of Words/Data.</summary>
    public FactSheet Facts(RaceState race, Units units)
    {
        var sheet = new FactSheet(units with { Metric = IsMetric ?? units.Metric }, sendNames: false).Block("pit").Word("voice", "yes");
        if (IsNothing) sheet.Word("all", "off");
        if (Fuel is { } litres)
        {
            if (litres > 0) sheet.Add("add", litres, FactKind.Litres);
            if (Laps > 0) sheet.Add("fuel_for", Laps, FactKind.Laps, 1);
            sheet.Word("fuel", How switch { StopFuel.Nothing => "none", StopFuel.FullTank => "full", StopFuel.ToTheEnd => "end", _ => "some" });
            if (!KnowsLimit) TellLimit(sheet, litres, race.Fuel);
            if (How == StopFuel.ToTheEnd || Limit is FuelLimit.TooMuch or FuelLimit.NoNeed) sheet.Word("enough", "yes");
            else if (Limit is FuelLimit.TooLittle or FuelLimit.TooFar) sheet.Word("enough", "no");
        }
        if (Tyres is { } tyres) sheet.Word("tyres", WordOf(tyres, Kind));
        if (Windscreen is { } screen) sheet.Word("screen", screen ? "yes" : "no");
        if (FastRepair is { } repair) sheet.Word("repair", repair ? "yes" : "no");
        return sheet;
    }

    private void TellLimit(FactSheet sheet, float litres, ResourcePlan tank)
    {
        var word = Limit switch { FuelLimit.Tank => "tank", FuelLimit.TooMuch when tank.ToAdd > 0 => "enough", FuelLimit.TooLittle => "short", FuelLimit.TooFar => "far", FuelLimit.None => "", _ => "no_need" };
        if (word.Length > 0) sheet.Word("limit", word);
        if (word == "tank") sheet.Add("tank", tank.Capacity, FactKind.Litres);
        else if (word == "enough") sheet.Add("needs", tank.ToAdd, FactKind.Litres);
        else if (word == "short") sheet.Add("fuel_short", LapsShort(litres, tank), FactKind.Laps, 1);
    }

    /// <summary>One of the words "tyre" of the list "say": "new", "left", or the wheels one by one.</summary>
    public static string WordOf(PitService tyres, char kind) => tyres switch
    {
        PitService.None => "keep", PitService.AllTyres => kind switch { 'W' => "wet", 'D' => "dry", 'S' => "soft", 'M' => "medium", 'H' => "hard", _ => "new" },
        PitService.LeftFront | PitService.LeftRear => "left", PitService.RightFront | PitService.RightRear => "right", PitService.LeftFront | PitService.RightFront => "front", PitService.LeftRear | PitService.RightRear => "rear",
        _ => string.Join('_', Wheels.Where(wheel => (tyres & wheel.Wheel) != 0).Select(wheel => wheel.Word)),
    };
}
