# InputForge

Map **any keyboard key, mouse button / wheel, or sim-wheel / controller button** (e.g. Simucube Savu Sport) to:

- a key or combo: `Enter`, `Esc`, `A`, `7`, `Ctrl+Shift+Esc`, `Win+Tab`, `MediaNext`, `VolumeUp`…
- typed text
- opening an app, file, folder or URL
- a mouse click or scroll
- a **shift layer** (hold one button to give every other button a second function)
- a profile switch

Windows 10/11, single portable `.exe`, tray icon, no install.

## Download

| File | Size | Needs |
|---|---|---|
| **[InputForge.exe](https://github.com/wesimracers/inputforge/raw/main/dist/InputForge.exe)** | SIZE MB | nothing, .NET is inside |
| [InputForge-small-needs-dotnet10.zip](https://github.com/wesimracers/inputforge/raw/main/dist/InputForge-small-needs-dotnet10.zip) | 1 MB | the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |

Put it where you like and start it. The program is not signed, so Windows may say *"Windows protected your PC"*: click **More info**, then **Run anyway**. The checksums are in [dist/BUILD.txt](dist/BUILD.txt).

---

## Quick start

1. Run `InputForge.exe`. It starts with a **Default** profile that has your example mappings, all **disabled**:
   | Input | Action |
   |---|---|
   | Mouse X1 (back) | Enter |
   | Mouse X2 (forward) | Task View (`Win+Tab`, the Windows equivalent of Mission Control) |
   | Mouse middle | Task Manager (`Ctrl+Shift+Esc`) |
   | Wheel button 1 | Esc |
   | Wheel button 2 (hold) | Shift layer 1 |
   | Wheel button 3 on shift layer 1 | Media next |
2. Double-click a row → **Detect…** → press the real button you want → OK. Then tick **On**.
3. **Add mapping…** for anything else. *Quick pick* has ready-made actions (Task Manager, Task View, media keys, show desktop, lock PC…).

Changes apply instantly and are saved automatically. Closing the window keeps it running in the tray.

**Pause everything:** `Ctrl+Alt+F12` (change it in *File → Settings*) or the tray menu. The tray icon turns grey while paused.

## Simucube Savu Sport / other wheels

- The wheel's buttons reach Windows through the Simucube base / Link Hub as a standard game controller. InputForge reads it with DirectInput in background mode, so it works while a game has focus and doesn't interfere with force feedback.
- Press a wheel button: the status bar shows its name, e.g. `Joy:Simucube 2 Sport:Button 7`. **Detect…** fills it in for you.
- Up to 128 buttons and 4 POV hats per device. The 7-way switches and encoders show up as buttons (or hat directions), and both work. Short encoder pulses are caught by buffered reads.
- **"Match this button on any controller"** stores `Joy:*:Button 7`, which keeps working if Windows renames the device.
- Games **still see** wheel buttons: Windows can't hide controller input. Use buttons the game doesn't bind, or unbind them in the game.
- The clutch paddles are analog axes and can't be mapped in this version.

## Shift layers

1. Map a button to **Shift layer (hold)**, layer 1.
2. Add mappings with **Layer: Shift layer 1** for other buttons.
3. While the shift button is held, those buttons use their layer-1 action. Buttons with no layer-1 mapping keep their Base action.

*Shift layer (toggle)* turns a layer on and off with each press. Up to 3 layers.

## Good to know

- **Block** (keyboard and mouse only) hides the original key or click from other apps. Untick it to let both happen.
- Mapped keys **follow the button**: hold the button and the key stays held, which suits games.
- **Run as administrator** (File menu) if the target app or game runs elevated. Windows silently blocks keys sent to elevated apps from a normal process.
- Anti-cheat titles may ignore injected keys. That's a game limitation.
- InputForge **never logs keystrokes**. The log only records start/stop, controller connect/disconnect and errors.

## Input format (for hand-editing)

| Kind | Examples |
|---|---|
| Keyboard | `Key:F13`, `Key:CapsLock`, `Key:A`, `Key:VK0x7C` |
| Mouse | `Mouse:Left` `Right` `Middle` `X1` `X2` `WheelUp` `WheelDown` `WheelLeft` `WheelRight` |
| Controller | `Joy:<device name>:Button 1`…`Button 128`, `Joy:<device>:POV1 Up` (`Up/Right/Down/Left`), `Joy:*:Button 5` = any controller |

## Files

- Config: `%APPDATA%\InputForge\config.json` (previous version kept as `config.json.bak`).
- Portable mode: put an empty `portable.txt` (or a `config.json`) next to the exe, and everything is stored beside it.
- Log: `inputforge.log` in the same folder (max 1 MB, rotated).
- A broken config is never lost: it's kept as `config.corrupt-<time>.json` and a fresh one is started.

## Troubleshooting

| Problem | Fix |
|---|---|
| Wheel not listed | Power on the base/hub, then *Controllers → Refresh*. Check it shows in *Controllers → Windows game controller settings* (`joy.cpl`). |
| Keys don't reach a game/app | Run InputForge as administrator (File menu). |
| A key seems stuck | Press and release the input again, or toggle pause twice (`Ctrl+Alt+F12`). |
| Something blocks a normal key/click | Pause with the hotkey or tray, then fix or disable the mapping. |

---

## Build from source

Requirements: .NET 10 SDK (Windows, or Linux/macOS with `EnableWindowsTargeting`, already set).

```bash
dotnet test
```

```bash
dotnet publish src/InputForge/InputForge.csproj -c Release -r win-x64 --self-contained true -p:EnableCompressionInSingleFile=true -o dist
```

The small exe (needs the .NET 10 Desktop Runtime installed):

```bash
dotnet publish src/InputForge/InputForge.csproj -c Release -r win-x64 --self-contained false -o dist-small
```

### Layout

```
src/InputForge.Core/      platform-independent, fully unit-tested
  MappingEngine.cs        input events -> output commands (press/release mirroring, shift layers,
                          blocking decisions, ref-counted output keys, on/off hotkey)
  InputId.cs, KeyNames.cs input identifiers, key names, combo parsing
  Model.cs, ConfigStore.cs, MappingValidator.cs, Presets.cs
src/InputForge/           Windows app (WinForms)
  Platform/HookThread.cs      low-level keyboard/mouse hooks on a dedicated thread (re-armed every 60 s)
  Platform/JoystickReader.cs  DirectInput controllers (128 buttons, POV hats, hot-plug)
  Platform/OutputExecutor.cs  SendInput (scan codes + VK), text, app launching
  AppHost.cs                  wires hooks + controllers -> engine -> output
  UI/                         main window, mapping editor, detect/record dialogs, settings
tests/InputForge.Tests/   xUnit tests for the core
tools/make_icon.py        regenerates app.ico
```

Reliability notes: hooks run on their own high-priority thread with a message loop, so a busy UI can't lag system input. Exceptions never escape into the hook chain. Output runs on a separate ordered queue that never blocks a hook. Releasing an input always undoes exactly what pressing it did, even if the layer, profile or config changed in between. Disconnecting a controller or exiting releases every held key.

## License

[MIT](LICENSE): use it, change it, do whatever you want with it. What comes from others stands in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
