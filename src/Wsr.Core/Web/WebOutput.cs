using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Web;

/// <summary>
/// Overlays for somebody who is not the driver, with their own choice, columns and look. Draws only what somebody looks
/// at. Belongs to the race thread.
/// </summary>
internal sealed class WebOutput
{
    /// <summary>Viewers do not need the last bit of speed.</summary>
    private const int MostPerSecond = 15;
    private const int RetryAfter = 10 * Overlay.StepsPerSecond;
    /// <summary>Text height of an ordinary value. The pages scale the picture to any size, so it only sets the proportions.</summary>
    private const int TextPixels = 20;
    private readonly WebPicture[] _pictures;
    private readonly List<WebReader> _readers = [];
    private readonly bool _viewers;
    private readonly string _pageVersion;
    private LookSettings _look = new();
    private OverlayContext? _cleaned;
    private bool _hidesPlans;
    private int _edition;

    /// <param name="overlays">Its own ones: what an overlay remembers must not mix with what the driver sees.</param>
    /// <param name="viewers">Viewers may be rivals. Otherwise it is the driver's own second screen, which may show everything.</param>
    public WebOutput(IReadOnlyList<Overlay> overlays, bool viewers, string pageVersion)
    {
        (_viewers, _pageVersion) = (viewers, pageVersion);
        _pictures = [.. overlays.Select(overlay => new WebPicture(overlay))];
    }

    public int Readers => _readers.Count;

    /// <summary>Any thread. What only the driver may see has no address at all.</summary>
    public bool HasAddress(string id) => Array.Exists(_pictures, picture => picture.Id == id && (!_viewers || picture.Overlay.Spec.Audience != Audience.DriverOnly));

    public WebReader NewReader(string only) => new(only, _pictures.Length);

    public void Enter(WebReader reader) => _readers.Add(reader);

    public void Leave(WebReader reader) => _readers.Remove(reader);

    /// <param name="maySee">What those who look at it may see. Everything else never leaves this PC.</param>
    public void Apply(OutputSettings settings, LookSettings look, Func<Audience, bool> maySee)
    {
        (_look, _hidesPlans) = (look, !maySee(Audience.NotRivals));
        foreach (var picture in _pictures)
        {
            picture.Settings = settings.Overlays.GetValueOrDefault(picture.Id) ?? new OverlaySettings();
            picture.On = settings.On && picture.Settings.On && maySee(picture.Overlay.Spec.Audience);
            picture.Spec = picture.Overlay.Spec with { Columns = [.. picture.Overlay.Spec.Columns.Where(column => maySee(column.Audience))] };
            picture.Undress();
        }
        _edition++;
    }

    /// <summary>What is switched on and may be seen, and how large each picture is in this race.</summary>
    public IReadOnlyList<ViewerPicture> Measure(OverlayContext race, FontSet fonts)
    {
        var context = new OverlayContext(race.Race) { ForViewers = _viewers, HidesPlans = _viewers && _hidesPlans };
        return [.. _pictures.Where(static picture => picture.On).Select(picture =>
        {
            var (width, height) = picture.Overlay.Measure(context, new OverlayStyle(picture.Spec, picture.Settings, _look, context.Race.Info, fonts, TextPixels, Others));
            return new ViewerPicture(picture.Id, picture.Overlay.Spec.Title, width, height);
        })];
    }

    /// <param name="slower">1 = normal; higher when the app must save processor time.</param>
    public void Step(OverlayContext driver, long step, double clock, int slower, FontSet fonts)
    {
        if (_readers.Count == 0) return;
        var context = _viewers ? Cleaned(driver) : driver;
        if (_viewers) context.HidesPlans = _hidesPlans;
        for (var i = 0; i < _pictures.Length; i++)
        {
            var picture = _pictures[i];
            if (step < picture.Due || !IsWatched(picture)) continue;
            var rate = picture.Settings.Rate > 0 ? Math.Min(picture.Settings.Rate, picture.Overlay.Spec.Rate) : picture.Overlay.Spec.Rate;
            var every = Math.Max(1, Overlay.StepsPerSecond / Math.Clamp(rate, 1, MostPerSecond)) * slower;
            // The next multiple of its pace, shifted by its number: so they do not all want to be drawn in the same step.
            picture.Due = step + every - ((step + i) % every);
            Draw(picture, context, step, fonts);
        }
        for (var i = 0; i < _readers.Count; i++) Write(_readers[i], clock, fonts);
    }

    private void Draw(WebPicture picture, OverlayContext context, long step, FontSet fonts)
    {
        try
        {
            var shown = Shows(picture, context);
            if (shown && (picture.Style is null || !ReferenceEquals(picture.Info, context.Race.Info) || picture.Garage != context.Garage))
                // picture.Dress(new OverlayStyle(picture.Spec, picture.Settings, _look, context.Race.Info, fonts, TextPixels), context);  // 261226-160929 CLA
                picture.Dress(new OverlayStyle(picture.Spec, picture.Settings, _look, context.Race.Info, fonts, TextPixels, Others), context);  // 261226-160929 CLA
            picture.Draw(shown ? context : null);
        }
        catch (Exception error)
        {
            Log.Error($"page for overlay {picture.Id}", error);
            picture.Draw(null);
            picture.Due = step + RetryAfter;
        }
    }

    /// <summary>For an overlay that shows others in itself.</summary>
    private OverlaySettings Others(OverlaySpec spec) => Array.Find(_pictures, picture => picture.Id == spec.Id)?.Settings ?? new OverlaySettings();

    private bool Shows(WebPicture picture, OverlayContext context)
    {
        // var (race, player) = (context.Race, context.Race.Frame.Player);  // 261226-153942 CLA
        var race = context.Race;  // 261226-153942 CLA
        // var hisTurn = race.Live && race.Me >= 0 && (!_viewers || picture.Settings.ShowInGarage || (player.Driving && !player.InReplay) || (race.IsPast && player.InReplay));  // 261226-153942 CLA
        var hisTurn = race.Live && race.Me >= 0 && (!_viewers || picture.Settings.ShowInGarage || race.IsAtTheWheel);  // 261226-153942 CLA
        return picture.On && (hisTurn || picture.Overlay.Spec.WorksWithoutGame) && picture.Overlay.HasData(context);
    }

    private bool IsWatched(WebPicture picture)
    {
        for (var i = 0; i < _readers.Count; i++)
            if (Sees(_readers[i], picture)) return true;
        return false;
    }

    private static bool Sees(WebReader reader, WebPicture picture) => reader.Only.Length == 0 ? picture.On : reader.Only == picture.Id;

    /// <summary>
    /// What viewers may know besides the race itself. Everything is left out unless it is named here: marks about drivers,
    /// the engineer's words, short notices and the chat, which also holds what friends write on Discord.
    /// </summary>
    private OverlayContext Cleaned(OverlayContext driver)
    {
        if (_cleaned?.Race != driver.Race) _cleaned = new OverlayContext(driver.Race) { ForViewers = true };
        (_cleaned.Heart, _cleaned.Garage, _cleaned.Late) = (driver.Heart, driver.Garage, driver.Late);
        return _cleaned;
    }

    /// <summary>{"page", "all": ids} when the page must start over, "now": pictures with what is new, and at least an empty letter per second as a sign of life.</summary>
    private void Write(WebReader reader, double clock, FontSet fonts)
    {
        if (!reader.Free) return;
        var startsOver = reader.Edition != _edition;
        if (startsOver) reader.StartOver(_edition);
        var news = false;
        for (var i = 0; i < _pictures.Length; i++) news |= HasNews(reader, i);
        if (!startsOver && !news && clock - reader.LastLetter < WebReader.SignOfLife) return;
        var json = reader.Begin();
        if (startsOver)
        {
            json.WriteString("page", _pageVersion);
            json.WriteStartArray("all");
            foreach (var picture in _pictures)
                if (Sees(reader, picture)) json.WriteStringValue(picture.Id);
            json.WriteEndArray();
        }
        if (news)
        {
            json.WriteStartArray("now");
            for (var i = 0; i < _pictures.Length; i++)
            {
                if (!HasNews(reader, i)) continue;
                _pictures[i].Write(json, reader.Seen[i], fonts);
                reader.Seen[i] = _pictures[i].Version;
            }
            json.WriteEndArray();
        }
        reader.Post(clock);
    }

    private bool HasNews(WebReader reader, int picture) => reader.Seen[picture] < _pictures[picture].Version && Sees(reader, _pictures[picture]);
}
