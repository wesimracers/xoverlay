using System.Runtime.InteropServices;
using Wsr.App.Games;
using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.Core.Knowledge;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;

namespace Wsr.App.Tools;

/// <summary>For whoever writes an add-on: runs it once and says where its files would go. Started with --try-shop and the folder of the add-on.</summary>
internal static partial class TryShop
{
    /// <param name="own">The folder of this Windows user.</param>
    public static int Run(string folder, string own)
    {
        FindConsole();
        if (!Directory.Exists(folder))
        {
            Console.WriteLine($"There is no folder {folder}.");
            return 1;
        }
        Log.Written += Console.WriteLine;
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };
        var lab = new SetupLab(new KnowledgeStore(Path.Combine(own, "knowledge"), RunAtOnce.Instance), new CarLibrary(), RunAtOnce.Instance);
        using var shops = SetupService.Shops(new UserFolders(Program.IsTest ? own : ""), own, LmuGame.FindUserData, RunAtOnce.Instance, new SecretStore(own), () => lab.Tracks);
        try
        {
            return shops.TryAsync(folder, Console.WriteLine, stop.Token).GetAwaiter().GetResult() ? 0 : 1;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Stopped.");
            return 1;
        }
    }

    /// <summary>This program has no console of its own. When nobody listens through a pipe, it writes into the one it was started from.</summary>
    public static void FindConsole()
    {
        const int output = -11;
        const uint ofParent = uint.MaxValue;
        if (GetStdHandle(output) is 0 or -1) AttachConsole(ofParent);
    }

    [LibraryImport("kernel32")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32")]
    private static partial int AttachConsole(uint process);
}
