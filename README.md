# Bifröst

**English** | [简体中文](README.zh-CN.md)

> **iPadOS build note:** The iPadOS app was originally written on a Mac running macOS 13, which is now rather old. Contributions from users on newer macOS/Xcode versions to rebuild and update the IPA are very welcome.

**Bifröst turns an iPad + Apple Pencil into a Windows graphics tablet.**

This repository contains both sides of the connection:

- **iPad app** — `Bifrost/`, `Bifrost.xcodeproj/`: SwiftUI app. It captures Apple Pencil touch/hover data on the iPad canvas and streams it over TCP port 7878.
- **Windows receiver** — `WindowsCompanion/`: C#/.NET 8 WinForms tray application. It injects the stream as real **Windows Ink** pen input (`PT_PEN`), so applications such as Photoshop, Krita, Clip Studio Paint, Affinity Photo, and OneNote receive pressure, tilt, rotation, and hover.

USB is preferred (through Apple's usbmuxd). If USB fails, the receiver falls back to a configured LAN address. No kernel driver, jailbreak, or signed tablet driver is required.

## Highlights

- **Windows Ink pen**: pressure 0–1024, tilt X/Y, barrel rotation, hover and out-of-range handling, safe pen-up when disconnecting or switching modes.
- **Two transports**: USB via usbmuxd (`127.0.0.1:27015`), or direct TCP to the iPad on port 7878. Automatic fallback and reconnect.
- **Displays**: primary / all displays / specific display; physical-pixel mapping; hello frame tells the iPad the target aspect ratio.
- **Small control panel**: a 3:5 portrait (240×400 logical px) panel with only the status and everyday controls. Advanced settings, diagnostics, and logs live in a separate “高级…” window.
- **Tray first**: the first launch shows the control panel. Later launches can go straight to the tray (configurable). Closing the panel keeps the receiver in the tray.
- **No always-on-top windows**: neither the control panel nor the advanced window is set to “always on top.” The advanced window is a normal taskbar window and comes to the front when opened.
- **Mouse fallback**: absolute and relative mouse modes for applications or systems where synthetic pen input is unavailable/intercepted.
- **Express keys**: the iPad's on-screen keys send real keyboard shortcuts to the foreground window.
- **Pressed/tilted data are visible**: the control panel shows the exact `P` (pressure), `X`, and `Y` (tilt) values injected into Windows Ink; the advanced window shows raw vs. Windows values and a Photoshop input-mode check.

## Quick start

1. **iPad**: install the IPA on an iPad running iPadOS 16.2 or newer, open **Bifröst**, and allow Local Network access.
   - `build/Bifrost.ipa` is provided as an **unsigned** build. Sign it with your preferred sideloading tool or rebuild it from `Bifrost.xcodeproj` with your own team.
2. **Windows**: download the receiver from the latest GitHub Release (or build it from `WindowsCompanion/`).
3. Connect the iPad with USB and trust the computer, or enter the `192.168.x.x` address shown by the iPad app in the receiver's **地址** field.
4. Open Photoshop (or another target app) and draw. The receiver hides in the tray; the control panel can be reopened from the tray.

### Photoshop pressure and tilt

1. Confirm Photoshop is using **Windows Ink**. If `PSUserConfig.txt` in the Photoshop settings folder contains `UseSystemStylus 0`, Photoshop is forced to WinTab and will not receive the receiver's synthetic pen. Delete that line (or set it to `1`) and restart Photoshop. The receiver's **高级…** window displays `Photoshop: Windows Ink` or `Photoshop: WinTab 覆盖` to help check this.
2. Open **Window → Brush Settings** and turn on **Shape Dynamics**.
3. Pressure: set the **Control** of **Size Jitter** or **Roundness Jitter** to **Pen Pressure**.
4. Tilt: in the same panel, set the **Control** to **Pen Tilt** (size, angle, or roundness). A plain round brush does not visibly use tilt unless a Pen Tilt control is enabled.
5. Make sure Photoshop is the foreground window and runs at the same privilege level as the receiver. Do not run the receiver elevated while Photoshop is not.

Full details, advanced options, diagnostics, and troubleshooting are in **[WindowsCompanion/README.en.md](WindowsCompanion/README.en.md)** (English) or **[WindowsCompanion/README.md](WindowsCompanion/README.md)** (简体中文).

## Build

### Windows receiver

Requires the .NET 8 SDK.

```powershell
cd WindowsCompanion
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug -- --probe
.\build.ps1
```

- `.\build.ps1` produces a self-contained single-file `BifrostReceiver.exe` in `dist/`.
- `.\build.ps1 -FrameworkDependent` produces a much smaller build that requires the .NET 8 Desktop Runtime.
- The optional `--probe` test creates a real synthetic pen pointer and injects a short stroke into a probe window. It needs an interactive desktop and an unobstructed probe window; in a remote/covered session it reports that injection was skipped.

### iPad app

Open `Bifrost.xcodeproj` in Xcode, select the **Bifrost** scheme, set your Team/signing, then run or archive. The shared scheme uses bundle identifier `com.bifrost.app`; change it if you need a unique identifier for your Apple account.

An unsigned IPA can be produced by GitHub Actions using [`.github/workflows/build-unsigned-ipa.yml`](.github/workflows/build-unsigned-ipa.yml) (Actions → Build unsigned IPA → Run workflow).

## Repository layout

```text
Bifrost/                     SwiftUI iPad app sources and Info.plist
Bifrost.xcodeproj/           Xcode project and shared scheme
build/Bifrost.ipa            Prebuilt unsigned IPA
WindowsCompanion/            Windows receiver sources, tests, build script
  README.md                  Detailed Windows guide (简体中文)
  README.en.md               Detailed Windows guide (English)
README.md / README.zh-CN.md  English / 简体中文 overview
.github/workflows/           Unsigned IPA build workflow
LICENSE                      Apache License 2.0
NOTICE                       Notice
```

More files are documented in the Windows README (available in English and Chinese).

## Name and spelling

The product and UI use **Bifröst**. Technical identifiers use ASCII **Bifrost** where diacritics are impractical (Xcode project/target and product, bundle identifier, IPA file name). GitHub repository names are restricted to ASCII characters, so the repository is named **Bifrost**.

## Known limitations

- Only **Windows Ink** pen input is provided; no WinTab driver is installed. Software that insists on WinTab will not receive pressure/tilt through the pen path (the mouse fallback has no pressure/tilt).
- Pressure resolution is 0–1024, the range of Windows' synthetic pen API.
- Apple Pencil hardware has no eraser end or side buttons; Pencil 2 double-tap and Pencil Pro squeeze are not forwarded by the current iPad app. The on-screen ExpressKeys send keyboard shortcuts instead.
- Barrel rotation is only reported by the iPad app while hovering; the receiver can carry the last hover rotation into contact, but live rotation during contact needs future iPad app work.
- LAN discovery is manual (enter the iPad IP once). One receiver connects to one iPad.
- Changing the display mapping reconnects and interrupts the current stroke.
- The prebuilt IPA and receiver executable are unsigned; SmartScreen or sideloading tools may warn.

## License

Copyright 2027 The Bifröst contributors.

Licensed under the [Apache License, Version 2.0](LICENSE). See [NOTICE](NOTICE) for the notice.
