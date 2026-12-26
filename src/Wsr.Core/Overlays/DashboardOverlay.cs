using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>Shift lights, pedals and delta in one piece, as wide as each other: one window to place, and one look for all of it. What each of them shows is chosen on its own page.</summary>
public sealed class DashboardOverlay : Overlay
{
    private const string Above = "above", Below = "below", Off = "off";
    private static readonly (string Value, string Title)[] Places = [(Above, "Above"), (Below, "Below"), (Off, "Off")];
    private readonly InputsOverlay _inputs = new();
    /// <summary>The thin ones, from top to bottom where both stand on the same side, and their shares of the height.</summary>
    private readonly (Overlay Overlay, float Share)[] _strips = [(new RpmOverlay(), 0.09f), (new DeltaOverlay(), 0.13f)];
    private readonly DisplayList _part = new();

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "dashboard", Title = "Dashboard", Purpose = "RPM, your pedals and the delta in one piece.", Rate = WithTheGame, FreeSize = (420, 104), HoldsWhenBusy = false, DrawsPanel = true,
        Options = [new ChoiceOption("rpm", "RPM", "", Above, Places), new ChoiceOption("delta", "Delta", "", Below, Places)],
    };

    public override IReadOnlyList<string> Holds(OverlaySettings settings) =>
        [_inputs.Spec.Id, .. _strips.Select(static strip => strip.Overlay.Spec.Id).Where(id => settings.Options.GetValueOrDefault(id) != Off)];

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        if (style.Guests.Count == 0) Share(style);
        return style.Size;
    }

    public override bool HasData(OverlayContext context) => _inputs.HasData(context) || _strips[0].Overlay.HasData(context);

    public override bool Moves(OverlayContext context, OverlayStyle style) => !style.Guests.TryGetValue(_inputs.Spec.Id, out var inputs) || _inputs.Moves(context, inputs.Style);

    /// <summary>The thin ones get their share of the height, the pedals the rest. Those have air of their own on every side, and the same stands between the thin ones and the edge.</summary>
    private void Share(OverlayStyle style)
    {
        const float air = 0.11f;
        var ((width, height), rest, sides) = (style.Size, (float)style.Size.Height, 0f);
        foreach (var place in (string[])[Above, Below])
        {
            var used = 0;
            foreach (var (overlay, share) in _strips)
                if (style.Choice(overlay.Spec.Id) == place) used += Math.Max(5, (int)MathF.Round(height * share)) + (used > 0 ? style.Hair : 0);
            (rest, sides) = (rest - used, used > 0 ? sides + air : sides);
        }
        var middle = Math.Max(1, (int)(rest / (1 + sides)));
        style.Guests[_inputs.Spec.Id] = new(style.ForGuest(_inputs.Spec, room => (room.Width, room.Height) = (width, middle)), width, middle);
        var edge = InputsOverlay.PartsOf(style.Guests[_inputs.Spec.Id].Style, width, middle).Edge;
        foreach (var (overlay, share) in _strips)
        {
            var (wide, high) = (Math.Max(1, width - (2 * edge)), Math.Max(5, (int)MathF.Round(height * share)));
            style.Guests[overlay.Spec.Id] = new(style.ForGuest(overlay.Spec, room =>
            {
                (room.Width, room.Height) = (wide, high);
                // Lines of text below the bar have no place here.
                room.Options.Remove("lap");
                room.Options.Remove("last-race");
            }), wide, high);
        }
    }

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        if (style.Guests.Count == 0) Share(style);
        var inputs = style.Guests[_inputs.Spec.Id];
        var edge = InputsOverlay.PartsOf(inputs.Style, inputs.Width, inputs.Height).Edge;
        list.Fill(new Box(0, 0, list.Width, list.Height), style.Panel, edge * 0.8f);
        var y = 0;
        foreach (var (overlay, _) in _strips)
            if (style.Choice(overlay.Spec.Id) == Above) y += style.Guests[overlay.Spec.Id].Height + (y == 0 ? edge : style.Hair);
        _part.Begin(inputs.Width, inputs.Height, Rgba.Transparent);
        if (_inputs.HasData(context)) _inputs.Compose(context, inputs.Style, _part);
        list.Include(_part, 0, y, still: true);
        // The ground of the graph is that of all: what moves over it is painted alone.
        list.StandStill();
        list.Include(_part, 0, y, still: false);
        Strips(context, style, list, Above, edge, edge);
        Strips(context, style, list, Below, y + inputs.Height, edge);
    }

    private void Strips(OverlayContext context, OverlayStyle style, DisplayList list, string side, int y, int x)
    {
        foreach (var (overlay, _) in _strips)
        {
            if (style.Choice(overlay.Spec.Id) != side) continue;
            var guest = style.Guests[overlay.Spec.Id];
            _part.Begin(guest.Width, guest.Height, Rgba.Transparent);
            if (overlay.HasData(context)) overlay.Compose(context, guest.Style, _part);
            list.Include(_part, x, y);
            y += guest.Height + style.Hair;
        }
    }
}
