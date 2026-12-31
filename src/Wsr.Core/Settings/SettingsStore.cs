using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>
/// Owns the settings. The settings screen changes <see cref="Master"/> on its own thread and then calls
/// <see cref="Commit"/>; everybody else reads <see cref="Current"/>, a copy that never changes. Every step can be undone.
/// The file follows within a second (<see cref="Flush"/>), so that dragging a slider does not write to the disk all the time.
/// </summary>
public sealed class SettingsStore
{
    private const int UndoSteps = 50;
    private readonly string _path;
    private readonly WholeSettings? _whole;
    private readonly LinkedList<byte[]> _undo = new();
    private readonly string _notRead = "";
    private readonly bool _outOfReach;
    private byte[] _saved;
    // private bool _unwritten;  // 261226-224151 CLA
    private bool _unwritten, _copyIsOld;  // 261226-224151 CLA
    private string _notSaved = "";
    private DateTime _written, _nextTry;
    private volatile AppSettings _current;

    /// <param name="whole">What else belongs into the file that he copies by hand. Null = only the settings.</param>
    // public SettingsStore(string folder)  // 261226-224151 CLA
    public SettingsStore(string folder, WholeSettings? whole = null)  // 261226-224151 CLA
    {
        // _path = Path.Combine(folder, "settings.json");  // 261226-224151 CLA
        (_path, _whole) = (Path.Combine(folder, WholeSettings.FileName), whole);  // 261226-224151 CLA
        var read = SafeFile.Read(_path, From);
        if (read is null && File.Exists(_path))
        {
            var kept = $"{_path}.unreadable-{DateTime.Now:yyMMdd-HHmmss}";
            try
            {
                File.Copy(_path, kept, overwrite: true);
                _notRead = $"Your settings could not be read, so the start values are used. The old file is kept as {Path.GetFileName(kept)}.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It may be perfectly good, and only out of reach for now.
                _outOfReach = true;
                _notRead = "Windows does not let this app read your settings, so it uses the start values and does not touch your file. Close other programs that may use it and start this app again.";
            }
        }
        Master = read ?? new AppSettings();
        _written = SafeFile.WrittenAt(_path) ?? SafeFile.NoFile;
        _saved = Bytes(Master);
        _current = Master.Copy();
    }

    public AppSettings Master { get; private set; }
    public AppSettings Current => _current;
    /// <summary>Shown on the Home page. Empty = all is well.</summary>
    public string Problem => _notSaved.Length > 0 ? _notSaved : _notRead;

    /// <summary>Raised on the calling thread with the new copy.</summary>
    public event Action<AppSettings>? Changed;

    /// <summary>Publishes and saves the changes. Changes that follow each other quickly count as one undo step when <paramref name="sameStep"/> is set.</summary>
    public void Commit(bool sameStep = false)
    {
        var now = Bytes(Master);
        if (now.AsSpan().SequenceEqual(_saved)) return;
        if (!sameStep || _undo.Count == 0)
        {
            _undo.AddLast(_saved);
            if (_undo.Count > UndoSteps) _undo.RemoveFirst();
        }
        // One step back must not ask the questions of the first start again.
        if (Master.General.FirstRunDone && !_current.General.FirstRunDone) ForgetSteps();
        Publish(now);
    }

    public void Undo()
    {
        if (_undo.Last is not { } last) return;
        _undo.RemoveLast();
        Master = JsonSerializer.Deserialize(last.Value, SettingsJson.Default.AppSettings)!;
        Publish(last.Value);
    }

    /// <summary>The file that he copies by hand, as it is now.</summary>
    public byte[] Whole() => _whole?.With(_saved) ?? _saved;

    /// <summary>What happened so far cannot be undone, for example placing the overlays at the first start.</summary>
    public void ForgetSteps() => _undo.Clear();

    /// <summary>Writes the file when something changed. Called about once per second and at the end.</summary>
    /// <param name="last">There is no later: do not wait for the next try.</param>
    public void Flush(bool last = false)
    {
        // if (!_unwritten || _outOfReach || (!last && DateTime.UtcNow < _nextTry)) return;  // 261226-224151 CLA
        if (_outOfReach || (!last && DateTime.UtcNow < _nextTry) || (!_unwritten && !_copyIsOld && _whole?.HasNews() != true)) return;  // 261226-224151 CLA
        try
        {
            if (_whole is not { IsCopy: false })
            {
            // SafeFile.Write(_path, _saved);  // 261226-224151 CLA
                if (_unwritten) SafeFile.Write(_path, _saved);  // 261226-224151 CLA
                _unwritten = false;
            }
            _whole?.Write(_saved);
            // _written = File.GetLastWriteTimeUtc(_path);  // 261226-224151 CLA
            _written = SafeFile.WrittenAt(_path) ?? SafeFile.NoFile;  // 261226-224151 CLA
            // (_unwritten, _notSaved) = (false, "");  // 261226-224151 CLA
            (_unwritten, _copyIsOld, _notSaved) = (false, false, "");  // 261226-224151 CLA
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("saving settings", error);
            _notSaved = "Windows does not let this app save your settings, so they will be lost when you close it. Is the drive full, or another program using the file?";
            _nextTry = DateTime.UtcNow.AddSeconds(10);
        }
    }

    /// <summary>Takes over what another Windows user or an editor wrote into the same file. Call it before changing something.</summary>
    public void ReloadIfNewer()
    {
        // The others may have let him go while his app runs: then Windows refuses to tell.
        if (_unwritten || SafeFile.WrittenAt(_path) is not { } written || written <= _written) return;
        if (SafeFile.Read(_path, From) is not { } read) return;
        _written = written;
        // It was this app itself, or somebody has saved it without a change: nothing to do, and he can still go back step by step.
        if (Bytes(read).AsSpan().SequenceEqual(_saved)) return;
        _copyIsOld = _whole is { IsCopy: true };
        Master = read;
        _saved = Bytes(Master);
        _undo.Clear();
        _current = Master.Copy();
        Changed?.Invoke(_current);
    }

    /// <summary>
    /// A newer version may have written a choice that this one does not know: when he goes back, or his own workshop takes a change out again. Only that one gets its start value.
    /// Without this he would lose all of his settings for it.
    /// </summary>
    internal static AppSettings? From(byte[] file)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                var settings = JsonSerializer.Deserialize(file, SettingsJson.Default.AppSettings);
                settings?.TakeEarlierSizes();
                // It is in every file from 0.1.0 on.
                if (file.AsSpan().IndexOf("\"columnSpace\""u8) < 0) settings?.TakeEarlierWidths();
                // And this from 0.2.0 on.
                if (file.AsSpan().IndexOf("\"clip\""u8) < 0) settings?.TakeEarlierInputs();
                return settings;
            }
            catch (JsonException fault) when (tries < 50 && JsonWithout.Value(file, fault.Path) is { } rest)
            {
                Log.Warn($"settings: this version cannot read {fault.Path}, so it has its start value");
                file = rest;
            }
        }
    }

    private void Publish(byte[] now)
    {
        _saved = now;
        _unwritten = true;
        _current = Master.Copy();
        Changed?.Invoke(_current);
    }

    /// <summary>The settings in this folder, for whoever has to look into them before the app begins. Null when there are none that can be read.</summary>
    internal static AppSettings? Read(string folder) => SafeFile.Read(Path.Combine(folder, WholeSettings.FileName), From);

    internal static void Write(string folder, AppSettings settings) => SafeFile.Write(Path.Combine(folder, WholeSettings.FileName), Bytes(settings), keepOld: false);

    internal static byte[] Bytes(AppSettings settings) => JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJson.Default.AppSettings);
}
