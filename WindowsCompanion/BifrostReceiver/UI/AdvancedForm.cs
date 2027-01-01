using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BifrostReceiver.Core;

namespace BifrostReceiver.UI;

/// <summary>Less frequently used options, live diagnostics, and the log view.</summary>
public sealed class AdvancedForm : Form
{
    private static readonly (double Gamma, string Label)[] GammaPresets =
    {
        (1.0, "线性（1.00）"),
        (0.8, "稍柔和（0.80）"),
        (0.65, "柔和（0.65）"),
        (0.5, "很柔和（0.50）"),
        (1.5, "硬朗（1.50）"),
    };

    private readonly ReceiverSettings _settings;
    private readonly ReceiverEngine _engine;
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 250 };
    private readonly Queue<string> _logLines = new();
    private readonly ToolTip _toolTip = new();

    private bool _updatingUi = true;
    private long _lastSamples;
    private long _lastSampleTick;
    private double _sampleRate;

    private NumericUpDown _portInput = null!;
    private CheckBox _autoConnectCheck = null!;
    private CheckBox _minimizeToTrayCheck = null!;
    private CheckBox _startMinimizedCheck = null!;
    private ComboBox _gammaCombo = null!;
    private NumericUpDown _speedInput = null!;
    private CheckBox _transferHoverRotationCheck = null!;
    private Button _refreshDisplaysButton = null!;

    private Label _diagnosticsLabel = null!;
    private Label _psConfigLabel = null!;
    private TextBox _logBox = null!;
    private Button _clearLogButton = null!;
    private Button _openLogButton = null!;
    private Button _closeButton = null!;

    public AdvancedForm(ReceiverSettings settings, ReceiverEngine engine)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));

        Text = "Bifröst · 高级";
        Icon = SystemIcons.Application;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 600);
        MinimumSize = new Size(720, 520);
        // A normal, non-topmost window that also gets a taskbar button, so it
        // can always be retrieved if another window happens to cover it.
        ShowInTaskbar = true;
        MinimizeBox = false;
        MaximizeBox = false;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = SystemColors.Control;

        SuspendLayout();
        BuildUi();
        LoadControlsFromSettings();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(performLayout: true);

        _uiTimer.Tick += OnUiTimerTick;
        _uiTimer.Start();

        AcceptButton = _closeButton;
        CancelButton = _closeButton;
        Shown += OnFormShown;
    }

    private void OnFormShown(object? sender, EventArgs e)
    {
        Log.Info("高级设置窗口已打开。");
        // Foreground only for this one moment. The window is deliberately not
        // TopMost: if the user later switches away, normal z-order applies.
        Activate();
        BringToFront();
        SetForegroundWindow(Handle);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    // MARK: - UI construction

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(14, 12, 14, 12),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildSettingsGrid(), 0, 0);
        root.Controls.Add(BuildDiagnosticsGroup(), 0, 1);
        root.Controls.Add(BuildFooter(), 0, 2);
        Controls.Add(root);
    }

    private Control BuildSettingsGrid()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 8),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        Control left = BuildBehaviorGroup();
        left.Margin = new Padding(0, 0, 4, 0);
        Control right = BuildInputGroup();
        right.Margin = new Padding(4, 0, 0, 0);
        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(right, 1, 0);
        return grid;
    }

    private Control BuildBehaviorGroup()
    {
        var group = new GroupBox
        {
            Text = "连接",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 8, 10, 10),
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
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

        _portInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 65535,
            Value = 7878,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 3, 0, 3),
        };

        _autoConnectCheck = new CheckBox
        {
            Text = "自动连接",
            AutoSize = true,
            Margin = new Padding(0, 7, 0, 0),
        };

        _minimizeToTrayCheck = new CheckBox
        {
            Text = "关闭到托盘",
            AutoSize = true,
            Margin = new Padding(0, 5, 0, 0),
        };

        _startMinimizedCheck = new CheckBox
        {
            Text = "启动时隐藏",
            AutoSize = true,
            Margin = new Padding(0, 5, 0, 0),
        };

        table.Controls.Add(CreateRowLabel("端口"), 0, 0);
        table.Controls.Add(_portInput, 1, 0);
        table.Controls.Add(_autoConnectCheck, 0, 1);
        table.SetColumnSpan(_autoConnectCheck, 2);
        table.Controls.Add(_minimizeToTrayCheck, 0, 2);
        table.SetColumnSpan(_minimizeToTrayCheck, 2);
        table.Controls.Add(_startMinimizedCheck, 0, 3);
        table.SetColumnSpan(_startMinimizedCheck, 2);
        group.Controls.Add(table);

        _portInput.ValueChanged += OnSettingsControlChanged;
        _autoConnectCheck.CheckedChanged += OnSettingsControlChanged;
        _minimizeToTrayCheck.CheckedChanged += OnSettingsControlChanged;
        _startMinimizedCheck.CheckedChanged += OnSettingsControlChanged;

        _toolTip.SetToolTip(_portInput, "iPad 端监听的端口，默认 7878");
        _toolTip.SetToolTip(_autoConnectCheck, "启动时自动开始连接");
        _toolTip.SetToolTip(_minimizeToTrayCheck, "点击窗口关闭按钮时保留在托盘");
        _toolTip.SetToolTip(_startMinimizedCheck, "除首次启动外，启动后直接进入托盘");
        return group;
    }

    private Control BuildInputGroup()
    {
        var group = new GroupBox
        {
            Text = "输入",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 8, 10, 10),
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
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

        _gammaCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 3, 0, 3),
        };
        foreach ((double gamma, string label) in GammaPresets)
        {
            _gammaCombo.Items.Add(new GammaChoice(gamma, label));
        }

        _speedInput = new NumericUpDown
        {
            Minimum = 0.1M,
            Maximum = 5.0M,
            DecimalPlaces = 1,
            Increment = 0.1M,
            Value = 1.0M,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 3, 0, 3),
        };

        _transferHoverRotationCheck = new CheckBox
        {
            Text = "旋转移交",
            AutoSize = true,
            Margin = new Padding(0, 7, 0, 0),
        };

        _refreshDisplaysButton = new Button
        {
            Text = "刷新显示",
            AutoSize = false,
            Height = 30,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0),
        };

        table.Controls.Add(CreateRowLabel("压感曲线"), 0, 0);
        table.Controls.Add(_gammaCombo, 1, 0);
        table.Controls.Add(CreateRowLabel("相对速度"), 0, 1);
        table.Controls.Add(_speedInput, 1, 1);
        table.Controls.Add(_transferHoverRotationCheck, 0, 2);
        table.SetColumnSpan(_transferHoverRotationCheck, 2);
        table.Controls.Add(_refreshDisplaysButton, 0, 3);
        table.SetColumnSpan(_refreshDisplaysButton, 2);
        group.Controls.Add(table);

        _gammaCombo.SelectedIndexChanged += OnSettingsControlChanged;
        _speedInput.ValueChanged += OnSettingsControlChanged;
        _transferHoverRotationCheck.CheckedChanged += OnSettingsControlChanged;
        _refreshDisplaysButton.Click += OnRefreshDisplaysClick;

        _toolTip.SetToolTip(_gammaCombo, "1.00 为线性；小于 1 更容易画出轻压感，大于 1 更硬朗。");
        _toolTip.SetToolTip(_speedInput, "鼠标相对模式下，笔尖划过整个平板时指针移动的距离倍率。");
        _toolTip.SetToolTip(_transferHoverRotationCheck, "iPad 端只在悬停时报告旋转；落笔时沿用最近一次悬停值。");
        return group;
    }

    private Control BuildDiagnosticsGroup()
    {
        var group = new GroupBox
        {
            Text = "诊断",
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 10),
            Margin = new Padding(0, 0, 0, 8),
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _diagnosticsLabel = new Label
        {
            Text = "接收端未连接",
            AutoSize = true,
            ForeColor = Color.FromArgb(70, 75, 85),
            Margin = new Padding(0, 0, 0, 6),
        };

        _psConfigLabel = new Label
        {
            Text = string.Empty,
            AutoSize = false,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            ForeColor = Color.FromArgb(100, 105, 115),
            Margin = new Padding(0, 0, 0, 4),
            Height = 24,
        };

        _logBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Consolas", 8.25F),
            BorderStyle = BorderStyle.FixedSingle,
        };

        table.Controls.Add(_diagnosticsLabel, 0, 0);
        table.Controls.Add(_psConfigLabel, 0, 1);
        table.Controls.Add(_logBox, 0, 2);
        group.Controls.Add(table);

        PhotoshopConfigResult psCheck = PhotoshopConfig.Check();
        _psConfigLabel.Text = "Photoshop: " + (psCheck.ForcesWinTab ? "WinTab 覆盖" : "Windows Ink");
        _psConfigLabel.ForeColor = psCheck.ForcesWinTab
            ? Color.FromArgb(170, 30, 30)
            : Color.FromArgb(100, 105, 115);
        _toolTip.SetToolTip(
            _psConfigLabel,
            psCheck.ConfigPath is null ? psCheck.Message : $"{psCheck.Message}\n{psCheck.ConfigPath}");

        return group;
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
            Margin = new Padding(0, 2, 0, 0),
        };

        _closeButton = new Button { Text = "关闭", AutoSize = true, MinimumSize = new Size(72, 28) };
        _openLogButton = new Button { Text = "打开日志", AutoSize = true, MinimumSize = new Size(84, 28) };
        _clearLogButton = new Button { Text = "清空日志", AutoSize = true, MinimumSize = new Size(84, 28) };

        _closeButton.Click += OnCloseClick;
        _openLogButton.Click += OnOpenLogClick;
        _clearLogButton.Click += OnClearLogClick;

        footer.Controls.Add(_closeButton);
        footer.Controls.Add(_openLogButton);
        footer.Controls.Add(_clearLogButton);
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
            Margin = new Padding(0, 6, 8, 3),
        };
    }

    // MARK: - Settings

    private void LoadControlsFromSettings()
    {
        _updatingUi = true;
        try
        {
            _portInput.Value = Math.Clamp(_settings.LanPort, 1, 65535);
            _autoConnectCheck.Checked = _settings.AutoConnectOnStart;
            _minimizeToTrayCheck.Checked = _settings.MinimizeToTrayOnClose;
            _startMinimizedCheck.Checked = _settings.StartMinimizedToTray;
            _transferHoverRotationCheck.Checked = _settings.TransferHoverRotationToContact;
            _speedInput.Value = (decimal)Math.Clamp(_settings.RelativeSpeed, 0.1, 5.0);

            GammaChoice? gamma = null;
            foreach (object item in _gammaCombo.Items)
            {
                if (item is GammaChoice choice &&
                    Math.Abs(choice.Gamma - _settings.PressureGamma) < 0.0005)
                {
                    gamma = choice;
                    break;
                }
            }

            if (gamma is null)
            {
                gamma = new GammaChoice(
                    _settings.PressureGamma,
                    $"自定义（{_settings.PressureGamma:0.00}）");
                _gammaCombo.Items.Add(gamma);
            }

            _gammaCombo.SelectedItem = gamma;
        }
        finally
        {
            _updatingUi = false;
        }

        UpdateControlStates();
    }

    private void ReadSettingsFromUi()
    {
        _settings.LanPort = (int)_portInput.Value;
        _settings.AutoConnectOnStart = _autoConnectCheck.Checked;
        _settings.MinimizeToTrayOnClose = _minimizeToTrayCheck.Checked;
        _settings.StartMinimizedToTray = _startMinimizedCheck.Checked;
        _settings.TransferHoverRotationToContact = _transferHoverRotationCheck.Checked;

        if (_gammaCombo.SelectedItem is GammaChoice gamma)
        {
            _settings.PressureGamma = gamma.Gamma;
        }

        _settings.RelativeSpeed = (double)_speedInput.Value;
        _settings.Normalize();
    }

    private void ApplySettings()
    {
        ReadSettingsFromUi();
        SettingsStore.Save(_settings);
        _engine.UpdateSettings(_settings);
        UpdateControlStates();
    }

    private void UpdateControlStates()
    {
        _speedInput.Enabled = _settings.InputMode == PointerInputMode.MouseRelative;
    }

    // MARK: - Events

    private void OnSettingsControlChanged(object? sender, EventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        ApplySettings();
    }

    private void OnRefreshDisplaysClick(object? sender, EventArgs e)
    {
        Log.Info("手动刷新显示器映射。");
        _engine.RequestReconnect();
    }

    private void OnClearLogClick(object? sender, EventArgs e)
    {
        _logLines.Clear();
        _logBox.Clear();
    }

    private void OnOpenLogClick(object? sender, EventArgs e)
    {
        try
        {
            if (!File.Exists(Log.LogFilePath))
            {
                Log.Info("日志文件已创建。");
            }

            Process.Start(new ProcessStartInfo(Log.LogFilePath)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"无法打开日志文件：{ex.Message}\n\n路径：{Log.LogFilePath}",
                "Bifröst",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void OnCloseClick(object? sender, EventArgs e) => Close();

    // MARK: - Diagnostics timer

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        DrainLogs();
        UpdateDiagnostics(_engine.GetStatus());
    }

    private void DrainLogs()
    {
        bool added = false;
        while (Log.TryDequeue(out string line))
        {
            _logLines.Enqueue(line);
            if (_logLines.Count > 500)
            {
                _logLines.Dequeue();
            }

            added = true;
        }

        if (!added)
        {
            return;
        }

        _logBox.Text = string.Join(Environment.NewLine, _logLines);
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    private void UpdateDiagnostics(ReceiverStatusSnapshot status)
    {
        long now = Environment.TickCount64;
        if (status.Connected && _lastSampleTick != 0 && status.Samples >= _lastSamples)
        {
            double seconds = Math.Max(0.05, (now - _lastSampleTick) / 1000.0);
            double instant = (status.Samples - _lastSamples) / seconds;
            _sampleRate = _sampleRate * 0.6 + instant * 0.4;
        }
        else
        {
            _sampleRate = 0;
        }

        _lastSamples = status.Samples;
        _lastSampleTick = now;

        string penState = !status.Running
            ? "未启动"
            : status.PenAvailable ? "可用" : "不可用（回退鼠标）";

        _diagnosticsLabel.Text =
            $"输入: {status.InputBackend}    合成笔设备: {penState}    采样: {_sampleRate:0}/s\n" +
            $"原始压感: {status.Pressure:0.00}    Windows 压感: {status.WindowsPressure}/1024\n" +
            $"iPad 姿态: 仰角 {status.AltitudeDegrees:0}° / 方位 {status.AzimuthDegrees:0}° / 侧旋 {status.RollDegrees:0}°\n" +
            $"Windows 倾斜: X {status.WindowsTiltX}° / Y {status.WindowsTiltY}°    旋转: {status.WindowsRotation}°\n" +
            $"悬停: {(status.HoverActive ? "是" : "否")}";
    }

    // MARK: - Disposal

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiTimer.Stop();
            _uiTimer.Dispose();
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class GammaChoice
    {
        public GammaChoice(double gamma, string label)
        {
            Gamma = gamma;
            Label = label;
        }

        public double Gamma { get; }
        public string Label { get; }

        public override string ToString() => Label;
    }
}
