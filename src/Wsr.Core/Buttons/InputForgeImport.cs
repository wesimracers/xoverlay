using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <param name="Settings">Null = the file could not be read.</param>
/// <param name="Notes">What is different from now on or could not be taken over. One plain sentence each.</param>
public sealed record ButtonImport(ButtonSettings? Settings, IReadOnlyList<string> Notes);

/// <summary>Takes over the settings of InputForge, the button program this app replaces. The old file is only read.</summary>
public static class InputForgeImport
{
    /// <param name="file">Content of InputForge's config.json.</param>
    /// <param name="current">Settings the import is added to; nothing in them is lost and the object is not changed. Null = start settings.</param>
    public static ButtonImport Read(ReadOnlySpan<byte> file, ButtonSettings? current = null)
    {
        var old = Parse(file);
        old?.Profiles?.RemoveAll(profile => profile is null);
        if (old is not { Profiles.Count: > 0 }) return new ButtonImport(null, ["This is not a settings file of InputForge. Its name is config.json, usually in %AppData%\\InputForge."]);
        return new Import(old, Copy(current ?? new ButtonSettings())).Run();
    }

    /// <summary>
    /// The folders from which buttons start the old overlay program. It keeps its settings beside itself, wherever the driver has put it on this PC.
    /// To look into one on another computer Windows logs in there with his account, and waits twenty seconds when nobody answers.
    /// </summary>
    public static IReadOnlyList<string> OverlayFolders(ReadOnlySpan<byte> file) =>
    [
        .. (Parse(file)?.Profiles ?? []).SelectMany(profile => profile?.Mappings ?? []).Select(line => line?.Action?.Path?.Trim().Trim('"') ?? "")
            .Where(path => path.EndsWith($"\\{OverlayProgram}", StringComparison.OrdinalIgnoreCase) && path[0] is not ('\\' or '/'))
            .Select(path => path[..^(OverlayProgram.Length + 1)]).Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    private const string OverlayProgram = "OverlayApp.exe";

    private static OldConfig? Parse(ReadOnlySpan<byte> file)
    {
        try
        {
            return JsonSerializer.Deserialize(file.StartsWith("\uFEFF"u8) ? file[3..] : file, OldConfigJson.Default.OldConfig);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ButtonSettings Copy(ButtonSettings settings) => JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJson.Default.ButtonSettings), SettingsJson.Default.ButtonSettings)!;

    private sealed class Import(OldConfig old, ButtonSettings settings)
    {
        private readonly List<string> _notes = [];
        private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

        public ButtonImport Run()
        {
            if (settings.Profiles is [{ Mappings.Count: 0 }]) settings.Profiles.Clear();
            var added = new List<(ButtonProfile Profile, OldProfile Old)>();
            foreach (var profile in old.Profiles!)
            {
                var wish = string.IsNullOrWhiteSpace(profile!.Name) ? "Profile" : profile.Name.Trim();
                var name = wish;
                for (var number = 2; settings.Profiles.Exists(other => other.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); number++) name = $"{wish} ({number})";
                _names.TryAdd(wish, name);
                added.Add((new ButtonProfile { Name = name }, profile));
                settings.Profiles.Add(added[^1].Profile);
            }
            settings.ActiveProfile = _names.GetValueOrDefault(old.ActiveProfile?.Trim() ?? "", added[0].Profile.Name);
            foreach (var (profile, from) in added)
                foreach (var line in from.Mappings ?? [])
                    if (line is not null && Take(line, profile) is { } mapping)
                    {
                        profile.Mappings.Add(mapping);
                        if (!mapping.On) continue;
                        if (ButtonCheck.Problem(mapping, settings) is { } problem) _notes.Add($"{Where(mapping)} does not work yet. {problem}");
                        else if (ButtonCheck.IsDouble(profile.Mappings, mapping)) _notes.Add($"{Where(mapping)} is there twice. Only the first line works.");
                    }
            TakeHotkey();
            return new ButtonImport(settings, _notes);
        }

        private Mapping? Take(OldMapping line, ButtonProfile profile)
        {
            if (!InputId.TryParse(line.Input ?? "", out var input))
            {
                _notes.Add($"A line of the profile {profile.Name} was left out: its button \"{line.Input}\" cannot be read.");
                return null;
            }
            if (input is { Kind: InputKind.Controller, Device: not InputId.AnyDevice }) input = input with { Device = DeviceFor(input.Device).Id };
            var mapping = new Mapping { Input = input.ToString(), Layer = Math.Clamp(line.Layer, 0, ButtonSettings.MaxLayer), Block = line.Block, On = line.Enabled, Note = line.Note?.Trim() ?? "" };
            var action = line.Action ?? new OldAction();
            if (!Enum.TryParse<ActionKind>(action.Type, ignoreCase: true, out var kind) || kind == ActionKind.App || char.IsDigit(action.Type![0]))
            {
                _notes.Add($"{Where(mapping)} was left out: its action \"{action.Type}\" is unknown.");
                return null;
            }
            mapping.Action = new ButtonAction
            {
                Kind = kind, Keys = action.Keys?.Trim() ?? "", Text = action.Text ?? "", Path = action.Path?.Trim() ?? "", Arguments = action.Arguments?.Trim() ?? "", Folder = action.WorkingDirectory?.Trim() ?? "",
                Layer = action.Layer ?? 1, Profile = _names.GetValueOrDefault(action.Profile?.Trim() ?? "", action.Profile?.Trim() ?? ""),
                Button = Enum.TryParse<MouseButton>(action.Button, ignoreCase: true, out var button) ? button : MouseButton.Left,
            };
            if (kind == ActionKind.Launch) ReplaceOverlayApp(mapping);
            return mapping;
        }

        /// <summary>InputForge knew controllers only by the name Windows gives them, and called a second equal one "Name #2".</summary>
        private InputDevice DeviceFor(string name)
        {
            var number = name.LastIndexOf(" #", StringComparison.Ordinal);
            var model = number > 0 && int.TryParse(name.AsSpan(number + 2), out _) ? name[..number] : name;
            var wish = model == name ? name : $"{model} {name[(number + 2)..]}";
            if (settings.Devices.Find(device => device.Model.Equals(model, StringComparison.OrdinalIgnoreCase) && (model == name || device.Name == wish)) is { } known) return known;
            var entry = DeviceMatcher.NewEntry(settings.Devices, model);
            if (model != name) entry.Name = wish;
            settings.Devices.Add(entry);
            return entry;
        }

        /// <summary>Buttons that opened or closed the old overlay program now show and hide the overlays of this one.</summary>
        private void ReplaceOverlayApp(Mapping mapping)
        {
            var action = mapping.Action;
            var opens = action.Path.EndsWith(OverlayProgram, StringComparison.OrdinalIgnoreCase);
            var closes = action.Arguments.Contains(OverlayProgram, StringComparison.OrdinalIgnoreCase) && (action.Path + action.Arguments).Contains("taskkill", StringComparison.OrdinalIgnoreCase);
            if (!opens && !closes) return;
            mapping.Action = new ButtonAction { Kind = ActionKind.App, Command = new AppCommand(CommandKind.ToggleAllOverlays).ToString() };
            _notes.Add($"{Where(mapping)} {(opens ? "opened" : "closed")} the old overlay program. Now it shows or hides the overlays of this app.");
        }

        /// <summary>The key that switched all of InputForge on and off does the same here.</summary>
        private void TakeHotkey()
        {
            var command = new AppCommand(CommandKind.ToggleButtons).ToString();
            var line = settings.Always.Find(mapping => mapping.Action.Command == command);
            if (string.IsNullOrWhiteSpace(old.ToggleHotkey))
            {
                if (line is not null) settings.Always.Remove(line);
            }
            else if (!InputId.TryParse($"Key:{old.ToggleHotkey}", out var key) || key == InputId.Key(0x7B)) _notes.Add($"The on and off key \"{old.ToggleHotkey}\" cannot be used here. It is now {(line is null ? "not set" : ButtonWords.KeysOf(line.Input[4..]))}.");
            else
            {
                if (line is null) settings.Always.Insert(0, line = new Mapping { Action = new ButtonAction { Kind = ActionKind.App, Command = command } });
                line.Input = key.ToString();
            }
        }

        private string Where(Mapping mapping) => !InputId.TryParse(mapping.Input, out var input) ? mapping.Input
            : $"{ButtonWords.NameOf(input)} ({ButtonWords.PlaceOf(input, settings.Devices)}{(mapping.Layer > 0 ? $", layer {mapping.Layer}" : "")})";
    }
}

// InputForge's file. Everything that could be misspelt is read as text, so one bad line does not cost the others.
internal sealed class OldConfig
{
    public string? ActiveProfile;
    public string? ToggleHotkey = "Ctrl+Alt+F12";
    public List<OldProfile?>? Profiles;
}

internal sealed class OldProfile
{
    public string? Name;
    public List<OldMapping?>? Mappings;
}

internal sealed class OldMapping
{
    public string? Input, Note;
    public int Layer;
    public OldAction? Action;
    public bool Block = true, Enabled = true;
}

internal sealed class OldAction
{
    public string? Type = nameof(ActionKind.SendKeys);
    public string? Keys, Text, Path, Arguments, WorkingDirectory, Button, Profile;
    public int? Layer;
}

[JsonSourceGenerationOptions(IncludeFields = true, PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(OldConfig))]
internal sealed partial class OldConfigJson : JsonSerializerContext;
