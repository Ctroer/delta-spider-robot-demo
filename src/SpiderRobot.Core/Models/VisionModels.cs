namespace SpiderRobot.Core.Models;

/// <summary>视觉检测到的一个工件（像素坐标 + 角度）。</summary>
public sealed class DetectedPart
{
    public string Uid { get; set; } = "";
    public string PartType { get; set; } = "default";
    public double PixelX { get; set; }
    public double PixelY { get; set; }
    public double AngleDeg { get; set; }
    public double Confidence { get; set; } = 1.0;

    /// <summary>圆件外径半径（像素）；非圆件或未知为 0。</summary>
    public double RadiusPx { get; set; }

    /// <summary>圆件内孔半径（像素）；实心圆或未知为 0。</summary>
    public double InnerRadiusPx { get; set; }

    /// <summary>尺寸/面别判定为 NG 时为 true。</summary>
    public bool IsNg { get; set; }

    /// <summary>NG 原因，例如“外径偏大”“内孔偏小”“反面”。</summary>
    public string NgReason { get; set; } = "";
}

/// <summary>一帧视觉结果。时间戳和帧号用于防止“拿旧图抓现在的位置”。</summary>
public sealed class VisionFrame
{
    public long FrameId { get; set; }
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public double? EncoderPosition { get; set; }
    public List<DetectedPart> Parts { get; set; } = new();

    /// <summary>可选：灰度预览图（MVS 真机取图时填充，Mock 为 null）。</summary>
    public byte[]? GrayImage { get; set; }

    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
}

/// <summary>视觉换算后的机器人抓取目标。</summary>
public sealed class PickTarget
{
    public string Uid { get; set; } = "";
    public string PartType { get; set; } = "default";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double R { get; set; }
    public double Confidence { get; set; }
    public DateTimeOffset SourceTimestamp { get; set; }

    /// <summary>尺寸/面别判定为 NG；流程不应按正常件抓取。</summary>
    public bool IsNg { get; set; }

    public string NgReason { get; set; } = "";
}
