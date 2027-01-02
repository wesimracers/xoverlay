using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Overlays;

/// <summary>
/// Somebody is beside the car. A bar at each side stands for the driver's own car from nose to tail; the filled part is where
/// the other one is. The side is the game's own word, the part comes from the distance along the road. How much room is in
/// between nobody knows in iRacing, so it is not shown in any game.
/// </summary>
public sealed class RadarOverlay : Overlay
{
    /// <summary>Metres: a car from nose to tail, the distance from middle to middle within which another one can be the one beside, and up to which a word that flickers is believed.</summary>
    private const float CarLength = 4.8f, Reach = 6, StillBeside = 4;
    /// <summary>A quicker car this many metres behind and this many m/s faster comes before any game says that it is beside.</summary>
    private const float ComesFrom = 25, ComesFaster = 8;
    private const float Slowest = 10;
    private const double Hold = 0.3;
    private const int Steps = 12;
    /// <summary>Our clock when the game last said that somebody is there.</summary>
    private double _leftAt = double.NaN, _rightAt = double.NaN;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "radar", Title = "Side bars", Purpose = "Is somebody beside you, or coming up fast behind you?", Rate = 30, FreeSize = (190, 86), SeeThrough = true, HoldsWhenBusy = false,
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var player = race.Frame.Player;
        // if (race.Me < 0 || race.Pits[race.Me].InLane || !(player.Speed > Slowest))  // 270101-164026 CLA
        if (race.Me < 0 || race.Session.Alone || race.Pits[race.Me].InLane || !(player.Speed > Slowest))  // 270101-164026 CLA
        {
            if (context.Example) Bar(style, list, true, 0, 0.35f, 1);
            return;
        }
        var (near, others) = Nearest(race.Relative);
        var side = player.Beside;
        var sure = side is SideBySide.Left or SideBySide.Right && others == 1;
        if (side is SideBySide.Left or SideBySide.Both or SideBySide.TwoLeft) _leftAt = race.Now;
        if (side is SideBySide.Right or SideBySide.Both or SideBySide.TwoRight) _rightAt = race.Now;
        // The word goes for a moment while both still drive side by side.
        var holds = side is not SideBySide.Clear and not SideBySide.Unknown || MathF.Abs(near) < StillBeside;
        var (left, right) = (holds && race.Now - _leftAt is >= 0 and < Hold, holds && race.Now - _rightAt is >= 0 and < Hold);
        // The part of the own car that has somebody beside it, from the nose: 0 to 1. The whole car when it is not clear who is meant.
        var (from, to) = sure ? (Share(-near), Share(CarLength - near)) : (0, 1);
        if (left) Bar(style, list, true, 0, from, to);
        if (right) Bar(style, list, false, 0, from, to);
        if (side == SideBySide.TwoLeft) Bar(style, list, true, 1, 0, 1);
        if (side == SideBySide.TwoRight) Bar(style, list, false, 1, 0, 1);
        if (left || right) return;
        // In the formation lap and just after the start the game does not look, and says so.
        if (side == SideBySide.Unknown && MathF.Abs(near) < CarLength) Unsure(style, list);
        else if (IsRushed(race))
        {
            var plate = new Box((list.Width - Large(style)) / 2, list.Height - Large(style), Large(style), Large(style));
            list.Fill(plate, style.Theme.Panel);
            list.Shape(plate, Shapes.TriangleUp, style.Theme.Caution);
        }
        else if (context.Example) Bar(style, list, true, 0, 0.35f, 1);
    }

    /// <summary>Metres to the nearest car along the road, ahead positive, and how many are within reach.</summary>
    private static (float Metres, int Cars) Nearest(RelativeBoard relative)
    {
        var (near, cars) = (float.PositiveInfinity, 0);
        foreach (ref readonly var row in relative.Ahead)
            if (!Take(row)) break;
        foreach (ref readonly var row in relative.Behind)
            if (!Take(row)) break;
        return (near, cars);

        bool Take(in RelativeRow row)
        {
            if (!(MathF.Abs(row.Metres) < Reach)) return false;
            if (MathF.Abs(row.Metres) < MathF.Abs(near)) near = row.Metres;
            cars++;
            return true;
        }
    }

    /// <summary>In steps of about 40 centimetres, so that it changes a few times per second and not sixty times.</summary>
    private static float Share(float metres) => MathF.Round(Math.Clamp(metres / CarLength, 0, 1) * Steps) / Steps;

    /// <summary>The classic accident between two classes: the game's word comes when it is too late. Which side he chooses nobody can know.</summary>
    private static bool IsRushed(RaceState race)
    {
        if (race.Session is not { Neutralised: false, Racing: true }) return false;
        foreach (ref readonly var row in race.Relative.Behind)
        {
            if (!(-row.Metres < ComesFrom)) return false;
            if (race.Frame.Cars[row.Car].Speed - race.Frame.Player.Speed > ComesFaster && !race.Pits[row.Car].InLane) return true;
        }
        return false;
    }

    private static int Wide(OverlayStyle style) => 4 * style.Unit;

    private static int Large(OverlayStyle style) => 7 * style.Unit;

    private static Box Place(OverlayStyle style, DisplayList list, bool left, int row)
    {
        // The second car stands outside of the first one.
        var x = (1 - row) * (Wide(style) + style.Unit);
        return new Box(left ? x : list.Width - x - Wide(style), 0, Wide(style), list.Height);
    }

    private static void Bar(OverlayStyle style, DisplayList list, bool left, int row, float from, float to)
    {
        // The dark frame keeps the colour apart from a bright sky.
        var place = Place(style, list, left, row);
        list.Fill(place, style.Theme.Panel);
        place = place.Inset(Math.Max(2, style.Unit / 2));
        // Bumper to bumper there is no overlap yet, but the game already says that he is there.
        var least = 1f / Steps;
        if (to - from < least) (from, to) = from > 0.5f ? (1 - least, 1f) : (0f, least);
        list.Fill(Box.FromEdges(place.X, place.Y + (int)MathF.Round(place.Height * from), place.Right, place.Y + (int)MathF.Round(place.Height * to)), style.Theme.Caution);
    }

    /// <summary>Somebody is beside, on one of the two sides: outlines, never a guess.</summary>
    private static void Unsure(OverlayStyle style, DisplayList list)
    {
        foreach (var left in (ReadOnlySpan<bool>)[true, false])
        {
            var place = Place(style, list, left, 0);
            list.Fill(place, style.Theme.Panel);
            list.Stroke(place.Inset(Math.Max(2, style.Unit / 2)), style.Theme.Caution, style.Hair);
        }
    }
}
