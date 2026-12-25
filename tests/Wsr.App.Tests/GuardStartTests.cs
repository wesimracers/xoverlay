using System.ComponentModel;
using System.Diagnostics;
using Wsr.App.Input;
using Wsr.App.Windows;
using Wsr.Core.Buttons;

namespace Wsr.App.Tests;

/// <summary>What the app starts is what it says, wherever it was started itself.</summary>
[Collection(Alone.Name)]
public sealed class GuardStartTests : IDisposable
{
    private readonly string _downloads = Directory.CreateTempSubdirectory("wsr-downloads").FullName, _before = Environment.CurrentDirectory;
    private readonly HashSet<int> _old = [.. Editors().Select(editor => editor.Id)];

    /// <summary>Many start the app from their downloads. There anybody may have put a program with the name of one of Windows.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_program_of_Windows_is_never_looked_for_among_the_downloads(bool byButton)
    {
        var strangers = AppContext.BaseDirectory.Replace(Path.Combine("tests", "Wsr.App.Tests"), Path.Combine("tools", "Wsr.Strangers"), StringComparison.Ordinal);
        foreach (var file in Directory.GetFiles(strangers, "Wsr.Strangers.*")) File.Copy(file, Path.Combine(_downloads, Path.GetFileName(file)));
        File.Copy(Path.Combine(strangers, "Wsr.Strangers.exe"), Path.Combine(_downloads, "notepad.exe"));
        var text = Path.Combine(_downloads, "report.txt");
        File.WriteAllText(text, "a report");
        Environment.CurrentDirectory = _downloads;
        if (byButton) Launcher.Start(new ButtonAction { Kind = ActionKind.Launch, Path = "notepad.exe", Arguments = $"\"{text}\"" }, problem => Assert.Equal("", problem));
        else WindowsDesktop.OpenFile(text);
        string[] files = [];
        Assert.True(SpinWait.SpinUntil(() => (files = [.. Started().Select(FileOf).OfType<string>()]).Length > 0, 15000));
        Assert.DoesNotContain(files, file => file.StartsWith(_downloads, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Null while Windows is still putting the program together, and when it is gone already.</summary>
    private static string? FileOf(Process editor)
    {
        try
        {
            return editor.MainModule?.FileName;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private static Process[] Editors() => Process.GetProcessesByName("notepad");

    private List<Process> Started() => [.. Editors().Where(editor => !_old.Contains(editor.Id))];

    public void Dispose()
    {
        Environment.CurrentDirectory = _before;
        foreach (var editor in Started())
        {
            editor.Kill();
            editor.WaitForExit();
        }
        Directory.Delete(_downloads, recursive: true);
    }
}
