using System.Globalization;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>Shift lights, pedals and delta in one piece, as wide as each other: one window to place, and one look for all of it. What each of them shows is chosen on its own page.</summary>
public sealed class DashboardOverlay : Overlay
{
    private const string Above = "above", Below = "below", Off = "off";
    private static readonly (string Value, string Title)[] Places = [(Above, "Above"), (Below, "Below"), (Off, "Off")];
    private readonly InputsOverlay _inputs = new();
    /// <summary>The thin ones, from top to bottom where both stand on the same side.</summary>
    private readonly Overlay[] _strips = [new RpmOverlay(), new DeltaOverlay()];
    /// <summary>Shares of the height: of the row with the number of the delta, however thin its bar is, and the most for one of the two.</summary>
    private const float NumberShare = 0.12f, MostShare = 0.3f;
    private readonly DisplayList _part = new();

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "dashboard", Title = "Dashboard", Purpose = "RPM, your pedals and the delta in one piece.", Rate = WithTheGame, FreeSize = (420, 104), HoldsWhenBusy = false, DrawsPanel = true,
        Options =
        [
            new ChoiceOption("rpm", "RPM", "", Above, Places), BarThickness.In("rpm", "Thickness of RPM", 9, Off),
            new ChoiceOption("delta", "Delta", "", Below, Places), BarThickness.In("delta", "Thickness of Delta", 12, Off),
        ],
    };

    public override IReadOnlyList<string> Holds(OverlaySettings settings) =>
        [_inputs.Spec.Id, .. _strips.Select(static strip => strip.Spec.Id).Where(id => settings.Options.GetValueOrDefault(id) != Off)];

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        if (style.Guests.Count == 0) Share(style);
        return style.Size;
    }

    public override bool HasData(OverlayContext context) => _inputs.HasData(context) || _strips[0].HasData(context);

    public override bool Moves(OverlayContext context, OverlayStyle style) => !style.Guests.TryGetValue(_inputs.Spec.Id, out var inputs) || _inputs.Moves(context, inputs.Style);

    /// <summary>Air at the edge, and the narrow gap between the three: they belong together.</summary>
    private static (int Edge, int Gap) AirOf(int height) => (Math.Max(3, (int)MathF.Round(height * 0.06f)), Math.Max(2, (int)MathF.Round(height * 0.025f)));

    /// <summary>The thin ones get their share of the height, the pedals the rest.</summary>
    private void Share(OverlayStyle style)
    {
        var ((width, height), (edge, gap)) = (style.Size, AirOf(style.Size.Height));
        var middle = height - (2 * edge);
        foreach (var overlay in _strips)
            if (style.Choice(overlay.Spec.Id) != Off) middle -= HeightOf(overlay) + gap;
        middle = Math.Max(1, middle);
        style.Guests[_inputs.Spec.Id] = new(style.ForGuest(_inputs.Spec, room => (room.Width, room.Height) = (width, middle)), width, middle);
        var side = InputsOverlay.PartsOf(style.Guests[_inputs.Spec.Id].Style, width, middle).Edge;
        foreach (var overlay in _strips)
        {
            var (wide, high) = (Math.Max(1, width - (2 * side)), HeightOf(overlay));
            style.Guests[overlay.Spec.Id] = new(style.ForGuest(overlay.Spec, room =>
            {
                (room.Width, room.Height) = (wide, high);
                // Lines of text below the bar have no place here.
                room.Options.Remove("lap");
                room.Options.Remove("last-race");
                // It is as thick as this one says. Only beside its number a bar can be thinner than its row.
                room.Options[BarThickness.Id] = Thick(overlay).ToString(CultureInfo.InvariantCulture);
            }), wide, high);
        }

        int Thick(Overlay overlay) => Math.Clamp((int)style.Number($"{overlay.Spec.Id}-{BarThickness.Id}"), 1, Math.Max(1, (int)(height * MostShare)));

        int HeightOf(Overlay overlay) => overlay is DeltaOverlay && style.ForGuest(overlay.Spec, static _ => { }).Switch("number") ? Math.Max(Thick(overlay), Math.Max(5, (int)MathF.Round(height * NumberShare))) : Thick(overlay);
    }

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        if (style.Guests.Count == 0) Share(style);
        var (inputs, (edge, gap)) = (style.Guests[_inputs.Spec.Id], AirOf(style.Size.Height));
        var side = InputsOverlay.PartsOf(inputs.Style, inputs.Width, inputs.Height).Edge;
        list.Fill(new Box(0, 0, list.Width, list.Height), style.Panel, edge);
        var y = edge;
        foreach (var overlay in _strips)
            if (style.Choice(overlay.Spec.Id) == Above) y += style.Guests[overlay.Spec.Id].Height + gap;
        _part.Begin(inputs.Width, inputs.Height, Rgba.Transparent);
        if (_inputs.HasData(context)) _inputs.Compose(context, inputs.Style, _part);
        list.Include(_part, 0, y, still: true);
        // The ground of the graph is that of all: what moves over it is painted alone.
        list.StandStill();
        list.Include(_part, 0, y, still: false);
        Strips(context, style, list, Above, edge, side, gap);
        Strips(context, style, list, Below, y + inputs.Height + gap, side, gap);
    }

    private void Strips(OverlayContext context, OverlayStyle style, DisplayList list, string side, int y, int x, int gap)
    {
        foreach (var overlay in _strips)
        {
            if (style.Choice(overlay.Spec.Id) != side) continue;
            var guest = style.Guests[overlay.Spec.Id];
            _part.Begin(guest.Width, guest.Height, Rgba.Transparent);
            if (overlay.HasData(context)) overlay.Compose(context, guest.Style, _part);
            list.Include(_part, x, y);
            y += guest.Height + gap;
        }
    }
}
