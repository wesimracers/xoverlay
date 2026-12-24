using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-settings").FullName;

    private string File => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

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
}
