using System.Diagnostics;
using SpiderRobot.Application;
using SpiderRobot.Core;

namespace SpiderRobot.Ui;

/// <summary>
/// 打开档案页：列出 data 目录下的点位/标定文件，可加载或打开目录。
/// 配方/产品档案（模板 + 标定 + 运动参数）等配方模块完成后接入。
/// </summary>
public sealed class ArchivePage : UserControl
{
    private readonly OfflineWorkcell _workcell;
    private readonly ListBox _files = new();
    private readonly Label _status = new();

    public ArchivePage(OfflineWorkcell workcell)
    {
        _workcell = workcell;
        Dock = DockStyle.Fill;
        Font = new Font("Microsoft YaHei UI", 9F);
        BuildLayout();
        RefreshFiles();
    }

    private string DataDirectory => Path.Combine(AppContext.BaseDirectory, "data");

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(10),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "档案文件（点位 / 标定）：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
        }, 0, 0);

        _files.Dock = DockStyle.Fill;
        _files.IntegralHeight = false;
        _files.Font = new Font("Consolas", 9F);
        root.Controls.Add(_files, 0, 1);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
        };
        var refresh = new Button { Text = "刷新", Width = 90, Height = 30 };
        refresh.Click += (_, _) => RefreshFiles();
        var load = new Button { Text = "加载选中档案", Width = 130, Height = 30 };
        load.Click += (_, _) => LoadSelected();
        var open = new Button { Text = "打开数据目录", Width = 130, Height = 30 };
        open.Click += (_, _) => OpenDataDirectory();
        buttons.Controls.AddRange(new Control[] { refresh, load, open });
        root.Controls.Add(buttons, 0, 2);

        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Color.Gray;
        _status.Text = "说明：点位文件加载到 PointRepository；calibration_*.json 加载到标定服务。\r\n" +
                       "配方/产品档案（模板 + 标定 + 运动参数）等配方模块完成后接入。";
        root.Controls.Add(_status, 0, 3);
    }

    private void RefreshFiles()
    {
        _files.Items.Clear();
        if (!Directory.Exists(DataDirectory))
        {
            _status.Text = "data 目录不存在：" + DataDirectory;
            return;
        }

        foreach (string file in Directory
                     .EnumerateFiles(DataDirectory, "*.json")
                     .OrderBy(Path.GetFileName))
        {
            _files.Items.Add(Path.GetFileName(file));
        }

        if (_files.Items.Count == 0)
        {
            _status.Text = "data 目录里没有 json 档案。";
        }
        else
        {
            _status.Text = $"共 {_files.Items.Count} 个档案。选中后点“加载选中档案”。";
        }
    }

    private void LoadSelected()
    {
        if (_files.SelectedItem is not string name)
        {
            _status.Text = "请先选择一个档案。";
            return;
        }

        string path = Path.Combine(DataDirectory, name);
        OperationResult result = name.Equals("points.json", StringComparison.OrdinalIgnoreCase)
            ? _workcell.Points.Load()
            : _workcell.Calibration.Load(path);

        _status.Text = result.Success
            ? $"已加载：{name}"
            : $"加载失败：{result.Error}";
    }

    private void OpenDataDirectory()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = DataDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _status.Text = "打开目录失败：" + ex.Message;
        }
    }
}
