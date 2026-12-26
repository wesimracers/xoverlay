using System.Numerics;

namespace Wsr.Core.Buttons;

public enum InputChange : byte
{
    Up, Down,
    /// <summary>Was on when we began to listen: a switch, or a knob that keeps its button pressed.</summary>
    WasDown,
    /// <summary>Either a switch that was on before, or the button that has just been pressed. Its release tells.</summary>
    Unclear,
}

/// <summary>
/// Turns the reports of one controller into button changes. A report is a snapshot of all buttons and axes as bits; the
/// Windows side finds out once which bit is which button. After that only bits are compared: a wheel sends up to a
/// thousand reports per second, nearly all of them because of its axes.
/// </summary>
public sealed class ControllerReports
{
    /// <summary>Clockwise from up in steps of an eighth of a circle. One bit per direction: up 1, right 2, down 4, left 8.</summary>
    private static readonly byte[] HatDirections = [1, 3, 2, 6, 4, 12, 8, 9];
    private readonly Layout?[] _layouts = new Layout?[256];

    /// <param name="Bit">Counted from the start of the report, low bit of each byte first.</param>
    private sealed record Hat(int Number, int Bit, int Bits, int Min, int Max)
    {
        public int Directions;
    }

    /// <summary>Everything about one kind of report. Reports with different numbers have nothing in common and are never compared with each other.</summary>
    private sealed class Layout(int bytes)
    {
        public readonly byte[] Mask = new byte[bytes], Last = new byte[bytes];
        /// <summary>The bytes that hold buttons, up to but without <see cref="To"/>.</summary>
        public int From = bytes, To;
        public readonly short[] Buttons = new short[bytes * 8];
        public readonly List<Hat> Hats = [];
        public bool Seen;
    }

    /// <summary>How many buttons and hats were found.</summary>
    public int Count { get; private set; }

    public void AddButton(byte report, int reportBytes, int bit, int number)
    {
        if (number is < 1 or > InputId.MostButtons) return;
        var layout = _layouts[report] ??= new Layout(reportBytes);
        layout.Mask[bit / 8] |= (byte)(1 << (bit % 8));
        (layout.From, layout.To) = (Math.Min(layout.From, bit / 8), Math.Max(layout.To, (bit / 8) + 1));
        layout.Buttons[bit] = (short)number;
        Count++;
    }

    /// <param name="number">Hats count from 0.</param>
    public void AddHat(byte report, int reportBytes, int bit, int bits, int min, int max, int number)
    {
        if (max <= min || bits > 16 || bit + bits > reportBytes * 8) return;
        (_layouts[report] ??= new Layout(reportBytes)).Hats.Add(new Hat(number, bit, bits, min, max));
        Count++;
    }

    /// <summary>Nobody has listened for a while: the next report counts as the first one.</summary>
    public void Forget()
    {
        foreach (var layout in _layouts)
        {
            if (layout is null) continue;
            Array.Clear(layout.Last);
            layout.Hats.ForEach(hat => hat.Directions = 0);
            layout.Seen = false;
        }
    }

    /// <summary>One report as Windows delivers it: the first byte is its number, 0 when the controller has only one kind.</summary>
    /// <param name="late">We have listened for a while. A first report that comes at once tells the state; simple boxes stay silent until somebody presses something, so a late one is that press.</param>
    public void Read(ReadOnlySpan<byte> report, bool late, List<(int Code, InputChange Change)> changes)
    {
        if (report.IsEmpty || _layouts[report[0]] is not { } layout || report.Length < layout.Mask.Length) return;
        var before = changes.Count;
        for (var i = layout.From; i < layout.To; i++)
        {
            var now = (byte)(report[i] & layout.Mask[i]);
            var different = (uint)(now ^ layout.Last[i]);
            if (different == 0) continue;
            layout.Last[i] = now;
            for (; different != 0; different &= different - 1)
            {
                var bit = BitOperations.TrailingZeroCount(different);
                changes.Add((layout.Buttons[(i * 8) + bit], ((now >> bit) & 1) != 0 ? InputChange.Down : InputChange.Up));
            }
        }
        foreach (var hat in layout.Hats)
        {
            var now = DirectionsOf(hat, report);
            var different = now ^ hat.Directions;
            for (var direction = 0; direction < 4; direction++)
                if (((different >> direction) & 1) != 0) changes.Add((InputId.HatCode(hat.Number, direction), ((now >> direction) & 1) != 0 ? InputChange.Down : InputChange.Up));
            hat.Directions = now;
        }
        if (layout.Seen) return;
        layout.Seen = true;
        if (late && changes.Count - before == 1) return;
        for (var i = before; i < changes.Count; i++) changes[i] = (changes[i].Code, late ? InputChange.Unclear : InputChange.WasDown);
    }

    /// <summary>Everything outside of its range means centred. Between two directions both are pressed.</summary>
    private static int DirectionsOf(Hat hat, ReadOnlySpan<byte> report)
    {
        var value = 0;
        for (var i = 0; i < hat.Bits; i++) value |= ((report[(hat.Bit + i) / 8] >> ((hat.Bit + i) % 8)) & 1) << i;
        if (value < hat.Min || value > hat.Max) return 0;
        var steps = hat.Max - hat.Min + 1;
        return HatDirections[(((value - hat.Min) * 16) + steps) / (steps * 2) % 8];
    }
}
