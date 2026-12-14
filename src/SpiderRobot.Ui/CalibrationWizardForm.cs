using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.StateMachine;
using SpiderRobot.Vision;
using SpiderRobot.Vision.Mvs;

namespace SpiderRobot.Ui;

/// <summary>
/// 标定向导最小闭环（阶段 A）：
///   选相机 → 9/16 点 → 起始点 → 自动走点 → 提圆心 → 拟合 → 残差 → 保存。
///
/// 当前限制：
///   - 真实控制器“到位等待”尚未实现，本向导目前适合 Mock 闭环；
///   - 3 点探向、R 轴 TCP、回差趋近、双轨提点留到下一阶段；
///   - “中止标定”只发 Stop，不是急停；急停仍然走硬线。
/// </summary>
public sealed class CalibrationWizardForm : Form
{
    private readonly OfflineWorkcell _workcell;

    private readonly ComboBox _cameraCombo = new();
    private readonly ComboBox _gridCombo = new();
    private NumericUpDown _step = new();
    private readonly NumericUpDown _exposureUs = new();
    private readonly NumericUpDown _fovX = new();
    private readonly NumericUpDown _fovY = new();
    private readonly NumericUpDown _startX = new();
    private readonly NumericUpDown _startY = new();
    private readonly NumericUpDown _calZ = new();
    private readonly NumericUpDown _validation = new();
    private readonly Button _startButton = new();
    private readonly Button _abortButton = new();
    private readonly Button _saveButton = new();
    private readonly Button _pickCurrentButton = new();
    private readonly Label _status = new();
    private readonly Label _summary = new();
    private readonly PictureBox _imageBox = new();
    private readonly DataGridView _grid = new();

    private CancellationTokenSource? _cts;
    private MvsVisionSystem? _mvsCamera;
    private MockCalibrationVisionSystem? _mockCamera;
    private CalibrationRunResult? _lastResult;
    private Bitmap? _frameBitmap;
    private bool _running;

    public CalibrationWizardForm(OfflineWorkcell workcell)
    {
        _workcell = workcell;

        Text = "标定向导（9 / 16 点）";
        Width = 1280;
        Height = 860;
        MinimumSize = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        InitializeDefaults();

        FormClosing += (_, _) => CancelAndDispose();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(8),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 185));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var configGroup = new GroupBox
        {
            Text = "标定配置（标定高度 = 被检测特征所在平面，不要用 SafeZ）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        var config = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = true,
            Padding = new Padding(4),
        };
        configGroup.Controls.Add(config);
        root.Controls.Add(configGroup, 0, 0);

        _cameraCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _cameraCombo.Width = 190;
        _cameraCombo.Items.AddRange(new object[]
        {
            "Mock 标定相机（离线闭环）",
            "MVS 相机（海康）",
        });
        _cameraCombo.SelectedIndex = 0;

        _gridCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _gridCombo.Width = 120;
        _gridCombo.Items.AddRange(new object[]
        {
            "9 点（3×3）",
            "16 点（4×4）",
        });
        _gridCombo.SelectedIndex = 0;

        AddLabeled(config, "相机：", _cameraCombo);
        AddLabeled(config, "点数：", _gridCombo);

        _exposureUs.Minimum = 100;
        _exposureUs.Maximum = 1_000_000;
        _exposureUs.Increment = 500;
        _exposureUs.DecimalPlaces = 0;
        _exposureUs.Value = 9000;
        _exposureUs.Width = 74;
        AddLabeled(config, "曝光(us)：", _exposureUs);

        _fovX.Minimum = 5; _fovX.Maximum = 1000; _fovX.Value = 60;
        _fovX.DecimalPlaces = 1; _fovX.Increment = 5; _fovX.Width = 70;
        _fovY.Minimum = 5; _fovY.Maximum = 1000; _fovY.Value = 60;
        _fovY.DecimalPlaces = 1; _fovY.Increment = 5; _fovY.Width = 70;
        AddLabeled(config, "视野X(mm)：", _fovX);
        AddLabeled(config, "视野Y(mm)：", _fovY);

        _step = CreateNumeric(5, 200, 60, 1);
        AddLabeled(config, "步距(mm)：", _step);

        var fovStepButton = new Button
        {
            Text = "按视野算步距",
            Width = 100,
            Height = 26,
            Margin = new Padding(6, 2, 2, 0),
        };
        fovStepButton.Click += (_, _) => ApplyFovStep();
        config.Controls.Add(fovStepButton);

        AddLabeled(config, "起始X：", _startX);
        AddLabeled(config, "起始Y：", _startY);
        _startX.Minimum = -400; _startX.Maximum = 400; _startX.DecimalPlaces = 1;
        _startX.Increment = 5; _startX.Width = 80;
        _startY.Minimum = -400; _startY.Maximum = 400; _startY.DecimalPlaces = 1;
        _startY.Increment = 5; _startY.Width = 80;

        _pickCurrentButton.Text = "取当前点";
        _pickCurrentButton.Width = 80;
        _pickCurrentButton.Height = 26;
        _pickCurrentButton.Click += (_, _) => PickCurrentPoint();
        config.Controls.Add(_pickCurrentButton);

        AddLabeled(config, "标定Z：", _calZ);
        _calZ.Minimum = -150; _calZ.Maximum = 100; _calZ.DecimalPlaces = 1;
        _calZ.Increment = 5; _calZ.Width = 80;

        AddLabeled(config, "验证点：", _validation);
        _validation.Minimum = 0; _validation.Maximum = 9;
        _validation.Value = 4; _validation.Width = 60;

        _startButton.Text = "开始标定";
        _startButton.Width = 110;
        _startButton.Height = 30;
        _startButton.Click += OnStartClicked;
        config.Controls.Add(_startButton);

        _abortButton.Text = "中止标定";
        _abortButton.Width = 100;
        _abortButton.Height = 30;
        _abortButton.Enabled = false;
        _abortButton.Click += (_, _) => Abort();
        config.Controls.Add(_abortButton);

        _saveButton.Text = "保存标定文件…";
        _saveButton.Width = 140;
        _saveButton.Height = 30;
        _saveButton.Enabled = false;
        _saveButton.Click += OnSaveClicked;
        config.Controls.Add(_saveButton);

        var hint = new Label
        {
            Text = "Mock 视野约 X:-250~250 mm，Y:-200~266 mm；步距建议按 FOV×80%/(n-1) 覆盖视野。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(12, 8, 0, 0),
        };
        config.Controls.Add(hint);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
        };
        root.Controls.Add(split, 0, 1);
        split.Panel1.Controls.Add(BuildImageGroup());
        split.Panel2.Controls.Add(BuildResultGroup());
    }

    private GroupBox BuildImageGroup()
    {
        var group = new GroupBox
        {
            Text = "相机画面（绿十字 = 提取到的圆心）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        _imageBox.Dock = DockStyle.Fill;
        _imageBox.BackColor = Color.FromArgb(20, 22, 26);
        _imageBox.SizeMode = PictureBoxSizeMode.Zoom;
        group.Controls.Add(_imageBox);
        return group;
    }

    private Control BuildResultGroup()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(6),
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));

        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.RowHeadersVisible = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.BackgroundColor = Color.White;
        _grid.Columns.Add("index", "序号");
        _grid.Columns.Add("kind", "类型");
        _grid.Columns.Add("rx", "机械 X");
        _grid.Columns.Add("ry", "机械 Y");
        _grid.Columns.Add("px", "像素 U");
        _grid.Columns.Add("py", "像素 V");
        _grid.Columns.Add("res", "残差 mm");
        panel.Controls.Add(_grid, 0, 0);

        _summary.Dock = DockStyle.Fill;
        _summary.ForeColor = Color.DarkSlateGray;
        _summary.Text = "尚未标定。";
        panel.Controls.Add(_summary, 0, 1);

        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Color.DimGray;
        _status.Text = "";
        panel.Controls.Add(_status, 0, 2);

        return panel;
    }

    private static void AddLabeled(
        FlowLayoutPanel panel, string label, Control control)
    {
        panel.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Margin = new Padding(8, 6, 2, 0),
        });
        panel.Controls.Add(control);
    }

    private static NumericUpDown CreateNumeric(
        decimal min, decimal max, decimal value, int decimals)
        => new()
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            DecimalPlaces = decimals,
            Increment = 1,
            Width = 80,
        };

    private void InitializeDefaults()
    {
        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (position.Success)
        {
            _startX.Value = Clamp(_startX, position.Value![0]);
            _startY.Value = Clamp(_startY, position.Value[1]);
            _calZ.Value = Clamp(_calZ, position.Value[2]);
        }
        _status.Text = "确认起始点和标定高度后，点“开始标定”。Mock 模式不需要真实相机。";
    }

    private static decimal Clamp(NumericUpDown control, double value)
        => Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private void ApplyFovStep()
    {
        int n = _gridCombo.SelectedIndex == 0 ? 3 : 4;
        double fov = Math.Min((double)_fovX.Value, (double)_fovY.Value);
        double step = fov * 0.8 / Math.Max(1, n - 1);
        _step.Value = Math.Clamp(
            (decimal)step, _step.Minimum, _step.Maximum);
        _status.Text =
            $"按视野 {fov:F1}mm、{n}×{n} 点计算：步距 = {_step.Value:F2}mm" +
            "（覆盖约 80% 视野）。";
    }

    private void PickCurrentPoint()
    {
        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (!position.Success)
        {
            _status.Text = "读取当前位置失败：" + position.Error;
            return;
        }
        _startX.Value = Clamp(_startX, position.Value![0]);
        _startY.Value = Clamp(_startY, position.Value[1]);
        _calZ.Value = Clamp(_calZ, position.Value[2]);
    }

    private async void OnStartClicked(object? sender, EventArgs e)
    {
        if (_running)
        {
            return;
        }

        if (_workcell.Motion.State != CellState.Idle)
        {
            MessageBox.Show(this,
                $"当前状态 {_workcell.Motion.State}，请先连接并回零，且不要处于运行/故障状态。",
                "不能标定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        IVisionSystem? vision;
        try
        {
            vision = await CreateCameraAsync();
        }
        catch (Exception ex)
        {
            _status.Text = "创建相机异常：" + ex.Message;
            MessageBox.Show(this, ex.Message, "相机初始化失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (vision == null)
        {
            return;
        }

        var options = new CalibrationWizardOptions
        {
            GridSize = _gridCombo.SelectedIndex == 0 ? 3 : 4,
            StepMm = (double)_step.Value,
            StartX = (double)_startX.Value,
            StartY = (double)_startY.Value,
            CalibrationZ = (double)_calZ.Value,
            ValidationPointCount = (int)_validation.Value,
            SettlingMs = 50,
            FrameTimeout = TimeSpan.FromSeconds(3),
            CameraSerial = _cameraCombo.SelectedIndex == 0
                ? "MockCalibrationCamera"
                : (_mvsCamera?.Name ?? "MVS"),
            CameraModel = _cameraCombo.SelectedIndex == 0
                ? "MockCalibrationCamera"
                : (_mvsCamera?.Name ?? "MVS"),
            PixelFormat = "Mono8",
            Binning = 1,
            R0Deg = 0,
        };

        var service = new CalibrationWizardService(
            _workcell.Motion,
            _workcell.Safety,
            vision,
            _workcell.Calibration,
            _workcell.Logger);

        _cts = new CancellationTokenSource();
        _running = true;
        _lastResult = null;
        _grid.Rows.Clear();
        _summary.Text = "标定中…";
        _status.Text = "开始走点。";
        UpdateRunningButtons();

        try
        {
            var progress = new Progress<CalibrationStepResult>(OnStep);
            OperationResult<CalibrationRunResult> result =
                await service.RunAsync(options, progress, _cts.Token);

            if (!result.Success)
            {
                _status.Text = "标定失败：" + result.Error;
                MessageBox.Show(this, result.Error, "标定失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _lastResult = result.Value;
            FillResultRows(_lastResult!);
            _summary.Text =
                $"拟合 {_lastResult!.FitPointCount} 点，验证 {_lastResult.ValidationPointCount} 点，" +
                $"RMS {_lastResult.RmsError:F4} mm，Max {_lastResult.MaxError:F4} mm。";
            _status.Text = "标定完成。确认残差后可保存标定文件。";
            _saveButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _status.Text = "标定异常：" + ex.Message;
        }
        finally
        {
            _running = false;
            _cts?.Dispose();
            _cts = null;
            UpdateRunningButtons();
            DisposeCamera();
        }
    }

    private async Task<IVisionSystem?> CreateCameraAsync()
    {
        DisposeCamera();

        if (_cameraCombo.SelectedIndex == 0)
        {
            _mockCamera = new MockCalibrationVisionSystem(
                () =>
                {
                    OperationResult<double[]> p = _workcell.Motion.ReadPosition();
                    return p.Success
                        ? (p.Value![0], p.Value[1])
                        : (0.0, 0.0);
                },
                seed: Environment.TickCount);
            OperationResult connected = _mockCamera.Connect();
            if (!connected.Success)
            {
                _status.Text = "Mock 标定相机连接失败：" + connected.Error;
                return null;
            }
            return _mockCamera;
        }

        var mvs = new MvsVisionSystem(new MvsCameraOptions
        {
            SoftwareTrigger = true,
            ExposureTimeUs = (float)_exposureUs.Value,
            TimeoutMs = 3000,
        });

        _status.Text = "正在连接 MVS 相机…";
        OperationResult mvsResult = await Task.Run(() => mvs.Connect());
        if (!mvsResult.Success)
        {
            mvs.Dispose();
            _status.Text = "MVS 连接失败：" + mvsResult.Error;
            MessageBox.Show(this, mvsResult.Error, "MVS 相机连接失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        _mvsCamera = mvs;
        return mvs;
    }

    private void DisposeCamera()
    {
        _mvsCamera?.Dispose();
        _mvsCamera = null;
        _mockCamera?.Disconnect();
        _mockCamera = null;
    }

    private void OnStep(CalibrationStepResult step)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (!step.HasCircle)
        {
            _status.Text =
                $"第 {step.Index} 点没有找到圆形标记；下方是相机在该点拍到的画面。" +
                "请检查标记、曝光、标定 Z 和起始点。";
            ShowFrame(step);
            return;
        }

        _grid.Rows.Add(
            step.Index,
            step.IsValidation ? "验证" : "拟合",
            step.RobotX.ToString("F2"),
            step.RobotY.ToString("F2"),
            step.PixelX.ToString("F2"),
            step.PixelY.ToString("F2"),
            "");

        _status.Text = step.IsValidation
            ? $"验证点 {step.Index}：机械({step.RobotX:F2},{step.RobotY:F2})，像素({step.PixelX:F2},{step.PixelY:F2})"
            : $"拟合点 {step.Index}：机械({step.RobotX:F2},{step.RobotY:F2})，像素({step.PixelX:F2},{step.PixelY:F2})";

        ShowFrame(step);
    }

    private void ShowFrame(CalibrationStepResult step)
    {
        if (step.Frame?.GrayImage == null || step.Frame.ImageWidth <= 0
            || step.Frame.ImageHeight <= 0)
        {
            return;
        }

        // GDI+ 不允许 Graphics.FromImage(8bppIndexed)。
        // 先画到 8 位灰度图，再转成 32bpp 的显示图；绿十字画在 32bpp 上。
        using Bitmap gray = CreateGrayBitmap(
            step.Frame.GrayImage, step.Frame.ImageWidth, step.Frame.ImageHeight);

        var display = new Bitmap(
            gray.Width, gray.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using (Graphics g = Graphics.FromImage(display))
            {
                g.DrawImage(gray, 0, 0, gray.Width, gray.Height);

                if (step.HasCircle)
                {
                    using var pen = new Pen(Color.LimeGreen, 3);
                    float u = (float)step.PixelX;
                    float v = (float)step.PixelY;
                    g.DrawLine(pen, u - 30, v, u + 30, v);
                    g.DrawLine(pen, u, v - 30, u, v + 30);
                    g.DrawEllipse(pen, u - 14, v - 14, 28, 28);
                }
            }

            _frameBitmap?.Dispose();
            _frameBitmap = display;

            Image? old = _imageBox.Image;
            _imageBox.Image = _frameBitmap;
            old?.Dispose();
        }
        catch
        {
            display.Dispose();
            throw;
        }
    }

    private void FillResultRows(CalibrationRunResult result)
    {
        _grid.Rows.Clear();
        foreach (CalibrationStepResult step in result.Steps)
        {
            _grid.Rows.Add(
                step.Index,
                step.IsValidation ? "验证" : "拟合",
                step.RobotX.ToString("F2"),
                step.RobotY.ToString("F2"),
                step.PixelX.ToString("F2"),
                step.PixelY.ToString("F2"),
                step.ResidualMm.ToString("F4"));
        }
    }

    private void Abort()
    {
        if (!_running)
        {
            return;
        }
        _cts?.Cancel();
        _status.Text = "正在中止标定…";
    }

    private void OnSaveClicked(object? sender, EventArgs e)
    {
        if (_lastResult == null || !_workcell.Calibration.IsCalibrated)
        {
            MessageBox.Show(this, "还没有可保存的标定结果。", "提示");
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
        if (!save.Success)
        {
            MessageBox.Show(this, save.Error, "保存失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _status.Text = "标定文件已保存：" + dialog.FileName;
    }

    private void UpdateRunningButtons()
    {
        _startButton.Enabled = !_running;
        _abortButton.Enabled = _running;
        _cameraCombo.Enabled = !_running;
        _gridCombo.Enabled = !_running;
        _step.Enabled = !_running;
        _startX.Enabled = !_running;
        _startY.Enabled = !_running;
        _calZ.Enabled = !_running;
        _validation.Enabled = !_running;
        _pickCurrentButton.Enabled = !_running;
        _saveButton.Enabled = !_running
            && _lastResult != null
            && _workcell.Calibration.IsCalibrated;
    }

    private void CancelAndDispose()
    {
        try { _cts?.Cancel(); } catch { /* 关闭阶段忽略 */ }
        DisposeCamera();
        _frameBitmap?.Dispose();
        _frameBitmap = null;
        Image? old = _imageBox.Image;
        _imageBox.Image = null;
        old?.Dispose();
    }

    private static Bitmap CreateGrayBitmap(byte[] gray, int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format8bppIndexed);
        ColorPalette palette = bitmap.Palette;
        for (int i = 0; i < 256; ++i)
        {
            palette.Entries[i] = Color.FromArgb(i, i, i);
        }
        bitmap.Palette = palette;

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format8bppIndexed);
        try
        {
            for (int y = 0; y < height; ++y)
            {
                Marshal.Copy(gray, y * width,
                    IntPtr.Add(data.Scan0, y * data.Stride), width);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }
}
