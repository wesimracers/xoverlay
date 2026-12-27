using InputForge.Core;

namespace InputForge.Tests;

public sealed class ConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inputforge-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    [Fact]
    public void FirstLoadCreatesStarterConfigWithAllMappingsDisabled()
    {
        var store = new ConfigStore(_dir);
        var r = store.Load();
        Assert.Null(r.Warning);
        Assert.True(File.Exists(store.FilePath));
        var p = Assert.Single(r.Config.Profiles);
        Assert.NotEmpty(p.Mappings);
        Assert.All(p.Mappings, m => Assert.False(m.Enabled));
        Assert.All(p.Mappings, m => Assert.Null(MappingValidator.Validate(m, r.Config)));
    }

    [Fact]
    public void SaveAndLoadRoundTrips()
    {
        var store = new ConfigStore(_dir);
        var cfg = new AppConfig
        {
            ActiveProfile = "Racing",
            Profiles =
            {
                new Profile { Name = "Desktop" },
                new Profile
                {
                    Name = "Racing",
                    Mappings =
                    {
                        new Mapping { Input = "Joy:Simucube 2 Sport:Button 7", Action = new ActionSpec { Type = ActionType.SendKeys, Keys = "Esc" } },
                        new Mapping { Input = "Mouse:X1", Layer = 2, Block = false, Note = "n",
                            Action = new ActionSpec { Type = ActionType.Launch, Path = "%WINDIR%\\notepad.exe", Arguments = "a b" } },
                    },
                },
            },
        };
        Assert.True(store.TrySave(cfg, out var err), err);
        Assert.True(store.TrySave(cfg, out err), err); // second save exercises File.Replace + .bak
        Assert.True(File.Exists(store.FilePath + ".bak"));

        var loaded = store.Load().Config;
        Assert.Equal("Racing", loaded.ActiveProfile);
        Assert.Equal(2, loaded.Profiles.Count);
        var m = loaded.Profiles[1].Mappings[1];
        Assert.Equal(ActionType.Launch, m.Action.Type);
        Assert.Equal("%WINDIR%\\notepad.exe", m.Action.Path);
        Assert.Equal(2, m.Layer);
        Assert.False(m.Block);
        Assert.Equal(ConfigStore.Serialize(cfg), ConfigStore.Serialize(loaded));
    }

    [Fact]
    public void EnumsAreWrittenAsText()
    {
        var json = ConfigStore.Serialize(Presets.CreateStarterConfig());
        Assert.Contains("\"SendKeys\"", json);
        Assert.Contains("\"ShiftHold\"", json);
    }

    [Fact]
    public void CorruptFileIsPreservedAndReplacedWithStarter()
    {
        Directory.CreateDirectory(_dir);
        var store = new ConfigStore(_dir);
        File.WriteAllText(store.FilePath, "{ this is not json");
        var r = store.Load();
        Assert.NotNull(r.Warning);
        Assert.Single(r.Config.Profiles);
        Assert.Single(Directory.GetFiles(_dir, "config.corrupt-*.json"));
    }

    [Fact]
    public void UnknownEnumValueIsTreatedAsCorrupt()
    {
        Directory.CreateDirectory(_dir);
        var store = new ConfigStore(_dir);
        File.WriteAllText(store.FilePath, """{"Profiles":[{"Name":"x","Mappings":[{"Input":"Key:A","Action":{"Type":"Teleport"}}]}]}""");
        var r = store.Load();
        Assert.NotNull(r.Warning);
    }

    [Fact]
    public void TolerantParsingCommentsTrailingCommasUnknownFields()
    {
        var cfg = ConfigStore.Deserialize("""
        {
          // comment
          "activeprofile": "Missing",
          "SomethingNew": 42,
          "Profiles": [
            { "Name": "A", "Mappings": [ { "Input": "Key:F13", "Layer": 99, "Action": { "Type": "SendKeys", "Keys": "Enter" } }, ] },
            { "Name": "a" },
            null,
          ],
        }
        """);
        Assert.Equal("A", cfg.ActiveProfile); // missing active profile falls back to first
        Assert.Equal(2, cfg.Profiles.Count);
        Assert.Equal("a (2)", cfg.Profiles[1].Name); // duplicate names are made unique
        Assert.Equal(AppConfig.MaxLayer, cfg.Profiles[0].Mappings[0].Layer); // clamped
    }

    [Fact]
    public void EmptyConfigGetsDefaultProfile()
    {
        var cfg = ConfigStore.Deserialize("{}");
        Assert.Single(cfg.Profiles);
        Assert.Equal(cfg.Profiles[0].Name, cfg.ActiveProfile);
    }

    [Fact]
    public void CloneIsDeep()
    {
        var a = Presets.CreateStarterConfig();
        var b = a.Clone();
        b.Profiles[0].Mappings[0].Action.Keys = "Changed";
        b.Profiles[0].Name = "Other";
        Assert.NotEqual("Changed", a.Profiles[0].Mappings[0].Action.Keys);
        Assert.Equal("Default", a.Profiles[0].Name);
    }

    [Theory]
    [InlineData(ActionType.SendKeys, false)]
    [InlineData(ActionType.TypeText, false)]
    [InlineData(ActionType.Launch, false)]
    [InlineData(ActionType.MouseButton, false)]
    [InlineData(ActionType.ShiftHold, false)]
    [InlineData(ActionType.SwitchProfile, false)]
    [InlineData(ActionType.None, true)]
    public void ValidatorRequiresActionParameters(ActionType type, bool validWhenEmpty)
    {
        var m = new Mapping { Input = "Key:F13", Action = new ActionSpec { Type = type } };
        Assert.Equal(validWhenEmpty, MappingValidator.Validate(m) is null);
    }

    [Fact]
    public void ValidatorChecksProfileExists()
    {
        var cfg = new AppConfig { Profiles = { new Profile { Name = "A" } } };
        var m = new Mapping { Input = "Key:F13", Action = new ActionSpec { Type = ActionType.SwitchProfile, Profile = "B" } };
        Assert.NotNull(MappingValidator.Validate(m, cfg));
        m.Action.Profile = ActionSpec.NextProfile;
        Assert.Null(MappingValidator.Validate(m, cfg));
    }

    [Fact]
    public void ValidatorRejectsHoldOnWheel()
    {
        var m = new Mapping { Input = "Mouse:WheelUp", Action = new ActionSpec { Type = ActionType.ShiftHold, Layer = 1 } };
        Assert.NotNull(MappingValidator.Validate(m));
    }

    [Fact]
    public void AllPresetsAreValid()
    {
        foreach (var p in Presets.All)
            Assert.Null(MappingValidator.Validate(new Mapping { Input = "Key:F13", Action = p.Action }));
    }
}
