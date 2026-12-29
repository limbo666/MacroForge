<p align="center">
  <img src="Assets/logo.png" alt="MacroForge Logo" width="128" height="128" />
</p>

<h1 align="center">MacroForge</h1>

<p align="center">
  <strong>Modern, transparent, zero-dependency USB HID configurator &amp; verifier for programmable mini macro keypads on Windows.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-1.0.0.3-38bdf8" alt="Version 1.0.0.3" />
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-1f6feb" alt="Windows x64" />
  <img src="https://img.shields.io/badge/license-MIT-2ea043" alt="MIT License" />
  <img src="https://img.shields.io/badge/built%20with-.NET%208%20WPF-555555" alt=".NET 8 WPF" />
</p>

<p align="center">
  Created by <strong>Nikos Georgousis</strong> — <a href="https://www.georgousis.info"><em>Hand Water Pump</em></a>
</p>

---

## Overview

**MacroForge** is a clean, standalone Windows desktop utility (`MacroForge.exe`) built to replace the clunky generic software shipped with programmable Chinese mini macro keypads (`VID 0x1189`). It talks directly to the keypad's vendor-defined USB HID interface (`MI_00`) using pure Win32 P/Invoke—**no extra drivers, no installers, and no external NuGet dependencies**.

A lot of macro keypads from AliExpress and other online stores come with software that barely does the job and leaves you guessing what actually got written to your device. **MacroForge** puts you back in control with full 3-bank reading, safe staged editing, JSON backups, live macro recording, verified flash-and-read-back integrity checks, and complete protocol documentation.

---

## Key Features (v1.0.0.3)

- **3-Bank Live Read, Diff & Verified Flashing:**
  - Automatically detects compatible `VID 0x1189` keypads on `MI_00` (`usage_page = 0xFF00`) with a live connection status pill and **Auto-Read** toggle.
  - Safely reads all **3 onboard memory banks** (`Bank 1`, `Bank 2`, `Bank 3`) with zero writes to flash.
  - Tracks every change as **Synced** (green), **Modified** (amber), **Empty** (gray), or **Selected** (sky blue) with a live **`Flash & Verify (N)`** counter.
  - **`⚡ Flash & Verify`** runs the full pipeline: `WRITE (03 FE)` → `COMMIT (03 FD FE FF)` → `READ BACK (03 FA)` → per-control verification match.
- **Interactive Rotating Macropad Canvas (`0° / 90° / 180° / 270°`):**
  - Default **`0° Portrait`** mirrors the physical desk layout (USB left, 2 small knobs + 1 larger right knob on top, `K4/K8/K12` → `K1/K5/K9`).
  - Rotates both the **3×4 key matrix** and all **3 rotary encoders** live, automatically updating orientation-aware LED wave direction tooltips.
  - Crisp diagonal knob rotation controls (`↘` Rotate Left · `●` Press · `↙` Rotate Right) with descriptive tooltips.
- **Self-Guided 5-Tab Control Editor:**
  - Plain-English **Current Action** preview banner on every selected key or encoder.
  - **`Key`:** All 8 modifiers (`LCtrl`, `LShift`, `LAlt`, `LWin`, `RCtrl`, `RShift`, `RAlt`, `RWin`), full HID usage dropdown (custom dark theme), and quick presets.
  - **`Text`:** Direct plain-text entry (up to **19 characters**)—auto-adds `Shift` for capitals and symbols with no macro setup needed.
  - **`Macro`:** Visual step-by-step **Sequence Timeline** with clickable chip removal **plus a Live Macro Recorder** (`● Record` / `■ Stop`) that captures keyboard presses and shortcuts while ignoring mouse clicks and delays.
  - **`Media` & `Mouse`:** All 17 verified Consumer Control codes and 11 Mouse/Wheel actions, with active sky-blue highlighting when read from the device.
  - Per-key **Delay (ms)** editor with quick presets (`0`, `10`, `25`, `50`, `100` ms).
- **Verified RGB / LED Matrix Control:**
  - All **6 hardware-verified modes** (`Off`, `Solid`, `Upwave`, `Dnwave`, `Flash`, `White`) and **7 calibrated colors** (`Red`, `Yellow`, `Green-Yellow`, `Green`, `Cyan`, `Blue`, `Magenta`).
  - Sends the verified `type = 0x08` packet to the active bank (`0xB0` target) with commit `03 FD FE FF`.
- **Backup, Restore & Verification Console:**
  - Full 3-bank **Backup JSON** / **Restore** compatible with the included Python backup script.
  - Docked bottom **Communication & Verification Log** with **`Summary`**, **`Hex Packets`**, and **`Verification Diff`** tabs.
- **Desktop Polish:**
  - First-run **Quick Start Guide** (re-openable anytime from the top **`Guide`** button) and dark-themed **About** dialog.
  - Multi-monitor-aware, DPI-scaled persistent window placement saved to `%LocalAppData%\MacroForge\settings.json` (sanitized against minimized/off-screen coordinates).

---

## Hardware Compatibility & Protocol

Full protocol details, disassembly notes, and live verification logs live in [`docs/protocol.md`](docs/protocol.md).

| Property | Value |
| :--- | :--- |
| **Vendor ID (VID)** | `0x1189` |
| **Product IDs (PID)** | `0x8840` *(live verified)* · `0x8830–0x8833` *(from vendor Qt5 `.data`)* |
| **Config Interface** | `MI_00` (`usage_page = 0xFF00`, `usage = 0x01`) |
| **Report Format** | Report ID `0x03`, 64-byte Input & Output (`65` bytes total) |
| **Layout** | **12 keys** (`0x01–0x0C`) + **3 rotary encoders** (`0x10–0x18`) × **3 banks** |
| **Macro Capacity** | Up to **19 `(modifier, keycode)` pairs** per control |
| **LED Modes (`0xB0`, `type = 0x08`)** | `0` Off · `1` Solid · `2` Upwave · `3` Dnwave · `4` Key Flash · `5` Full White |
| **LED Colors (calibrated)** | `1` Red · `2` Yellow · `3` Green-Yellow · `4` Green · `5` Cyan · `6` Blue · `7` Magenta |

**Key hardware quirks handled automatically:**
1. **Delay endianness flip:** `buf[5..6]` is **little-endian** on write (`0xFE`) and **big-endian** on read-back (`0xFA`).
2. **Out-of-order knob dumps:** Bank 3 returns encoder IDs out of order—MacroForge always indexes by `buf[2]` (Key ID).
3. **Write-only LEDs:** The firmware does not return `0xB0` LED state in `0xFA` bank dumps.

---

## Quick Start

### Run MacroForge
Launch the compiled release binary:
```powershell
"new app\HidForgePro\bin\Release\net8.0-windows\MacroForge.exe"
```

### Build from Source
Requires Windows 10/11 and the **.NET 8 SDK** (or newer):
```powershell
dotnet build "new app\HidForgePro\HidForgePro.csproj" -c Release
```


---

## Project Structure

```text
MINI Keyboard/
├── README.md
├── assets/
│   └── logo.png                      # MacroForge logo
├── docs/
│   └── protocol.md                   # Verified USB HID protocol & hardware notes
├── tools/
│   ├── backup_config.py              # Read-only 3-bank JSON backup tool
│   ├── test_leds.py                  # Interactive LED mode/color sweep tool
│   └── make_icon.ps1                 # Transparent PNG & multi-size .ico generator
├── backups/                          # Timestamped 3-bank JSON backups
└── new app/
    └── HidForgePro/                  # MacroForge (.NET 8 WPF application)
        ├── HidForgePro.csproj        # Builds MacroForge.exe (zero NuGet deps)
        ├── Assets/                   # Embedded logo.png & app.ico
        ├── Models/                   # ControlSlot, BankState, BackupDocument, logs
        ├── Protocol/                 # Win32 HID transport, opcodes, keycode tables
        ├── App.xaml / App.xaml.cs    # Dark graphite Command Center theme
        ├── MainWindow.xaml / .cs     # 3-pane workspace, rotating pad, live recorder
        ├── WelcomeWindow.xaml / .cs  # First-run Quick Start Guide dialog
        └── AboutWindow.xaml / .cs    # Styled About dialog
```



---

## License

Licensed under the **MIT License**.

Copyright © 2026 **Nikos Georgousis** — [*Hand Water Pump*](https://www.georgousis.info)
