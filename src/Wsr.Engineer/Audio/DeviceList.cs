using Wsr.Core.Util;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Speakers or microphones for a settings page, which draws often and must not wait. Windows is asked in the background, at
/// most every two seconds and only while somebody looks.
/// </summary>
internal sealed class DeviceList(Func<IReadOnlyList<AudioDevice>> ask)
{
    private const int KeepFor = 2000;
    private volatile IReadOnlyList<AudioDevice> _known = [];
    private volatile bool _isKnown;
    private long _next;
    private int _asking;

    /// <summary>Windows has answered at least once.</summary>
    public bool IsKnown => _isKnown;

    public IReadOnlyList<AudioDevice> Get()
    {
        // When Windows never answers, _asking stays set and no second thread gets stuck.
        if (Environment.TickCount64 >= Volatile.Read(ref _next) && Interlocked.Exchange(ref _asking, 1) == 0) ThreadPool.UnsafeQueueUserWorkItem(_ => Ask(), null);
        return _known;
    }

    private void Ask()
    {
        try
        {
            (_known, _isKnown) = (ask(), true);
        }
        catch (Exception error)
        {
            Log.Error("sound devices", error);
        }
        Volatile.Write(ref _next, Environment.TickCount64 + KeepFor);
        Volatile.Write(ref _asking, 0);
    }
}
