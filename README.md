# MacroPedal

Turn a PXN V9 Gen 2 pedal set (and optionally the PXN shifter) into remappable keyboard hotkeys on Windows — e.g. a stream mute button or a bleep key — the same way you'd bind a macro key.

- Each pedal works like a physical button: its binding goes down when you push the pedal and comes up when you lift it, so a quick press is a tap and holding the pedal holds the input. No mode toggle.
- Bind any key or combo (including F13-F24) or a mouse button (left, right, middle, 4, 5), optionally with Ctrl/Shift/Alt. Click the binding box, then press the key or click the mouse button inside it.
- Per-pedal actuation point and rapid trigger, with live meters. With rapid trigger on, lifting the pedal by that many percent off its deepest point releases, and pushing it back in by the same amount presses again, without having to return to the actuation point. Set it to 0 to release only below the actuation point.
- Shifter tab (appears only when a shifter is detected): record each gear's stick position and bind a hotkey to it. Reverse is told apart from 6th by the stick's push-down. The Lo/Hi and P buttons are learnable.
- One master on/off toggle (window or tray). Closing to the tray is optional; there is no autostart.
- When the pedals are plugged into a wheel instead of the PC, they are simply not seen, so nothing fires.

## Hardware

| Device | USB ID |
|---|---|
| PXN V9 Gen 2 pedals | `VID_36E6 PID_4001` |
| PXN shifter | `VID_11FF PID_B772` |

Input is read as raw HID reports (no drivers needed). Pedals: three 16-bit values at report bytes 2–3, 4–5 and 6–7. Shifter: stick X/Y at bytes 5/6, buttons as bits in bytes 1–2 (push-down is byte 1, bit `0x80`).

## Install

Download `MacroPedal-vX.Y.Z-setup.exe` from the [latest release](https://github.com/Glitxhhh/MacroPedal/releases/latest) and run it. It installs to `C:\Program Files\Glitxh\MacroPedal`, adds a Start menu entry (optional desktop shortcut) and an uninstaller. A portable `MacroPedal-vX.Y.Z-win-x64.exe` is also attached to each release.

## Build

Requires the .NET 9 SDK.

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist
```

To build the installer, install [Inno Setup](https://jrsoftware.org/isinfo.php) and run `ISCC /DAppVersion=0.1.2 installer\MacroPedal.iss` (output: `dist\MacroPedal-v0.1.2-setup.exe`).

`install.ps1` (run as admin) copies `dist\MacroPedal.exe` to `C:\Program Files\Glitxh\MacroPedal` and updates the Start menu shortcut.

Settings live in `%APPDATA%\Glitxh\MacroPedal\config.json`.

`prototype/` holds the original Python probes used to work out the report layouts.

## Contributing

Feature ideas and bug reports are welcome in [Issues](https://github.com/Glitxhhh/MacroPedal/issues).

Only the PXN V9 Gen 2 pedals and PXN shifter are supported right now. If you have other pedals, shifters, wheels or button boxes, pull requests adding support for them are welcome. Include the device's USB VID/PID and its HID report layout (a probe script in `prototype/` is a good place to start), and add it to the Hardware table above.

## License

MIT. See [LICENSE](LICENSE).
