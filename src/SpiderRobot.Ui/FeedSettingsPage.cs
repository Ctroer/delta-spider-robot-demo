using SpiderRobot.Application;

namespace SpiderRobot.Ui;

/// <summary>
/// 供料设置（新工艺）：传送带 → 白色铁板 → 上相机找料。
/// 本页只做工艺说明和当前配置摘要；详细参数在“工艺设置”里。
/// 旧的“柔振设置”代码保留不删，等确认这台机器没有柔振盘后再决定是否移除。
/// </summary>
public sealed class FeedSettingsPage : UserControl
{
    public FeedSettingsPage(OfflineWorkcell workcell)
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "供料设置（传送带 / 白色铁板）",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold),
            ForeColor = Color.FromArgb(40, 44, 52),
        }, 0, 0);

        var feed = new GroupBox
        {
            Text = "当前供料方式",
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
        };
        var feedText = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Text =
                "传送带：由 PLC 控制启停；上位机只接收“允许取料”安全许可（Modbus 输入）。\r\n" +
                "白色铁板：位于蜘蛛手下方，零件从传送带末端陆续进入，板上可同时有多件。\r\n" +
                "上相机：固定安装在白板上方，俯拍整块白板，逐件输出 X/Y（可选 θ）。\r\n" +
                "取料策略：默认“拍一抓一”，每次取料前重新拍照，结果用后即弃。\r\n" +
                "静止模式：机械方案未定，当前可配置为不检查/连续两帧/PLC 停带/固定挡料/编码器跟随。",
            ForeColor = Color.FromArgb(55, 60, 70),
        };
        feed.Controls.Add(feedText);
        root.Controls.Add(feed, 0, 1);

        var handshake = new GroupBox
        {
            Text = "PLC 握手（可在工艺设置里改名称）",
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
        };
        var handshakeText = new Label
        {
            Dock = DockStyle.Fill,
            Text =
                "PLC → 上位机：允许取料、下料完成/新盘就绪、料盘到位（可选）\r\n" +
                "上位机 → PLC：放料完成（每件脉冲）、请求下料（放满 N 个）、报警/心跳\r\n" +
                "当前 N = " + workcell.ProcessSettings.PlacePointCount + " 个固定放料点。\r\n" +
                "所有名称都是可配置的，正式点位表确认后填 Modbus 地址/电平即可。",
            ForeColor = Color.FromArgb(55, 60, 70),
        };
        handshake.Controls.Add(handshakeText);
        root.Controls.Add(handshake, 0, 2);

        root.Controls.Add(new Label
        {
            Text = "注意：本机不使用柔振盘。旧的“柔振设置”页面代码仍保留，但主流程不再调用。",
            AutoSize = true,
            ForeColor = Color.Firebrick,
            Margin = new Padding(2, 12, 0, 0),
        }, 0, 3);
    }
}
