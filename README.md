# Xinmeng_M1_Controller

**Xinmeng M1 Mouse Control** is a lightweight Windows WPF desktop utility for customizing the **Xinmeng M1** mouse (works across **wired USB**, **2.4GHz wireless dongle**, and **Bluetooth**).

## Features

- **2-Side-Button Customization**
  - Configure **Single Click**, **Double Click** (adjustable window), **Long Press / Hold** (adjustable threshold), and **Hold + Scroll Wheel Chords** (`VolumeControl`, `ZoomControl`, `SwitchTabs`, `HorizontalScroll`, `UndoRedo`) independently for **Side Button 1 (Back)** and **Side Button 2 (Forward)**.
  - **3-Button Simultaneous Combo:** Press **Side Button 1 + Left Click + Right Click** together for `Win+Shift+S` (Windows Snipping Tool screenshot), or customize to any action.
  - Default productivity preset: Side 1 Single Click = Copy (`Ctrl+C`), Double Click = Cut (`Ctrl+X`); Side 2 Single Click = Paste (`Ctrl+V`), Double Click = Undo (`Ctrl+Z`).
  - Supported actions: `KeyCombo` (with live key recorder & hold mode), `MediaControl`, `MouseAction`, `SniperMode`, `RapidFire`, `TextSnippet`, `LaunchApp`, `SwitchProfile`, `Macro`, `Disabled`, and `PassThrough`.
- **Sensitivity & Scroll Control**
  - Live Windows pointer speed (`1–20`), Enhance Pointer Precision, left/right button swap, and double-click speed (`100–900 ms`) with interactive test pad.
  - Vertical scroll lines (`1–20` or full page), horizontal scroll chars, **Scroll Speed Multiplier** (`0.25x–5.00x`), **Natural Scroll**, **Reverse Horizontal Scroll**, and **Shift + Wheel = Horizontal Scroll**.
- **Macro Studio & Profiles**
  - Multi-step macros (`Keyboard`, `Mouse`, Unicode `Text`, `Delay`) with `PlayOnce`, `RepeatWhileHeld`, and `Toggle` modes.
  - Profiles with JSON import/export and optional per-app auto-switching.
- **Lightweight Background Operation**
  - Runs headless in the Windows System Tray (~14 MB RAM, ~0% idle CPU when window is closed), supports `--tray` startup flag, single-instance wake-up, and Windows auto-start.

## Build & Run

Requires **.NET 8+ SDK** on Windows (`x64`):

```powershell
dotnet build MouseCore.sln -c Release
```

Or publish a self-contained single-file executable:

```powershell
.\MouseCore\publish.cmd
```

Output executable: `MouseCore\bin\Release\net8.0-windows\win-x64\publish\Xinmeng M1 Mouse Control.exe`.
