using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.StateMachine;

namespace SpiderRobot.Ui;

/// <summary>
/// 运动监控及调试页（参考《Delta 柔性上料设备使用说明书》V5.0 第 39 页）：
///   [机器人调试] 当前坐标 / 运动控制 / 常用输出 / 手动调试
///   [IO监控调试] 输入输出信号监视 + 双击模拟
/// 连接/回零、安全断开、故障复位放在顶部；原有的示教/托盘/俯视图在“高级调试…”里。
/// </summary>
public sealed class MotionDebugPage : UserControl
{
    private static readonly string[] OutputNames =
    {
        "真空阀", "吹气阀", "请求下料", "放料完成",
        "上相机光源", "下相机光源", "皮带移动",
    };

    private readonly OfflineWorkcell _workcell;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };
    private readonly List<Button> _jogButtons = new();
    private readonly Dictionary<string, Button> _outputButtons = new(StringComparer.Ordinal);
    private readonly List<PickTarget> _lastTargets = new();

    private readonly Label _stateLabel = TopLabel();
    private readonly Label _safetyLabel = TopLabel();
    private readonly Label _positionLabel = TopLabel();
    private readonly Button _connectButton = MakeButton("连接并回零", 116);
    private readonly Button _disconnectButton = MakeButton("安全断开", 92);
    private readonly Button _recoverButton = MakeButton("故障复位（回零）", 132);
    private readonly CheckBox _estopCheck = new()
    {
        Text = "模拟急停",
        AutoSize = true,
        ForeColor = Color.Gainsboro,
        Margin = new Padding(8, 9, 8, 0),
    };

    private readonly Label _xValue = CoordValue();
    private readonly Label _yValue = CoordValue();
    private readonly Label _zValue = CoordValue();
    private readonly Label _aValue = CoordValue();
    private readonly Label _j1Value = JointValue();
    private readonly Label _j2Value = JointValue();
    private readonly Label _j3Value = JointValue();
    private readonly Label _j4Value = JointValue();
    private readonly Label _j5Value = JointValue();

    private readonly NumericUpDown _manualSpeed = new()
    {
        Minimum = 1m,
        Maximum = 500m,
        Value = 10m,
        DecimalPlaces = 0,
        Width = 70,
    };
    private readonly NumericUpDown _customStep = new()
    {
        Minimum = 0.001m,
        Maximum = 50m,
        Value = 1m,
        DecimalPlaces = 3,
        Increment = 0.1m,
        Width = 80,
        Enabled = false,
    };
    private readonly NumericUpDown _angleStep = new()
    {
        Minimum = -360m,
        Maximum = 360m,
        Value = 5m,
        DecimalPlaces = 1,
        Width = 80,
    };
    private readonly RadioButton _customStepRadio = new() { Text = "自定义", AutoSize = true };

    private readonly Label _pickInfo = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
        Margin = new Padding(0, 8, 0, 0),
    };
    private readonly TextBox _logBox = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 8.5F),
        BackColor = Color.FromArgb(248, 249, 251),
        BorderStyle = BorderStyle.None,
    };

    private readonly DataGridView _inputGrid = BuildSignalGrid();
    private readonly DataGridView _outputGrid = BuildSignalGrid();
    private readonly Button _photoButton = MakeButton("拍照定位", 110);
    private readonly Button _pickButton = MakeButton("取一个料", 110);

    private bool _busy;
    private bool _syncingSafety;
    private long _frameId;
    private int _logIndex;

    public MotionDebugPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();

        _timer.Tick += (_, _) => RefreshStatus();
        _timer.Start();
        RefreshStatus();
    }

    private bool IsReady => _workcell.Motion.State == CellState.Idle && !_busy;

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        root.Controls.Add(BuildTopBar(), 0, 0);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var robotTab = new TabPage("机器人调试") { BackColor = Color.FromArgb(235, 237, 240) };
        var ioTab = new TabPage("IO监控调试") { BackColor = Color.FromArgb(235, 237, 240) };
        robotTab.Controls.Add(BuildRobotTab());
        ioTab.Controls.Add(BuildIoMonitorTab());
        tabs.TabPages.Add(robotTab);
        tabs.TabPages.Add(ioTab);
        root.Controls.Add(tabs, 0, 1);
    }

    private Control BuildTopBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.FromArgb(32, 36, 44),
            Padding = new Padding(10, 7, 10, 0),
        };

        StyleTopButton(_connectButton);
        StyleTopButton(_disconnectButton);
        StyleTopButton(_recoverButton);
        var advancedButton = MakeButton("高级调试…（示教/托盘/俯视）", 230);
        StyleTopButton(advancedButton);

        _connectButton.Click += (_, _) => ConnectWorkcell();
        _disconnectButton.Click += (_, _) => DisconnectWorkcell();
        _recoverButton.Click += (_, _) => RecoverFromFault();
        advancedButton.Click += (_, _) => ShowAdvancedDebug();
        _estopCheck.CheckedChanged += (_, _) => OnEstopToggled();

        bar.Controls.AddRange(new Control[]
        {
            _connectButton, _disconnectButton, _recoverButton, _estopCheck,
            advancedButton, _stateLabel, _safetyLabel, _positionLabel,
        });
        return bar;
    }

    private Control BuildRobotTab()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(8),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(BuildCoordinateGroup(), 0, 0);
        left.Controls.Add(BuildMotionGroup(), 0, 1);
        root.Controls.Add(left, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8, 0, 0, 0),
        };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
        right.Controls.Add(BuildOutputGroup(), 0, 0);
        right.Controls.Add(BuildManualDebugGroup(), 0, 1);
        right.Controls.Add(BuildLogGroup(), 0, 2);
        root.Controls.Add(right, 1, 0);

        return root;
    }

    private Control BuildCoordinateGroup()
    {
        var group = new GroupBox
        {
            Text = "当前坐标（笛卡尔，mm / 度）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 8,
            RowCount = 2,
        };
        for (int i = 0; i < 8; ++i)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5f));
        }
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

        AddCoordPair(grid, 0, "X", _xValue);
        AddCoordPair(grid, 2, "Y", _yValue);
        AddCoordPair(grid, 4, "Z", _zValue);
        AddCoordPair(grid, 6, "A", _aValue);

        var joints = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 4, 0, 0),
        };
        joints.Controls.Add(JointLabel("J1", _j1Value));
        joints.Controls.Add(JointLabel("J2", _j2Value));
        joints.Controls.Add(JointLabel("J3", _j3Value));
        joints.Controls.Add(JointLabel("J4", _j4Value));
        joints.Controls.Add(JointLabel("J5", _j5Value));
        joints.Controls.Add(new Label
        {
            Text = "关节角由控制器内置逆解计算，真机接入后显示",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(12, 8, 0, 0),
        });
        grid.Controls.Add(joints, 0, 1);
        grid.SetColumnSpan(joints, 8);

        group.Controls.Add(grid);
        return group;
    }

    private static void AddCoordPair(
        TableLayoutPanel grid, int column, string title, Label value)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom,
            ForeColor = Color.DimGray,
            Font = new Font("Microsoft YaHei UI", 9F),
        }, column, 0);
        grid.Controls.Add(value, column + 1, 0);
    }

    private static Control JointLabel(string name, Label value)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 16, 0),
        };
        panel.Controls.Add(new Label
        {
            Text = name,
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 2, 4, 0),
        });
        panel.Controls.Add(value);
        return panel;
    }

    private Control BuildMotionGroup()
    {
        var group = new GroupBox
        {
            Text = "运动控制（点动 / 角度 / 第五轴）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 8,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        for (int i = 0; i < 8; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 12.5f));
        }

        var speedRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        speedRow.Controls.Add(new Label
        {
            Text = "手动速度",
            AutoSize = true,
            Margin = new Padding(4, 7, 6, 0),
        });
        speedRow.Controls.Add(_manualSpeed);
        speedRow.Controls.Add(new Label
        {
            Text = "mm/s",
            AutoSize = true,
            Margin = new Padding(4, 7, 0, 0),
            ForeColor = Color.Gray,
        });
        grid.Controls.Add(speedRow, 0, 0);
        grid.SetColumnSpan(speedRow, 3);

        var stepRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        (string Text, decimal Step)[] steps =
        {
            ("1 mm", 1m), ("0.5 mm", 0.5m), ("0.1 mm", 0.1m),
            ("0.01 mm", 0.01m), ("10 mm", 10m),
        };
        foreach ((string text, decimal step) in steps)
        {
            var radio = new RadioButton
            {
                Text = text,
                AutoSize = true,
                Tag = step,
                Checked = step == 1m,
                Margin = new Padding(2, 6, 8, 0),
            };
            radio.CheckedChanged += (_, _) =>
            {
                if (radio.Checked)
                {
                    _customStep.Enabled = false;
                }
            };
            stepRow.Controls.Add(radio);
        }
        _customStepRadio.CheckedChanged += (_, _) =>
        {
            _customStep.Enabled = _customStepRadio.Checked;
        };
        stepRow.Controls.Add(_customStepRadio);
        stepRow.Controls.Add(_customStep);
        grid.Controls.Add(stepRow, 0, 1);
        grid.SetColumnSpan(stepRow, 3);

        AddJogButton(grid, "X-", 0, -1, 0, 2);
        AddJogButton(grid, "Z+", 2, +1, 2, 2);
        AddJogButton(grid, "Y+", 1, +1, 0, 3);
        AddJogButton(grid, "Y-", 1, -1, 2, 3);
        AddJogButton(grid, "X+", 0, +1, 0, 4);
        AddJogButton(grid, "Z-", 2, -1, 2, 4);

        var anglePlus = MakeButton("角度+", 0);
        anglePlus.Dock = DockStyle.Fill;
        anglePlus.Margin = new Padding(3);
        anglePlus.Click += (_, _) => Jog(3, +1);
        _jogButtons.Add(anglePlus);
        grid.Controls.Add(anglePlus, 0, 5);

        _angleStep.Dock = DockStyle.Fill;
        _angleStep.Margin = new Padding(3);
        grid.Controls.Add(_angleStep, 1, 5);

        var angleMinus = MakeButton("角度-", 0);
        angleMinus.Dock = DockStyle.Fill;
        angleMinus.Margin = new Padding(3);
        angleMinus.Click += (_, _) => Jog(3, -1);
        _jogButtons.Add(angleMinus);
        grid.Controls.Add(angleMinus, 2, 5);

        var rotateButton = MakeButton("按角度旋转", 0);
        rotateButton.Dock = DockStyle.Fill;
        rotateButton.Margin = new Padding(3);
        rotateButton.Click += (_, _) => RotateByAngle();
        _jogButtons.Add(rotateButton);
        grid.Controls.Add(rotateButton, 0, 6);
        grid.SetColumnSpan(rotateButton, 3);

        var axis5Minus = MakeButton("轴5-", 0);
        axis5Minus.Dock = DockStyle.Fill;
        axis5Minus.Margin = new Padding(3);
        axis5Minus.Enabled = false;
        axis5Minus.Tag = "第五轴/送料轴硬件未确认";
        grid.Controls.Add(axis5Minus, 0, 7);

        var axis5Plus = MakeButton("轴5+", 0);
        axis5Plus.Dock = DockStyle.Fill;
        axis5Plus.Margin = new Padding(3);
        axis5Plus.Enabled = false;
        grid.Controls.Add(axis5Plus, 2, 7);

        var hint = new Label
        {
            Text = "角度± 按步长旋转；轴5 待送料轴硬件确认",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(3, 8, 0, 0),
        };
        grid.Controls.Add(hint, 1, 7);

        group.Controls.Add(grid);
        return group;
    }

    private void AddJogButton(
        TableLayoutPanel grid, string text, int axis, double sign, int column, int row)
    {
        var button = MakeButton(text, 0);
        button.Dock = DockStyle.Fill;
        button.Margin = new Padding(3);
        button.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        button.Click += (_, _) => Jog(axis, sign);
        _jogButtons.Add(button);
        grid.Controls.Add(button, column, row);
    }

    private Control BuildOutputGroup()
    {
        var group = new GroupBox
        {
            Text = "常用输出（Mock，点击切换）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int i = 0; i < 4; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        }

        for (int i = 0; i < OutputNames.Length; ++i)
        {
            string name = OutputNames[i];
            var button = MakeButton(name, 0);
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(3);
            button.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            button.Click += (_, _) => ToggleOutput(name, button);
            _outputButtons[name] = button;
            grid.Controls.Add(button, i % 2, i / 2);
        }

        var allOff = MakeButton("全部关闭", 0);
        allOff.Dock = DockStyle.Fill;
        allOff.Margin = new Padding(3);
        allOff.Click += (_, _) => ResetOutputs();
        grid.Controls.Add(allOff, 1, 3);

        foreach (Button button in _outputButtons.Values)
        {
            StyleOutput(button, false);
        }
        group.Controls.Add(grid);
        return group;
    }

    private Control BuildManualDebugGroup()
    {
        var group = new GroupBox
        {
            Text = "手动调试",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
        };
        _photoButton.Width = 150;
        _photoButton.Height = 32;
        _photoButton.Click += async (_, _) => await CaptureAsync();
        _pickButton.Width = 150;
        _pickButton.Height = 32;
        _pickButton.Click += async (_, _) => await PickOneAsync();
        panel.Controls.Add(_photoButton);
        panel.Controls.Add(_pickButton);
        panel.Controls.Add(_pickInfo);
        group.Controls.Add(panel);
        return group;
    }

    private Control BuildLogGroup()
    {
        var group = new GroupBox
        {
            Text = "日志",
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
        };
        group.Controls.Add(_logBox);
        return group;
    }

    private Control BuildIoMonitorTab()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(8),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var hint = new Label
        {
            Text = "双击行模拟 ON/OFF；急停/安全门/气压/心跳/伺服故障会联动 SafetyMonitor。" +
                   "端口号为说明书默认值，正式点位表确认后替换。",
            Dock = DockStyle.Fill,
            ForeColor = Color.DarkSlateGray,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        root.Controls.Add(hint, 0, 0);
        root.SetColumnSpan(hint, 2);

        var inputGroup = new GroupBox
        {
            Text = "输入 IO（IN）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        inputGroup.Controls.Add(_inputGrid);

        var outputGroup = new GroupBox
        {
            Text = "输出 IO（OUT）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        var outputLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        outputLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        outputLayout.Controls.Add(_outputGrid, 0, 0);

        var resetButton = MakeButton("全部输出关闭", 130);
        resetButton.Anchor = AnchorStyles.Right;
        resetButton.Click += (_, _) => ResetOutputs();
        outputLayout.Controls.Add(resetButton, 0, 1);
        outputGroup.Controls.Add(outputLayout);

        root.Controls.Add(inputGroup, 0, 1);
        root.Controls.Add(outputGroup, 1, 1);

        PopulateInputGrid();
        PopulateOutputGrid();
        return root;
    }

    private static DataGridView BuildSignalGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            Font = new Font("Microsoft YaHei UI", 8.5F),
            RowTemplate = { Height = 22 },
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "port", HeaderText = "端口", FillWeight = 12,
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "name", HeaderText = "信号", FillWeight = 52,
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "state", HeaderText = "状态", FillWeight = 16,
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "kind", HeaderText = "类型", FillWeight = 26,
        });
        return grid;
    }

    private void PopulateInputGrid()
    {
        _inputGrid.Rows.Clear();
        foreach (IoSignal signal in IoSignalCatalog.SafetyInputs)
        {
            AddSignalRow(_inputGrid, signal, "安全输入");
        }
        foreach (IoSignal signal in IoSignalCatalog.Inputs)
        {
            AddSignalRow(_inputGrid, signal, "模拟输入");
        }
        _inputGrid.CellDoubleClick += (_, e) => ToggleInputRow(e.RowIndex);
    }

    private void PopulateOutputGrid()
    {
        _outputGrid.Rows.Clear();
        foreach (IoSignal signal in IoSignalCatalog.Outputs)
        {
            AddSignalRow(_outputGrid, signal, "模拟输出");
        }
        _outputGrid.CellDoubleClick += (_, e) => ToggleOutputRow(e.RowIndex);
    }

    private static void AddSignalRow(
        DataGridView grid, IoSignal signal, string kind)
    {
        int index = grid.Rows.Add(signal.Port, signal.Name, "OFF", kind);
        grid.Rows[index].Tag = signal;
    }

    private void ToggleInputRow(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _inputGrid.Rows.Count)
        {
            return;
        }
        if (_inputGrid.Rows[rowIndex].Tag is not IoSignal signal)
        {
            return;
        }

        if (signal.IsSafety)
        {
            ToggleSafety(signal.Name);
        }
        else
        {
            _workcell.Io.ToggleInput(signal.Name);
            Log($"模拟输入 {signal.Name} → " +
                (_workcell.Io.GetInput(signal.Name) ? "ON" : "OFF"));
        }
    }

    private void ToggleOutputRow(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _outputGrid.Rows.Count)
        {
            return;
        }
        if (_outputGrid.Rows[rowIndex].Tag is not IoSignal signal)
        {
            return;
        }

        _workcell.Io.ToggleOutput(signal.Name);
        bool on = _workcell.Io.GetOutput(signal.Name);
        if (_outputButtons.TryGetValue(signal.Name, out Button? button))
        {
            StyleOutput(button, on);
        }
        Log($"模拟输出 {signal.Name} → {(on ? "ON" : "OFF")}");
    }

    private void ToggleSafety(string name)
    {
        SafetyInputs current = _workcell.Safety.Inputs;
        var next = new SafetyInputs
        {
            EmergencyStopPressed = current.EmergencyStopPressed,
            SafetyDoorOpen = current.SafetyDoorOpen,
            AirPressureOk = current.AirPressureOk,
            ControllerHeartbeatOk = current.ControllerHeartbeatOk,
            VisionHeartbeatOk = current.VisionHeartbeatOk,
            ServoFault = current.ServoFault,
        };

        switch (name)
        {
            case "急停":
                next.EmergencyStopPressed = !current.EmergencyStopPressed;
                break;
            case "安全门":
                next.SafetyDoorOpen = !current.SafetyDoorOpen;
                break;
            case "气压正常":
                next.AirPressureOk = !current.AirPressureOk;
                break;
            case "控制器心跳":
                next.ControllerHeartbeatOk = !current.ControllerHeartbeatOk;
                break;
            case "视觉心跳":
                next.VisionHeartbeatOk = !current.VisionHeartbeatOk;
                break;
            case "伺服故障":
                next.ServoFault = !current.ServoFault;
                break;
            default:
                return;
        }

        _workcell.Safety.SetInputs(next);
        Log($"安全输入 {name} 已切换（当前安全状态：{_workcell.Safety.Evaluate().Level}）。");
        UpdateButtons();
    }

    private void ConnectWorkcell()
    {
        if (_busy || _workcell.Motion.State != CellState.Disconnected)
        {
            return;
        }

        _busy = true;
        try
        {
            OperationResult result = _workcell.Initialize();
            Log(result.Success
                ? "已连接并回零，Delta 逆解已建立。"
                : "初始化失败：" + result.Error);
            if (!result.Success)
            {
                MessageBox.Show(this, result.Error, "初始化失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private void DisconnectWorkcell()
    {
        if (_busy || _workcell.Motion.State == CellState.Disconnected)
        {
            return;
        }

        OperationResult result = _workcell.Motion.Shutdown();
        Log(result.Success
            ? "已安全断开：停止 → 退出逆解 → 断使能。"
            : "断开失败：" + result.Error);
        UpdateButtons();
    }

    private void RecoverFromFault()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            OperationResult result = _workcell.Motion.RecoverFromFault(rehome: true);
            Log(result.Success
                ? "故障已复位：已重新回零并建立逆解。"
                : "故障复位失败：" + result.Error);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private void OnEstopToggled()
    {
        if (_syncingSafety)
        {
            return;
        }

        SafetyInputs current = _workcell.Safety.Inputs;
        _workcell.Safety.SetInputs(new SafetyInputs
        {
            EmergencyStopPressed = _estopCheck.Checked,
            SafetyDoorOpen = current.SafetyDoorOpen,
            AirPressureOk = current.AirPressureOk,
            ControllerHeartbeatOk = current.ControllerHeartbeatOk,
            VisionHeartbeatOk = current.VisionHeartbeatOk,
            ServoFault = current.ServoFault,
        });

        Log(_estopCheck.Checked
            ? "已触发模拟急停：停止所有轴，进入故障状态。"
            : "急停已释放；请点“故障复位（回零）”恢复。");
    }

    private void Jog(int axis, double sign)
    {
        if (!IsReady)
        {
            Log("请先连接并回零，且当前没有运动/报警。");
            return;
        }

        double step = SelectedStep();
        OperationResult result = _workcell.Motion.Jog(
            axis, sign * step, (double)_manualSpeed.Value);
        if (result.Success)
        {
            string axisName = axis switch
            {
                0 => "X",
                1 => "Y",
                2 => "Z",
                _ => "R",
            };
            Log($"点动 {axisName}{(sign > 0 ? "+" : "-")}{step:0.###}");
        }
        else
        {
            Log("点动失败：" + result.Error);
        }
    }

    private void RotateByAngle()
    {
        if (!IsReady)
        {
            Log("请先连接并回零，且当前没有运动/报警。");
            return;
        }

        double angle = (double)_angleStep.Value;
        OperationResult result = _workcell.Motion.Jog(
            3, angle, (double)_manualSpeed.Value);
        Log(result.Success
            ? $"旋转 R {angle:+0.##;-0.##} 度。"
            : "旋转失败：" + result.Error);
    }

    private double SelectedStep()
    {
        foreach (Control control in FindStepRadios())
        {
            if (control is RadioButton { Checked: true } radio &&
                radio.Tag is decimal step)
            {
                return (double)step;
            }
        }
        return (double)_customStep.Value;
    }

    private IEnumerable<Control> FindStepRadios()
    {
        // 步长单选框都在运动控制组里；直接遍历一次控件树。
        var stack = new Stack<Control>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            Control current = stack.Pop();
            if (current is RadioButton radio && radio.Tag is decimal)
            {
                yield return radio;
            }
            foreach (Control child in current.Controls)
            {
                stack.Push(child);
            }
        }
    }

    private void ToggleOutput(string name, Button button)
    {
        _workcell.Io.ToggleOutput(name);
        bool on = _workcell.Io.GetOutput(name);
        StyleOutput(button, on);
        Log($"常用输出 {name} → {(on ? "ON" : "OFF")}（Mock）");
    }

    private void ResetOutputs()
    {
        _workcell.Io.ResetOutputs();
        foreach (Button button in _outputButtons.Values)
        {
            StyleOutput(button, false);
        }
        Log("全部模拟输出已关闭。");
    }

    private async Task CaptureAsync()
    {
        if (_busy)
        {
            return;
        }
        if (_workcell.Motion.State == CellState.Disconnected)
        {
            Log("请先连接并回零。");
            return;
        }

        _photoButton.Enabled = false;
        try
        {
            OperationResult<List<PickTarget>> result =
                await _workcell.VisionService.GetPickTargetsAsync(++_frameId);
            _lastTargets.Clear();
            if (!result.Success)
            {
                _pickInfo.Text = "拍照定位失败：" + result.Error;
                Log("拍照定位失败：" + result.Error);
                return;
            }

            _lastTargets.AddRange(result.Value!);
            if (_lastTargets.Count == 0)
            {
                _pickInfo.Text = "未找到可抓取目标";
            }
            else
            {
                PickTarget first = _lastTargets[0];
                _pickInfo.Text =
                    $"目标 {_lastTargets.Count} 个 / 首个 X {first.X:F2} " +
                    $"Y {first.Y:F2} R {first.R:F2}";
            }
            Log($"拍照定位：{_lastTargets.Count} 个有效目标。");
        }
        finally
        {
            _photoButton.Enabled = true;
        }
    }

    private async Task PickOneAsync()
    {
        if (!IsReady)
        {
            Log("请先连接并回零，且当前空闲。");
            return;
        }

        if (_lastTargets.Count == 0)
        {
            await CaptureAsync();
            if (_lastTargets.Count == 0)
            {
                return;
            }
        }

        PickTarget target = _lastTargets[0];
        var pickPoint = new RobotPoint
        {
            Name = "VisionPick",
            X = target.X,
            Y = target.Y,
            Z = target.Z,
            R = target.R,
            Speed = 300,
            Accel = 3000,
            SafeZ = 10,
        };

        OperationResult safe = _workcell.Motion.MoveSafeZ(pickPoint);
        OperationResult pick = safe.Success
            ? _workcell.Motion.MoveTo(pickPoint)
            : safe;
        if (!pick.Success)
        {
            Log("取料运动失败：" + pick.Error);
            return;
        }

        Log("Mock 真空 ON（取料）。");
        _workcell.Motion.MoveSafeZ(pickPoint);

        RobotPoint place = _workcell.Points.TryGet("Place", out RobotPoint? p) && p != null
            ? p
            : new RobotPoint
            {
                Name = "Place", X = 200, Y = 200, Z = -50, SafeZ = 10,
                Speed = 300, Accel = 3000,
            };
        OperationResult placeSafe = _workcell.Motion.MoveSafeZ(place);
        OperationResult placeResult = placeSafe.Success
            ? _workcell.Motion.MoveTo(place)
            : placeSafe;
        if (!placeResult.Success)
        {
            Log("放料运动失败：" + placeResult.Error);
            return;
        }

        Log("Mock 真空 OFF，放料完成。");
        _lastTargets.RemoveAt(0);
    }

    private void ShowAdvancedDebug()
    {
        using var form = new MainForm(_workcell)
        {
            StartPosition = FormStartPosition.CenterParent,
        };
        form.ShowDialog(this);
    }

    private void RefreshStatus()
    {
        CellState state = _workcell.Motion.State;
        _stateLabel.Text = $"状态：{state}";

        SafetyStatus safety = _workcell.Safety.Evaluate();
        _safetyLabel.Text =
            $"安全：{safety.Level} / {(safety.CanMotion ? "可运动" : "禁止运动")}";
        _safetyLabel.ForeColor = safety.CanMotion ? Color.LightGreen : Color.OrangeRed;

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (position.Success)
        {
            double[] p = position.Value!;
            _positionLabel.Text =
                $"位置：X {p[0]:F2}  Y {p[1]:F2}  Z {p[2]:F2}  R {p[3]:F2}";
            _xValue.Text = p[0].ToString("F2");
            _yValue.Text = p[1].ToString("F2");
            _zValue.Text = p[2].ToString("F2");
            _aValue.Text = p[3].ToString("F2");
        }
        else
        {
            _positionLabel.Text = "位置：--";
            _xValue.Text = _yValue.Text = _zValue.Text = _aValue.Text = "--";
        }

        _syncingSafety = true;
        _estopCheck.Checked = _workcell.Safety.Inputs.EmergencyStopPressed;
        _syncingSafety = false;

        RefreshIoGrid(_inputGrid, isOutput: false);
        RefreshIoGrid(_outputGrid, isOutput: true);
        UpdateButtons();
        DrainLogs();
    }

    private void RefreshIoGrid(DataGridView grid, bool isOutput)
    {
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Tag is not IoSignal signal)
            {
                continue;
            }

            bool on = isOutput
                ? _workcell.Io.GetOutput(signal.Name)
                : ReadInput(signal);

            DataGridViewCell stateCell = row.Cells["state"];
            string text = on ? "ON" : "OFF";
            if (!Equals(stateCell.Value, text))
            {
                stateCell.Value = text;
            }

            bool normal = IsNormal(signal.Name, on);
            stateCell.Style.BackColor = normal
                ? (on ? Color.SeaGreen : Color.WhiteSmoke)
                : (on ? Color.Firebrick : Color.WhiteSmoke);
            stateCell.Style.ForeColor = on ? Color.White : Color.DimGray;
        }
    }

    private bool ReadInput(IoSignal signal)
    {
        if (!signal.IsSafety)
        {
            return _workcell.Io.GetInput(signal.Name);
        }

        SafetyInputs inputs = _workcell.Safety.Inputs;
        return signal.Name switch
        {
            "急停" => inputs.EmergencyStopPressed,
            "安全门" => inputs.SafetyDoorOpen,
            "气压正常" => inputs.AirPressureOk,
            "控制器心跳" => inputs.ControllerHeartbeatOk,
            "视觉心跳" => inputs.VisionHeartbeatOk,
            "伺服故障" => inputs.ServoFault,
            _ => false,
        };
    }

    /// <summary>对于“正常才 ON”的信号，ON 是绿色；故障类信号 ON 是红色。</summary>
    private static bool IsNormal(string name, bool on) => name switch
    {
        "气压正常" or "控制器心跳" or "视觉心跳" => on,
        "急停" or "安全门" or "伺服故障" => !on,
        _ => true,
    };

    private void UpdateButtons()
    {
        CellState state = _workcell.Motion.State;
        bool disconnected = state == CellState.Disconnected;
        _connectButton.Enabled = !_busy && disconnected;
        _disconnectButton.Enabled = !_busy && !disconnected && state != CellState.Stopping;
        _recoverButton.Enabled = !_busy && state == CellState.Faulted;
        _connectButton.BackColor = _connectButton.Enabled
            ? Color.SeaGreen : Color.FromArgb(70, 74, 82);
        _disconnectButton.BackColor = _disconnectButton.Enabled
            ? Color.FromArgb(90, 90, 90) : Color.FromArgb(70, 74, 82);
        _recoverButton.BackColor = _recoverButton.Enabled
            ? Color.DarkOrange : Color.FromArgb(70, 74, 82);

        bool ready = IsReady;
        foreach (Button button in _jogButtons)
        {
            button.Enabled = ready;
        }
        _photoButton.Enabled = ready;
        _pickButton.Enabled = ready;
    }

    private void DrainLogs()
    {
        IReadOnlyList<string> recent = _workcell.Logger.Recent;
        if (recent.Count <= _logIndex)
        {
            return;
        }

        for (int i = _logIndex; i < recent.Count; ++i)
        {
            _logBox.AppendText(recent[i] + Environment.NewLine);
        }
        _logIndex = recent.Count;
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    private void Log(string message) => _workcell.Logger.Info(message);

    private static Label TopLabel() => new()
    {
        AutoSize = true,
        ForeColor = Color.Gainsboro,
        Margin = new Padding(0, 9, 22, 0),
    };

    private static Label CoordValue() => new()
    {
        Text = "--",
        AutoSize = true,
        Anchor = AnchorStyles.Left | AnchorStyles.Bottom,
        Font = new Font("Consolas", 18F, FontStyle.Bold),
        ForeColor = Color.FromArgb(30, 34, 42),
    };

    private static Label JointValue() => new()
    {
        Text = "—",
        AutoSize = true,
        Font = new Font("Consolas", 9F),
        ForeColor = Color.DimGray,
        Margin = new Padding(0, 3, 0, 0),
    };

    private static Button MakeButton(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 30,
        Margin = new Padding(3),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(90, 94, 102),
        ForeColor = Color.White,
    };

    private static void StyleTopButton(Button button)
    {
        button.FlatAppearance.BorderSize = 0;
        button.Height = 30;
        button.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        button.Margin = new Padding(0, 0, 8, 0);
    }

    private static void StyleOutput(Button button, bool on)
    {
        button.BackColor = on ? Color.LimeGreen : Color.FromArgb(90, 94, 102);
        button.ForeColor = on ? Color.Black : Color.White;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
