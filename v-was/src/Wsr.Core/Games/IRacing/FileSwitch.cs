using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Games.IRacing;

/// <summary>What iRacing does with its own telemetry file.</summary>
public enum TelemetryFile : byte
{
    Off,
    /// <summary>It writes as soon as the driver gets into the car.</summary>
    Armed,
    Writing,
}

/// <summary>What the telemetry file depends on. When something changes a new one takes its place.</summary>
public sealed record DriveState(SessionKind Kind, bool Driving, TelemetryFile File);

/// <summary>
/// Decides when iRacing shall write its telemetry file. By itself it only ever stops what it has started: a file that the
/// driver or iRacing's own settings began goes on.
/// </summary>
public sealed class FileSwitch
{
    /// <summary>Seconds after which a file that does not begin will not come any more.</summary>
    private const int Patience = 3;
    private bool _wanted, _asked, _wrote, _wasDriving, _wasOff;
    private int _waited;

    /// <summary>iRacing writes, or is about to, because we asked for it.</summary>
    public bool IsOurs { get; private set; }

    /// <summary>We asked and nothing happened.</summary>
    public bool WasRefused => _waited >= Patience;

    /// <summary>The driver has pressed "start" or "stop". Both count until he gets out of the car; "start" can also be pressed before he gets in.</summary>
    /// <returns>True = stop the file now, whoever began it.</returns>
    public bool Press(bool start, DriveState? drive)
    {
        (_wanted, _asked) = (start, !start);
        if (start || drive is null or { File: TelemetryFile.Off }) return false;
        IsOurs = false;
        return true;
    }

    /// <summary>Once per second.</summary>
    /// <param name="drive">Null when iRacing is not there.</param>
    /// <returns>True = switch on, false = switch off, null = leave it.</returns>
    public bool? Next(RecordWhen when, DriveState? drive)
    {
        if (drive is null)
        {
            (IsOurs, _wanted, _asked, _wrote, _wasDriving, _wasOff, _waited) = (false, false, false, false, false, false, 0);
            return null;
        }
        var (isOff, wasOff) = (drive is { Driving: true, File: TelemetryFile.Off }, _wasOff);
        _wasOff = isOff;
        if (!drive.Driving) (_asked, _wanted) = (false, _wanted && !_wasDriving);
        _wasDriving = drive.Driving;
        if (drive.File == TelemetryFile.Writing) _wrote = true;
        else if (_wrote && drive.File == TelemetryFile.Off) (_wrote, IsOurs) = (false, false);
        _waited = IsOurs && !_wrote && drive.Driving ? _waited + 1 : 0;
        if (_wanted || when == RecordWhen.Always || (when == RecordWhen.TestingAndPractice && drive.Kind is SessionKind.Testing or SessionKind.Practice))
        {
            // Once per drive: when somebody stops the file, it stays that way. And only after a second look: in the moment the
            // driver gets in, iRacing may be about to begin a file of its own, and that one must never be taken for ours.
            if (!isOff || !wasOff || _asked) return null;
            _asked = IsOurs = true;
            return true;
        }
        if (!IsOurs) return null;
        IsOurs = false;
        return drive.File == TelemetryFile.Off ? null : false;
    }
}
