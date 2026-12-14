using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.StateMachine;
using SpiderRobot.Vision.Mvs;

namespace SpiderRobot.Ui;

/// <summary>
/// 下相机（纠偏）测试页：
///   图片文件 / MVS 下相机 → 预览 → 框 ROI → 学模板 → 测角 → 虚拟旋转验证 → 试转 R。
/// 没有下相机时用图片文件验证测角/纠偏；下相机到货后选 MVS、按 SN 连接即可。
/// </summary>
public sealed class LowerCameraPage : UserControl
{
    private readonly OfflineWorkcell _workcell;
    private readonly LowerCameraView _view = new();

    private readonly ComboBox _sourceCombo = new();
    private readonly ComboBox _deviceCombo = new();
    private readonly Button _refreshDevices = MakeButton("刷新", 56);
    private readonly Button _loadImageButton = MakeButton("载入图片…", 100);
    private readonly Button _connectButton = MakeButton("连接下相机", 100);
    private readonly Button _disconnectButton = MakeButton("断开", 60);
    private readonly CheckBox _livePreview = new() { Text = "实时预览", AutoSize = true };
    private readonly NumericUpDown _exposureUs = Num(9000, 100, 1_000_000, 0);
    private readonly NumericUpDown _gainDb = Num(0, 0, 30, 1);
    private readonly Button _applyExposure = MakeButton("应用曝光/增益", 110);

    private readonly NumericUpDown _referenceAngle = Num(0, -180, 180, 1);
    private readonly Button _learnTemplateButton = MakeButton("学习模板（ROI）", 120);
    private readonly Button _clearTemplateButton = MakeButton("清除下相机模板", 110);
    private readonly Label _templateLabel = new()
    {
        Text = "模板：未学习",
        AutoSize = true,
        ForeColor = Color.DimGray,
    };

    private readonly NumericUpDown _angleMin = Num(-180, -360, 360, 1);
    private readonly NumericUpDown _angleMax = Num(180, -360, 360, 1);
    private readonly NumericUpDown _angleStep = Num(1, 0.1m, 90, 1);
    private readonly NumericUpDown _scaleMin = Num(0.95m, 0.1m, 5, 2);
    private readonly NumericUpDown _scaleMax = Num(1.05m, 0.1m, 5, 2);
    private readonly NumericUpDown _scaleStep = Num(0.05m, 0.01m, 1, 2);
    private readonly NumericUpDown _scoreThreshold = Num(0.80m, 0.05m, 1, 2);

    private readonly NumericUpDown _virtualAngle = Num(10, -180, 180, 1);
    private readonly Button _applyVirtual = MakeButton("应用旋转", 84);
    private readonly Button _resetVirtual = MakeButton("复位", 56);
    private readonly Button _measureButton = MakeButton("测角", 92);

    private readonly Label _measuredLabel = MakeResultLabel("测量角：--");
    private readonly Label _rawDeltaLabel = MakeResultLabel("Δraw：--");
    private readonly Label _correctionLabel = MakeResultLabel("纠偏：--");
    private readonly Label _confidenceLabel = MakeResultLabel("置信度：--");

    private readonly Button _rotateRButton = MakeButton("按纠偏试转 R", 120);
    private readonly CheckBox _useForWorkflow = new()
    {
        Text = "用于自动流程（PickPlaceRunner）",
        AutoSize = true,
    };

    private readonly Label _status = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Color.FromArgb(20, 70, 150),
        BackColor = Color.FromArgb(245, 246, 249),
        BorderStyle = BorderStyle.FixedSingle,
        Padding = new Padding(4),
        Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
    };

    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 300 };

    private List<MvsDeviceInfo> _devices = new();
    private MvsVisionSystem? _mvs;
    private MvsLowerCameraFrameSource? _mvsSource;
    private ImageFileLowerCameraFrameSource? _fileSource;
    private ILowerCameraFrameSource? _activeSource;
    private TemplateAngleInspector? _workflowInspector;

    private VisionFrame? _lastFrame;
    private Bitmap? _frameBitmap;
    private InspectionResult? _lastInspection;
    private long _frameId;
    private bool _previewBusy;
    private bool _closing;

    public LowerCameraPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        LoadSettingsIntoUi();

        _sourceCombo.Items.AddRange(new object[]
        {
            "图片文件（离线）",
            "MVS 下相机（海康）",
        });
        _sourceCombo.SelectedIndex = 0;
        _sourceCombo.SelectedIndexChanged += (_, _) => OnSourceChanged();

        _previewTimer.Tick += PreviewTimer_Tick;
        _livePreview.CheckedChanged += (_, _) =>
        {
            if (_livePreview.Checked)
            {
                _previewTimer.Start();
            }
            else
            {
                _previewTimer.Stop();
            }
        };

        _workcell.WorkflowStarting += StopPreview;
        VisibleChanged += (_, _) =>
        {
            if (!Visible)
            {
                StopPreview();
            }
        };

        UpdateSourceUi();
        SetStatus(
            "图片文件模式：先载入一张下相机视角照片，框 ROI → 学习模板 → 测角。");
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(6),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

        var viewGroup = new GroupBox
        {
            Text = "下相机画面 / 框选 ROI（拖动画框）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        _view.Dock = DockStyle.Fill;
        _view.RoiSelected += roi =>
        {
            _view.TemplateRoi = null;
            _view.MatchPixelX = null;
            _view.MatchPixelY = null;
            SetStatus($"ROI 已选：{roi.Width}×{roi.Height} px。点“学习模板”。");
        };
        viewGroup.Controls.Add(_view);
        root.Controls.Add(viewGroup, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            AutoScroll = true,
            Padding = new Padding(6, 0, 0, 0),
        };
        for (int i = 0; i < 4; ++i)
        {
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        right.Controls.Add(BuildSourceGroup(), 0, 0);
        right.Controls.Add(BuildTemplateGroup(), 0, 1);
        right.Controls.Add(BuildMeasureGroup(), 0, 2);
        right.Controls.Add(BuildWorkflowGroup(), 0, 3);
        root.Controls.Add(right, 1, 0);

        root.Controls.Add(_status, 0, 1);
        root.SetColumnSpan(_status, 2);
        Controls.Add(root);
    }

    private GroupBox BuildSourceGroup()
    {
        var group = new GroupBox
        {
            Text = "1. 下相机源",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6),
        };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
        };

        _sourceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _sourceCombo.Width = 260;
        panel.Controls.Add(Row(new Label
        {
            Text = "源：",
            AutoSize = true,
            Margin = new Padding(0, 7, 4, 0),
        }, _sourceCombo, _loadImageButton));

        _deviceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _deviceCombo.Width = 220;
        panel.Controls.Add(Row(new Label
        {
            Text = "设备：",
            AutoSize = true,
            Margin = new Padding(0, 7, 4, 0),
        }, _deviceCombo, _refreshDevices));

        _connectButton.Click += (_, _) => ConnectMvs();
        _disconnectButton.Click += (_, _) => DisconnectMvs();
        _loadImageButton.Click += (_, _) => LoadImage();
        panel.Controls.Add(Row(_connectButton, _disconnectButton, _livePreview));

        _applyExposure.Click += (_, _) => ApplyExposure();
        _exposureUs.Width = 74;
        _gainDb.Width = 52;
        panel.Controls.Add(Row(
            new Label
            {
                Text = "曝光",
                AutoSize = true,
                Margin = new Padding(0, 7, 2, 0),
            },
            _exposureUs,
            new Label
            {
                Text = "增益",
                AutoSize = true,
                Margin = new Padding(4, 7, 2, 0),
            },
            _gainDb,
            _applyExposure));

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildTemplateGroup()
    {
        var group = new GroupBox
        {
            Text = "2. 下相机模板 / 匹配参数",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6),
        };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
        };

        _referenceAngle.Width = 66;
        _learnTemplateButton.Click += (_, _) => LearnTemplate();
        _clearTemplateButton.Click += (_, _) => ClearTemplate();
        panel.Controls.Add(Row(new Label
        {
            Text = "参考角(°)",
            AutoSize = true,
            Margin = new Padding(0, 7, 2, 0),
        }, _referenceAngle, _learnTemplateButton, _clearTemplateButton));
        panel.Controls.Add(_templateLabel);

        var paramsRow1 = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
        };
        paramsRow1.Controls.Add(LabelText("角度"));
        _angleMin.Width = 60;
        _angleMax.Width = 60;
        _angleStep.Width = 56;
        paramsRow1.Controls.Add(_angleMin);
        paramsRow1.Controls.Add(LabelText("~"));
        paramsRow1.Controls.Add(_angleMax);
        paramsRow1.Controls.Add(LabelText("步"));
        paramsRow1.Controls.Add(_angleStep);
        panel.Controls.Add(paramsRow1);

        var paramsRow2 = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
        };
        paramsRow2.Controls.Add(LabelText("缩放"));
        _scaleMin.Width = 60;
        _scaleMax.Width = 60;
        _scaleStep.Width = 56;
        paramsRow2.Controls.Add(_scaleMin);
        paramsRow2.Controls.Add(LabelText("~"));
        paramsRow2.Controls.Add(_scaleMax);
        paramsRow2.Controls.Add(LabelText("步"));
        paramsRow2.Controls.Add(_scaleStep);
        paramsRow2.Controls.Add(LabelText("分数≥"));
        _scoreThreshold.Width = 60;
        paramsRow2.Controls.Add(_scoreThreshold);
        panel.Controls.Add(paramsRow2);

        panel.Controls.Add(new Label
        {
            Text = "参考角一般先设 0：学模板时的姿态就是参考姿态。",
            AutoSize = true,
            ForeColor = Color.Gray,
        });

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildMeasureGroup()
    {
        var group = new GroupBox
        {
            Text = "3. 测角 / 虚拟旋转 / 试转 R",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6),
        };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
        };

        _applyVirtual.Click += (_, _) => ApplyVirtualAngle();
        _resetVirtual.Click += (_, _) => ResetVirtualAngle();
        _virtualAngle.Width = 66;
        panel.Controls.Add(Row(new Label
        {
            Text = "虚拟旋转(°)",
            AutoSize = true,
            Margin = new Padding(0, 7, 2, 0),
        }, _virtualAngle, _applyVirtual, _resetVirtual));

        _measureButton.Click += async (_, _) => await MeasureAsync();
        _rotateRButton.Click += (_, _) => RotateR();
        panel.Controls.Add(Row(_measureButton, _rotateRButton));

        panel.Controls.Add(_measuredLabel);
        panel.Controls.Add(_rawDeltaLabel);
        panel.Controls.Add(_correctionLabel);
        panel.Controls.Add(_confidenceLabel);

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildWorkflowGroup()
    {
        var group = new GroupBox
        {
            Text = "4. 接入自动流程",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6),
        };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
        };

        _useForWorkflow.CheckedChanged += (_, _) => OnUseForWorkflowChanged();
        panel.Controls.Add(_useForWorkflow);
        panel.Controls.Add(new Label
        {
            Text = "勾选后，PickPlaceRunner 的“下相机测角”使用当前源。\r\n" +
                   "没有下相机时可用图片文件跑 Mock 流程验证。",
            AutoSize = true,
            ForeColor = Color.Gray,
        });

        group.Controls.Add(panel);
        return group;
    }

    private void LoadSettingsIntoUi()
    {
        LowerCameraSettings s = _workcell.ProcessSettings.LowerCamera;
        _referenceAngle.Value = ClampDecimal(_referenceAngle, s.ReferenceAngleDeg);
        _angleMin.Value = ClampDecimal(_angleMin, s.AngleMinDeg);
        _angleMax.Value = ClampDecimal(_angleMax, s.AngleMaxDeg);
        _angleStep.Value = ClampDecimal(_angleStep, s.AngleStepDeg);
        _scaleMin.Value = ClampDecimal(_scaleMin, s.ScaleMin);
        _scaleMax.Value = ClampDecimal(_scaleMax, s.ScaleMax);
        _scaleStep.Value = ClampDecimal(_scaleStep, s.ScaleStep);
        _scoreThreshold.Value = ClampDecimal(_scoreThreshold, s.ScoreThreshold);
    }

    private void ApplySettingsFromUi()
    {
        LowerCameraSettings s = _workcell.ProcessSettings.LowerCamera;
        s.ReferenceAngleDeg = (double)_referenceAngle.Value;
        s.AngleMinDeg = (double)_angleMin.Value;
        s.AngleMaxDeg = (double)_angleMax.Value;
        s.AngleStepDeg = (double)_angleStep.Value;
        s.ScaleMin = (double)_scaleMin.Value;
        s.ScaleMax = (double)_scaleMax.Value;
        s.ScaleStep = (double)_scaleStep.Value;
        s.ScoreThreshold = (double)_scoreThreshold.Value;
        if (s.AngleMaxDeg < s.AngleMinDeg)
        {
            (s.AngleMinDeg, s.AngleMaxDeg) = (s.AngleMaxDeg, s.AngleMinDeg);
        }
        if (s.ScaleMax < s.ScaleMin)
        {
            (s.ScaleMin, s.ScaleMax) = (s.ScaleMax, s.ScaleMin);
        }
        _workcell.ProcessStore.Save();
    }

    private void OnSourceChanged()
    {
        StopPreview();
        if (_useForWorkflow.Checked)
        {
            _useForWorkflow.Checked = false; // 触发 ResetLowerCameraInspector
        }

        if (_sourceCombo.SelectedIndex == 0)
        {
            _activeSource = _fileSource;
        }
        else
        {
            _activeSource = _mvsSource;
            RefreshDevices();
        }

        UpdateSourceUi();
        SetStatus(_sourceCombo.SelectedIndex == 0
            ? "图片文件模式：载入一张下相机视角照片。"
            : "MVS 下相机模式：选设备 → 连接下相机。");
    }

    private void UpdateSourceUi()
    {
        bool fileMode = _sourceCombo.SelectedIndex == 0;
        bool mvsConnected = _mvs?.IsConnected == true;

        _loadImageButton.Enabled = fileMode;
        _deviceCombo.Enabled = !fileMode && !mvsConnected;
        _refreshDevices.Enabled = !fileMode && !mvsConnected;
        _connectButton.Enabled = !fileMode && !mvsConnected;
        _disconnectButton.Enabled = !fileMode && _mvs != null;
        _livePreview.Enabled = !fileMode && mvsConnected;
        _exposureUs.Enabled = true;
        _gainDb.Enabled = true;
        _applyExposure.Enabled = mvsConnected;
        _virtualAngle.Enabled = fileMode;
        _applyVirtual.Enabled = fileMode && _fileSource?.IsConnected == true;
        _resetVirtual.Enabled = fileMode && _fileSource?.IsConnected == true;
        _measureButton.Enabled = _activeSource?.IsConnected == true;
        _learnTemplateButton.Enabled = _activeSource?.IsConnected == true;
        _rotateRButton.Enabled = _lastInspection != null;

        if (!_livePreview.Enabled && _livePreview.Checked)
        {
            _livePreview.Checked = false;
        }
    }

    private void LoadImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "载入下相机图片",
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|" +
                     "*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _fileSource ??= new ImageFileLowerCameraFrameSource();
        OperationResult loaded = _fileSource.Load(dialog.FileName);
        if (!loaded.Success)
        {
            SetStatus("载入图片失败：" + loaded.Error);
            return;
        }

        _activeSource = _fileSource;
        _view.Roi = null;
        _view.TemplateRoi = null;
        _view.MatchPixelX = null;
        _view.MatchPixelY = null;
        _virtualAngle.Value = 0;
        _ = LoadSourceFrameAsync(
            $"图片已载入：{Path.GetFileName(dialog.FileName)}，" +
            $"({_fileSource.Width}×{_fileSource.Height})。框 ROI → 学习模板。");
    }

    private async Task LoadSourceFrameAsync(string status)
    {
        if (_activeSource == null || !_activeSource.IsConnected)
        {
            SetStatus(status);
            return;
        }

        OperationResult<VisionFrame> frame = await _activeSource.GrabAsync(
            ++_frameId, TimeSpan.FromSeconds(2));
        if (frame.Success)
        {
            SetFrame(frame.Value!);
        }
        UpdateSourceUi();
        SetStatus(status);
    }

    private void RefreshDevices()
    {
        OperationResult<List<MvsDeviceInfo>> found =
            MvsVisionSystem.EnumerateDevices();
        _devices = found.Success
            ? found.Value ?? new List<MvsDeviceInfo>()
            : new List<MvsDeviceInfo>();

        _deviceCombo.Items.Clear();
        foreach (MvsDeviceInfo device in _devices)
        {
            _deviceCombo.Items.Add(
                $"{device.Name}  [{device.Kind}]  SN:{device.Serial}");
        }
        if (_deviceCombo.Items.Count > 0)
        {
            _deviceCombo.SelectedIndex = 0;
        }

        if (!found.Success)
        {
            SetStatus("枚举下相机失败：" + found.Error);
        }
        else if (_devices.Count == 0)
        {
            SetStatus("未枚举到 MVS 相机；没有下相机时请用图片文件模式。");
        }
    }

    private void ConnectMvs()
    {
        if (!EnsureIdleForCameraChange("连接下相机"))
        {
            return;
        }

        StopPreview();
        DisconnectMvsInternal();

        MvsDeviceInfo? device = SelectedDevice();
        var options = new MvsCameraOptions
        {
            SoftwareTrigger = true,
            ExposureTimeUs = (float)_exposureUs.Value,
            Gain = (float)_gainDb.Value,
            TimeoutMs = 3000,
            DeviceIndex = device?.Index ?? 0,
            SerialNumber = string.IsNullOrWhiteSpace(device?.Serial)
                ? null
                : device!.Serial,
        };

        var mvs = new MvsVisionSystem(options);
        OperationResult connected = mvs.Connect();
        if (!connected.Success)
        {
            mvs.Dispose();
            SetStatus("下相机连接失败：" + connected.Error);
            MessageBox.Show(this, connected.Error, "MVS 下相机连接失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            UpdateSourceUi();
            return;
        }

        _mvs = mvs;
        _mvsSource = new MvsLowerCameraFrameSource(mvs);
        _activeSource = _mvsSource;
        _livePreview.Checked = true;
        UpdateSourceUi();
        SetStatus("下相机已连接：" + mvs.Name + "，实时预览已开启。");
    }

    private void DisconnectMvs()
    {
        if (!EnsureIdleForCameraChange("断开下相机"))
        {
            return;
        }

        StopPreview();
        if (_useForWorkflow.Checked)
        {
            _useForWorkflow.Checked = false;
        }
        DisconnectMvsInternal();
        if (_sourceCombo.SelectedIndex == 1)
        {
            _activeSource = null;
        }
        UpdateSourceUi();
        SetStatus("下相机已断开。");
    }

    private void DisconnectMvsInternal()
    {
        _mvsSource = null;
        _mvs?.Dispose();
        _mvs = null;
    }

    private void ApplyExposure()
    {
        if (_mvs == null || !_mvs.IsConnected)
        {
            SetStatus("请先连接下相机。");
            return;
        }
        OperationResult exposure =
            _mvs.SetExposureTimeUs((float)_exposureUs.Value);
        OperationResult gain = _mvs.SetGain((float)_gainDb.Value);
        SetStatus(
            (exposure.Success ? "曝光已应用" : "曝光失败：" + exposure.Error) +
            "；" +
            (gain.Success ? "增益已应用" : "增益失败：" + gain.Error));
    }

    private async void PreviewTimer_Tick(object? sender, EventArgs e)
    {
        if (_closing || _previewBusy || _mvs == null || !_mvs.IsConnected)
        {
            return;
        }

        _previewBusy = true;
        try
        {
            OperationResult<VisionFrame> result = await _mvs.TriggerAndGrabAsync(
                ++_frameId, TimeSpan.FromSeconds(2));
            if (_closing || IsDisposed || !Visible)
            {
                return;
            }
            if (result.Success)
            {
                SetFrame(result.Value!);
            }
        }
        finally
        {
            _previewBusy = false;
        }
    }

    private void StopPreview()
    {
        _previewTimer.Stop();
        if (_livePreview.Checked)
        {
            _livePreview.Checked = false;
        }
    }

    private void LearnTemplate()
    {
        if (_lastFrame?.GrayImage == null || _lastFrame.ImageWidth <= 0 ||
            _lastFrame.ImageHeight <= 0)
        {
            SetStatus("还没有画面：请先载入图片或连接下相机。");
            return;
        }
        if (_view.Roi is not Rectangle roi)
        {
            SetStatus("请先在画面上拖一个 ROI。");
            return;
        }

        Rectangle clipped = Rectangle.Intersect(
            roi, new Rectangle(0, 0, _lastFrame.ImageWidth, _lastFrame.ImageHeight));
        if (clipped.Width < 8 || clipped.Height < 8)
        {
            SetStatus("ROI 太小，请重新框选。");
            return;
        }

        var gray = new byte[clipped.Width * clipped.Height];
        for (int row = 0; row < clipped.Height; ++row)
        {
            Buffer.BlockCopy(
                _lastFrame.GrayImage,
                (clipped.Y + row) * _lastFrame.ImageWidth + clipped.X,
                gray,
                row * clipped.Width,
                clipped.Width);
        }

        _workcell.LowerTemplates.Set(new TemplateSnapshot
        {
            PartType = "下相机模板",
            Source = _activeSource?.Name ?? "图片文件",
            Width = clipped.Width,
            Height = clipped.Height,
            GrayImage = gray,
        });

        _view.TemplateRoi = clipped;
        _view.MatchPixelX = null;
        _view.MatchPixelY = null;
        _referenceAngle.Value = 0;
        ApplySettingsFromUi();
        _templateLabel.Text =
            $"模板：已学习 {clipped.Width}×{clipped.Height} px，" +
            $"来源 {(_activeSource?.Name ?? "图片文件")}";
        SetStatus(
            "下相机模板已学习，参考角已重置为 0。点“测角”或先虚拟旋转验证。");
        UpdateSourceUi();
    }

    private void ClearTemplate()
    {
        _workcell.LowerTemplates.Clear();
        _view.TemplateRoi = null;
        _view.MatchPixelX = null;
        _view.MatchPixelY = null;
        _templateLabel.Text = "模板：未学习";
        _lastInspection = null;
        if (_useForWorkflow.Checked)
        {
            _useForWorkflow.Checked = false;
        }
        SetStatus("下相机模板已清除。");
        UpdateSourceUi();
    }

    private async Task MeasureAsync()
    {
        if (_activeSource == null || !_activeSource.IsConnected)
        {
            SetStatus("下相机源未连接/未载入图片。");
            return;
        }
        if (_workcell.Motion.State is CellState.Running or CellState.Paused
            or CellState.Stopping)
        {
            SetStatus("流程运行中不能做下相机测角。请先停止流程。");
            return;
        }

        TemplateSnapshot? template = _workcell.LowerTemplates.Current;
        if (template == null || !template.HasValidImage)
        {
            SetStatus("请先框 ROI 并学习下相机模板。");
            return;
        }

        StopPreview();
        ApplySettingsFromUi();

        OperationResult<VisionFrame> grabbed = await _activeSource.GrabAsync(
            ++_frameId, TimeSpan.FromSeconds(3));
        if (!grabbed.Success)
        {
            SetStatus("下相机取图失败：" + grabbed.Error);
            return;
        }

        SetFrame(grabbed.Value!);
        OperationResult<(DetectedPart Part, InspectionResult Result)> measured =
            LowerCameraTemplateMatcher.Measure(
                grabbed.Value!, template, _workcell.ProcessSettings.LowerCamera);
        if (!measured.Success)
        {
            _lastInspection = null;
            _measuredLabel.Text = "测量角：--";
            _rawDeltaLabel.Text = "Δraw：--";
            _correctionLabel.Text = "纠偏：--";
            _confidenceLabel.Text = "置信度：--";
            SetStatus("下相机测角失败：" + measured.Error);
            UpdateSourceUi();
            return;
        }

        DetectedPart part = measured.Value.Part;
        InspectionResult result = measured.Value.Result;
        _lastInspection = result;

        _measuredLabel.Text = $"测量角：{result.MeasuredAngleDeg:F2}°";
        _rawDeltaLabel.Text = $"Δraw：{result.RawDeltaDeg:F2}°";
        _correctionLabel.Text = result.CorrectionSkipped
            ? "纠偏：按配置跳过"
            : $"纠偏：{result.CorrectionDeg:F2}°" +
              (result.OutOfTolerance ? "（超差）" : "");
        _confidenceLabel.Text = $"置信度：{result.Confidence:F3}";

        _view.MatchPixelX = (float)part.PixelX;
        _view.MatchPixelY = (float)part.PixelY;
        _view.MatchRadius = Math.Max(
            12f, Math.Min(template.Width, template.Height) * 0.5f);
        _view.Invalidate();
        UpdateSourceUi();

        string virtualText = _sourceCombo.SelectedIndex == 0 &&
                             _fileSource != null &&
                             Math.Abs(_fileSource.VirtualAngleDeg) > 1e-6
            ? $"，虚拟旋转 {_fileSource.VirtualAngleDeg:+0.0;-0.0}°"
            : "";
        SetStatus(
            $"测角完成：{result.MeasuredAngleDeg:F2}°{virtualText}，" +
            (result.CorrectionSkipped
                ? "按配置跳过纠偏。"
                : $"纠偏 {result.CorrectionDeg:F2}°。"));
    }

    private async void ApplyVirtualAngle()
    {
        if (_sourceCombo.SelectedIndex != 0 || _fileSource == null ||
            !_fileSource.IsConnected)
        {
            SetStatus("虚拟旋转只在图片文件模式使用。");
            return;
        }

        OperationResult rotated =
            _fileSource.SetVirtualAngle((double)_virtualAngle.Value);
        if (!rotated.Success)
        {
            SetStatus("虚拟旋转失败：" + rotated.Error);
            return;
        }

        _view.Roi = null;
        _view.TemplateRoi = null;
        _view.MatchPixelX = null;
        _view.MatchPixelY = null;
        _lastInspection = null;
        await LoadSourceFrameAsync(
            $"已虚拟旋转 {_virtualAngle.Value:+0.0;-0.0}°。点“测角”看测量角/纠偏。" +
            "（模板保持，不需要重新学习）");
        UpdateSourceUi();
    }

    private async void ResetVirtualAngle()
    {
        if (_sourceCombo.SelectedIndex != 0 || _fileSource == null)
        {
            return;
        }
        _fileSource.SetVirtualAngle(0);
        _view.Roi = null;
        _view.TemplateRoi = null;
        _view.MatchPixelX = null;
        _view.MatchPixelY = null;
        _lastInspection = null;
        await LoadSourceFrameAsync("虚拟旋转已复位到 0°。");
        UpdateSourceUi();
    }

    private void RotateR()
    {
        if (_lastInspection == null)
        {
            SetStatus("请先测角。");
            return;
        }
        if (_lastInspection.CorrectionSkipped ||
            Math.Abs(_lastInspection.CorrectionDeg) < 1e-6)
        {
            SetStatus("当前没有需要执行的纠偏量。");
            return;
        }
        if (_workcell.Motion.State != CellState.Idle)
        {
            SetStatus("请先到运动监控及调试连接并回零，确保状态为 Idle。");
            return;
        }

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (!position.Success)
        {
            SetStatus("读取当前位置失败：" + position.Error);
            return;
        }

        double[] p = position.Value!;
        double r = p[3] + _lastInspection.CorrectionDeg;
        if (r > 360.0 || r < -360.0)
        {
            SetStatus($"纠偏后 R={r:F2}° 超出 ±360°，请检查方向/参考角。");
            return;
        }

        var point = new RobotPoint
        {
            Name = "LowerCameraCorrect",
            X = p[0],
            Y = p[1],
            Z = p[2],
            R = r,
            Speed = 200,
            Accel = 2000,
            SafeZ = p[2],
        };
        OperationResult moved = _workcell.Motion.MoveTo(point);
        SetStatus(moved.Success
            ? $"已按纠偏试转 R：{p[3]:F2}° → {r:F2}°。再测一次看是否归零。"
            : "试转 R 失败：" + moved.Error);
    }

    private void OnUseForWorkflowChanged()
    {
        if (_useForWorkflow.Checked)
        {
            if (_workcell.Motion.State is CellState.Running or CellState.Paused
                or CellState.Stopping)
            {
                _useForWorkflow.Checked = false;
                SetStatus("流程运行中不能切换下相机。请先停止流程。");
                return;
            }
            if (_activeSource == null || !_activeSource.IsConnected)
            {
                _useForWorkflow.Checked = false;
                SetStatus("下相机源未连接/未载入图片。");
                return;
            }
            TemplateSnapshot? template = _workcell.LowerTemplates.Current;
            if (template == null || !template.HasValidImage)
            {
                _useForWorkflow.Checked = false;
                SetStatus("请先学习下相机模板。");
                return;
            }

            ApplySettingsFromUi();
            _workflowInspector =
                new TemplateAngleInspector(_activeSource, _workcell.LowerTemplates);
            _workcell.SetLowerCameraInspector(_workflowInspector);
            SetStatus(
                $"自动流程下相机已切换为：{_activeSource.Name}。");
        }
        else
        {
            _workflowInspector = null;
            _workcell.ResetLowerCameraInspector();
            SetStatus("自动流程下相机已回到 Mock。");
        }
    }

    private bool EnsureIdleForCameraChange(string action)
    {
        CellState state = _workcell.Motion.State;
        if (state is CellState.Running or CellState.Paused or CellState.Stopping)
        {
            MessageBox.Show(this,
                $"当前状态 {state}，不能在流程运行中{action}。请先停止流程。",
                "下相机", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        return true;
    }

    private MvsDeviceInfo? SelectedDevice()
    {
        int index = _deviceCombo.SelectedIndex;
        return index >= 0 && index < _devices.Count
            ? _devices[index]
            : null;
    }

    private void SetFrame(VisionFrame frame)
    {
        _lastFrame = frame;
        _frameBitmap?.Dispose();
        _frameBitmap = null;
        if (frame.GrayImage != null &&
            frame.ImageWidth > 0 &&
            frame.ImageHeight > 0)
        {
            _frameBitmap = GrayBitmapFactory.FromGray(
                frame.GrayImage, frame.ImageWidth, frame.ImageHeight);
        }
        _view.FrameBitmap = _frameBitmap;
        _view.Invalidate();
    }

    private void SetStatus(string message) => _status.Text = message;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing = true;
            _workcell.WorkflowStarting -= StopPreview;
            _previewTimer.Stop();
            _previewTimer.Dispose();
            if (_workflowInspector != null)
            {
                _workflowInspector = null;
                _workcell.ResetLowerCameraInspector();
            }
            DisconnectMvsInternal();
            _view.FrameBitmap = null;
            _frameBitmap?.Dispose();
            _frameBitmap = null;
        }
        base.Dispose(disposing);
    }

    // ---------- 小工具 ----------

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 2),
        };
        row.Controls.AddRange(controls);
        return row;
    }

    private static Label LabelText(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(6, 7, 2, 0),
    };

    private static Label MakeResultLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Color.FromArgb(40, 40, 40),
        Margin = new Padding(0, 3, 0, 0),
    };

    private static Button MakeButton(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 28,
        Margin = new Padding(2, 2, 2, 2),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(70, 76, 88),
        ForeColor = Color.White,
    };

    private static NumericUpDown Num(
        decimal value, decimal min, decimal max, int decimals) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = Math.Clamp(value, min, max),
        DecimalPlaces = decimals,
        Increment = decimals > 0 ? 0.05m : 1m,
        TextAlign = HorizontalAlignment.Right,
        Width = 70,
        Margin = new Padding(2, 3, 2, 2),
    };

    private static decimal ClampDecimal(NumericUpDown control, double value)
        => Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    // ---------- 画面控件 ----------

    private sealed class LowerCameraView : Panel
    {
        private const int PlaceholderWidth = 1000;
        private const int PlaceholderHeight = 700;

        private Rectangle? _roi;
        private Rectangle? _templateRoi;
        private bool _drawingRoi;
        private Point _roiStart;
        private Point _roiCurrent;

        public event Action<Rectangle>? RoiSelected;

        public LowerCameraView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(18, 20, 26);
            Cursor = Cursors.Default;
        }

        public Bitmap? FrameBitmap { get; set; }
        public float? MatchPixelX { get; set; }
        public float? MatchPixelY { get; set; }
        public float MatchRadius { get; set; } = 30f;

        public Rectangle? Roi
        {
            get => _roi;
            set
            {
                _roi = value;
                Invalidate();
            }
        }

        public Rectangle? TemplateRoi
        {
            get => _templateRoi;
            set
            {
                _templateRoi = value;
                Invalidate();
            }
        }

        private int DisplayWidth => FrameBitmap?.Width ?? PlaceholderWidth;
        private int DisplayHeight => FrameBitmap?.Height ?? PlaceholderHeight;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(18, 20, 26));

            (float scale, float offsetX, float offsetY) = GetTransform();
            g.TranslateTransform(offsetX, offsetY);
            g.ScaleTransform(scale, scale);

            if (FrameBitmap != null)
            {
                g.DrawImage(
                    FrameBitmap,
                    new RectangleF(0, 0, DisplayWidth, DisplayHeight));
            }
            else
            {
                using var background = new SolidBrush(Color.FromArgb(30, 33, 40));
                g.FillRectangle(
                    background, 0, 0, DisplayWidth, DisplayHeight);
                using var font = new Font("Microsoft YaHei UI", 16F);
                using var brush = new SolidBrush(Color.Gainsboro);
                using var format = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                };
                g.DrawString(
                    "载入图片或连接 MVS 下相机",
                    font, brush,
                    new RectangleF(0, DisplayHeight / 2f - 20, DisplayWidth, 40),
                    format);
            }

            if (_roi is Rectangle roi)
            {
                using var pen = new Pen(Color.Red, Math.Max(2f, scale * 3))
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dash,
                };
                g.DrawRectangle(pen, roi.X, roi.Y, roi.Width, roi.Height);
            }

            if (_templateRoi is Rectangle template)
            {
                using var pen = new Pen(Color.DodgerBlue, Math.Max(2f, scale * 3))
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dot,
                };
                g.DrawRectangle(pen, template.X, template.Y,
                    template.Width, template.Height);
            }

            if (_drawingRoi)
            {
                Rectangle preview = NormalizeRect(_roiStart, _roiCurrent);
                using var pen = new Pen(Color.Orange, Math.Max(2f, scale * 2))
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dash,
                };
                g.DrawRectangle(pen, preview.X, preview.Y,
                    preview.Width, preview.Height);
            }

            if (MatchPixelX.HasValue && MatchPixelY.HasValue)
            {
                float x = MatchPixelX.Value;
                float y = MatchPixelY.Value;
                using var pen = new Pen(Color.LimeGreen, Math.Max(3f, scale * 4));
                g.DrawEllipse(pen, x - MatchRadius, y - MatchRadius,
                    MatchRadius * 2, MatchRadius * 2);
                g.DrawLine(pen, x - MatchRadius - 8, y, x + MatchRadius + 8, y);
                g.DrawLine(pen, x, y - MatchRadius - 8, x, y + MatchRadius + 8);
            }

            g.ResetTransform();
            using var titleFont = new Font("Microsoft YaHei UI", 9F);
            g.DrawString(
                $"下相机画面 {DisplayWidth}×{DisplayHeight}",
                titleFont, Brushes.Gainsboro, 10, 10);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            if (!TryImagePoint(e.Location, out Point image))
            {
                return;
            }

            _drawingRoi = true;
            _roiStart = image;
            _roiCurrent = image;
            Cursor = Cursors.Cross;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_drawingRoi || !TryImagePoint(e.Location, out Point image))
            {
                return;
            }
            _roiCurrent = image;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_drawingRoi)
            {
                return;
            }

            _drawingRoi = false;
            Cursor = Cursors.Default;

            if (!TryImagePoint(e.Location, out Point end))
            {
                end = _roiCurrent;
            }

            Rectangle rect = NormalizeRect(_roiStart, end);
            if (rect.Width < 10 || rect.Height < 10)
            {
                Invalidate();
                return;
            }

            _roi = rect;
            _templateRoi = null;
            MatchPixelX = null;
            MatchPixelY = null;
            Invalidate();
            RoiSelected?.Invoke(rect);
        }

        private (float Scale, float OffsetX, float OffsetY) GetTransform()
        {
            float scale = Math.Min(
                Width / (float)DisplayWidth,
                Height / (float)DisplayHeight);
            if (scale <= 0)
            {
                scale = 1;
            }
            float offsetX = (Width - DisplayWidth * scale) / 2f;
            float offsetY = (Height - DisplayHeight * scale) / 2f;
            return (scale, offsetX, offsetY);
        }

        private bool TryImagePoint(Point panelPoint, out Point imagePoint)
        {
            (float scale, float offsetX, float offsetY) = GetTransform();
            int x = (int)((panelPoint.X - offsetX) / scale);
            int y = (int)((panelPoint.Y - offsetY) / scale);
            imagePoint = new Point(x, y);
            return x >= 0 && x <= DisplayWidth && y >= 0 && y <= DisplayHeight;
        }

        private static Rectangle NormalizeRect(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            int width = Math.Abs(a.X - b.X);
            int height = Math.Abs(a.Y - b.Y);
            return new Rectangle(x, y, width, height);
        }
    }
}
