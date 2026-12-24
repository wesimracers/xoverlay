using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>The setup lab as a part of the app. It has no thread and no connection of its own: the race thread hands over what happens, and the worker thinks.</summary>
internal sealed class SetupService(SetupLab lab) : IAppService
{
    public string Name => "Setup";

    public ServiceState State
    {
        get
        {
            var (health, text) = lab.State;
            return new ServiceState((ServiceHealth)health, text);
        }
    }

    public void Apply(AppSettings settings) => lab.Apply(settings.SetupLab);

    public bool Handle(AppCommand command) => lab.Handle(command);

    public void Dispose()
    {
    }
}
