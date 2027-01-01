using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BifrostReceiver.Core;
using BifrostReceiver.Display;

namespace BifrostReceiver.UI;

/// <summary>
/// Small 3:5 portrait control panel, similar in spirit to an audio-driver
/// control panel: status and the few everyday controls only. Everything else
/// lives in AdvancedForm. Closing hides to the notification area.
/// </summary>
public sealed class MainForm : Form
{
    private static readonly (ConnectionMode Mode, string Label)[] ConnectionChoices =
    {
        (ConnectionMode.Auto, "自动"),
        (ConnectionMode.UsbOnly, "USB"),
        (ConnectionMode.LanOnly, "LAN"),
    };

    private static readonly (PointerInputMode Mode, string Label)[] InputChoices =
    {
        (PointerInputMode.WindowsInkPen, "Windows Ink"),
        (PointerInputMode.MouseAbsolute, "鼠标 · 绝对"),
        (PointerInputMode.MouseRelative, "鼠标 · 相对"),
    };

    private readonly ReceiverEngine _engine;
    private readonly ReceiverSettings _settings;
    private readonly bool _autoConnect;
    private readonly bool _startHidden;
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 250 };
    private readonly ToolTip _toolTip = new();
    private readonly List<MappingChoice> _mappingChoices = new();

    private NotifyIcon? _trayIcon;
    private ContextMenuStrip? _trayMenu;
    private ToolStripMenuItem _trayConnectItem = null!;

    private bool _updatingUi = true;
    private bool _exiting;
    private bool _started;
    private bool _advancedOpen;
    private bool _balloonShown;
    private string _lastTooltipMessage = string.Empty;

    private Panel _statusDot = null!;
    private Label _statusLabel = null!;
    private Label _detailLabel = null!;
    private Label _telemetryLabel = null!;
    private Button _connectButton = null!;
    private ComboBox _connectionModeCombo = null!;
    private TextBox _lanHostBox = null!;
    private ComboBox _inputModeCombo = null!;
    private ComboBox _mappingCombo = null!;
    private Button _advancedButton = null!;
    private Button _exitButton = null!;

    public MainForm(ReceiverSettings settings, bool autoConnect, bool startHidden)
    {
        _settings = (settings ?? new ReceiverSettings()).Clone();
        _settings.Normalize();
        _autoConnect = autoConnect;
        _startHidden = startHidden;
        _engine = new ReceiverEngine(_settings);

        Text = "Bifröst";
        Icon = SystemIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(240, 400); // 3:5 portrait control panel
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = SystemColors.Control;

        SuspendLayout();
        BuildUi();
        BuildTray();
        LoadMainControlsFromSettings();
        _updatingUi = false;
        SettingsStore.Save(_settings);
        _engine.UpdateSettings(_settings);

        // Record the 96-DPI design baseline after the control tree exists.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(performLayout: true);

        _uiTimer.Tick += OnUiTimerTick;
        _uiTimer.Start();

        Shown += OnFormShown;
        FormClosing += OnFormClosing;
    }

    // MARK: - Construction

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(14, 12, 14, 12),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (int i = 0; i < 6; i++)
        {
            root.RowStyles.Add(i == 3
                ? new RowStyle(SizeType.Percent, 100F)
                : new RowStyle(SizeType.AutoSize));
        }

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildStatusPanel(), 0, 1);
        root.Controls.Add(BuildSettings(), 0, 2);
        root.Controls.Add(BuildConnectButton(), 0, 4);
        root.Controls.Add(BuildFooter(), 0, 5);
        Controls.Add(root);
    }

    private Control BuildConnectButton()
    {
        _connectButton = new Button
        {
            Text = "连接",
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 38,
            Font = new Font(Font.FontFamily, 10F, FontStyle.Bold),
            Margin = new Padding(0, 6, 0, 6),
        };
        _connectButton.Click += OnConnectClick;
        return _connectButton;
    }

    private Control BuildHeader()
    {
        return new Label
        {
            Text = "Bifröst",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 13F, FontStyle.Bold),
            ForeColor = Color.FromArgb(28, 30, 34),
            Margin = new Padding(0, 0, 0, 10),
        };
    }

    private Control BuildStatusPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 12),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _statusDot = new Panel
        {
            Size = new Size(9, 9),
            BackColor = Color.Gray,
            Margin = new Padding(0, 7, 8, 0),
            Anchor = AnchorStyles.Left | AnchorStyles.Top,
        };

        _statusLabel = new Label
        {
            Text = "未连接",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(28, 30, 34),
            BackColor = Color.White,
            Margin = new Padding(0, 2, 0, 0),
            Anchor = AnchorStyles.Left,
        };

        _detailLabel = new Label
        {
            Text = string.Empty,
            AutoSize = false,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(90, 95, 105),
            BackColor = Color.White,
            Height = 20,
            Margin = new Padding(0, 2, 0, 0),
        };

        _telemetryLabel = new Label
        {
            Text = "—",
            AutoSize = false,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(110, 115, 125),
            BackColor = Color.White,
            Font = new Font("Consolas", 8.25F),
            Height = 20,
            Margin = new Padding(0, 3, 0, 0),
        };

        panel.Controls.Add(_statusDot, 0, 0);
        panel.Controls.Add(_statusLabel, 1, 0);
        panel.Controls.Add(_detailLabel, 0, 1);
        panel.SetColumnSpan(_detailLabel, 2);
        panel.Controls.Add(_telemetryLabel, 0, 2);
        panel.SetColumnSpan(_telemetryLabel, 2);

        _toolTip.SetToolTip(_detailLabel, "连接状态");
        _toolTip.SetToolTip(
            _telemetryLabel,
            "P = Windows Ink 压感（0–1024）\nX / Y = Windows Ink 倾斜角（度）");

        return panel;
    }

    private Control BuildSettings()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 4,
            Margin = Padding.Empty,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (int i = 0; i < 4; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        _connectionModeCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 2),
        };
        foreach ((_, string label) in ConnectionChoices)
        {
            _connectionModeCombo.Items.Add(label);
        }

        _lanHostBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 2),
        };

        _inputModeCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 2),
        };
        foreach ((_, string label) in InputChoices)
        {
            _inputModeCombo.Items.Add(label);
        }

        _mappingCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 2),
        };

        table.Controls.Add(CreateRowLabel("连接"), 0, 0);
        table.Controls.Add(_connectionModeCombo, 1, 0);
        table.Controls.Add(CreateRowLabel("地址"), 0, 1);
        table.Controls.Add(_lanHostBox, 1, 1);
        table.Controls.Add(CreateRowLabel("输入"), 0, 2);
        table.Controls.Add(_inputModeCombo, 1, 2);
        table.Controls.Add(CreateRowLabel("显示"), 0, 3);
        table.Controls.Add(_mappingCombo, 1, 3);

        _connectionModeCombo.SelectedIndexChanged += OnSettingsControlChanged;
        _lanHostBox.Leave += OnSettingsControlChanged;
        _lanHostBox.KeyDown += OnLanHostKeyDown;
        _inputModeCombo.SelectedIndexChanged += OnSettingsControlChanged;
        _mappingCombo.SelectedIndexChanged += OnSettingsControlChanged;

        _toolTip.SetToolTip(_connectionModeCombo, "自动：先 USB，失败后尝试 LAN");
        _toolTip.SetToolTip(_lanHostBox, "iPad 的 Bifröst 界面显示的地址");
        _toolTip.SetToolTip(_inputModeCombo, "Windows Ink 提供压感、倾斜和旋转");
        _toolTip.SetToolTip(_mappingCombo, "iPad 活动区域映射到的桌面范围");

        return table;
    }

    private Control BuildFooter()
    {
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 0),
        };

        _exitButton = new Button { Text = "退出", AutoSize = true, MinimumSize = new Size(60, 26) };
        _advancedButton = new Button { Text = "高级…", AutoSize = true, MinimumSize = new Size(72, 26) };

        _exitButton.Click += OnExitClick;
        _advancedButton.Click += OnAdvancedClick;

        footer.Controls.Add(_exitButton);
        footer.Controls.Add(_advancedButton);
        return footer;
    }

    private static Label CreateRowLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 4, 8, 2),
        };
    }

    private void BuildTray()
    {
        _trayMenu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("打开控制面板");
        openItem.Click += (_, _) => ShowFromTray();
        var advancedItem = new ToolStripMenuItem("高级…");
        advancedItem.Click += (_, _) => OpenAdvancedFromTray();
        _trayConnectItem = new ToolStripMenuItem("连接");
        _trayConnectItem.Click += OnConnectClick;
        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitApplication();

        _trayMenu.Items.Add(openItem);
        _trayMenu.Items.Add(_trayConnectItem);
        _trayMenu.Items.Add(advancedItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Bifröst",
            Visible = true,
            ContextMenuStrip = _trayMenu,
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowFromTray();
            }
        };
    }

    // MARK: - Settings

    private void LoadMainControlsFromSettings()
    {
        bool previous = _updatingUi;
        _updatingUi = true;
        try
        {
            _connectionModeCombo.SelectedIndex = FindConnectionModeIndex(_settings.ConnectionMode);
            _lanHostBox.Text = _settings.LanHost;
            _inputModeCombo.SelectedIndex = FindInputModeIndex(_settings.InputMode);
            RefreshMappingCombo();
        }
        finally
        {
            _updatingUi = previous;
        }

        UpdateControlStates();
    }

    private void ReadMainSettingsFromUi()
    {
        if (_connectionModeCombo.SelectedIndex >= 0 &&
            _connectionModeCombo.SelectedIndex < ConnectionChoices.Length)
        {
            _settings.ConnectionMode = ConnectionChoices[_connectionModeCombo.SelectedIndex].Mode;
        }

        _settings.LanHost = _lanHostBox.Text.Trim();

        if (_inputModeCombo.SelectedIndex >= 0 &&
            _inputModeCombo.SelectedIndex < InputChoices.Length)
        {
            _settings.InputMode = InputChoices[_inputModeCombo.SelectedIndex].Mode;
        }

        if (_mappingCombo.SelectedItem is MappingChoice mapping)
        {
            _settings.MappingMode = mapping.Mode;
            _settings.MonitorDevice = mapping.Device;
        }

        _settings.Normalize();
    }

    private void CommitMainSettingsFromUi()
    {
        ReadMainSettingsFromUi();
        SettingsStore.Save(_settings);
        _engine.UpdateSettings(_settings);
        UpdateControlStates();
    }

    private void UpdateControlStates()
    {
        _lanHostBox.Enabled = _settings.ConnectionMode != ConnectionMode.UsbOnly;
    }

    private void RefreshMappingCombo()
    {
        bool previous = _updatingUi;
        _updatingUi = true;
        try
        {
            IReadOnlyList<MonitorInfo> monitors = ScreenMap.EnumerateMonitors();
            _mappingChoices.Clear();

            MonitorInfo primary = monitors[0];
            foreach (MonitorInfo monitor in monitors)
            {
                if (monitor.IsPrimary)
                {
                    primary = monitor;
                    break;
                }
            }

            Rectangle primaryRect = primary.Bounds;
            _mappingChoices.Add(new MappingChoice(
                DisplayMappingMode.PrimaryDisplay,
                null,
                $"主屏 {primaryRect.Width}×{primaryRect.Height}"));

            Rectangle allRect = ScreenMap.ResolveTarget(monitors, DisplayMappingMode.AllDisplays, null);
            _mappingChoices.Add(new MappingChoice(
                DisplayMappingMode.AllDisplays,
                null,
                $"全部 {allRect.Width}×{allRect.Height}"));

            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo monitor = monitors[i];
                if (monitor.IsPrimary)
                {
                    continue;
                }

                _mappingChoices.Add(new MappingChoice(
                    DisplayMappingMode.SpecificDisplay,
                    monitor.DeviceName,
                    $"屏 {i + 1} {monitor.Bounds.Width}×{monitor.Bounds.Height}"));
            }

            _mappingCombo.BeginUpdate();
            _mappingCombo.Items.Clear();
            foreach (MappingChoice choice in _mappingChoices)
            {
                _mappingCombo.Items.Add(choice);
            }

            _mappingCombo.EndUpdate();

            MappingChoice? selected = FindMappingChoice(
                _settings.MappingMode,
                _settings.MonitorDevice);
            if (selected is null)
            {
                _settings.MappingMode = DisplayMappingMode.PrimaryDisplay;
                _settings.MonitorDevice = null;
                selected = _mappingChoices[0];
            }

            _mappingCombo.SelectedItem = selected;
        }
        finally
        {
            _updatingUi = previous;
        }
    }

    private MappingChoice? FindMappingChoice(DisplayMappingMode mode, string? device)
    {
        foreach (MappingChoice choice in _mappingChoices)
        {
            if (choice.Mode != mode)
            {
                continue;
            }

            if (mode != DisplayMappingMode.SpecificDisplay ||
                string.Equals(choice.Device, device, StringComparison.OrdinalIgnoreCase))
            {
                return choice;
            }
        }

        return null;
    }

    private static int FindConnectionModeIndex(ConnectionMode mode)
    {
        for (int i = 0; i < ConnectionChoices.Length; i++)
        {
            if (ConnectionChoices[i].Mode == mode)
            {
                return i;
            }
        }

        return 0;
    }

    private static int FindInputModeIndex(PointerInputMode mode)
    {
        for (int i = 0; i < InputChoices.Length; i++)
        {
            if (InputChoices[i].Mode == mode)
            {
                return i;
            }
        }

        return 0;
    }

    // MARK: - UI events

    private void OnSettingsControlChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        CommitMainSettingsFromUi();
    }

    private void OnLanHostKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            CommitMainSettingsFromUi();
        }
    }

    private void OnConnectClick(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        CommitMainSettingsFromUi();
        if (_engine.IsRunning)
        {
            _engine.Stop(600);
        }
        else
        {
            _engine.Start();
        }
    }

    private void OpenAdvancedFromTray()
    {
        ShowFromTray();
        OnAdvancedClick(this, EventArgs.Empty);
    }

    private void OnAdvancedClick(object? sender, EventArgs e)
    {
        if (_updatingUi || _advancedOpen)
        {
            return;
        }

        Log.Info("打开高级设置对话框。");
        CommitMainSettingsFromUi();
        _advancedOpen = true;
        try
        {
            using var dialog = new AdvancedForm(_settings, _engine);
            dialog.ShowDialog(this);
        }
        finally
        {
            _advancedOpen = false;
        }

        _updatingUi = true;
        try
        {
            RefreshMappingCombo();
        }
        finally
        {
            _updatingUi = false;
        }

        SettingsStore.Save(_settings);
        _engine.UpdateSettings(_settings);
        UpdateControlStates();
    }

    private void OnExitClick(object? sender, EventArgs e) => ExitApplication();

    private void OnFormShown(object? sender, EventArgs e)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Log.Info($"界面就绪（{DeviceDpi} DPI，窗口 {Size.Width}×{Size.Height}）。");

        PhotoshopConfigResult psCheck = PhotoshopConfig.Check();
        if (psCheck.ForcesWinTab)
        {
            Log.Warn(psCheck.Message);
        }

        if (_autoConnect && !_engine.IsRunning)
        {
            _engine.Start();
        }

        if (_startHidden)
        {
            BeginInvoke(new Action(HideToTray));
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_exiting &&
            e.CloseReason == CloseReason.UserClosing &&
            _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            CommitMainSettingsFromUi();
            HideToTray();
            return;
        }

        _exiting = true;
        _uiTimer.Stop();

        try
        {
            ReadMainSettingsFromUi();
            SettingsStore.Save(_settings);
        }
        catch
        {
            // Do not block shutdown on a settings write problem.
        }

        _engine.Dispose();
    }

    private void HideToTray()
    {
        Hide();
        if (!_balloonShown && _trayIcon is not null)
        {
            _balloonShown = true;
            _trayIcon.ShowBalloonTip(
                1200,
                "Bifröst",
                "仍在后台运行，点击托盘图标打开控制面板。",
                ToolTipIcon.Info);
        }
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
        BringToFront();
        SetForegroundWindow(Handle);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private void ExitApplication()
    {
        _exiting = true;
        Close();
    }

    // MARK: - Status timer

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        UpdateStatusUi(_engine.GetStatus());
    }

    private void UpdateStatusUi(ReceiverStatusSnapshot status)
    {
        _statusLabel.Text = status.Running
            ? (status.Connected ? "已连接" : "搜索中")
            : "未连接";

        _statusDot.BackColor = status.Connected
            ? Color.FromArgb(46, 160, 67)
            : status.Running
                ? Color.FromArgb(210, 140, 0)
                : Color.FromArgb(160, 163, 170);

        if (status.Connected)
        {
            string transport = status.Transport == "局域网" ? "LAN" : status.Transport;
            string mapping = status.MappingWidth > 0 && status.MappingHeight > 0
                ? $" · {status.MappingWidth}×{status.MappingHeight}"
                : string.Empty;
            _detailLabel.Text = transport + mapping;
        }
        else
        {
            _detailLabel.Text = _engine.IsRunning ? ShortFailure(status.Message) : string.Empty;
        }

        string detailTooltip = status.Connected
            ? $"{status.Transport} · {status.Endpoint} · {status.MappingWidth}×{status.MappingHeight}"
            : status.Message;
        if (!string.Equals(_lastTooltipMessage, detailTooltip, StringComparison.Ordinal))
        {
            _lastTooltipMessage = detailTooltip;
            _toolTip.SetToolTip(_detailLabel, string.IsNullOrWhiteSpace(detailTooltip) ? "连接状态" : detailTooltip);
        }

        if (!status.Connected)
        {
            _telemetryLabel.Text = "—";
        }
        else if (status.WindowsPenValuesValid)
        {
            _telemetryLabel.Text =
                $"P {status.WindowsPressure} · X {status.WindowsTiltX} · Y {status.WindowsTiltY}";
        }
        else
        {
            _telemetryLabel.Text = "鼠标模式";
        }

        _connectButton.Text = status.Running
            ? (status.Connected ? "断开" : "停止")
            : "连接";
        if (_trayConnectItem is not null)
        {
            _trayConnectItem.Text = status.Running
                ? (status.Connected ? "断开" : "停止")
                : "连接";
        }

        if (_trayIcon is not null)
        {
            string text = status.Connected
                ? "Bifröst - 已连接"
                : status.Running
                    ? "Bifröst - 搜索中"
                    : "Bifröst";
            if (text.Length > 63)
            {
                text = text[..63];
            }

            _trayIcon.Text = text;
        }
    }

    private static string ShortFailure(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        if (message.Contains("未填写", StringComparison.Ordinal))
        {
            return "填写地址";
        }

        if (message.Contains("未找到 USB", StringComparison.Ordinal))
        {
            return "未找到 iPad";
        }

        if (message.Contains("无法进入 iPad", StringComparison.Ordinal))
        {
            return "打开 iPad 端";
        }

        if (message.Contains("Apple Mobile Device Service", StringComparison.Ordinal))
        {
            return "安装 Apple Devices";
        }

        if (message.Contains("接收端错误", StringComparison.Ordinal))
        {
            return "错误";
        }

        if (message.Contains("无法连接", StringComparison.Ordinal) ||
            message.Contains("超时", StringComparison.Ordinal) ||
            message.Contains("失败", StringComparison.Ordinal))
        {
            return "连接失败";
        }

        return "搜索中";
    }

    // MARK: - Display changes

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg == 0x007E && IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(new Action(OnDisplayChanged));
        }
    }

    private void OnDisplayChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        Log.Info("检测到显示配置变化，刷新显示器映射。");
        _updatingUi = true;
        try
        {
            RefreshMappingCombo();
        }
        finally
        {
            _updatingUi = false;
        }

        CommitMainSettingsFromUi();
        if (_engine.IsRunning)
        {
            _engine.RequestReconnect();
        }
    }

    // MARK: - Disposal

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiTimer.Stop();
            _uiTimer.Dispose();

            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            _trayMenu?.Dispose();
            _trayMenu = null;
            _toolTip.Dispose();
            _engine.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class MappingChoice
    {
        public MappingChoice(DisplayMappingMode mode, string? device, string label)
        {
            Mode = mode;
            Device = device;
            Label = label;
        }

        public DisplayMappingMode Mode { get; }
        public string? Device { get; }
        public string Label { get; }

        public override string ToString() => Label;
    }
}
