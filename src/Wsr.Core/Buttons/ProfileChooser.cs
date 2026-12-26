using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Buttons;

/// <summary>What the driver is doing, as far as profiles care.</summary>
/// <param name="Car">Path of the car in the game's files.</param>
/// <param name="Class">The class code, for example "GT3".</param>
/// <param name="CarName">For people. Does not count for the choice.</param>
public sealed record Situation(Sim Game, SessionKind Session = SessionKind.Unknown, string Car = "", string Class = "", string CarName = "")
{
    /// <summary>No game.</summary>
    public static readonly Situation None = new(Sim.None);
}

/// <summary>
/// Which profile is used: the one chosen by hand until the game, session or car changes, then the one whose rule fits
/// best, else the last one without a rule that was chosen by hand.
/// </summary>
public sealed class ProfileChooser
{
    private string _byHand = "";

    public Situation Situation
    {
        get;
        set
        {
            if (field == value) return;
            (field, _byHand) = (value, "");
        }
    } = Situation.None;

    /// <summary>Null = no profile fits, only the Always list works.</summary>
    public ButtonProfile? Choose(ButtonSettings settings)
    {
        if (settings.Profiles.Find(profile => profile.Name == _byHand) is { } chosen) return chosen;
        ButtonProfile? best = null;
        var most = 0;
        foreach (var profile in settings.Profiles)
            if (profile.When.Fit(Situation.Game, Situation.Session, Situation.Car, Situation.Class) is var fit && fit > most) (best, most) = (profile, fit);
        return best ?? settings.Profiles.Find(profile => profile.Name == settings.ActiveProfile && IsManual(profile)) ?? settings.Profiles.Find(IsManual);
    }

    /// <summary>The driver chose a profile: a name, or the next or previous one. Returns the one that is used from now on.</summary>
    public ButtonProfile? ChooseByHand(ButtonSettings settings, string name)
    {
        var all = settings.Profiles;
        var step = name switch { ButtonAction.NextProfile => 1, ButtonAction.PreviousProfile => -1, _ => 0 };
        if (step != 0 && all.Count > 0) name = all[(Math.Max(0, all.IndexOf(Choose(settings)!)) + step + all.Count) % all.Count].Name;
        if (all.Exists(profile => profile.Name == name)) _byHand = name;
        return Choose(settings);
    }

    /// <summary>Without a rule: used whenever no rule fits.</summary>
    public static bool IsManual(ButtonProfile profile) => profile.When is { Game: Sim.None, Sessions.Count: 0, Cars.Count: 0 };
}
