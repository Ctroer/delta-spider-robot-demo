using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Core.Points;
using SpiderRobot.Core.StateMachine;

namespace SpiderRobot.Ui;

/// <summary>
/// 机器人设置页（参考《Delta 柔性上料设备使用说明书》V5.0 第 7~12 页）：
///   运动参数 / 点位参数 / 摆盘位置 / 补偿值设置。
/// 点位示教和摆盘生成可以直接用当前 MotionService/PointRepository 跑 Mock；
/// 其余参数先保存在界面内，后续再落盘到配方档案。
/// </summary>
public sealed class RobotSettingsPage : UserControl
{
    private readonly OfflineWorkcell _workcell;
    private readonly List<PointRow> _pointRows = new();
    private readonly Label _status = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
    };

    private readonly NumericUpDown _safeHeight = Num(10m, -999m, 999m);
    private readonly NumericUpDown _trayRows = Num(3m, 1m, 50m);
    private readonly NumericUpDown _trayColumns = Num(7m, 1m, 50m);
    private readonly NumericUpDown _placeHeight = Num(-50m, -999m, 999m);
    private readonly NumericUpDown _placeAngle = Num(0m, -360m, 360m);
    private readonly NumericUpDown _moduleCount = Num(1m, 1m, 20m);
    private readonly NumericUpDown _leftTopX = Num(0m);
    private readonly NumericUpDown _leftTopY = Num(0m);
    private readonly NumericUpDown _rightTopX = Num(200m);
    private readonly NumericUpDown _rightTopY = Num(0m);
    private readonly NumericUpDown _leftBottomX = Num(0m);
    private readonly NumericUpDown _leftBottomY = Num(150m);
    private readonly NumericUpDown _rightBottomX = Num(200m);
    private readonly NumericUpDown _rightBottomY = Num(150m);
    private readonly TrayPreview _trayPreview = new();

    public RobotSettingsPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        LoadPoints();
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
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        _status.Text = "机器人设置：运动参数/点位/摆盘/补偿。点示教前请先连接并回零。";
        root.Controls.Add(_status, 0, 0);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(NewTab("运动参数", BuildMotionParamsTab()));
        tabs.TabPages.Add(NewTab("点位参数", BuildPointParamsTab()));
        tabs.TabPages.Add(NewTab("摆盘位置", BuildTrayTab()));
        tabs.TabPages.Add(NewTab("补偿值设置", BuildCompensationTab()));
        root.Controls.Add(tabs, 0, 1);
    }

    private static TabPage NewTab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.FromArgb(235, 237, 240) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    // =====================================================================
    // 运动参数
    // =====================================================================
    private Control BuildMotionParamsTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(4),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 260));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 260));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

        root.Controls.Add(BuildSpeedGroup(), 0, 0);
        root.Controls.Add(BuildDelayGroup(), 1, 0);
        root.Controls.Add(BuildPickSettingsGroup(), 0, 1);
        root.Controls.Add(BuildPlaceSettingsGroup(), 1, 1);

        var saveRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
        };
        var save = MakeButton("保存运动参数", 130);
        save.Click += (_, _) => Log("运动参数已保存（Mock，当前仅保存在界面内）。");
        saveRow.Controls.Add(save);
        saveRow.Controls.Add(new Label
        {
            Text = "说明：Z 轴二段速用于取/放料最后一段减速；延时单位毫秒。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(10, 8, 0, 0),
        });
        root.Controls.Add(saveRow, 0, 2);
        root.SetColumnSpan(saveRow, 2);

        scroll.Controls.Add(root);
        return scroll;
    }

    private GroupBox BuildSpeedGroup()
    {
        var group = NewGroup("速度设置");
        var grid = FieldGrid(6);
        int row = 0;
        AddField(grid, row++, "自动运行速率", Num(100m, 0m, 100m), "%");
        AddField(grid, row++, "Z轴取料速度", Num(89m, 0m, 100m), "%");
        AddField(grid, row++, "Z轴放料速度", Num(86m, 0m, 100m), "%");
        AddField(grid, row++, "慢速距离", Num(5m, 0m, 100m), "mm");

        var twoSpeedPick = new CheckBox { Text = "Z轴取料二段速", AutoSize = true };
        grid.Controls.Add(twoSpeedPick, 0, row);
        AddField(grid, row, "慢速速度%", Num(30m, 0m, 100m), null, 1);
        ++row;
        var twoSpeedPlace = new CheckBox { Text = "Z轴放料二段速", AutoSize = true };
        grid.Controls.Add(twoSpeedPlace, 0, row);
        AddField(grid, row, "慢速速度%", Num(30m, 0m, 100m), null, 1);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildDelayGroup()
    {
        var group = NewGroup("延时设置");
        var grid = FieldGrid(4);
        int row = 0;
        AddField(grid, row++, "吸气延时", Num(30m), "ms");
        AddField(grid, row++, "吹气前等待", Num(0m), "ms");
        AddField(grid, row++, "吹气时间", Num(15m), "ms");
        AddField(grid, row++, "吹气后等待", Num(0m), "ms");
        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildPickSettingsGroup()
    {
        var group = NewGroup("取料设置");
        var grid = FieldGrid(7);
        int row = 0;

        var pickMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
        };
        pickMode.Items.AddRange(new object[] { "吸料", "夹料", "内撑料" });
        pickMode.SelectedIndex = 0;
        AddField(grid, row++, "取料方式", pickMode);

        var feedMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
        };
        feedMode.Items.AddRange(new object[] { "柔振上料", "皮带上料" });
        feedMode.SelectedIndex = 0;
        AddField(grid, row++, "上料方式", feedMode);

        var heightComp = new CheckBox
        {
            Text = "启用物料高度补偿",
            AutoSize = true,
            Checked = true,
        };
        grid.Controls.Add(heightComp, 0, row);
        grid.SetColumnSpan(heightComp, 2);
        ++row;
        AddField(grid, row++, "相机高度", Num(530m), "mm");
        AddField(grid, row++, "物料高度", Num(1.2m, 0m, 100m, 2), "mm");

        var vibrate = new CheckBox { Text = "拍照前先振动", AutoSize = true };
        grid.Controls.Add(vibrate, 0, row);
        grid.SetColumnSpan(vibrate, 2);
        ++row;
        var onceCamera = new CheckBox { Text = "取一次拍一次", AutoSize = true };
        grid.Controls.Add(onceCamera, 0, row);
        grid.SetColumnSpan(onceCamera, 2);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildPlaceSettingsGroup()
    {
        var group = NewGroup("放料设置");
        var grid = FieldGrid(4);
        int row = 0;

        var placeMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
        };
        placeMode.Items.AddRange(new object[] { "定点放料", "摆盘", "定点摆盘" });
        placeMode.SelectedIndex = 0;
        AddField(grid, row++, "放料方式", placeMode);
        AddField(grid, row++, "堆垛高度", Num(1m, 0m, 99m), "层");

        var alwaysBlow = new CheckBox { Text = "放料后一直吹气", AutoSize = true };
        grid.Controls.Add(alwaysBlow, 0, row);
        grid.SetColumnSpan(alwaysBlow, 2);
        ++row;

        grid.Controls.Add(new Label
        {
            Text = "放料方式=定点放料时，点位参数页的放料位 1~N 生效（N 在工艺设置里，默认 7）。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(2, 8, 0, 0),
        }, 0, row);
        grid.SetColumnSpan(grid.GetControlFromPosition(0, row)!, 2);

        group.Controls.Add(grid);
        return group;
    }

    // =====================================================================
    // 点位参数
    // =====================================================================
    private Control BuildPointParamsTab()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(4),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        top.Controls.Add(new Label
        {
            Text = "安全高度",
            AutoSize = true,
            Margin = new Padding(4, 8, 4, 0),
        });
        top.Controls.Add(_safeHeight);
        top.Controls.Add(new Label
        {
            Text = "mm（JUMP 时抬升高度）",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(4, 8, 16, 0),
        });
        var saveAll = MakeButton("全部保存", 90);
        saveAll.Click += (_, _) => SaveAllPoints();
        top.Controls.Add(saveAll);

        var resetLower = MakeButton("下相机默认", 100);
        resetLower.Click += (_, _) =>
        {
            PointRow? lower = _pointRows.FirstOrDefault(p => p.Name == "下相机拍照位");
            if (lower == null)
            {
                return;
            }
            lower.X.Value = 250;
            lower.Y.Value = 220;
            lower.Z.Value = -50;
            lower.A.Value = 0;
            SavePoint(lower);
            Log("下相机拍照位已恢复默认 (250,220,-50,0)。");
        };
        top.Controls.Add(resetLower);

        top.Controls.Add(new Label
        {
            Text = "“记录当前”=把机器人当前位姿写入该行；输入坐标后点该行“保存”。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(12, 8, 0, 0),
        });
        root.Controls.Add(top, 0, 0);

        var group = NewGroup("点位参数（X/Y/Z mm，A 度）");
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 9,
            Padding = new Padding(4),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        for (int i = 0; i < 4; ++i)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
        }
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

        string[] headers = { "点位", "X", "Y", "Z", "A", "记录当前", "保存", "移动", "下降" };
        for (int i = 0; i < headers.Length; ++i)
        {
            grid.Controls.Add(new Label
            {
                Text = headers[i],
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(50, 54, 60),
                Margin = new Padding(3, 4, 0, 4),
            }, i, 0);
        }

        (string Name, bool FixedPlace)[] rows =
        {
            ("待机位", false),
            ("物料抛料位", false),
            ("底部纠偏位1", false),
            ("取料位1", false),
            ("下相机拍照位", false),
            ("放料中转位", false),
            ("等待允许信号位", false),
            ("放料位1", true),
            ("放料位2", true),
            ("放料位3", true),
            ("放料位4", true),
            ("放料位5", true),
            ("放料位6", true),
            ("放料位7", true),
            ("放料位8", true),
            ("放料位9", true),
            ("放料位10", true),
        };

        int gridRow = 1;
        foreach ((string name, bool fixedPlace) in rows)
        {
            var row = new PointRow(name, fixedPlace);
            _pointRows.Add(row);
            AddPointRow(grid, gridRow++, row);
        }

        scroll.Controls.Add(grid);
        group.Controls.Add(scroll);
        root.Controls.Add(group, 0, 1);
        return root;
    }

    private void AddPointRow(TableLayoutPanel grid, int gridRow, PointRow row)
    {
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        grid.Controls.Add(new Label
        {
            Text = row.Name,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = row.IsFixedPlace ? Color.DimGray : Color.Black,
            Margin = new Padding(3, 8, 0, 0),
        }, 0, gridRow);

        grid.Controls.Add(row.X, 1, gridRow);
        grid.Controls.Add(row.Y, 2, gridRow);
        grid.Controls.Add(row.Z, 3, gridRow);
        grid.Controls.Add(row.A, 4, gridRow);

        var teach = MakeButton("记录当前", 68);
        teach.Click += (_, _) => TeachPoint(row);
        grid.Controls.Add(teach, 5, gridRow);

        var save = MakeButton("保存", 56);
        save.Click += (_, _) => SavePointFromFields(row);
        grid.Controls.Add(save, 6, gridRow);

        var above = MakeButton("移动到上方", 88);
        above.Click += (_, _) => MovePoint(row, above: true);
        grid.Controls.Add(above, 7, gridRow);

        var down = MakeButton("下降到目标", 88);
        down.Click += (_, _) => MovePoint(row, above: false);
        grid.Controls.Add(down, 8, gridRow);
    }

    private void TeachPoint(PointRow row)
    {
        if (_workcell.Motion.State == CellState.Disconnected)
        {
            Log("请先连接并回零，再示教。");
            return;
        }

        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (!position.Success)
        {
            Log("读取当前位置失败：" + position.Error);
            return;
        }

        double[] p = position.Value!;

        if (row.Name == "下相机拍照位" &&
            TryFindOverlappingPlace(p, out string placeName))
        {
            DialogResult confirm = MessageBox.Show(
                this,
                $"当前位置与 {placeName} 重叠（X/Y/Z/A 几乎相同）。\r\n" +
                "仍要把“下相机拍照位”示教到这里吗？\r\n\r\n" +
                "提示：如果只是想保存输入的坐标，请点该行的“保存”，不要点“记录当前”。",
                "确认示教",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes)
            {
                Log("已取消记录：下相机拍照位保持原值。");
                return;
            }
        }

        row.X.Value = ClampValue(row.X, p[0]);
        row.Y.Value = ClampValue(row.Y, p[1]);
        row.Z.Value = ClampValue(row.Z, p[2]);
        row.A.Value = ClampValue(row.A, p[3]);
        SavePoint(row);
        Log($"{row.Name} 已记录当前位姿：X {p[0]:F2} Y {p[1]:F2} Z {p[2]:F2} A {p[3]:F2}。");
    }

    private bool TryFindOverlappingPlace(double[] p, out string placeName)
    {
        foreach (PointRow place in _pointRows.Where(r => r.IsFixedPlace))
        {
            if (Math.Abs((double)place.X.Value - p[0]) < 1.0 &&
                Math.Abs((double)place.Y.Value - p[1]) < 1.0 &&
                Math.Abs((double)place.Z.Value - p[2]) < 1.0 &&
                Math.Abs((double)place.A.Value - p[3]) < 1.0)
            {
                placeName = place.Name;
                return true;
            }
        }
        placeName = "";
        return false;
    }

    private void SavePointFromFields(PointRow row)
    {
        SavePoint(row);
        Log($"{row.Name} 坐标已保存（未读取当前位姿）：" +
            $"X {row.X.Value:F2} Y {row.Y.Value:F2} Z {row.Z.Value:F2} A {row.A.Value:F2}。");
    }

    private static decimal ClampValue(NumericUpDown control, double value)
        => Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private void MovePoint(PointRow row, bool above)
    {
        if (_workcell.Motion.State != CellState.Idle)
        {
            Log("请先连接并回零，且当前空闲。");
            return;
        }

        RobotPoint point = row.ToPoint((double)_safeHeight.Value);
        OperationResult result = above
            ? _workcell.Motion.MoveSafeZ(point)
            : _workcell.Motion.MoveTo(point);
        Log(result.Success
            ? $"{row.Name}：{(above ? "已移动到上方" : "已下降到目标点")}。"
            : $"{row.Name} 运动失败：{result.Error}");
    }

    private void SavePoint(PointRow row)
    {
        _workcell.Points.Upsert(row.ToPoint((double)_safeHeight.Value));
        _workcell.Points.Save();
    }

    private void SaveAllPoints()
    {
        foreach (PointRow row in _pointRows)
        {
            _workcell.Points.Upsert(row.ToPoint((double)_safeHeight.Value));
        }
        _workcell.Points.Save();
        Log($"已保存 {_pointRows.Count} 个点位到 data/points.json。");
    }

    private void LoadPoints()
    {
        _workcell.Points.Load();
        foreach (PointRow row in _pointRows)
        {
            if (!_workcell.Points.TryGet(row.Name, out RobotPoint? point) || point == null)
            {
                continue;
            }
            row.X.Value = ClampValue(row.X, point.X);
            row.Y.Value = ClampValue(row.Y, point.Y);
            row.Z.Value = ClampValue(row.Z, point.Z);
            row.A.Value = ClampValue(row.A, point.R);
        }
    }

    // =====================================================================
    // 摆盘位置
    // =====================================================================
    private Control BuildTrayTab()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(4),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));

        var left = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var leftLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 3,
        };
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 270));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        leftLayout.Controls.Add(BuildRectangleTrayGroup(), 0, 0);
        leftLayout.Controls.Add(BuildCircularTrayGroup(), 0, 1);
        leftLayout.Controls.Add(BuildBadPointGroup(), 0, 2);
        left.Controls.Add(leftLayout);
        root.Controls.Add(left, 0, 0);

        var previewGroup = NewGroup("摆盘预览（左上/右上/左下 三点定阵列）");
        _trayPreview.Dock = DockStyle.Fill;
        previewGroup.Controls.Add(_trayPreview);
        root.Controls.Add(previewGroup, 1, 0);

        return root;
    }

    private GroupBox BuildRectangleTrayGroup()
    {
        var group = NewGroup("矩形摆盘");
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 6,
            RowCount = 7,
            Padding = new Padding(6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        for (int i = 0; i < 7; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        }

        AddTrayField(grid, 0, 0, "行数", _trayRows);
        AddTrayField(grid, 2, 0, "列数", _trayColumns);
        AddTrayField(grid, 4, 0, "模块数", _moduleCount);

        grid.Controls.Add(new Label
        {
            Text = "X",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.Gray,
        }, 1, 1);
        grid.Controls.Add(new Label
        {
            Text = "Y",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.Gray,
        }, 2, 1);

        AddCornerRow(grid, 2, "左上", _leftTopX, _leftTopY,
            () => TeachCorner(_leftTopX, _leftTopY));
        AddCornerRow(grid, 3, "右上", _rightTopX, _rightTopY,
            () => TeachCorner(_rightTopX, _rightTopY));
        AddCornerRow(grid, 4, "左下", _leftBottomX, _leftBottomY,
            () => TeachCorner(_leftBottomX, _leftBottomY));
        AddCornerRow(grid, 5, "右下", _rightBottomX, _rightBottomY,
            () => TeachCorner(_rightBottomX, _rightBottomY));

        AddTrayField(grid, 0, 6, "放料高度", _placeHeight);
        AddTrayField(grid, 2, 6, "放料角度", _placeAngle);

        var generate = MakeButton("生成预览", 96);
        generate.Click += (_, _) => GenerateTrayPreview();
        grid.Controls.Add(generate, 4, 6);
        grid.SetColumnSpan(generate, 2);

        group.Controls.Add(grid);
        return group;
    }

    private static void AddTrayField(
        TableLayoutPanel grid, int column, int row, string title, Control control)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, column, row);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(2, 3, 4, 3);
        grid.Controls.Add(control, column + 1, row);
    }

    private void AddCornerRow(
        TableLayoutPanel grid, int row, string title,
        NumericUpDown x, NumericUpDown y, Action teach)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, 0, row);
        grid.Controls.Add(x, 1, row);
        grid.Controls.Add(y, 2, row);
        var button = MakeButton("示教" + title, 88);
        button.Click += (_, _) => teach();
        grid.Controls.Add(button, 3, row);
        grid.SetColumnSpan(button, 3);
    }

    private void AddTeachButton(
        TableLayoutPanel grid, int column, int row, string text, Action action)
    {
        var button = MakeButton(text, 88);
        button.Click += (_, _) => action();
        button.Margin = new Padding(2, 3, 2, 3);
        grid.Controls.Add(button, column, row);
        grid.SetColumnSpan(button, 3);
    }

    private GroupBox BuildCircularTrayGroup()
    {
        var group = NewGroup("圆形摆盘");
        group.Controls.Add(new Label
        {
            Text = "3 个切点定圆心 + 半径/个数/圈数，等圆形摆盘模块接入后实现。\r\n" +
                   "当前先用矩形摆盘三点阵列。",
            Dock = DockStyle.Fill,
            ForeColor = Color.Gray,
            Padding = new Padding(8),
        });
        return group;
    }

    private GroupBox BuildBadPointGroup()
    {
        var group = NewGroup("坏点屏蔽");
        group.Controls.Add(new Label
        {
            Text = "行列从 0 开始；坏点列表存行号/列号，生成时跳过。" +
                   "（界面占位，等摆盘落盘时一起实现）",
            Dock = DockStyle.Fill,
            ForeColor = Color.Gray,
            Padding = new Padding(8),
        });
        return group;
    }

    private void TeachCorner(NumericUpDown x, NumericUpDown y)
    {
        if (_workcell.Motion.State == CellState.Disconnected)
        {
            Log("请先连接并回零，再示教摆盘角点。");
            return;
        }
        OperationResult<double[]> position = _workcell.Motion.ReadPosition();
        if (!position.Success)
        {
            Log("读取当前位置失败：" + position.Error);
            return;
        }
        x.Value = ClampValue(x, position.Value![0]);
        y.Value = ClampValue(y, position.Value![1]);
        Log($"摆盘角点已示教：X {x.Value:F2} Y {y.Value:F2}。");
    }

    private void GenerateTrayPreview()
    {
        var definition = new TrayDefinition
        {
            Name = "TeachTray",
            Origin = CornerPoint("左上", _leftTopX, _leftTopY),
            XEdge = CornerPoint("右上", _rightTopX, _rightTopY),
            YEdge = CornerPoint("左下", _leftBottomX, _leftBottomY),
            Rows = (int)_trayRows.Value,
            Columns = (int)_trayColumns.Value,
            SnakeOrder = true,
        };

        OperationResult<List<RobotPoint>> result = TrayPointGenerator.Generate(definition);
        if (!result.Success)
        {
            Log("摆盘生成失败：" + result.Error);
            return;
        }

        _trayPreview.Points = result.Value!;
        _trayPreview.Rows = (int)_trayRows.Value;
        _trayPreview.Columns = (int)_trayColumns.Value;
        _trayPreview.Invalidate();
        Log($"摆盘预览已生成：{(int)_trayRows.Value} 行 × {(int)_trayColumns.Value} 列 = " +
            $"{result.Value!.Count} 个放料点。");
    }

    private static RobotPoint CornerPoint(
        string name, NumericUpDown x, NumericUpDown y) => new()
    {
        Name = name,
        X = (double)x.Value,
        Y = (double)y.Value,
        Z = -50,
        R = 0,
        Speed = 300,
        Accel = 3000,
        SafeZ = 10,
    };

    // =====================================================================
    // 补偿值设置
    // =====================================================================
    private Control BuildCompensationTab()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(8),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var mode = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var pickComp = new RadioButton { Text = "取料补偿", Checked = true, AutoSize = true };
        var placeComp = new RadioButton { Text = "放料补偿", AutoSize = true };
        mode.Controls.Add(pickComp);
        mode.Controls.Add(placeComp);

        var nozzleGroup = NewGroup("吸嘴补偿（固定偏移）");
        var nozzleGrid = FieldGrid(4);
        AddField(nozzleGrid, 0, "X", Num(0m, -999m, 999m, 2), "mm");
        AddField(nozzleGrid, 1, "Y", Num(0m, -999m, 999m, 2), "mm");
        AddField(nozzleGrid, 2, "角度", Num(0m, -360m, 360m, 2), "度");
        nozzleGroup.Controls.Add(nozzleGrid);

        var levelGroup = NewGroup("四点调平（柔振盘面不平时启用）");
        var levelLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 180,
            ColumnCount = 5,
            RowCount = 5,
            Padding = new Padding(6),
        };
        for (int i = 0; i < 5; ++i)
        {
            levelLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        }
        var enable = new CheckBox { Text = "启用四点调平", AutoSize = true };
        levelLayout.Controls.Add(enable, 0, 0);
        levelLayout.SetColumnSpan(enable, 5);
        AddLevelRow(levelLayout, 1, "点1");
        AddLevelRow(levelLayout, 2, "点2");
        AddLevelRow(levelLayout, 3, "点3");
        AddLevelRow(levelLayout, 4, "点4");
        levelGroup.Controls.Add(levelLayout);

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
        };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        left.Controls.Add(mode, 0, 0);
        left.Controls.Add(nozzleGroup, 0, 1);
        left.Controls.Add(new Label
        {
            Text = "吸嘴补偿：对取料位/放料位做固定 X/Y/角度偏移；\r\n" +
                   "四点调平：示教柔振盘面 4 个角，按平面插值补偿 Z。",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(4, 8, 0, 0),
        }, 0, 2);

        root.Controls.Add(left, 0, 0);
        root.Controls.Add(levelGroup, 1, 0);
        return root;
    }

    private void AddLevelRow(TableLayoutPanel grid, int row, string title)
    {
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, 0, row);
        grid.Controls.Add(Num(0m), 1, row);
        grid.Controls.Add(Num(0m), 2, row);
        grid.Controls.Add(Num(-300m), 3, row);
        var teach = MakeButton("示教", 56);
        teach.Click += (_, _) => Log($"{title} 四点调平示教（Mock，待平面补偿实现）。");
        grid.Controls.Add(teach, 4, row);
    }

    // =====================================================================
    // 辅助
    // =====================================================================
    private GroupBox NewGroup(string title) => new()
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
        for (int i = 0; i < rows; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        }
        return grid;
    }

    private static void AddField(
        TableLayoutPanel grid, int row, string title, Control control,
        string? unit = null, int labelColumn = 0)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, labelColumn, row);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(2, 3, 2, 3);
        grid.Controls.Add(control, labelColumn + 1, row);
        if (unit != null)
        {
            grid.Controls.Add(new Label
            {
                Text = unit,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.Gray,
                Margin = new Padding(2, 7, 0, 0),
            }, labelColumn + 2, row);
        }
    }

    private static NumericUpDown Num(
        decimal value, decimal min = -999m, decimal max = 999m, int decimals = 2) => new()
    {
        Minimum = min,
        Maximum = max,
        DecimalPlaces = decimals,
        Increment = decimals > 0 ? 0.1m : 1m,
        Value = Math.Clamp(value, min, max),
        Width = 74,
        TextAlign = HorizontalAlignment.Right,
    };

    private void Log(string message)
    {
        _workcell.Logger.Info(message);
        _status.Text = message;
    }

    private static Button MakeButton(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 26,
        Margin = new Padding(2),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(90, 94, 102),
        ForeColor = Color.White,
    };

    private sealed class PointRow
    {
        public PointRow(string name, bool fixedPlace)
        {
            Name = name;
            IsFixedPlace = fixedPlace;
            X = Num(0m);
            Y = Num(0m);
            Z = Num(-50m);
            A = Num(0m, -360m, 360m);
        }

        public string Name { get; }
        public bool IsFixedPlace { get; }
        public NumericUpDown X { get; }
        public NumericUpDown Y { get; }
        public NumericUpDown Z { get; }
        public NumericUpDown A { get; }

        public RobotPoint ToPoint(double safeZ) => new()
        {
            Name = Name,
            X = (double)X.Value,
            Y = (double)Y.Value,
            Z = (double)Z.Value,
            R = (double)A.Value,
            Speed = 300,
            Accel = 3000,
            SafeZ = safeZ,
        };
    }

    /// <summary>矩形摆盘预览：画生成的点、行列方向和四角。</summary>
    private sealed class TrayPreview : Panel
    {
        private readonly Font _font = new("Consolas", 8F);

        public TrayPreview()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(30, 33, 40);
        }

        public IReadOnlyList<RobotPoint> Points { get; set; } = Array.Empty<RobotPoint>();
        public int Rows { get; set; }
        public int Columns { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            if (Points.Count == 0)
            {
                using var emptyFont = new Font("Microsoft YaHei UI", 9F);
                g.DrawString("设置行列和三个角点后，点“生成预览”",
                    emptyFont, Brushes.Gray, 12, 12);
                return;
            }

            double minX = Points.Min(p => p.X);
            double maxX = Points.Max(p => p.X);
            double minY = Points.Min(p => p.Y);
            double maxY = Points.Max(p => p.Y);
            double spanX = Math.Max(1, maxX - minX);
            double spanY = Math.Max(1, maxY - minY);
            float margin = 34;
            float scale = (float)Math.Min(
                (Width - margin * 2) / spanX,
                (Height - margin * 2) / spanY);
            if (scale <= 0)
            {
                scale = 1;
            }

            float OffsetX(double x) => margin + (float)((x - minX) * scale);
            float OffsetY(double y) => Height - margin - (float)((y - minY) * scale);

            using (var pointBrush = new SolidBrush(Color.DeepSkyBlue))
            using (var outline = new Pen(Color.FromArgb(90, 120, 160)))
            {
                for (int r = 0; r < Rows; ++r)
                {
                    for (int c = 0; c < Columns; ++c)
                    {
                        int index = r * Columns + c;
                        if (index >= Points.Count)
                        {
                            continue;
                        }
                        RobotPoint point = Points[index];
                        float x = OffsetX(point.X);
                        float y = OffsetY(point.Y);
                        g.FillEllipse(pointBrush, x - 4, y - 4, 8, 8);
                    }
                }

                foreach (RobotPoint point in Points)
                {
                    g.DrawRectangle(outline,
                        OffsetX(point.X) - 5, OffsetY(point.Y) - 5, 10, 10);
                }
            }

            using var infoBrush = new SolidBrush(Color.Gainsboro);
            g.DrawString($"{Rows} 行 × {Columns} 列 = {Points.Count} 点",
                _font, infoBrush, 10, 10);
            g.DrawString("X →", _font, Brushes.Orange, Width - 58, 10);
            g.DrawString("Y ↓", _font, Brushes.Orange, 10, Height - 22);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
