using Wsr.App.Native;
using Wsr.Core.Doctor;
using Wsr.Core.History;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// The switch "Debug" on the page General: brings the book that keeps everything together with the game, the screen and the buttons. In the list of services it
/// stands first, so that it sees every command before somebody takes it.
/// </summary>
internal sealed class DebugService : IAppService
{
    private readonly DebugBook _book;

    public DebugService(DebugBook book, RaceLoop loop, OverlayHost overlays)
    {
        _book = book;
        Func<IReadOnlyList<ShownText>> screen = () => overlays.Shown(everything: true);
        loop.WatchGame((game, news) =>
        {
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            book.Look(game, news);
            Note(began);
        });
        loop.Watch(race =>
        {
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            book.Follow(race, screen);
            Note(began);
        });
    }

    /// <summary>For <see cref="DebugBook.Link"/>.</summary>
    public static bool Link(string from, string to) => Kernel32.CreateHardLink(to, from, 0) != 0;

    private static double _worst;
    private static void Note(long began) => _worst = Math.Max(_worst, System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
    public static double Worst()
    {
        var worst = _worst;
        _worst = 0;
        return worst;
    }

    public string Name => "Debug";
    public string Page => "General";

    /// <summary>In the menu and on Home it has a line of its own.</summary>
    public ServiceState State { get; } = ServiceState.Off with { Text = "" };

    public bool NeedsEveryFrame => _book.IsOn;

    public void Apply(AppSettings settings)
    {
        const int leastMb = 100;
        _book.Set(settings.Limits.Debug, Math.Max(leastMb, settings.Limits.DebugMaxMb));
    }

    /// <summary>What he asks with a button belongs to the talk like what he says.</summary>
    public bool Handle(AppCommand command)
    {
        if (_book.IsOn && command is { Kind: not CommandKind.Talk, Released: false }) _book.Say("YOU", $"(button: {command})");
        return false;
    }

    public void Dispose() => _book.Dispose();
}
