using SpiderRobot.Application;
using SpiderRobot.Calibration;
using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.StateMachine;
using SpiderRobot.Vision;
using SpiderRobot.Vision.Mvs;

namespace SpiderRobot.Ui;

/// <summary>
/// 相机-机械标定页（参考《Delta 柔性上料设备使用说明书》V5.0 第 21~28 页）。
///
/// 两块：
///   1) 9 点标定（手动）：示教 左下/右上/印泥 → 逐点“获取图像坐标 + 获取机械坐标”
///      → 添加到图像/机械列表 → 标定及保存；
///   2) 旋转中心标定：记录同一特征在不同 R 角度的点，最小二乘拟合圆心。
///      柔振用机械坐标；飞拍用图像坐标。
///
/// Mock 模式用 MockCalibrationVisionSystem（白底黑圆）和 MotionService，
/// 不需要真实相机/机器人；真机时把相机换成 MVS 即可。
/// 原自动 9/16 点向导保留在“自动标定…”按钮里。
/// </summary>
public sealed class CalibrationPage : Form
{
    private readonly OfflineWorkcell _workcell;

    private readonly ComboBox _cameraCombo = new();
    private readonly NumericUpDown _exposure = Num(5000m, 100m, 200000m, 0);
    private readonly NumericUpDown _gain = Num(0m, 0m, 30m, 1);
    private readonly Button _captureButton = Btn("单帧采集", 92);
    private readonly Button _continuousButton = Btn("连续采集", 92);
    private readonly Button _loadImageButton = Btn("载入图片", 92);
    private readonly Button _fullImageButton = Btn("全图", 62);
    private readonly Button _autoWizardButton = Btn("自动标定…", 100);
    private readonly Label _status = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
    };
    private readonly CalibrationCanvas _canvas = new();
    private readonly SplitContainer _split = new();
    private readonly NumericUpDown _calibrationZ = Num(-50m, -999m, 999m, 2);
    private readonly NumericUpDown _tcpR0 = Num(0m, -360m, 360m, 1);

    // 当前坐标
    private readonly TextBox _imageU = ReadOnlyBox();
    private readonly TextBox _imageV = ReadOnlyBox();
    private readonly TextBox _robotX = ReadOnlyBox();
    private readonly TextBox _robotY = ReadOnlyBox();
    private readonly TextBox _robotZ = ReadOnlyBox();
    private readonly TextBox _robotA = ReadOnlyBox();
    private readonly Label _rotationImage = MirrorLabel();
    private readonly Label _rotationRobot = MirrorLabel();

    // 9 点示教
    private readonly PointRow[] _teachRows =
    {
        new("左下"), new("右上"), new("印泥"),
    };

    // 9 点列表
    private readonly List<(double U, double V)> _imagePoints = new();
    private readonly List<(double X, double Y)> _robotPoints = new();
    private readonly DataGridView _imageGrid = BuildPointGrid("图像", "U", "V");
    private readonly DataGridView _robotGrid = BuildPointGrid("机械", "X", "Y");
    private readonly Label _calibrationSummary = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
    };

    // 旋转中心
    private readonly ComboBox _rotationMode = new();
    private readonly List<RotationCenterPoint> _rotationPoints = new();
    private readonly DataGridView _rotationGrid = new();
    private readonly Label _rotationSummary = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
    };

    private IVisionSystem? _mockCamera;
    private MvsVisionSystem? _mvsCamera;
    private IVisionSystem? _activeCamera;
    private Bitmap? _frameBitmap;
    private byte[]? _lastGray;
    private int _frameWidth;
    private int _frameHeight;
    private long _frameId;
    private bool _capturing;
    private bool _continuous;
    private double _lastMarkerDiameterPx;
    private Point? _clickedImagePoint;
    private Rectangle? _searchRoi;
    private Rectangle? _templateRoi;
    private System.Windows.Forms.Timer? _continuousTimer;
    private CalibrationInfo? _lastCalibration;

    public CalibrationPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Text = "相机-机械标定";
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(235, 237, 240);

        BuildLayout();
        _status.Text = "Mock 模式：先点“单帧采集”，在画面上点选图像点；" +
                       "示教/获取机械坐标后成对添加。";
        FormClosing += (_, _) => StopAndDispose();
    }

    // =====================================================================
    // 布局
    // =====================================================================
    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(6),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        root.Controls.Add(BuildTopBar(), 0, 0);

        _split.Dock = DockStyle.Fill;
        _split.Orientation = Orientation.Vertical;
        root.Controls.Add(_split, 0, 1);

        _split.Panel1.Controls.Add(BuildImageGroup());
        _split.Panel2.Controls.Add(BuildRightTabs());
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            _split.SplitterDistance = Math.Max(360, (int)(_split.Width * 0.60));
        }
        catch
        {
            // 窗口太小时保持默认
        }
    }

    private Control BuildTopBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };

        _cameraCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _cameraCombo.Width = 190;
        _cameraCombo.Items.AddRange(new object[]
        {
            "Mock 标定相机（离线）",
            "MVS 相机（海康）",
        });
        _cameraCombo.SelectedIndex = 0;
        _cameraCombo.SelectedIndexChanged += (_, _) => ResetCamera();

        bar.Controls.Add(new Label
        {
            Text = "相机：", AutoSize = true, Margin = new Padding(4, 8, 2, 0),
        });
        bar.Controls.Add(_cameraCombo);
        bar.Controls.Add(new Label
        {
            Text = "曝光", AutoSize = true, Margin = new Padding(10, 8, 2, 0),
        });
        bar.Controls.Add(_exposure);
        bar.Controls.Add(new Label
        {
            Text = "增益", AutoSize = true, Margin = new Padding(6, 8, 2, 0),
        });
        bar.Controls.Add(_gain);

        _captureButton.Click += async (_, _) => await CaptureAsync();
        _continuousButton.Click += (_, _) => ToggleContinuous();
        _loadImageButton.Click += (_, _) => LoadImageFile();
        _fullImageButton.Click += (_, _) => ShowFullImage();
        _autoWizardButton.Click += (_, _) => ShowAutoWizard();

        bar.Controls.Add(_captureButton);
        bar.Controls.Add(_continuousButton);
        bar.Controls.Add(_loadImageButton);
        bar.Controls.Add(_fullImageButton);
        bar.Controls.Add(_autoWizardButton);
        bar.Controls.Add(_status);
        return bar;
    }

    private Control BuildImageGroup()
    {
        var group = new GroupBox
        {
            Text = "相机画面（点选=自由取点；拖框=搜索区域/定位模板）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        _canvas.Dock = DockStyle.Fill;
        _canvas.ImageClicked += OnImageClicked;
        _canvas.RoiDrawn += OnRoiDrawn;
        layout.Controls.Add(_canvas, 0, 0);

        var hint = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.Gray,
            Text = "Mock：白底黑圆随机器人 XY 移动。真机：MVS 软触发取图。",
            TextAlign = ContentAlignment.MiddleLeft,
        };
        layout.Controls.Add(hint, 0, 1);

        group.Controls.Add(layout);
        return group;
    }

    private Control BuildRightTabs()
    {
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(NewTab("9点标定", BuildNinePointTab()));
        tabs.TabPages.Add(NewTab("旋转中心标定", BuildRotationTab()));
        return tabs;
    }

    private static TabPage NewTab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.FromArgb(235, 237, 240) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    // =====================================================================
    // 9 点标定
    // =====================================================================
    private Control BuildNinePointTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(4),
        };
        root.Controls.Add(BuildCalibrationMetaBar(), 0, 0);
        root.Controls.Add(BuildTeachGroup(), 0, 1);
        root.Controls.Add(BuildCaptureGroup(), 0, 2);
        root.Controls.Add(BuildPointListGroup(), 0, 3);
        scroll.Controls.Add(root);
        return scroll;
    }

    private Control BuildCalibrationMetaBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(2, 4, 2, 4),
        };
        bar.Controls.Add(new Label
        {
            Text = "标定 Z（特征平面）：",
            AutoSize = true,
            Margin = new Padding(2, 6, 2, 0),
        });
        bar.Controls.Add(_calibrationZ);
        bar.Controls.Add(new Label
        {
            Text = "mm；必须等于被检测特征所在平面，不能用 SafeZ。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(4, 6, 16, 0),
        });
        bar.Controls.Add(new Label
        {
            Text = "上相机（固定俯拍白板）用本页 9 点；下相机用“旋转中心标定”页的图像坐标模式。",
            AutoSize = true,
            ForeColor = Color.DarkBlue,
            Margin = new Padding(4, 6, 0, 0),
        });
        return bar;
    }

    private GroupBox BuildTeachGroup()
    {
        var group = new GroupBox
        {
            Text = "定位点示教（左下 / 右上 / 印泥）",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(6),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 8,
            RowCount = 4,
            Padding = new Padding(4),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        for (int i = 0; i < 4; ++i)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
        }
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 8));

        string[] headers = { "点位", "X", "Y", "Z", "A", "操作", "移动", "" };
        for (int i = 0; i < headers.Length; ++i)
        {
            grid.Controls.Add(new Label
            {
                Text = headers[i],
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(2, 2, 0, 2),
            }, i, 0);
        }

        for (int i = 0; i < _teachRows.Length; ++i)
        {
            PointRow row = _teachRows[i];
            int gridRow = i + 1;
            grid.Controls.Add(new Label
            {
                Text = row.Name,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.DimGray,
            }, 0, gridRow);
            grid.Controls.Add(row.X, 1, gridRow);
            grid.Controls.Add(row.Y, 2, gridRow);
            grid.Controls.Add(row.Z, 3, gridRow);
            grid.Controls.Add(row.A, 4, gridRow);

            var teach = Btn("示教", 54);
            teach.Click += (_, _) => TeachRow(row);
            grid.Controls.Add(teach, 5, gridRow);

            var move = Btn("到该点", 70);
            move.Click += (_, _) => MoveToRow(row);
            grid.Controls.Add(move, 6, gridRow);
        }

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildCaptureGroup()
    {
        var group = new GroupBox
        {
            Text = "当前坐标采集",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(6),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 154,
            ColumnCount = 6,
            RowCount = 4,
            Padding = new Padding(4),
        };
        for (int i = 0; i < 6; ++i)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16.6f));
        }
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        var imageLabel = new Label
        {
            Text = "图像坐标 U/V：", AutoSize = true, Anchor = AnchorStyles.Left,
        };
        grid.Controls.Add(imageLabel, 0, 0);
        grid.SetColumnSpan(imageLabel, 2);
        grid.Controls.Add(_imageU, 2, 0);
        grid.Controls.Add(_imageV, 3, 0);

        var robotLabel = new Label
        {
            Text = "机械坐标 X/Y/Z/A：", AutoSize = true, Anchor = AnchorStyles.Left,
        };
        grid.Controls.Add(robotLabel, 0, 1);
        grid.SetColumnSpan(robotLabel, 2);
        grid.Controls.Add(_robotX, 2, 1);
        grid.Controls.Add(_robotY, 3, 1);
        grid.Controls.Add(_robotZ, 4, 1);
        grid.Controls.Add(_robotA, 5, 1);

        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 2,
            Margin = new Padding(0, 2, 0, 0),
        };
        for (int i = 0; i < 4; ++i)
        {
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        }
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        var getImage = Btn("获取图像坐标", 0);
        getImage.Dock = DockStyle.Fill;
        getImage.Click += (_, _) => ExtractImagePoint();
        var getRobot = Btn("获取机械坐标", 0);
        getRobot.Dock = DockStyle.Fill;
        getRobot.Click += (_, _) => ReadRobotPosition();
        var search = Btn("设置搜索区域", 0);
        search.Dock = DockStyle.Fill;
        search.Click += (_, _) => BeginDraw(CalibrationCanvas.DrawMode.Search);
        var template = Btn("设置定位模板", 0);
        template.Dock = DockStyle.Fill;
        template.Click += (_, _) => BeginDraw(CalibrationCanvas.DrawMode.Template);
        var freePick = Btn("自由取点", 0);
        freePick.Dock = DockStyle.Fill;
        freePick.Click += (_, _) => BeginDraw(CalibrationCanvas.DrawMode.Pick);
        var addImage = Btn("添加图像坐标", 0);
        addImage.Dock = DockStyle.Fill;
        addImage.Click += (_, _) => AddImagePoint();
        var addRobot = Btn("添加机械坐标", 0);
        addRobot.Dock = DockStyle.Fill;
        addRobot.Click += (_, _) => AddRobotPoint();
        var addPair = Btn("添加一对", 0);
        addPair.Dock = DockStyle.Fill;
        addPair.Click += (_, _) => AddPair();

        actions.Controls.Add(getImage, 0, 0);
        actions.Controls.Add(getRobot, 1, 0);
        actions.Controls.Add(search, 2, 0);
        actions.Controls.Add(template, 3, 0);
        actions.Controls.Add(freePick, 0, 1);
        actions.Controls.Add(addImage, 1, 1);
        actions.Controls.Add(addRobot, 2, 1);
        actions.Controls.Add(addPair, 3, 1);
        grid.Controls.Add(actions, 0, 2);
        grid.SetColumnSpan(actions, 6);

        var hint = new Label
        {
            Text = "提示：先采集/点选图像坐标，再获取机械坐标，最后“添加一对”。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(2, 2, 0, 0),
        };
        grid.Controls.Add(hint, 0, 3);
        grid.SetColumnSpan(hint, 6);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildPointListGroup()
    {
        var group = new GroupBox
        {
            Text = "标定列表（图像列表与机械列表按序号一一对应）",
            Dock = DockStyle.Top,
            Height = 330,
            Padding = new Padding(6),
        };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        var imageGroup = new GroupBox
        {
            Text = "图像坐标列表",
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
        };
        imageGroup.Controls.Add(_imageGrid);
        var robotGroup = new GroupBox
        {
            Text = "机械坐标列表",
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
        };
        robotGroup.Controls.Add(_robotGrid);
        root.Controls.Add(imageGroup, 0, 0);
        root.Controls.Add(robotGroup, 1, 0);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        var deleteImage = Btn("删除图像选中", 108);
        deleteImage.Click += (_, _) => DeleteSelected(_imageGrid, _imagePoints.Count,
            index => _imagePoints.RemoveAt(index));
        var deleteRobot = Btn("删除机械选中", 108);
        deleteRobot.Click += (_, _) => DeleteSelected(_robotGrid, _robotPoints.Count,
            index => _robotPoints.RemoveAt(index));
        var clear = Btn("全部删除", 82);
        clear.Click += (_, _) => ClearPoints();
        var calibrate = Btn("标定及保存…", 116);
        calibrate.Click += (_, _) => CalibrateAndSave();

        actions.Controls.Add(deleteImage);
        actions.Controls.Add(deleteRobot);
        actions.Controls.Add(clear);
        actions.Controls.Add(calibrate);
        root.Controls.Add(actions, 0, 1);
        root.SetColumnSpan(actions, 2);

        _calibrationSummary.Text = "";
        root.Controls.Add(_calibrationSummary, 0, 2);
        root.SetColumnSpan(_calibrationSummary, 2);

        group.Controls.Add(root);
        return group;
    }

    private static DataGridView BuildPointGrid(string kind, string xName, string yName)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 8.5F),
        };
        grid.Columns.Add("index", "序号");
        grid.Columns.Add("x", xName);
        grid.Columns.Add("y", yName);
        grid.Columns.Add("kind", "类型");
        return grid;
    }

    // =====================================================================
    // 旋转中心
    // =====================================================================
    private Control BuildRotationTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(4),
        };
        root.Controls.Add(BuildRotationTopGroup(), 0, 0);
        root.Controls.Add(BuildRotationListGroup(), 0, 1);
        scroll.Controls.Add(root);
        return scroll;
    }

    private GroupBox BuildRotationTopGroup()
    {
        var group = new GroupBox
        {
            Text = "旋转中心采样",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(6),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 5,
            Padding = new Padding(4),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));

        _rotationMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _rotationMode.Items.AddRange(new object[]
        {
            "机械坐标（旧柔振/备用）",
            "图像坐标（下相机/推荐）",
        });
        _rotationMode.SelectedIndex = 0;
        _rotationMode.SelectedIndexChanged += (_, _) =>
        {
            _rotationPoints.Clear();
            _rotationGrid.Rows.Clear();
            _rotationSummary.Text = "";
            UpdateRotationHint();
        };
        grid.Controls.Add(new Label
        {
            Text = "类型：", AutoSize = true, Anchor = AnchorStyles.Left,
        }, 0, 0);
        grid.Controls.Add(_rotationMode, 1, 0);
        grid.SetColumnSpan(_rotationMode, 3);

        grid.Controls.Add(new Label
        {
            Text = "当前图像 U/V：", AutoSize = true, Anchor = AnchorStyles.Left,
        }, 0, 1);
        grid.Controls.Add(_rotationImage, 1, 1);
        var getImage = Btn("获取图像坐标", 108);
        getImage.Click += (_, _) => ExtractImagePoint();
        grid.Controls.Add(getImage, 2, 1);
        var addRotation = Btn("添加到旋转中心", 120);
        addRotation.Click += (_, _) => AddRotationPoint();
        grid.Controls.Add(addRotation, 3, 1);

        grid.Controls.Add(new Label
        {
            Text = "当前机械 X/Y/Z/A：", AutoSize = true, Anchor = AnchorStyles.Left,
        }, 0, 2);
        grid.Controls.Add(_rotationRobot, 1, 2);
        var getRobot = Btn("获取机械坐标", 108);
        getRobot.Click += (_, _) => ReadRobotPosition();
        grid.Controls.Add(getRobot, 2, 2);
        var jogR = Btn("R +90°", 88);
        jogR.Click += (_, _) => RotateNinety();
        grid.Controls.Add(jogR, 3, 2);

        var demo = Btn("Mock 演示 4 点", 120);
        demo.Click += (_, _) => MockRotationDemo();
        grid.Controls.Add(demo, 0, 3);

        var calculate = Btn("计算旋转中心", 110);
        calculate.Click += (_, _) => CalculateRotation();
        grid.Controls.Add(calculate, 1, 3);

        var save = Btn("保存旋转中心…", 120);
        save.Click += (_, _) => SaveRotationCenter();
        grid.Controls.Add(save, 2, 3);
        grid.SetColumnSpan(save, 2);

        grid.Controls.Add(new Label
        {
            Text = "TCP R0：", AutoSize = true, Anchor = AnchorStyles.Left,
        }, 0, 4);
        grid.Controls.Add(_tcpR0, 1, 4);
        var constrained = Btn("受约束 TCP 计算", 130);
        constrained.Click += (_, _) => CalculateConstrainedTcp();
        grid.Controls.Add(constrained, 2, 4);
        grid.SetColumnSpan(constrained, 2);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildRotationListGroup()
    {
        var group = new GroupBox
        {
            Text = "旋转中心采样列表",
            Dock = DockStyle.Top,
            Height = 330,
            Padding = new Padding(6),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        _rotationGrid.Dock = DockStyle.Fill;
        _rotationGrid.ReadOnly = true;
        _rotationGrid.AllowUserToAddRows = false;
        _rotationGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _rotationGrid.RowHeadersVisible = false;
        _rotationGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _rotationGrid.BackgroundColor = Color.White;
        _rotationGrid.Font = new Font("Microsoft YaHei UI", 8.5F);
        _rotationGrid.Columns.Add("index", "序号");
        _rotationGrid.Columns.Add("x", "坐标 X / U");
        _rotationGrid.Columns.Add("y", "坐标 Y / V");
        _rotationGrid.Columns.Add("a", "角度 A");
        layout.Controls.Add(_rotationGrid, 0, 0);

        _rotationSummary.Dock = DockStyle.Fill;
        _rotationSummary.Text = "";
        layout.Controls.Add(_rotationSummary, 0, 1);

        var hint = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.Gray,
            Text = "图像坐标（下相机，推荐）：转动 R，记录同一特征在图像中的位置；" +
                   "机械坐标（旧柔振/备用）：0/90/180/270 度时移动 XY 使吸嘴中心与参考点重合。至少 3 点。",
        };
        layout.Controls.Add(hint, 0, 2);

        group.Controls.Add(layout);
        return group;
    }

    // =====================================================================
    // 相机采集
    // =====================================================================
    private async Task EnsureCameraAsync()
    {
        if (_activeCamera != null)
        {
            return;
        }

        if (_cameraCombo.SelectedIndex == 0)
        {
            _mockCamera = new MockCalibrationVisionSystem(
                () =>
                {
                    OperationResult<double[]> p = _workcell.Motion.ReadPosition();
                    return p.Success ? (p.Value![0], p.Value[1]) : (0.0, 0.0);
                },
                seed: Environment.TickCount);
            OperationResult connected = _mockCamera.Connect();
            if (!connected.Success)
            {
                throw new InvalidOperationException("Mock 相机连接失败：" + connected.Error);
            }
            _activeCamera = _mockCamera;
            return;
        }

        var mvs = new MvsVisionSystem(new MvsCameraOptions
        {
            SoftwareTrigger = true,
            ExposureTimeUs = (int)_exposure.Value,
            TimeoutMs = 3000,
        });
        OperationResult result = await Task.Run(() => mvs.Connect());
        if (!result.Success)
        {
            mvs.Dispose();
            throw new InvalidOperationException("MVS 连接失败：" + result.Error);
        }
        _mvsCamera = mvs;
        _activeCamera = mvs;
    }

    private async Task CaptureAsync()
    {
        if (_capturing)
        {
            return;
        }

        _capturing = true;
        try
        {
            await EnsureCameraAsync();
            OperationResult<VisionFrame> result =
                await _activeCamera!.TriggerAndDetectAsync(++_frameId, TimeSpan.FromSeconds(3));
            if (!result.Success)
            {
                _status.Text = "取图失败：" + result.Error;
                return;
            }

            VisionFrame frame = result.Value!;
            if (frame.GrayImage == null || frame.ImageWidth <= 0 || frame.ImageHeight <= 0)
            {
                _status.Text = "取图成功，但没有灰度图数据。";
                return;
            }

            _lastGray = frame.GrayImage;
            _frameWidth = frame.ImageWidth;
            _frameHeight = frame.ImageHeight;

            _frameBitmap = GrayBitmapFactory.FromGray(
                frame.GrayImage, frame.ImageWidth, frame.ImageHeight);
            _canvas.SetFrame(_frameBitmap);
            _status.Text =
                $"已取图 {frame.ImageWidth}×{frame.ImageHeight}（帧号 {frame.FrameId}）。";
        }
        catch (Exception ex)
        {
            _status.Text = "取图异常：" + ex.Message;
        }
        finally
        {
            _capturing = false;
        }
    }

    private void ToggleContinuous()
    {
        _continuous = !_continuous;
        if (_continuous)
        {
            _continuousTimer ??= new System.Windows.Forms.Timer { Interval = 400 };
            _continuousTimer.Tick -= OnContinuousTick;
            _continuousTimer.Tick += OnContinuousTick;
            _continuousTimer.Start();
            _continuousButton.Text = "停止连续";
        }
        else
        {
            _continuousTimer?.Stop();
            _continuousButton.Text = "连续采集";
        }
    }

    private async void OnContinuousTick(object? sender, EventArgs e)
    {
        await CaptureAsync();
    }

    private void LoadImageFile()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            using var source = new Bitmap(dialog.FileName);
            int width = source.Width;
            int height = source.Height;
            var gray = new byte[width * height];

            using var bitmap = new Bitmap(
                width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.DrawImage(source, 0, 0, width, height);
            }

            System.Drawing.Imaging.BitmapData data = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[data.Stride];
                for (int y = 0; y < height; ++y)
                {
                    System.Runtime.InteropServices.Marshal.Copy(
                        IntPtr.Add(data.Scan0, y * data.Stride),
                        row, 0, data.Stride);
                    for (int x = 0; x < width; ++x)
                    {
                        int offset = x * 4;
                        byte b = row[offset];
                        byte g = row[offset + 1];
                        byte r = row[offset + 2];
                        gray[y * width + x] = (byte)((r * 299 + g * 587 + b * 114) / 1000);
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            _lastGray = gray;
            _frameWidth = width;
            _frameHeight = height;
            _frameBitmap = GrayBitmapFactory.FromGray(gray, width, height);
            _canvas.SetFrame(_frameBitmap);
            _status.Text = $"已载入图片 {width}×{height}。";
        }
        catch (Exception ex)
        {
            _status.Text = "载入图片失败：" + ex.Message;
        }
    }

    private void ShowFullImage()
    {
        _searchRoi = null;
        _templateRoi = null;
        _canvas.SearchRoi = null;
        _canvas.TemplateRoi = null;
        _canvas.Invalidate();
        _status.Text = "已恢复全图显示（搜索区域/模板框已清除）。";
    }

    private void ResetCamera()
    {
        StopContinuous();
        _mvsCamera?.Dispose();
        _mvsCamera = null;
        _mockCamera?.Disconnect();
        _mockCamera = null;
        _activeCamera = null;
        _status.Text = "相机已切换，请重新采集。";
    }

    private void StopContinuous()
    {
        _continuous = false;
        _continuousTimer?.Stop();
        _continuousButton.Text = "连续采集";
    }

    // =====================================================================
    // 坐标/示教
    // =====================================================================
    private void OnImageClicked(Point imagePoint)
    {
        _clickedImagePoint = imagePoint;
        SetImagePoint(imagePoint.X, imagePoint.Y);
        _canvas.Cursor = Cursors.Default;
        _status.Text = $"自由取点：U {imagePoint.X}，V {imagePoint.Y}。";
    }

    private void OnRoiDrawn(Rectangle rect, CalibrationCanvas.DrawMode mode)
    {
        if (mode == CalibrationCanvas.DrawMode.Search)
        {
            _searchRoi = rect;
            _canvas.SearchRoi = rect;
            _status.Text = $"搜索区域：{rect.Width}×{rect.Height} @ ({rect.X},{rect.Y})。";
        }
        else
        {
            _templateRoi = rect;
            _canvas.TemplateRoi = rect;
            _status.Text = $"定位模板：{rect.Width}×{rect.Height} @ ({rect.X},{rect.Y})" +
                           "（Mock 用提圆心；真机模板匹配待视觉升级）。";
        }
        _canvas.Invalidate();
    }

    private void ExtractImagePoint()
    {
        if (_lastGray == null)
        {
            _status.Text = "请先采集或载入图片。";
            return;
        }

        try
        {
            var extractor = new CircleCenterExtractor();
            var options = new CircleExtractionOptions();
            Rectangle roi = _searchRoi ?? new Rectangle(0, 0, _frameWidth, _frameHeight);
            roi = Rectangle.Intersect(roi, new Rectangle(0, 0, _frameWidth, _frameHeight));
            if (roi.Width < 8 || roi.Height < 8)
            {
                _status.Text = "搜索区域太小。";
                return;
            }

            byte[] cropped = CropGray(_lastGray, _frameWidth, roi);
            OperationResult<CircleDetection> result = extractor.Extract(
                cropped, roi.Width, roi.Height, options);
            if (result.Success)
            {
                double u = roi.X + result.Value!.PixelX;
                double v = roi.Y + result.Value.PixelY;
                _lastMarkerDiameterPx = 2.0 * Math.Sqrt(result.Value.Area / Math.PI);
                SetImagePoint(u, v);
                _status.Text =
                    $"提圆心：U {u:F2}，V {v:F2}（面积 {result.Value.Area:F0}）。";
                return;
            }

            if (_clickedImagePoint.HasValue)
            {
                SetImagePoint(_clickedImagePoint.Value.X, _clickedImagePoint.Value.Y);
                _status.Text = "提圆心失败，已使用自由取点。" + result.Error;
            }
            else
            {
                _status.Text = "提圆心失败：" + result.Error;
            }
        }
        catch (Exception ex)
        {
            _status.Text = "提圆心异常：" + ex.Message;
        }
    }

    private void SetImagePoint(double u, double v)
    {
        _imageU.Text = u.ToString("F2");
        _imageV.Text = v.ToString("F2");
        _rotationImage.Text = $"U {u:F2}   V {v:F2}";
        _canvas.Marker = new PointF((float)u, (float)v);
        _canvas.Invalidate();
    }

    private void ReadRobotPosition()
    {
        OperationResult<double[]> result = _workcell.Motion.ReadPosition();
        if (!result.Success)
        {
            _status.Text = "读取机械坐标失败：" + result.Error;
            return;
        }
        double[] p = result.Value!;
        _robotX.Text = p[0].ToString("F2");
        _robotY.Text = p[1].ToString("F2");
        _robotZ.Text = p[2].ToString("F2");
        _robotA.Text = p[3].ToString("F2");
        _rotationRobot.Text =
            $"X {p[0]:F2}  Y {p[1]:F2}  Z {p[2]:F2}  A {p[3]:F2}";
        _status.Text =
            $"机械坐标：X {p[0]:F2} Y {p[1]:F2} Z {p[2]:F2} A {p[3]:F2}。";
    }

    private void TeachRow(PointRow row)
    {
        OperationResult<double[]> result = _workcell.Motion.ReadPosition();
        if (!result.Success)
        {
            _status.Text = "读取当前位置失败：" + result.Error;
            return;
        }
        double[] p = result.Value!;
        row.X.Value = Clamp(row.X, p[0]);
        row.Y.Value = Clamp(row.Y, p[1]);
        row.Z.Value = Clamp(row.Z, p[2]);
        row.A.Value = Clamp(row.A, p[3]);
        _status.Text = $"{row.Name} 已示教：X {p[0]:F2} Y {p[1]:F2} Z {p[2]:F2} A {p[3]:F2}。";
    }

    private void MoveToRow(PointRow row)
    {
        if (_workcell.Motion.State != CellState.Idle)
        {
            _status.Text = "请先连接并回零，且当前空闲。";
            return;
        }
        var point = new RobotPoint
        {
            Name = row.Name,
            X = (double)row.X.Value,
            Y = (double)row.Y.Value,
            Z = (double)row.Z.Value,
            R = (double)row.A.Value,
            Speed = 300,
            Accel = 3000,
            SafeZ = 10,
        };
        OperationResult result = _workcell.Motion.MoveTo(point);
        _status.Text = result.Success
            ? $"已移动到 {row.Name}。"
            : $"移动 {row.Name} 失败：{result.Error}";
    }

    private void AddImagePoint()
    {
        if (!TryRead(_imageU, out double u) || !TryRead(_imageV, out double v))
        {
            _status.Text = "请先获取或点选图像坐标。";
            return;
        }
        _imagePoints.Add((u, v));
        _imageGrid.Rows.Add(_imagePoints.Count, u.ToString("F2"), v.ToString("F2"), "图像");
        _status.Text = $"已添加图像坐标 #{_imagePoints.Count}：U {u:F2} V {v:F2}。";
    }

    private void AddRobotPoint()
    {
        if (!TryRead(_robotX, out double x) || !TryRead(_robotY, out double y))
        {
            _status.Text = "请先获取机械坐标。";
            return;
        }
        _robotPoints.Add((x, y));
        _robotGrid.Rows.Add(_robotPoints.Count, x.ToString("F2"), y.ToString("F2"), "机械");
        _status.Text = $"已添加机械坐标 #{_robotPoints.Count}：X {x:F2} Y {y:F2}。";
    }

    private void AddPair()
    {
        if (!TryRead(_imageU, out double u) || !TryRead(_imageV, out double v) ||
            !TryRead(_robotX, out double x) || !TryRead(_robotY, out double y))
        {
            _status.Text = "请先获取图像坐标和机械坐标，再添加一对。";
            return;
        }

        _imagePoints.Add((u, v));
        _robotPoints.Add((x, y));
        _imageGrid.Rows.Add(_imagePoints.Count, u.ToString("F2"), v.ToString("F2"), "图像");
        _robotGrid.Rows.Add(_robotPoints.Count, x.ToString("F2"), y.ToString("F2"), "机械");
        _status.Text =
            $"已添加第 {_imagePoints.Count} 对：图像({u:F2},{v:F2}) ↔ 机械({x:F2},{y:F2})。";
    }

    private void DeleteSelected(
        DataGridView grid, int count, Action<int> remove)
    {
        if (grid.SelectedRows.Count == 0)
        {
            _status.Text = "请先在列表中选择要删除的行。";
            return;
        }
        int index = grid.SelectedRows[0].Index;
        if (index < 0 || index >= count)
        {
            return;
        }
        remove(index);
        RebuildPointGrids();
    }

    private void RebuildPointGrids()
    {
        _imageGrid.Rows.Clear();
        _robotGrid.Rows.Clear();
        for (int i = 0; i < _imagePoints.Count; ++i)
        {
            (double u, double v) = _imagePoints[i];
            _imageGrid.Rows.Add(i + 1, u.ToString("F2"), v.ToString("F2"), "图像");
        }
        for (int i = 0; i < _robotPoints.Count; ++i)
        {
            (double x, double y) = _robotPoints[i];
            _robotGrid.Rows.Add(i + 1, x.ToString("F2"), y.ToString("F2"), "机械");
        }
    }

    private void ClearPoints()
    {
        _imagePoints.Clear();
        _robotPoints.Clear();
        _imageGrid.Rows.Clear();
        _robotGrid.Rows.Clear();
        _calibrationSummary.Text = "";
        _status.Text = "标定列表已清空。";
    }

    private OperationResult<CalibrationInfo> CalibrateFromLists()
    {
        if (_imagePoints.Count != _robotPoints.Count)
        {
            string message =
                $"图像列表 {_imagePoints.Count} 个、机械列表 {_robotPoints.Count} 个，数量不一致。";
            _status.Text = message;
            return OperationResult<CalibrationInfo>.Fail(message);
        }
        if (_imagePoints.Count < 4)
        {
            const string message = "至少需要 4 对点（工业 9 点标定建议 9 对）。";
            _status.Text = message;
            return OperationResult<CalibrationInfo>.Fail(message);
        }

        var pairs = new List<CalibrationPointPair>();
        for (int i = 0; i < _imagePoints.Count; ++i)
        {
            pairs.Add(new CalibrationPointPair
            {
                PixelX = _imagePoints[i].U,
                PixelY = _imagePoints[i].V,
                RobotX = _robotPoints[i].X,
                RobotY = _robotPoints[i].Y,
            });
        }

        OperationResult<CalibrationInfo> result = _workcell.Calibration.Calibrate(pairs);
        if (!result.Success)
        {
            _status.Text = "标定失败：" + result.Error;
            return result;
        }

        _lastCalibration = result.Value;
        CalibrationInfo info = _lastCalibration!;
        info.CameraSerial = _cameraCombo.SelectedIndex == 0
            ? "MockCalibrationCamera"
            : (_mvsCamera?.Name ?? "MVS");
        info.CameraModel = info.CameraSerial;
        info.PixelFormat = "Mono8";
        info.Binning = 1;
        info.CalibrationZ = (double)_calibrationZ.Value;
        info.R0Deg = TryRead(_robotA, out double r0) ? r0 : 0;
        info.ImageWidth = _frameWidth;
        info.ImageHeight = _frameHeight;
        info.RoiX = _searchRoi?.X ?? 0;
        info.RoiY = _searchRoi?.Y ?? 0;
        info.RoiWidth = _searchRoi?.Width ?? _frameWidth;
        info.RoiHeight = _searchRoi?.Height ?? _frameHeight;
        info.MarkerDiameterPx = _lastMarkerDiameterPx;

        _calibrationSummary.Text =
            $"拟合 {_lastCalibration!.PointCount} 点，RMS {_lastCalibration.RmsError:F4} mm，" +
            $"Max {_lastCalibration.MaxError:F4} mm。";
        _status.Text = "标定成功，请保存标定文件。";
        return result;
    }

    private void CalibrateAndSave()
    {
        OperationResult<CalibrationInfo> result = CalibrateFromLists();
        if (!result.Success)
        {
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "标定文件 (*.json)|*.json",
            FileName = $"calibration_{DateTime.Now:yyyyMMdd_HHmmss}.json",
            InitialDirectory = Path.Combine(AppContext.BaseDirectory, "data"),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        OperationResult save = _workcell.Calibration.Save(dialog.FileName);
        _status.Text = save.Success
            ? "标定文件已保存：" + dialog.FileName
            : "保存失败：" + save.Error;
    }

    // =====================================================================
    // 旋转中心
    // =====================================================================
    private void AddRotationPoint()
    {
        bool imageMode = _rotationMode.SelectedIndex == 1;
        double x, y, angle;
        if (!TryRead(_robotA, out angle))
        {
            _status.Text = "请先获取机械坐标（含 A 角度）。";
            return;
        }

        double flangeX, flangeY;
        if (imageMode)
        {
            if (!TryRead(_imageU, out x) || !TryRead(_imageV, out y))
            {
                _status.Text = "飞拍旋转中心需要图像坐标。";
                return;
            }
            if (!TryRead(_robotX, out flangeX) || !TryRead(_robotY, out flangeY))
            {
                _status.Text = "飞拍旋转中心需要同时获取法兰机械坐标。";
                return;
            }
        }
        else
        {
            if (!TryRead(_robotX, out x) || !TryRead(_robotY, out y))
            {
                _status.Text = "柔振旋转中心需要机械坐标。";
                return;
            }
            flangeX = x;
            flangeY = y;
        }

        _rotationPoints.Add(new RotationCenterPoint
        {
            X = x, Y = y, AngleDeg = angle,
            FlangeX = flangeX, FlangeY = flangeY,
            IsImagePoint = imageMode,
        });
        _rotationGrid.Rows.Add(
            _rotationPoints.Count, x.ToString("F2"), y.ToString("F2"), angle.ToString("F1"));
        _status.Text =
            $"已添加旋转中心点 #{_rotationPoints.Count}：({x:F2},{y:F2}) A {angle:F1}°。";
    }

    private void RotateNinety()
    {
        if (_workcell.Motion.State != CellState.Idle)
        {
            _status.Text = "请先连接并回零，且当前空闲。";
            return;
        }
        OperationResult result = _workcell.Motion.Jog(3, 90, 30);
        _status.Text = result.Success
            ? "R 已 +90°，请移动 XY 对准参考点后记录。"
            : "R +90° 失败：" + result.Error;
        ReadRobotPosition();
    }

    private void MockRotationDemo()
    {
        _rotationPoints.Clear();
        _rotationGrid.Rows.Clear();

        if (_rotationMode.SelectedIndex == 0)
        {
            if (_workcell.Motion.State != CellState.Idle)
            {
                _status.Text = "Mock 演示需要先连接并回零。";
                return;
            }

            double centerX = 0, centerY = 0, radius = 30;
            for (int i = 0; i < 4; ++i)
            {
                double angle = i * 90.0;
                double radians = angle * Math.PI / 180.0;
                var point = new RobotPoint
                {
                    Name = $"RotationDemo{i + 1}",
                    X = centerX + radius * Math.Cos(radians),
                    Y = centerY + radius * Math.Sin(radians),
                    Z = -50,
                    R = angle,
                    Speed = 300,
                    Accel = 3000,
                    SafeZ = 10,
                };
                OperationResult moved = _workcell.Motion.MoveTo(point);
                if (!moved.Success)
                {
                    _status.Text = "Mock 演示运动失败：" + moved.Error;
                    return;
                }
                _rotationPoints.Add(new RotationCenterPoint
                {
                    X = point.X, Y = point.Y, AngleDeg = angle,
                    FlangeX = point.X, FlangeY = point.Y,
                    IsImagePoint = false,
                });
                _rotationGrid.Rows.Add(
                    _rotationPoints.Count, point.X.ToString("F2"),
                    point.Y.ToString("F2"), angle.ToString("F1"));
            }
            ReadRobotPosition();
            _status.Text = "Mock 柔振旋转中心 4 点已采（圆心应在 0,0，半径 30）。";
        }
        else
        {
            ReadRobotPosition();
            double centerX = (_frameWidth > 0 ? _frameWidth : 1000) / 2.0;
            double centerY = (_frameHeight > 0 ? _frameHeight : 700) / 2.0;

            if (_workcell.Calibration.Info is CalibrationInfo calib)
            {
                // 飞拍模拟：在机械坐标里画圆，再用 H 反算图像点，
                // 这样 H(图像点) 重新换算回来就是 p = F + Rot(R)·d。
                (double flangeX, double flangeY) = calib.PixelToRobot(centerX, centerY);
                const double radiusMm = 30;
                for (int i = 0; i < 4; ++i)
                {
                    double angle = i * 90.0;
                    double radians = angle * Math.PI / 180.0;
                    double robotMarkerX = flangeX + radiusMm * Math.Cos(radians);
                    double robotMarkerY = flangeY + radiusMm * Math.Sin(radians);
                    (double u, double v) = calib.RobotToPixel(robotMarkerX, robotMarkerY);
                    _rotationPoints.Add(new RotationCenterPoint
                    {
                        X = u, Y = v, AngleDeg = angle,
                        FlangeX = flangeX, FlangeY = flangeY,
                        IsImagePoint = true,
                    });
                    _rotationGrid.Rows.Add(
                        _rotationPoints.Count, u.ToString("F2"), v.ToString("F2"),
                        angle.ToString("F1"));
                }
                (double markerU, double markerV) = calib.RobotToPixel(
                    flangeX + radiusMm, flangeY);
                SetImagePoint(markerU, markerV);
                _status.Text =
                    $"Mock 飞拍旋转中心 4 点已采（法兰基准 {flangeX:F1},{flangeY:F1}，" +
                    $"半径 {radiusMm}mm）。";
            }
            else
            {
                // 没有 9 点标定时只能做图像圆演示，不能算受约束 TCP。
                double flangeX = TryRead(_robotX, out double fx) ? fx : 0;
                double flangeY = TryRead(_robotY, out double fy) ? fy : 0;
                const double radiusPx = 120;
                for (int i = 0; i < 4; ++i)
                {
                    double angle = i * 90.0;
                    double radians = angle * Math.PI / 180.0;
                    double u = centerX + radiusPx * Math.Cos(radians);
                    double v = centerY + radiusPx * Math.Sin(radians);
                    _rotationPoints.Add(new RotationCenterPoint
                    {
                        X = u, Y = v, AngleDeg = angle,
                        FlangeX = flangeX, FlangeY = flangeY,
                        IsImagePoint = true,
                    });
                    _rotationGrid.Rows.Add(
                        _rotationPoints.Count, u.ToString("F2"), v.ToString("F2"),
                        angle.ToString("F1"));
                }
                SetImagePoint(centerX + radiusPx, centerY);
                _status.Text =
                    "Mock 飞拍演示（未标定）：只能看图像圆；受约束 TCP 需先做 9 点标定。";
            }
        }
    }

    private void CalculateRotation()
    {
        OperationResult<RotationCenterInfo> result =
            _workcell.RotationCenter.Calculate(_rotationPoints);
        if (!result.Success)
        {
            _rotationSummary.Text = "计算失败：" + result.Error;
            _status.Text = _rotationSummary.Text;
            return;
        }

        RotationCenterInfo info = result.Value!;
        _rotationSummary.Text =
            $"旋转中心：X {info.X:F3}  Y {info.Y:F3}  半径 {info.Radius:F3}  " +
            $"平均 A {info.AngleDeg:F1}°（{info.PointCount} 点）";
        _status.Text = "旋转中心计算完成。";
    }

    private void CalculateConstrainedTcp()
    {
        if (_rotationMode.SelectedIndex != 1)
        {
            _status.Text = "受约束 TCP 只用于图像坐标模式（下相机）；机械坐标请用自由圆拟合。";
            return;
        }
        if (_workcell.Calibration.Info == null)
        {
            _status.Text = "请先完成 9 点标定，受约束 TCP 需要单应性矩阵。";
            return;
        }

        OperationResult<RotationCenterInfo> result =
            _workcell.RotationCenter.CalculateConstrained(
                _rotationPoints, _workcell.Calibration.Info,
                (double)_tcpR0.Value);
        if (!result.Success)
        {
            _rotationSummary.Text = "受约束 TCP 失败：" + result.Error;
            _status.Text = _rotationSummary.Text;
            return;
        }

        RotationCenterInfo info = result.Value!;
        _rotationSummary.Text =
            $"受约束 TCP：d_marker = ({info.DMarkerX:F3}, {info.DMarkerY:F3}) mm，" +
            $"R0 = {info.R0Deg:F1}°，残差 {info.ResidualMm:F4} mm；" +
            "d_nozzle 暂按同轴 = d_marker。";
        _status.Text = "受约束 TCP 计算完成。";
    }

    private void SaveRotationCenter()
    {
        if (_workcell.RotationCenter.Info == null)
        {
            _status.Text = "还没有可保存的旋转中心结果。";
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "旋转中心文件 (*.json)|*.json",
            FileName = $"rotation_center_{DateTime.Now:yyyyMMdd_HHmmss}.json",
            InitialDirectory = Path.Combine(AppContext.BaseDirectory, "data"),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        OperationResult save = _workcell.RotationCenter.Save(dialog.FileName);
        _status.Text = save.Success
            ? "旋转中心已保存：" + dialog.FileName
            : "保存失败：" + save.Error;
    }

    private void UpdateRotationHint()
    {
        _status.Text = _rotationMode.SelectedIndex == 1
            ? "下相机旋转中心（图像坐标）：记录同一图像特征在 0/90/180/270° 的图像坐标。"
            : "机械坐标旋转中心（旧柔振/备用）：记录吸嘴/参考针在 0/90/180/270° 的机械坐标。";
    }

    // =====================================================================
    // 辅助
    // =====================================================================
    private void BeginDraw(CalibrationCanvas.DrawMode mode)
    {
        if (_frameBitmap == null)
        {
            _status.Text = "请先采集或载入图片。";
            return;
        }
        _canvas.Mode = mode;
        _canvas.Cursor = Cursors.Cross;
        _status.Text = mode switch
        {
            CalibrationCanvas.DrawMode.Search => "在画面上拖出定位搜索区域。",
            CalibrationCanvas.DrawMode.Template => "在画面上拖出定位模板区域。",
            _ => "在画面上点选图像点。",
        };
    }

    private void ShowAutoWizard()
    {
        using var wizard = new CalibrationWizardForm(_workcell)
        {
            StartPosition = FormStartPosition.CenterParent,
        };
        wizard.ShowDialog(this);
    }

    private static byte[] CropGray(byte[] source, int sourceWidth, Rectangle roi)
    {
        var gray = new byte[roi.Width * roi.Height];
        for (int row = 0; row < roi.Height; ++row)
        {
            Buffer.BlockCopy(
                source,
                (roi.Y + row) * sourceWidth + roi.X,
                gray,
                row * roi.Width,
                roi.Width);
        }
        return gray;
    }

    private static bool TryRead(TextBox box, out double value)
        => double.TryParse(box.Text, out value);

    private static decimal Clamp(NumericUpDown control, double value)
        => Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private static TextBox ReadOnlyBox() => new()
    {
        Width = 68,
        TextAlign = HorizontalAlignment.Right,
        ReadOnly = true,
        BackColor = Color.White,
    };

    private static Label MirrorLabel() => new()
    {
        Dock = DockStyle.Fill,
        Text = "—",
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Color.Black,
        BackColor = Color.White,
    };

    private static NumericUpDown Num(
        decimal value, decimal min, decimal max, int decimals) => new()
    {
        Minimum = min,
        Maximum = max,
        DecimalPlaces = decimals,
        Increment = 1,
        Value = Math.Clamp(value, min, max),
        Width = 76,
    };

    private static Button Btn(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 26,
        Margin = new Padding(2),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(90, 94, 102),
        ForeColor = Color.White,
    };

    private void StopAndDispose()
    {
        StopContinuous();
        _continuousTimer?.Dispose();
        _continuousTimer = null;
        _mvsCamera?.Dispose();
        _mvsCamera = null;
        _mockCamera?.Disconnect();
        _mockCamera = null;
        _activeCamera = null;
        _canvas.SetFrame(null);
        _frameBitmap = null;
    }

    private sealed class PointRow
    {
        public PointRow(string name)
        {
            Name = name;
            X = Num(0m, -999m, 999m, 2);
            Y = Num(0m, -999m, 999m, 2);
            Z = Num(-50m, -999m, 999m, 2);
            A = Num(0m, -360m, 360m, 2);
        }

        public string Name { get; }
        public NumericUpDown X { get; }
        public NumericUpDown Y { get; }
        public NumericUpDown Z { get; }
        public NumericUpDown A { get; }
    }

    /// <summary>标定画面：灰度图 + 十字 + 搜索区域/模板框，支持点选和拖框。</summary>
    private sealed class CalibrationCanvas : Panel
    {
        public enum DrawMode
        {
            Pick,
            Search,
            Template,
        }

        private Bitmap? _frame;
        private bool _dragging;
        private Point _dragStart;
        private Point _dragCurrent;

        public CalibrationCanvas()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(20, 22, 26);
        }

        public DrawMode Mode { get; set; } = DrawMode.Pick;
        public PointF? Marker { get; set; }
        public Rectangle? SearchRoi { get; set; }
        public Rectangle? TemplateRoi { get; set; }

        public event Action<Point>? ImageClicked;
        public event Action<Rectangle, DrawMode>? RoiDrawn;

        public void SetFrame(Bitmap? bitmap)
        {
            _frame?.Dispose();
            _frame = bitmap;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (_frame == null)
            {
                using var font = new Font("Microsoft YaHei UI", 9F);
                g.DrawString("请先采集或载入图片", font, Brushes.Gray, 12, 12);
                return;
            }

            (float scale, float offsetX, float offsetY) = Transform();
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.DrawImage(_frame, offsetX, offsetY,
                _frame.Width * scale, _frame.Height * scale);

            if (SearchRoi.HasValue)
            {
                using var pen = new Pen(Color.DeepSkyBlue, 3)
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dash,
                };
                g.DrawRectangle(pen, ToPanel(SearchRoi.Value, scale, offsetX, offsetY));
            }
            if (TemplateRoi.HasValue)
            {
                using var pen = new Pen(Color.LimeGreen, 2)
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dot,
                };
                g.DrawRectangle(pen, ToPanel(TemplateRoi.Value, scale, offsetX, offsetY));
            }
            if (Marker.HasValue)
            {
                float u = offsetX + Marker.Value.X * scale;
                float v = offsetY + Marker.Value.Y * scale;
                using var pen = new Pen(Color.OrangeRed, 2);
                g.DrawLine(pen, u - 16, v, u + 16, v);
                g.DrawLine(pen, u, v - 16, u, v + 16);
                g.DrawEllipse(pen, u - 6, v - 6, 12, 12);
            }
            if (_dragging)
            {
                using var pen = new Pen(Color.Orange, 2)
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dash,
                };
                Rectangle rect = Normalize(_dragStart, _dragCurrent);
                g.DrawRectangle(pen, rect);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_frame == null || e.Button != MouseButtons.Left)
            {
                return;
            }

            if (Mode == DrawMode.Pick)
            {
                if (TryToImage(e.Location, out Point imagePoint))
                {
                    ImageClicked?.Invoke(imagePoint);
                }
                return;
            }

            _dragging = true;
            _dragStart = e.Location;
            _dragCurrent = e.Location;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging)
            {
                return;
            }
            _dragCurrent = e.Location;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_dragging)
            {
                return;
            }

            _dragging = false;
            Capture = false;
            Rectangle panelRect = Normalize(_dragStart, _dragCurrent);
            DrawMode drawnMode = Mode;
            Mode = DrawMode.Pick;
            Cursor = Cursors.Default;
            Invalidate();

            if (panelRect.Width < 8 || panelRect.Height < 8)
            {
                return;
            }

            (float scale, float offsetX, float offsetY) = Transform();
            if (scale <= 0)
            {
                return;
            }
            var imageRect = new Rectangle(
                (int)((panelRect.X - offsetX) / scale),
                (int)((panelRect.Y - offsetY) / scale),
                (int)(panelRect.Width / scale),
                (int)(panelRect.Height / scale));
            imageRect.Intersect(new Rectangle(0, 0, _frame!.Width, _frame.Height));
            if (imageRect.Width >= 4 && imageRect.Height >= 4)
            {
                RoiDrawn?.Invoke(imageRect, drawnMode);
            }
        }

        private (float Scale, float OffsetX, float OffsetY) Transform()
        {
            if (_frame == null)
            {
                return (1, 0, 0);
            }
            float scale = Math.Min(
                Width / (float)_frame.Width,
                Height / (float)_frame.Height);
            return (
                scale,
                (Width - _frame.Width * scale) / 2f,
                (Height - _frame.Height * scale) / 2f);
        }

        private bool TryToImage(Point panelPoint, out Point imagePoint)
        {
            (float scale, float offsetX, float offsetY) = Transform();
            imagePoint = new Point(
                (int)((panelPoint.X - offsetX) / scale),
                (int)((panelPoint.Y - offsetY) / scale));
            return _frame != null
                && imagePoint.X >= 0 && imagePoint.X < _frame.Width
                && imagePoint.Y >= 0 && imagePoint.Y < _frame.Height;
        }

        private static Rectangle ToPanel(
            Rectangle imageRect, float scale, float offsetX, float offsetY)
            => new(
                (int)(offsetX + imageRect.X * scale),
                (int)(offsetY + imageRect.Y * scale),
                (int)(imageRect.Width * scale),
                (int)(imageRect.Height * scale));

        private static Rectangle Normalize(Point a, Point b) => new(
            Math.Min(a.X, b.X),
            Math.Min(a.Y, b.Y),
            Math.Abs(a.X - b.X),
            Math.Abs(a.Y - b.Y));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _frame?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
