namespace SpiderRobot.Core.Models;

/// <summary>
/// 当前视觉模板的快照：模板区域灰度图 + 工件类型 + 学习时间。
/// 工作界面用它显示“当前模板”缩略图；真机模板图来自相机取图裁剪，
/// Mock 模式没有真实图，用合成示意图代替。
/// </summary>
public sealed class TemplateSnapshot
{
    /// <summary>模板所属工件类型；ROI 内没有已知工件时为“未知”。</summary>
    public string PartType { get; init; } = "未知";

    /// <summary>模板图来源说明，例如“Mock 示意”或“MVS 实拍”。</summary>
    public string Source { get; init; } = "";

    /// <summary>模板图宽（像素）。</summary>
    public int Width { get; init; }

    /// <summary>模板图高（像素）。</summary>
    public int Height { get; init; }

    /// <summary>模板灰度图，长度 = Width × Height，行优先。</summary>
    public byte[] GrayImage { get; init; } = Array.Empty<byte>();

    /// <summary>学习模板的时间。</summary>
    public DateTimeOffset LearnedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>灰度图字节数与宽高是否匹配。</summary>
    public bool HasValidImage
        => Width > 0 && Height > 0 && GrayImage.Length >= Width * Height;

    /// <summary>
    /// 合成一张 Mock 模板图（白底、深色圆环 + 十字准星），
    /// 对应 Mock 相机画面里的圆形工件，用于没有真实取图时的演示。
    /// </summary>
    public static TemplateSnapshot CreateMock(int width, int height, string partType)
    {
        width = Math.Clamp(width, 8, 512);
        height = Math.Clamp(height, 8, 512);

        var gray = new byte[width * height];
        Array.Fill(gray, (byte)255);

        double cx = (width - 1) / 2.0;
        double cy = (height - 1) / 2.0;
        double radius = Math.Min(width, height) * 0.36;
        double crossLength = radius * 1.15;
        const double crossHalfWidth = 1.0;

        for (int y = 0; y < height; ++y)
        {
            double dy = y - cy;
            for (int x = 0; x < width; ++x)
            {
                double dx = x - cx;
                double distance = Math.Sqrt(dx * dx + dy * dy);

                byte value = 255;
                if (distance <= radius * 0.28)
                {
                    value = 60;                 // 圆心
                }
                else if (distance <= radius * 0.78)
                {
                    value = 235;                // 内圈留白
                }
                else if (distance <= radius)
                {
                    value = 40;                 // 工件外环
                }

                bool onCross =
                    (Math.Abs(dx) <= crossHalfWidth && Math.Abs(dy) <= crossLength) ||
                    (Math.Abs(dy) <= crossHalfWidth && Math.Abs(dx) <= crossLength);
                if (onCross)
                {
                    value = 20;                  // 十字准星
                }

                gray[y * width + x] = value;
            }
        }

        return new TemplateSnapshot
        {
            PartType = string.IsNullOrWhiteSpace(partType) ? "未知" : partType,
            Source = "Mock 示意",
            Width = width,
            Height = height,
            GrayImage = gray,
        };
    }
}
