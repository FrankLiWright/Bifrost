# Bifröst Receiver (Windows)

**English** | [简体中文](README.md)

Turn an **iPad + Apple Pencil** into a Windows graphics tablet.

The receiver injects the iPad's pen data as real **Windows Ink pen input (`PT_PEN`)**, so applications that support Windows Ink — Photoshop, Krita, Clip Studio Paint, Affinity Photo, OneNote, and others — receive pressure, tilt, rotation, and hover. The preferred transport is **USB** (Apple's usbmuxd tunnel); if USB is unavailable, the receiver automatically falls back to **LAN**.

No kernel driver, jailbreak, or signed tablet driver is required.

---

## Features

- **USB first**: builds a TCP tunnel to the iPad's local port 7878 through Apple Mobile Device Service (provided by iTunes / Apple Devices, `127.0.0.1:27015`).
- **LAN fallback**: automatically tries the configured iPad IP when no USB iPad is found; reconnects after a disconnect.
- **Windows Ink pen input**
  - Pressure (0..1024, the Windows synthetic pen range)
  - Tilt X / Y (W3C Pointer Events spherical formula, accurate at high tilt angles)
  - Barrel rotation (Pencil Pro roll)
  - Hover / out-of-range handling
  - Safe pen-up on disconnect, stop, and mode switch
- **Input modes**
  - `Windows Ink pen`: pressure / tilt / rotation / hover (recommended)
  - `Mouse (absolute)`: compatibility fallback for applications that cannot receive synthetic pen input or are blocked by system policy; no pressure
  - `Mouse (relative)`: classic tablet “mouse mode”; no pressure
- **Multi-display mapping**
  - Primary display / all displays / specific display
  - “All displays” uses the union of the virtual desktop
  - High-DPI aware: coordinates are physical pixels
  - The target display's physical resolution is sent in the hello frame so the iPad's active area aspect ratio matches the target; changing the mapping reconnects and resends hello
  - Display changes (hot-plug, resolution change) refresh the mapping and reconnect automatically
- **Pressure curve**: adjustable γ (1 = linear, <1 softer, >1 harder)
- **ExpressKeys**: Ctrl / Shift / Alt / Win + Windows virtual-key codes; up to four modifiers can be held simultaneously
- **Tray resident**: the first launch shows the control panel; later launches default to the tray (configurable in advanced settings). Left-click the tray icon to open the panel; the right-click menu can disconnect, reopen the panel, open the advanced window, or exit. Single instance.
- **Small control panel**: a 3:5 portrait window with only the status and everyday controls. Port, pressure curve, logs, and diagnostics live in the “高级…” (Advanced) window, which can also be opened directly from the tray menu.
- **Logging**: the advanced window shows live logs and also writes them to a file; the log file can be opened from there.
- **Auto-connect at startup**
- **No always-on-top**: neither the control panel nor the advanced window is set to “always on top”. The advanced window is a normal taskbar window; it comes to the front when opened and can be retrieved from the taskbar.
- **Hover-rotation carry**: the current iPad app sends roll = 0 when the pen touches down; the receiver continues using the most recent hover rotation during contact so the brush angle does not snap to zero (`TransferHoverRotationToContact`).

---

## Requirements

- **Windows 10 version 1809 or newer**; Windows 11 recommended
- Must run in an **interactive desktop session** (not as a Windows service, and not under a service account)
- **USB mode**
  - Install iTunes or **Apple Devices** from the Microsoft Store (provides Apple Mobile Device Service / usbmuxd)
  - Connect the iPad with a data cable, unlock it, and tap “Trust This Computer”
  - Open the Bifröst app on the iPad (it listens on port 7878)
- **LAN mode**
  - The iPad and PC are on the same LAN
  - Open the Bifröst app on the iPad and note the `192.168.x.x:7878` address it displays
  - Enter that IP in the receiver (default port 7878)
- **Privileges**: the receiver should run as a normal user. Do not run the receiver as administrator unless Photoshop and the other target applications are also elevated; Windows UIPI blocks input injection across integrity levels.
- **Build**: .NET 8 SDK (the published package is self-contained and needs no .NET installation)
- The published exe is not code-signed. SmartScreen may warn on first launch after download or file transfer; choose “More info → Run anyway” or sign it yourself.

---

## Quick start

1. Run `BifrostReceiver.exe`. The first launch opens the control panel; later launches start in the tray and can be opened from the tray icon. The receiver auto-connects by default (USB first, then LAN).
2. USB: connect the iPad, unlock and trust the computer, and open Bifröst on the iPad. Connection usually completes within 1–2 seconds.
3. If USB fails: enter the IP shown by the iPad in **地址** (Address). The port defaults to 7878 and can be changed in **高级…**. Leaving the field or pressing Enter reconnects automatically; if the receiver is stopped, click **连接** (Connect). Connection mode can be **自动 / USB / LAN**.
4. Bring Photoshop (or Krita, etc.) to the foreground.
5. Draw with the Apple Pencil on the iPad canvas. The control panel can be hidden to the tray.

### Photoshop

1. **Make sure Photoshop uses Windows Ink.** Windows 10/11 uses Windows Ink by default; this receiver only provides Windows Ink pen input and no WinTab driver. If Photoshop's settings folder contains a `PSUserConfig.txt` with `UseSystemStylus 0`, Photoshop is forced to WinTab and will not receive the synthetic pen. Delete that line (or change it to `UseSystemStylus 1`) and restart Photoshop. The receiver's **高级…** window shows `Photoshop: Windows Ink` or `Photoshop: WinTab 覆盖` (WinTab override) as a quick check.
2. Select the Brush tool (B) and open **Window → Brush Settings**.
3. Pressure: in **Shape Dynamics**, set the **Control** of **Size Jitter** or **Roundness Jitter** to **Pen Pressure**. For opacity/flow pressure, enable the corresponding pressure buttons in the options bar.
4. Tilt: in the same Shape Dynamics panel, set **Control** to **Pen Tilt** (size, angle, or roundness). A plain round brush does not visibly use tilt unless a Pen Tilt control is enabled. On the iPad, tilting toward the right side of the screen makes `X` positive, and tilting toward yourself makes `Y` positive; the receiver's `P / X / Y` readout shows the exact values injected into Windows Ink.
5. Layer opacity, brush size, and other pressure-driven behavior are handled by Photoshop from the pen pressure.
6. The ExpressKeys send keyboard keys to the **foreground window**; bring Photoshop to the foreground before using them.

> If there is no pen input at all: confirm Photoshop is in the foreground, both applications run at the same privilege level, then check the advanced-window log. If Photoshop only supports WinTab, switch it to Windows Ink or set the receiver to **Mouse (absolute)** mode (no pressure).

---

## Interface

- **Control panel**: 240×400 logical pixels, 3:5 portrait. Only status, four everyday settings, and the Connect button.
  - Status: Not connected / Searching / Connected; when connected, shows USB or LAN and the mapped resolution.
  - `P / X / Y`: the actual Windows Ink pressure (0–1024) and tilt angles (degrees) being injected. Mouse mode shows “鼠标模式” (mouse mode).
  - Connection: Auto / USB / LAN; Address: the iPad's LAN IP; Input: Windows Ink / Mouse absolute / Mouse relative; Display: primary / all / specific.
  - Bottom: Connect (changes to Stop/Disconnect), Advanced…, Exit.
- **Advanced window**: opened by **高级…**. It is a normal taskbar window and is not always on top. It comes to the front when opened and can be retrieved from the taskbar if covered.
  - Connection: port, auto-connect, close to tray, start hidden
  - Input: pressure curve, relative speed, rotation carry, refresh displays
  - Diagnostics: input backend, synthetic pen availability, sample rate, raw pressure vs. Windows pressure, iPad attitude, Windows tilt, rotation, hover
  - Photoshop input-mode check
  - Live log: clear log, open log

The first launch shows the control panel. If “启动时隐藏” (start hidden) is enabled, later launches go directly to the tray and start connecting. Closing the control panel also leaves the receiver in the tray. No window is set to “always on top”.

---

## Command line

For compatibility with the older console receiver, the following arguments are supported. The control panel is shown on first run or when “start hidden” is unchecked; otherwise the receiver starts in the tray.

```text
BifrostReceiver.exe                 use saved settings (auto-connect by default)
BifrostReceiver.exe usb             USB only
BifrostReceiver.exe usb 00008130    USB only, matching a device whose serial contains this fragment
BifrostReceiver.exe 192.168.1.23    LAN only, port 7878
BifrostReceiver.exe 192.168.1.23 7879
BifrostReceiver.exe --lan 192.168.1.23 7878
BifrostReceiver.exe --auto          auto (USB first, then LAN)
```

Connection arguments override the saved settings and are saved back to the settings file. The window reflects the active connection mode.

---

## Settings and logs

- Settings: `%LOCALAPPDATA%\Bifrost\receiver.json`
- Log: `%LOCALAPPDATA%\Bifrost\receiver.log` (rotates to `receiver.log.old` above 2 MB)

Example settings file (field names match the program):

```json
{
  "ConnectionMode": "Auto",
  "LanHost": "192.168.1.23",
  "LanPort": 7878,
  "UsbSerialFilter": null,
  "InputMode": "WindowsInkPen",
  "MappingMode": "PrimaryDisplay",
  "MonitorDevice": null,
  "PressureGamma": 1.0,
  "RelativeSpeed": 1.0,
  "AutoConnectOnStart": true,
  "MinimizeToTrayOnClose": true,
  "StartMinimizedToTray": true,
  "TransferHoverRotationToContact": true
}
```

- `ConnectionMode`: `Auto` / `UsbOnly` / `LanOnly`
- `InputMode`: `WindowsInkPen` / `MouseAbsolute` / `MouseRelative`
- `MappingMode`: `PrimaryDisplay` / `AllDisplays` / `SpecificDisplay` (with `MonitorDevice`, e.g. `\\.\DISPLAY5`)
- `PressureGamma`: 0.2..4.0 (a custom γ set outside the UI appears as a “Custom” option)
- `RelativeSpeed`: 0.1..5.0
- `UsbSerialFilter`: optional USB serial-number filter (the `usb <fragment>` command-line argument also writes it)
- `StartMinimizedToTray`: hide to the tray on later launches (not the first), default `true`
- `TransferHoverRotationToContact`: default `true`

---

## Build and test

Requirements: .NET 8 SDK.

```powershell
# Run automated tests (no windows)
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug

# Also run the real Windows Ink injection probe (briefly opens a probe window and injects a short stroke)
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug -- --probe

# Publish a self-contained single-file exe to .\dist
.\build.ps1
```

`build.ps1` options:

- No argument: self-contained single file; the target machine does not need .NET.
- `-FrameworkDependent`: smaller, but the target machine needs the .NET 8 Desktop Runtime.

Tests cover:

- 38-byte frame parsing/encoding, partial reads, and stream recovery after bad frames
- Pressure curve, spherical tilt formula, and rotation conversion
- Multi-display target resolution and normalized mapping to physical pixels
- Input routing: pen pressure/tilt/rotation/hover, mode-switch release, mouse absolute/relative, shortcuts, and fallback when Windows Ink is unavailable
- **usbmuxd protocol**: local mock usbmuxd validates ListDevices / Connect and network byte order
- **Receiver engine end-to-end**: fake LAN iPad → receiver → recording input output; USB→LAN fallback
- **Injection probe**: real `CreateSyntheticPointerDevice` / `InjectSyntheticPointerInput` events are read back through the probe window's WndProc (pressure, tilt, rotation, DOWN/UPDATE/UP, hover/leave); `SendInput` also sends Ctrl+Z to verify that ExpressKeys reach the foreground window. The probe prefers a secondary display; if its injection point is covered, it skips injection and reports an error instead of acting on another application.

> The probe requires an interactive desktop and briefly shows a window. If it runs in an unattended session, run only the tests without `--probe`.

---

## Input pipeline

```text
iPad Bifröst (SwiftUI, TCP server 7878)
        │ 38-byte little-endian frames
        │   kind 1 touch / 2 hover / 3 shortcut / 4 hello(PC→iPad)
        ▼
Windows receiver
        ├─ USB: usbmuxd 127.0.0.1:27015 → iPad:7878
        └─ LAN: directly to iPad-IP:7878
        │
        ├─ input router: mapping / pressure curve / state machine
        ├─ Windows Ink synthetic pointer device (PT_PEN)
        │     CreateSyntheticPointerDevice + InjectSyntheticPointerInput
        └─ fallback: SendInput mouse / keyboard (express keys)
```

- Keeps the existing 38-byte protocol; no iPad-side changes are needed.
- The receiver sends a `hello` on connect containing the target display's physical resolution; the iPad's drawing area aspect ratio follows.
- Changing the mapping target reconnects; the current stroke is interrupted as expected.

---

## Known limitations

- **Only Windows Ink pen input is supported.** Old software or configurations that rely on WinTab will not receive the synthetic pen; use the receiver's mouse mode as a fallback (no pressure). Photoshop supports Windows Ink by default on Windows 10/11.
- **Pressure resolution is 0–1024**, the range of the Windows synthetic pen API; it cannot match an 8192-level hardware tablet.
- **Apple Pencil hardware has no eraser end or side buttons.** The current iPad app does not forward Pencil 2 double-tap or Pencil Pro squeeze; use the iPad's on-screen ExpressKeys (the default includes “eraser”, which sends E — Photoshop's eraser) or other shortcuts for those operations.
- **Barrel rotation**: the current iPad app reports roll only while hovering. The receiver can carry the last hover rotation into contact, but live rotation during contact needs future iPad-app work. Rotation is therefore only meaningful with Pencil Pro and a valid hover attitude.
- **Hover**: requires a hover-capable iPad/Pencil and iPadOS. On older iPadOS versions without hover-attitude APIs, the receiver treats hover tilt/rotation as unknown (0) rather than faking 90° tilt.
- **LAN discovery**: no Bonjour/subnet discovery; enter the iPad's IP once and it is saved.
- **One receiver connects to one iPad at a time.**
- **Changing the mapping reconnects**: the stroke in progress is cut off.
- **Command-line overrides are saved** to the settings file.
- **ExpressKeys use Windows virtual-key codes**: punctuation keys may not match their iPad labels on non-US keyboard layouts; letters, digits, function keys, and common shortcuts are unaffected.
- **ExpressKeys are keyboard shortcuts only**; mouse wheel/right-click assignments on the iPad are not supported yet.
- In rare cases, if a real stylus is hovering on the same desktop, Windows may restrict synthetic pen injection (a system behavior); this receiver does not use a real stylus.
- On some older Windows builds or non-interactive sessions, `CreateSyntheticPointerDevice` may fail; the receiver automatically falls back to mouse mode and notes this in the log.

---

## Troubleshooting

| Symptom | Check |
| --- | --- |
| USB never connects | Is iTunes / Apple Devices installed? Is the iPad unlocked and trusted? Is the cable a data cable? Is Bifröst open on the iPad? Check the usbmuxd error in the log. |
| USB fails but LAN works | Enter the IP shown by the iPad, port 7878; confirm they are on the same subnet. The log records the fallback. |
| Connected but Photoshop has no pressure | Is Photoshop in the foreground? Is it using Windows Ink instead of WinTab? Is PS running as administrator while the receiver is not? Set PS brush Shape Dynamics → Pen Pressure. Check the receiver log for synthetic-pen failures. |
| Windows Ink synthetic pen creation fails | Requires Windows 10 1809+ and an interactive desktop; check the error code in the log. It automatically falls back to mouse mode. |
| Pen moves but clicks do not register | Confirm the target window is on the display mapped by the receiver; changing the mapping target reconnects. |
| The pen button appears stuck | The receiver releases the pen on disconnect, stop, and mode changes; if another application still thinks the button is down, left-click with the mouse to release it. |
| Closing the window leaves the process running | That is minimize-to-tray; choose Exit from the tray menu. |
| Pressure feels too soft/hard | Adjust the pressure curve γ in the UI. |

---

## Code structure

```text
BifrostReceiver/
  Core/        settings / log / receiver engine / status snapshot
  Protocol/    38-byte frame parsing and encoding, framed reader
  Input/       input router, pressure curve, tilt conversion, pen values
  Display/     physical monitor enumeration, target resolution, normalized mapping
  Transport/   usbmuxd client, LAN connector, connection abstraction
  Win32/       synthetic pen, mouse, and keyboard injection
  UI/          WinForms 3:5 control panel, advanced window, and tray
BifrostReceiver.Tests/
              unit/integration tests and the Windows Ink injection probe
```

## License

This project is licensed under the [Apache License, Version 2.0](../LICENSE). See the root `LICENSE` and `NOTICE` files for details.
