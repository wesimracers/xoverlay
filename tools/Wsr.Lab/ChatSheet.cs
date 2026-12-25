using Wsr.Core.Chat;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>The chat overlay in every situation in one picture.</summary>
internal static class ChatSheet
{
    /// <summary>The chat overlay in the situations of a race.</summary>
    public static int Run(string output)
    {
        var context = SampleRace.Make();
        var usual = context.Chat;
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        ChatPanel[] panels =
        [
            usual, usual with { Draft = "", Note = "" }, usual with { Draft = "", Recording = true, Note = "Speak now." },
            usual with { ReplyTo = "", Draft = "", Note = "" }, usual with { Draft = "thanks a lot, we box in two laps, take new tyres on the left side only and fuel to the end of the race", Note = "Not sent: the moderators have warned you, look at twitch.tv first." },
            new([], "", false, "", ""), ChatPanel.Empty,
            new([new("Discord", "#a-very-long-channel-name", "a_name_that_never_ends_123", "Donaudampfschifffahrtsgesellschaftskapitänsmützenabzeichenverordnung", false, false), new("", "", "", "12 seconds of Twitch chat are missing here", false, false), new("YouTube", "", "ЖеняRacing", "Αυτό ήταν απίθανο! Отлично!", false, false)], "", false, "everyone on Twitch", "Sent to a_name_that_never_ends_123 in #a-very-long-channel-name."),
        ];
        var sheet = new DisplayList();
        sheet.Begin(1640, 660, Rgba.Rgb(0x55606B));
        var chat = new ChatOverlay();
        for (var i = 0; i < panels.Length; i++) Put(chat, panels[i], new HeartRate(0, 0), 20 + (i % 4 * 400), 20 + (i / 4 * 250));
        var heart = new HeartOverlay();
        HeartRate[] rates = [new(142, context.Race.Now), new(58, context.Race.Now), new(183, context.Race.Now), HeartRate.None, new(142, context.Race.Now - 40)];
        for (var i = 0; i < rates.Length; i++) Put(heart, usual, rates[i], 20 + (i * 140), 560);
        using var surface = new Surface(sheet.Width, sheet.Height);
        Painter.PaintAll(surface, sheet, fonts);
        Png.Save(output, surface);
        return 0;

        void Put(Overlay overlay, ChatPanel panel, HeartRate rate, int x, int y)
        {
            (context.Chat, context.Heart) = (panel, rate);
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Options = { ["highest"] = "190" } }, new LookSettings(), context.Race.Info, fonts, 15);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            sheet.Include(list, x, y);
        }
    }
}
