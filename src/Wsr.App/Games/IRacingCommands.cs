using System.Runtime.InteropServices;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;

namespace Wsr.App.Games;

/// <summary>The one place from which anything is ever sent to a game.</summary>
internal static partial class GameMail
{
    private const nint Everybody = 0xFFFF;
    private static readonly uint Number = User32.RegisterWindowMessage(GameMessage.Name);

    /// <summary>Returns at once. Windows drops the message without a word when the game runs as administrator and we do not.</summary>
    public static void Send(GameMessage message) => SendNotifyMessage(Everybody, Number, message.Command, message.Amount);

    [LibraryImport("user32", EntryPoint = "SendNotifyMessageW")]
    private static partial int SendNotifyMessage(nint window, uint message, nuint w, nint l);
}

/// <summary>Sets fuel, tyres and repairs for the next stop in iRacing. One order after the other; the newest is the last word.</summary>
internal sealed class IRacingPitCommands(RaceLoop loop) : IPitCommands
{
    /// <summary>Milliseconds between two looks at the game, a little more than one of its rows.</summary>
    private const int Pause = 20;
    private Task _last = Task.CompletedTask;

    public bool Supported => loop.Status.Sim == Sim.IRacing;

    public async Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop)
    {
        if (!Supported) return PitOrderResult.NotSupported;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Interlocked.Exchange(ref _last, done.Task).ConfigureAwait(false);
        try
        {
            var tank = await loop.AskAsync(static race => race.Info.PlayerCar.TankLitres, stop).ConfigureAwait(false);
            float? litres = order.FuelLitres is { } wanted && !float.IsNaN(wanted) ? float.MinNumber(wanted, tank) : null;
            var dialog = new PitDialog(litres, order.Services, order.TyreIndex, () => loop.AskAsync(PitState.Of, stop), GameMail.Send, () => Task.Delay(Pause, stop));
            return await dialog.RunAsync(stop).ConfigureAwait(false) switch
            {
                PitSet.Done => PitOrderResult.Done,
                PitSet.NotNow => PitOrderResult.NotNow,
                _ => PitOrderResult.NotAccepted,
            };
        }
        finally
        {
            done.SetResult();
        }
    }
}

/// <summary>
/// Switches iRacing's own telemetry file on and off the way the driver has chosen, or when he presses the button for it, and
/// deletes the files it asked for after some days.
/// </summary>
internal sealed class IRacingTelemetry(IRacingReader reader, IWorker worker, Action<Action> post, string folder) : IAppService
{
    private readonly FileSwitch _switch = new();
    private readonly OwnFiles _own = new(IbtFiles.UsualPlace, Path.Combine(folder, "telemetry-files.txt"));
    private RecordWhen _when = RecordWhen.Never;
    private DateTime _askedAt;
    private bool _isNoted, _isExplained;
    private volatile string? _whyNot;

    public string Name => "iRacing's telemetry files";
    public string Page => "Setup";

    public ServiceState State => reader.Drive switch
    {
        { File: TelemetryFile.Writing } => new ServiceState(ServiceHealth.Good, "iRacing is writing one now"),
        // No warning before a race: nobody needs the file for it.
        _ when _switch.WasRefused => new ServiceState(ServiceHealth.Waiting, _whyNot ?? "iRacing did not begin one. If you start iRacing as administrator, start it normally."),
        // Not worth a place on Home.
        _ when _when == RecordWhen.Never => ServiceState.Off with { Text = "" },
        null => new ServiceState(ServiceHealth.Waiting, ""),
        _ => new ServiceState(ServiceHealth.Good, _when switch
        {
            RecordWhen.Always => "One for every drive", RecordWhen.Ask => "Press Start recording when you want one", _ => "One for every drive in testing and practice",
        }),
    };

    public void Apply(AppSettings settings)
    {
        _when = settings.SetupLab.Telemetry;
        var days = settings.SetupLab.KeepTelemetryDays;
        worker.Run(() => _own.DeleteOld(days));
    }

    public void Check()
    {
        var drive = reader.Drive;
        if (_switch.Next(_when, drive) is { } on)
        {
            _askedAt = DateTime.UtcNow;
            GameMail.Send(GameMessage.ForFile(on));
        }
        var writing = drive is { File: TelemetryFile.Writing };
        if (writing && !_isNoted && _switch.IsOurs)
        {
            var since = _askedAt;
            worker.Run(() => _own.Note(since));
        }
        _isNoted = writing;
        if (_switch.WasRefused && !_isExplained) worker.Run(() => _whyNot = AppIni.WhyNoFiles(AppIni.UsualPlace));
        _isExplained = _switch.WasRefused;
    }

    public bool Handle(AppCommand command)
    {
        if (command.Kind is not (CommandKind.StartRecording or CommandKind.StopRecording) || reader.Drive is null) return false;
        post(() =>
        {
            if (_switch.Press(command.Kind == CommandKind.StartRecording, reader.Drive)) GameMail.Send(GameMessage.ForFile(on: false));
        });
        return true;
    }

    /// <summary>Without us nobody would stop it: the race after the practice would be written too.</summary>
    public void Dispose()
    {
        if (_switch.IsOurs) GameMail.Send(GameMessage.ForFile(on: false));
    }
}
