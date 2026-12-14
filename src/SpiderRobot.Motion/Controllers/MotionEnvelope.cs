using SpiderRobot.Core.Models;

namespace SpiderRobot.Motion.Controllers;

/// <summary>
/// 保守的工作空间检查。真实项目应以控制器正逆解 + 厂家工作空间图为准；
/// 这里是第一道软件过滤，防止把明显超范围的点发下去。
/// </summary>
public static class MotionEnvelope
{
    public static bool IsReachable(
        RobotPoint point,
        double maxRadius = 350,
        double minZ = -150,
        double maxZ = 100)
    {
        double radial = Math.Sqrt(point.X * point.X + point.Y * point.Y);
        // R 轴按说明书默认软限位 A: -360~360；旋转中心标定需要 0/90/180/270。
        return radial <= maxRadius
            && point.Z >= minZ
            && point.Z <= maxZ
            && point.R >= -360
            && point.R <= 360;
    }
}
