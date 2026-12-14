using System.Numerics;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Core.Points;

/// <summary>
/// 由三点托盘定义生成所有工件点位。
/// 工业依据：珞石/埃夫特/Doosan/VMMORE/固高等托盘工艺包普遍采用
/// “示教托盘原点 + X 方向点 + Y 方向点，再输入行列数”的三点法。
/// </summary>
public static class TrayPointGenerator
{
    public static OperationResult<List<RobotPoint>> Generate(TrayDefinition tray)
    {
        if (tray.Rows < 1 || tray.Columns < 1)
        {
            return OperationResult<List<RobotPoint>>.Fail("托盘行列数必须 >= 1。");
        }

        // 单点托盘：直接返回原点。
        if (tray.Rows == 1 && tray.Columns == 1)
        {
            RobotPoint single = tray.Origin.Clone();
            single.Name = "Tray_R1_C1";
            return OperationResult<List<RobotPoint>>.Ok(new List<RobotPoint> { single });
        }

        // 三点法至少需要 2 行 2 列才能定义平面。
        if (tray.Rows < 2 || tray.Columns < 2)
        {
            return OperationResult<List<RobotPoint>>.Fail(
                "三点托盘法要求行数和列数都 >= 2；单行/单列托盘请改用普通点位。");
        }

        Vector3 p0 = ToVector(tray.Origin);
        Vector3 px = ToVector(tray.XEdge);
        Vector3 py = ToVector(tray.YEdge);

        Vector3 u = px - p0;
        Vector3 v = py - p0;
        if (u.Length() < 0.001f || v.Length() < 0.001f)
        {
            return OperationResult<List<RobotPoint>>.Fail(
                "托盘 X 方向点或 Y 方向点与原点重合。");
        }

        Vector3 normal = Vector3.Cross(u, v);
        if (normal.Length() < 1e-6f)
        {
            return OperationResult<List<RobotPoint>>.Fail("托盘三点共线，无法确定平面。");
        }
        if (Math.Abs(normal.Z) < 1e-6f * normal.Length())
        {
            return OperationResult<List<RobotPoint>>.Fail(
                "托盘平面接近垂直，Delta 无法按固定 XY 抓取；请重新示教三点。");
        }

        var points = new List<RobotPoint>(tray.Rows * tray.Columns);

        for (int row = 0; row < tray.Rows; ++row)
        {
            for (int col = 0; col < tray.Columns; ++col)
            {
                // 蛇形顺序只影响生成/执行顺序，不影响点位坐标。
                int effectiveCol = tray.SnakeOrder && row % 2 == 1
                    ? tray.Columns - 1 - col
                    : col;

                double fx = (double)effectiveCol / (tray.Columns - 1);
                double fy = (double)row / (tray.Rows - 1);

                double x = tray.Origin.X + (tray.XEdge.X - tray.Origin.X) * fx
                                         + (tray.YEdge.X - tray.Origin.X) * fy;
                double y = tray.Origin.Y + (tray.XEdge.Y - tray.Origin.Y) * fx
                                         + (tray.YEdge.Y - tray.Origin.Y) * fy;

                // 平面方程 n·(p - p0) = 0，解出 z。
                double z = tray.Origin.Z
                    - (normal.X * (x - tray.Origin.X) + normal.Y * (y - tray.Origin.Y)) / normal.Z;

                RobotPoint point = tray.Origin.Clone();
                point.Name = $"Tray_R{row + 1}_C{effectiveCol + 1}";
                point.X = x;
                point.Y = y;
                point.Z = z;
                point.Enabled = true;

                CavityOverride? over = tray.Overrides.FirstOrDefault(
                    o => o.Row == row && o.Column == effectiveCol);
                if (over != null)
                {
                    point.Enabled = over.Enabled;
                    if (over.R.HasValue) point.R = over.R.Value;
                    if (over.Z.HasValue) point.Z = over.Z.Value;
                }

                points.Add(point);
            }
        }

        return OperationResult<List<RobotPoint>>.Ok(points);
    }

    private static Vector3 ToVector(RobotPoint p)
        => new((float)p.X, (float)p.Y, (float)p.Z);
}
