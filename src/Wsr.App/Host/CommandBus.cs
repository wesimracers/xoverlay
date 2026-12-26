using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>Carries commands to whoever is responsible. Any thread may send; a broken receiver never stops the others.</summary>
internal sealed class CommandBus
{
    private volatile Func<AppCommand, bool>[] _receivers = [];

    public void Add(Func<AppCommand, bool> receiver) => _receivers = [.. _receivers, receiver];

    public void Send(AppCommand command)
    {
        if (command.Kind == CommandKind.None) return;
        foreach (var receiver in _receivers)
        {
            try
            {
                if (receiver(command)) return;
            }
            catch (Exception error)
            {
                Log.Error($"command {command.Kind}", error);
            }
        }
    }
}
