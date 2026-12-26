using System.Globalization;
using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Knowledge;

/// <summary>
/// What the AI of his engineer looks for and knows: AGENTS.md in the folder "ai" beside his settings. The app brings the first text along, and he may change every word of it. As long as he has not, a new version of the app
/// brings its new text; afterwards his stays, and the new one waits beside it. Any thread.
/// </summary>
/// <param name="folder">Empty = there is no file, only the text of the app.</param>
public sealed class AiBook(string folder = "")
{
    public const string Folder = "ai", FileName = "AGENTS.md";
    /// <summary>Characters. All of it goes along with every question.</summary>
    public const int Most = 60_000;
    private const string Newer = "AGENTS-new.md", FromBackup = "AGENTS-from-backup.md", Came = "came-with-the-app.md", Remark = "<!--", RemarkEnd = "-->";
    private const int LargestFile = 1 << 20;
    private const long LookEvery = 500;     // milliseconds
    private readonly Lock _use = new();
    private readonly string _file = folder.Length == 0 ? "" : Path.Combine(folder, FileName);
    private (DateTime Written, long Length, string Text, string Problem) _known = (default, -1, "", "");
    private long _lookedAt = long.MinValue;

    /// <summary>The text of this version of the app, with the remark for the driver at its top.</summary>
    public static string Original { get; } = ReadOriginal();

    private static string ReadOriginal()
    {
        using var file = new StreamReader(typeof(AiBook).Assembly.GetManifestResourceStream(FileName)!);
        return Plain(file.ReadToEnd());
    }

    private static string Plain(string text) => text.ReplaceLineEndings("\n").Trim();

    /// <summary>Without the remark at the top, which is for him alone.</summary>
    public static string ForTheAi(string text)
    {
        text = Plain(text);
        return text.StartsWith(Remark, StringComparison.Ordinal) && text.IndexOf(RemarkEnd, StringComparison.Ordinal) is > 0 and var end ? text[(end + RemarkEnd.Length)..].Trim() : text;
    }

    /// <summary>What goes along with every question. When his file is empty, too long or cannot be read it is the text of the app, see <see cref="Problem"/>.</summary>
    public string Text => Look() is { Problem.Length: 0, Text.Length: > 0 } known ? known.Text : ForTheAi(Original);

    /// <summary>Why the engineer does not get what stands in the file. Empty when he does.</summary>
    public string Problem => Look().Problem;

    /// <summary>He has changed something in it.</summary>
    public bool IsHis => folder.Length > 0 && Text != ForTheAi(Original);

    /// <summary>A newer version of the app has another text, and his has stayed.</summary>
    public bool HasNewer => folder.Length > 0 && File.Exists(Beside(Newer));

    /// <summary>What a backup has brought, empty = nothing. A backup lies where others may get at it, and this text goes into every talk, so it waits for his yes.</summary>
    public string Waiting
    {
        get
        {
            try
            {
                return folder.Length > 0 && File.Exists(Beside(FromBackup)) ? ForTheAi(Read(Beside(FromBackup))) : "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return "";
            }
        }
    }

    /// <summary>When the app starts: puts the file there, or the new text into it when he has never changed the old one. It never throws.</summary>
    public void Prepare()
    {
        if (folder.Length == 0) return;
        try
        {
            lock (_use)
            {
                var came = File.Exists(Beside(Came)) ? Plain(Read(Beside(Came))) : "";
                if (File.Exists(_file) && Plain(Read(_file)) is var his && his != Original)
                {
                    if (his == came) Write(_file, Original);
                    else if (came != Original) Write(Beside(Newer), Original);
                }
                else if (!File.Exists(_file)) Write(_file, Original);
                if (came != Original) Write(Beside(Came), Original);
                _lookedAt = long.MinValue;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("the text for the AI", error);
        }
    }

    /// <summary>The file for his editor, there in any case.</summary>
    public string ToChange()
    {
        if (folder.Length > 0 && !File.Exists(_file)) Write(_file, Original);
        return _file;
    }

    /// <summary>The text of the app again. His own is kept beside it under the time of now.</summary>
    /// <returns>What did not work, for the driver. Empty = it did.</returns>
    public string TakeOriginal() => Take(Original, Newer);

    /// <summary>His own stays, and nobody speaks of the new one any more.</summary>
    public string KeepHis() => Try(() => File.Delete(Beside(Newer)));

    /// <summary>He has read what the backup has brought.</summary>
    public string Answer(bool isWanted) => isWanted ? Take(Read(Beside(FromBackup)), FromBackup) : Try(() => File.Delete(Beside(FromBackup)));

    /// <summary>The files have come out of a backup: another text than the one of before waits until he has said yes.</summary>
    /// <param name="before">What went to the AI on this PC, see <see cref="Text"/>, and the whole file.</param>
    public void AskAgain(string before)
    {
        if (folder.Length == 0 || !File.Exists(_file)) return;
        lock (_use)
        {
            var now = Read(_file);
            if (ForTheAi(now) is var text && text != ForTheAi(before) && text != ForTheAi(Original)) Write(Beside(FromBackup), now);
            if (now != before) Write(_file, before.Length > 0 ? before : Original);
            _lookedAt = long.MinValue;
        }
    }

    /// <summary>All of the file, empty when there is none.</summary>
    public string Whole() => folder.Length > 0 && File.Exists(_file) ? Read(_file) : "";

    private string Take(string text, string from) => Try(() =>
    {
        if (File.Exists(_file) && Plain(Read(_file)) != Original) File.Copy(_file, Beside($"AGENTS-{DateTime.Now.ToString("yyMMdd-HHmmss", CultureInfo.InvariantCulture)}.md"), overwrite: true);
        Write(_file, text);
        File.Delete(Beside(from));
    });

    private string Try(Action job)
    {
        try
        {
            lock (_use)
            {
                job();
                _lookedAt = long.MinValue;
            }
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("writing the text for the AI", error);
            return $"{FileName} cannot be written right now. Close it in other programs and try again.";
        }
    }

    private (DateTime Written, long Length, string Text, string Problem) Look()
    {
        if (folder.Length == 0) return _known;
        lock (_use)
        {
            var now = Environment.TickCount64;
            if (_lookedAt != long.MinValue && now - _lookedAt < LookEvery) return _known;
            _lookedAt = now;
            try
            {
                var file = new FileInfo(_file);
                if (!file.Exists) return _known = (default, -1, "", "");
                if (file.LastWriteTimeUtc == _known.Written && file.Length == _known.Length) return _known;
                var text = file.Length > LargestFile ? "" : ForTheAi(Read(_file));
                var problem = file.Length > LargestFile || text.Length > Most ? $"{FileName} is longer than {Most / 1000},000 characters. Your engineer works with the text of the app until it is shorter." : "";
                return _known = (file.LastWriteTimeUtc, file.Length, problem.Length > 0 ? "" : text, problem);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // An editor is just saving it. What was known holds until the next look.
                return _known;
            }
        }
    }

    private string Beside(string name) => Path.Combine(folder, name);

    private static string Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static void Write(string file, string text) => SafeFile.Write(file, Encoding.UTF8.GetBytes(Plain(text).ReplaceLineEndings() + Environment.NewLine), keepOld: false);
}
