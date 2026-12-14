namespace SpiderRobot.Motion.Controllers;

/// <summary>
/// 正运动 A 路线配置。轴号、帧号、TABLE 参数必须以正运动 FAE 的 Delta 例程
/// 和现场机械参数为准；这里只是骨架默认值，不能直接上真机。
/// </summary>
public sealed class ZMotionOptions
{
    public string IpAddress { get; set; } = "192.168.0.11";

    /// <summary>三个关节轴 + 第 4 轴 R。顺序以控制器配置为准。</summary>
    public int[] JointAxes { get; set; } = { 0, 1, 2, 3 };

    /// <summary>虚拟笛卡尔轴：X/Y/Z/R。逆解时把虚拟轴连到关节轴。</summary>
    public int[] VirtualAxes { get; set; } = { 4, 5, 6, 7 };

    /// <summary>Delta 机械手模型号（例如 102-2），必须找 FAE 确认。</summary>
    public int DeltaFrame { get; set; } = 102;

    /// <summary>TABLE 起始编号。</summary>
    public int TableNumber { get; set; } = 0;

    /// <summary>Delta 结构参数（R、r、L1、L2、一圈脉冲数等），顺序以手册为准。</summary>
    public float[] DeltaTable { get; set; } = Array.Empty<float>();

    public int HomeMode { get; set; } = 1;

    /// <summary>软件保守工作空间。</summary>
    public double MaxRadius { get; set; } = 350;
    public double MinZ { get; set; } = -150;
    public double MaxZ { get; set; } = 100;
}
