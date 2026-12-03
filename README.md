# Joystick Mouse (`GeminiJoysticDriver`)

A lightweight, pure user-space Windows joystick-to-mouse utility written in C# (.NET 10 / WPF) — **no kernel driver required**.

Control your Windows cursor using **Xbox, PlayStation (DualShock / DualSense), or generic DirectInput/HID USB joysticks** with a **recursive 3×3 Quick Target HUD**, smooth analog aiming, 2D scrolling, mode-shift hold buttons, and per-device calibration profiles.
Windows Binary - https://drive.google.com/file/d/1fKvkjDkNnrW0OCqtg7PuKwxEvKVf4OI6/view?usp=sharing
<img width="846" height="633" alt="image" src="https://github.com/user-attachments/assets/4de7281c-70ee-4373-aee9-b4f64ed43fd0" />
<img width="846" height="633" alt="image" src="https://github.com/user-attachments/assets/18e812ef-fc0c-4615-9d65-79bdb600902c" />
<img width="846" height="633" alt="image" src="https://github.com/user-attachments/assets/2b41d14d-34f5-498e-8a9a-49eeefa22423" />
<img width="1920" height="1080" alt="image" src="https://github.com/user-attachments/assets/dc871fca-5a0d-4d3b-b173-2bdb1c35e67f" />

---

## Features

- **Recursive 3×3 Quick Target Mode ("Central Target Mode")**
  - Press the Quick Target button to jump to screen center and display a translucent, click-through 3×3 HUD overlay.
  - Tilt the primary stick in any of the **8 compass directions + center** to snap to one of the 9 cells, then confirm to subdivide that square recursively (configurable depth, default 3 levels → `~71×40 px` on 1080p!).
  - **Option A — Micro-Nudge (Default):** Fine-tune cursor position smoothly inside the active cell with the secondary stick.
  - **Option B — Dual-Stick 81-Zone:** Aim the primary 3×3 cell with the left stick and the nested 3×3 sub-cell simultaneously with the right stick (**81 screen zones in one move**).
  - Supports both **Tap-to-Drill** and **Flick-and-Release** trigger styles, plus one-button **Undo** (zoom out one level) and **Auto-Exit on Click**.
- **Normal Analog Mouse + Mode-Shiftable Right Stick**
  - Primary stick drives smooth relative cursor movement with configurable deadzone and non-linear response curve.
  - Secondary stick defaults to **Smooth 2D Scrolling**, with built-in **Fine / Sniper Cursor** and an extensible **Radial Shortcuts** hook.
  - Bind any button or trigger to **mode-shift while held** (e.g., hold `RT` to temporarily turn the right stick into a Fine Aim cursor, or `LT` for Primary Fine Aim).
- **Split-Stick On-Screen Keyboard (OSK)**
  - Press `Toggle On-Screen Keyboard` (`Back/Select` on gamepads, `Button 6` on generic USB) to open a focus-safe floating keyboard (`WS_EX_NOACTIVATE`) that **never steals focus** from your active text box.
  - **Smart Auto-Docking:** Automatically opens at the **top** of the monitor when your cursor is in the lower half, and at the **bottom** when your cursor is in the upper half so it never covers your input box.
  - **Dual-Stick Split & Single-Stick Modes:** Splits into Left Half (`q–b`) and Right Half (`y–/`) for two-stick controllers, or runs as a unified centered keyboard for single-stick joysticks.
  - **Both Aim Styles:** **Direct Positional Aim** (instant half-grid mapping) or **Cursor Stepping** (classic key-by-key).
  - **Both Confirm Styles:** **Active Stick Wins** (existing Left Click types the active key) or **Two-Thumb Split** (`LB`/RightClick = Left Half, `RB`/LeftClick = Right Half).
  - **Stick-Selectable Row 4 Utility Bar:** Push down to Row 4 for wide `abc/ABC/123` Layer, `Space`, `Backspace`, `Enter`, and `Close` keys without needing extra bindings—or bind dedicated `Keyboard: Enter / Backspace / Space / Layer` shortcuts in the Button Bindings tab.
- **Universal Controller Support & Calibration**
  - Powered by **SDL2** (XInput + HIDAPI + DirectInput) with background polling even when unfocused.
  - Built-in **Live Raw Axes & Buttons Monitor**, manual **X/Y Axis Selection & Swap X/Y**, **Force Raw USB Mode** (great for generic/knockoff USB pads), a 2-step **Stick Calibration Wizard**, and a shortcut to Windows `joy.cpl`.
  - Per-button binding capture for buttons, analog triggers, and D-pad/hats, auto-saved per controller GUID in `%AppData%\JoystickMouse\profiles\`.

---

## Getting Started

### Prerequisites
- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (or newer)

### Run from Source
```powershell
dotnet run --project JoystickMouse/JoystickMouse.csproj
```

### Run Unit Tests
```powershell
dotnet test JoystickMouse.slnx
```

---

## Default Gamepad Bindings

*(All actions are rebindable in the **Button Bindings & Mode Shifts** tab.)*

| Action | Default (Xbox / PlayStation) |
| --- | --- |
| **Quick Target (3×3 Grid)** | `L3` (Left Stick Click) |
| **Quick Target Undo** | `B` / `Circle` |
| **Quick Target Cancel** | `X` / `Square` |
| **Left Click (Hold to Drag)** | `RB` / `R1` |
| **Right Click** | `LB` / `L1` |
| **Middle Click** | `R3` (Right Stick Click) |
| **Double Click** | `A` / `Cross` |
| **Switch Monitor** | `Y` / `Triangle` |
| **Pause / Resume Driver** | `Start` / `Options` |
| **Toggle On-Screen Keyboard** | `Back` / `Select` / `Share` |
| **Keyboard: Enter / Backspace / Space / Layer** | `A` / `X` / `Y` / `L3` *(only while OSK open)* |
| **Hold: Primary Fine Aim** | `LT` / `L2` |
| **Hold: Right Stick → Fine Aim** | `RT` / `R2` |

---

## Project Structure

- `JoystickMouse.Core/` — Platform-agnostic engine: input models, calibration math, profile storage, recursive 3×3 Quick Target engine, and extensible `IRightStickModeHandler` mode-shift system.
- `JoystickMouse/` — WPF desktop UI, click-through `GridOverlayWindow` HUD, SDL2 input service, and Win32 `SendInput` / `SetCursorPos` output.
- `JoystickMouse.Tests/` — xUnit tests for 3×3 targeting, 81-zone dual-stick math, calibration, and mode shifting.

---

## License

This project is released under the [MIT License](LICENSE).
