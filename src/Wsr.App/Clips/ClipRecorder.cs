using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.App.Sound;
using Wsr.Core.Clips;
using Wsr.Core.Util;

namespace Wsr.App.Clips;

/// <summary>The film cannot go on as it is, and a new one can begin at once: the screen has another size now, or the PC was asleep.</summary>
internal sealed class NewFilmException(string message) : Exception(message);

/// <summary>
/// Films the screen and what the PC plays, and keeps the last seconds. The graphics card takes the pictures and makes the film, so a second of it costs the processor a few thousandths of a second.
/// </summary>
internal sealed class ClipRecorder : IDisposable
{
    private const long Second = 10_000_000;
    /// <summary>What sounds now is heard a moment later.</summary>
    private const long SoundComes = Second / 5;
    /// <summary>How often it looks whether the headphones are plugged in now, and asks for a screen that Windows has taken away.</summary>
    private const long LooksAgain = 2 * Second, AsksAgain = Second / 2;
    private readonly ClipOrder _order;
    private readonly PieceClock _clock;
    private readonly ScreenCamera _camera;
    private readonly FilmEncoder _film;
    private readonly ClipRing _ring;
    private readonly Action<string, string> _say;
    private readonly SoundMix? _mix;
    private readonly SoundEncoder? _sound;
    private readonly CoreAudio.SoundTap?[] _taps = new CoreAudio.SoundTap?[2];
    private readonly short[] _piece = new short[SoundEncoder.PerPiece * SoundEncoder.Channels];
    private long _lookedAt, _askedAt, _stepAt;
    private string _saveTo = "";
    private long _saveAt;
    private Task _saving = Task.CompletedTask;
    private bool _isLost;

    /// <param name="say">A word of <see cref="ClipOrder"/> and what belongs to it. Also from other threads.</param>
    /// <param name="sketch">See <see cref="ScreenCamera"/>.</param>
    public ClipRecorder(ClipOrder order, Action<string, string> say, (uint, uint)? sketch = null)
    {
        const uint version = 0x20070, withoutNetwork = 1;
        (_order, _say) = (order, say);
        Com.Check(Film32.MFStartup(version, withoutNetwork));
        try
        {
            _camera = new ScreenCamera(order.Screen, (uint)order.PerSecond, sketch, order.Area);
            var bits = ClipOrder.BitsFor((int)_camera.Width, (int)_camera.Height, order.PerSecond, order.Quality);
            _ring = new ClipRing(order.Seconds, ClipOrder.RoomFor(order.Seconds, bits));
            _film = new FilmEncoder(_camera, (uint)order.PerSecond, (uint)bits, _ring.AddPicture);
            _stepAt = CoreAudio.SoundTap.Now;
            _clock = new PieceClock(_stepAt, order.PerSecond);
            if (order.Sound || order.Microphone)
                try
                {
                    _sound = new SoundEncoder(_stepAt, (data, time, _) => _ring.AddSound(data, time));
                    _mix = new SoundMix(SoundEncoder.Rate, _stepAt);
                }
                catch (ExternalException error)
                {
                    say(ClipOrder.Note, $"without sound: {error.Message}");
                }
        }
        catch
        {
            Dispose();
            throw;
        }
        say(ClipOrder.Ready, $"{_film.Name} on {_camera.Card}, {_camera.Width}x{_camera.Height} at {order.PerSecond}, {ClipOrder.BitsFor((int)_camera.Width, (int)_camera.Height, order.PerSecond, order.Quality) / 1e6:F0} Mbit/s{(_film.Refused.Count > 0 ? $", did not take {string.Join(", ", _film.Refused)}" : "")}");
    }

    /// <summary>When the next step is due, on the clock of <see cref="CoreAudio.SoundTap.Now"/>.</summary>
    public long Due => _clock.Due;
    public ScreenCamera Camera => _camera;
    public double Seconds => _ring.Seconds;
    /// <summary>Pictures that the encoder had no time for, or that came too late.</summary>
    public long Missed => _clock.Missed;

    /// <summary>One picture and the sound beside it.</summary>
    /// <exception cref="NewFilmException">See there.</exception>
    /// <exception cref="ExternalException">It cannot go on.</exception>
    public void Step()
    {
        const long tooLong = 5 * Second;
        var now = CoreAudio.SoundTap.Now;
        if (now - _stepAt > tooLong) throw new NewFilmException("The PC was asleep.");
        _stepAt = now;
        _film.Pump();
        Look(now);
        if (_clock.Next(now, _camera.Sees && _film.Wants > 0 && _film.InWork < ScreenCamera.MostInWork) is { } time) _film.Give(_camera.Develop(), time, Second / _order.PerSecond);
        Listen(now);
        if (_saveTo.Length > 0 && now >= _saveAt) Write();
    }

    /// <summary>A screen that is gone for a moment leaves its last picture: time goes on.</summary>
    private void Look(long now)
    {
        if (_isLost)
        {
            if (now - _askedAt < AsksAgain) return;
            _askedAt = now;
            try
            {
                _isLost = !_camera.Return();
            }
            catch (InvalidOperationException error)
            {
                throw new NewFilmException(error.Message);
            }
            if (_isLost) return;
        }
        if (_camera.IsSketch || _camera.Look()) return;
        (_isLost, _askedAt) = (true, 0);
    }

    private void Listen(long now)
    {
        if (_mix is null || _sound is null) return;
        var looksAgain = now - _lookedAt >= LooksAgain;
        if (looksAgain) _lookedAt = now;
        if (_order.Sound) Listen(0, ofSpeakers: true, looksAgain);
        if (_order.Microphone) Listen(1, ofSpeakers: false, looksAgain);
        while (_mix.Take(now - SoundComes, _piece)) _sound.Give(_piece);
    }

    private void Listen(int device, bool ofSpeakers, bool looksAgain)
    {
        ref var tap = ref _taps[device];
        try
        {
            if (looksAgain && CoreAudio.Usual(ofSpeakers) is var id && id != (tap?.Id ?? ""))
            {
                tap?.Dispose();
                tap = null;
                if (id.Length > 0) tap = CoreAudio.OpenTap(ofSpeakers, SoundEncoder.Rate);
            }
            tap?.Read((time, sound) => _mix!.Add(device, time, sound));
        }
        catch (ExternalException)
        {
            // Pulled out, or another program has it for itself. It is asked for again soon.
            tap?.Dispose();
            tap = null;
        }
    }

    /// <summary>Saves what is there, as soon as the sound of this moment has come too.</summary>
    /// <returns>False when the last one is still on its way.</returns>
    public bool Save(string path)
    {
        if (_saveTo.Length > 0 || !_saving.IsCompleted) return false;
        (_saveTo, _saveAt) = (path, CoreAudio.SoundTap.Now + SoundComes + (Second / 10));
        return true;
    }

    private void Write()
    {
        var path = _saveTo;
        _saveTo = "";
        if (_ring.Hold() is not { } film)
        {
            _say(ClipOrder.Failed, "There is no picture yet.");
            return;
        }
        var format = new ClipFormat
        {
            Width = (int)_camera.Width, Height = (int)_camera.Height, OnePicture = Second / _order.PerSecond, SampleRate = _sound is null ? 0 : SoundEncoder.Rate, Channels = SoundEncoder.Channels, SoundSetup = _sound?.Setup ?? [],
        };
        _saving = Task.Run(() =>
        {
            try
            {
                Save(path, format, film.Pictures, film.Sound);
                _say(ClipOrder.Saved, FormattableString.Invariant($"{(film.Pictures[^1].Time - film.Pictures[0].Time + format.OnePicture) / (double)Second:F1} {path}"));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidDataException)
            {
                _say(ClipOrder.Failed, SafeFile.IsFull(error) ? "The drive is full." : error is UnauthorizedAccessException or FileNotFoundException ? "Windows does not let this app write into that folder." : error.Message);
            }
            finally
            {
                _ring.LetGo();
            }
        });
    }

    /// <summary>Under another name until it is whole: nobody shall open half a film.</summary>
    private static void Save(string path, ClipFormat format, IReadOnlyList<ClipPiece> pictures, IReadOnlyList<ClipPiece> sound)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)) Mp4File.Write(file, format, pictures, sound, DateTime.UtcNow);
            File.Move(part, path);
        }
        catch
        {
            try
            {
                File.Delete(part);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A rest that nobody can open stays behind.
            }
            throw;
        }
    }

    /// <summary>What he has asked for is written first.</summary>
    public void Dispose()
    {
        if (_saveTo.Length > 0) Write();
        _saving.Wait(TimeSpan.FromSeconds(10));
        foreach (var tap in _taps) tap?.Dispose();
        _sound?.Dispose();
        _film?.Dispose();
        _camera?.Dispose();
        _ = Film32.MFShutdown();
    }
}
