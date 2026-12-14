namespace SpiderRobot.Ui;

/// <summary>
/// 登录窗口。参考说明书：用户选择管理员，默认密码 1234。
/// 这是整个 HMI 里少数需要独立弹出的窗口之一。
/// </summary>
public sealed class LoginForm : Form
{
    private const string AdminPassword = "1234";

    private readonly ComboBox _userCombo = new();
    private readonly TextBox _password = new();
    private readonly Label _hint = new();

    public UserSession? Session { get; private set; }

    public LoginForm(UserSession? current = null)
    {
        Text = "用户登录";
        Width = 430;
        Height = 250;
        MinimumSize = new Size(430, 250);
        MaximumSize = new Size(520, 320);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();

        if (current != null)
        {
            _userCombo.SelectedIndex = current.IsAdmin ? 1 : 0;
        }
        else
        {
            _userCombo.SelectedIndex = 0;
        }
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            Padding = new Padding(16),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "用户：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 0, 0),
        }, 0, 0);

        _userCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _userCombo.Dock = DockStyle.Fill;
        _userCombo.Items.AddRange(new object[] { "操作员", "管理员" });
        root.Controls.Add(_userCombo, 1, 0);

        root.Controls.Add(new Label
        {
            Text = "登录密码：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 0, 0),
        }, 0, 1);

        _password.Dock = DockStyle.Fill;
        _password.UseSystemPasswordChar = true;
        _password.PasswordChar = '●';
        root.Controls.Add(_password, 1, 1);

        _hint.ForeColor = Color.Gray;
        _hint.Text = "管理员默认密码：1234；操作员无需密码。";
        root.Controls.Add(_hint, 0, 2);
        root.SetColumnSpan(_hint, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
        };

        var login = new Button
        {
            Text = "登录",
            Width = 90,
            Height = 30,
        };
        login.Click += (_, _) => DoLogin();

        var cancel = new Button
        {
            Text = "取消",
            Width = 90,
            Height = 30,
            DialogResult = DialogResult.Cancel,
        };

        // 4章节是1w字，然后我记得应该是75w左右 所以40章节就是10w字，然后2300
        buttons.Controls.Add(login);
        buttons.Controls.Add(cancel);
        root.Controls.Add(buttons, 0, 4);
        root.SetColumnSpan(buttons, 2);

        AcceptButton = login;
        CancelButton = cancel;
    }

    private void DoLogin()
    {
        bool admin = _userCombo.SelectedIndex == 1;
        if (admin && _password.Text != AdminPassword)
        {
            MessageBox.Show(this, "管理员密码错误。", "登录失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _password.SelectAll();
            _password.Focus();
            return;
        }

        Session = new UserSession
        {
            UserName = admin ? "管理员" : "操作员",
            IsAdmin = admin,
        };
        DialogResult = DialogResult.OK;
        Close();
    }
}
