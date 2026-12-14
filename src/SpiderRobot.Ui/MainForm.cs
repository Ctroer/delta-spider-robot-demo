using System.Drawing.Drawing2D;
using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.Points;
using SpiderRobot.Core.StateMachine;

namespace SpiderRobot.Ui;

public sealed class MainForm : Form
{
    private readonly OfflineWorkcell _workcell;
    private readonly bool _ownsWorkcell;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly List<Button> _actionButtons = new();

    // 俯视图静态背景缓存：网格/工作空间/托盘点只画一次，每帧只画机器人。
    private Bitmap? _topViewBackground;
    private Size _topViewBackgroundSize;
    private int _topViewTrayVersion;
    private int _topViewCachedTrayVersion = -1;
    private readonly Font _topViewLabelFont = new("Consolas", 8F);
    private readonly Font _topViewTitleFont = new("Microsoft YaHei UI", 8F);

    private SplitContainer _mainSplit = null!;
    private SplitContainer _rightSplit = null!;

    private Label _stateLabel = null!;
    private Label _safetyLabel = null!;
    private Label _positionLabel = null!;

    private Button _connectButton = null!;
    private Button _disconnectButton = null!;
    private Button _recoverButton = null!;
    private CheckBox _estopCheck = null!;
    private NumericUpDown _jogStep = null!;
    private TextBox _pointName = null!;
    private ListBox _pointsList = null!;
    private TextBox _logBox = null!;
    private DataGridView _visionGrid = null!;
    private Panel _topView = null!;
    private Button _runTrayButton = null!;
    private Button _visionButton = null!;

    private List<RobotPoint> _trayPoints = new();
    private int _logIndex;
    private long _frameId;
    private bool _busy;
    private Core.StateMachine.CellState _lastState = Core.StateMachine.CellState.Disconnected;

    /// <summary>
    /// 初始化状态跟随共享 MotionService，而不是本窗口私有标记，
    /// 这样从“运动监控及调试”主页面连接后，再打开本窗口功能仍然一致。
    /// </summary>
    private bool IsInitialized
        => _workcell.Motion.State != Core.StateMachine.CellState.Disconnected;

    public MainForm(OfflineWorkcell? workcell = null)
    {
        _workcell = workcell ?? new OfflineWorkcell(echoToConsole: false);
        _ownsWorkcell = workcell == null;

        Text = "Delta 蜘蛛手上位机 · 离线演示";
        Width = 1280;
        Height = 820;
        MinimumSize = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();

        _timer.Tick += (_, _) => RefreshStatus();
        _timer.Start();
        FormClosing += OnFormClosing;

        RefreshPointList();
        UpdateButtons();
        AppendLog("欢迎。点击“连接并回零”开始（离线 Mock，不会动真实设备）。");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try { _mainSplit.SplitterDistance = 370; } catch { /* 窗口太小时忽略 */ }
        try { _rightSplit.SplitterDistance = 360; } catch { /* 窗口太小时忽略 */ }
    }

    private void BuildLayout()
    {
        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Color.FromArgb(32, 36, 44),
            Padding = new Padding(12, 11, 12, 0),
            WrapContents = false,
        };
        _stateLabel = TopLabel();
        _safetyLabel = TopLabel();
        _positionLabel = TopLabel();
        top.Controls.AddRange(new Control[] { _stateLabel, _safetyLabel, _positionLabel });
        Controls.Add(top);

        _mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel1,
        };
        Controls.Add(_mainSplit);
        _mainSplit.BringToFront();

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(8),
        };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 140));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 250));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _mainSplit.Panel1.Controls.Add(left);

        left.Controls.Add(BuildConnectionGroup(), 0, 0);
        left.Controls.Add(BuildJogGroup(), 0, 1);
        left.Controls.Add(BuildTeachGroup(), 0, 2);
        left.Controls.Add(BuildTaskGroup(), 0, 3);

        _rightSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
        };
        _mainSplit.Panel2.Controls.Add(_rightSplit);

        var viewGroup = new GroupBox
        {
            Text = "工作区俯视图（蓝色=工作空间，蓝点=托盘点，红点=机器人）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        _topView = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Color.White };
        _topView.Paint += TopView_Paint;
        viewGroup.Controls.Add(_topView);
        _rightSplit.Panel1.Controls.Add(viewGroup);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var logTab = new TabPage("日志");
        _logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9F),
            BackColor = Color.FromArgb(26, 28, 32),
            ForeColor = Color.Gainsboro,
            BorderStyle = BorderStyle.None,
        };
        logTab.Controls.Add(_logBox);

        var visionTab = new TabPage("视觉结果");
        _visionGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Color.White,
        };
        _visionGrid.Columns.Add("uid", "UID");
        _visionGrid.Columns.Add("type", "类型");
        _visionGrid.Columns.Add("x", "机器人 X");
        _visionGrid.Columns.Add("y", "机器人 Y");
        _visionGrid.Columns.Add("r", "R");
        _visionGrid.Columns.Add("confidence", "置信度");
        visionTab.Controls.Add(_visionGrid);

        tabs.TabPages.Add(logTab);
        tabs.TabPages.Add(visionTab);
        _rightSplit.Panel2.Controls.Add(tabs);
    }

    private GroupBox BuildConnectionGroup()
    {
        var group = new GroupBox { Text = "连接 / 安全", Dock = DockStyle.Fill };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
            WrapContents = true,
        };

        _connectButton = MakeButton("连接并回零", 120);
        _connectButton.Click += (_, _) => ConnectWorkcell();
        _disconnectButton = MakeButton("安全断开", 100);
        _disconnectButton.Click += (_, _) => DisconnectWorkcell();
        _recoverButton = MakeButton("故障复位（回零）", 140);
        _recoverButton.Click += OnRecoverClicked;
        _estopCheck = new CheckBox
        {
            Text = "模拟急停",
            AutoSize = true,
            ForeColor = Color.DarkRed,
            Margin = new Padding(12, 10, 0, 0),
        };
        _estopCheck.CheckedChanged += (_, _) =>
        {
            // 设置输入后 SafetyMonitor 会触发 FaultRaised，
            // MotionService 立即 Stop 所有轴并进入 Faulted。
            _workcell.Safety.SetInputs(new SafetyInputs
            {
                EmergencyStopPressed = _estopCheck.Checked,
            });
            AppendLog(_estopCheck.Checked
                ? "已触发模拟急停：停止所有轴，进入故障状态。"
                : "急停已释放；请点击“故障复位（回零）”恢复。");
        };

        panel.Controls.AddRange(new Control[]
        {
            _connectButton, _disconnectButton, _recoverButton, _estopCheck,
        });
        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildJogGroup()
    {
        var group = new GroupBox { Text = "点动（X/Y/Z 单位 mm，R 单位度）", Dock = DockStyle.Fill };
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 3,
            Padding = new Padding(8),
        };
        for (int i = 0; i < 4; ++i)
        {
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        }
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        panel.Controls.Add(new Label
        {
            Text = "步长",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
        }, 0, 0);

        _jogStep = new NumericUpDown
        {
            Minimum = 0.1m,
            Maximum = 50m,
            Value = 5m,
            DecimalPlaces = 1,
            Increment = 0.5m,
            Dock = DockStyle.Fill,
        };
        panel.Controls.Add(_jogStep, 1, 0);
        panel.SetColumnSpan(_jogStep, 3);

        AddJogButton(panel, "X-", 0, -1, 0, 1);
        AddJogButton(panel, "X+", 0, +1, 1, 1);
        AddJogButton(panel, "Y-", 1, -1, 2, 1);
        AddJogButton(panel, "Y+", 1, +1, 3, 1);
        AddJogButton(panel, "Z-", 2, -1, 0, 2);
        AddJogButton(panel, "Z+", 2, +1, 1, 2);
        AddJogButton(panel, "R-", 3, -1, 2, 2);
        AddJogButton(panel, "R+", 3, +1, 3, 2);

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildTeachGroup()
    {
        var group = new GroupBox { Text = "点位示教", Dock = DockStyle.Fill };
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            Padding = new Padding(8),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

        panel.Controls.Add(new Label
        {
            Text = "点名",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
        }, 0, 0);

        _pointName = new TextBox { Text = "MyPoint", Dock = DockStyle.Fill };
        panel.Controls.Add(_pointName, 1, 0);

        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));

        var saveButton = MakeButton("保存当前点位", 120);
        saveButton.Dock = DockStyle.Fill;
        saveButton.Click += (_, _) => SaveCurrentPoint();
        _actionButtons.Add(saveButton);

        var refreshButton = MakeButton("刷新列表", 90);
        refreshButton.Dock = DockStyle.Fill;
        refreshButton.Click += (_, _) => RefreshPointList();

        actions.Controls.Add(saveButton, 0, 0);
        actions.Controls.Add(refreshButton, 1, 0);
        panel.Controls.Add(actions, 0, 1);
        panel.SetColumnSpan(actions, 2);

        _pointsList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        panel.Controls.Add(_pointsList, 0, 2);
        panel.SetColumnSpan(_pointsList, 2);

        var moveButton = MakeButton("移动到选中点", 110);
        moveButton.Dock = DockStyle.Fill;
        moveButton.Click += (_, _) => MoveSelectedPoint();
        _actionButtons.Add(moveButton);
        panel.Controls.Add(moveButton, 0, 3);
        panel.SetColumnSpan(moveButton, 2);

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildTaskGroup()
    {
        var group = new GroupBox { Text = "任务", Dock = DockStyle.Fill };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
        };

        _runTrayButton = MakeButton("运行托盘 3×4（12 件）", 230);
        _runTrayButton.Height = 36;
        _runTrayButton.Click += OnRunTrayClicked;
        _actionButtons.Add(_runTrayButton);

        _visionButton = MakeButton("视觉检测（Mock，快速）", 230);
        _visionButton.Height = 36;
        _visionButton.Click += OnVisionClicked;
        _actionButtons.Add(_visionButton);

        var hint = new Label
        {
            Text = "视觉示教 / 标定向导请用顶部导航；本页是运动监控与调试。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(0, 4, 0, 4),
        };

        var clearButton = MakeButton("清空日志", 230);
        clearButton.Click += (_, _) =>
        {
            _logBox.Clear();
            _logIndex = _workcell.Logger.Recent.Count;
        };

        panel.Controls.Add(_runTrayButton);
        panel.Controls.Add(_visionButton);
        panel.Controls.Add(clearButton);
        panel.Controls.Add(hint);
        group.Controls.Add(panel);
        return group;
    }

    private static Label TopLabel() => new()
    {
        AutoSize = true,
        ForeColor = Color.Gainsboro,
        Margin = new Padding(0, 0, 28, 0),
        Text = "--",
    };

    private static Button MakeButton(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 32,
        Margin = new Padding(0, 0, 8, 6),
    };

    private void AddJogButton(
        TableLayoutPanel panel, string text, int axis, double sign, int column, int row)
    {
        var button = new Button
        {
            Text = text,
            Dock = DockStyle.Fill,
            Margin = new Padding(2),
        };
        button.Click += (_, _) => Jog(axis, sign);
        panel.Controls.Add(button, column, row);
        _actionButtons.Add(button);
    }

    private void ConnectWorkcell()
    {
        if (_busy || IsInitialized)
        {
            return;
        }

        OperationResult result = _workcell.Initialize();
        if (!result.Success)
        {
            AppendLog("初始化失败：" + result.Error);
            MessageBox.Show(this, result.Error, "初始化失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        OperationResult<List<RobotPoint>> generated =
            TrayPointGenerator.Generate(_workcell.CreateDemoTray());
        if (generated.Success)
        {
            _trayPoints = generated.Value!;
            ++_topViewTrayVersion;
            InvalidateTopViewCache();
        }

        RefreshPointList();
        UpdateButtons();
        AppendLog("已连接并回零，Delta 逆解已建立。");
    }

    private void DisconnectWorkcell()
    {
        if (_busy || !IsInitialized)
        {
            return;
        }

        OperationResult result = _workcell.Motion.Shutdown();
        if (!result.Success)
        {
            AppendLog("断开失败：" + result.Error);
            MessageBox.Show(this, result.Error, "断开失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        UpdateButtons();
        AppendLog("已安全断开：停止 → 退出逆解 → 断使能。");
    }

    private void OnRecoverClicked(object? sender, EventArgs e)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            // 默认重新回零：急停/安全门/伺服故障后位置可能已不可信。
            OperationResult result = _workcell.Motion.RecoverFromFault(rehome: true);
            if (result.Success)
            {
                AppendLog("故障已复位：已重新回零并建立逆解。");
            }
            else
            {
                AppendLog("故障复位失败：" + result.Error);
                MessageBox.Show(this, result.Error, "故障复位失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            SetBusy(false);
            RefreshStatus();
        }
    }

    private void Jog(int axis, double sign)
    {
        if (!IsInitialized)
        {
            AppendLog("请先连接并回零。");
            return;
        }

        double step = (double)_jogStep.Value;
        OperationResult result = _workcell.Motion.Jog(axis, sign * step, 300);
        if (result.Success)
        {
            string axisName = axis switch
            {
                0 => "X",
                1 => "Y",
                2 => "Z",
                _ => "R",
            };
            AppendLog($"点动 {axisName}{(sign > 0 ? "+" : "-")}{step:F1}");
        }
        else
        {
            AppendLog("点动失败：" + result.Error);
        }
    }

    private void SaveCurrentPoint()
    {
        if (!IsInitialized)
        {
            AppendLog("请先连接并回零。");
            return;
        }

        string name = _pointName.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "请输入点位名。", "提示");
            return;
        }

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (!position.Success)
        {
            AppendLog("读取位置失败：" + position.Error);
            return;
        }

        double[] p = position.Value!;
        var point = new RobotPoint
        {
            Name = name,
            X = p[0],
            Y = p[1],
            Z = p[2],
            R = p[3],
            Speed = 300,
            Accel = 3000,
            SafeZ = 10,
        };

        _workcell.Points.Upsert(point);
        _workcell.Points.Save();
        RefreshPointList();
        AppendLog($"已保存点位 {name}：{point}");
    }

    private void MoveSelectedPoint()
    {
        if (!IsInitialized)
        {
            AppendLog("请先连接并回零。");
            return;
        }
        if (_pointsList.SelectedItem is not string name)
        {
            AppendLog("请先在列表中选择一个点位。");
            return;
        }
        if (!_workcell.Points.TryGet(name, out RobotPoint? point) || point == null)
        {
            AppendLog("点位不存在：" + name);
            return;
        }

        OperationResult result = _workcell.Motion.MoveTo(point);
        AppendLog(result.Success
            ? $"已移动到 {name}。"
            : $"移动失败：{result.Error}");
    }

    private async void OnRunTrayClicked(object? sender, EventArgs e)
    {
        if (!IsInitialized || _busy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            TrayDefinition tray = _workcell.CreateDemoTray();
            RobotPoint place = _workcell.Points.TryGet("Place", out RobotPoint? p) && p != null
                ? p
                : new RobotPoint { Name = "Place", X = 200, Y = 200, Z = -50, SafeZ = 10 };

            OperationResult<int> result = await _workcell.TrayRunner.RunTrayAsync(
                tray, place, maxParts: 12);

            if (result.Success)
            {
                AppendLog($"托盘抓放完成：{result.Value} 件。");
            }
            else
            {
                AppendLog("托盘失败：" + result.Error);
                MessageBox.Show(this, result.Error, "托盘失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            SetBusy(false);
            RefreshStatus();
        }
    }

    private async void OnVisionClicked(object? sender, EventArgs e)
    {
        if (!IsInitialized)
        {
            AppendLog("请先连接并回零。");
            return;
        }

        // 关键：UI 线程必须 await 异步方法，不能用 .GetResult() 同步等待，
        // 否则 Task.Delay 完成后要回 UI 线程，而 UI 线程正被阻塞 → 死锁。
        _visionButton.Enabled = false;
        try
        {
            OperationResult<List<PickTarget>> result =
                await _workcell.VisionService.GetPickTargetsAsync(++_frameId);

            _visionGrid.Rows.Clear();
            if (!result.Success)
            {
                AppendLog("视觉失败：" + result.Error);
                return;
            }

            foreach (PickTarget target in result.Value!)
            {
                string uid = target.Uid.Length > 8 ? target.Uid[..8] : target.Uid;
                _visionGrid.Rows.Add(
                    uid,
                    target.PartType,
                    target.X.ToString("F2"),
                    target.Y.ToString("F2"),
                    target.R.ToString("F2"),
                    target.Confidence.ToString("F2"));
            }

            AppendLog($"视觉检测完成：{result.Value!.Count} 个有效目标（低置信度已过滤）。");
        }
        finally
        {
            _visionButton.Enabled = IsInitialized && !_busy;
        }
    }

    private void RefreshPointList()
    {
        _pointsList.Items.Clear();
        foreach (RobotPoint point in _workcell.Points.All)
        {
            _pointsList.Items.Add(point.Name);
        }
    }

    private void RefreshStatus()
    {
        CellState state = _workcell.Motion.State;
        if (state != _lastState)
        {
            _lastState = state;
            UpdateButtons();
        }

        _stateLabel.Text = $"状态：{state}";

        SafetyStatus safety = _workcell.Safety.Evaluate();
        _safetyLabel.Text =
            $"安全：{safety.Level} / {(safety.CanMotion ? "可运动" : "禁止运动")}";
        _safetyLabel.ForeColor = safety.CanMotion
            ? Color.LightGreen
            : Color.OrangeRed;

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        _positionLabel.Text = position.Success
            ? $"位置：X {position.Value![0]:F2}  Y {position.Value[1]:F2}  " +
              $"Z {position.Value[2]:F2}  R {position.Value[3]:F2}"
            : "位置：--";

        _topView.Invalidate();
        DrainLogs();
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
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    private void UpdateButtons()
    {
        CellState state = _workcell.Motion.State;
        bool ready = !_busy && IsInitialized;
        bool idle = ready && state == CellState.Idle;

        _connectButton.Enabled = !_busy && !IsInitialized;
        _disconnectButton.Enabled = ready;
        _recoverButton.Enabled = ready && state == CellState.Faulted;

        foreach (Button button in _actionButtons)
        {
            button.Enabled = idle;
        }
    }

    private void AppendLog(string message)
    {
        _logBox.AppendText($"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    private void TopView_Paint(object? sender, PaintEventArgs e)
    {
        int width = _topView.Width;
        int height = _topView.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        EnsureTopViewBackground(width, height);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_topViewBackground != null)
        {
            g.DrawImageUnscaled(_topViewBackground, 0, 0);
        }

        float cx = width / 2f;
        float cy = height / 2f;
        float scale = Math.Min(width, height) / 900f;

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (position.Success && _workcell.Motion.State != Core.StateMachine.CellState.Disconnected)
        {
            double[] p = position.Value!;
            float x = cx + (float)p[0] * scale;
            float y = cy - (float)p[1] * scale;
            using var robotPen = new Pen(Color.Crimson, 2.5f);
            using var robotBrush = new SolidBrush(Color.Crimson);
            g.FillEllipse(robotBrush, x - 6, y - 6, 12, 12);
            g.DrawLine(robotPen, x - 14, y, x + 14, y);
            g.DrawLine(robotPen, x, y - 14, x, y + 14);
            g.DrawString(
                $"X={p[0]:F1}, Y={p[1]:F1}",
                _topViewLabelFont,
                Brushes.Crimson,
                x + 10,
                y + 6);
        }

        g.DrawString("400mm 视野 · 每格 50mm", _topViewTitleFont, Brushes.Gray, 8, 8);
    }

    /// <summary>
    /// 只把网格/工作空间/托盘点画到缓存位图；每帧只重画机器人，避免每帧重绘上百条线。
    /// </summary>
    private void EnsureTopViewBackground(int width, int height)
    {
        var size = new Size(width, height);
        if (_topViewBackground != null
            && _topViewBackgroundSize == size
            && _topViewCachedTrayVersion == _topViewTrayVersion)
        {
            return;
        }

        _topViewBackground?.Dispose();
        _topViewBackground = new Bitmap(width, height);
        _topViewBackgroundSize = size;
        _topViewCachedTrayVersion = _topViewTrayVersion;

        using Graphics g = Graphics.FromImage(_topViewBackground);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);

        float cx = width / 2f;
        float cy = height / 2f;
        float scale = Math.Min(width, height) / 900f;

        using (var gridPen = new Pen(Color.FromArgb(238, 238, 238)))
        {
            for (int mm = -400; mm <= 400; mm += 50)
            {
                float x = cx + mm * scale;
                float y = cy - mm * scale;
                g.DrawLine(gridPen, x, 0, x, height);
                g.DrawLine(gridPen, 0, y, width, y);
            }
        }

        using (var axisPen = new Pen(Color.Gray, 1))
        {
            g.DrawLine(axisPen, cx, 0, cx, height);
            g.DrawLine(axisPen, 0, cy, width, cy);
        }

        using (var workspacePen = new Pen(Color.SteelBlue, 2))
        {
            float radius = 350 * scale;
            g.DrawEllipse(workspacePen, cx - radius, cy - radius, radius * 2, radius * 2);
        }

        using var trayBrush = new SolidBrush(Color.RoyalBlue);
        foreach (RobotPoint point in _trayPoints)
        {
            float x = cx + (float)point.X * scale;
            float y = cy - (float)point.Y * scale;
            g.FillEllipse(trayBrush, x - 4, y - 4, 8, 8);
        }
    }

    private void InvalidateTopViewCache()
    {
        _topViewBackground?.Dispose();
        _topViewBackground = null;
        _topView.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _topViewBackground?.Dispose();
            _topViewLabelFont.Dispose();
            _topViewTitleFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        _timer.Stop();
        if (!_ownsWorkcell || !IsInitialized)
        {
            return;
        }

        try
        {
            _workcell.Motion.Shutdown();
        }
        catch
        {
            // 关闭窗口时不再弹错，避免用户关不掉
        }
    }
}
