using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Decides what is worth saying, and when. It watches the race after every frame, chooses a quiet moment on the track, and
/// keeps count, so that he never talks too much, never twice, and never about something that is over. It works without any AI.
/// </summary>
public sealed class Director(IVoiceLine line, IPitDesk pits, Func<EngineerSettings> settings)
{
    private readonly (IVoiceLine Line, IPitDesk Pits, Func<EngineerSettings> Settings) _with = (line, pits, settings);

    /// <summary>What a short press of the talk button does now: "what was that". Empty = nothing special.</summary>
    public string Tap { get; private set; } = "";

    /// <summary>The car he speaks of right now.</summary>
    public PointedCar Pointed { get; private set; } = PointedCar.None;

    /// <summary>On the race thread after every frame. Allocates nothing on ordinary frames.</summary>
    public void Watch(RaceState race)
    {
    }

    /// <summary>Buttons: quick questions, say again, quiet, prove it, a tap, agree, no. On the race thread. False = not for him.</summary>
    /// <param name="tapped">The talk button was held for less than a quarter of a second.</param>
    public bool Handle(AppCommand command, RaceState race, bool tapped = false) => false;

    /// <summary>What the driver has said, understood without an AI. On the race thread. False = the AI has to answer.</summary>
    public bool Handle(Heard heard, RaceState race) => false;
}
