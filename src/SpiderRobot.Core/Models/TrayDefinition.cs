namespace SpiderRobot.Core.Models;

/// <summary>
/// 托盘定义：工业上常用的“三点示教 + 行列间距”方式。
///
///   Origin = 托盘第一个工件（第 1 行第 1 列）
///   XEdge  = 同一行最后一个工件（第 1 行第 N 列）
///   YEdge  = 同一列最后一个工件（第 M 行第 1 列）
///
/// 生成时按双线性插值得到每个工件位置，Z 由三点确定的平面算出。
/// 这比“只教一个点 + 手输间距”更能适应托盘轻微倾斜。
/// </summary>
public sealed class TrayDefinition
{
    public string Name { get; set; } = "Tray1";

    public RobotPoint Origin { get; set; } = new() { Name = "TrayOrigin" };
    public RobotPoint XEdge { get; set; } = new() { Name = "TrayXEdge" };
    public RobotPoint YEdge { get; set; } = new() { Name = "TrayYEdge" };

    /// <summary>行数（Y 方向）。</summary>
    public int Rows { get; set; } = 3;

    /// <summary>列数（X 方向）。</summary>
    public int Columns { get; set; } = 4;

    /// <summary>蛇形顺序：奇数行从右往左，减少空行程。</summary>
    public bool SnakeOrder { get; set; } = true;

    /// <summary>单个模腔的覆盖项（禁用、单独 R/Z）。</summary>
    public List<CavityOverride> Overrides { get; set; } = new();
}

public sealed class CavityOverride
{
    public int Row { get; set; }
    public int Column { get; set; }
    public bool Enabled { get; set; } = true;
    public double? R { get; set; }
    public double? Z { get; set; }
}
