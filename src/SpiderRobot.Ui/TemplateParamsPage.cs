using SpiderRobot.Application;

namespace SpiderRobot.Ui;

/// <summary>
/// 模板参数设置页（新工艺）：
///   左侧菜单：相机设置 / 工艺设置 / 机器人设置 / 供料设置。
/// 相机设置复用原 VisionTeachingForm（Mock/MVS、ROI、学习模板、检测）；
/// 工艺设置 = 上相机找料参数 + 下相机纠偏参数 + 流程/PLC；
/// 机器人设置包含运动参数/点位参数/摆盘位置/补偿值；
/// 供料设置说明传送带/白色铁板/握手。旧的柔振设置代码保留但不再挂菜单。
/// </summary>
public sealed class TemplateParamsPage : Form
{
    private readonly OfflineWorkcell _workcell;
    private readonly Panel _content = new();
    private readonly Dictionary<string, Control> _pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _menuButtons = new(StringComparer.Ordinal);
    private readonly List<Form> _embeddedForms = new();
    private string _current = "";

    public TemplateParamsPage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Text = "模板参数设置";
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(235, 237, 240);

        BuildLayout();
        SelectPage("camera");
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var menu = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.FromArgb(28, 31, 38),
            Padding = new Padding(6, 10, 6, 0),
        };
        AddMenuButton(menu, "camera", "相机设置");
        AddMenuButton(menu, "lower", "下相机（纠偏）");
        AddMenuButton(menu, "process", "工艺设置");
        AddMenuButton(menu, "robot", "机器人设置");
        AddMenuButton(menu, "feed", "供料设置");
        root.Controls.Add(menu, 0, 0);

        _content.Dock = DockStyle.Fill;
        _content.BackColor = Color.FromArgb(235, 237, 240);
        _content.Padding = new Padding(4);
        root.Controls.Add(_content, 1, 0);

        var cameraForm = new VisionTeachingForm(_workcell)
        {
            TopLevel = false,
            FormBorderStyle = FormBorderStyle.None,
            Dock = DockStyle.Fill,
            Visible = false,
        };
        _content.Controls.Add(cameraForm);
        cameraForm.Show();
        cameraForm.Hide();
        _embeddedForms.Add(cameraForm);
        _pages["camera"] = cameraForm;

        var lowerPage = new LowerCameraPage(_workcell)
        {
            Dock = DockStyle.Fill,
            Visible = false,
        };
        var processPage = new ProcessSettingsPage(_workcell)
        {
            Dock = DockStyle.Fill,
            Visible = false,
        };
        var robotPage = new RobotSettingsPage(_workcell)
        {
            Dock = DockStyle.Fill,
            Visible = false,
        };
        var feedPage = new FeedSettingsPage(_workcell)
        {
            Dock = DockStyle.Fill,
            Visible = false,
        };
        _content.Controls.Add(lowerPage);
        _content.Controls.Add(processPage);
        _content.Controls.Add(robotPage);
        _content.Controls.Add(feedPage);
        _pages["lower"] = lowerPage;
        _pages["process"] = processPage;
        _pages["robot"] = robotPage;
        _pages["feed"] = feedPage;
    }

    private void AddMenuButton(FlowLayoutPanel menu, string key, string title)
    {
        var button = new Button
        {
            Text = title,
            Width = 118,
            Height = 52,
            Margin = new Padding(0, 0, 0, 6),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(44, 48, 58),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(70, 76, 88);
        button.Click += (_, _) => SelectPage(key);
        _menuButtons[key] = button;
        menu.Controls.Add(button);
    }

    private void SelectPage(string key)
    {
        if (!_pages.TryGetValue(key, out Control? page))
        {
            return;
        }

        _content.SuspendLayout();
        foreach (Control control in _pages.Values)
        {
            control.Visible = false;
        }
        page.Visible = true;
        page.BringToFront();
        _content.ResumeLayout();

        foreach ((string menuKey, Button button) in _menuButtons)
        {
            bool selected = menuKey == key;
            button.BackColor = selected
                ? Color.FromArgb(46, 125, 50)
                : Color.FromArgb(44, 48, 58);
            button.FlatAppearance.BorderColor = selected
                ? Color.LimeGreen
                : Color.FromArgb(70, 76, 88);
        }
        _current = key;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        foreach (Form form in _embeddedForms)
        {
            try { form.Close(); }
            catch { /* 关闭阶段忽略 */ }
        }
        base.OnFormClosed(e);
    }
}
