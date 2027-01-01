# Bifröst 接收端（Windows）

把 **iPad + Apple Pencil** 变成 Windows 数位板。

接收端把 iPad 发来的笔数据注入为真实的 **Windows Ink 笔输入（PT_PEN）**，所以 Photoshop、Krita、Clip Studio Paint、Affinity Photo、OneNote 等支持 Windows Ink 的软件可以获得压感、倾斜、旋转和悬停。连接方式优先 **USB**（苹果 usbmuxd 隧道），USB 不可用时自动回退到 **局域网**。

不需要内核驱动、不需要越狱、不需要数位板驱动签名。

---

## 功能

- **USB 优先**：通过 Apple Mobile Device Service（iTunes / Apple Devices 提供，127.0.0.1:27015）建立到 iPad 本地 7878 端口的 TCP 隧道。
- **局域网回退**：USB 找不到 iPad 时自动尝试已填写的 iPad IP；断线后自动重连。
- **Windows Ink 笔输入**
  - 压感（0..1024，Windows 合成指针上限）
  - 倾斜 X / Y（按 W3C Pointer Events 的球面公式换算，大角度不近似）
  - 笔身旋转（Pencil Pro roll）
  - 悬停 / 离开探测范围
  - 抬笔、取消状态安全释放
- **输入模式**
  - `Windows Ink 笔`：压感 / 倾斜 / 旋转 / 悬停（推荐）
  - `鼠标（绝对）`：给不支持合成笔、或被系统策略拦截的应用兜底，无压感
  - `鼠标（相对模式）`：经典数位板“鼠标模式”，无压感
- **多显示器映射**
  - 主显示器 / 所有显示器 / 指定显示器
  - 映射到全部显示器时使用虚拟桌面并集
  - 高 DPI 感知：坐标全部使用物理像素
  - 连接时把目标显示器的物理尺寸作为 hello 帧发给 iPad，使 iPad 有效绘画区的宽高比自动匹配目标屏幕；切换映射目标会自动重连并重发 hello
  - 显示配置变化（插拔显示器、修改分辨率）自动刷新映射并重连
- **压感曲线**：γ 可调（1 为线性，<1 更柔和，>1 更硬朗）
- **快捷键**：Ctrl / Shift / Alt / Win + Windows 虚拟键码，支持 4 个修饰键同时按下
- **托盘常驻**：首次运行显示控制面板；之后默认启动到托盘（可在高级设置中关闭）。托盘左键打开控制面板，右键可连接/断开、打开控制面板、打开高级窗口、退出；单实例运行
- **小控制面板**：3:5 竖版窗口，只保留状态与常用项；端口、压感曲线、日志和诊断在「高级…」窗口中（也可从托盘右键直接打开）
- **日志**：高级窗口中实时显示并写入文件；可打开日志文件
- **启动时自动连接**
- **不置顶**：控制面板和高级窗口都不设置“始终在最上层”；高级窗口是普通任务栏窗口，打开时会主动前置，可随时从任务栏取回
- **悬停旋转延续**：当前 iPad 应用在落笔时把 roll 写成 0，接收端会在接触期间沿用最近一次悬停旋转，避免笔刷角度突然归零（配置项 `TransferHoverRotationToContact`）

---

## 环境要求

- **Windows 10 1809 或更新**，Windows 11 推荐
- 必须在**交互式桌面会话**中运行（不能作为 Windows 服务；不要以运行 Windows 服务的身份启动）
- **USB 模式**
  - 安装 iTunes 或 Microsoft Store 的 **Apple Devices**（提供 Apple Mobile Device Service / usbmuxd）
  - iPad 用数据线连接，解锁并点「信任此电脑」
  - iPad 上打开 Bifröst 应用（它监听 7878 端口）
- **局域网模式**
  - iPad 和电脑在同一局域网
  - iPad 打开 Bifröst 应用，记下它显示的 `192.168.x.x:7878`
  - 在接收端填写这个 IP（端口默认 7878）
- **运行权限**：接收端默认以普通用户运行。**不要以管理员身份运行接收端**，除非 Photoshop 等目标程序也以管理员身份运行；Windows 的 UIPI 会阻止不同权限级别的输入注入。
- **构建**：.NET 8 SDK（发布包已自包含 .NET 运行时，运行时不需要安装 .NET）
- 发布 exe 没有代码签名；从网络下载或移动后首次运行可能触发 SmartScreen，需要「更多信息 → 仍要运行」，或自行签名。

---

## 快速开始

1. 运行 `BifrostReceiver.exe`。首次运行会打开控制面板；以后默认启动到托盘，从托盘图标打开即可。默认会自动连接（先 USB，后局域网）。
2. USB：插好 iPad、解锁并信任电脑，在 iPad 上打开 Bifröst。接收端通常会在 1～2 秒内连上。
3. USB 失败：在界面「地址」填入 iPad 上显示的 IP（`192.168.x.x`，端口默认 7878，可在「高级…」中修改）。修改后移出输入框或按回车会自动重连；如果接收端当前处于停止状态，再点「连接」。连接方式可选「自动 / USB / LAN」。
4. 点击 Photoshop（或 Krita 等目标软件），让它成为前台窗口。
5. 用 Apple Pencil 在 iPad 的绘画区绘制即可。控制面板可以隐藏到托盘。

### Photoshop

1. **确认 Photoshop 使用 Windows Ink**。Windows 10/11 默认使用 Windows Ink；本接收端只提供 Windows Ink 笔输入，不提供 WinTab 驱动。如果 Photoshop 的设置目录中存在 `PSUserConfig.txt` 且其中写着 `UseSystemStylus 0`，PS 会被强制切到 WinTab，合成笔数据不会生效。删除该行（或改为 `UseSystemStylus 1`）并重启 PS。接收端「高级…」窗口会显示 `Photoshop: Windows Ink` 或 `Photoshop: WinTab 覆盖`，可用来快速确认。
2. 选画笔工具（B），打开 **窗口 → 画笔设置**。
3. 压感：在「形状动态」中把「大小抖动」或「圆度抖动」的「控制」设为「钢笔压力」。如需透明度/流量压感，打开顶部选项栏的相应压感按钮。
4. 倾斜：同一个「形状动态」面板中，把「控制」设为「钢笔倾斜」（大小/角度/圆度均可）。普通圆头笔刷默认不显示倾斜效果；要让倾斜可见，必须启用「钢笔倾斜」控制。iPad 上向屏幕右侧倾斜时 `X` 为正，向自己倾斜时 `Y` 为正；接收端控制面板的 `P / X / Y` 读数是实际注入 Windows Ink 的值。
5. 图层不透明度、画笔大小等都由 PS 正常接收笔压。
6. 快捷键（ExpressKeys）发送的是键盘按键，发给**当前前台窗口**；使用前先让 PS 在前台。

> 如果完全收不到笔输入：先确认 PS 前台、权限一致，再检查高级窗口里的日志。如果 PS 只支持 WinTab，请改用 Windows Ink 或把接收端改为「鼠标（绝对）」模式（无压感）。

---

## 界面说明

![Bifröst 控制面板](docs/receiver-ui.png)

- **控制面板**：240×400 逻辑像素、3:5 竖版。只有状态、常用四项和连接按钮。
  - 状态：未连接 / 搜索中 / 已连接；已连接时显示 USB/LAN 与映射分辨率。
  - `P / X / Y`：实际注入 Windows Ink 的压感（0–1024）和倾斜角（度）。鼠标模式显示“鼠标模式”。
  - 连接：自动 / USB / LAN；地址：iPad 的局域网 IP；输入：Windows Ink / 鼠标绝对 / 鼠标相对；显示：主屏 / 全部 / 指定屏。
  - 底部：连接（连接中变为停止/断开）、高级…、退出。
- **高级窗口**：`高级…` 打开，是独立任务栏窗口，不置顶。打开时会前置；被其他窗口覆盖时从任务栏取回。
  - 连接：端口、自动连接、关闭到托盘、启动时隐藏
  - 输入：压感曲线、相对速度、旋转移交、刷新显示
  - 诊断：输入后端、合成笔是否可用、采样率、原始压感与 Windows 压感、iPad 姿态、Windows 倾斜、旋转、悬停
  - Photoshop 输入方式检查
  - 实时日志：清空日志、打开日志

![Bifröst 高级窗口](docs/advanced-ui.png)

首次运行显示控制面板；之后若勾选“启动时隐藏”，程序直接进入托盘并开始连接。关闭控制面板也会留在托盘。窗口不设置“始终在最上层”。

---

## 命令行

为了兼容旧版控制台接收端的用法，支持以下参数（首次运行或取消勾选“启动时隐藏”时显示控制面板；否则进入托盘）：

```text
BifrostReceiver.exe                 使用已保存的设置（默认自动连接）
BifrostReceiver.exe usb             仅 USB
BifrostReceiver.exe usb 00008130    仅 USB，并只匹配序列号包含该片段的设备
BifrostReceiver.exe 192.168.1.23    仅局域网，端口 7878
BifrostReceiver.exe 192.168.1.23 7879
BifrostReceiver.exe --lan 192.168.1.23 7878
BifrostReceiver.exe --auto          自动（USB 优先，失败转局域网）
```

命令行连接参数会覆盖并保存到设置文件；窗口内会显示实际使用的连接方式。

---

## 设置与日志文件

- 设置：`%LOCALAPPDATA%\Bifrost\receiver.json`
- 日志：`%LOCALAPPDATA%\Bifrost\receiver.log`（超过 2 MB 自动轮转为 `receiver.log.old`）

设置文件示例（字段名与程序一致）：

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
- `MappingMode`: `PrimaryDisplay` / `AllDisplays` / `SpecificDisplay`（配合 `MonitorDevice`，如 `\\.\DISPLAY5`）
- `PressureGamma`: 0.2..4.0（UI 之外自定义的 γ 会显示为「自定义」选项）
- `RelativeSpeed`: 0.1..5.0
- `UsbSerialFilter`: 可选，USB 设备序列号过滤（命令行 `usb <片段>` 会写入）
- `StartMinimizedToTray`: 首次运行以外的启动是否直接隐藏到托盘，默认 `true`
- `TransferHoverRotationToContact`: 默认 `true`

---

## 构建与测试

环境：.NET 8 SDK。

```powershell
# 运行自动化测试（不弹窗）
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug

# 额外运行真实 Windows Ink 注入探针（会短暂弹出一个探针窗口并注入一次短笔画）
dotnet run --project .\BifrostReceiver.Tests\BifrostReceiver.Tests.csproj -c Debug -- --probe

# 发布自包含单文件 exe，输出到 .\dist
.\build.ps1
```

`build.ps1` 的参数：

- 不带参数：自包含单文件，运行时不需要安装 .NET。
- `-FrameworkDependent`：体积更小，但目标机器需要 .NET 8 Desktop Runtime。

测试包括：

- 38 字节帧解析/编码、分片读取、坏帧后流对齐
- 压感曲线、倾斜球面公式、旋转换算
- 多显示器目标解析、归一化到物理像素映射
- 输入路由：笔压感/倾斜/旋转/悬停、模式切换释放、鼠标绝对/相对、快捷键、Windows Ink 不可用回退
- **usbmuxd 协议**：用本地 mock usbmuxd 验证 ListDevices / Connect / 端口网络字节序
- **接收引擎端到端**：局域网假 iPad → 接收端 → 记录型输入输出；USB→局域网回退
- **注入探针**：通过真实 `CreateSyntheticPointerDevice` / `InjectSyntheticPointerInput` 注入笔事件，再由探针窗口的 WndProc 读取 `GetPointerPenInfo` 验证压感、倾斜、旋转、DOWN/UPDATE/UP、悬停离开；同时用 `SendInput` 发送 Ctrl+Z，验证快捷键（ExpressKeys）真的到达前台窗口。探针优先放在副显示器；如果注入点被其他窗口覆盖，会自动放弃注入并报错，避免误操作其他程序。

> 探针需要交互式桌面；运行时会短暂看到一个窗口。若在无人值守会话中运行，请只跑不带 `--probe` 的测试。

---

## 输入链路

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

- 保留现有 38 字节协议，不需要改 iPad 端即可使用。
- 接收端在连接时发送 `hello`，携带目标显示器的物理分辨率；iPad 的绘画区比例随之匹配。
- 映射目标变化时接收端自动重连；当前笔画会被打断，这是预期行为。

---

## 已知限制

- **只支持 Windows Ink 笔输入**。完全依赖 WinTab 的旧软件/老配置收不到合成笔；可以用接收端的鼠标模式兜底，但没有压感。Photoshop 在 Windows 10/11 默认支持 Windows Ink。
- **压感上限 1024 级**，这是 Windows 合成笔 API 的范围；无法达到 8192 级硬件数位板的数值精度。
- **Apple Pencil 本身没有实体橡皮端和侧键**。当前 iPad 应用也尚未转发 Pencil 2 的双击或 Pencil Pro 的挤压事件；需要笔身按钮/橡皮端的操作，请使用 iPad 侧栏 ExpressKeys（默认里有「橡皮擦」发送 E 键，Photoshop 的橡皮就是 E）或其他快捷键。
- **笔身旋转**：当前 iPad 应用只在悬停阶段报告 roll。接收端可把最近一次悬停旋转延续到落笔，但接触期间的实时旋转需要 iPad 应用后续升级；所以旋转功能目前只对 Pencil Pro 且悬停姿态有效时有意义。
- **悬停**：需要支持悬停的 iPad/Pencil 组合和 iPadOS。老版本 iPadOS 没有悬停姿态 API 时，接收端会把悬停倾斜/旋转视为未知（0），不会伪造 90° 倾斜。
- **局域网发现**：没有实现 Bonjour/子网自动发现，需要手动填一次 iPad 的 IP；填写后会保存。
- **一个接收端同时连接一台 iPad**。
- **映射切换会重连**：正在画的那一笔会被截断。
- **命令行参数覆盖的设置会保存**。
- **快捷键使用 Windows 虚拟键码**：标点键在非美式键盘布局上可能和 iPad 上的标签不一致；字母/数字/F 键和常见快捷键不受影响。
- **ExpressKeys 只是键盘快捷键**：暂不支持在 iPad 上配置为鼠标滚轮、右键等鼠标动作。
- 极端情况下，如果同一桌面有真实触控笔正在悬停，Windows 可能限制合成笔注入（系统行为）；本接收端不使用真实触控笔。 
- 在某些旧版 Windows 或非交互式会话中 `CreateSyntheticPointerDevice` 可能失败，接收端会自动降级为鼠标模式并在日志中说明。

---

## 故障排查

| 现象 | 检查 |
| --- | --- |
| USB 一直连不上 | 是否安装 iTunes / Apple Devices？iPad 是否解锁并信任？是否使用数据线？iPad 上 Bifröst 是否打开？看日志中的 usbmuxd 错误。 |
| USB 失败但局域网可用 | 在界面填 iPad 上显示的 IP，端口 7878；确认同一网段。日志会记录回退。 |
| 连接成功但 PS 没压感 | PS 是否前台？是否使用 Windows Ink 而非 WinTab？是否以管理员身份运行 PS 而接收端普通权限？PS 画笔「形状动态 → 钢笔压力」。接收端日志有无「合成笔不可用」。 |
| Windows Ink 合成笔创建失败 | 需要 Windows 10 1809+，且必须在交互式桌面会话中运行；查看日志错误码。会自动回退鼠标模式。 |
| 笔能移动但点不到 | 确认目标窗口在接收端映射的显示器上；切换映射目标会重连。 |
| 笔按下去卡住 | 接收端在断开/停止/模式切换时会主动抬笔；如果其他程序仍在按住状态，可点击鼠标左键释放。 |
| 关闭窗口后程序还在 | 这是「最小化到托盘」；从托盘菜单选择「退出」。 |
| 觉得压感太软/太硬 | 调整界面「压感曲线」的 γ。 |

---

## 代码结构

```text
BifrostReceiver/
  Core/        设置/日志/接收引擎/状态快照
  Protocol/    38 字节帧解析与编码、分帧读取
  Input/       输入路由、压力曲线、倾角换算、笔值模型
  Display/     物理显示器枚举、目标解析、归一化坐标映射
  Transport/   usbmuxd 客户端、局域网连接、连接抽象
  Win32/       合成笔、鼠标、键盘注入
  UI/          WinForms 3:5 控制面板、高级窗口与托盘
BifrostReceiver.Tests/
              单元/集成测试、Windows Ink 注入探针
```

## 许可证

本项目采用 [Apache License 2.0](../LICENSE) 发布。详见仓库根目录的 `LICENSE` 与 `NOTICE`。
