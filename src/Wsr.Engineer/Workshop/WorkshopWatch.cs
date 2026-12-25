namespace Wsr.Engineer.Workshop;

/// <summary>
/// Looks on while somebody else works in the source. In the folder of the workshop he may write there and nowhere else: not in the tools, not in the changes of before, and not in what the
/// tools have built, because the next build would take some of that for an order.
/// </summary>
public sealed class WorkshopWatch : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly string _root;
    private volatile string _first = "";

    /// <param name="source">The folder of the source, in that of the workshop.</param>
    public WorkshopWatch(string source)
    {
        _root = Path.GetDirectoryName(source)!;
        _watcher = new FileSystemWatcher(_root) { IncludeSubdirectories = true, InternalBufferSize = 64 << 10, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
        _watcher.Created += (_, change) => Look(change.FullPath);
        _watcher.Changed += (_, change) => Look(change.FullPath);
        _watcher.Deleted += (_, change) => Look(change.FullPath);
        _watcher.Renamed += (_, change) =>
        {
            Look(change.OldFullPath);
            Look(change.FullPath);
        };
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>The first place where he has written although he may not. Empty = none.</summary>
    public string First => _first;

    public void Dispose() => _watcher.Dispose();

    private void Look(string place)
    {
        var file = Path.GetRelativePath(_root, place).Replace('\\', '/');
        var isHis = file == WorkshopDesk.Source || (file.StartsWith(WorkshopDesk.Source + "/", StringComparison.Ordinal) && !SourceFolder.IsBuilt(file));
        // The app writes down meanwhile what is going on.
        if (!isHis && !file.StartsWith(WorkshopDesk.MemoryFile, StringComparison.Ordinal) && _first.Length == 0) _first = file;
    }
}
