# Bifröst

[English](README.md) | **简体中文**

> **iPadOS 构建说明：** 本项目的 iPadOS 端最初是在一台运行 macOS 13 的 Mac 上编写的，环境比较老旧。欢迎感兴趣的朋友在较新的 macOS / Xcode 上帮助我们重新构建并更新这个 IPA。

**Bifröst 把 iPad + Apple Pencil 变成 Windows 图形数位板。**

本仓库包含连接的两端：

- **iPad 应用** — `Bifrost/`、`Bifrost.xcodeproj/`：SwiftUI 应用，在 iPad 画布上采集 Apple Pencil 的触摸/悬停数据，通过 TCP 端口 7878 发送。
- **Windows 接收端** — `WindowsCompanion/`：C#/.NET 8 WinForms 托盘程序。它把数据注入为真正的 **Windows Ink** 笔输入（`PT_PEN`），因此 Photoshop、Krita、Clip Studio Paint、Affinity Photo、OneNote 等软件可以获得压感、倾斜、旋转和悬停。

连接优先使用 USB（通过 Apple 的 usbmuxd）；USB 失败时自动回退到已配置的局域网地址。不需要内核驱动、越狱，也不需要签名的数位板驱动。

## 亮点

- **Windows Ink 笔**：压感 0–1024、倾斜 X/Y、笔身旋转、悬停与离开范围处理；断开或切换模式时会安全抬笔。
- **两种传输**：USB（usbmuxd，`127.0.0.1:27015`）或直接连接 iPad 的 TCP 端口 7878；自动回退并重连。
- **显示映射**：主显示器 / 所有显示器 / 指定显示器；物理像素映射；hello 帧会把目标宽高比告诉 iPad。
- **小控制面板**：3:5 竖版（240×400 逻辑像素），只保留状态和日常控制项；高级设置、诊断与日志放在单独的“高级…”窗口。
- **托盘优先**：首次运行显示控制面板，之后可以直接进入托盘（可配置）。关闭面板后程序仍留在托盘。
- **不设置置顶**：控制面板和高级窗口都不设置为“始终在最上层”。高级窗口是普通任务栏窗口，打开时会前置。
- **鼠标回退**：绝对 / 相对鼠标模式，供无法接收合成笔或被系统策略拦截的应用使用。
- **ExpressKeys**：iPad 上的屏幕按键会向前台窗口发送真实的键盘快捷键。
- **压感与倾斜可见**：控制面板显示实际注入 Windows Ink 的 `P`（压感）、`X` 和 `Y`（倾斜）值；高级窗口显示原始值与 Windows 映射值的对照，以及 Photoshop 输入方式检查。

## 快速开始

1. **iPad**：在 iPadOS 16.2 或更新的设备上安装 IPA，打开 **Bifröst**，允许“本地网络”访问。
   - `build/Bifrost.ipa` 是**未签名**构建。请使用常用的侧载工具签名，或在 `Bifrost.xcodeproj` 中设置自己的 Team 重新构建。
2. **Windows**：从最新 GitHub Release 下载接收端（或从 `WindowsCompanion/` 构建）。
3. 用 USB 连接 iPad 并信任电脑；或者在接收端的「地址」中填写 iPad 显示的 `192.168.x.x`。
4. 打开 Photoshop（或其他目标程序）开始绘制。接收端会隐藏到托盘，可以从托盘重新打开控制面板。

### Photoshop 压感与倾斜

1. 确认 Photoshop 使用 **Windows Ink**。如果 Photoshop 设置目录中的 `PSUserConfig.txt` 包含 `UseSystemStylus 0`，Photoshop 会被强制使用 WinTab，收不到接收端的合成笔。删除该行（或改为 `1`）并重启 Photoshop。接收端“高级…”窗口会显示 `Photoshop: Windows Ink` 或 `Photoshop: WinTab 覆盖`，用于快速检查。
2. 打开 **窗口 → 画笔设置**，启用 **形状动态**。
3. 压感：把 **大小抖动** 或 **圆度抖动** 的 **控制** 设为 **钢笔压力**。
4. 倾斜：在同一面板把 **控制** 设为 **钢笔倾斜**（大小、角度或圆度均可）。普通圆头笔刷默认不会因为倾斜而变化，除非启用“钢笔倾斜”控制。
5. 确保 Photoshop 位于前台，并与接收端使用相同的权限级别。不要在 Photoshop 未提权时单独以管理员身份运行接收端。

完整细节、高级选项、诊断和故障排查见 **[WindowsCompanion/README.md](WindowsCompanion/README.md)**（简体中文）或 **[WindowsCompanion/README.en.md](WindowsCompanion/README.en.md)**（English）。

## 构建

### Windows 接收端

需要 .NET 8 SDK。

```powershell
cd WindowsCompanion
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug -- --probe
.\build.ps1
```

- `.\build.ps1` 会在 `dist/` 生成自包含单文件 `BifrostReceiver.exe`。
- `.\build.ps1 -FrameworkDependent` 会生成更小的版本，需要目标机器安装 .NET 8 Desktop Runtime。
- 可选的 `--probe` 测试会创建一个真实的合成笔设备，并向探针窗口注入一小段笔画。它需要交互式桌面且探针窗口未被遮挡；在远程或被遮挡的会话中会报告跳过注入。

### iPad 应用

用 Xcode 打开 `Bifrost.xcodeproj`，选择 **Bifrost** scheme，设置你的 Team / 签名，然后运行或 Archive。共享 scheme 使用 bundle identifier `com.bifrost.app`；如有需要可以改成你自己的唯一标识。

可以使用 GitHub Actions 的 [`.github/workflows/build-unsigned-ipa.yml`](.github/workflows/build-unsigned-ipa.yml) 生成未签名 IPA（Actions → Build unsigned IPA → Run workflow）。

## 仓库结构

```text
Bifrost/                     SwiftUI iPad 应用源码与 Info.plist
Bifrost.xcodeproj/           Xcode 工程与共享 scheme
build/Bifrost.ipa            预构建的未签名 IPA
WindowsCompanion/            Windows 接收端源码、测试、构建脚本
  README.md                  Windows 详细文档（简体中文）
  README.en.md               Windows 详细文档（English）
README.md / README.zh-CN.md  English / 简体中文 项目概览
.github/workflows/           未签名 IPA 构建工作流
LICENSE                      Apache License 2.0
NOTICE                       声明
```

更多文件说明见 Windows 文档（提供中英文版本）。

## 名称与拼写

产品与界面使用 **Bifröst**。技术标识在无法使用变音符号时使用 ASCII 的 **Bifrost**（Xcode 工程 / target 与产物、bundle identifier、IPA 文件名）。GitHub 仓库名只允许 ASCII 字符，因此仓库名为 **Bifrost**。

## 已知限制

- 只提供 **Windows Ink** 笔输入，不安装 WinTab 驱动。只支持 WinTab 的软件无法通过笔路径收到压感 / 倾斜；鼠标回退没有压感和倾斜。
- 压感分辨率为 0–1024，这是 Windows 合成笔 API 的范围。
- Apple Pencil 硬件没有橡皮端或侧键；当前 iPad 应用尚未转发 Pencil 2 双击或 Pencil Pro 挤压。屏幕上的 ExpressKeys 会发送键盘快捷键。
- iPad 应用只在悬停时报告笔身旋转；接收端可以把最近一次悬停旋转延续到落笔，但接触期间的实时旋转需要后续 iPad 应用升级。
- 局域网没有自动发现，需要手动填写一次 iPad 的 IP。一个接收端同时连接一台 iPad。
- 切换显示映射会重连并打断当前笔画。
- 预构建的 IPA 和接收端可执行文件均未签名；SmartScreen 或侧载工具可能会警告。

## 许可证

Copyright 2027 The Bifröst contributors.

采用 [Apache License, Version 2.0](LICENSE) 授权。声明见 [NOTICE](NOTICE)。
