using Wsr.Core.Settings;

namespace Wsr.Core.Buttons;

/// <summary>A controller that is plugged in.</summary>
/// <param name="Entry">Its entry in the settings, or a proposal for one: the page stores it together with the first button. Only for reading.</param>
/// <param name="Known">The entry is in the settings.</param>
public sealed record ControllerNow(InputDevice Entry, FoundDevice Found, bool Known);

/// <summary>What the input devices are doing at this moment. Replaced as a whole.</summary>
public sealed record ButtonsNow
{
    public static readonly ButtonsNow Empty = new();

    public IReadOnlyList<ControllerNow> Controllers { get; init; } = [];
    /// <summary>Down now or a moment ago, so that a short pulse can be seen too.</summary>
    public IReadOnlySet<InputId> Lit { get; init; } = new HashSet<InputId>();
    /// <summary>The button that went down last.</summary>
    public InputId? Last { get; init; }
    /// <summary>Name of the profile in use, empty = none.</summary>
    public string Profile { get; init; } = "";
    public int Layer { get; init; }
    public Situation Situation { get; init; } = Situation.None;
    public ListenFor Listening { get; init; }
    /// <summary>The keys heard so far while <see cref="ListenFor.Keys"/>.</summary>
    public string KeysSoFar { get; init; } = "";
    /// <summary>Ids of controllers that the profile needs and that are not plugged in.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
    /// <summary>What keeps buttons from working, in whole sentences.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>A controller that gets its first job is remembered from now on.</summary>
    public void Remember(ButtonSettings settings, string button)
    {
        if (!InputId.TryParse(button, out var input) || settings.Devices.Exists(device => device.Id == input.Device) || Controllers.FirstOrDefault(controller => controller.Entry.Id == input.Device) is not { } fresh) return;
        var entry = new InputDevice { Id = fresh.Entry.Id, Name = fresh.Entry.Name };
        DeviceMatcher.Learn(entry, fresh.Found);
        settings.Devices.Add(entry);
    }

    /// <summary>"Button 8 on SC-Link Hub", "F9".</summary>
    public string NameOf(ButtonSettings settings, string button) => !InputId.TryParse(button, out var input) ? button
        : input.Kind == InputKind.Key ? ButtonWords.NameOf(input) : $"{ButtonWords.NameOf(input)} on {ButtonWords.PlaceOf(input, settings.Devices.Concat(Controllers.Select(controller => controller.Entry)))}";
}

/// <summary>What the buttons page needs from the part that reads keyboard, mouse and controllers. All members belong to the window thread.</summary>
public interface IButtonDesk
{
    ButtonsNow Now { get; }

    /// <summary>The page is visible: for the next few seconds all controllers and keys are listened to and <see cref="Now"/> follows them. Call it with every drawing.</summary>
    void Watch();

    /// <summary>Waits for the driver to press something. Nothing that is pressed meanwhile reaches other programs.</summary>
    /// <param name="heard">Gets the answer of <see cref="InputListener"/>, empty when nothing came within a quarter of a minute.</param>
    void Listen(ListenFor what, Action<string> heard);

    void StopListening();

    /// <summary>Waits for a button on a controller. That controller is from now on the one of this entry: another port, another equal box, a new wheel.</summary>
    void Assign(InputDevice entry);

    /// <summary>Uses this profile until the game, session or car changes, and from now on whenever no rule fits.</summary>
    void UseProfile(string name);
}
