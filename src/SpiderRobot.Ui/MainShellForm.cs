using SpiderRobot.Application;

namespace SpiderRobot.Ui;

/// <summary>
/// HMI 主窗口（单窗口导航）：
///   工作界面 / 模板参数设置 / 相机-机械标定 / IO参数设置 / 运动监控及调试 /
///   打开档案 / 用户登录 / 关闭软件。
///
/// 除“用户登录”外，所有页面都嵌在同一个窗口里，不再弹出独立窗口。
/// 参考：需求\界面1.png 和 Delta柔性上料设备使用说明书.pdf 的顶部导航结构。
/// </summary>
public sealed class MainShellForm : Form
{
    private static readonly HashSet<string> AdminOnlyPages = new(StringComparer.Ordinal)
    {
        "vision", "calib", "io",
    };

    private readonly OfflineWorkcell _workcell = new(echoToConsole: false);
    private readonly Panel _content = new();
    private readonly Dictionary<string, Control> _pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NavItem> _navItems = new(StringComparer.Ordinal);
    private readonly List<Form> _embeddedForms = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };

    private readonly Label _bottomUser = new();
    private readonly Label _bottomState = new();
    private readonly Label _bottomClock = new();

    private WorkDashboardPage _dashboard = null!;
    private UserSession _session = new();
    private string _currentPage = "";
    private bool _closeConfirmed;

    public MainShellForm()
    {
        Text = "Delta 蜘蛛手上位机 · 柔性上料 HMI";
        Width = 1440;
        Height = 900;
        MinimumSize = new Size(1180, 760);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(235, 237, 240);
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildShell();
        BuildPages();
        _workcell.TryLoadLatestCalibration(out _);
        SelectPage("work");

        _timer.Tick += (_, _) =>
        {
            _bottomClock.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            _bottomState.Text = "状态：" + _workcell.Motion.State;
        };
        _timer.Start();

        FormClosing += OnFormClosing;

        // 现场调试快捷键：F1 工作 / F2 模板 / F3 标定 / F4 IO / F5 运动 / F6 档案 / F7 登录。
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            switch (e.KeyCode)
            {
                case Keys.F1: SelectPage("work"); break;
                case Keys.F2: OnNavActivated("vision"); break;
                case Keys.F3: OnNavActivated("calib"); break;
                case Keys.F4: OnNavActivated("io"); break;
                case Keys.F5: SelectPage("motion"); break;
                case Keys.F6: SelectPage("archive"); break;
                case Keys.F7: ShowLogin(); break;
            }
        };
    }

    private void BuildShell()
    {
        var nav = BuildNavBar();
        Controls.Add(nav);
        nav.BringToFront();

        _content.Dock = DockStyle.Fill;
        _content.BackColor = Color.FromArgb(235, 237, 240);
        _content.Padding = new Padding(4);
        Controls.Add(_content);
        _content.BringToFront();

        var bottom = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            BackColor = Color.FromArgb(38, 42, 50),
        };
        var bottomFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(10, 5, 10, 0),
        };
        _bottomUser.Text = "用户：操作员";
        _bottomUser.AutoSize = true;
        _bottomUser.ForeColor = Color.Gainsboro;
        _bottomUser.Margin = new Padding(0, 0, 28, 0);

        _bottomState.Text = "状态：Disconnected";
        _bottomState.AutoSize = true;
        _bottomState.ForeColor = Color.Gainsboro;

        _bottomClock.AutoSize = true;
        _bottomClock.ForeColor = Color.Gainsboro;

        bottomFlow.Controls.Add(_bottomUser);
        bottomFlow.Controls.Add(_bottomState);
        bottomFlow.Controls.Add(_bottomClock);
        bottom.Controls.Add(bottomFlow);
        Controls.Add(bottom);
        bottom.BringToFront();
    }

    private Control BuildNavBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 86,
            ColumnCount = 8,
            RowCount = 1,
            BackColor = Color.FromArgb(38, 42, 50),
            Padding = new Padding(4, 2, 4, 0),
        };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < 8; ++i)
        {
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5f));
        }

        (string Key, string Glyph, string Title)[] items =
        {
            ("archive", "", "打开档案"),
            ("work", "", "工作界面"),
            ("vision", "", "模板参数设置"),
            ("calib", "", "相机-机械标定"),
            ("io", "IO", "IO参数设置"),
            ("motion", "", "运动监控及调试"),
            ("login", "", "用户登录"),
            ("close", "", "关闭软件"),
        };

        for (int i = 0; i < items.Length; ++i)
        {
            var item = new NavItem(items[i].Glyph, items[i].Title)
            {
                Dock = DockStyle.Fill,
            };
            string key = items[i].Key;
            item.Click += (_, _) => OnNavActivated(key);
            _navItems[key] = item;
            bar.Controls.Add(item, i, 0);
        }

        return bar;
    }

    private void BuildPages()
    {
        _dashboard = new WorkDashboardPage(_workcell);
        _dashboard.SetUser(_session.UserName, _session.IsAdmin);
        AddPage("work", _dashboard);

        AddPage("archive", new ArchivePage(_workcell));
        AddPage("io", new IoPage(_workcell));

        // 模板参数设置：左侧菜单（相机设置/机器人设置/柔振设置），参考说明书第 7~20 页。
        EmbedPage("vision", new TemplateParamsPage(_workcell));
        // 相机-机械标定：手动 9 点 + 旋转中心（P21~P28）；自动 9/16 点向导在“自动标定…”里。
        EmbedPage("calib", new CalibrationPage(_workcell));

        // 运动监控及调试：机器人调试 + IO监控调试 两个页签，参考说明书第 39 页。
        // 原有的示教/托盘/俯视图保留在页面内“高级调试…”窗口。
        AddPage("motion", new MotionDebugPage(_workcell));
    }

    private void AddPage(string key, Control page)
    {
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _pages[key] = page;
    }

    private void EmbedPage(string key, Form form)
    {
        form.TopLevel = false;
        form.FormBorderStyle = FormBorderStyle.None;
        form.Dock = DockStyle.Fill;
        form.ShowInTaskbar = false;
        form.Visible = false;
        _content.Controls.Add(form);
        form.Show();
        form.Hide();
        _pages[key] = form;
        _embeddedForms.Add(form);
    }

    private void OnNavActivated(string key)
    {
        if (key == "login")
        {
            ShowLogin();
            return;
        }
        if (key == "close")
        {
            Close();
            return;
        }

        if (AdminOnlyPages.Contains(key) && !_session.IsAdmin)
        {
            MessageBox.Show(this,
                "该页面需要管理员权限。请先登录（管理员默认密码 1234）。",
                "权限", MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (!ShowLogin() || !_session.IsAdmin)
            {
                return;
            }
        }

        SelectPage(key);
    }

    private bool ShowLogin()
    {
        using var login = new LoginForm(_session);
        if (login.ShowDialog(this) != DialogResult.OK || login.Session == null)
        {
            return false;
        }

        _session = login.Session;
        _dashboard.SetUser(_session.UserName, _session.IsAdmin);
        _bottomUser.Text = "用户：" + _session;
        return true;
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

        foreach ((string navKey, NavItem item) in _navItems)
        {
            item.SetSelected(navKey == key);
        }
        _currentPage = key;
        _bottomState.Text = "页面：" + PageTitle(key) + " / 状态：" + _workcell.Motion.State;
    }

    private static string PageTitle(string key) => key switch
    {
        "work" => "工作界面",
        "vision" => "模板参数设置",
        "calib" => "相机-机械标定",
        "io" => "IO参数设置",
        "motion" => "运动监控及调试",
        "archive" => "打开档案",
        _ => key,
    };

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_closeConfirmed)
        {
            DialogResult result = MessageBox.Show(
                this, "确定关闭软件？关闭前会停止运动并释放相机。",
                "关闭软件", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _closeConfirmed = true;
        }

        _timer.Stop();
        _timer.Dispose();

        foreach (Form form in _embeddedForms)
        {
            try { form.Close(); }
            catch { /* 关闭阶段忽略 */ }
        }

        try { _workcell.Motion.Shutdown(); }
        catch { /* 关闭阶段忽略 */ }
    }

    /// <summary>顶部导航项：图标 + 文字 + 选中绿色底线。继承 Button 便于 UI Automation/键盘访问。</summary>
    private sealed class NavItem : Button
    {
        private readonly string _glyph;
        private bool _selected;
        private bool _hover;
        private readonly Font _iconFont = new("Segoe MDL2 Assets", 20F);
        private readonly Font _titleFont = new("Microsoft YaHei UI", 8.5F);

        public NavItem(string glyph, string title)
        {
            _glyph = glyph;
            Text = title;                         // 供 UI Automation 识别
            Margin = new Padding(2);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Color.FromArgb(44, 48, 58);
            ForeColor = Color.White;
            Cursor = Cursors.Hand;
            SetStyle(
                ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer,
                true);
        }

        public void SetSelected(bool selected)
        {
            _selected = selected;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color background = _selected
                ? Color.FromArgb(60, 66, 78)
                : _hover
                    ? Color.FromArgb(54, 58, 70)
                    : Color.FromArgb(44, 48, 58);
            e.Graphics.Clear(background);

            Color accent = _selected ? Color.LimeGreen : Color.White;
            Color titleColor = _selected ? Color.LimeGreen : Color.Gainsboro;

            var iconRect = new Rectangle(0, 6, Width, 42);
            TextRenderer.DrawText(
                e.Graphics, _glyph, _iconFont, iconRect, accent,
                TextFormatFlags.HorizontalCenter
                | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPadding);

            var textRect = new Rectangle(0, 50, Width, Math.Max(18, Height - 50));
            TextRenderer.DrawText(
                e.Graphics, Text, _titleFont, textRect, titleColor,
                TextFormatFlags.HorizontalCenter
                | TextFormatFlags.Top
                | TextFormatFlags.NoPadding
                | TextFormatFlags.EndEllipsis);

            if (_selected)
            {
                using var pen = new Pen(Color.LimeGreen, 3);
                e.Graphics.DrawLine(pen, 0, Height - 2, Width, Height - 2);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _iconFont.Dispose();
                _titleFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
