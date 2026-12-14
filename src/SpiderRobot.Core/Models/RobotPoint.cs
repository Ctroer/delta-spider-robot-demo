namespace SpiderRobot.Core.Models;

/// <summary>
/// 一个机器人点位。3+1 轴 Delta：X/Y/Z 单位 mm，R 单位度。
/// 点位可以来自示教、界面输入、视觉换算或托盘阵列生成。
/// </summary>
public sealed class RobotPoint
{
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double R { get; set; }

    /// <summary>运动速度，mm/s。</summary>
    public double Speed { get; set; } = 300;

    /// <summary>加速度，mm/s²。</summary>
    public double Accel { get; set; } = 3000;

    /// <summary>抬升/安全高度（绝对 Z）。</summary>
    public double SafeZ { get; set; } = 50;

    /// <summary>工具编号，例如 vacuum1 / gripper1。</summary>
    public string Tool { get; set; } = "vacuum1";

    /// <summary>该点位是否参与本轮任务。</summary>
    public bool Enabled { get; set; } = true;

    public RobotPoint Clone() => (RobotPoint)MemberwiseClone();

    public override string ToString()
        => $"{Name} ({X:F2}, {Y:F2}, {Z:F2}, R{R:F2})";
}
