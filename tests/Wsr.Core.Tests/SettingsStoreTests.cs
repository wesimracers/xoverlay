using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class SettingsStoreTests : WithFolder
{
    private string File => Path.Combine(_folder, "settings.json");

    [Fact]
    public void Broken_settings_are_kept_beside_the_new_ones_and_the_user_is_told()
    {
        System.IO.File.WriteAllText(File, "{ not json");
        var store = new SettingsStore(_folder);
        Assert.Contains("start values", store.Problem);
        var kept = Assert.Single(Directory.GetFiles(_folder, "settings.json.unreadable*"));
        Assert.Equal("{ not json", System.IO.File.ReadAllText(kept));
        store.Master.Engineer.Volume = 0.5f;
        store.Commit();
        store.Flush(last: true);
        Assert.Equal(0.5f, new SettingsStore(_folder).Current.Engineer.Volume);
    }

    /// <summary>His workshop has made a program with a new choice in it, he has taken it, and then the change goes again, or the program does not start any more. The old one must not throw away everything for it.</summary>
    [Fact]
    public void What_a_newer_program_has_written_costs_only_that_one_setting()
    {
        System.IO.File.WriteAllText(File, """
            {
              "general": { "firstRunDone": true }, "look": { "textSize": 1.3, "glow": "strong" },
              "engineer": { "talkLevel": "Chatty", "volume": 0.5 }, "race": { "fuelLaps": 7.5, "tellMe": [ { "kind": "AheadEvery", "value": 2 }, { "kind": "Smell", "value": 3 } ] },
              "overlays": { "relative": { "on": true, "x": 40, "anchor": "Middle" }, "heart rate.new": { "on": "maybe", "y": 5 } },
              "places": { "IRacing": { "relative": { "on": true } }, "RaceRoom": { "relative": { "on": true } } },
              "layouts": [ { "name": "Night", "when": { "sessions": [ "Race", "Hotlap" ] } } ],
            }
            """);
        System.IO.File.Copy(File, File + ".bak");
        var store = new SettingsStore(_folder);
        var now = store.Current;
        Assert.Equal(("", true, 1.3f, 0.5f), (store.Problem, now.General.FirstRunDone, now.Overlays["relative"].TextSize, now.Engineer.Volume));
        Assert.Equal((TalkLevel.Normal, 5, 2, 2f), (now.Engineer.TalkLevel, now.Race.FuelLaps, now.Race.TellMe.Count, now.Race.TellMe[0].Value));
        Assert.Equal((true, 40, Anchor.TopLeft, 5), (now.Overlays["relative"].On, now.Overlays["relative"].X, now.Overlays["relative"].Anchor, now.Overlays["heart rate.new"].Y));
        Assert.Equal([Sim.IRacing], now.Places.Keys);
        Assert.Equal([SessionKind.Race], now.Layouts.Single().When.Sessions);
        Assert.Empty(Directory.GetFiles(_folder, "*unreadable*"));
    }

    /// <summary>A program that his workshop has made reads his settings once before it takes the place of the other one.</summary>
    [Fact]
    public void A_program_that_would_lose_one_of_his_settings_is_noticed()
    {
        var store = new SettingsStore(_folder);
        (store.Master.Look.Padding, store.Master.Race.RedlineByCar["porsche992rgt3"]) = (1.3f, 9100);
        store.Master.Overlays["relative"] = new OverlaySettings { On = true, X = 40 };
        store.Commit();
        store.Flush();
        var his = System.IO.File.ReadAllText(File);
        Assert.Empty(SettingsCheck.Lost(System.Text.Encoding.UTF8.GetBytes(his)));
        // As if this program had another name for one, another kind for the next, and did not know a third any more.
        foreach (var (was, now, lost) in new[]
        {
            ("\"padding\": 1.3", "\"room\": 1.3", "look.room"), ("\"padding\": 1.3", "\"padding\": \"large\"", "look.padding"), ("9100", "9100.5", "race.redlineByCar"),
            ("\"x\": 40", "\"x\": 40, \"tilt\": 3", "overlays.relative"), ("\"race\":", "\"old\": 1, \"race\":", "old"),
        })
        {
            Assert.Contains(was, his, StringComparison.Ordinal);
            Assert.Equal([lost], SettingsCheck.Lost(System.Text.Encoding.UTF8.GetBytes(his.Replace(was, now, StringComparison.Ordinal))));
        }
        // What an older version has left there belongs to nobody. Without this no change would ever pass after an update that has dropped a setting.
        System.IO.File.WriteAllText(File, his.Replace("\"race\":", "\"old\": 1, \"race\":", StringComparison.Ordinal));
        Assert.Empty(SettingsCheck.Lost(SettingsCheck.AsHeHasThem(File)!));
        Assert.Null(SettingsCheck.AsHeHasThem(Path.Combine(_folder, "nowhere.json")));
    }

    [Fact]
    public void Settings_from_an_editor_that_puts_a_mark_in_front_of_the_text_are_read()
    {
        System.IO.File.WriteAllText(File, """{"engineer":{"volume":0.5}}""", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var store = new SettingsStore(_folder);
        Assert.Equal(("", 0.5f), (store.Problem, store.Current.Engineer.Volume));
    }

    [Fact]
    public void Good_settings_that_somebody_else_holds_open_are_not_overwritten_with_start_values()
    {
        var first = new SettingsStore(_folder);
        first.Master.Engineer.Volume = 0.5f;
        first.Commit();
        first.Flush(last: true);
        using (new FileStream(File, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var store = new SettingsStore(_folder);
            Assert.Contains("does not touch your file", store.Problem);
            store.Master.Engineer.Volume = 0.1f;
            store.Commit();
            Assert.Equal(0.1f, store.Current.Engineer.Volume);
            store.Flush(last: true);
        }
        Assert.Equal(0.5f, new SettingsStore(_folder).Current.Engineer.Volume);
    }

    /// <summary>Until 0.1.0 no seconds ahead in Inputs meant: without the other lap.</summary>
    [Theory]
    [InlineData("", "0", null, "none")]
    [InlineData("", "2", "2", null)]
    [InlineData("\"clip\": {}, ", "0", "0", null)]
    public void Inputs_without_another_lap_stay_without_one(string newer, string ahead, string? stays, string? compare)
    {
        var inputs = $$$"""{ "inputs": { "options": { "ahead": "{{{ahead}}}" } } }""";
        System.IO.File.WriteAllText(File, $$$"""{ {{{newer}}}"overlays": {{{inputs}}}, "layouts": [ { "name": "Night", "overlays": {{{inputs}}} } ] }""");
        var now = new SettingsStore(_folder).Current;
        foreach (var overlays in new[] { now.Overlays, now.Layouts.Single().Overlays })
            Assert.Equal((stays, compare), (overlays["inputs"].Options.GetValueOrDefault("ahead"), overlays["inputs"].Options.GetValueOrDefault("compare")));
    }
}
