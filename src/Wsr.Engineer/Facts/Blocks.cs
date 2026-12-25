using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>
/// Writes what the race state knows into a sheet, one subject after the other. Every fact gets its name here and nowhere else, so
/// the picture, the fixed calls and the look-ups always say the same thing by the same name. What nobody knows is left out.
/// </summary>
internal sealed partial class Blocks(RaceState race, PictureRules rules)
{
    public FactSheet Sheet { get; } = new(rules.Units, rules.Names);

    private Frame Frame => race.Frame;
    private bool HasMe => race.Me >= 0;
    private ref readonly CarSample Mine => ref Frame.Cars[race.Me];
    /// <summary>Gaps, laps and places mean something only from the green flag to the end of a race.</summary>
    private bool InRace => race.Session is { IsRace: true, Racing: true };
    /// <summary>His race, from the grid to the flag.</summary>
    private bool HasRace => race.Session.IsRace && !race.Finish.Finished && HasMe;
    /// <summary>The same from the green light on: there is something to win or to lose.</summary>
    private bool IsOn => InRace && HasRace;
    /// <summary>His stop is going on. Until it is in the book the plan still says that he has to come in.</summary>
    private bool IsInPits => race.Pits[race.Me] is { InLane: true } or { Visiting: true };

    private void Put(string key, float value, FactKind kind, int decimals = 0, Trust trust = Trust.Measured, float age = 0)
    {
        if (float.IsFinite(value) && trust != Trust.Unknown) Sheet.Add(key, value, kind, decimals, trust, age);
    }

    private void Put(string key, Reading reading, FactKind kind, int decimals = 0) => Put(key, reading.Value, kind, decimals, reading.Trust, reading.AgeSeconds);

    /// <summary>-1 is unknown.</summary>
    private void Number(string key, int value, FactKind kind, Trust trust = Trust.Measured)
    {
        if (value >= 0) Sheet.Add(key, value, kind, 0, trust);
    }

    private void Word(string key, string? word)
    {
        if (word is { Length: > 0 }) Sheet.Word(key, word);
    }

    private void Yes(string key, bool holds) => Word(key, holds ? "yes" : null);

    private void At(string key, Place place)
    {
        if (place.Kind != PlaceKind.Unknown) Sheet.Where(key, place);
    }

    private void At(string key, float fraction)
    {
        if (!float.IsNaN(fraction)) At(key, race.Track.PlaceAt(fraction));
    }

    private static string? TyreWord(char mark) => mark switch { 'S' => "soft", 'M' => "medium", 'H' => "hard", 'W' => "wet", 'D' => "dry", _ => null };

    private static string? TyreWord(TyreKind kind) => kind switch { TyreKind.Wet => "wet", TyreKind.Dry => "dry", _ => null };

    /// <summary>What goes on at the next stop, the same as in the order on the card.</summary>
    private string TyresOf(in PlannedStop stop) => TyreWord(stop.Tyres) ?? (race.Strategy.TakesTyres(stop) ? "new" : "keep");
}
