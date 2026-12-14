namespace SpiderRobot.Core.Models;

/// <summary>一组标定点：相机像素坐标 ↔ 机器人毫米坐标。</summary>
public sealed class CalibrationPointPair
{
    public double PixelX { get; set; }
    public double PixelY { get; set; }
    public double RobotX { get; set; }
    public double RobotY { get; set; }
}

/// <summary>标定结果（3×3 单应性矩阵，行向量约定）。</summary>
public sealed class CalibrationInfo
{
    public double M11 { get; set; }
    public double M12 { get; set; }
    public double M13 { get; set; }
    public double M21 { get; set; }
    public double M22 { get; set; }
    public double M23 { get; set; }
    public double M31 { get; set; }
    public double M32 { get; set; }
    public double M33 { get; set; } = 1.0;

    public double RmsError { get; set; }
    public double MaxError { get; set; }
    public int PointCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// true = 离线演示用的合成标定（没有真实机器人时自动生成）。
    /// 机器人 X/Y 只用于流程验证，不能当作真实坐标。
    /// </summary>
    public bool IsSynthetic { get; set; }

    // ---- 标定元数据（真机必须匹配，否则旧矩阵应作废）----
    public string CameraSerial { get; set; } = "";
    public string CameraModel { get; set; } = "";
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public string PixelFormat { get; set; } = "";
    public int Binning { get; set; } = 1;
    public int RoiX { get; set; }
    public int RoiY { get; set; }
    public int RoiWidth { get; set; }
    public int RoiHeight { get; set; }

    /// <summary>标定平面 Z = 被检测特征所在平面（不是 SafeZ）。</summary>
    public double CalibrationZ { get; set; }

    /// <summary>标定时的 R 角度基准（TCP 补偿公式用）。</summary>
    public double R0Deg { get; set; }

    /// <summary>标记相对法兰的偏心（d_marker）。</summary>
    public double MarkerOffsetX { get; set; }
    public double MarkerOffsetY { get; set; }

    /// <summary>吸嘴相对法兰的偏心（d_nozzle）；标记与吸嘴同轴时等于 d_marker。</summary>
    public double NozzleOffsetX { get; set; }
    public double NozzleOffsetY { get; set; }

    public double MarkerDiameterPx { get; set; }

    /// <summary>运行前校验：相机/分辨率/binning 与标定文件不一致则禁止使用。</summary>
    public bool MetadataMatches(
        string? cameraSerial, int imageWidth, int imageHeight, int binning)
    {
        if (!string.IsNullOrWhiteSpace(CameraSerial) &&
            !string.Equals(CameraSerial, cameraSerial, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (ImageWidth > 0 && ImageWidth != imageWidth)
        {
            return false;
        }
        if (ImageHeight > 0 && ImageHeight != imageHeight)
        {
            return false;
        }
        return Binning <= 0 || Binning == binning;
    }

    /// <summary>
    /// 像素 → 机器人。
    /// x' = (M11*u + M21*v + M31) / (M13*u + M23*v + M33)
    /// y' = (M12*u + M22*v + M32) / (M13*u + M23*v + M33)
    /// </summary>
    public (double X, double Y) PixelToRobot(double u, double v)
    {
        double w = M13 * u + M23 * v + M33;
        if (Math.Abs(w) < 1e-12)
        {
            throw new InvalidOperationException("标定矩阵退化：齐次坐标为 0。");
        }
        return ((M11 * u + M21 * v + M31) / w,
                (M12 * u + M22 * v + M32) / w);
    }

    /// <summary>机器人 → 像素（用于验证/显示），使用标定矩阵的逆矩阵。</summary>
    public (double U, double V) RobotToPixel(double x, double y)
    {
        // PixelToRobot 的齐次矩阵（行向量约定）：
        //   [x']   [M11 M21 M31] [u]
        //   [y'] = [M12 M22 M32] [v]
        //   [w ]   [M13 M23 M33] [1]
        double a = M11, b = M21, c = M31;
        double d = M12, e = M22, f = M32;
        double g = M13, h = M23, i = M33;

        double determinant =
            a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        if (Math.Abs(determinant) < 1e-12)
        {
            throw new InvalidOperationException("标定矩阵退化：不可逆。");
        }

        double inv = 1.0 / determinant;
        double i00 = (e * i - f * h) * inv;
        double i01 = (c * h - b * i) * inv;
        double i02 = (b * f - c * e) * inv;
        double i10 = (f * g - d * i) * inv;
        double i11 = (a * i - c * g) * inv;
        double i12 = (c * d - a * f) * inv;
        double i20 = (d * h - e * g) * inv;
        double i21 = (b * g - a * h) * inv;
        double i22 = (a * e - b * d) * inv;

        double w = i20 * x + i21 * y + i22;
        if (Math.Abs(w) < 1e-12)
        {
            throw new InvalidOperationException("标定矩阵退化：齐次坐标为 0。");
        }
        return ((i00 * x + i01 * y + i02) / w,
                (i10 * x + i11 * y + i12) / w);
    }
}
