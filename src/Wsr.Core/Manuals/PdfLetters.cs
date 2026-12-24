using System.Numerics;

namespace Wsr.Core.Manuals;

/// <summary>One letter (or a few joined ones) on a page. In points, Y grows upwards, X is its left side.</summary>
/// <param name="Order">The letters are drawn one after the other, and this is its place in that row.</param>
internal readonly record struct PdfLetter(float X, float Y, float Width, float Size, string Text, int Order);

/// <summary>Follows the drawing commands of a page and notes every letter with its place. Lines and pictures are passed over.</summary>
internal sealed class PdfLetters(PdfFile file, PdfLimits limits)
{
    private const int MostLetters = 400_000, DeepestForm = 10, DeepestState = 64;
    private readonly Dictionary<object, PdfFont> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly PdfBytes _text = new();
    private readonly List<Operand> _operands = [];

    /// <summary>What the page shows, in the order in which it is drawn. Reused for the next page.</summary>
    public List<PdfLetter> Letters { get; } = [];

    /// <summary>A number, or a text as a part of <see cref="_text"/>, or a name.</summary>
    private readonly record struct Operand(double Number, int From = -1, int To = -1, string? Name = null);

    private record struct State(Matrix3x2 Page, PdfFont? Font, float Size, float LetterSpace, float WordSpace, float Stretch, float Leading);

    public void Read(PdfFile.Page page)
    {
        Letters.Clear();
        var turn = page.Rotation switch { 90 => new Matrix3x2(0, -1, 1, 0, 0, 0), 180 => new Matrix3x2(-1, 0, 0, -1, 0, 0), 270 => new Matrix3x2(0, 1, -1, 0, 0, 0), _ => Matrix3x2.Identity };
        // The commands of a page may be cut into pieces anywhere, even between two of them.
        using var commands = new MemoryStream();
        var contents = file.Get(page.Facts.GetValueOrDefault("Contents"));
        foreach (var part in contents as List<object?> ?? [contents])
        {
            if (file.Get(part) is not PdfStream stream) continue;
            commands.Write(file.Unpacked(stream));
            commands.WriteByte((byte)'\n');
            if (commands.Length > PdfLimits.LargestStream) throw new PdfTooHeavy();
        }
        Follow(commands.GetBuffer().AsSpan(0, (int)commands.Length), page.Resources, new State(turn, null, 1, 0, 0, 1, 0), 0);
    }

    private void Follow(ReadOnlySpan<byte> commands, Dictionary<string, object?>? resources, State state, int depth)
    {
        var fonts = file.Facts(resources?.GetValueOrDefault("Font"));
        var saved = new Stack<State>();
        var (text, line) = (Matrix3x2.Identity, Matrix3x2.Identity);
        var tokens = new PdfTokens(commands);
        Forget();
        while (true)
        {
            var (from, before) = (_text.Count, tokens.At);
            var token = tokens.Next(_text);
            limits.Spend(tokens.At - before + 1);
            switch (token)
            {
                case PdfToken.Number: Add(new Operand(tokens.Number)); continue;
                case PdfToken.Name: Add(new Operand(0, Name: PdfFile.Decode(tokens.Word))); continue;
                case PdfToken.Text: Add(new Operand(0, from, _text.Count)); continue;
                case PdfToken.End: return;
                case not PdfToken.Word: continue;
            }
            switch (tokens.Word)
            {
                case [(byte)'q'] when saved.Count < DeepestState: saved.Push(state); break;
                case [(byte)'Q'] when saved.Count > 0: state = saved.Pop(); break;
                case [(byte)'c', (byte)'m']: state.Page = Matrix() * state.Page; break;
                case [(byte)'B', (byte)'T']: text = line = Matrix3x2.Identity; break;
                case [(byte)'T', (byte)'f']: (state.Font, state.Size) = (FontOf(fonts, Last(1).Name), F(0)); break;
                case [(byte)'T', (byte)'c']: state.LetterSpace = F(0); break;
                case [(byte)'T', (byte)'w']: state.WordSpace = F(0); break;
                case [(byte)'T', (byte)'z']: state.Stretch = F(0) / 100; break;
                case [(byte)'T', (byte)'L']: state.Leading = F(0); break;
                case [(byte)'T', (byte)'d']: Move(F(1), F(0)); break;
                case [(byte)'T', (byte)'D']:
                    state.Leading = -F(0);
                    Move(F(1), F(0));
                    break;
                case [(byte)'T', (byte)'m']: text = line = Matrix(); break;
                case [(byte)'T', (byte)'*']: Move(0, -state.Leading); break;
                case [(byte)'T', (byte)'j' or (byte)'J']: Show(); break;
                case [(byte)'\'']:
                    Move(0, -state.Leading);
                    Show();
                    break;
                case [(byte)'"']:
                    (state.WordSpace, state.LetterSpace) = (F(2), F(1));
                    Move(0, -state.Leading);
                    _operands.RemoveRange(0, Math.Max(0, _operands.Count - 1));
                    Show();
                    break;
                case [(byte)'D', (byte)'o'] when depth < DeepestForm: Form(Last(0).Name); break;
                case [(byte)'I', (byte)'D']: SkipPicture(commands, ref tokens); break;
            }
            Forget();
        }

        float F(int fromEnd) => (float)Last(fromEnd).Number;

        Matrix3x2 Matrix() => new(F(5), F(4), F(3), F(2), F(1), F(0));

        void Move(float x, float y) => text = line = Matrix3x2.CreateTranslation(x, y) * line;

        // Texts and numbers in turn: a number moves the next text to the left, in thousandths of the size.
        void Show()
        {
            if (state.Font is not { } font) return;
            foreach (var operand in _operands)
            {
                if (operand.From < 0) text = Matrix3x2.CreateTranslation((float)(-operand.Number / 1000 * state.Size * state.Stretch), 0) * text;
                else Write(font, _text[operand.From..operand.To], state, ref text);
            }
        }

        void Form(string? name)
        {
            if (file.Get(file.Facts(resources?.GetValueOrDefault("XObject"))?.GetValueOrDefault(name ?? "")) is not PdfStream form
                || file.Name(form.Facts.GetValueOrDefault("Subtype")) != "Form") return;
            var place = file.List(form.Facts.GetValueOrDefault("Matrix")) is { Count: 6 } m ? new Matrix3x2(N(0), N(1), N(2), N(3), N(4), N(5)) : Matrix3x2.Identity;
            Follow(file.Unpacked(form), file.Facts(form.Facts.GetValueOrDefault("Resources")) ?? resources, state with { Page = place * state.Page }, depth + 1);

            float N(int i) => (float)file.Number(m[i]);
        }
    }

    private void Write(PdfFont font, ReadOnlySpan<byte> codes, in State state, ref Matrix3x2 text)
    {
        limits.Spend(codes.Length * 8L);
        var length = font.IsWide ? 2 : 1;
        for (var i = 0; i + length <= codes.Length; i += length)
        {
            var code = length == 2 ? (codes[i] << 8) | codes[i + 1] : codes[i];
            var width = font.Width(code) * state.Size;
            var place = text * state.Page;
            var (across, up) = (MathF.Sqrt((place.M11 * place.M11) + (place.M12 * place.M12)), MathF.Sqrt((place.M21 * place.M21) + (place.M22 * place.M22)));
            // Only what stands upright: letters along the edge would tear every line apart.
            if (font.Letter(code) is { Length: > 0 } letter && place.M11 > 0.9f * across && float.IsFinite(place.M31 + place.M32 + across + up))
            {
                if (Letters.Count >= MostLetters) throw new PdfTooHeavy();
                Letters.Add(new PdfLetter(place.M31, place.M32, width * state.Stretch * across, MathF.Abs(state.Size) * up, letter, Letters.Count));
            }
            text = Matrix3x2.CreateTranslation((width + state.LetterSpace + (code == 32 && length == 1 ? state.WordSpace : 0)) * state.Stretch, 0) * text;
        }
    }

    private PdfFont? FontOf(Dictionary<string, object?>? fonts, string? name)
    {
        if (name is null || file.Facts(fonts?.GetValueOrDefault(name)) is not { } facts) return null;
        if (!_fonts.TryGetValue(facts, out var font)) _fonts[facts] = font = new PdfFont(file, facts, limits);
        return font;
    }

    /// <summary>A small picture may stand between the commands. It ends with "EI" on its own.</summary>
    private static void SkipPicture(ReadOnlySpan<byte> commands, ref PdfTokens tokens)
    {
        for (var at = tokens.At; at < commands.Length; at += 2)
        {
            var next = commands[at..].IndexOf("EI"u8);
            if (next < 0) break;
            at += next;
            if (at == 0 || !PdfTokens.IsSpace(commands[at - 1]) || (at + 2 < commands.Length && !PdfTokens.IsSpace(commands[at + 2]))) continue;
            tokens.At = at + 2;
            return;
        }
        tokens.At = commands.Length;
    }

    /// <summary>The operand that many places before the last one, nothing when there are fewer.</summary>
    private Operand Last(int before) => before < _operands.Count ? _operands[^(before + 1)] : default;

    private void Add(Operand operand)
    {
        // No command has more than six, only the texts of a line are many.
        if (_operands.Count < 20000) _operands.Add(operand);
    }

    private void Forget()
    {
        _operands.Clear();
        _text.Clear();
    }
}
