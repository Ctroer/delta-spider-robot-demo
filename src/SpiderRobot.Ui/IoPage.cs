using SpiderRobot.Application;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Ui;

/// <summary>
/// IO 参数设置页：软件模拟安全输入 + IO 点位占位表。
/// 真实点位表、Modbus 地址、输入输出极性要等电气/PLC 确认后填入。
/// </summary>
public sealed class IoPage : UserControl
{
    private readonly OfflineWorkcell _workcell;
    private readonly CheckBox _estop = new() { Text = "急停按下", AutoSize = true };
    private readonly CheckBox _door = new() { Text = "安全门打开", AutoSize = true };
    private readonly CheckBox _air = new() { Text = "气压正常", AutoSize = true, Checked = true };
    private readonly CheckBox _controller = new() { Text = "控制器心跳正常", AutoSize = true, Checked = true };
    private readonly CheckBox _vision = new() { Text = "视觉心跳正常", AutoSize = true, Checked = true };
    private readonly CheckBox _servo = new() { Text = "伺服故障", AutoSize = true };
    private readonly Label _status = new();
    private bool _loading;

    public IoPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        Font = new Font("Microsoft YaHei UI", 9F);
        BuildLayout();
        LoadInputsFromWorkcell();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(8),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 320));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var safetyGroup = new GroupBox
        {
            Text = "安全输入（软件模拟，仅用于离线测试；硬线 STO/安全回路不可替代）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var safetyPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = true,
        };
        safetyPanel.Controls.AddRange(new Control[]
        {
            _estop, _door, _air, _controller, _vision, _servo,
        });
        foreach (Control control in safetyPanel.Controls)
        {
            if (control is CheckBox check)
            {
                check.Margin = new Padding(10, 8, 10, 8);
                check.CheckedChanged += (_, _) => ApplyInputs();
            }
        }
        safetyGroup.Controls.Add(safetyPanel);
        root.Controls.Add(safetyGroup, 0, 0);

        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Color.DarkSlateGray;
        _status.Text = "";
        root.Controls.Add(_status, 0, 1);

        var ioGroup = new GroupBox
        {
            Text = "IO 点位表（占位，待电气/PLC 提供正式点位表）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Color.White,
        };
        grid.Columns.Add("addr", "地址");
        grid.Columns.Add("name", "名称");
        grid.Columns.Add("dir", "方向");
        grid.Columns.Add("note", "说明");
        grid.Rows.Add("X0", "急停", "输入", "硬件常闭/常开待确认");
        grid.Rows.Add("X1", "安全门", "输入", "安全继电器输出");
        grid.Rows.Add("X2", "气压正常", "输入", "气压开关");
        grid.Rows.Add("X3", "真空确认", "输入", "负压开关");
        grid.Rows.Add("X4", "上位机心跳", "输入", "PLC 监视上位机");
        grid.Rows.Add("Y0", "真空 ON", "输出", "吸盘真空阀");
        grid.Rows.Add("Y1", "破真空/吹气", "输出", "吹气阀");
        grid.Rows.Add("Y2", "启动灯", "输出", "三色灯");
        grid.Rows.Add("Y3", "报警灯", "输出", "三色灯");
        ioGroup.Controls.Add(grid);
        root.Controls.Add(ioGroup, 0, 2);

        var note = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.Gray,
            Text = "说明：\r\n" +
                   "1. 上面的安全输入会直接进入 SafetyMonitor；急停勾选会立即 Stop 所有轴并进入 Faulted。\r\n" +
                   "2. 复位顺序：取消勾选 → 故障复位（回零）。\r\n" +
                   "3. Modbus 40001 对应 PDU 地址 0，实际地址以 PLC 点位表为准。\r\n" +
                   "4. 正式点位表确认后，把这张表换成配置化读写，不要在代码里写死。",
        };
        root.Controls.Add(note, 0, 3);
    }

    private void LoadInputsFromWorkcell()
    {
        _loading = true;
        SafetyInputs inputs = _workcell.Safety.Inputs;
        _estop.Checked = inputs.EmergencyStopPressed;
        _door.Checked = inputs.SafetyDoorOpen;
        _air.Checked = inputs.AirPressureOk;
        _controller.Checked = inputs.ControllerHeartbeatOk;
        _vision.Checked = inputs.VisionHeartbeatOk;
        _servo.Checked = inputs.ServoFault;
        _loading = false;
        RefreshStatus();
    }

    private void ApplyInputs()
    {
        if (_loading)
        {
            return;
        }

        _workcell.Safety.SetInputs(new SafetyInputs
        {
            EmergencyStopPressed = _estop.Checked,
            SafetyDoorOpen = _door.Checked,
            AirPressureOk = _air.Checked,
            ControllerHeartbeatOk = _controller.Checked,
            VisionHeartbeatOk = _vision.Checked,
            ServoFault = _servo.Checked,
        });
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        SafetyStatus status = _workcell.Safety.Evaluate();
        _status.Text = "当前安全状态：" + status +
                       (status.CanMotion ? "（允许运动）" : "（禁止运动）");
        _status.ForeColor = status.CanMotion ? Color.DarkGreen : Color.Firebrick;
    }
}
