using System.ComponentModel;
using Wsr.App.Host;
using Wsr.Core.Clips;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Clips;

/// <summary>What the film wants to know from the rest of the app.</summary>
internal sealed record ClipSurroundings
{
    /// <summary>A game has a session.</summary>
    public required Func<bool> HasSession { get; init; }
    /// <summary>The track. Empty when nobody knows.</summary>
    public required Func<string> Where { get; init; }
    /// <summary>His folder for videos.</summary>
    public required string Videos { get; init; }
    /// <summary>What a monitor is called by its socket ("\\.\DISPLAY1") and how large it is. Asked with its own name, empty = the main one. One that is not there gives the main one.</summary>
    public required Func<string, (string Socket, int Width, int Height)> Screen { get; init; }
    /// <summary>On the window thread, where everything here lives.</summary>
    public required Action<Action> Post { get; init; }
    /// <summary>A few words over the game.</summary>
    public required Action<string> Tell { get; init; }
    public required Action<string> Open { get; init; }
    public required Action Changed { get; init; }
    public Func<ClipOrder, Action<string?>, IClipHelper> Start { get; init; } = static (order, heard) => new ClipProcess(order, heard);
    public TimeProvider Clock { get; init; } = TimeProvider.System;
}

/// <summary>The film of the last seconds as one part of the app: a helper films while a game has a session, and a press saves what it has.</summary>
internal sealed class ClipService(ClipSurroundings with) : IAppService, IClipDesk
{
    public const string Folder = "wesimracers";
    /// <summary>Between two sessions a game is gone for a moment.</summary>
    private static readonly TimeSpan StaysFor = TimeSpan.FromSeconds(30);
    /// <summary>A recorder that says nothing for so long after it was started, or after a press, hangs in the driver of the graphics card. And so long the app waits for a film when it ends.</summary>
    private static readonly TimeSpan Answers = TimeSpan.FromSeconds(30), LastFilm = TimeSpan.FromSeconds(3);
    /// <summary>After a helper that has ended by itself, twice as long after every further one. One that has worked for so long was no failure.</summary>
    private static readonly TimeSpan StartsAgain = TimeSpan.FromSeconds(5), HasWorked = TimeSpan.FromMinutes(1);
    private AppSettings _settings = new();
    private ClipOrder? _order;
    private IClipHelper? _helper;
    /// <summary>Of the helper that counts. The last words of one before it are nobody's business any more.</summary>
    private int _number;
    private int _vain;
    private long _neededAt, _startedAt, _startsAt, _savingSince;
    private bool _isFilming;
    private string _trouble = "", _last = "";

    public string Name => "Clip";
    public string Page => "Stream and phone";

    /// <summary>Whoever does not use it sees nothing of it.</summary>
    public ServiceState State => !_settings.Clip.On ? new(Health.Off, "") : _trouble.Length > 0 ? new(Health.Attention, _trouble) : _isFilming ? new(Health.Good, $"Films the last {_order!.Seconds} seconds") : new(Health.Waiting, "Begins with the next session");

    /// <summary>What the helper costs, zero while there is none.</summary>
    public (TimeSpan Processor, float Memory) Cost => _helper?.Cost ?? default;

    public void Apply(AppSettings settings)
    {
        _settings = settings;
        if (_helper is null) return;
        if (!settings.Clip.On) End();
        else if (Order() != _order)
        {
            End();
            _startsAt = 0;
        }
    }

    public void Check()
    {
        var (now, needs) = (with.Clock.GetTimestamp(), _settings.Clip.On && with.HasSession());
        if (needs) _neededAt = now;
        if (_helper is not null)
        {
            if (with.Clock.GetElapsedTime(_startedAt, now) > HasWorked) _vain = 0;
            if (with.Clock.GetElapsedTime(_neededAt, now) > StaysFor) End();
            else if (with.Clock.GetElapsedTime(_isFilming ? _savingSince > 0 ? _savingSince : now : _startedAt, now) > Answers)
            {
                Log.Info("clip: the recorder does not answer");
                Drop();
                Again(now);
                _trouble = "The recorder did not answer and was started again. A new driver for the graphics card may help.";
            }
        }
        else if (!needs) (_vain, _startsAt, _trouble) = (0, 0, "");
        else if (now >= _startsAt) Start(now);
    }

    /// <summary>As a press on a button: any thread.</summary>
    public bool Handle(AppCommand command)
    {
        if (command.Kind != CommandKind.SaveClip) return false;
        with.Post(() => Save(command.Argument));
        return true;
    }

    private ClipOrder Order()
    {
        var clip = _settings.Clip;
        var (socket, width, height) = with.Screen(clip.Screen);
        return new ClipOrder(clip.Seconds, clip.PerSecond, clip.Quality, clip.Sound, clip.Microphone, socket, clip.AreaOn(width, height));
    }

    private void Start(long now)
    {
        const int besideTheFilm = 200;
        (_startedAt, _order, _isFilming) = (now, Order(), false);
        var (width, height) = Size;
        var needs = (ClipOrder.RoomFor(_order.Seconds, ClipOrder.BitsFor(width, height, _order.PerSecond, _order.Quality)) / 1_000_000) + besideTheFilm;
        if (_settings.Limits.MaxMemoryMb < needs)
        {
            _trouble = $"The film needs up to {needs} MB of memory, and your limit on the page General is {_settings.Limits.MaxMemoryMb} MB. A shorter one needs less.";
            return;
        }
        var number = ++_number;
        try
        {
            _helper = with.Start(_order, line => with.Post(() => Hear(number, line)));
        }
        catch (Win32Exception error)
        {
            _trouble = $"The recorder could not be started: {error.Message}";
            Again(now);
        }
    }

    private void Hear(int number, string? line)
    {
        if (number != _number || _helper is null) return;
        var now = with.Clock.GetTimestamp();
        var (word, what) = line?.IndexOf(' ', StringComparison.Ordinal) is > 0 and var end ? (line[..end], line[(end + 1)..]) : (line, "");
        switch (word)
        {
            case ClipOrder.Ready:
                (_isFilming, _trouble) = (true, "");
                Log.Info($"clip: {Log.Clean(what)}");
                break;
            case ClipOrder.Saved:
                _savingSince = 0;
                var parts = what.Split(' ', 2);
                _last = parts[^1];
                with.Tell("Clip saved");
                Log.Info($"clip: {parts[0]} seconds saved");
                break;
            case ClipOrder.Failed:
                _savingSince = 0;
                with.Tell("The clip could not be saved");
                _trouble = $"The last clip could not be saved. {what}";
                Log.Info($"clip: not saved. {Log.Clean(what)}");
                break;
            case ClipOrder.Again:
                Log.Info($"clip: begins anew. {Log.Clean(what)}");
                Drop();
                // At once, but whoever changes the size of his screen all the time gets no film and no warm processor.
                if (with.Clock.GetElapsedTime(_startedAt, now) < StartsAgain) Again(now);
                else _startsAt = 0;
                break;
            case ClipOrder.Wrong:
                _trouble = what;
                Log.Info($"clip: does not film. {Log.Clean(what)}");
                Drop();
                Again(now);
                break;
            case null:
                Log.Info("clip: the recorder has ended without a word");
                Drop();
                Again(now);
                if (_vain > 2) _trouble = "The recorder ends again and again. A new driver for the graphics card may help.";
                break;
            default:
                Log.Info($"clip: {Log.Clean(what)}");
                break;
        }
        with.Changed();
    }

    /// <summary>Later, and later still when that does not help.</summary>
    private void Again(long now) => _startsAt = now + (long)(StartsAgain.TotalSeconds * (1 << Math.Min(_vain++, 6)) * with.Clock.TimestampFrequency);

    /// <param name="what">Empty when he has pressed the button.</param>
    private void Save(string what)
    {
        var now = with.Clock.GetTimestamp();
        if (_helper is null || !_isFilming)
        {
            if (what.Length == 0) with.Tell(_settings.Clip.On ? "No film yet" : "The clip is switched off");
            return;
        }
        // Whoever presses twice wants one film.
        if (_savingSince > 0) return;
        _savingSince = now;
        if (_trouble.StartsWith("The last clip", StringComparison.Ordinal)) _trouble = "";
        _helper.Save(Path.Combine(((IClipDesk)this).Folder, ClipName.Of(with.Clock.GetLocalNow().DateTime, with.Where(), what)));
        with.Changed();
    }

    private void Drop()
    {
        if (_savingSince > 0 && with.Clock.GetElapsedTime(_savingSince) < Answers) _helper?.Finish(LastFilm);
        _helper?.Dispose();
        (_helper, _isFilming, _savingSince) = (null, false, 0);
        _number++;
    }

    private void End()
    {
        Drop();
        (_vain, _startsAt, _trouble) = (0, 0, "");
    }

    public void Dispose() => Drop();

    // ---- the settings page, window thread ----

    public ClipNow Now => new(!_settings.Clip.On ? ClipPhase.Off : _isFilming ? ClipPhase.Filming : _helper is not null ? ClipPhase.Starting : _trouble.Length > 0 ? ClipPhase.Stopped : ClipPhase.Waiting, _trouble, _last) { IsSaving = _savingSince > 0 };

    string IClipDesk.Folder => _settings.Clip.Folder is { Length: > 0 } folder ? folder : Path.Combine(with.Videos, Folder);

    /// <summary>Of the film: the part of the screen that he has chosen, as large as an encoder can make it.</summary>
    public (int Width, int Height) Size => with.Screen(_settings.Clip.Screen) is var (_, width, height) ? _settings.Clip.AreaOn(width, height).Film(width, height) : default;

    public (int Width, int Height) Screen => with.Screen(_settings.Clip.Screen) is var (_, width, height) ? (width, height) : default;

    public void OpenFolder()
    {
        var folder = ((IClipDesk)this).Folder;
        try
        {
            Directory.CreateDirectory(folder);
            with.Open(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _trouble = $"Your folder for clips cannot be opened: {error.Message}";
        }
    }

    public void Play()
    {
        if (_last.Length > 0 && File.Exists(_last)) with.Open(_last);
        else OpenFolder();
    }
}
