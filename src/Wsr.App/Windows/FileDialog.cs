using Wsr.App.Native;

namespace Wsr.App.Windows;

/// <summary>
/// Windows' own dialog to choose one file or one folder. It brings add-ons of other programs into this one, so it is opened
/// only when the user asks for it in the settings window. Needs the window thread.
/// </summary>
internal sealed unsafe class FileDialog : IDisposable
{
    private const int Cancelled = unchecked((int)0x800704C7);
    private static readonly Guid OpenDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), Face = new("D57C7288-D4AD-4768-BE02-9D969532D960");
    private readonly nint _dialog = Com.Create(OpenDialog, Face);

    /// <param name="filter">"Setups|*.sto;*.svm", more of them after another "|". Empty = a folder is wanted.</param>
    public void Prepare(string title, string filter)
    {
        const uint folders = 0x20, onDisk = 0x40, mustExist = 0x1000 | 0x800, notInRecentList = 0x02000000;
        uint options;
        Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(_dialog, 10))(_dialog, &options));
        Com.Check(((delegate* unmanaged<nint, uint, int>)Com.Method(_dialog, 9))(_dialog, options | onDisk | mustExist | notInRecentList | (filter.Length == 0 ? folders : 0)));
        fixed (char* text = title) Com.Check(((delegate* unmanaged<nint, char*, int>)Com.Method(_dialog, 17))(_dialog, text));
        if (filter.Length == 0) return;
        // "Name|pattern" becomes two texts one after the other, each with a zero at its end.
        fixed (char* text = filter.Replace('|', '\0'))
        {
            var parts = filter.Split('|');
            var pairs = stackalloc char*[parts.Length];
            for (int i = 0, at = 0; i < parts.Length; at += parts[i++].Length + 1) pairs[i] = text + at;
            Com.Check(((delegate* unmanaged<nint, uint, char**, int>)Com.Method(_dialog, 4))(_dialog, (uint)parts.Length / 2, pairs));
        }
    }

    /// <summary>Waits for the user, while the other windows of this thread go on working. Null when he changed his mind.</summary>
    public string? Show(nint owner)
    {
        var answer = ((delegate* unmanaged<nint, nint, int>)Com.Method(_dialog, 3))(_dialog, owner);
        if (answer == Cancelled) return null;
        Com.Check(answer);
        nint item = 0, name = 0;
        try
        {
            Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(_dialog, 20))(_dialog, &item));
            const uint pathOnDisk = 0x80058000;
            Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(item, 5))(item, pathOnDisk, &name));
            return new string((char*)name);
        }
        finally
        {
            Com.CoTaskMemFree(name);
            Com.Release(item);
        }
    }

    /// <summary>Closes the open dialog as if the user had cancelled it.</summary>
    public void Close() => ((delegate* unmanaged<nint, int, int>)Com.Method(_dialog, 23))(_dialog, Cancelled);

    public void Dispose() => Com.Release(_dialog);
}
