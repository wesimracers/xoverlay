using System.Text;
using Wsr.Core.Buttons;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>An engine with a clock of its own. Everything it does is written down as "milliseconds what": "0 +Ctrl, 20 +C, 80 -C, 80 -Ctrl".</summary>
internal sealed class ButtonsBench
{
    private readonly StringBuilder _log = new();
    private readonly double _start = 100;
    private double _now = 100;

    public ButtonsBench(params Mapping[] mappings) : this(new ButtonSettings { Always = [], Profiles = [new ButtonProfile { Mappings = [.. mappings] }] }) { }

    public ButtonsBench(ButtonSettings settings)
    {
        Settings = settings;
        Contacts = new ContactFilter((input, down) =>
        {
            if (down) Engine!.Press(input, _now);
            else Engine!.Release(input, _now);
        });
        Engine = new ButtonEngine(Contacts.IsKnob);
        Use(settings.Profiles[0]);
    }

    public ButtonSettings Settings { get; }
    public ButtonEngine Engine { get; }
    /// <summary>Before the engine, as in the app. Only <see cref="Close"/> and <see cref="Open"/> go through it.</summary>
    public ContactFilter Contacts { get; }
    /// <summary>Keys that are down now, by name.</summary>
    public HashSet<string> Down { get; } = [];
    public int Talking { get; private set; }

    /// <summary>What happened since the last look.</summary>
    public string Log
    {
        get
        {
            var text = _log.ToString();
            _log.Clear();
            return text;
        }
    }

    public static Mapping Map(string input, ActionKind kind, string value = "", int layer = 0, Trigger when = Trigger.Press, bool tap = false, bool block = true) => new()
    {
        Input = input, Layer = layer, When = when, Block = block,
        Action = new ButtonAction { Kind = kind, Tap = tap, Keys = value, Text = value, Path = value, Command = value, Profile = value, Layer = kind is ActionKind.ShiftHold or ActionKind.ShiftToggle ? int.Parse(value) : 1 },
    };

    public static Mapping Send(string input, string keys, int layer = 0, Trigger when = Trigger.Press, bool tap = false, bool block = true) => Map(input, ActionKind.SendKeys, keys, layer, when, tap, block);

    public static InputId Id(string text) => InputId.TryParse(text, out var input) ? input : throw new ArgumentException(text);

    public void Use(ButtonProfile? profile) => Do(engine => engine.Use(new ButtonPlan(Settings, profile), _now));

    public string Press(string input) => Do(engine => engine.Press(Id(input), _now));

    public string Release(string input) => Do(engine => engine.Release(Id(input), _now));

    /// <summary>The contact of the button closes, which is not always a press.</summary>
    public string Close(string input) => Do(_ => Contacts.Press(Id(input), _now));

    public string Open(string input) => Do(_ => Contacts.Release(Id(input), _now));

    /// <summary>The finger leaves, if it has not yet. Returns what happened until everything is quiet.</summary>
    public string Finish(string input)
    {
        Open(input);
        Wait(3000);
        return Log;
    }

    /// <summary>Down for so many milliseconds. Returns what happened until everything is quiet.</summary>
    public string Click(string input, double milliseconds = 80)
    {
        Press(input);
        Wait(milliseconds);
        Release(input);
        Wait(3000);
        return Log;
    }

    public string Do(Action<ButtonEngine> action)
    {
        action(Engine);
        Collect();
        return _log.ToString();
    }

    /// <summary>Lets time pass; the engine is called exactly when it asked for it.</summary>
    public void Wait(double milliseconds)
    {
        var until = _now + (milliseconds / 1000);
        while (Math.Min(Engine.NextDue, Contacts.NextDue) is var due && due <= until)
        {
            Assert.True(due >= _now - 1e-9, "the engine asks to be called in the past, that would never end");
            _now = Math.Max(_now, due);
            Do(engine =>
            {
                Contacts.Tick(_now);
                engine.Tick(_now);
            });
        }
        _now = until;
    }

    public void Restart() => _log.Clear();

    private void Collect()
    {
        while (Engine.Outputs.TryDequeue(out var output))
        {
            var key = output.Code switch { 1 => "LeftClick", 2 => "RightClick", 4 => "MiddleClick", 5 => "X1Click", 6 => "X2Click", var code => Keys.NameOf(code) };
            if (output.Kind == OutputKind.Key && (output.Down ? !Down.Add(key) : !Down.Remove(key))) key += " again";
            if (output is { Kind: OutputKind.Command, Command.Kind: Util.CommandKind.Talk }) Talking += output.Command.Released ? -1 : 1;
            var what = output.Kind switch
            {
                OutputKind.Key => (output.Down ? "+" : "-") + key,
                OutputKind.Lift => $"lift {(KeyMods)output.Code}",
                OutputKind.Wheel => $"{(MouseButton)output.Code}",
                OutputKind.Text => $"\"{output.Action!.Text}\"",
                OutputKind.Launch => $"start {output.Action!.Path}",
                OutputKind.Profile => $"profile {output.Action!.Profile}",
                _ => output.Command + (output.Command.Released ? " ends" : ""),
            };
            if (_log.Length > 0) _log.Append(", ");
            _log.Append($"{Math.Round((_now - _start) * 1000)} {what}");
        }
    }
}
