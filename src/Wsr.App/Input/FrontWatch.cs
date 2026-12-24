using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Model;

namespace Wsr.App.Input;

/// <summary>Why keys cannot reach the game.</summary>
internal enum KeyBarrier : byte
{
    None,
    /// <summary>It runs as administrator and this app does not. Windows throws our keys away and reports success.</summary>
    HigherRights,
    /// <summary>It was started with the Windows protection against keys that do not come from a real keyboard.</summary>
    Protected,
}

/// <summary>Knows which program is in front, which game runs, and whether our keys can reach it.</summary>
internal sealed unsafe class FrontWatch(IReadOnlyDictionary<string, Sim> games) : IDisposable
{
    private static readonly int OwnLevel = LevelOf(Kernel32.GetCurrentProcess());
    private IReadOnlyDictionary<string, Sim> _games = games;
    private uint _gameId;
    private nint _process;

    /// <summary>Other programs count as games from now on. The next look finds out which one is there.</summary>
    public void Know(IReadOnlyDictionary<string, Sim> known)
    {
        _games = known;
        Forget();
    }

    /// <summary>The game in front, None for anything else.</summary>
    public Sim Front { get; private set; }

    /// <summary>A window of this app is in front.</summary>
    public bool IsOurs { get; private set; }

    /// <summary>The game that was in front last and has not ended, also when the driver looks at something else.</summary>
    public Sim Game { get; private set; }

    /// <summary>Set when the game ends. 0 without a game, or when its protection does not let us wait for it: then its end is noticed with the next window that comes to the front.</summary>
    public nint GameEnd { get; private set; }

    /// <summary>Program name of the game without ".exe".</summary>
    public string GameName { get; private set; } = "";

    public KeyBarrier Barrier { get; private set; }

    /// <summary>The window in front belongs to a program with higher rights: hooks see nothing, so releases get lost.</summary>
    public bool Blind { get; private set; }

    /// <param name="window">The window in front, 0 = none.</param>
    public void Look(nint window)
    {
        const uint stillRunning = 259;
        InputApi.GetWindowThreadProcessId(window, out var id);
        IsOurs = id == Environment.ProcessId;
        if (_process != 0 && InputApi.GetExitCode(_process, out var code) && code != stillRunning) Forget();
        (Front, Blind) = id == 0 ? default : id == _gameId ? (Game, Barrier == KeyBarrier.HigherRights) : Meet(id);
    }

    /// <summary>This game runs, but it was not in front since we began to look: the driver has started us later, or he is looking at our window.</summary>
    public void Find(Sim game)
    {
        foreach (var name in _games.Keys.Where(name => _games[name] == game))
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                    if (Game == Sim.None) Meet((uint)process.Id);
    }

    /// <summary>Finds out which program this is. A game stays in mind until it ends.</summary>
    private (Sim Game, bool HigherRights) Meet(uint id)
    {
        const uint limited = 0x1000, wait = 0x100000, notYet = 258;
        var process = InputApi.OpenProcess(limited | wait, 0, id);
        if (process == 0) process = InputApi.OpenProcess(limited, 0, id);
        if (process == 0) return default;
        var higher = LevelOf(process) > OwnLevel;
        var name = NameOf(process);
        if (!_games.TryGetValue(name, out var game))
        {
            InputApi.CloseHandle(process);
            return (Sim.None, higher);
        }
        Forget();
        (_gameId, _process, Game, GameName) = (id, process, game, name);
        // Asked once: a protection against cheating may hand out a process without the right to wait for it.
        GameEnd = InputApi.WaitForSingleObject(process, 0) == notYet ? process : 0;
        Barrier = higher ? KeyBarrier.HigherRights : IsProtected(process) ? KeyBarrier.Protected : KeyBarrier.None;
        return (game, higher);
    }

    /// <summary>The game has ended.</summary>
    public void Forget()
    {
        if (_process != 0) InputApi.CloseHandle(_process);
        (_gameId, _process, GameEnd, Front, Game, GameName, Barrier) = (0, 0, 0, Sim.None, Sim.None, "", KeyBarrier.None);
    }

    private static string NameOf(nint process)
    {
        var path = stackalloc char[1024];
        uint length = 1024;
        return InputApi.QueryImageName(process, 0, path, ref length) ? Path.GetFileNameWithoutExtension(new string(path, 0, (int)length)) : "";
    }

    /// <summary>Windows' integrity level: 0x2000 for normal programs, 0x3000 for administrators. When Windows does not even let us look, it is higher than ours.</summary>
    private static int LevelOf(nint process)
    {
        const int integrity = 25, accessDenied = 5;
        if (!OpenToken(process, out var token)) return Marshal.GetLastPInvokeError() == accessDenied ? int.MaxValue : 0;
        // A pointer to a security id: revision, number of parts, six bytes, then the parts. The last part is the level.
        var label = stackalloc byte[128];
        var level = 0;
        if (InputApi.GetTokenInformation(token, integrity, label, 128, out _)) level = *(int*)(*(byte**)label + 4 + (*(byte**)label)[1] * 4);
        InputApi.CloseHandle(token);
        return level;
    }

    /// <summary>Known since autumn 2026. Older versions of Windows do not know the question and answer no.</summary>
    private static bool IsProtected(nint process)
    {
        const int tamperProtection = 53;
        if (!OpenToken(process, out var token)) return false;
        uint answer = 0;
        var known = InputApi.GetTokenInformation(token, tamperProtection, &answer, sizeof(uint), out _);
        InputApi.CloseHandle(token);
        return known && answer != 0;
    }

    private static bool OpenToken(nint process, out nint token)
    {
        const uint query = 8;
        return InputApi.OpenProcessToken(process, query, out token);
    }

    public void Dispose() => Forget();
}
