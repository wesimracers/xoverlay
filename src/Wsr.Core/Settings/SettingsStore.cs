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
    private readonly LinkedList<byte[]> _undo = new();
    private byte[] _saved;
    private bool _unwritten;
    private DateTime _written;
    private volatile AppSettings _current;

    public SettingsStore(string folder)
    {
        _path = Path.Combine(folder, "settings.json");
        var read = SafeFile.Read(_path, bytes => JsonSerializer.Deserialize(bytes, SettingsJson.Default.AppSettings));
        if (read is null && File.Exists(_path))
        {
            var kept = $"{_path}.unreadable-{DateTime.Now:yyMMdd-HHmmss}";
            File.Copy(_path, kept, overwrite: true);
            Problem = $"Your settings could not be read, so the start values are used. The old file is kept as {Path.GetFileName(kept)}.";
        }
        Master = read ?? new AppSettings();
        _written = File.GetLastWriteTimeUtc(_path);
        _saved = Bytes(Master);
        _current = Master.Copy();
    }

    public AppSettings Master { get; private set; }
    public AppSettings Current => _current;
    /// <summary>Shown on the Home page until the user has seen it. Empty = all is well.</summary>
    public string Problem { get; } = "";
    public bool CanUndo => _undo.Count > 0;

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

    /// <summary>What happened so far cannot be undone, for example placing the overlays at the first start.</summary>
    public void ForgetSteps() => _undo.Clear();

    /// <summary>Replaces everything, for example after an import. Can be undone.</summary>
    public void Replace(AppSettings settings)
    {
        Master = settings;
        Commit();
    }

    /// <summary>Writes the file when something changed. Called about once per second and at the end.</summary>
    public void Flush()
    {
        if (!_unwritten) return;
        _unwritten = false;
        try
        {
            SafeFile.Write(_path, _saved);
            _written = File.GetLastWriteTimeUtc(_path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("saving settings", error);
        }
    }

    /// <summary>Takes over what another Windows user or an editor wrote into the same file. Call it before changing something.</summary>
    public void ReloadIfNewer()
    {
        if (_unwritten || File.GetLastWriteTimeUtc(_path) <= _written) return;
        if (SafeFile.Read(_path, bytes => JsonSerializer.Deserialize(bytes, SettingsJson.Default.AppSettings)) is not { } read) return;
        _written = File.GetLastWriteTimeUtc(_path);
        Master = read;
        _saved = Bytes(Master);
        _undo.Clear();
        _current = Master.Copy();
        Changed?.Invoke(_current);
    }

    private void Publish(byte[] now)
    {
        _saved = now;
        _unwritten = true;
        _current = Master.Copy();
        Changed?.Invoke(_current);
    }

    private static byte[] Bytes(AppSettings settings) => JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJson.Default.AppSettings);
}
