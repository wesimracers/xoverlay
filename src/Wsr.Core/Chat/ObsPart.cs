using System.Text.Json;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>
/// Viewers get a part of the game instead of three monitors side by side: the source that shows the game in the scene which is on air
/// is cut to that part and fills the picture. How the source stood before is written down, and "All of it" puts it back exactly so.
/// Nothing else in OBS is touched.
/// </summary>
internal static class ObsPart
{
    public const string FileName = "obs-part.json";
    /// <summary>Sources of OBS on Windows that show a game or a screen.</summary>
    private static readonly string[] Kinds = ["game_capture", "monitor_capture", "window_capture"];
    /// <summary>What is changed, and so what is kept of how it was.</summary>
    private static readonly string[] Numbers = ["positionX", "positionY", "rotation", "scaleX", "scaleY", "cropLeft", "cropTop", "cropRight", "cropBottom", "boundsWidth", "boundsHeight", "alignment", "boundsAlignment"];

    /// <summary>There is something to say to OBS: he wants a part, or a part that was set has to go.</summary>
    /// <param name="own">The folder of this Windows user.</param>
    public static bool IsWanted(StreamSettings settings, string own) => settings.Part != FilmPart.Whole || File.Exists(Path.Combine(own, FileName));

    /// <returns>In words for the driver: what viewers see now, or why nothing was changed. Empty when there was nothing to do.</returns>
    /// <param name="waits">False = the source has no picture yet, and a little later it may have one.</param>
    public static async Task<(string Says, bool Waits)> SetAsync(Obs obs, StreamSettings settings, string own, CancellationToken stop)
    {
        var note = Path.Combine(own, FileName);
        if (settings.Part == FilmPart.Whole) return (await PutBackAsync(obs, note, stop).ConfigureAwait(false), false);
        var now = (await obs.AskAsync("GetCurrentProgramScene", stop).ConfigureAwait(false)).Answer;
        var scene = now.Text("sceneName") is { Length: > 0 } name ? name : now.Text("currentProgramSceneName");
        var items = (await obs.AskAsync("GetSceneItemList", stop, "sceneName", scene).ConfigureAwait(false)).Answer.Items("sceneItems").Where(static item => Kinds.Contains(item.Text("inputKind"))).ToList();
        if (items.Count == 0) return ($"The scene \"{scene}\" has no source of its own that shows the game or a screen, so viewers see it as OBS has it.", false);
        // Three monitors are the widest thing in any scene.
        var item = items.MaxBy(static item => Size(item).Width * Size(item).Height);
        var ((wide, high), source, id) = (Size(item), item.Text("sourceName"), (long)item.Number("sceneItemId"));
        if (wide < 2 || high < 2) return ($"\"{source}\" shows no picture yet. Start the game, then press \"Set it in OBS now\" on the page Stream and phone.", true);
        var part = FilmPart.Of(settings.Part, settings.PartX, settings.PartY, settings.PartWidth, settings.PartHeight, (int)wide, (int)high);
        if (part.IsWhole) return ($"Viewers see all of \"{source}\": the part that you have chosen is as large as its picture.", false);
        var video = (await obs.AskAsync("GetVideoSettings", stop).ConfigureAwait(false)).Answer;
        var (width, height) = (video.Number("baseWidth"), video.Number("baseHeight"));
        if (!(width > 0 && height > 0)) return ("OBS did not say how large its picture is, so nothing was changed there.", false);
        Keep(note, scene, id, source, item.Get("sceneItemTransform"));
        var (done, _) = await obs.AskAsync("SetSceneItemTransform", json =>
        {
            json.WriteString("sceneName", scene);
            json.WriteNumber("sceneItemId", id);
            json.WriteStartObject("sceneItemTransform");
            // From the upper left corner of the picture, as large as fits into it, in its middle.
            const int upperLeft = 5, middle = 0;
            json.WriteNumber("positionX", 0);
            json.WriteNumber("positionY", 0);
            json.WriteNumber("rotation", 0);
            json.WriteNumber("alignment", upperLeft);
            json.WriteNumber("cropLeft", part.X);
            json.WriteNumber("cropTop", part.Y);
            json.WriteNumber("cropRight", Math.Max(0, (int)wide - part.X - part.Width));
            json.WriteNumber("cropBottom", Math.Max(0, (int)high - part.Y - part.Height));
            json.WriteString("boundsType", "OBS_BOUNDS_SCALE_INNER");
            json.WriteNumber("boundsAlignment", middle);
            json.WriteNumber("boundsWidth", width);
            json.WriteNumber("boundsHeight", height);
            json.WriteEndObject();
        }, stop).ConfigureAwait(false);
        var what = settings.Part == FilmPart.Middle ? "the middle third" : $"{part.Width} x {part.Height}";
        return (done ? $"Viewers see {what} of \"{source}\" now." : $"OBS did not let the app cut \"{source}\". Its own window may say why.", false);
    }

    private static (double Width, double Height) Size(JsonElement item) => item.Get("sceneItemTransform") is var place && place.Number("sourceWidth") is > 0 and var width && place.Number("sourceHeight") is > 0 and var height ? (width, height) : (0, 0);

    /// <summary>How the source stood before the app touched it the first time. A second cut does not overwrite that.</summary>
    private static void Keep(string note, string scene, long id, string source, JsonElement was)
    {
        var known = Read(note);
        if (known.Exists(entry => entry.Text("scene") == scene && (long)entry.Number("item") == id)) return;
        SafeFile.Write(note, Json.Write(json =>
        {
            json.WriteStartArray("sources");
            foreach (var entry in known) entry.WriteTo(json);
            json.WriteStartObject();
            json.WriteString("scene", scene);
            json.WriteNumber("item", id);
            json.WriteString("source", source);
            json.WriteStartObject("was");
            foreach (var number in Numbers)
                if (was.Number(number) is var value && !double.IsNaN(value)) json.WriteNumber(number, value);
            json.WriteString("boundsType", was.Text("boundsType") is { Length: > 0 } bounds ? bounds : "OBS_BOUNDS_NONE");
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndArray();
        }), keepOld: false);
    }

    private static List<JsonElement> Read(string note) => SafeFile.Read(note, static bytes => (object)Json.Parse(bytes)) is JsonElement json ? [.. json.Items("sources")] : [];

    /// <summary>Everything that was cut stands as it stood before.</summary>
    private static async Task<string> PutBackAsync(Obs obs, string note, CancellationToken stop)
    {
        var known = Read(note);
        if (known.Count == 0) return "";
        var back = new List<string>();
        foreach (var entry in known)
        {
            var was = entry.Get("was");
            var (done, _) = await obs.AskAsync("SetSceneItemTransform", json =>
            {
                json.WriteString("sceneName", entry.Text("scene"));
                json.WriteNumber("sceneItemId", (long)entry.Number("item"));
                json.WriteStartObject("sceneItemTransform");
                foreach (var number in Numbers)
                    if (was.Number(number) is var value && !double.IsNaN(value)) json.WriteNumber(number, value);
                json.WriteString("boundsType", was.Text("boundsType"));
                json.WriteEndObject();
            }, stop).ConfigureAwait(false);
            // One that is gone from the scene needs nothing put back.
            if (done) back.Add($"\"{entry.Text("source")}\"");
        }
        File.Delete(note);
        return back.Count > 0 ? $"Viewers see all of {Format.List(back)} again, as it stood in OBS before." : "";
    }
}
