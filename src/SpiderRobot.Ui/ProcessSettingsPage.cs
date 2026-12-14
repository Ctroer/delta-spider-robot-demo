using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Ui;

/// <summary>
/// 工艺设置页（新工艺：传送带 → 白板 → 上相机找料 → 取料 → 下相机纠偏 → N 点放料）。
/// 参数按 VP 风格做成文本框/复选框/下拉框，用户自己保存、自己选择是否纠偏。
/// </summary>
public sealed class ProcessSettingsPage : UserControl
{
    private readonly OfflineWorkcell _workcell;
    private readonly Label _status = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
    };

    private readonly TextBox _recipeName = new() { Width = 220 };

    // 上相机
    private readonly NumericUpDown _upperMinConfidence = Num(0.70m, 0m, 1m, 2);
    private readonly NumericUpDown _upperScore = Num(0.80m, 0m, 1m, 2);
    private readonly NumericUpDown _upperContrast = Num(30m, 0m, 255m, 0);
    private readonly NumericUpDown _upperAngleMin = Num(-180m, -360m, 360m, 1);
    private readonly NumericUpDown _upperAngleMax = Num(180m, -360m, 360m, 1);
    private readonly NumericUpDown _upperAngleStep = Num(2m, 0.1m, 90m, 1);
    private readonly NumericUpDown _upperMaxMatches = Num(20m, 1m, 200m, 0);
    private readonly NumericUpDown _upperOverlap = Num(0.30m, 0m, 1m, 2);
    private readonly ComboBox _upperPolarity = Combo("自动", "黑底白", "白底黑");
    private readonly CheckBox _upperOutputAngle = new() { Text = "输出角度（给 R 预旋转）", AutoSize = true };
    private readonly CheckBox _upperPreRotate = new() { Text = "取料前按角度预旋转 R", AutoSize = true };
    private readonly NumericUpDown _upperOffsetX = Num(0m, -50m, 50m, 2);
    private readonly NumericUpDown _upperOffsetY = Num(0m, -50m, 50m, 2);
    private readonly CheckBox _upperStabilityEnable = new()
    {
        Text = "启用双帧稳定检测（白板停住但被后件推动时必开）",
        AutoSize = true,
        Checked = true,
    };
    private readonly NumericUpDown _upperStabilityDelay = Num(120m, 0m, 2000m, 0);
    private readonly NumericUpDown _upperStabilityShift = Num(0.5m, 0.01m, 50m, 2);
    private readonly NumericUpDown _upperStabilityRadius = Num(20m, 1m, 200m, 1);

    // 下相机
    private readonly CheckBox _lowerEnable = new() { Text = "启用纠偏", AutoSize = true };
    private readonly ComboBox _lowerSymmetry = Combo(
        "不纠偏", "180°对称", "90°对称", "任意角度（旋转对称）");
    private readonly NumericUpDown _lowerReference = Num(0m, -360m, 360m, 1);
    private readonly NumericUpDown _lowerMinConfidence = Num(0.70m, 0m, 1m, 2);
    private readonly NumericUpDown _lowerScore = Num(0.80m, 0m, 1m, 2);
    private readonly NumericUpDown _lowerContrast = Num(30m, 0m, 255m, 0);
    private readonly NumericUpDown _lowerAngleMin = Num(-180m, -360m, 360m, 1);
    private readonly NumericUpDown _lowerAngleMax = Num(180m, -360m, 360m, 1);
    private readonly NumericUpDown _lowerAngleStep = Num(1m, 0.1m, 90m, 1);
    private readonly NumericUpDown _lowerMaxMatches = Num(1m, 1m, 50m, 0);
    private readonly NumericUpDown _lowerOverlap = Num(0.30m, 0m, 1m, 2);
    private readonly ComboBox _lowerPolarity = Combo("自动", "黑底白", "白底黑");
    private readonly NumericUpDown _lowerMaxCorrection = Num(180m, 0m, 360m, 1);
    private readonly ComboBox _lowerDirection = Combo("正", "负");
    private readonly ComboBox _lowerOutOfTolerance = Combo("报警", "NG", "强制放");
    private readonly NumericUpDown _lowerMockError = Num(12m, -180m, 180m, 1);
    private readonly NumericUpDown _testMeasured = Num(17m, -360m, 360m, 1);
    private readonly Label _testResult = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkBlue,
        Text = "—",
    };

    // 流程 / PLC
    private readonly NumericUpDown _placeCount = Num(7m, 1m, 10m, 0);
    private readonly NumericUpDown _maxParts = Num(12m, 0m, 10000m, 0);
    private readonly NumericUpDown _noPartWait = Num(1000m, 10m, 60000m, 0);
    private readonly CheckBox _stopWhenNoParts = new() { Text = "没有目标时结束本轮（Mock/单批）", AutoSize = true };
    private readonly NumericUpDown _vacuumDelay = Num(30m, 0m, 5000m, 0);
    private readonly NumericUpDown _blowDelay = Num(20m, 0m, 5000m, 0);
    private readonly NumericUpDown _photoSettle = Num(50m, 0m, 5000m, 0);
    private readonly NumericUpDown _interCycle = Num(50m, 0m, 60000m, 0);
    private readonly CheckBox _waitPermission = new() { Text = "每件抓取前等 PLC“允许取料”", AutoSize = true };
    private readonly NumericUpDown _permissionTimeout = Num(30000m, 100m, 600000m, 0);
    private readonly ComboBox _stationaryMode = Combo(
        "不检查", "连续两帧确认", "PLC 停带确认", "固定挡料", "编码器跟随");
    private readonly TextBox _pickPermissionInput = new() { Width = 160, Text = "允许取料" };
    private readonly TextBox _unloadDoneInput = new() { Width = 160, Text = "下料完成" };
    private readonly TextBox _unloadRequestOutput = new() { Width = 160, Text = "请求下料" };
    private readonly TextBox _placeCompleteOutput = new() { Width = 160, Text = "放料完成" };
    private readonly TextBox _vacuumCheckInput = new() { Width = 160, Text = "真空检测" };

    public ProcessSettingsPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        LoadFromSettings();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        Controls.Add(root);

        _status.Text = "工艺设置：上相机找料 / 下相机纠偏 / 流程与 PLC。改完点“保存工艺参数”。";
        root.Controls.Add(_status, 0, 0);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(NewTab("上相机（找料）", BuildUpperTab()));
        tabs.TabPages.Add(NewTab("下相机（纠偏）", BuildLowerTab()));
        tabs.TabPages.Add(NewTab("流程 / PLC", BuildFlowTab()));
        root.Controls.Add(tabs, 0, 1);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        var save = MakeButton("保存工艺参数", 130);
        save.Click += (_, _) => SaveToSettings();
        var reload = MakeButton("重新加载", 90);
        reload.Click += (_, _) =>
        {
            _workcell.ProcessStore.Load();
            LoadFromSettings();
            _status.Text = "已重新加载 data/process.json。";
        };
        buttons.Controls.Add(save);
        buttons.Controls.Add(reload);
        buttons.Controls.Add(new Label
        {
            Text = "说明：N 个放料点在“机器人设置 → 点位参数”里示教；这里只改数量和参数。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(12, 8, 0, 0),
        });
        root.Controls.Add(buttons, 0, 2);
    }

    private Control BuildUpperTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(4),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 360));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));

        var template = NewGroup("上相机模板匹配（VP 风格）");
        var grid = FieldGrid(11);
        int row = 0;
        AddField(grid, row++, "最小置信度", _upperMinConfidence, null);
        AddField(grid, row++, "分数阈值", _upperScore, "0~1");
        AddField(grid, row++, "对比度阈值", _upperContrast, "灰度");
        AddField(grid, row++, "角度下限", _upperAngleMin, "度");
        AddField(grid, row++, "角度上限", _upperAngleMax, "度");
        AddField(grid, row++, "角度步长", _upperAngleStep, "度");
        AddField(grid, row++, "最大匹配数", _upperMaxMatches, "个");
        AddField(grid, row++, "重叠阈值", _upperOverlap, "0~1");
        AddField(grid, row++, "极性", _upperPolarity, null);
        grid.Controls.Add(_upperOutputAngle, 0, row);
        grid.SetColumnSpan(_upperOutputAngle, 3);
        ++row;
        grid.Controls.Add(_upperPreRotate, 0, row);
        grid.SetColumnSpan(_upperPreRotate, 3);
        template.Controls.Add(grid);
        layout.Controls.Add(template, 0, 0);

        var pick = NewGroup("抓取设置 / 稳定检测");
        var pickGrid = FieldGrid(8);
        int pickRow = 0;
        AddField(pickGrid, pickRow++, "抓取点偏移 X", _upperOffsetX, "mm");
        AddField(pickGrid, pickRow++, "抓取点偏移 Y", _upperOffsetY, "mm");
        pickGrid.Controls.Add(_upperStabilityEnable, 0, pickRow);
        pickGrid.SetColumnSpan(_upperStabilityEnable, 3);
        ++pickRow;
        AddField(pickGrid, pickRow++, "两帧间隔", _upperStabilityDelay, "ms");
        AddField(pickGrid, pickRow++, "允许位移", _upperStabilityShift, "mm");
        AddField(pickGrid, pickRow++, "匹配半径", _upperStabilityRadius, "mm");
        pickGrid.Controls.Add(new Label
        {
            Text = "稳定检测：第一帧后等“两帧间隔”再拍一帧，同一件位移超过“允许位移”就先不抓。\r\n" +
                   "上相机固定俯拍白板，输出每件 X/Y/θ；X/Y 经 9 点手眼标定换算。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(2, 8, 0, 0),
        }, 0, pickRow);
        pickGrid.SetColumnSpan(pickGrid.GetControlFromPosition(0, pickRow)!, 3);
        pick.Controls.Add(pickGrid);
        layout.Controls.Add(pick, 1, 0);

        var recipe = NewGroup("配方");
        var recipeGrid = FieldGrid(2);
        AddField(recipeGrid, 0, "配方名称", _recipeName, null);
        recipe.Controls.Add(recipeGrid);
        layout.Controls.Add(recipe, 0, 1);
        layout.SetColumnSpan(recipe, 2);

        scroll.Controls.Add(layout);
        return scroll;
    }

    private Control BuildLowerTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(4),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 310));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 360));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));

        var correction = NewGroup("纠偏开关 / 对称模式");
        var grid = FieldGrid(8);
        int row = 0;
        grid.Controls.Add(_lowerEnable, 0, row);
        grid.SetColumnSpan(_lowerEnable, 3);
        ++row;
        AddField(grid, row++, "对称模式", _lowerSymmetry, null);
        AddField(grid, row++, "模板参考角度", _lowerReference, "度");
        AddField(grid, row++, "纠偏限幅", _lowerMaxCorrection, "度");
        AddField(grid, row++, "旋转方向", _lowerDirection, null);
        AddField(grid, row++, "超差处理", _lowerOutOfTolerance, null);
        AddField(grid, row++, "Mock 抓后残差", _lowerMockError, "度");
        grid.Controls.Add(new Label
        {
            Text = "对称模式：不纠偏/180°/90°/任意角度；180°/90° 取最短等价角。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(2, 8, 0, 0),
        }, 0, row);
        grid.SetColumnSpan(grid.GetControlFromPosition(0, row)!, 3);
        correction.Controls.Add(grid);
        layout.Controls.Add(correction, 0, 0);

        var matching = NewGroup("下相机模板匹配（VP 风格）");
        var matchGrid = FieldGrid(10);
        int matchRow = 0;
        AddField(matchGrid, matchRow++, "最小置信度", _lowerMinConfidence, null);
        AddField(matchGrid, matchRow++, "分数阈值", _lowerScore, "0~1");
        AddField(matchGrid, matchRow++, "对比度阈值", _lowerContrast, "灰度");
        AddField(matchGrid, matchRow++, "角度下限", _lowerAngleMin, "度");
        AddField(matchGrid, matchRow++, "角度上限", _lowerAngleMax, "度");
        AddField(matchGrid, matchRow++, "角度步长", _lowerAngleStep, "度");
        AddField(matchGrid, matchRow++, "最大匹配数", _lowerMaxMatches, "个");
        AddField(matchGrid, matchRow++, "重叠阈值", _lowerOverlap, "0~1");
        AddField(matchGrid, matchRow++, "极性", _lowerPolarity, null);
        matching.Controls.Add(matchGrid);
        layout.Controls.Add(matching, 1, 0);

        var test = NewGroup("纠偏试算（离线验证）");
        var testGrid = FieldGrid(3);
        AddField(testGrid, 0, "模拟测量角度", _testMeasured, "度");
        var runTest = MakeButton("按当前参数试算", 130);
        runTest.Click += (_, _) => RunCorrectionTest();
        testGrid.Controls.Add(runTest, 1, 1);
        testGrid.Controls.Add(_testResult, 0, 2);
        testGrid.SetColumnSpan(_testResult, 3);
        test.Controls.Add(testGrid);
        layout.Controls.Add(test, 0, 1);
        layout.SetColumnSpan(test, 2);

        scroll.Controls.Add(layout);
        return scroll;
    }

    private Control BuildFlowTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(4),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 350));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 360));

        var cycle = NewGroup("放料 / 节拍");
        var cycleGrid = FieldGrid(10);
        int row = 0;
        AddField(cycleGrid, row++, "放料点数 N", _placeCount, "个（1~10）");
        AddField(cycleGrid, row++, "单轮最大件数", _maxParts, "件（0=不限）");
        AddField(cycleGrid, row++, "无料等待", _noPartWait, "ms");
        cycleGrid.Controls.Add(_stopWhenNoParts, 0, row);
        cycleGrid.SetColumnSpan(_stopWhenNoParts, 3);
        ++row;
        AddField(cycleGrid, row++, "真空延时", _vacuumDelay, "ms");
        AddField(cycleGrid, row++, "吹气延时", _blowDelay, "ms");
        AddField(cycleGrid, row++, "拍照稳定延时", _photoSettle, "ms");
        AddField(cycleGrid, row++, "循环间隔", _interCycle, "ms");
        cycleGrid.Controls.Add(new Label
        {
            Text = "放满 N 个 → 请求 PLC 下料 → 等“下料完成/新盘就绪” → 回到第 1 点。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(2, 8, 0, 0),
        }, 0, row);
        cycleGrid.SetColumnSpan(cycleGrid.GetControlFromPosition(0, row)!, 3);
        cycle.Controls.Add(cycleGrid);
        layout.Controls.Add(cycle, 0, 0);

        var plc = NewGroup("PLC 握手 / 静止模式");
        var plcGrid = FieldGrid(10);
        int plcRow = 0;
        plcGrid.Controls.Add(_waitPermission, 0, plcRow);
        plcGrid.SetColumnSpan(_waitPermission, 3);
        ++plcRow;
        AddField(plcGrid, plcRow++, "等待超时", _permissionTimeout, "ms");
        AddField(plcGrid, plcRow++, "零件静止模式", _stationaryMode, null);
        AddField(plcGrid, plcRow++, "允许取料输入", _pickPermissionInput, null);
        AddField(plcGrid, plcRow++, "下料完成输入", _unloadDoneInput, null);
        AddField(plcGrid, plcRow++, "请求下料输出", _unloadRequestOutput, null);
        AddField(plcGrid, plcRow++, "放料完成输出", _placeCompleteOutput, null);
        AddField(plcGrid, plcRow++, "真空检测输入", _vacuumCheckInput, null);
        plc.Controls.Add(plcGrid);
        layout.Controls.Add(plc, 1, 0);

        scroll.Controls.Add(layout);
        return scroll;
    }

    private void RunCorrectionTest()
    {
        var settings = new LowerCameraSettings
        {
            EnableCorrection = _lowerEnable.Checked,
            Symmetry = (SymmetryMode)Math.Max(0, _lowerSymmetry.SelectedIndex),
            ReferenceAngleDeg = (double)_lowerReference.Value,
            Direction = _lowerDirection.SelectedIndex == 1
                ? CorrectionDirection.Negative
                : CorrectionDirection.Positive,
            MaxCorrectionDeg = (double)_lowerMaxCorrection.Value,
            OutOfTolerance = (OutOfToleranceAction)Math.Max(
                0, _lowerOutOfTolerance.SelectedIndex),
        };

        InspectionResult result = AngleCorrection.Compute(
            (double)_testMeasured.Value, settings);

        _testResult.Text = result.CorrectionSkipped
            ? $"测量 {result.MeasuredAngleDeg:F2}°：按当前设置跳过纠偏。"
            : $"测量 {result.MeasuredAngleDeg:F2}° → Δraw {result.RawDeltaDeg:F2}° " +
              $"→ 纠偏 {result.CorrectionDeg:F2}°" +
              (result.OutOfTolerance ? "（超过限幅）" : "");
    }

    private void LoadFromSettings()
    {
        ProcessSettings s = _workcell.ProcessSettings;
        UpperCameraSettings u = s.UpperCamera;
        LowerCameraSettings l = s.LowerCamera;

        _recipeName.Text = s.RecipeName;
        _placeCount.Value = Clamp(_placeCount, s.PlacePointCount);
        _maxParts.Value = Clamp(_maxParts, s.MaxPartsPerRun);
        _noPartWait.Value = Clamp(_noPartWait, s.NoPartWaitMs);
        _stopWhenNoParts.Checked = s.StopWhenNoParts;
        _vacuumDelay.Value = Clamp(_vacuumDelay, s.VacuumDelayMs);
        _blowDelay.Value = Clamp(_blowDelay, s.BlowDelayMs);
        _photoSettle.Value = Clamp(_photoSettle, s.PhotoSettleMs);
        _interCycle.Value = Clamp(_interCycle, s.InterCycleDelayMs);
        _waitPermission.Checked = s.WaitForPickPermission;
        _permissionTimeout.Value = Clamp(_permissionTimeout, s.PermissionTimeoutMs);
        _stationaryMode.SelectedIndex = (int)s.StationaryMode;
        _pickPermissionInput.Text = s.PickPermissionInput;
        _unloadDoneInput.Text = s.UnloadDoneInput;
        _unloadRequestOutput.Text = s.UnloadRequestOutput;
        _placeCompleteOutput.Text = s.PlaceCompleteOutput;
        _vacuumCheckInput.Text = s.VacuumCheckInput;

        _upperMinConfidence.Value = Clamp(_upperMinConfidence, u.MinConfidence);
        _upperScore.Value = Clamp(_upperScore, u.ScoreThreshold);
        _upperContrast.Value = Clamp(_upperContrast, u.ContrastThreshold);
        _upperAngleMin.Value = Clamp(_upperAngleMin, u.AngleMinDeg);
        _upperAngleMax.Value = Clamp(_upperAngleMax, u.AngleMaxDeg);
        _upperAngleStep.Value = Clamp(_upperAngleStep, u.AngleStepDeg);
        _upperMaxMatches.Value = Clamp(_upperMaxMatches, u.MaxMatches);
        _upperOverlap.Value = Clamp(_upperOverlap, u.OverlapThreshold);
        SelectCombo(_upperPolarity, u.Polarity);
        _upperOutputAngle.Checked = u.OutputAngle;
        _upperPreRotate.Checked = u.PreRotateAtPick;
        _upperOffsetX.Value = Clamp(_upperOffsetX, u.PickOffsetX);
        _upperOffsetY.Value = Clamp(_upperOffsetY, u.PickOffsetY);
        _upperStabilityEnable.Checked = u.EnableStabilityCheck;
        _upperStabilityDelay.Value = Clamp(_upperStabilityDelay, u.StabilityDelayMs);
        _upperStabilityShift.Value = Clamp(_upperStabilityShift, u.StabilityMaxShiftMm);
        _upperStabilityRadius.Value = Clamp(_upperStabilityRadius, u.StabilityMatchRadiusMm);

        _lowerEnable.Checked = l.EnableCorrection;
        _lowerSymmetry.SelectedIndex = (int)l.Symmetry;
        _lowerReference.Value = Clamp(_lowerReference, l.ReferenceAngleDeg);
        _lowerMinConfidence.Value = Clamp(_lowerMinConfidence, l.MinConfidence);
        _lowerScore.Value = Clamp(_lowerScore, l.ScoreThreshold);
        _lowerContrast.Value = Clamp(_lowerContrast, l.ContrastThreshold);
        _lowerAngleMin.Value = Clamp(_lowerAngleMin, l.AngleMinDeg);
        _lowerAngleMax.Value = Clamp(_lowerAngleMax, l.AngleMaxDeg);
        _lowerAngleStep.Value = Clamp(_lowerAngleStep, l.AngleStepDeg);
        _lowerMaxMatches.Value = Clamp(_lowerMaxMatches, l.MaxMatches);
        _lowerOverlap.Value = Clamp(_lowerOverlap, l.OverlapThreshold);
        SelectCombo(_lowerPolarity, l.Polarity);
        _lowerMaxCorrection.Value = Clamp(_lowerMaxCorrection, l.MaxCorrectionDeg);
        _lowerDirection.SelectedIndex =
            l.Direction == CorrectionDirection.Negative ? 1 : 0;
        _lowerOutOfTolerance.SelectedIndex = (int)l.OutOfTolerance;
        _lowerMockError.Value = Clamp(_lowerMockError, l.MockAngleErrorDeg);
    }

    private void SaveToSettings()
    {
        if (_upperAngleMin.Value >= _upperAngleMax.Value)
        {
            _status.Text = "保存失败：上相机角度下限必须小于上限。";
            return;
        }
        if (_lowerAngleMin.Value >= _lowerAngleMax.Value)
        {
            _status.Text = "保存失败：下相机角度下限必须小于上限。";
            return;
        }

        ProcessSettings s = _workcell.ProcessSettings;
        UpperCameraSettings u = s.UpperCamera;
        LowerCameraSettings l = s.LowerCamera;

        s.RecipeName = string.IsNullOrWhiteSpace(_recipeName.Text)
            ? "默认工艺"
            : _recipeName.Text.Trim();
        s.PlacePointCount = (int)_placeCount.Value;
        s.MaxPartsPerRun = (int)_maxParts.Value;
        s.NoPartWaitMs = (int)_noPartWait.Value;
        s.StopWhenNoParts = _stopWhenNoParts.Checked;
        s.VacuumDelayMs = (int)_vacuumDelay.Value;
        s.BlowDelayMs = (int)_blowDelay.Value;
        s.PhotoSettleMs = (int)_photoSettle.Value;
        s.InterCycleDelayMs = (int)_interCycle.Value;
        s.WaitForPickPermission = _waitPermission.Checked;
        s.PermissionTimeoutMs = (int)_permissionTimeout.Value;
        s.StationaryMode = (StationaryMode)Math.Max(0, _stationaryMode.SelectedIndex);
        s.PickPermissionInput = NonEmpty(_pickPermissionInput.Text, "允许取料");
        s.UnloadDoneInput = NonEmpty(_unloadDoneInput.Text, "下料完成");
        s.UnloadRequestOutput = NonEmpty(_unloadRequestOutput.Text, "请求下料");
        s.PlaceCompleteOutput = NonEmpty(_placeCompleteOutput.Text, "放料完成");
        s.VacuumCheckInput = NonEmpty(_vacuumCheckInput.Text, "真空检测");

        u.MinConfidence = (double)_upperMinConfidence.Value;
        u.ScoreThreshold = (double)_upperScore.Value;
        u.ContrastThreshold = (double)_upperContrast.Value;
        u.AngleMinDeg = (double)_upperAngleMin.Value;
        u.AngleMaxDeg = (double)_upperAngleMax.Value;
        u.AngleStepDeg = (double)_upperAngleStep.Value;
        u.MaxMatches = (int)_upperMaxMatches.Value;
        u.OverlapThreshold = (double)_upperOverlap.Value;
        u.Polarity = _upperPolarity.SelectedItem?.ToString() ?? "自动";
        u.OutputAngle = _upperOutputAngle.Checked;
        u.PreRotateAtPick = _upperPreRotate.Checked;
        u.PickOffsetX = (double)_upperOffsetX.Value;
        u.PickOffsetY = (double)_upperOffsetY.Value;
        u.EnableStabilityCheck = _upperStabilityEnable.Checked;
        u.StabilityDelayMs = (int)_upperStabilityDelay.Value;
        u.StabilityMaxShiftMm = (double)_upperStabilityShift.Value;
        u.StabilityMatchRadiusMm = (double)_upperStabilityRadius.Value;

        l.EnableCorrection = _lowerEnable.Checked;
        l.Symmetry = (SymmetryMode)Math.Max(0, _lowerSymmetry.SelectedIndex);
        l.ReferenceAngleDeg = (double)_lowerReference.Value;
        l.MinConfidence = (double)_lowerMinConfidence.Value;
        l.ScoreThreshold = (double)_lowerScore.Value;
        l.ContrastThreshold = (double)_lowerContrast.Value;
        l.AngleMinDeg = (double)_lowerAngleMin.Value;
        l.AngleMaxDeg = (double)_lowerAngleMax.Value;
        l.AngleStepDeg = (double)_lowerAngleStep.Value;
        l.MaxMatches = (int)_lowerMaxMatches.Value;
        l.OverlapThreshold = (double)_lowerOverlap.Value;
        l.Polarity = _lowerPolarity.SelectedItem?.ToString() ?? "自动";
        l.MaxCorrectionDeg = (double)_lowerMaxCorrection.Value;
        l.Direction = _lowerDirection.SelectedIndex == 1
            ? CorrectionDirection.Negative
            : CorrectionDirection.Positive;
        l.OutOfTolerance = (OutOfToleranceAction)Math.Max(
            0, _lowerOutOfTolerance.SelectedIndex);
        l.MockAngleErrorDeg = (double)_lowerMockError.Value;

        OperationResult result = _workcell.ProcessStore.Save();
        _status.Text = result.Success
            ? $"工艺参数已保存：{_workcell.ProcessStore.FilePath}"
            : "保存失败：" + result.Error;
        _workcell.Logger.Info(_status.Text);
    }

    // =====================================================================
    // 辅助
    // =====================================================================
    private static TabPage NewTab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.FromArgb(235, 237, 240) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    private static GroupBox NewGroup(string title) => new()
    {
        Text = title,
        Dock = DockStyle.Fill,
        Padding = new Padding(6),
        Margin = new Padding(4),
    };

    private static TableLayoutPanel FieldGrid(int rows)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = rows,
            Padding = new Padding(4),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < rows; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        }
        return grid;
    }

    private static void AddField(
        TableLayoutPanel grid, int row, string title, Control control, string? unit)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, 0, row);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(2, 3, 2, 3);
        grid.Controls.Add(control, 1, row);
        if (unit != null)
        {
            grid.Controls.Add(new Label
            {
                Text = unit,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.Gray,
                Margin = new Padding(4, 7, 0, 0),
            }, 2, row);
        }
    }

    private static NumericUpDown Num(
        decimal value, decimal min, decimal max, int decimals) => new()
    {
        Minimum = min,
        Maximum = max,
        DecimalPlaces = decimals,
        Increment = decimals > 0 ? 0.1m : 1m,
        Value = Math.Clamp(value, min, max),
        Width = 120,
        TextAlign = HorizontalAlignment.Right,
    };

    private static ComboBox Combo(params string[] items)
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 180,
        };
        combo.Items.AddRange(items);
        if (items.Length > 0)
        {
            combo.SelectedIndex = 0;
        }
        return combo;
    }

    private static Button MakeButton(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 30,
        Margin = new Padding(2, 4, 2, 2),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(46, 125, 50),
        ForeColor = Color.White,
    };

    private static decimal Clamp(NumericUpDown control, double value)
        => Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private static void SelectCombo(ComboBox combo, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            combo.SelectedIndex = 0;
            return;
        }
        int index = combo.Items.IndexOf(text);
        combo.SelectedIndex = index >= 0 ? index : 0;
    }

    private static string NonEmpty(string? text, string fallback)
        => string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
}
