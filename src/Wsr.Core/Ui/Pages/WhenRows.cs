using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>When something comes by itself: the same questions and the same sentence for a layout of the overlays and for a profile of the buttons.</summary>
internal static class WhenRows
{
    private static readonly (SessionKind Kind, string Title, string InWords)[] Sessions =
    [
        (SessionKind.Testing, "Testing", "in testing"), (SessionKind.Practice, "Practice", "in practice"), (SessionKind.Qualifying, "Qualifying", "in qualifying"), (SessionKind.WarmUp, "Warm-up", "in the warm-up"),
        (SessionKind.Race, "Race", "in the race"),
    ];

    /// <param name="noGame">What it means that no game is chosen.</param>
    /// <param name="here">The car that is driven now, and its class: as the game writes it and as people say it. Only the running game knows the first.</param>
    /// <param name="nameOf">How people call a car that was chosen before.</param>
    public static bool Draw(Ui ui, UseWhen when, string noGame, IEnumerable<(string Value, string Title)> here, Func<string, string> nameOf)
    {
        const string none = "None chosen: in all of them.";
        var changed = ui.Choice("Game", ref when.Game, [(Sim.None, noGame), (Sim.IRacing, "iRacing"), (Sim.LeMansUltimate, "Le Mans Ultimate"), (Sim.RFactor2, "rFactor 2")]);
        ui.Row("Only in these sessions", none, 0, out _);
        changed |= Choose(ui, "sessions", when.Sessions, [.. Sessions.Select(session => (session.Kind, session.Title))]);
        var cars = here.Where(car => car.Value.Length > 0).Concat(when.Cars.Select(car => (car, nameOf(car)))).DistinctBy(car => car.Item1).ToArray();
        ui.Row("Only in these cars", cars.Length == 0 ? "Get into a car, then you can choose it here." : none, 0, out _);
        return cars.Length > 0 && Choose(ui, "cars", when.Cars, cars) || changed;
    }

    private static bool Choose<T>(Ui ui, string name, List<T> chosen, (T Value, string Title)[] all)
    {
        var clicked = ui.Chips(name, [.. all.Select(one => one.Title)], i => chosen.Contains(all[i].Value));
        if (clicked < 0) return false;
        if (!chosen.Remove(all[clicked].Value)) chosen.Add(all[clicked].Value);
        return true;
    }

    /// <summary>"in Le Mans Ultimate, in practice and in the race, but only in the Porsche 963".</summary>
    public static string InWords(UseWhen when, Func<string, string> nameOf)
    {
        var game = when.Game switch { Sim.IRacing => "in iRacing", Sim.LeMansUltimate => "in Le Mans Ultimate", Sim.RFactor2 => "in rFactor 2", _ => "in every game" };
        var sessions = when.Sessions.Count == 0 ? "" : $", {Format.List([.. Sessions.Where(known => when.Sessions.Contains(known.Kind)).Select(known => known.InWords)])}";
        var cars = when.Cars.Count switch { 0 => "", <= 2 => $", but only in the {string.Join(" or the ", when.Cars.Select(nameOf))}", var many => $", but only in {many} cars" };
        return game + sessions + cars;
    }
}
