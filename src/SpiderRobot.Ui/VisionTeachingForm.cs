using System.Drawing.Drawing2D;
using System.Text.Json;
using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.StateMachine;
using SpiderRobot.Vision;
using SpiderRobot.Vision.Mvs;

namespace SpiderRobot.Ui;

/// <summary>
/// 视觉示教窗口（Mock 版）。
/// 工业视觉的典型流程：选相机 → 框 ROI → 学习模板 → 检测 → 看结果。
/// 当前没有真实相机，所以画面是合成的；接 MVS 后，画面/检测换成真实图，
/// ROI 和“学习模板”的交互保持不变。
/// </summary>
public sealed class VisionTeachingForm : Form
{
    private const int ImageWidth = 1000;
    private const int ImageHeight = 700;

    private readonly OfflineWorkcell _workcell;
    private readonly BufferedPanel _canvas = new();
    private readonly ComboBox _cameraCombo = new();
    private readonly NumericUpDown _confidence = new();
    private readonly CheckBox _roiOnly = new();
    private readonly ComboBox _roiShapeCombo = new();
    private readonly Label _status = new();
    private readonly DataGridView _results = new();
    private readonly Button _connectButton = new();
    private readonly Button _disconnectButton = new();
    private readonly Button _loadImageButton = new();
    private readonly CheckBox _livePreview = new();
    private readonly ComboBox _mvsDeviceCombo = new();
    private readonly Button _refreshDevicesButton = new();
    private readonly NumericUpDown _exposureUs = new();
    private readonly NumericUpDown _gainDb = new();
    private readonly Button _applyExposureButton = new();
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer _roundSettingsTimer = new() { Interval = 600 };
    private bool _loadingRoundSettings;
    private readonly Button _roiButton = new();
    private readonly Button _clearRoiButton = new();
    private readonly Button _learnButton = new();
    private readonly Button _detectButton = new();
    private readonly Button _detectAllButton = new();
    private readonly TextBox _templateName = new();
    private readonly ComboBox _imagePolarity = new();
    private readonly ComboBox _detectMode = new();
    private readonly NumericUpDown _matchAngleMin = Num(-180m, -360m, 360m, 0);
    private readonly NumericUpDown _matchAngleMax = Num(180m, -360m, 360m, 0);
    private readonly NumericUpDown _matchAngleStep = Num(15m, 0.1m, 90m, 1);
    private readonly NumericUpDown _matchScaleMin = Num(0.90m, 0.1m, 5m, 2);
    private readonly NumericUpDown _matchScaleMax = Num(1.10m, 0.1m, 5m, 2);
    private readonly NumericUpDown _matchScaleStep = Num(0.10m, 0.01m, 1m, 2);
    private readonly NumericUpDown _matchCount = Num(5m, 1m, 100m, 0);
    private readonly NumericUpDown _geomMinRadius = Num(40m, 8m, 3000m, 0);
    private readonly NumericUpDown _geomMaxRadius = Num(400m, 12m, 4000m, 0);
    private readonly NumericUpDown _geomMinCoverage = Num(0.45m, 0.05m, 1m, 2);
    private readonly NumericUpDown _geomMaxCount = Num(50m, 1m, 200m, 0);
    private readonly ComboBox _geomShapeMode = new();
    private bool _sizeJudgeEnabled;
    private double _sizeNominalOuter;
    private double _sizeToleranceOuter = 8;
    private double _sizeNominalInner;
    private double _sizeToleranceInner = 8;

    private Rectangle? _roi;
    private RoiShape _roiShape = RoiShape.Rectangle;
    private Rectangle? _templateRoi;
    private string? _learnedPartType;
    private string? _templateDisplayName;
    private bool _drawingRoi;
    private Point _roiStart;
    private Point _roiCurrent;
    private List<DetectedPart> _lastDetections = new();
    private long _frameId;

    private IVisionSystem _activeVision;
    private MvsVisionSystem? _mvsVision;
    private FileImageVisionSystem? _fileVision;
    private VisionFrame? _lastFrame;
    private Bitmap? _frameBitmap;
    private List<MvsDeviceInfo> _mvsDevices = new();
    private int _lastCameraIndex;
    private byte _mvsThreshold = 128;
    private int _mvsMinArea = 200;
    private int _mvsMaxArea = 1_000_000;
    private bool _previewBusy;
    private bool _closing;

    public VisionTeachingForm(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        _activeVision = workcell.Vision;
        Text = "视觉示教 / 检测（Mock / MVS）";
        Width = 1220;
        Height = 820;
        MinimumSize = new Size(900, 650);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();

        _cameraCombo.Items.AddRange(new object[]
        {
            "Mock Camera 0（离线）",
            "MVS 相机（海康 SDK）",
            "图片文件（离线载入）",
        });
        _cameraCombo.SelectedIndex = 0;
        _lastCameraIndex = 0;
        LoadRoundPartUiSettings();
        _cameraCombo.SelectedIndexChanged += OnCameraComboChanged;

        _previewTimer.Tick += PreviewTimer_Tick;
        _roundSettingsTimer.Tick += (_, _) =>
        {
            _roundSettingsTimer.Stop();
            SaveRoundPartUiSettings(false);
        };
        _livePreview.CheckedChanged += OnLivePreviewChanged;

        _detectMode.SelectedIndexChanged += (_, _) => OnRoundParamChanged();
        _matchAngleMin.ValueChanged += (_, _) => ApplyMvsDetector();
        _matchAngleMax.ValueChanged += (_, _) => ApplyMvsDetector();
        _matchAngleStep.ValueChanged += (_, _) => ApplyMvsDetector();
        _matchScaleMin.ValueChanged += (_, _) => ApplyMvsDetector();
        _matchScaleMax.ValueChanged += (_, _) => ApplyMvsDetector();
        _matchScaleStep.ValueChanged += (_, _) => ApplyMvsDetector();
        _matchCount.ValueChanged += (_, _) => ApplyMvsDetector();
        _confidence.ValueChanged += (_, _) => ApplyMvsDetector();
        _geomMinRadius.ValueChanged += (_, _) => OnRoundParamChanged();
        _geomMaxRadius.ValueChanged += (_, _) => OnRoundParamChanged();
        _geomMinCoverage.ValueChanged += (_, _) => OnRoundParamChanged();
        _geomMaxCount.ValueChanged += (_, _) => OnRoundParamChanged();
        _geomShapeMode.SelectedIndexChanged += (_, _) => OnRoundParamChanged();

        // 工作流程启动时强制停预览，避免预览与流程抢同一台相机。
        _workcell.WorkflowStarting += StopPreview;
        VisibleChanged += (_, _) =>
        {
            if (!Visible)
            {
                StopPreview();
            }
        };
        FormClosing += (_, _) =>
        {
            _closing = true;
            StopPreview();
        };

        UpdateCameraUi();
        AppendStatus("先点“框选 ROI”，在画面上拖一个框，再“学习模板”，最后“检测”。");

        // 首次运行把默认参数（3.bmp 验证用的 40~400px/0.45/50）落盘。
        if (!File.Exists(RoundPartSettingsPath))
        {
            SaveRoundPartUiSettings(false);
        }
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(8),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 74));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 26));

        var canvasGroup = new GroupBox
        {
            Text = "相机画面（Mock / MVS / 图片文件；载入图片后可直接框 ROI 选模板）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Color.FromArgb(18, 20, 26);
        _canvas.Paint += Canvas_Paint;
        _canvas.MouseDown += Canvas_MouseDown;
        _canvas.MouseMove += Canvas_MouseMove;
        _canvas.MouseUp += Canvas_MouseUp;
        canvasGroup.Controls.Add(_canvas);
        root.Controls.Add(canvasGroup, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(8, 0, 0, 0),
            AutoScroll = true,
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 195));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 280));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.Controls.Add(BuildCameraGroup(), 0, 0);
        right.Controls.Add(BuildRoiGroup(), 0, 1);
        right.Controls.Add(BuildDetectGroup(), 0, 2);

        _status.Dock = DockStyle.Fill;
        _status.AutoSize = false;
        _status.ForeColor = Color.FromArgb(20, 70, 150);
        _status.BackColor = Color.FromArgb(245, 246, 249);
        _status.BorderStyle = BorderStyle.FixedSingle;
        _status.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        _status.Padding = new Padding(4);
        _status.Text = "";
        right.Controls.Add(_status, 0, 3);
        root.Controls.Add(right, 1, 0);

        var resultsGroup = new GroupBox
        {
            Text = "检测结果（像素坐标 + 标定后的机器人坐标）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        _results.Dock = DockStyle.Fill;
        _results.ReadOnly = true;
        _results.AllowUserToAddRows = false;
        _results.RowHeadersVisible = false;
        _results.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _results.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _results.BackgroundColor = Color.White;
        _results.Columns.Add("uid", "UID");
        _results.Columns.Add("type", "类型");
        _results.Columns.Add("judge", "判定");
        _results.Columns.Add("px", "像素 X");
        _results.Columns.Add("py", "像素 Y");
        _results.Columns.Add("angle", "角度");
        _results.Columns.Add("rout", "外径r");
        _results.Columns.Add("rin", "内孔r");
        _results.Columns.Add("conf", "覆盖率/置信度");
        _results.Columns.Add("rx", "机器人 X");
        _results.Columns.Add("ry", "机器人 Y");
        resultsGroup.Controls.Add(_results);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0, 2, 0, 0),
        };
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bottom.Controls.Add(BuildMatchParamsBar(), 0, 0);
        bottom.Controls.Add(resultsGroup, 0, 1);
        root.Controls.Add(bottom, 0, 1);
        root.SetColumnSpan(bottom, 2);

        Controls.Add(root);
    }

    private Control BuildMatchParamsBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(4, 2, 4, 2),
            BackColor = Color.FromArgb(245, 246, 249),
        };

        bar.Controls.Add(new Label
        {
            Text = "模板匹配参数：",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Margin = new Padding(4, 8, 8, 0),
        });
        AddBarLabel(bar, "角度");
        bar.Controls.Add(_matchAngleMin);
        AddBarLabel(bar, "~");
        bar.Controls.Add(_matchAngleMax);
        AddBarLabel(bar, "步");
        bar.Controls.Add(_matchAngleStep);
        AddBarLabel(bar, "°");

        AddBarLabel(bar, "缩放");
        bar.Controls.Add(_matchScaleMin);
        AddBarLabel(bar, "~");
        bar.Controls.Add(_matchScaleMax);
        AddBarLabel(bar, "步");
        bar.Controls.Add(_matchScaleStep);

        AddBarLabel(bar, "查找个数");
        bar.Controls.Add(_matchCount);

        AddBarLabel(bar, "|  圆件：");
        AddBarLabel(bar, "外径半径");
        bar.Controls.Add(_geomMinRadius);
        AddBarLabel(bar, "~");
        bar.Controls.Add(_geomMaxRadius);
        AddBarLabel(bar, "px");
        AddBarLabel(bar, "覆盖率");
        bar.Controls.Add(_geomMinCoverage);
        AddBarLabel(bar, "个数");
        bar.Controls.Add(_geomMaxCount);

        _geomShapeMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _geomShapeMode.Width = 145;
        _geomShapeMode.Items.AddRange(new object[]
        {
            "自动（环+实心）",
            "只测圆环",
            "只测实心圆",
        });
        _geomShapeMode.SelectedIndex = 0;
        bar.Controls.Add(_geomShapeMode);

        var sizeJudge = MakeBarButton("尺寸判定…");
        sizeJudge.Click += (_, _) => ShowSizeJudgeDialog();
        bar.Controls.Add(sizeJudge);

        var saveRoundParams = MakeBarButton("保存圆件参数");
        saveRoundParams.Click += (_, _) => SaveRoundPartUiSettings(true);
        bar.Controls.Add(saveRoundParams);

        var blobParams = MakeBarButton("MVS Blob 参数…");
        blobParams.Click += OnMvsBlobParamsClicked;
        bar.Controls.Add(blobParams);

        var saveTemplate = MakeBarButton("保存模板…");
        saveTemplate.Click += OnSaveTemplateClicked;
        bar.Controls.Add(saveTemplate);

        var loadTemplate = MakeBarButton("载入模板…");
        loadTemplate.Click += OnLoadTemplateClicked;
        bar.Controls.Add(loadTemplate);

        return bar;
    }

    private static Button MakeBarButton(string text) => new()
    {
        Text = text,
        Width = 96,
        Height = 26,
        Margin = new Padding(6, 4, 2, 4),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(46, 125, 50),
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", 8.5F),
    };

    private static void AddBarLabel(FlowLayoutPanel bar, string text)
    {
        bar.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(6, 8, 2, 0),
        });
    }

    private GroupBox BuildCameraGroup()
    {
        var group = new GroupBox
        {
            Text = "1. 选择相机（当前为上相机·找料）",
            Dock = DockStyle.Fill,
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 4,
            Padding = new Padding(8, 4, 8, 4),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));

        _cameraCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _cameraCombo.Dock = DockStyle.Fill;
        _cameraCombo.Margin = new Padding(0, 3, 4, 3);

        _mvsDeviceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _mvsDeviceCombo.Dock = DockStyle.Fill;
        _mvsDeviceCombo.Margin = new Padding(0, 3, 4, 3);

        _connectButton.Text = "连接相机";
        _connectButton.Height = 28;
        _connectButton.Dock = DockStyle.Fill;
        _connectButton.Margin = new Padding(0, 2, 4, 2);
        _connectButton.Click += OnConnectCameraClicked;

        _disconnectButton.Text = "断开相机";
        _disconnectButton.Height = 28;
        _disconnectButton.Dock = DockStyle.Fill;
        _disconnectButton.Margin = new Padding(0, 2, 4, 2);
        _disconnectButton.Click += OnDisconnectCameraClicked;

        _loadImageButton.Text = "载入图片…";
        _loadImageButton.Height = 28;
        _loadImageButton.Dock = DockStyle.Fill;
        _loadImageButton.Margin = new Padding(0, 2, 4, 2);
        _loadImageButton.Click += OnLoadImageClicked;

        _refreshDevicesButton.Text = "刷新";
        _refreshDevicesButton.Height = 28;
        _refreshDevicesButton.Dock = DockStyle.Fill;
        _refreshDevicesButton.Margin = new Padding(0, 2, 0, 2);
        _refreshDevicesButton.Click += (_, _) => RefreshMvsDevices();

        _livePreview.Text = "实时预览";
        _livePreview.AutoSize = true;
        _livePreview.Margin = new Padding(2, 6, 2, 2);

        _exposureUs.Minimum = 100;
        _exposureUs.Maximum = 1_000_000;
        _exposureUs.Increment = 500;
        _exposureUs.DecimalPlaces = 0;
        _exposureUs.Value = 5000;
        _exposureUs.Width = 70;
        _exposureUs.Margin = new Padding(0, 3, 4, 3);

        _gainDb.Minimum = 0;
        _gainDb.Maximum = 30;
        _gainDb.DecimalPlaces = 1;
        _gainDb.Increment = 0.5m;
        _gainDb.Value = 0;
        _gainDb.Width = 50;
        _gainDb.Margin = new Padding(0, 3, 4, 3);

        _applyExposureButton.Text = "应用曝光/增益";
        _applyExposureButton.Height = 28;
        _applyExposureButton.Dock = DockStyle.Fill;
        _applyExposureButton.Margin = new Padding(0, 2, 0, 2);
        _applyExposureButton.Click += OnApplyExposureClicked;

        grid.Controls.Add(MakeCameraLabel("相机："), 0, 0);
        grid.Controls.Add(_cameraCombo, 1, 0);
        grid.Controls.Add(_loadImageButton, 2, 0);
        grid.SetColumnSpan(_loadImageButton, 2);

        grid.Controls.Add(MakeCameraLabel("设备："), 0, 1);
        grid.Controls.Add(_mvsDeviceCombo, 1, 1);
        grid.SetColumnSpan(_mvsDeviceCombo, 2);
        grid.Controls.Add(_refreshDevicesButton, 3, 1);

        grid.Controls.Add(_connectButton, 0, 2);
        grid.SetColumnSpan(_connectButton, 2);
        grid.Controls.Add(_disconnectButton, 2, 2);
        grid.Controls.Add(_livePreview, 3, 2);

        var exposureRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0),
        };
        exposureRow.Controls.Add(new Label
        {
            Text = "曝光",
            AutoSize = true,
            Margin = new Padding(0, 7, 2, 0),
        });
        exposureRow.Controls.Add(_exposureUs);
        exposureRow.Controls.Add(new Label
        {
            Text = "增益",
            AutoSize = true,
            Margin = new Padding(6, 7, 2, 0),
        });
        exposureRow.Controls.Add(_gainDb);
        grid.Controls.Add(exposureRow, 0, 3);
        grid.SetColumnSpan(exposureRow, 3);
        grid.Controls.Add(_applyExposureButton, 3, 3);

        group.Controls.Add(grid);
        return group;
    }

    private static Label MakeCameraLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(0, 8, 4, 0),
    };

    private GroupBox BuildRoiGroup()
    {
        var group = new GroupBox { Text = "2. 框选检测区域（ROI）", Dock = DockStyle.Fill };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(8),
        };

        var shapeRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        shapeRow.Controls.Add(new Label
        {
            Text = "ROI 形状：",
            AutoSize = true,
            Margin = new Padding(0, 6, 4, 0),
        });
        _roiShapeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _roiShapeCombo.Width = 100;
        _roiShapeCombo.Items.AddRange(new object[]
        {
            "矩形",
            "正方形",
            "圆",
        });
        _roiShapeCombo.SelectedIndex = 0;
        _roiShapeCombo.SelectedIndexChanged += (_, _) => OnRoiShapeChanged();
        shapeRow.Controls.Add(_roiShapeCombo);

        _roiButton.Text = "框选 ROI（拖动画框）";
        _roiButton.Width = 230;
        _roiButton.Height = 30;
        _roiButton.Click += (_, _) =>
        {
            _drawingRoi = true;
            _canvas.Cursor = Cursors.Cross;
            AppendStatus(_roiShape == RoiShape.Circle
                ? "圆 ROI：在画面上从圆心按住左键向外拖，松开完成。"
                : "在画面上按住左键拖一个框，松开完成。");
        };

        _clearRoiButton.Text = "清除 ROI / 模板";
        _clearRoiButton.Width = 230;
        _clearRoiButton.Height = 30;
        _clearRoiButton.Click += (_, _) => ClearRoiAndTemplate();

        panel.Controls.Add(shapeRow);
        panel.Controls.Add(_roiButton);
        panel.Controls.Add(_clearRoiButton);

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildDetectGroup()
    {
        var group = new GroupBox { Text = "3. 学习模板 / 检测", Dock = DockStyle.Fill };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(8),
            AutoScroll = true,
        };

        _confidence.Minimum = 0.05m;
        _confidence.Maximum = 1.0m;
        _confidence.Increment = 0.05m;
        _confidence.DecimalPlaces = 2;
        _confidence.Value = 0.70m;
        _confidence.Width = 80;

        _roiOnly.Text = "只在 ROI 内检测";
        _roiOnly.AutoSize = true;
        _roiOnly.Checked = false;

        _templateName.Text = "模板1";
        _templateName.Width = 120;

        _imagePolarity.DropDownStyle = ComboBoxStyle.DropDownList;
        _imagePolarity.Width = 160;
        _imagePolarity.Items.AddRange(new object[]
        {
            "暗物体 / 亮背景",
            "亮物体 / 暗背景",
        });
        _imagePolarity.SelectedIndex = 0;

        _detectMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _detectMode.Width = 160;
        _detectMode.Items.AddRange(new object[]
        {
            "Blob（Otsu+轮廓）",
            "模板匹配（角度/缩放）",
            "圆件几何（圆/环）",
        });
        _detectMode.SelectedIndex = 0;

        _learnButton.Text = "学习模板（用 ROI 内工件）";
        _learnButton.Width = 250;
        _learnButton.Height = 30;
        _learnButton.Click += OnLearnClicked;

        _detectButton.Text = "检测";
        _detectButton.Width = 120;
        _detectButton.Height = 32;
        _detectButton.Click += OnDetectClicked;

        _detectAllButton.Text = "全图检测";
        _detectAllButton.Width = 120;
        _detectAllButton.Height = 32;
        _detectAllButton.Click += OnDetectAllClicked;

        var detectRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        detectRow.Controls.Add(_detectButton);
        detectRow.Controls.Add(_detectAllButton);

        var confRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        confRow.Controls.Add(new Label
        {
            Text = "置信度 ≥",
            AutoSize = true,
            Margin = new Padding(0, 6, 6, 0),
        });
        confRow.Controls.Add(_confidence);

        var nameRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        nameRow.Controls.Add(new Label
        {
            Text = "模板名称：",
            AutoSize = true,
            Margin = new Padding(0, 6, 6, 0),
        });
        nameRow.Controls.Add(_templateName);

        var polarityRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        polarityRow.Controls.Add(new Label
        {
            Text = "图片极性：",
            AutoSize = true,
            Margin = new Padding(0, 6, 6, 0),
        });
        polarityRow.Controls.Add(_imagePolarity);

        var modeRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        modeRow.Controls.Add(new Label
        {
            Text = "检测方式：",
            AutoSize = true,
            Margin = new Padding(0, 6, 6, 0),
        });
        modeRow.Controls.Add(_detectMode);

        panel.Controls.Add(confRow);
        panel.Controls.Add(nameRow);
        panel.Controls.Add(polarityRow);
        panel.Controls.Add(modeRow);
        panel.Controls.Add(_roiOnly);
        panel.Controls.Add(_learnButton);
        panel.Controls.Add(detectRow);

        group.Controls.Add(panel);
        return group;
    }

    private void OnConnectCameraClicked(object? sender, EventArgs e)
    {
        if (_cameraCombo.SelectedIndex == 2)
        {
            _fileVision ??= new FileImageVisionSystem();
            _activeVision = _fileVision;
            AppendStatus("图片文件模式不需要连接；请点“载入图片…”选择一张图片。");
            return;
        }

        if (_cameraCombo.SelectedIndex == 0)
        {
            if (!EnsureIdleForCameraChange("连接相机"))
            {
                return;
            }

            StopPreview();
            _mvsVision?.Dispose();
            _mvsVision = null;
            _workcell.UseMockUpperCamera();

            _activeVision = _workcell.Vision;
            OperationResult result = _activeVision.Connect();
            AppendStatus(result.Success
                ? "Mock 相机已连接。"
                : "连接失败：" + result.Error);
            UpdateCameraButtons();
            return;
        }

        if (!EnsureIdleForCameraChange("连接相机"))
        {
            return;
        }

        StopPreview();

        // 关键：先把旧连接关掉，再连新的。
        // 相机是独占资源，旧句柄没释放时第二次 OpenDevice 会直接失败。
        _mvsVision?.Dispose();
        _mvsVision = null;
        _activeVision = _workcell.Vision;
        _workcell.UseMockUpperCamera();

        MvsDeviceInfo? device = SelectedMvsDevice();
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
            Threshold = _mvsThreshold,
            Invert = _imagePolarity.SelectedIndex == 0,
            MinBlobArea = _mvsMinArea,
            MaxBlobArea = _mvsMaxArea,
        };

        var mvs = new MvsVisionSystem(options);
        OperationResult connected = mvs.Connect();
        if (!connected.Success)
        {
            mvs.Dispose();
            AppendStatus("MVS 连接失败：" + connected.Error);
            MessageBox.Show(this, connected.Error, "MVS 相机连接失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            UpdateCameraButtons();
            return;
        }

        _mvsVision = mvs;
        _activeVision = mvs;
        _workcell.UseUpperCamera(mvs);
        ApplyMvsDetector();
        AppendStatus("MVS 相机已连接（上相机）：" + mvs.Name);
        UpdateCameraButtons();

        // 连接成功后自动开始预览，避免“连上了但画面不动”。
        _livePreview.Checked = true;
    }

    private void OnDisconnectCameraClicked(object? sender, EventArgs e)
    {
        if (!EnsureIdleForCameraChange("断开相机"))
        {
            return;
        }

        StopPreview();
        _mvsVision?.Dispose();
        _mvsVision = null;
        _workcell.UseMockUpperCamera();

        if (_cameraCombo.SelectedIndex == 1)
        {
            _activeVision = _workcell.Vision;
        }

        AppendStatus("相机已断开。");
        UpdateCameraButtons();
    }

    private void OnMvsBlobParamsClicked(object? sender, EventArgs e)
    {
        using var dialog = new Form
        {
            Text = "MVS Blob 参数（全图检测）",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(340, 210),
            Font = Font,
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            Padding = new Padding(12),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        NumericUpDown threshold = Num(_mvsThreshold, 0, 255, 0);
        threshold.Width = 100;
        NumericUpDown minArea = Num(_mvsMinArea, 1, 100_000_000, 0);
        minArea.Width = 120;
        NumericUpDown maxArea = Num(_mvsMaxArea, 1, 100_000_000, 0);
        maxArea.Width = 120;

        grid.Controls.Add(new Label
        {
            Text = "二值化阈值",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0),
        }, 0, 0);
        grid.Controls.Add(threshold, 1, 0);
        grid.Controls.Add(new Label
        {
            Text = "最小面积(px)",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0),
        }, 0, 1);
        grid.Controls.Add(minArea, 1, 1);
        grid.Controls.Add(new Label
        {
            Text = "最大面积(px)",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0),
        }, 0, 2);
        grid.Controls.Add(maxArea, 1, 2);

        var note = new Label
        {
            Text = "极性沿用“图片极性”下拉：\r\n暗物体/亮背景 = 反相检测。",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 8, 0, 0),
        };
        grid.Controls.Add(note, 0, 3);
        grid.SetColumnSpan(note, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
        };
        var ok = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            Width = 80,
            Height = 28,
        };
        var cancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Width = 80,
            Height = 28,
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        grid.Controls.Add(buttons, 0, 4);
        grid.SetColumnSpan(buttons, 2);

        dialog.Controls.Add(grid);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _mvsThreshold = (byte)Math.Clamp((int)threshold.Value, 0, 255);
        _mvsMinArea = Math.Max(1, (int)minArea.Value);
        _mvsMaxArea = Math.Max(_mvsMinArea, (int)maxArea.Value);
        _mvsVision?.SetBlobOptions(
            _mvsThreshold,
            _imagePolarity.SelectedIndex == 0,
            _mvsMinArea,
            _mvsMaxArea);
        AppendStatus(
            $"MVS Blob 参数：阈值 {_mvsThreshold}，" +
            $"面积 {_mvsMinArea}~{_mvsMaxArea} px，" +
            (_imagePolarity.SelectedIndex == 0 ? "反相（暗物体）" : "正相（亮物体）") +
            "。");
    }

    private void OnCameraComboChanged(object? sender, EventArgs e)
    {
        if (_workcell.Motion.State is CellState.Running or CellState.Paused
            or CellState.Stopping)
        {
            AppendStatus("流程运行中不能切换相机源。请先停止流程。");
            _cameraCombo.SelectedIndex = _lastCameraIndex;
            return;
        }

        _lastCameraIndex = _cameraCombo.SelectedIndex;
        UpdateCameraUi();
    }

    private void OnApplyExposureClicked(object? sender, EventArgs e)
    {
        if (_mvsVision == null || !_mvsVision.IsConnected)
        {
            AppendStatus("请先连接 MVS 相机。");
            return;
        }
        if (!EnsureIdleForCameraChange("修改曝光/增益"))
        {
            return;
        }

        OperationResult exposure =
            _mvsVision.SetExposureTimeUs((float)_exposureUs.Value);
        OperationResult gain = _mvsVision.SetGain((float)_gainDb.Value);
        AppendStatus(
            (exposure.Success ? "曝光已应用" : "曝光设置失败：" + exposure.Error) +
            "；" +
            (gain.Success ? "增益已应用" : "增益设置失败：" + gain.Error) +
            (exposure.Success && gain.Success
                ? ""
                : "。若相机正在采集，可先断开相机，改好数值后重新连接。"));
    }

    /// <summary>
    /// 把当前模板 + 匹配参数推到 MVS 实例，让“检测”和自动流程共用同一套模板匹配。
    /// lambda 在取图线程执行，不能访问 WinForms 控件，所以这里先做参数快照。
    /// </summary>
    private void ApplyMvsDetector()
    {
        MvsVisionSystem? mvs = _mvsVision;
        if (mvs == null)
        {
            return;
        }

        if (_detectMode.SelectedIndex == 2)
        {
            RoundPartOptions options = SnapshotRoundOptions();
            mvs.SetCustomDetector((gray, width, height) =>
                RoundPartDetector.Detect(gray, width, height, options));
            return;
        }

        if (_detectMode.SelectedIndex != 1)
        {
            mvs.SetCustomDetector(null);
            return;
        }

        TemplateSnapshot? template = _workcell.Templates.Current;
        if (template == null || !template.HasValidImage)
        {
            mvs.SetCustomDetector(null);
            return;
        }

        byte[] templateGray = template.GrayImage;
        int templateWidth = template.Width;
        int templateHeight = template.Height;
        double angleMin = (double)_matchAngleMin.Value;
        double angleMax = (double)_matchAngleMax.Value;
        double angleStep = (double)_matchAngleStep.Value;
        double scaleMin = (double)_matchScaleMin.Value;
        double scaleMax = (double)_matchScaleMax.Value;
        double scaleStep = (double)_matchScaleStep.Value;
        int maxMatches = (int)_matchCount.Value;
        // 检出的分数留给流程再做一次阈值过滤，所以这里取两者较小的值。
        double threshold = Math.Min(
            (double)_confidence.Value,
            _workcell.ProcessSettings.UpperCamera.ScoreThreshold);

        mvs.SetCustomDetector((gray, width, height) =>
            SimpleTemplateMatcher.Match(
                gray, width, height,
                templateGray, templateWidth, templateHeight,
                angleMin, angleMax, angleStep,
                scaleMin, scaleMax, scaleStep,
                maxMatches, threshold));
    }

    /// <summary>给检测线程做参数快照；lambda 里不能访问 WinForms 控件。</summary>
    private RoundPartOptions SnapshotRoundOptions()
    {
        var options = new RoundPartOptions
        {
            MinPartRadiusPx = (int)_geomMinRadius.Value,
            MaxPartRadiusPx = (int)_geomMaxRadius.Value,
            MinCoverage = (double)_geomMinCoverage.Value,
            MaxParts = (int)_geomMaxCount.Value,
            EnableSizeJudge = _sizeJudgeEnabled,
            NominalOuterRadiusPx = _sizeNominalOuter,
            OuterTolerancePx = _sizeToleranceOuter,
            NominalInnerRadiusPx = _sizeNominalInner,
            InnerTolerancePx = _sizeToleranceInner,
        };

        switch (_geomShapeMode.SelectedIndex)
        {
            case 1:
                options.DetectSolidDisk = false;
                break;
            case 2:
                options.DetectRing = false;
                break;
        }

        return options;
    }

    private void UpdateCameraButtons()
    {
        bool mvsMode = _cameraCombo.SelectedIndex == 1;
        bool mvsConnected = _mvsVision?.IsConnected == true;

        _connectButton.Enabled = !(mvsMode && mvsConnected);
        _disconnectButton.Enabled = _mvsVision != null;
        _livePreview.Enabled = mvsMode && mvsConnected;
        _mvsDeviceCombo.Enabled = mvsMode && !mvsConnected;
        _refreshDevicesButton.Enabled = mvsMode && !mvsConnected;
        _applyExposureButton.Enabled = mvsConnected;

        if (!_livePreview.Enabled && _livePreview.Checked)
        {
            _livePreview.Checked = false;
        }
    }

    private void RefreshMvsDevices(bool showStatus = true)
    {
        OperationResult<List<MvsDeviceInfo>> found = MvsVisionSystem.EnumerateDevices();
        _mvsDevices = found.Success
            ? found.Value ?? new List<MvsDeviceInfo>()
            : new List<MvsDeviceInfo>();

        _mvsDeviceCombo.Items.Clear();
        foreach (MvsDeviceInfo device in _mvsDevices)
        {
            _mvsDeviceCombo.Items.Add(
                $"{device.Name}  [{device.Kind}]  SN:{device.Serial}");
        }

        if (_mvsDeviceCombo.Items.Count > 0)
        {
            _mvsDeviceCombo.SelectedIndex = 0;
        }

        if (showStatus)
        {
            AppendStatus(found.Success
                ? (_mvsDevices.Count == 0
                    ? "未枚举到 MVS 相机。检查网线/IP/MVS 客户端是否占用。"
                    : $"枚举到 {_mvsDevices.Count} 台 MVS 相机。")
                : "枚举相机失败：" + found.Error);
        }
    }

    private MvsDeviceInfo? SelectedMvsDevice()
    {
        int index = _mvsDeviceCombo.SelectedIndex;
        return index >= 0 && index < _mvsDevices.Count
            ? _mvsDevices[index]
            : null;
    }

    private bool EnsureIdleForCameraChange(string action)
    {
        CellState state = _workcell.Motion.State;
        if (state is CellState.Running or CellState.Paused or CellState.Stopping)
        {
            MessageBox.Show(this,
                $"当前状态 {state}，不能在流程运行中{action}。请先停止流程。",
                "相机", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        return true;
    }

    private void OnLivePreviewChanged(object? sender, EventArgs e)
    {
        if (_livePreview.Checked)
        {
            if (_mvsVision == null || !_mvsVision.IsConnected)
            {
                _livePreview.Checked = false;
                return;
            }
            if (!EnsureIdleForCameraChange("开始实时预览"))
            {
                _livePreview.Checked = false;
                return;
            }

            // 预览帧不做检测；把上一次检测的圈清掉，避免叠加在实时画面上。
            _lastDetections = new List<DetectedPart>();
            FillResults(_lastDetections);
            _previewTimer.Start();
            AppendStatus("已连接（上相机），实时预览已开启（约 300 ms 一帧）。点“检测”会暂停预览。");
        }
        else
        {
            _previewTimer.Stop();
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

    private async void PreviewTimer_Tick(object? sender, EventArgs e)
    {
        if (_closing || _previewBusy || _mvsVision == null ||
            !_mvsVision.IsConnected)
        {
            return;
        }

        _previewBusy = true;
        try
        {
            OperationResult<VisionFrame> result = await _mvsVision.TriggerAndGrabAsync(
                ++_frameId, TimeSpan.FromSeconds(2));
            if (_closing || IsDisposed)
            {
                return;
            }

            if (!result.Success)
            {
                StopPreview();
                AppendStatus("实时预览停止：" + result.Error);
                return;
            }

            _lastFrame = result.Value;
            UpdateFrameBitmap(result.Value!);
            _workcell.UpdateUpperPreviewFrame(result.Value!);
            _canvas.Invalidate();
        }
        finally
        {
            _previewBusy = false;
        }
    }

    private void OnLoadImageClicked(object? sender, EventArgs e)
    {
        if (!EnsureIdleForCameraChange("载入图片"))
        {
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "载入图片（用于框 ROI / 选模板）",
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _fileVision ??= new FileImageVisionSystem();
        OperationResult loaded = _fileVision.Load(dialog.FileName);
        if (!loaded.Success)
        {
            AppendStatus(loaded.Error!);
            MessageBox.Show(this, loaded.Error, "载入图片失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _cameraCombo.SelectedIndex = 2;
        // 保持当前检测方式：圆件几何参数已保存，载入图片后直接可用。
        _fileVision.DarkObjectOnLightBackground =
            _imagePolarity.SelectedIndex == 0;
        _activeVision = _fileVision;
        AppendStatus(
            $"图片已载入：{Path.GetFileName(dialog.FileName)}" +
            $"（{_fileVision.Width}×{_fileVision.Height}）。" +
            "框 ROI → 填模板名称 → 学习模板。");
        OnDetectClicked(null, EventArgs.Empty);
    }

    private void UpdateCameraUi()
    {
        _roiButton.Enabled = true;
        _clearRoiButton.Enabled = true;
        _learnButton.Enabled = true;
        _detectButton.Enabled = true;
        _detectAllButton.Enabled = true;

        StopPreview();

        if (_cameraCombo.SelectedIndex == 0)
        {
            _activeVision = _workcell.Vision;
            _workcell.UseMockUpperCamera();
            AppendStatus("Mock 相机模式：点“连接相机”后开始。");
        }
        else if (_cameraCombo.SelectedIndex == 2)
        {
            _activeVision = _fileVision ?? new FileImageVisionSystem();
            _workcell.UseMockUpperCamera();
            AppendStatus("图片文件模式：点“载入图片…”选择一张照片，再框 ROI/学习模板。");
        }
        else
        {
            _activeVision = _mvsVision != null ? _mvsVision : _workcell.Vision;
            if (_mvsVision != null)
            {
                _workcell.UseUpperCamera(_mvsVision);
            }
            else
            {
                _workcell.UseMockUpperCamera();
            }

            RefreshMvsDevices(showStatus: false);
            AppendStatus(
                "MVS 模式（上相机）：检测方式可选 Blob 或模板匹配。点“连接相机”。");
        }

        UpdateCameraButtons();
    }

    private IReadOnlyList<DetectedPart> CurrentParts
        => _lastFrame?.Parts ?? _workcell.Vision.GetPartsSnapshot();

    private void OnLearnClicked(object? sender, EventArgs e)
    {
        if (!_roi.HasValue)
        {
            AppendStatus("请先“框选 ROI”，再学习模板。");
            return;
        }

        _templateRoi = _roi.Value;
        DetectedPart? inside = CurrentParts.FirstOrDefault(
            p => IsInsideRoi(p.PixelX, p.PixelY));
        _learnedPartType = inside?.PartType;
        _templateDisplayName = string.IsNullOrWhiteSpace(_templateName.Text)
            ? (inside?.PartType ?? "未知")
            : _templateName.Text.Trim();
        PublishTemplate(_roi.Value);
        ApplyMvsDetector();
        if (_cameraCombo.SelectedIndex == 2)
        {
            _fileVision?.SetTemplate(_roi.Value);
        }

        AppendStatus(
            $"已学习模板：{_templateDisplayName}，" +
            $"ROI {_roi.Value.Width}×{_roi.Value.Height} px。" +
            (inside == null
                ? " ROI 内没有已知工件，检测不按类型过滤。"
                : $" 检测类型过滤：{inside.PartType}。"));

        _canvas.Invalidate();
    }

    private void OnSaveTemplateClicked(object? sender, EventArgs e)
    {
        byte[]? gray = null;
        int width = 0;
        int height = 0;
        string source = "图片文件";

        if (_fileVision?.TemplateImage != null)
        {
            gray = _fileVision.TemplateImage;
            width = _fileVision.TemplateWidth;
            height = _fileVision.TemplateHeight;
        }
        else if (_lastFrame?.GrayImage != null && _templateRoi.HasValue)
        {
            Rectangle clipped = Rectangle.Intersect(
                _templateRoi.Value,
                new Rectangle(0, 0, _lastFrame.ImageWidth, _lastFrame.ImageHeight));
            if (clipped.Width >= 4 && clipped.Height >= 4)
            {
                gray = new byte[clipped.Width * clipped.Height];
                for (int row = 0; row < clipped.Height; ++row)
                {
                    Buffer.BlockCopy(
                        _lastFrame.GrayImage,
                        (clipped.Y + row) * _lastFrame.ImageWidth + clipped.X,
                        gray,
                        row * clipped.Width,
                        clipped.Width);
                }
                width = clipped.Width;
                height = clipped.Height;
                source = _cameraCombo.SelectedIndex == 2 ? "图片文件" : "MVS 实拍";
            }
        }
        else if (_workcell.Templates.Current is { HasValidImage: true } snapshot)
        {
            gray = snapshot.GrayImage;
            width = snapshot.Width;
            height = snapshot.Height;
            source = snapshot.Source;
        }

        if (gray == null || width < 4 || height < 4)
        {
            AppendStatus("保存模板：请先“学习模板”或“载入模板”。");
            return;
        }

        string name = string.IsNullOrWhiteSpace(_templateName.Text)
            ? "模板1"
            : _templateName.Text.Trim();
        var preset = new TemplatePreset
        {
            Name = name,
            Source = source,
            Width = width,
            Height = height,
            AngleMinDeg = (double)_matchAngleMin.Value,
            AngleMaxDeg = (double)_matchAngleMax.Value,
            AngleStepDeg = (double)_matchAngleStep.Value,
            ScaleMin = (double)_matchScaleMin.Value,
            ScaleMax = (double)_matchScaleMax.Value,
            ScaleStep = (double)_matchScaleStep.Value,
            FindCount = (int)_matchCount.Value,
            MinConfidence = (double)_confidence.Value,
            Polarity = _imagePolarity.SelectedItem?.ToString() ?? "暗物体 / 亮背景",
            DetectMode = _detectMode.SelectedItem?.ToString() ?? "模板匹配（角度/缩放）",
        };
        preset.SetGrayImage(gray);

        string directory = Path.Combine(
            AppContext.BaseDirectory, "data", "templates");
        Directory.CreateDirectory(directory);

        using var dialog = new SaveFileDialog
        {
            Title = "保存模板（模板图 + 匹配参数）",
            Filter = "模板文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            InitialDirectory = directory,
            FileName = SanitizeFileName(name) + ".json",
            AddExtension = true,
            DefaultExt = "json",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        OperationResult saved = TemplatePresetStore.Save(dialog.FileName, preset);
        if (!saved.Success)
        {
            AppendStatus("保存模板失败：" + saved.Error);
            MessageBox.Show(this, saved.Error, "保存模板失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _templateDisplayName = name;
        _workcell.Templates.Set(new TemplateSnapshot
        {
            PartType = name,
            Source = "模板文件",
            Width = width,
            Height = height,
            GrayImage = gray,
        });
        AppendStatus($"模板已保存：{dialog.FileName}（含模板图和匹配参数）。");
    }

    private void OnLoadTemplateClicked(object? sender, EventArgs e)
    {
        string directory = Path.Combine(
            AppContext.BaseDirectory, "data", "templates");
        using var dialog = new OpenFileDialog
        {
            Title = "载入模板",
            Filter = "模板文件 (*.json)|*.json|所有文件 (*.*)|*.*",
            InitialDirectory = Directory.Exists(directory)
                ? directory
                : AppContext.BaseDirectory,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        OperationResult<TemplatePreset> loaded =
            TemplatePresetStore.Load(dialog.FileName);
        if (!loaded.Success)
        {
            AppendStatus("载入模板失败：" + loaded.Error);
            MessageBox.Show(this, loaded.Error, "载入模板失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        TemplatePreset preset = loaded.Value!;
        byte[] gray = preset.GetGrayImage();

        _templateName.Text = preset.Name;
        _templateDisplayName = preset.Name;
        _learnedPartType = null;
        _templateRoi = null;
        _roi = null;
        _roiOnly.Checked = false;

        _confidence.Value = ClampDecimal(_confidence, preset.MinConfidence);
        _matchAngleMin.Value = ClampDecimal(_matchAngleMin, preset.AngleMinDeg);
        _matchAngleMax.Value = ClampDecimal(_matchAngleMax, preset.AngleMaxDeg);
        _matchAngleStep.Value = ClampDecimal(_matchAngleStep, preset.AngleStepDeg);
        _matchScaleMin.Value = ClampDecimal(_matchScaleMin, preset.ScaleMin);
        _matchScaleMax.Value = ClampDecimal(_matchScaleMax, preset.ScaleMax);
        _matchScaleStep.Value = ClampDecimal(_matchScaleStep, preset.ScaleStep);
        _matchCount.Value = ClampDecimal(_matchCount, preset.FindCount);
        SelectComboByText(_imagePolarity, preset.Polarity);
        SelectComboByText(_detectMode, preset.DetectMode, fallback: 1);

        _fileVision ??= new FileImageVisionSystem();
        _fileVision.SetTemplate(gray, preset.Width, preset.Height);
        _fileVision.DarkObjectOnLightBackground =
            _imagePolarity.SelectedIndex == 0;
        if (_cameraCombo.SelectedIndex == 2)
        {
            _activeVision = _fileVision;
        }

        _workcell.Templates.Set(new TemplateSnapshot
        {
            PartType = preset.Name,
            Source = "模板文件",
            Width = preset.Width,
            Height = preset.Height,
            GrayImage = gray,
        });
        ApplyMvsDetector();

        string modeHint = _cameraCombo.SelectedIndex == 2
            ? (_fileVision.FilePath == null
                ? " 请先载入待检测图片。"
                : " 可以直接检测。")
            : " MVS 模板匹配可直接使用（检测方式选“模板匹配”）；圆件选“圆件几何”。";
        AppendStatus(
            $"模板已载入：{preset.Name}（{preset.Width}×{preset.Height}，" +
            $"角度 {preset.AngleMinDeg}~{preset.AngleMaxDeg}°，" +
            $"缩放 {preset.ScaleMin}~{preset.ScaleMax}，查找 {preset.FindCount}）。" +
            modeHint);
        _canvas.Invalidate();
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }
        return string.IsNullOrWhiteSpace(name) ? "模板1" : name;
    }

    private static decimal ClampDecimal(NumericUpDown control, double value)
        => Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private static void SelectComboByText(
        ComboBox combo, string? text, int fallback = 0)
    {
        int index = string.IsNullOrWhiteSpace(text)
            ? -1
            : combo.Items.IndexOf(text);
        if (index < 0 && !string.IsNullOrWhiteSpace(text))
        {
            if (text.Contains("模板匹配"))
            {
                index = combo.Items.IndexOf("模板匹配（角度/缩放）");
            }
            else if (text.Contains("几何") || text.Contains("圆件"))
            {
                index = combo.Items.IndexOf("圆件几何（圆/环）");
            }
            else if (text.Contains("亮物体"))
            {
                index = combo.Items.IndexOf("亮物体 / 暗背景");
            }
            else if (text.Contains("暗物体"))
            {
                index = combo.Items.IndexOf("暗物体 / 亮背景");
            }
        }
        combo.SelectedIndex = index >= 0
            ? index
            : Math.Min(fallback, Math.Max(0, combo.Items.Count - 1));
    }

    private async void OnDetectClicked(object? sender, EventArgs e)
    {
        if (_cameraCombo.SelectedIndex == 1 && _mvsVision == null)
        {
            MessageBox.Show(this, "请先点“连接相机”，连接 MVS 相机。", "提示");
            return;
        }

        if (_workcell.Motion.State is CellState.Running or CellState.Paused
            or CellState.Stopping)
        {
            AppendStatus("流程运行中不能做示教检测。请先停止流程。");
            return;
        }

        if (_cameraCombo.SelectedIndex == 1 && _detectMode.SelectedIndex == 1)
        {
            TemplateSnapshot? template = _workcell.Templates.Current;
            if (template == null || !template.HasValidImage)
            {
                AppendStatus("模板匹配：请先在 MVS 画面上框 ROI 并点“学习模板”。");
                return;
            }
            if (template.Source == "Mock 示意")
            {
                AppendStatus(
                    "模板匹配：当前模板是 Mock 示意图，" +
                    "请在 MVS 画面上重新框 ROI 并学习模板。");
                return;
            }
        }

        // 预览和检测共用一台相机；检测前先停预览，避免抢帧。
        StopPreview();

        if (_mvsVision != null && _cameraCombo.SelectedIndex == 1)
        {
            _mvsVision.SetBlobOptions(
                _mvsThreshold,
                _imagePolarity.SelectedIndex == 0,
                _mvsMinArea,
                _mvsMaxArea);
            ApplyMvsDetector();
        }

        if (_activeVision is FileImageVisionSystem fileVision)
        {
            fileVision.DarkObjectOnLightBackground =
                _imagePolarity.SelectedIndex == 0;
            fileVision.UseTemplate = _detectMode.SelectedIndex == 1;
            fileVision.UseGeometry = _detectMode.SelectedIndex == 2;
            fileVision.RoundOptions = SnapshotRoundOptions();
            fileVision.AngleMinDeg = (double)_matchAngleMin.Value;
            fileVision.AngleMaxDeg = (double)_matchAngleMax.Value;
            fileVision.AngleStepDeg = (double)_matchAngleStep.Value;
            fileVision.ScaleMin = (double)_matchScaleMin.Value;
            fileVision.ScaleMax = (double)_matchScaleMax.Value;
            fileVision.ScaleStep = (double)_matchScaleStep.Value;
            fileVision.MaxMatches = (int)_matchCount.Value;
            if (fileVision.UseTemplate && fileVision.TemplateImage == null)
            {
                AppendStatus("模板匹配：请先框 ROI 并点“学习模板”，或载入已保存模板。");
                return;
            }
        }

        _detectButton.Enabled = false;
        _detectAllButton.Enabled = false;
        AppendStatus("检测中...");

        try
        {
            OperationResult<VisionFrame> frameResult =
                await _activeVision.TriggerAndDetectAsync(
                    ++_frameId, TimeSpan.FromSeconds(3));

            if (!frameResult.Success)
            {
                AppendStatus("检测失败：" + frameResult.Error);
                return;
            }

            VisionFrame frame = frameResult.Value!;
            _lastFrame = frame;
            UpdateFrameBitmap(frame);

            // 真实上相机检测帧同步给工作界面俯视图。
            if (_cameraCombo.SelectedIndex == 1 && _mvsVision != null)
            {
                _workcell.UpdateUpperFrame(frame);
            }

            double minConfidence = (double)_confidence.Value;
            IEnumerable<DetectedPart> filtered = frame.Parts
                .Where(p => p.Confidence >= minConfidence);

            if (_roiOnly.Checked && _roi.HasValue)
            {
                filtered = filtered.Where(p => IsInsideRoi(p.PixelX, p.PixelY));
            }
            // 只有 Mock 按 A/B 类型过滤。MVS Blob 的类型统一是 "blob"，
            // 图片模式是“图片工件/模板工件”，都不能用旧类型过滤，否则会变成 0。
            if (_cameraCombo.SelectedIndex == 0 && _learnedPartType != null)
            {
                filtered = filtered.Where(p => p.PartType == _learnedPartType);
            }

            _lastDetections = filtered.ToList();
            FillResults(_lastDetections);

            string roiText = _roiOnly.Checked && _roi.HasValue ? "（ROI 内）" : "（全图）";
            string typeText = _learnedPartType == null ? "" : $"，类型 {_learnedPartType}";
            string detectionName = _detectMode.SelectedIndex switch
            {
                1 => "模板匹配",
                2 => "圆件几何",
                _ => "Blob",
            };
            string mode = _cameraCombo.SelectedIndex switch
            {
                0 => "Mock",
                2 => $"图片·{detectionName}",
                _ => $"MVS·{detectionName}",
            };
            string calibrationNote = _workcell.Calibration.Info?.IsSynthetic == true
                ? "（机器人坐标为 Mock 合成标定，仅验证流程）"
                : "";
            AppendStatus(
                $"{mode} 检测完成{roiText}{typeText}：" +
                $"{_lastDetections.Count} 个目标。{calibrationNote}");
            _canvas.Invalidate();
        }
        finally
        {
            _detectButton.Enabled = true;
            _detectAllButton.Enabled = true;
        }
    }

    private void UpdateFrameBitmap(VisionFrame frame)
    {
        _frameBitmap?.Dispose();
        _frameBitmap = null;
        if (frame.GrayImage == null || frame.ImageWidth <= 0 || frame.ImageHeight <= 0)
        {
            return;
        }
        _frameBitmap = GrayBitmapFactory.FromGray(
            frame.GrayImage, frame.ImageWidth, frame.ImageHeight);
    }

    /// <summary>
    /// 把“学习模板”的结果发布到共享模板库，供工作界面显示缩略图。
    /// 有真实取图（MVS）时裁剪 ROI 内的灰度图；Mock 模式没有图，生成示意图。
    /// </summary>
    private void PublishTemplate(Rectangle roi)
    {
        VisionFrame? frame = _lastFrame;
        bool hasRealImage = _cameraCombo.SelectedIndex == 1 ||
                            _cameraCombo.SelectedIndex == 2;
        if (hasRealImage &&
            frame?.GrayImage != null && frame.ImageWidth > 0 && frame.ImageHeight > 0)
        {
            Rectangle clipped = Rectangle.Intersect(
                roi, new Rectangle(0, 0, frame.ImageWidth, frame.ImageHeight));
            if (clipped.Width >= 8 && clipped.Height >= 8)
            {
                var gray = new byte[clipped.Width * clipped.Height];
                for (int row = 0; row < clipped.Height; ++row)
                {
                    Buffer.BlockCopy(
                        frame.GrayImage,
                        (clipped.Y + row) * frame.ImageWidth + clipped.X,
                        gray,
                        row * clipped.Width,
                        clipped.Width);
                }

                _workcell.Templates.Set(new TemplateSnapshot
                {
                    PartType = _templateDisplayName ?? _learnedPartType ?? "未知",
                    Source = _cameraCombo.SelectedIndex == 2 ? "图片文件" : "MVS 实拍",
                    Width = clipped.Width,
                    Height = clipped.Height,
                    GrayImage = gray,
                });
                return;
            }
        }

        _workcell.Templates.Set(TemplateSnapshot.CreateMock(
            Math.Max(8, roi.Width), Math.Max(8, roi.Height),
            _templateDisplayName ?? _learnedPartType ?? "未知"));
    }

    private void OnDetectAllClicked(object? sender, EventArgs e)
    {
        // 全图检测：保留已学模板，清除 ROI/类型过滤。
        // 要清掉模板请用“清除 ROI / 模板”。
        _roi = null;
        _learnedPartType = null;
        _roiOnly.Checked = false;
        AppendStatus("全图检测：保留已学模板，清除 ROI/类型过滤。");
        _canvas.Invalidate();
        OnDetectClicked(sender, e);
    }

    private void ClearRoiAndTemplate()
    {
        _roi = null;
        _templateRoi = null;
        _learnedPartType = null;
        _templateDisplayName = null;
        _roiOnly.Checked = false;
        _fileVision?.ClearTemplate();
        _workcell.Templates.Clear();
        ApplyMvsDetector();
        _lastDetections.Clear();
        _results.Rows.Clear();
        _drawingRoi = false;
        _canvas.Cursor = Cursors.Default;
        AppendStatus("已清除 ROI 和模板。");
        _canvas.Invalidate();
    }

    private void FillResults(IReadOnlyList<DetectedPart> parts)
    {
        _results.Rows.Clear();
        foreach (DetectedPart part in parts)
        {
            string robotX = "";
            string robotY = "";
            if (_workcell.Calibration.Info != null)
            {
                (double x, double y) =
                    _workcell.Calibration.Info.PixelToRobot(part.PixelX, part.PixelY);
                robotX = x.ToString("F2");
                robotY = y.ToString("F2");
            }

            string uid = part.Uid.Length > 8 ? part.Uid[..8] : part.Uid;
            int rowIndex = _results.Rows.Add(
                uid,
                part.PartType,
                part.IsNg ? "NG：" + part.NgReason : "OK",
                part.PixelX.ToString("F1"),
                part.PixelY.ToString("F1"),
                part.AngleDeg.ToString("F1"),
                part.RadiusPx > 0 ? part.RadiusPx.ToString("F1") : "",
                part.InnerRadiusPx > 0 ? part.InnerRadiusPx.ToString("F1") : "",
                part.Confidence.ToString("F2"),
                robotX,
                robotY);
            if (part.IsNg)
            {
                _results.Rows[rowIndex].DefaultCellStyle.ForeColor = Color.Red;
            }
        }
    }

    private void Canvas_MouseDown(object? sender, MouseEventArgs e)
    {
        if (!_drawingRoi || e.Button != MouseButtons.Left)
        {
            return;
        }
        if (!TryImagePoint(e.Location, out Point p))
        {
            return;
        }

        _roiStart = p;
        _roiCurrent = p;
        _canvas.Capture = true;
        _canvas.Invalidate();
    }

    private void Canvas_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_drawingRoi || !_canvas.Capture)
        {
            return;
        }
        if (!TryImagePoint(e.Location, out Point p))
        {
            return;
        }

        _roiCurrent = p;
        _canvas.Invalidate();
    }

    private void Canvas_MouseUp(object? sender, MouseEventArgs e)
    {
        if (!_drawingRoi)
        {
            return;
        }

        _canvas.Capture = false;
        if (TryImagePoint(e.Location, out Point p))
        {
            _roiCurrent = p;
        }

        Rectangle rect = ClampRoiToImage(
            NormalizeRoiShape(_roiStart, _roiCurrent));
        _drawingRoi = false;
        _canvas.Cursor = Cursors.Default;

        if (rect.Width < 10 || rect.Height < 10)
        {
            AppendStatus("ROI 太小，请重新框选。");
            return;
        }

        _roi = rect;
        _templateRoi = null;
        _learnedPartType = null;
        _templateDisplayName = null;
        _fileVision?.ClearTemplate();
        _workcell.Templates.Clear();
        string shapeName = _roiShape switch
        {
            RoiShape.Circle => $"圆（半径 {rect.Width / 2} px）",
            RoiShape.Square => $"正方形（边长 {rect.Width} px）",
            _ => $"矩形 {rect.Width}×{rect.Height} px",
        };
        AppendStatus($"ROI 已选：{shapeName} @ ({rect.X},{rect.Y})。点“学习模板”或“检测”。");
        _canvas.Invalidate();
    }

    private void Canvas_Paint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(18, 20, 26));

        int displayWidth = DisplayWidth;
        int displayHeight = DisplayHeight;

        (float scale, float offsetX, float offsetY) = GetTransform();
        g.TranslateTransform(offsetX, offsetY);
        g.ScaleTransform(scale, scale);

        if (_frameBitmap != null)
        {
            // MVS 实拍灰度图
            g.DrawImage(_frameBitmap, new RectangleF(0, 0, displayWidth, displayHeight));
        }
        else
        {
            // Mock 合成画面
            g.FillRectangle(Brushes.White, 0, 0, displayWidth, displayHeight);
            using (var gridPen = new Pen(Color.FromArgb(232, 232, 232)))
            {
                for (int x = 0; x <= displayWidth; x += 100)
                {
                    g.DrawLine(gridPen, x, 0, x, displayHeight);
                }
                for (int y = 0; y <= displayHeight; y += 100)
                {
                    g.DrawLine(gridPen, 0, y, displayWidth, y);
                }
            }

            foreach (DetectedPart part in CurrentParts)
            {
                Color color = PartColor(part.PartType);
                using var fill = new SolidBrush(Color.FromArgb(55, color));
                using var pen = new Pen(color, 3);
                var rect = new RectangleF(
                    (float)part.PixelX - 45, (float)part.PixelY - 45, 90, 90);
                g.FillEllipse(fill, rect);
                g.DrawEllipse(pen, rect);
                g.DrawLine(pen, (float)part.PixelX - 60, (float)part.PixelY,
                    (float)part.PixelX + 60, (float)part.PixelY);
                g.DrawLine(pen, (float)part.PixelX, (float)part.PixelY - 60,
                    (float)part.PixelX, (float)part.PixelY + 60);

                using var font = new Font("Consolas", 16F);
                g.DrawString($"{part.PartType} {part.Confidence:F2}", font, Brushes.Black,
                    (float)part.PixelX - 40, (float)part.PixelY + 50);
            }
        }

        // 检测结果：圆件按真实半径画外圆/内孔，其它工件画固定绿圈。
        float marker = Math.Max(55f, Math.Min(displayWidth, displayHeight) * 0.03f);
        using (var detectedPen = new Pen(Color.LimeGreen, Math.Max(3f, scale * 4)))
        using (var ngPen = new Pen(Color.Red, Math.Max(3f, scale * 4)))
        using (var innerPen = new Pen(Color.Cyan, Math.Max(2f, scale * 3))
        {
            DashStyle = DashStyle.Dash,
        })
        {
            foreach (DetectedPart part in _lastDetections)
            {
                float cx = (float)part.PixelX;
                float cy = (float)part.PixelY;
                Pen pen = part.IsNg ? ngPen : detectedPen;
                if (part.RadiusPx > 1)
                {
                    float r = (float)part.RadiusPx;
                    g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                    if (part.InnerRadiusPx > 1)
                    {
                        float ri = (float)part.InnerRadiusPx;
                        g.DrawEllipse(innerPen, cx - ri, cy - ri, ri * 2, ri * 2);
                    }
                    float cross = Math.Max(6f, Math.Min(20f, r * 0.15f));
                    g.DrawLine(pen, cx - cross, cy, cx + cross, cy);
                    g.DrawLine(pen, cx, cy - cross, cx, cy + cross);
                    if (part.IsNg)
                    {
                        using var font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
                        g.DrawString("NG " + part.NgReason, font, Brushes.Red,
                            cx + r * 0.4f, cy - r - 18f);
                    }
                    continue;
                }

                g.DrawEllipse(pen,
                    cx - marker, cy - marker, marker * 2, marker * 2);
            }
        }

        // ROI：红色虚线（矩形/正方形/圆）
        if (_roi.HasValue)
        {
            using var roiPen = new Pen(Color.Red, Math.Max(2f, scale * 3))
            {
                DashStyle = DashStyle.Dash,
            };
            DrawRoiShape(g, roiPen, _roi.Value, _roiShape);
        }

        // 正在拖动的 ROI：橙色虚线
        if (_drawingRoi)
        {
            Rectangle preview = ClampRoiToImage(
                NormalizeRoiShape(_roiStart, _roiCurrent));
            using var previewPen = new Pen(Color.Orange, Math.Max(2f, scale * 2))
            {
                DashStyle = DashStyle.Dash,
            };
            DrawRoiShape(g, previewPen, preview, _roiShape);
        }

        // 已学习模板：蓝色点线
        if (_templateRoi.HasValue)
        {
            using var templatePen = new Pen(Color.DodgerBlue, Math.Max(2f, scale * 3))
            {
                DashStyle = DashStyle.Dot,
            };
            g.DrawRectangle(templatePen, _templateRoi.Value.X, _templateRoi.Value.Y,
                _templateRoi.Value.Width, _templateRoi.Value.Height);
        }

        g.ResetTransform();

        using var titleFont = new Font("Microsoft YaHei UI", 9F);
        string source = _cameraCombo.SelectedIndex switch
        {
            0 => "Mock 相机画面",
            2 => "图片文件",
            _ => "MVS 相机画面",
        };
        g.DrawString($"{source} {displayWidth}×{displayHeight}",
            titleFont, Brushes.Gainsboro, 10, 10);
        if (_templateRoi.HasValue)
        {
            g.DrawString(
                $"已学习模板：{(_learnedPartType ?? "未知类型")} / " +
                $"{_templateRoi.Value.Width}×{_templateRoi.Value.Height} px",
                titleFont, Brushes.DodgerBlue, 10, 30);
        }
    }

    private int DisplayWidth => _frameBitmap?.Width ?? ImageWidth;
    private int DisplayHeight => _frameBitmap?.Height ?? ImageHeight;

    private (float Scale, float OffsetX, float OffsetY) GetTransform()
    {
        int displayWidth = DisplayWidth;
        int displayHeight = DisplayHeight;
        float scale = Math.Min(
            _canvas.Width / (float)displayWidth,
            _canvas.Height / (float)displayHeight);
        if (scale <= 0)
        {
            scale = 1;
        }
        float offsetX = (_canvas.Width - displayWidth * scale) / 2f;
        float offsetY = (_canvas.Height - displayHeight * scale) / 2f;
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

    private void OnRoiShapeChanged()
    {
        if (_roiShapeCombo.SelectedIndex < 0)
        {
            return;
        }

        _roiShape = (RoiShape)Math.Clamp(_roiShapeCombo.SelectedIndex, 0, 2);
        if (_loadingRoundSettings)
        {
            return;
        }

        _roi = null;
        _templateRoi = null;
        _learnedPartType = null;
        _templateDisplayName = null;
        _roiOnly.Checked = false;
        _fileVision?.ClearTemplate();
        _workcell.Templates.Clear();
        ApplyMvsDetector();
        ScheduleRoundSettingsSave();
        AppendStatus($"ROI 形状已切换为 {_roiShapeCombo.SelectedItem}，请重新框选。");
        _canvas.Invalidate();
    }

    private Rectangle NormalizeRoiShape(Point a, Point b)
    {
        int dx = b.X - a.X;
        int dy = b.Y - a.Y;
        switch (_roiShape)
        {
            case RoiShape.Square:
            {
                int size = Math.Min(Math.Abs(dx), Math.Abs(dy));
                int x = dx >= 0 ? a.X : a.X - size;
                int y = dy >= 0 ? a.Y : a.Y - size;
                return new Rectangle(x, y, size, size);
            }
            case RoiShape.Circle:
            {
                int radius = (int)Math.Round(Math.Sqrt(dx * dx + dy * dy));
                return new Rectangle(
                    a.X - radius, a.Y - radius, radius * 2, radius * 2);
            }
            default:
                return NormalizeRect(a, b);
        }
    }

    private Rectangle ClampRoiToImage(Rectangle rect)
    {
        int width = Math.Max(1, DisplayWidth);
        int height = Math.Max(1, DisplayHeight);

        if (_roiShape == RoiShape.Circle)
        {
            int cx = rect.X + rect.Width / 2;
            int cy = rect.Y + rect.Height / 2;
            int radius = Math.Min(rect.Width, rect.Height) / 2;
            radius = Math.Min(radius, Math.Min(cx, cy));
            radius = Math.Min(radius, Math.Min(width - 1 - cx, height - 1 - cy));
            radius = Math.Max(0, radius);
            return new Rectangle(cx - radius, cy - radius, radius * 2, radius * 2);
        }

        Rectangle clipped = Rectangle.Intersect(
            rect, new Rectangle(0, 0, width, height));
        if (_roiShape == RoiShape.Square)
        {
            int size = Math.Min(clipped.Width, clipped.Height);
            return new Rectangle(clipped.X, clipped.Y, size, size);
        }
        return clipped;
    }

    private bool IsInsideRoi(double x, double y)
    {
        if (!_roi.HasValue)
        {
            return true;
        }

        Rectangle roi = _roi.Value;
        if (_roiShape != RoiShape.Circle)
        {
            return roi.Contains((int)x, (int)y);
        }

        double cx = roi.X + roi.Width / 2.0;
        double cy = roi.Y + roi.Height / 2.0;
        double radius = Math.Min(roi.Width, roi.Height) / 2.0;
        double dx = x - cx;
        double dy = y - cy;
        return dx * dx + dy * dy <= radius * radius;
    }

    private static void DrawRoiShape(
        Graphics g, Pen pen, Rectangle rect, RoiShape shape)
    {
        if (shape == RoiShape.Circle)
        {
            g.DrawEllipse(pen, rect);
        }
        else
        {
            g.DrawRectangle(pen, rect);
        }
    }

    private static Rectangle NormalizeRect(Point a, Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int width = Math.Abs(a.X - b.X);
        int height = Math.Abs(a.Y - b.Y);
        return new Rectangle(x, y, width, height);
    }

    private static NumericUpDown Num(
        decimal value, decimal min, decimal max, int decimals) => new()
    {
        Minimum = min,
        Maximum = max,
        DecimalPlaces = decimals,
        Increment = decimals > 0 ? 0.05m : 1m,
        Value = Math.Clamp(value, min, max),
        Width = 62,
        TextAlign = HorizontalAlignment.Right,
    };

    private static Color PartColor(string partType) => partType switch
    {
        "A" => Color.DodgerBlue,
        "B" => Color.SeaGreen,
        _ => Color.DarkOrange,
    };

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closing = true;
        SaveRoundPartUiSettings(false);
        _roundSettingsTimer.Stop();
        _roundSettingsTimer.Dispose();
        _workcell.WorkflowStarting -= StopPreview;
        _previewTimer.Stop();
        _previewTimer.Dispose();
        _mvsVision?.Dispose();
        _mvsVision = null;
        _workcell.UseMockUpperCamera();
        _frameBitmap?.Dispose();
        _frameBitmap = null;
        base.OnFormClosed(e);
    }

    private static string RoundPartSettingsPath => Path.Combine(
        AppContext.BaseDirectory, "data", "round_part_ui.json");

    private void OnRoundParamChanged()
    {
        ApplyMvsDetector();
        ScheduleRoundSettingsSave();
    }

    private void ScheduleRoundSettingsSave()
    {
        if (_loadingRoundSettings)
        {
            return;
        }

        _roundSettingsTimer.Stop();
        _roundSettingsTimer.Start();
    }

    private void LoadRoundPartUiSettings()
    {
        try
        {
            if (!File.Exists(RoundPartSettingsPath))
            {
                return;
            }

            RoundPartUiSettings? settings = JsonSerializer.Deserialize<RoundPartUiSettings>(
                File.ReadAllText(RoundPartSettingsPath));
            if (settings == null)
            {
                return;
            }

            _loadingRoundSettings = true;
            _geomMinRadius.Value = ClampDecimal(_geomMinRadius, settings.MinRadiusPx);
            _geomMaxRadius.Value = ClampDecimal(_geomMaxRadius, settings.MaxRadiusPx);
            _geomMinCoverage.Value = ClampDecimal(_geomMinCoverage, settings.MinCoverage);
            _geomMaxCount.Value = ClampDecimal(_geomMaxCount, settings.MaxCount);
            _geomShapeMode.SelectedIndex =
                Math.Clamp(settings.ShapeModeIndex, 0, _geomShapeMode.Items.Count - 1);
            _roiShapeCombo.SelectedIndex =
                Math.Clamp(settings.RoiShapeIndex, 0, _roiShapeCombo.Items.Count - 1);
            _detectMode.SelectedIndex =
                Math.Clamp(settings.DetectModeIndex, 0, _detectMode.Items.Count - 1);
            _sizeJudgeEnabled = settings.EnableSizeJudge;
            _sizeNominalOuter = settings.NominalOuterRadiusPx;
            _sizeToleranceOuter = settings.OuterTolerancePx;
            _sizeNominalInner = settings.NominalInnerRadiusPx;
            _sizeToleranceInner = settings.InnerTolerancePx;
        }
        catch
        {
            // 设置文件损坏不影响启动，用默认值。
        }
        finally
        {
            _loadingRoundSettings = false;
        }
    }

    private void ShowSizeJudgeDialog()
    {
        using var dialog = new Form
        {
            Text = "尺寸判定（外径/内孔 ± 公差）",
            Width = 460,
            Height = 360,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            Font = Font,
        };

        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12),
            AutoScroll = true,
        };

        var enable = new CheckBox
        {
            Text = "启用尺寸判定（超出公差判 NG）",
            Checked = _sizeJudgeEnabled,
            AutoSize = true,
        };
        var nominalOuter = Num((decimal)_sizeNominalOuter, 0m, 5000m, 1);
        var toleranceOuter = Num((decimal)_sizeToleranceOuter, 0.1m, 500m, 1);
        var nominalInner = Num((decimal)_sizeNominalInner, 0m, 5000m, 1);
        var toleranceInner = Num((decimal)_sizeToleranceInner, 0.1m, 500m, 1);
        nominalOuter.Width = 100;
        toleranceOuter.Width = 100;
        nominalInner.Width = 100;
        toleranceInner.Width = 100;

        Control Row(string text, Control control)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
            };
            row.Controls.Add(new Label
            {
                Text = text,
                AutoSize = true,
                Margin = new Padding(0, 6, 6, 0),
            });
            row.Controls.Add(control);
            return row;
        }

        var learn = new Button
        {
            Text = "学习当前尺寸（用结果表选中的合格件）",
            AutoSize = true,
        };
        learn.Click += (_, _) =>
        {
            DetectedPart? sample = null;
            if (_results.SelectedRows.Count > 0)
            {
                int index = _results.SelectedRows[0].Index;
                if (index >= 0 && index < _lastDetections.Count)
                {
                    sample = _lastDetections[index];
                }
            }

            if (sample == null)
            {
                var candidates = _lastDetections
                    .Where(p => p.RadiusPx > 0 && !p.IsNg)
                    .OrderBy(p => p.RadiusPx)
                    .ToList();
                if (candidates.Count == 0)
                {
                    MessageBox.Show(this,
                        "请先检测一次，或在结果表里选中一颗合格件。",
                        "学习当前尺寸", MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
                sample = candidates[candidates.Count / 2];
            }

            if (sample.IsNg)
            {
                MessageBox.Show(this,
                    "选中的是 NG 件，请选一颗合格件再学习。",
                    "学习当前尺寸", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            nominalOuter.Value = ClampDecimal(nominalOuter, sample.RadiusPx);
            nominalInner.Value = ClampDecimal(nominalInner, sample.InnerRadiusPx);
            enable.Checked = true;
        };

        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        panel.Controls.Add(enable);
        panel.Controls.Add(Row("标称外径 r：", nominalOuter));
        panel.Controls.Add(Row("外径公差：", toleranceOuter));
        panel.Controls.Add(Row("标称内孔 r：", nominalInner));
        panel.Controls.Add(Row("内孔公差：", toleranceInner));
        panel.Controls.Add(new Label
        {
            Text = "内孔标称填 0 表示不判内孔；单位都是原图像素。",
            AutoSize = true,
            ForeColor = Color.Gray,
        });
        panel.Controls.Add(learn);
        panel.Controls.Add(buttons);
        dialog.Controls.Add(panel);

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _sizeJudgeEnabled = enable.Checked;
        _sizeNominalOuter = (double)nominalOuter.Value;
        _sizeToleranceOuter = (double)toleranceOuter.Value;
        _sizeNominalInner = (double)nominalInner.Value;
        _sizeToleranceInner = (double)toleranceInner.Value;
        SaveRoundPartUiSettings(false);
        ApplyMvsDetector();
        AppendStatus(_sizeJudgeEnabled
            ? $"尺寸判定：外径 {_sizeNominalOuter:F1}±{_sizeToleranceOuter:F1}px，" +
              (_sizeNominalInner > 0
                  ? $"内孔 {_sizeNominalInner:F1}±{_sizeToleranceInner:F1}px。"
                  : "不判内孔。") +
              " 重新检测后生效。"
            : "尺寸判定已关闭。");
    }

    private void SaveRoundPartUiSettings(bool showStatus)
    {
        if (_loadingRoundSettings)
        {
            return;
        }

        try
        {
            var settings = new RoundPartUiSettings
            {
                MinRadiusPx = (int)_geomMinRadius.Value,
                MaxRadiusPx = (int)_geomMaxRadius.Value,
                MinCoverage = (double)_geomMinCoverage.Value,
                MaxCount = (int)_geomMaxCount.Value,
                ShapeModeIndex = _geomShapeMode.SelectedIndex,
                DetectModeIndex = _detectMode.SelectedIndex,
                RoiShapeIndex = _roiShapeCombo.SelectedIndex,
                EnableSizeJudge = _sizeJudgeEnabled,
                NominalOuterRadiusPx = _sizeNominalOuter,
                OuterTolerancePx = _sizeToleranceOuter,
                NominalInnerRadiusPx = _sizeNominalInner,
                InnerTolerancePx = _sizeToleranceInner,
            };

            string? directory = Path.GetDirectoryName(RoundPartSettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(
                RoundPartSettingsPath,
                JsonSerializer.Serialize(settings, new JsonSerializerOptions
                {
                    WriteIndented = true,
                }));

            if (showStatus)
            {
                AppendStatus(
                    $"圆件参数已保存：半径 {settings.MinRadiusPx}~{settings.MaxRadiusPx}px，" +
                    $"覆盖率 {settings.MinCoverage:F2}，个数 {settings.MaxCount}，" +
                    $"{_geomShapeMode.SelectedItem}，ROI {_roiShapeCombo.SelectedItem}。");
            }
        }
        catch (Exception ex)
        {
            if (showStatus)
            {
                AppendStatus("保存圆件参数失败：" + ex.Message);
            }
        }
    }

    public sealed class RoundPartUiSettings
    {
        public RoundPartUiSettings()
        {
        }

        public int MinRadiusPx { get; set; } = 40;
        public int MaxRadiusPx { get; set; } = 400;
        public double MinCoverage { get; set; } = 0.45;
        public int MaxCount { get; set; } = 50;
        public int ShapeModeIndex { get; set; }
        public int DetectModeIndex { get; set; }
        public int RoiShapeIndex { get; set; }
        public bool EnableSizeJudge { get; set; }
        public double NominalOuterRadiusPx { get; set; }
        public double OuterTolerancePx { get; set; } = 8;
        public double NominalInnerRadiusPx { get; set; }
        public double InnerTolerancePx { get; set; } = 8;
    }

    private enum RoiShape
    {
        Rectangle = 0,
        Square = 1,
        Circle = 2,
    }

    private void AppendStatus(string message)
    {
        _status.Text = message;
    }

    /// <summary>
    /// 离线图片“相机”：载入一张照片后，TriggerAndDetect 返回这张图的灰度帧。
    /// 支持 Blob 检测和角度/缩放模板匹配；真机检测仍走 MVS。
    /// </summary>
    private sealed class FileImageVisionSystem : IVisionSystem
    {
        public string Name => "FileImage";
        public bool IsConnected { get; private set; }
        public string? FilePath { get; private set; }
        public byte[]? GrayImage { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        /// <summary>true = 暗物体/亮背景（默认）；false = 亮物体/暗背景。</summary>
        public bool DarkObjectOnLightBackground { get; set; } = true;

        /// <summary>模板灰度图（学习时从 ROI 裁剪；载入模板时来自 .json）。</summary>
        public byte[]? TemplateImage { get; private set; }
        public int TemplateWidth { get; private set; }
        public int TemplateHeight { get; private set; }

        /// <summary>true = 用模板匹配；false = 用 Blob 检测。</summary>
        public bool UseTemplate { get; set; }

        /// <summary>true = 用圆件几何检测（圆环/实心圆）。优先于模板匹配。</summary>
        public bool UseGeometry { get; set; }

        public RoundPartOptions RoundOptions { get; set; } = new();

        public double AngleMinDeg { get; set; } = -180;
        public double AngleMaxDeg { get; set; } = 180;
        public double AngleStepDeg { get; set; } = 15;
        public double ScaleMin { get; set; } = 0.90;
        public double ScaleMax { get; set; } = 1.10;
        public double ScaleStep { get; set; } = 0.10;
        public int MaxMatches { get; set; } = 5;

        public void SetTemplate(Rectangle roi)
        {
            if (GrayImage == null || Width <= 0 || Height <= 0)
            {
                return;
            }

            Rectangle clipped = Rectangle.Intersect(
                roi, new Rectangle(0, 0, Width, Height));
            if (clipped.Width < 4 || clipped.Height < 4)
            {
                return;
            }

            var gray = new byte[clipped.Width * clipped.Height];
            for (int row = 0; row < clipped.Height; ++row)
            {
                Buffer.BlockCopy(
                    GrayImage,
                    (clipped.Y + row) * Width + clipped.X,
                    gray,
                    row * clipped.Width,
                    clipped.Width);
            }
            SetTemplate(gray, clipped.Width, clipped.Height);
        }

        public void SetTemplate(byte[] gray, int width, int height)
        {
            if (width < 4 || height < 4 || gray.Length < width * height)
            {
                return;
            }
            TemplateImage = gray;
            TemplateWidth = width;
            TemplateHeight = height;
        }

        public void ClearTemplate()
        {
            TemplateImage = null;
            TemplateWidth = 0;
            TemplateHeight = 0;
        }

        public OperationResult Connect()
        {
            IsConnected = true;
            return OperationResult.Ok();
        }

        public OperationResult Disconnect()
        {
            IsConnected = false;
            return OperationResult.Ok();
        }

        public OperationResult Load(string path)
        {
            try
            {
                (byte[] gray, int width, int height) = GrayBitmapFactory.FromFile(path);
                GrayImage = gray;
                Width = width;
                Height = height;
                FilePath = path;
                IsConnected = true;
                return OperationResult.Ok();
            }
            catch (Exception ex)
            {
                GrayImage = null;
                Width = 0;
                Height = 0;
                IsConnected = false;
                return OperationResult.Fail($"载入图片失败：{ex.Message}");
            }
        }

        public async Task<OperationResult<VisionFrame>> TriggerAndDetectAsync(
            long frameId,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsConnected || GrayImage == null || Width <= 0 || Height <= 0 ||
                string.IsNullOrEmpty(FilePath))
            {
                return OperationResult<VisionFrame>.Fail("图片文件未载入。");
            }

            try
            {
                // 模板匹配要遍历角度/缩放，放后台线程，避免 UI 卡死。
                IReadOnlyList<DetectedPart> parts = await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (UseGeometry && GrayImage != null)
                    {
                        return RoundPartDetector.Detect(
                            GrayImage, Width, Height, RoundOptions);
                    }
                    return UseTemplate && TemplateImage != null
                        ? SimpleTemplateMatcher.Match(
                            FilePath,
                            TemplateImage,
                            TemplateWidth,
                            TemplateHeight,
                            AngleMinDeg,
                            AngleMaxDeg,
                            AngleStepDeg,
                            ScaleMin,
                            ScaleMax,
                            ScaleStep,
                            MaxMatches)
                        : SimpleBlobDetector.Detect(
                            FilePath, DarkObjectOnLightBackground);
                }, cancellationToken).ConfigureAwait(false);

                var frame = new VisionFrame
                {
                    FrameId = frameId,
                    Timestamp = DateTimeOffset.UtcNow,
                    GrayImage = GrayImage,
                    ImageWidth = Width,
                    ImageHeight = Height,
                    Parts = parts.ToList(),
                };
                return OperationResult<VisionFrame>.Ok(frame);
            }
            catch (OperationCanceledException)
            {
                return OperationResult<VisionFrame>.Fail("图片检测已取消。");
            }
            catch (Exception ex)
            {
                return OperationResult<VisionFrame>.Fail("图片检测失败：" + ex.Message);
            }
        }

        public OperationResult<VisionFrame> TriggerAndDetect(long frameId, TimeSpan timeout)
            => TriggerAndDetectAsync(frameId, timeout).GetAwaiter().GetResult();
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }
}
