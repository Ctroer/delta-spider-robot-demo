using SpiderRobot.Application;

namespace SpiderRobot.Ui;

/// <summary>
/// 柔振设置页（参考《Delta 柔性上料设备使用说明书》V5.0 第 13 页）。
/// 当前没有柔振盘/料仓硬件，页面按说明书布局先做成 Mock：
/// 读取/写入、单一动作、动作组合、延时、料仓、光源都能操作并写日志，
/// 真机接入后把日志调用换成柔振通讯即可。
/// </summary>
public sealed class VibratorySettingsPage : UserControl
{
    private static readonly string[] ActionNames =
    {
        "左上", "上", "右上", "左", "右", "左下", "下", "右下",
        "横向收", "散开", "竖向收",
    };

    private readonly OfflineWorkcell _workcell;
    private readonly Label _currentAction = new()
    {
        AutoSize = true,
        Text = "当前动作：无",
        ForeColor = Color.DarkSlateGray,
    };
    private readonly NumericUpDown _strength = new()
    {
        Minimum = -10m, Maximum = 100m, Value = 50m, Width = 60,
    };
    private readonly NumericUpDown _frequency = new()
    {
        Minimum = -10m, Maximum = 100m, Value = 50m, Width = 60,
    };
    private readonly NumericUpDown _warehouseStrength = new()
    {
        Minimum = -10m, Maximum = 100m, Value = 50m, Width = 60,
    };
    private readonly NumericUpDown _warehouseFrequency = new()
    {
        Minimum = -10m, Maximum = 100m, Value = 50m, Width = 60,
    };
    private readonly NumericUpDown _warehouseTime = new()
    {
        Minimum = 0m, Maximum = 60000m, Value = 1000m, Width = 80,
    };
    private readonly NumericUpDown _backLight = new()
    {
        Minimum = 0m, Maximum = 100m, Value = 50m, Width = 60,
    };
    private readonly NumericUpDown _forwardLight = new()
    {
        Minimum = 0m, Maximum = 100m, Value = 50m, Width = 60,
    };
    private readonly TextBox _archiveName = new() { Text = "未命名", Width = 140 };
    private readonly Label _status = new()
    {
        AutoSize = true,
        ForeColor = Color.DarkSlateGray,
    };
    private readonly ComboBox[][] _comboActions = new ComboBox[2][];
    private readonly NumericUpDown[][] _comboTimes = new NumericUpDown[2][];
    private readonly Dictionary<string, NumericUpDown> _delayFields =
        new(StringComparer.Ordinal);

    public VibratorySettingsPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        Log("柔振设置页已打开（Mock：未接柔振盘，参数只保存在当前界面）。");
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
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        Controls.Add(root);

        root.Controls.Add(BuildTopBar(), 0, 0);
        root.Controls.Add(_status, 0, 2);

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        root.Controls.Add(body, 0, 1);

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0, 0, 8, 0),
        };
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        left.Controls.Add(BuildSingleActionGroup(), 0, 0);
        left.Controls.Add(BuildCombinationGroup(), 0, 1);
        body.Controls.Add(left, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
        right.Controls.Add(BuildWarehouseGroup(), 0, 0);
        right.Controls.Add(BuildDelayGroup(), 0, 1);
        right.Controls.Add(BuildLightGroup(), 0, 2);
        body.Controls.Add(right, 1, 0);
    }

    private Control BuildTopBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };

        var read = MakeButton("读取柔振参数", 120);
        read.Click += (_, _) => LogReadParameters();
        var write = MakeButton("写入柔振参数", 120);
        write.Click += (_, _) => LogWriteParameters();
        var stop = MakeButton("停止振动", 96);
        stop.Click += (_, _) =>
        {
            _currentAction.Text = "当前动作：无";
            Log("柔振停止（Mock）。");
        };

        bar.Controls.Add(read);
        bar.Controls.Add(write);
        bar.Controls.Add(stop);
        bar.Controls.Add(new Label
        {
            Text = "档案名称：",
            AutoSize = true,
            Margin = new Padding(16, 8, 2, 0),
        });
        bar.Controls.Add(_archiveName);
        var save = MakeButton("保存", 70);
        save.Click += (_, _) => Log(
            $"柔振档案“{_archiveName.Text.Trim()}”已保存（Mock，未落盘）。");
        bar.Controls.Add(save);
        bar.Controls.Add(new Label
        {
            Text = "Mock：未接柔振盘，参数只保存在当前界面",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(16, 9, 0, 0),
        });
        return bar;
    }

    private Control BuildSingleActionGroup()
    {
        var group = new GroupBox
        {
            Text = "单一动作设置（11 个动作）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 5,
        };
        for (int i = 0; i < 3; ++i)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
        }
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 22));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 22));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 22));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 17));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 17));

        AddActionButton(grid, "左上", 0, 0);
        AddActionButton(grid, "上", 1, 0);
        AddActionButton(grid, "右上", 2, 0);
        AddActionButton(grid, "左", 0, 1);
        AddActionButton(grid, "右", 2, 1);
        AddActionButton(grid, "左下", 0, 2);
        AddActionButton(grid, "下", 1, 2);
        AddActionButton(grid, "右下", 2, 2);

        AddActionButton(grid, "横向收", 0, 3);
        AddActionButton(grid, "散开", 1, 3);
        AddActionButton(grid, "竖向收", 2, 3);

        var paramRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        paramRow.Controls.Add(new Label
        {
            Text = "强度", AutoSize = true, Margin = new Padding(4, 7, 2, 0),
        });
        paramRow.Controls.Add(BuildStepper(_strength));
        paramRow.Controls.Add(new Label
        {
            Text = "频率", AutoSize = true, Margin = new Padding(12, 7, 2, 0),
        });
        paramRow.Controls.Add(BuildStepper(_frequency));
        var test = MakeButton("测试", 70);
        test.Click += (_, _) => Log(
            $"测试振动：动作={CurrentActionName()}，强度={_strength.Value}，" +
            $"频率={_frequency.Value}（Mock）。");
        paramRow.Controls.Add(test);
        paramRow.Controls.Add(_currentAction);
        grid.Controls.Add(paramRow, 0, 4);
        grid.SetColumnSpan(paramRow, 3);

        group.Controls.Add(grid);
        return group;
    }

    private void AddActionButton(
        TableLayoutPanel grid, string name, int column, int row)
    {
        var button = MakeButton(name, 0);
        button.Dock = DockStyle.Fill;
        button.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        button.Click += (_, _) =>
        {
            _currentAction.Text = "当前动作：" + name;
            Log($"柔振单一动作 {name}：强度={_strength.Value}，" +
                $"频率={_frequency.Value}（Mock）。");
        };
        grid.Controls.Add(button, column, row);
    }

    private Control BuildCombinationGroup()
    {
        var group = new GroupBox
        {
            Text = "动作组合 1 / 2（每组最多 5 个动作）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        for (int index = 0; index < 2; ++index)
        {
            _comboActions[index] = new ComboBox[5];
            _comboTimes[index] = new NumericUpDown[5];
            root.Controls.Add(BuildCombinationPanel(index), index, 0);
        }
        group.Controls.Add(root);
        return group;
    }

    private Control BuildCombinationPanel(int index)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 7,
            Padding = index == 0
                ? new Padding(0, 0, 6, 0)
                : new Padding(6, 0, 0, 0),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));

        var header = new Label
        {
            Text = $"组合 {index + 1}  动作 / 时间",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Margin = new Padding(0, 2, 0, 4),
        };
        panel.Controls.Add(header, 0, 0);
        panel.SetColumnSpan(header, 4);

        string[] defaults = index == 0
            ? new[] { "横向收", "竖向收", "散开", "无", "无" }
            : new[] { "横向收", "竖向收", "散开", "无", "无" };
        int[] times = index == 0
            ? new[] { 400, 200, 300, 0, 0 }
            : new[] { 100, 100, 200, 0, 0 };

        for (int row = 0; row < 5; ++row)
        {
            var combo = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
            };
            combo.Items.Add("无");
            combo.Items.AddRange(ActionNames);
            combo.SelectedItem = defaults[row];
            _comboActions[index][row] = combo;
            panel.Controls.Add(combo, 1, row + 1);

            var time = new NumericUpDown
            {
                Dock = DockStyle.Fill,
                Minimum = 0m,
                Maximum = 60000m,
                Increment = 50m,
                Value = times[row],
            };
            _comboTimes[index][row] = time;
            panel.Controls.Add(time, 2, row + 1);

            panel.Controls.Add(new Label
            {
                Text = "ms",
                AutoSize = true,
                ForeColor = Color.Gray,
                Margin = new Padding(3, 6, 0, 0),
            }, 3, row + 1);
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        var test = MakeButton("测试", 70);
        test.Click += (_, _) => LogCombination(index, "测试");
        var write = MakeButton("写入动作", 90);
        write.Click += (_, _) => LogCombination(index, "写入");
        buttons.Controls.Add(test);
        buttons.Controls.Add(write);
        panel.Controls.Add(buttons, 1, 6);
        panel.SetColumnSpan(buttons, 3);
        return panel;
    }

    private void LogCombination(int index, string action)
    {
        var parts = new List<string>();
        for (int row = 0; row < 5; ++row)
        {
            string name = _comboActions[index][row].SelectedItem?.ToString() ?? "无";
            if (name != "无")
            {
                parts.Add($"{name} {_comboTimes[index][row].Value}ms");
            }
        }
        Log($"动作组合 {index + 1} {action}：" +
            (parts.Count == 0 ? "（空）" : string.Join(" → ", parts)) + "（Mock）");
    }

    private Control BuildWarehouseGroup()
    {
        var group = new GroupBox
        {
            Text = "一体式料仓设置",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 3,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        for (int i = 0; i < 3; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        }

        AddLabeledControl(grid, 0, 0, "强度", BuildStepper(_warehouseStrength));
        AddLabeledControl(grid, 0, 1, "频率", BuildStepper(_warehouseFrequency));
        AddLabeledControl(grid, 0, 2, "时间", _warehouseTime);
        grid.Controls.Add(new Label
        {
            Text = "ms",
            AutoSize = true,
            ForeColor = Color.Gray,
            Margin = new Padding(3, 7, 0, 0),
        }, 2, 2);

        var test = MakeButton("测试料仓", 90);
        test.Click += (_, _) => Log(
            $"一体式料仓测试：强度={_warehouseStrength.Value}，" +
            $"频率={_warehouseFrequency.Value}，时间={_warehouseTime.Value}ms（Mock）。");
        grid.Controls.Add(test, 3, 2);

        group.Controls.Add(grid);
        return group;
    }

    private Control BuildDelayGroup()
    {
        var group = new GroupBox
        {
            Text = "延时设置",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 6,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18));
        for (int i = 0; i < 6; ++i)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        }

        (string Name, decimal Value)[] fields =
        {
            ("料仓补料时间", 500),
            ("料仓补料后延时", 50),
            ("取料后延时振动", 100),
            ("振动后相机1拍照延时", 500),
            ("补料后相机1拍照延时", 500),
            ("二级料仓补料时间", 1000),
        };

        for (int row = 0; row < fields.Length; ++row)
        {
            var rowPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0),
            };

            var value = new NumericUpDown
            {
                Width = 90,
                Minimum = 0m,
                Maximum = 60000m,
                Increment = 10m,
                Value = fields[row].Value,
                Margin = new Padding(2, 4, 4, 0),
            };
            _delayFields[fields[row].Name] = value;

            rowPanel.Controls.Add(new Label
            {
                Text = fields[row].Name,
                AutoSize = false,
                Width = 180,
                Height = 22,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.DimGray,
                Margin = new Padding(2, 5, 0, 0),
            });
            rowPanel.Controls.Add(value);
            rowPanel.Controls.Add(new Label
            {
                Text = "ms",
                AutoSize = true,
                ForeColor = Color.Gray,
                Margin = new Padding(3, 8, 0, 0),
            });

            grid.Controls.Add(rowPanel, 0, row);
            grid.SetColumnSpan(rowPanel, 3);
        }

        group.Controls.Add(grid);
        return group;
    }

    private Control BuildLightGroup()
    {
        var group = new GroupBox
        {
            Text = "光源设置（标准版只配背光源）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(new Label
        {
            Text = "背光亮度", AutoSize = true, Anchor = AnchorStyles.Left,
        }, 0, 0);
        grid.Controls.Add(BuildStepper(_backLight), 1, 0);
        grid.Controls.Add(new Label
        {
            Text = "正向亮度", AutoSize = true, Anchor = AnchorStyles.Left,
        }, 0, 1);
        grid.Controls.Add(BuildStepper(_forwardLight), 1, 1);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        var on = MakeButton("启动光源", 90);
        on.Click += (_, _) => Log(
            $"光源已打开：背光={_backLight.Value}，正向={_forwardLight.Value}（Mock）。");
        var off = MakeButton("关闭光源", 90);
        off.Click += (_, _) => Log("光源已关闭（Mock）。");
        var save = MakeButton("保存光源参数", 110);
        save.Click += (_, _) => Log(
            $"光源参数已保存：背光={_backLight.Value}，正向={_forwardLight.Value}（Mock）。");
        buttons.Controls.Add(on);
        buttons.Controls.Add(off);
        buttons.Controls.Add(save);
        grid.Controls.Add(buttons, 0, 2);
        grid.SetColumnSpan(buttons, 2);

        group.Controls.Add(grid);
        return group;
    }

    private void AddLabeledControl(
        TableLayoutPanel grid, int labelColumn, int row, string title, Control control)
    {
        grid.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.DimGray,
        }, labelColumn, row);
        control.Dock = DockStyle.Fill;
        grid.Controls.Add(control, labelColumn + 1, row);
    }

    private Control BuildStepper(NumericUpDown value)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0),
        };
        panel.Controls.Add(StepButton(value, -10m));
        panel.Controls.Add(StepButton(value, -1m));
        panel.Controls.Add(value);
        panel.Controls.Add(StepButton(value, +1m));
        panel.Controls.Add(StepButton(value, +10m));
        return panel;
    }

    private static Button StepButton(NumericUpDown value, decimal delta)
    {
        var button = new Button
        {
            Text = delta > 0 ? "+" + delta : delta.ToString(),
            Width = 34,
            Height = 24,
            Margin = new Padding(1, 1, 1, 0),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei UI", 8F),
        };
        button.Click += (_, _) =>
        {
            decimal next = value.Value + delta;
            value.Value = Math.Clamp(next, value.Minimum, value.Maximum);
        };
        return button;
    }

    private string CurrentActionName()
    {
        string text = _currentAction.Text;
        int index = text.IndexOf('：');
        return index >= 0 ? text[(index + 1)..] : text;
    }

    private void LogReadParameters()
    {
        Log("读取柔振参数（Mock）：已载入默认参数。");
    }

    private void LogWriteParameters()
    {
        string delays = string.Join("，",
            _delayFields.Select(pair => $"{pair.Key}={pair.Value.Value}ms"));
        Log($"写入柔振参数（Mock）：强度={_strength.Value}，频率={_frequency.Value}；" +
            $"延时：{delays}。");
    }

    private void Log(string message)
    {
        _workcell.Logger.Info(message);
        _status.Text = message;
    }

    private static Button MakeButton(string text, int width) => new()
    {
        Text = text,
        Width = width,
        Height = 28,
        Margin = new Padding(3),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(90, 94, 102),
        ForeColor = Color.White,
    };
}
