using Wsr.Core.Drawing;
using Wsr.Core.Setup;

namespace Wsr.Core.Ui.Pages;

/// <summary>The setups that iRacing itself offers, car beside car: "which one has traction control 3 in ringmeister?".</summary>
internal sealed class GameSetupCard
{
    private const string Dash = "\u2013";
    private string _name = "", _class = "";

    public void Draw(Ui ui, GameSetups setups)
    {
        using var card = ui.Card("iRacing's own setups, car beside car", "The game shows the values of a setup only while it is on the car. Load one, and from then on it stands here with the version of iRacing. Your engineer knows them too, also before a race: ask him which cars have TC 3 in ringmeister.");
        var names = setups.Names();
        if (names.Count == 0)
        {
            ui.Paragraph("None yet. Load one of iRacing's own setups in the garage, for example fixed or baseline.", UiTheme.Soft);
            return;
        }
        if (!names.Any(one => one.Name == _name)) _name = names[0].Name;
        ui.Choice("Setup", ref _name, [.. names.Select(static one => (one.Name, $"{one.Name} ({one.Cars} {(one.Cars == 1 ? "car" : "cars")})"))]);
        var rows = setups.Table(_name).Where(row => row.Setup == _name).ToList();
        var classes = rows.Select(static row => row.Class).Where(static name => name.Length > 0).Distinct().ToList();
        if (!classes.Contains(_class)) _class = "";
        if (classes.Count > 1) ui.Choice("Class", ref _class, [("", "All"), .. classes.Select(static name => (name, name))]);
        if (_class.Length > 0) rows.RemoveAll(row => row.Class != _class);
        ReadOnlySpan<ListColumn> columns = [new("Car", 200), new("TC", 56, TextAlign.Right), new("ABS", 56, TextAlign.Right), new("Brake bias", 96, TextAlign.Right), new("Wing", 84, TextAlign.Right), new("Seen", 96, TextAlign.Right)];
        using (ui.Scroll("game setups", ui.Take(ui.Px(32) + (Math.Min(rows.Count, 14) * ui.Px(32))))) ui.Table("game setups", columns, rows.Count, -1, (row, column) => column switch
        {
            0 => (rows[row].Car, UiTheme.Strong),
            1 => (Join(rows[row], "traction-control", "traction-control-gain"), UiTheme.Text),
            2 => (Join(rows[row], "abs"), UiTheme.Text),
            3 => (Join(rows[row], "brake-bias"), UiTheme.Text),
            4 => (Join(rows[row], "rear-wing"), UiTheme.Text),
            _ => (rows[row].Seen.LocalDateTime.ToString("d MMM"), rows[row].IsOlder ? UiTheme.Warn : UiTheme.Soft),
        });
        if (!rows.Exists(static row => row.IsOlder)) return;
        ui.Space(6);
        ui.Paragraph("A date in yellow: seen with an older version of iRacing. An update may have changed that setup since, so load it once more.", UiTheme.Soft, ui.Small);
    }

    private static string Join(GameSetupRow row, params string[] ids) => string.Join(" / ", row.Values.Where(value => ids.Contains(value.Id)).Select(static value => value.Value)) is { Length: > 0 } text ? text : Dash;
}
