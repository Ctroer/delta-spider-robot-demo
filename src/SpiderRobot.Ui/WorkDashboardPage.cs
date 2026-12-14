using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.Points;
using SpiderRobot.Core.StateMachine;
using SpiderRobot.Vision;
using SpiderRobot.Vision.Mvs;

namespace SpiderRobot.Ui;

/// <summary>
/// 工作界面（生产看板）：工作区俯视 + 状态/计数/节拍 + 启动/停止/复位。
/// 参考柔性上料 HMI 的右侧状态栏布局；相机接入后把左侧换成实时画面。
/// </summary>
public sealed class WorkDashboardPage : UserControl
{
    private readonly OfflineWorkcell _workcell;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 200 };
    private readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 500 };

    private readonly WorkspaceView _view = new();
    private readonly TemplateView _templateView = new();
    private readonly Panel _cameraPanel = new();
    private readonly PictureBox _cameraBox = new();
    private readonly Label _cameraHint = new();
    private readonly Label _cameraStatus = new();
    private Bitmap? _cameraBitmap;
    private long _cameraVersion = -1;
    private bool _liveBusy;
    private long _previewFrameId;
    private readonly Label _recipe = new();
    private readonly Label _user = new();
    private readonly Label _speed = new();
    private readonly Label _count = new();
    private readonly Label _stateBanner = new();
    private readonly Label _position = new();
    private readonly Label _safety = new();
    private readonly Label _correction = new();
    private readonly TextBox _log = new();
    private readonly Button _startButton = new();
    private readonly Button _stopButton = new();
    private readonly Button _pauseButton = new();
    private readonly Button _resetButton = new();
    private readonly Button _clearAlarmButton = new();
    private readonly Button _clearCountButton = new();
    private readonly Button _resetTrayButton = new();
    private readonly Button _feedButton = new();

    private List<RobotPoint> _placePoints = new();
    private int _completed;
    private int _logIndex;
    private bool _running;
    private bool _busy;
    private CancellationTokenSource? _cts;

    public WorkDashboardPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        RefreshPlacePoints();
        WarnIfLowerCameraPoseOverlaps();

        _workcell.Templates.Changed += OnTemplateChanged;
        _timer.Tick += (_, _) =>
        {
            RefreshStatus();
            RefreshCameraView();
        };
        _timer.Start();
        _liveTimer.Tick += LiveTimer_Tick;
        _liveTimer.Start();
        RefreshStatus();
        RefreshCameraView();
    }

    public void SetUser(string userName, bool isAdmin)
    {
        _user.Text = isAdmin ? $"{userName}（管理员）" : userName;
    }

    private void OnTemplateChanged(TemplateSnapshot? _) => _templateView.Invalidate();

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(6),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        Controls.Add(root);

        var viewGroup = new GroupBox
        {
            Text = "",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
            Margin = new Padding(3, 6, 3, 3),
            ForeColor = Color.FromArgb(45, 50, 58),
            BackColor = Color.FromArgb(52, 58, 70),
        };
        var titleBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = Color.FromArgb(45, 50, 58),
        };
        var titleLabel = new Label
        {
            Text = "工作区俯视 / 上相机画面（白板零件 · 放料点 · 下相机拍照位）",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.Gainsboro,
            BackColor = Color.FromArgb(45, 50, 58),
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Padding = new Padding(4, 0, 0, 0),
        };
        var titleButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 188,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.FromArgb(45, 50, 58),
        };
        var loadBackground = new Button
        {
            Text = "载入底图…",
            Width = 90,
            Height = 24,
            Margin = new Padding(2),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(70, 76, 88),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 8.5F),
        };
        loadBackground.FlatAppearance.BorderSize = 0;
        loadBackground.Click += (_, _) => LoadWorkspaceBackground();
        var clearBackground = new Button
        {
            Text = "清除底图",
            Width = 82,
            Height = 24,
            Margin = new Padding(2),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(70, 76, 88),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 8.5F),
        };
        clearBackground.FlatAppearance.BorderSize = 0;
        clearBackground.Click += (_, _) =>
        {
            _view.BackgroundBitmap = null;
            AppendLog("工作区底图已清除。");
        };
        titleButtons.Controls.Add(loadBackground);
        titleButtons.Controls.Add(clearBackground);
        titleBar.Controls.Add(titleLabel);
        titleBar.Controls.Add(titleButtons);

        _view.Dock = DockStyle.Fill;
        _view.PositionProvider = () =>
        {
            OperationResult<double[]> p = _workcell.Motion.ReadPosition();
            return p.Success ? (p.Value![0], p.Value[1]) : (0.0, 0.0);
        };
        _view.PlaceProvider = () => _placePoints;
        _view.PartProvider = () => _workcell.GetPlatePartsInRobot();
        _view.PhotoPoseProvider = () =>
        {
            return _workcell.Points.TryGet(
                _workcell.ProcessSettings.LowerCameraPoseName, out RobotPoint? pose)
                ? pose
                : null;
        };
        var viewBody = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        viewBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        viewBody.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
        viewBody.Controls.Add(_view, 0, 0);
        viewBody.Controls.Add(BuildCameraPanel(), 1, 0);

        viewGroup.Controls.Add(titleBar);
        viewGroup.Controls.Add(viewBody);
        root.Controls.Add(viewGroup, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(6, 0, 0, 0),
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
        root.Controls.Add(right, 1, 0);

        right.Controls.Add(BuildInfoPanel(), 0, 0);

        _stateBanner.Dock = DockStyle.Fill;
        _stateBanner.TextAlign = ContentAlignment.MiddleCenter;
        _stateBanner.Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold);
        _stateBanner.ForeColor = Color.White;
        _stateBanner.BackColor = Color.DimGray;
        _stateBanner.Text = "未连接";
        right.Controls.Add(_stateBanner, 0, 1);

        var logGroup = new GroupBox
        {
            Text = "状态 / 报警日志",
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
        };
        _log.Dock = DockStyle.Fill;
        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Font = new Font("Consolas", 8.5F);
        _log.BackColor = Color.FromArgb(248, 249, 251);
        _log.ForeColor = Color.FromArgb(30, 30, 30);
        _log.BorderStyle = BorderStyle.None;
        logGroup.Controls.Add(_log);
        right.Controls.Add(logGroup, 0, 2);

        _position.AutoSize = true;
        _position.ForeColor = Color.DimGray;
        _position.Margin = new Padding(4, 6, 18, 0);
        _position.Text = "位置：--";

        _safety.AutoSize = true;
        _safety.ForeColor = Color.DimGray;
        _safety.Margin = new Padding(0, 6, 0, 0);
        _safety.Text = "安全：--";

        var statusRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        statusRow.Controls.Add(_position);
        statusRow.Controls.Add(_safety);
        right.Controls.Add(statusRow, 0, 3);

        right.Controls.Add(BuildActionPanel(), 0, 4);
    }

    private Control BuildCameraPanel()
    {
        _cameraPanel.Dock = DockStyle.Fill;
        _cameraPanel.BackColor = Color.FromArgb(28, 31, 38);
        _cameraPanel.Padding = new Padding(4);
        _cameraPanel.Margin = new Padding(4, 0, 0, 0);

        var title = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Text = "上相机画面（MVS）",
            ForeColor = Color.Gainsboro,
            BackColor = Color.FromArgb(45, 50, 58),
            Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(4, 0, 0, 0),
        };

        _cameraStatus.Dock = DockStyle.Bottom;
        _cameraStatus.Height = 22;
        _cameraStatus.Text = "未连接";
        _cameraStatus.ForeColor = Color.Gainsboro;
        _cameraStatus.BackColor = Color.FromArgb(45, 50, 58);
        _cameraStatus.TextAlign = ContentAlignment.MiddleLeft;
        _cameraStatus.Padding = new Padding(4, 0, 0, 0);
        _cameraStatus.Font = new Font("Microsoft YaHei UI", 8F);

        _cameraBox.Dock = DockStyle.Fill;
        _cameraBox.SizeMode = PictureBoxSizeMode.Zoom;
        _cameraBox.BackColor = Color.Black;
        _cameraBox.Margin = new Padding(0);

        _cameraHint.Dock = DockStyle.Fill;
        _cameraHint.Text =
            "上相机未连接\r\n\r\n" +
            "请到 模板参数设置 → 相机设置\r\n" +
            "连接 MVS 相机并预览";
        _cameraHint.TextAlign = ContentAlignment.MiddleCenter;
        _cameraHint.ForeColor = Color.Gainsboro;
        _cameraHint.BackColor = Color.FromArgb(28, 31, 38);
        _cameraHint.Font = new Font("Microsoft YaHei UI", 9F);
        _cameraHint.Margin = new Padding(0);

        _cameraPanel.Controls.Add(_cameraBox);
        _cameraPanel.Controls.Add(_cameraHint);
        _cameraPanel.Controls.Add(_cameraStatus);
        _cameraPanel.Controls.Add(title);
        return _cameraPanel;
    }

    private void RefreshCameraView()
    {
        if (!Visible)
        {
            return;
        }

        UpperImageSnapshot? snapshot = _workcell.GetUpperImageSnapshot();
        if (snapshot == null)
        {
            if (_cameraVersion != -1)
            {
                _cameraVersion = -1;
                _cameraBox.Image = null;
                _cameraBitmap?.Dispose();
                _cameraBitmap = null;
            }

            _cameraHint.Visible = true;
            _cameraHint.BringToFront();
            _cameraStatus.Text = _workcell.VisionService.Source is MockVisionSystem
                ? "Mock 相机：无实拍画面"
                : "等待上相机画面…";
            return;
        }

        _cameraHint.Visible = false;
        UpperImageSnapshot value = snapshot.Value;
        if (value.Version == _cameraVersion)
        {
            return;
        }
        _cameraVersion = value.Version;

        try
        {
            _cameraBitmap?.Dispose();
            _cameraBitmap = GrayBitmapFactory.FromGray(
                value.Gray, value.Width, value.Height);
            _cameraBox.Image = _cameraBitmap;
            _cameraStatus.Text =
                $"{value.Width}×{value.Height}  " +
                value.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff");
        }
        catch (Exception ex)
        {
            _cameraStatus.Text = "上相机画面显示失败：" + ex.Message;
        }
    }

    private async void LiveTimer_Tick(object? sender, EventArgs e)
    {
        if (!Visible || _running || _liveBusy)
        {
            return;
        }
        if (_workcell.VisionService.Source is not MvsVisionSystem mvs ||
            !mvs.IsConnected)
        {
            return;
        }

        _liveBusy = true;
        try
        {
            OperationResult<VisionFrame> result = await mvs.TriggerAndGrabAsync(
                ++_previewFrameId, TimeSpan.FromSeconds(2));
            if (!Visible || IsDisposed)
            {
                return;
            }
            if (result.Success)
            {
                _workcell.UpdateUpperPreviewFrame(result.Value!);
                RefreshCameraView();
            }
        }
        finally
        {
            _liveBusy = false;
        }
    }

    private Control BuildInfoPanel()
    {
        var group = new GroupBox
        {
            Text = "当前任务",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        group.Controls.Add(layout);

        _templateView.Dock = DockStyle.Fill;
        _templateView.Margin = new Padding(0, 4, 8, 2);
        _templateView.TemplateProvider = () => _workcell.Templates.Current;
        layout.Controls.Add(_templateView, 0, 0);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 5,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        for (int i = 0; i < 5; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        }
        layout.Controls.Add(grid, 1, 0);

        AddInfoRow(grid, 0, "当前档案：", _recipe, spanLastTwo: true);
        AddInfoRow(grid, 1, "当前用户：", _user, spanLastTwo: true);
        AddInfoRow(grid, 2, "上相机目标：", _speed, spanLastTwo: true);

        _correction.AutoSize = true;
        _correction.Anchor = AnchorStyles.Left;
        _correction.ForeColor = Color.Black;
        grid.Controls.Add(new Label
        {
            Text = "下相机/放料：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, 0, 3);
        grid.Controls.Add(_correction, 1, 3);
        grid.SetColumnSpan(_correction, 2);

        grid.Controls.Add(new Label
        {
            Text = "完成总个数：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, 0, 4);

        _count.AutoSize = true;
        _count.Anchor = AnchorStyles.Left;
        _count.ForeColor = Color.Black;
        _count.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
        grid.Controls.Add(_count, 1, 4);

        _clearCountButton.Text = "计数清零";
        _clearCountButton.Width = 84;
        _clearCountButton.Height = 24;
        _clearCountButton.Anchor = AnchorStyles.Right;
        _clearCountButton.Margin = new Padding(0, 4, 0, 0);
        _clearCountButton.Click += (_, _) =>
        {
            _completed = 0;
            _count.Text = "0";
            AppendLog("计数已清零。");
        };
        grid.Controls.Add(_clearCountButton, 2, 4);

        _recipe.Text = _workcell.ProcessSettings.RecipeName;
        _user.Text = "操作员";
        _speed.Text = "—";
        _correction.Text = "—";
        _count.Text = "0";

        return group;
    }

    private static void AddInfoRow(
        TableLayoutPanel grid, int row, string title, Label value,
        bool spanLastTwo = false)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, 0, row);

        value.AutoSize = true;
        value.Anchor = AnchorStyles.Left;
        value.ForeColor = Color.Black;
        grid.Controls.Add(value, 1, row);
        if (spanLastTwo)
        {
            grid.SetColumnSpan(value, 2);
        }
    }

    private Control BuildActionPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 2,
        };
        for (int i = 0; i < 3; ++i)
        {
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        }
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        StyleAction(_clearAlarmButton, "清除报警", Color.FromArgb(90, 90, 90));
        _clearAlarmButton.Click += (_, _) => ClearAlarm();
        panel.Controls.Add(_clearAlarmButton, 0, 0);

        StyleAction(_resetTrayButton, "重置放料点", Color.FromArgb(90, 90, 90));
        _resetTrayButton.Click += (_, _) =>
        {
            RefreshPlacePoints();
            _workcell.PickPlaceRunner.ResetPlaceIndex();
            AppendLog($"放料点已重置到第 1 点（N={_workcell.ProcessSettings.PlacePointCount}）。");
        };
        panel.Controls.Add(_resetTrayButton, 1, 0);

        StyleAction(_feedButton, "模拟上料", Color.FromArgb(90, 90, 90));
        _feedButton.Click += (_, _) =>
        {
            int added = _workcell.FeedMockParts(6);
            AppendLog($"模拟上料：白板新增 {added} 件。");
        };
        panel.Controls.Add(_feedButton, 2, 0);

        StyleAction(_startButton, "启动", Color.SeaGreen);
        _startButton.Click += async (_, _) => await StartRunAsync();
        panel.Controls.Add(_startButton, 0, 1);

        StyleAction(_stopButton, "停止", Color.Firebrick);
        _stopButton.Click += (_, _) => StopRun();
        panel.Controls.Add(_stopButton, 1, 1);

        StyleAction(_resetButton, "复位", Color.DarkOrange);
        _resetButton.Click += (_, _) => ResetFault();
        panel.Controls.Add(_resetButton, 2, 1);

        _pauseButton.Visible = false;
        return panel;
    }

    private static void StyleAction(Button button, string text, Color backColor)
    {
        button.Text = text;
        button.Dock = DockStyle.Fill;
        button.Margin = new Padding(3);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = backColor;
        button.ForeColor = Color.White;
        button.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
    }

    private async Task StartRunAsync()
    {
        if (_busy)
        {
            return;
        }
        if (_workcell.Motion.State != CellState.Idle)
        {
            AppendLog($"当前状态 {_workcell.Motion.State}，不能启动；先连接并回零。");
            return;
        }

        _busy = true;
        _running = true;
        _cts = new CancellationTokenSource();

        // 若相机设置页还开着实时预览，先停掉，避免和流程抢同一台相机。
        _workcell.NotifyWorkflowStarting();

        UpdateButtons();
        AppendLog(
            $"启动：上相机找料 → 取料 → 下相机纠偏 → 放料" +
            $"（N={_workcell.ProcessSettings.PlacePointCount}）。");

        try
        {
            OperationResult<int> result =
                await _workcell.PickPlaceRunner.RunAsync(null, _cts.Token);

            if (result.Success)
            {
                _completed += result.Value;
                _count.Text = _completed.ToString();
                AppendLog($"本轮完成：{result.Value} 件。");
            }
            else if (result.Error?.Contains("取消") == true)
            {
                AppendLog("已停止。");
            }
            else
            {
                AppendLog("运行失败：" + result.Error);
            }
        }
        catch (Exception ex)
        {
            AppendLog("运行异常：" + ex.Message);
        }
        finally
        {
            _running = false;
            _busy = false;
            _cts?.Dispose();
            _cts = null;
            UpdateButtons();
        }
    }

    private void StopRun()
    {
        _cts?.Cancel();
        OperationResult stop = _workcell.Motion.Stop();
        AppendLog(stop.Success ? "已请求停止。" : "停止失败：" + stop.Error);
    }

    private void ResetFault()
    {
        if (_workcell.Motion.State != CellState.Faulted)
        {
            AppendLog("当前没有故障，不需要复位。");
            return;
        }

        OperationResult result = _workcell.Motion.RecoverFromFault(rehome: true);
        AppendLog(result.Success
            ? "故障已复位：已重新回零并建立逆解。"
            : "故障复位失败：" + result.Error);
    }

    private void ClearAlarm()
    {
        _log.Clear();
        _logIndex = _workcell.Logger.Recent.Count;
        AppendLog("报警显示已清除（不改变安全状态）。");
    }

    private void RefreshStatus()
    {
        CellState state = _workcell.Motion.State;
        (_stateBanner.Text, _stateBanner.BackColor) = state switch
        {
            CellState.Disconnected => ("未连接", Color.DimGray),
            CellState.Connecting => ("连接中", Color.DarkOrange),
            CellState.Homing => ("回零中", Color.DarkOrange),
            CellState.Idle => ("就绪", Color.SeaGreen),
            CellState.Running => ("运行中", Color.RoyalBlue),
            CellState.Paused => ("暂停", Color.DarkOrange),
            CellState.Stopping => ("停止中", Color.DarkOrange),
            CellState.Faulted => ("故障", Color.Firebrick),
            CellState.Recovering => ("恢复中", Color.DarkOrange),
            _ => (state.ToString(), Color.DimGray),
        };

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        _position.Text = position.Success
            ? $"位置：X {position.Value![0]:F2}  Y {position.Value[1]:F2}  " +
              $"Z {position.Value[2]:F2}  R {position.Value[3]:F2}"
            : "位置：--";

        SafetyStatus safety = _workcell.Safety.Evaluate();
        _safety.Text = "安全：" + safety.Level +
                       (safety.CanMotion ? " / 可运动" : " / 禁止运动");
        _safety.ForeColor = safety.CanMotion ? Color.DarkGreen : Color.Firebrick;

        PickPlaceSnapshot snapshot = _workcell.PickPlaceRunner.Snapshot;
        int configuredPlaceCount = Math.Clamp(
            _workcell.ProcessSettings.PlacePointCount, 1, 10);
        if (_placePoints.Count != configuredPlaceCount)
        {
            RefreshPlacePoints();
        }
        _recipe.Text = _workcell.ProcessSettings.RecipeName;
        _speed.Text = snapshot.UpperTargetCount > 0 || snapshot.PlacedCount > 0
            ? $"{snapshot.UpperTargetCount} 个（本轮已放 {snapshot.PlacedCount}）"
            : "—";
        _correction.Text = string.IsNullOrEmpty(snapshot.Phase)
            ? "—"
            : $"{snapshot.Phase} · {snapshot.MeasuredAngle:F1}°→{snapshot.Correction:F1}° " +
              $"· {snapshot.PlaceIndex}/{Math.Max(1, _workcell.ProcessSettings.PlacePointCount)}";

        _count.Text = _completed.ToString();
        _view.Invalidate();
        DrainLogs();
        UpdateButtons();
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
            _log.AppendText(recent[i] + Environment.NewLine);
        }
        _logIndex = recent.Count;
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private void UpdateButtons()
    {
        CellState state = _workcell.Motion.State;
        _startButton.Enabled = !_busy && state == CellState.Idle;
        _stopButton.Enabled = _running || state == CellState.Running;
        _resetButton.Enabled = !_busy && state == CellState.Faulted;
        _clearAlarmButton.Enabled = true;
        _clearCountButton.Enabled = true;
        _resetTrayButton.Enabled = !_running;
        _feedButton.Enabled = true;

        _startButton.BackColor = _startButton.Enabled ? Color.SeaGreen : Color.Gray;
        _stopButton.BackColor = _stopButton.Enabled ? Color.Firebrick : Color.Gray;
        _resetButton.BackColor = _resetButton.Enabled ? Color.DarkOrange : Color.Gray;
    }

    private void AppendLog(string message)
    {
        _log.AppendText($"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private void RefreshPlacePoints()
    {
        _placePoints = _workcell.GetPlacePoints().ToList();
    }

    private void WarnIfLowerCameraPoseOverlaps()
    {
        if (!_workcell.Points.TryGet(
                _workcell.ProcessSettings.LowerCameraPoseName, out RobotPoint? pose) ||
            pose == null)
        {
            return;
        }

        bool atOrigin = Math.Abs(pose.X) < 1.0 && Math.Abs(pose.Y) < 1.0;
        bool overlapsPlace = _placePoints.Any(p =>
            Math.Abs(p.X - pose.X) < 1.0 &&
            Math.Abs(p.Y - pose.Y) < 1.0 &&
            Math.Abs(p.Z - pose.Z) < 1.0);
        if (atOrigin || overlapsPlace)
        {
            AppendLog(
                "警告：下相机拍照位在 (0,0) 或与放料点重叠。" +
                "请到 机器人设置→点位参数 点“下相机默认”，或输入坐标后点该行“保存”。");
        }
    }

    private void LoadWorkspaceBackground()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "载入工作区底图（仅作参考显示）",
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            using var source = new Bitmap(dialog.FileName);
            var copy = new Bitmap(source.Width, source.Height);
            using (Graphics graphics = Graphics.FromImage(copy))
            {
                graphics.DrawImage(source, 0, 0, source.Width, source.Height);
            }
            _view.BackgroundBitmap = copy;
            AppendLog(
                $"工作区底图已载入：{Path.GetFileName(dialog.FileName)}" +
                $"（{copy.Width}×{copy.Height}）。底图仅作参考，不参与 mm 坐标换算。");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "载入底图失败：" + ex.Message, "载入底图",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _workcell.Templates.Changed -= OnTemplateChanged;
            _timer.Stop();
            _timer.Dispose();
            _liveTimer.Stop();
            _liveTimer.Dispose();
            _cameraBox.Image = null;
            _cameraBitmap?.Dispose();
            _cameraBitmap = null;
            _cts?.Cancel();
            _cts?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// “当前任务”面板左侧的模板缩略图。
    /// 显示“模板参数设置”页最近学习的模板；未学习时显示占位提示。
    /// </summary>
    private sealed class TemplateView : Panel
    {
        private const int CaptionHeight = 18;

        private readonly Font _emptyFont = new("Microsoft YaHei UI", 9F, FontStyle.Bold);
        private readonly Font _hintFont = new("Microsoft YaHei UI", 7.5F);
        private readonly Font _captionFont = new("Microsoft YaHei UI", 7.5F);
        private readonly StringFormat _centerFormat = new()
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        private readonly StringFormat _captionFormat = new()
        {
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };

        private TemplateSnapshot? _shown;
        private Bitmap? _bitmap;

        public Func<TemplateSnapshot?>? TemplateProvider { get; set; }

        public TemplateView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(28, 31, 38);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            TemplateSnapshot? snapshot = TemplateProvider?.Invoke();
            if (!ReferenceEquals(snapshot, _shown))
            {
                _bitmap?.Dispose();
                _bitmap = null;
                if (snapshot is { HasValidImage: true })
                {
                    try
                    {
                        _bitmap = GrayBitmapFactory.FromGray(
                            snapshot.GrayImage, snapshot.Width, snapshot.Height);
                    }
                    catch (Exception)
                    {
                        _bitmap = null; // 坏数据按“暂无模板”显示
                    }
                }
                _shown = snapshot;
            }

            if (_bitmap == null || snapshot == null)
            {
                DrawPlaceholder(g);
                return;
            }

            int imageAreaHeight = Math.Max(1, Height - CaptionHeight);
            float availableWidth = Math.Max(1f, Width - 8f);
            float availableHeight = Math.Max(1f, imageAreaHeight - 8f);
            float scale = Math.Min(
                availableWidth / _bitmap.Width,
                availableHeight / _bitmap.Height);
            float drawWidth = Math.Max(1f, _bitmap.Width * scale);
            float drawHeight = Math.Max(1f, _bitmap.Height * scale);
            float left = (Width - drawWidth) / 2f;
            float top = (imageAreaHeight - drawHeight) / 2f;

            System.Drawing.Drawing2D.InterpolationMode previous =
                g.InterpolationMode;
            g.InterpolationMode =
                System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(_bitmap, left, top, drawWidth, drawHeight);
            g.InterpolationMode = previous;

            using (var border = new Pen(Color.FromArgb(110, 118, 132)))
            {
                g.DrawRectangle(border, left, top, drawWidth, drawHeight);
            }

            using (var captionBack = new SolidBrush(Color.FromArgb(44, 48, 58)))
            {
                g.FillRectangle(captionBack, 0, Height - CaptionHeight, Width, CaptionHeight);
            }
            string caption = $"{snapshot.PartType} · {snapshot.Width}×{snapshot.Height}";
            using (var captionBrush = new SolidBrush(Color.Gainsboro))
            {
                g.DrawString(caption, _captionFont, captionBrush,
                    new RectangleF(3, Height - CaptionHeight, Width - 6, CaptionHeight),
                    _captionFormat);
            }
        }

        private void DrawPlaceholder(Graphics g)
        {
            using (var pen = new Pen(Color.FromArgb(80, 86, 98)))
            {
                g.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
            }

            using var textBrush = new SolidBrush(Color.Gainsboro);
            using var hintBrush = new SolidBrush(Color.Gray);
            g.DrawString("暂无模板", _emptyFont, textBrush,
                new RectangleF(0, Height / 2f - 26f, Width, 22f), _centerFormat);
            g.DrawString("模板参数设置\n学习模板后显示", _hintFont, hintBrush,
                new RectangleF(0, Height / 2f - 2f, Width, 36f), _centerFormat);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _bitmap?.Dispose();
                _emptyFont.Dispose();
                _hintFont.Dispose();
                _captionFont.Dispose();
                _centerFormat.Dispose();
                _captionFormat.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>工作区俯视绘制：白板零件 + 放料点 + 下相机拍照位 + 机器人位置。</summary>
    private sealed class WorkspaceView : Panel
    {
        private Bitmap? _background;

        public Func<(double X, double Y)>? PositionProvider { get; set; }
        public Func<IReadOnlyList<RobotPoint>>? PlaceProvider { get; set; }
        public Func<IReadOnlyList<PlatePart>>? PartProvider { get; set; }
        public Func<RobotPoint?>? PhotoPoseProvider { get; set; }

        /// <summary>工作区底图（仅参考显示，不参与 mm 坐标换算）。</summary>
        public Bitmap? BackgroundBitmap
        {
            get => _background;
            set
            {
                if (ReferenceEquals(_background, value))
                {
                    return;
                }
                _background?.Dispose();
                _background = value;
                Invalidate();
            }
        }

        public WorkspaceView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(52, 58, 70);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int width = Width;
            int height = Height;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            float cx = width / 2f;
            float cy = height / 2f;
            float scale = Math.Min(width, height) / 900f;

            using var font = new Font("Consolas", 9F);
            using var infoBrush = new SolidBrush(Color.FromArgb(220, 226, 235));

            if (_background != null)
            {
                // 底图仅作参考显示；叠加坐标仍按机器人 mm，不随图片缩放。
                float imageScale = Math.Min(
                    width / (float)_background.Width,
                    height / (float)_background.Height);
                float imageWidth = _background.Width * imageScale;
                float imageHeight = _background.Height * imageScale;
                float imageLeft = (width - imageWidth) / 2f;
                float imageTop = (height - imageHeight) / 2f;
                g.DrawImage(_background, imageLeft, imageTop, imageWidth, imageHeight);
                g.DrawString("底图仅作参考 · 叠加坐标仍按机器人 mm",
                    font, infoBrush, 10, 10);
            }
            else
            {
                using (var gridPen = new Pen(Color.FromArgb(72, 80, 94)))
                {
                    for (int mm = -400; mm <= 400; mm += 50)
                    {
                        float x = cx + mm * scale;
                        float y = cy - mm * scale;
                        g.DrawLine(gridPen, x, 0, x, height);
                        g.DrawLine(gridPen, 0, y, width, y);
                    }
                }

                using (var axisPen = new Pen(Color.FromArgb(110, 120, 138)))
                {
                    g.DrawLine(axisPen, cx, 0, cx, height);
                    g.DrawLine(axisPen, 0, cy, width, cy);
                }

                using (var workspacePen = new Pen(Color.SteelBlue, 2))
                {
                    float radius = 350 * scale;
                    g.DrawEllipse(workspacePen, cx - radius, cy - radius,
                        radius * 2, radius * 2);
                }

                // 白色铁板 / 上相机视野（400 × 300 mm）
                float plateLeft = cx - 200 * scale;
                float plateTop = cy - 150 * scale;
                using (var plateBrush = new SolidBrush(Color.FromArgb(38, 235, 235, 235)))
                using (var platePen = new Pen(Color.FromArgb(140, 210, 214, 222), 1.5f))
                {
                    var plateRect = new RectangleF(
                        plateLeft, plateTop, 400 * scale, 300 * scale);
                    g.FillRectangle(plateBrush, plateRect);
                    g.DrawRectangle(platePen, plateRect.X, plateRect.Y,
                        plateRect.Width, plateRect.Height);
                    g.DrawString("白色铁板 / 上相机视野", font, infoBrush,
                        plateLeft + 6, plateTop + 4);
                }
            }

            // 白板零件
            IReadOnlyList<PlatePart> parts = PartProvider?.Invoke()
                                             ?? Array.Empty<PlatePart>();
            using (var partBrush = new SolidBrush(Color.White))
            using (var partPen = new Pen(Color.Orange, 1.5f))
            using (var lowPen = new Pen(Color.Gray, 1.5f))
            {
                foreach (PlatePart part in parts)
                {
                    float x = cx + (float)part.X * scale;
                    float y = cy - (float)part.Y * scale;
                    bool low = part.Confidence < 0.70;
                    g.FillEllipse(partBrush, x - 5, y - 5, 10, 10);
                    g.DrawEllipse(low ? lowPen : partPen, x - 5, y - 5, 10, 10);

                    double radians = part.AngleDeg * Math.PI / 180.0;
                    float dx = (float)Math.Cos(radians) * 11;
                    float dy = -(float)Math.Sin(radians) * 11;
                    g.DrawLine(low ? lowPen : partPen, x, y, x + dx, y + dy);
                }
            }

            // 放料点
            IReadOnlyList<RobotPoint> places = PlaceProvider?.Invoke()
                                               ?? Array.Empty<RobotPoint>();
            using (var placeBrush = new SolidBrush(Color.RoyalBlue))
            using (var placePen = new Pen(Color.DeepSkyBlue, 1.2f))
            {
                for (int i = 0; i < places.Count; ++i)
                {
                    RobotPoint point = places[i];
                    float x = cx + (float)point.X * scale;
                    float y = cy - (float)point.Y * scale;
                    g.FillEllipse(placeBrush, x - 4, y - 4, 8, 8);
                    g.DrawEllipse(placePen, x - 6, y - 6, 12, 12);
                    g.DrawString((i + 1).ToString(), font, infoBrush, x + 7, y - 7);
                }
            }

            // 下相机拍照位
            RobotPoint? photo = PhotoPoseProvider?.Invoke();
            if (photo != null)
            {
                float x = cx + (float)photo.X * scale;
                float y = cy - (float)photo.Y * scale;
                using var photoPen = new Pen(Color.Cyan, 2f);
                g.DrawRectangle(photoPen, x - 7, y - 7, 14, 14);
                g.DrawString("下相机", font, Brushes.Cyan, x + 10, y - 6);
            }

            // 机器人
            (double px, double py) = PositionProvider?.Invoke() ?? (0, 0);
            float robotX = cx + (float)px * scale;
            float robotY = cy - (float)py * scale;
            using (var robotPen = new Pen(Color.Crimson, 2.5f))
            using (var robotBrush = new SolidBrush(Color.Crimson))
            {
                g.FillEllipse(robotBrush, robotX - 6, robotY - 6, 12, 12);
                g.DrawLine(robotPen, robotX - 14, robotY, robotX + 14, robotY);
                g.DrawLine(robotPen, robotX, robotY - 14, robotX, robotY + 14);
            }

            string legend = _background == null
                ? "每格 50mm · 白点=白板零件 · 蓝点=放料点 · 青框=下相机 · 红十字=机器人"
                : "白点=白板零件 · 蓝点=放料点 · 青框=下相机 · 红十字=机器人";
            g.DrawString(legend, font, infoBrush,
                10, _background == null ? 10 : height - 20);
            g.DrawString($"X={px:F1}  Y={py:F1}",
                font, Brushes.Orange, robotX + 10, robotY + 8);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _background?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
