namespace SpiderRobot.Core.Models;

/// <summary>旋转中心标定的一个采样点（机械坐标或图像坐标 + 当时的 R 角度）。</summary>
public sealed class RotationCenterPoint
{
    /// <summary>采样点：柔振=机械坐标，飞拍=图像坐标。</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double AngleDeg { get; set; }

    /// <summary>飞拍时记录的法兰机械坐标；柔振时与 X/Y 相同。</summary>
    public double FlangeX { get; set; }
    public double FlangeY { get; set; }

    /// <summary>true=图像坐标（需要先用 9 点标定换算）；false=机械坐标。</summary>
    public bool IsImagePoint { get; set; }
}

/// <summary>
/// 旋转中心标定结果：拟合圆的圆心/半径，以及采样点。
/// 柔振旋转中心用机械坐标；飞拍旋转中心用图像坐标，后续再经 9 点标定换算。
/// </summary>
public sealed class RotationCenterInfo
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Radius { get; set; }
    public double AngleDeg { get; set; }
    public int PointCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<RotationCenterPoint> Points { get; set; } = new();

    /// <summary>“自由圆拟合”或“受约束LSQ”。</summary>
    public string Method { get; set; } = "自由圆拟合";

    /// <summary>标定基准 R 角度（TCP 补偿用）。</summary>
    public double R0Deg { get; set; }

    /// <summary>标记相对法兰的偏心 d_marker（受约束 LSQ 结果）。</summary>
    public double DMarkerX { get; set; }
    public double DMarkerY { get; set; }

    /// <summary>吸嘴相对法兰的偏心 d_nozzle；标记与吸嘴同轴时 = d_marker。</summary>
    public double DNozzleX { get; set; }
    public double DNozzleY { get; set; }

    /// <summary>受约束模型的残差 RMS（mm）。</summary>
    public double ResidualMm { get; set; }
}
