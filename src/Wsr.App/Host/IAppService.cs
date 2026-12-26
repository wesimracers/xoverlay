using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <param name="Text">One short sentence for the user, in plain words: what is going on and what to do.</param>
internal sealed record ServiceState(Health Health, string Text)
{
    /// <summary>Which of several parts of the service says it. Empty = the service itself.</summary>
    public string Who { get; init; } = "";
    public static readonly ServiceState Off = new(Health.Off, "Off");
}

/// <summary>
/// A part of the app that can be switched on and off on its own: buttons, engineer, chat, protection, web pages. When it
/// is off it owns nothing: no thread, no timer, no hook, no connection. A failure inside stays inside.
/// </summary>
internal interface IAppService : IDisposable
{
    string Name { get; }

    ServiceState State { get; }

    /// <summary>Title of its page in the settings, for a click on its state on Home.</summary>
    string Page => Name;

    /// <summary>New settings, on the window thread. Starts, stops or adapts; must return quickly.</summary>
    void Apply(AppSettings settings);

    /// <summary>Once per second on the window thread, for things nobody else notices. Must be quick.</summary>
    void Check()
    {
    }

    /// <summary>It works with every picture of the game now. When no part does, the race thread looks only now and then.</summary>
    bool NeedsEveryFrame => false;

    /// <summary>A command from a button, the tray or a page. Any thread. True when this service took care of it.</summary>
    bool Handle(AppCommand command);
}
