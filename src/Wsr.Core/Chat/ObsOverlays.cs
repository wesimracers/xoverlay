using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>One overlay as viewers get it.</summary>
/// <param name="Width">Of its picture with letters of an ordinary size, like <paramref name="Height"/>. Only their proportion and how they compare with each other count.</param>
public sealed record ViewerPicture(string Id, string Title, int Width, int Height);

/// <summary>
/// The overlays for viewers as sources in the scene of OBS which is on air, each one a box of its own that he moves and pulls there like his camera. One that is there already stays exactly as he has put it,
/// and nothing else in OBS is touched. They come below the garage cover, or they would lie on it.
/// </summary>
internal static class ObsOverlays
{
    /// <summary>Letters of <see cref="ViewerPicture"/> are meant for a desk. On a stream many look at a phone.</summary>
    private const double Larger = 1.5, Widest = 0.42, Highest = 0.6;
    private const string Kind = "browser_source";

    private enum Corner { UpperLeft, UpperRight, LowerLeft, LowerRight, Below, Above }

    public static string NameOf(ViewerPicture picture) => $"wesimracers {picture.Title}";

    public static string AddressOf(int port, string id) => $"http://127.0.0.1:{port}/overlay/{id}";

    /// <returns>In words for the driver.</returns>
    public static async Task<string> AddAsync(Obs obs, IReadOnlyList<ViewerPicture> pictures, int port, CancellationToken stop)
    {
        if (pictures.Count == 0) return "No overlay for viewers is switched on. Choose some below first.";
        var now = (await obs.AskAsync("GetCurrentProgramScene", stop).ConfigureAwait(false)).Answer;
        var scene = now.Text("sceneName") is { Length: > 0 } name ? name : now.Text("currentProgramSceneName");
        var video = (await obs.AskAsync("GetVideoSettings", stop).ConfigureAwait(false)).Answer;
        var (wide, high) = (video.Number("baseWidth"), video.Number("baseHeight"));
        if (scene.Length == 0 || !(wide > 0 && high > 0)) return "OBS did not say which scene is on air, so nothing was changed there.";

        // His own sources may have the same address under another name.
        var known = new Dictionary<string, string>();
        foreach (var input in (await obs.AskAsync("GetInputList", stop, "inputKind", Kind).ConfigureAwait(false)).Answer.Items("inputs").Select(static input => input.Text("inputName")).ToList())
            known[input] = (await obs.AskAsync("GetInputSettings", stop, "inputName", input).ConfigureAwait(false)).Answer.Get("inputSettings").Text("url").TrimEnd('/');
        var items = (await obs.AskAsync("GetSceneItemList", stop, "sceneName", scene).ConfigureAwait(false)).Answer.Items("sceneItems").ToList();
        var cover = items.Where(item => known.GetValueOrDefault(item.Text("sourceName"), "").EndsWith("/garage-cover", StringComparison.Ordinal)).Select(static item => (int)item.Number("sceneItemIndex")).DefaultIfEmpty(-1).Min();

        var (added, there, failed) = (new List<string>(), 0, new List<string>());
        var room = new Dictionary<Corner, double>();
        foreach (var picture in pictures)
        {
            var (own, address) = (NameOf(picture), AddressOf(port, picture.Id));
            var source = known.FirstOrDefault(input => input.Value.EndsWith($":{port}/overlay/{picture.Id}", StringComparison.OrdinalIgnoreCase)).Key ?? (known.ContainsKey(own) ? own : null);
            if (source is not null && items.Exists(item => item.Text("sourceName") == source))
            {
                there++;
                continue;
            }
            var (width, height) = SizeOf(picture, wide, high);
            var (done, answer) = source is not null
                ? await obs.AskAsync("CreateSceneItem", json =>
                {
                    json.WriteString("sceneName", scene);
                    json.WriteString("sourceName", source);
                }, stop).ConfigureAwait(false)
                : await obs.AskAsync("CreateInput", json =>
                {
                    json.WriteString("sceneName", scene);
                    json.WriteString("inputName", own);
                    json.WriteString("inputKind", Kind);
                    json.WriteStartObject("inputSettings");
                    json.WriteString("url", address);
                    json.WriteNumber("width", width);
                    json.WriteNumber("height", height);
                    json.WriteBoolean("fps_custom", true);
                    json.WriteNumber("fps", 30);
                    json.WriteBoolean("shutdown", false);
                    json.WriteString("css", "");
                    json.WriteEndObject();
                }, stop).ConfigureAwait(false);
            if (!done)
            {
                failed.Add(picture.Title);
                continue;
            }
            added.Add(picture.Title);
            var id = (long)answer.Number("sceneItemId");
            var (x, y) = PlaceOf(picture.Id, width, height, wide, high, room);
            await obs.AskAsync("SetSceneItemTransform", json =>
            {
                json.WriteString("sceneName", scene);
                json.WriteNumber("sceneItemId", id);
                json.WriteStartObject("sceneItemTransform");
                const int upperLeft = 5;
                json.WriteNumber("alignment", upperLeft);
                json.WriteNumber("positionX", x);
                json.WriteNumber("positionY", y);
                json.WriteEndObject();
            }, stop).ConfigureAwait(false);
            if (cover < 0) continue;
            await obs.AskAsync("SetSceneItemIndex", json =>
            {
                json.WriteString("sceneName", scene);
                json.WriteNumber("sceneItemId", id);
                json.WriteNumber("sceneItemIndex", cover);
            }, stop).ConfigureAwait(false);
            // The cover has moved up by one.
            cover++;
        }
        var says = added.Count > 0 ? $"In the scene \"{scene}\" now: {Format.List(added)}. Move and pull them in OBS like your camera." : failed.Count == 0 ? $"All of them are in the scene \"{scene}\" already, where you have put them." : "";
        if (added.Count > 0 && there > 0) says += " Those that were there already stay as you have put them.";
        return failed.Count == 0 ? says : $"{says} OBS did not take {Format.List(failed)}.".Trim();
    }

    /// <summary>In dots of the picture that goes out.</summary>
    internal static (int Width, int Height) SizeOf(ViewerPicture picture, double wide, double high)
    {
        var zoom = Math.Min(Larger * high / 1080, Math.Min(Widest * wide / Math.Max(1, picture.Width), Highest * high / Math.Max(1, picture.Height)));
        return (Math.Max(16, (int)Math.Round(picture.Width * zoom)), Math.Max(16, (int)Math.Round(picture.Height * zoom)));
    }

    /// <summary>Where they usually stand on a stream, one beside the other. He moves them anyway.</summary>
    private static (int X, int Y) PlaceOf(string id, int width, int height, double wide, double high, Dictionary<Corner, double> room)
    {
        var corner = id switch
        {
            "standings" or "sectors" => Corner.UpperLeft,
            "map" or "weather" or "wind" or "heart" => Corner.UpperRight,
            "relative" => Corner.LowerRight,
            "dashboard" or "inputs" or "rpm" or "delta" or "radar" => Corner.Below,
            "info" or "now" or "alerts" => Corner.Above,
            _ => Corner.LowerLeft,
        };
        var gap = high / 54;
        var used = room.GetValueOrDefault(corner, gap);
        room[corner] = used + height + gap;
        // When a side is full they begin again, a little further in.
        if (used + height > high) used = gap;
        var x = corner switch { Corner.UpperLeft or Corner.LowerLeft => gap, Corner.UpperRight or Corner.LowerRight => wide - width - gap, _ => (wide - width) / 2 };
        var y = corner is Corner.UpperLeft or Corner.UpperRight or Corner.Above ? used : high - used - height;
        return ((int)Math.Max(0, x), (int)Math.Max(0, y));
    }
}
