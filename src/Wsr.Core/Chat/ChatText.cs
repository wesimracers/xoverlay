using System.Globalization;
using System.Text;

namespace Wsr.Core.Chat;

/// <summary>
/// Chat is written by strangers, and not all of them mean well. Every name and every text passes through here once before
/// it is shown or spoken: length, invisible and right-to-left tricks, look-alike letters, insults, links, noise. The app
/// runs without cultures, where .NET's own Unicode normalisation does nothing: what matters of it is written out here.
/// </summary>
/// <param name="ownWords">Further words the driver never wants to see. A star at the end or the start stands for anything.</param>
/// <param name="language">Of the voice, for the few words of our own that it says.</param>
public sealed class ChatText(IEnumerable<string> ownWords, string language)
{
    private const int LongestText = 500, LongestSpoken = 160, LongestName = 25, LongestSpokenName = 20, LongestPaid = 20;
    private const char Dot = '\u00B7';
    private const string OnlyPictures = "(emoji)";

    /// <summary>Insults in English, Portuguese and Spanish, with every letter moved by 13 places so that nobody has to read them here. Words that racers use are left out on purpose.</summary>
    private const string Insults =
        "*shpx* fuvg* ohyyfuvg* phag* ovgpu* nffubyr* nefrubyr* qvpxurnq* pbpx pbpxf pbpxfhpx* chffl* juber* fyhg fyhgf fyhggl snt sntf snttbg* avttre* avttn* ergneqrq encr encrq encvfg* xlf genaal* jnaxre* gjng* onfgneq* wvmm* cravf* cbea* uragnv* qvyqb* oybjwbo* uvgyre* anmv anmvf gvgf "
        + "pnenyu* cbeen sbqn* sbqre* sbqvq* sbqrh* sqc svyubqnchg* chgn* chgvau* ohprgn* obprgn* cvebpn* phmnb* ivnqb* ovpun ovpunf cnaryrve* neebzonq* zreqn* obfgn* inqvn* chaurgn* ergneqnq* pban pbanf "
        + "chgb* zvreqn* wbqre* wbqvq* wbqrgr* pbñb* cbyyn cbyynf iretn iretnf craqrw* pnoeba* znevpba* znevpn* tvyvcbyy* phyreb* puvatn* mbeen mbeenf znycnevq* uvwhrchg* uvwbqrchg* tbabeern* znznthri* sbyyne*";

    /// <summary>Programs that write into chats: worth seeing, never worth hearing.</summary>
    private static readonly HashSet<string> Bots = new(StringComparer.OrdinalIgnoreCase)
    {
        "nightbot", "streamelements", "streamlabs", "moobot", "fossabot", "wizebot", "sery_bot", "botrix", "botrixoficial", "soundalerts", "pretzelrocks", "kofistreambot",
    };

    private static readonly HashSet<string> LinkEndings = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "net", "org", "tv", "gg", "ly", "io", "be", "me", "co", "app", "live", "link", "info", "xyz", "uk", "de", "br", "pt", "es", "fr", "it", "nl", "ru", "eu", "shop", "store", "site", "online", "club",
    };

    /// <summary>Accented letters and those of other alphabets that look like a Latin one, each followed by the one it stands for. Not "ñ": "cono" is a traffic cone.</summary>
    private static readonly Dictionary<char, char> LooksLike = Pairs(
        "àaáaâaãaäaåaāaăaąaæaçcćcčcďdđdèeéeêeëeēeėeęeěeìiíiîiïiīiįiıiłlńnňnòoóoôoõoöoøoōoőoœoŕrřrśsşsšsßsťtùuúuûuüuūuůuűuųuýyÿyźzżzžz"
        + "аaвbсcеeёeнhіiїiјjкkмmоoрpѕsтtуyхx" + "αaβbεeηnιiκkνvοoρpτtυuχx" + "0o1i3e4a5s7t");

    /// <summary>Decorated letters that lie outside the regular blocks, each followed by the plain one.</summary>
    private static readonly Dictionary<char, char> Decorated = Pairs(
        "ℬBℰEℱFℋHℐIℒLℳMℛRℯeℊgℴoℭCℌHℑIℜRℨZℂCℍHℕNℙPℚQℝRℤZℎh" + "ᴀaʙbᴄcᴅdᴇeꜰfɢgʜhɪiᴊjᴋkʟlᴍmɴnᴏoᴘpǫqʀrꜱsᴛtᴜuᴠvᴡwʏyᴢz");

    /// <summary>By first letter, so that a flood of messages costs little.</summary>
    private readonly ILookup<char, HiddenWord> _hidden = Rules(Insults.Split(' ').Select(Moved).Concat(ownWords)).Where(word => word.Letters.All(char.IsLetter)).ToLookup(word => word.Letters[0]);
    /// <summary>Own words with more than letters in them, "gt2" or the name "troll_99". They are found as they are written, not in disguise.</summary>
    private readonly HiddenWord[] _exact = [.. Rules(ownWords).Where(word => !word.Letters.All(char.IsLetter))];

    /// <param name="AnyStart">Also in the middle of a word.</param>
    /// <param name="AnyEnd">Also as the beginning of a longer word.</param>
    private readonly record struct HiddenWord(string Letters, bool AnyStart, bool AnyEnd);

    private readonly (string Viewer, string Link, string LongNumber, string NotSent, string MaybeNotSent) _words = language.AsSpan(0, Math.Min(2, language.Length)) switch
    {
        "pt" => ("um espectador", "link", "um número longo", "não enviado", "talvez não enviado"),
        "es" => ("un espectador", "enlace", "un número largo", "no enviado", "quizá no enviado"),
        _ => ("a viewer", "link", "a long number", "", ""),
    };

    /// <summary>Turns a raw message into one that may be shown and spoken as it is.</summary>
    public ChatMessage Clean(ChatMessage raw)
    {
        var name = Hide(Plain(raw.Author, LongestName), out var badName);
        var text = Hide(ShortLinks(Plain(raw.Text, LongestText)), out var badText);
        var paid = Plain(raw.Paid, LongestPaid);
        var role = raw.Role | (Bots.Contains(raw.Author) ? ChatRole.Bot : 0);
        var silent = badText || (role & ChatRole.Bot) != 0 || raw.Mine || raw.Kind == ChatKind.System || text.StartsWith('!');
        if (name is "" or OnlyPictures && raw.Kind != ChatKind.System) name = "viewer";
        return raw with { Author = name, Text = text, Paid = paid, Room = Hide(Plain(raw.Room, LongestName), out _), Role = role, Spoken = silent ? "" : Sentence() };

        string Sentence()
        {
            var said = Say(Plain(raw.Spoken, LongestText), LongestSpoken);
            // What a service writes about a member or a raid already names the person.
            if (raw.Kind is ChatKind.Member or ChatKind.Raid) return badName ? "" : said;
            var who = badName ? _words.Viewer : SpokenName(name);
            return paid.Length > 0 ? said.Length > 0 ? $"{who}, {paid}: {said}" : $"{who}, {paid}" : said.Length > 0 ? $"{who}: {said}" : "";
        }
    }

    /// <summary>Takes the words that the driver has just added out of a message that was cleaned before.</summary>
    public ChatMessage HideAgain(ChatMessage clean)
    {
        var name = Hide(clean.Author, out var badName);
        var text = Hide(clean.Text, out var badText);
        return badName || badText ? clean with { Author = name, Text = text, Spoken = "" } : clean;
    }

    /// <summary>The driver's own answer, read back to him in full.</summary>
    public string ForVoice(string text) => Say(Plain(text, LongestText), LongestText);

    /// <summary>Why an answer was not sent. Our reasons are written in English: a voice of another language says only the fact.</summary>
    public string ForVoice(string trouble, bool certain) => _words.NotSent.Length == 0 ? ForVoice(trouble) : certain ? _words.NotSent : _words.MaybeNotSent;

    /// <summary>The driver's own answer: one line, and never longer than the service takes. What he sees is what is sent.</summary>
    /// <param name="cut">Not all of it fits.</param>
    public static string Outgoing(string text, int most, out bool cut)
    {
        text = Plain(text, int.MaxValue, keepPictures: true);
        cut = text.Length > most;
        if (!cut) return text;
        var space = text.LastIndexOf(' ', most);
        return text[..(space > most / 2 ? space : most - (char.IsHighSurrogate(text[most - 1]) ? 1 : 0))].TrimEnd();
    }

    // ---- letters ----

    private enum Sort : byte { Letter, Space, Mark, Picture, Nothing }

    /// <summary>One line of ordinary letters: no invisible ones, no reversed writing, no towers of accents, no noise, no pictures (the panel cannot draw them).</summary>
    internal static string Plain(string text, int most, bool keepPictures = false)
    {
        var plain = new StringBuilder(Math.Min(text.Length, most));
        Span<char> pair = stackalloc char[2];
        int last = ' ', same = 0, marks = 0;
        var pictures = false;
        foreach (var rune in text.AsSpan(0, Math.Min(text.Length, most)).EnumerateRunes())
        {
            var code = keepPictures ? rune.Value : Undecorated(rune.Value);
            var sort = SortOf(code);
            if (sort == Sort.Nothing) continue;
            if (sort == Sort.Mark && ++marks > 2) continue;
            if (sort != Sort.Mark) marks = 0;
            if (sort == Sort.Picture)
            {
                pictures = true;
                if (!keepPictures) sort = Sort.Space;
            }
            if (sort == Sort.Space) code = ' ';
            same = code == last ? same + 1 : 1;
            last = code;
            // Digits stay: "1000" and "10000" are not the same.
            if (code == ' ' ? same > 1 || plain.Length == 0 : same > 3 && code is < '0' or > '9') continue;
            plain.Append(pair[..new Rune(code).EncodeToUtf16(pair)]);
        }
        if (plain.Length > 0 && plain[^1] == ' ') plain.Length--;
        return plain.Length > 0 ? plain.ToString() : pictures ? OnlyPictures : "";
    }

    private static Sort SortOf(int code) => code switch
    {
        // Letters made to be invisible, and the braille cell without dots.
        0x3164 or 0x115F or 0x1160 or 0xFFA0 or 0x2800 => Sort.Space,
        // Loose accents, stacked by the hundred to paint over other lines, and the switches that turn letters into pictures.
        (>= 0x300 and <= 0x36F) or (>= 0x1AB0 and <= 0x1AFF) or (>= 0x1DC0 and <= 0x1DFF) or (>= 0x20D0 and <= 0x20FF) or (>= 0xFE00 and <= 0xFE2F) or 0xFFFD => Sort.Nothing,
        _ => CharUnicodeInfo.GetUnicodeCategory(code) switch
        {
            UnicodeCategory.Control or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator => Sort.Space,
            UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate => Sort.Nothing,
            UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark => Sort.Mark,
            UnicodeCategory.OtherSymbol => code < 0x2000 ? Sort.Letter : Sort.Picture,
            UnicodeCategory.ModifierSymbol => code < 0x300 ? Sort.Letter : Sort.Nothing,
            _ => Sort.Letter,
        },
    };

    /// <summary>Plain letters for the decorated ones people like in names: mathematical, full-width, in circles and squares.</summary>
    private static int Undecorated(int code) => code switch
    {
        >= 0xFF01 and <= 0xFF5E => code - 0xFEE0,
        >= 0x1D400 and <= 0x1D6A3 => Letter((code - 0x1D400) % 52),
        >= 0x1D7CE and <= 0x1D7FF => '0' + ((code - 0x1D7CE) % 10),
        >= 0x24B6 and <= 0x24E9 => Letter(code - 0x24B6),
        >= 0x1F130 and <= 0x1F149 => 'A' + code - 0x1F130,
        >= 0x1F150 and <= 0x1F169 => 'A' + code - 0x1F150,
        >= 0x1F170 and <= 0x1F189 => 'A' + code - 0x1F170,
        _ => code < 0x10000 && Decorated.TryGetValue((char)code, out var plain) ? plain : code,
    };

    private static int Letter(int index) => index < 26 ? 'A' + index : 'a' + index - 26;

    private static Dictionary<char, char> Pairs(string pairs) => Enumerable.Range(0, pairs.Length / 2).ToDictionary(i => pairs[2 * i], i => pairs[(2 * i) + 1]);

    // ---- insults ----

    private static string Moved(string word) => string.Concat(word.Select(letter => char.IsAsciiLetterLower(letter) ? (char)('a' + ((letter - 'a' + 13) % 26)) : letter));

    private static char Fold(char letter) => LooksLike.GetValueOrDefault(char.ToLowerInvariant(letter), char.ToLowerInvariant(letter));

    private static IEnumerable<HiddenWord> Rules(IEnumerable<string> words) =>
        words.Select(word => string.Concat(word.Trim().Select(Fold))).Where(word => word.Trim('*').Length > 1).Select(word => new HiddenWord(word.Trim('*'), word[0] == '*', word[^1] == '*'));

    /// <summary>Puts dots into insults. Written with other letters, with digits, stretched or spaced out they are still found.</summary>
    private string Hide(string text, out bool found)
    {
        var folded = new char[text.Length];
        char[]? hidden = null;
        if (_exact.Length > 0) FindExact();
        for (var i = 0; i < folded.Length; i++)
        {
            var followed = i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]);
            var letter = Fold(text[i] switch { '$' when followed => 's', '!' when followed && i > 0 => 'i', '@' when i > 0 && char.IsLetterOrDigit(text[i - 1]) => 'a', var other => other });
            folded[i] = char.IsLetter(letter) ? letter : ' ';
        }
        var single = new List<int>();
        for (var from = 0; from < folded.Length;)
        {
            if (folded[from] == ' ')
            {
                from++;
                continue;
            }
            var to = from + 1;
            while (to < folded.Length && folded[to] != ' ') to++;
            if (Find(folded.AsSpan(from, to - from), wholeWord: true).Length > 0) Cover((0, to - from), at => from + at);
            if (to - from == 1) single.Add(from);
            else Spaced();
            from = to;
        }
        Spaced();
        found = hidden is not null;
        return hidden is null ? text : new string(hidden);

        void FindExact()
        {
            for (var i = 0; i < folded.Length; i++) folded[i] = Fold(text[i]);
            foreach (var word in _exact)
                for (int from = 0, length = word.Letters.Length; folded.AsSpan(from).IndexOf(word.Letters) is >= 0 and var next; from += next + 1)
                    if ((word.AnyStart || !IsPartOfWord(from + next - 1)) && (word.AnyEnd || !IsPartOfWord(from + next + length))) Cover((from + next, length), at => at);
        }

        bool IsPartOfWord(int at) => at >= 0 && at < folded.Length && char.IsLetterOrDigit(folded[at]);

        // "f u c k" and "f.u.c.k": single letters one after the other are read as one word.
        void Spaced()
        {
            if (single.Count > 2)
            {
                var places = single.ToArray();
                if (Find(string.Concat(places.Select(place => folded[place])), wholeWord: false) is { Length: > 0 } match) Cover(match, at => places[at]);
            }
            single.Clear();
        }

        void Cover((int From, int Length) match, Func<int, int> place)
        {
            hidden ??= text.ToCharArray();
            for (var i = 1; i < match.Length; i++) hidden[place(match.From + i)] = Dot;
        }
    }

    private (int From, int Length) Find(ReadOnlySpan<char> word, bool wholeWord)
    {
        for (var from = 0; from < word.Length; from++)
            foreach (var hidden in _hidden[word[from]])
                if ((!wholeWord || from == 0 || hidden.AnyStart) && Match(word[from..], hidden.Letters) is > 0 and var length && (!wholeWord || hidden.AnyEnd || from + length == word.Length)) return (from, length);
        return default;
    }

    /// <summary>Length of the match at the start, 0 for none. Letters may be stretched ("fuuuck") but never missing ("Niger").</summary>
    private static int Match(ReadOnlySpan<char> word, ReadOnlySpan<char> letters)
    {
        var length = 0;
        while (letters.Length > 0)
        {
            var need = Run(letters, letters[0]);
            var have = Run(word[length..], letters[0]);
            if (have < need) return 0;
            length += have;
            letters = letters[need..];
        }
        return length;
    }

    private static int Run(ReadOnlySpan<char> text, char letter) => text.IndexOfAnyExcept(letter) is >= 0 and var end ? end : text.Length;

    // ---- links ----

    /// <summary>A link nobody can click while driving takes half the panel: its site is enough.</summary>
    private static string ShortLinks(string text)
    {
        if (!text.Contains('.')) return text;
        var words = text.Split(' ');
        for (var i = 0; i < words.Length; i++)
            if (IsLink(words[i])) words[i] = Site(words[i]).ToString();
        return string.Join(' ', words);
    }

    private static bool IsLink(ReadOnlySpan<char> word)
    {
        if (word.Contains("://", StringComparison.Ordinal) || word.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) return true;
        var site = Site(word);
        return site.LastIndexOf('.') is > 0 and var dot && LinkEndings.GetAlternateLookup<ReadOnlySpan<char>>().Contains(site[(dot + 1)..]);
    }

    private static ReadOnlySpan<char> Site(ReadOnlySpan<char> link)
    {
        if (link.IndexOf("://", StringComparison.Ordinal) is >= 0 and var scheme) link = link[(scheme + 3)..];
        if (link.IndexOfAny('/', '?', '#') is >= 0 and var end) link = link[..end];
        return (link.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? link[4..] : link).Trim(".,;:!()'\"");
    }

    // ---- voice ----

    private string Say(string text, int most)
    {
        if (text == OnlyPictures) return "";
        var said = new StringBuilder();
        string last = "";
        var times = 0;
        foreach (var piece in text.Split(' '))
        {
            var word = IsLink(piece) ? _words.Link : LongestNumber(piece) > 6 ? _words.LongNumber : Speakable(piece);
            if (word.Length == 0) continue;
            times = word.Equals(last, StringComparison.OrdinalIgnoreCase) ? times + 1 : 1;
            last = word;
            if (times > 2) continue;
            if (said.Length + word.Length >= most) break;
            if (said.Length > 0) said.Append(' ');
            said.Append(word);
        }
        return said.ToString();
    }

    private static int LongestNumber(string word)
    {
        int longest = 0, now = 0;
        foreach (var letter in word)
        {
            now = char.IsDigit(letter) ? now + 1 : 0;
            longest = Math.Max(longest, now);
        }
        return longest;
    }

    /// <summary>Only what a voice can say: no emoticons, no names of emoji, no capitals (they are spelled out), nothing that a voice engine takes for a command.</summary>
    private static string Speakable(string word)
    {
        if (word is [':' or ';' or '=', ..] && (word.Length <= 3 || word[^1] == ':')) return "";
        var letters = word.Count(char.IsLetter);
        if (letters > 3 && word.All(letter => !char.IsLower(letter))) word = word.ToLowerInvariant();
        var spoken = new StringBuilder(word.Length);
        foreach (var letter in word)
        {
            if (char.IsLetterOrDigit(letter) || char.IsSurrogate(letter) || char.GetUnicodeCategory(letter) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark || ".,!?':;%€$£+-/".Contains(letter)) spoken.Append(letter);
            else if (letter == '_') spoken.Append(' ');
        }
        return letters > 0 || word.Any(char.IsDigit) ? spoken.ToString().Trim() : "";
    }

    /// <summary>"mark_racing_2847" becomes "mark racing". A name that no voice could say becomes "a viewer".</summary>
    private string SpokenName(string name)
    {
        var spoken = new StringBuilder(name.Length);
        foreach (var letter in name)
        {
            if (char.IsLetterOrDigit(letter)) spoken.Append(letter);
            else if (letter is '_' or '-' or '.' or ' ' && spoken.Length > 0 && spoken[^1] != ' ') spoken.Append(' ');
        }
        var words = spoken.ToString().TrimEnd(' ', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return words.Length is < 2 or > LongestSpokenName || words.Count(letter => letter < 0x250 && char.IsLetter(letter)) < 2 ? _words.Viewer : words;
    }
}
