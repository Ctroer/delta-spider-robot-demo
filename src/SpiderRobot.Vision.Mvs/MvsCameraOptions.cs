namespace SpiderRobot.Vision.Mvs;

/// <summary>
/// MVS 相机与简单检测参数。
/// 相机拍黑白/背光工件时，先用斑点检测跑通流程；
/// 后续要模板匹配，可在 MvsVisionSystem 里替换 BlobDetector。
/// </summary>
public sealed class MvsCameraOptions
{
    /// <summary>相机索引（EnumerateDevices 的顺序）。</summary>
    public int DeviceIndex { get; set; }

    /// <summary>指定序列号时优先按序列号选相机。</summary>
    public string? SerialNumber { get; set; }

    /// <summary>true=软触发；false=连续采集。</summary>
    public bool SoftwareTrigger { get; set; } = true;

    /// <summary>曝光时间，微秒。</summary>
    public float ExposureTimeUs { get; set; } = 5000;

    /// <summary>增益。0 表示不设置。</summary>
    public float Gain { get; set; }

    /// <summary>取图超时，毫秒。</summary>
    public int TimeoutMs { get; set; } = 2000;

    /// <summary>二值化阈值 0~255。</summary>
    public byte Threshold { get; set; } = 128;

    /// <summary>true=检测暗工件（反相）；false=检测亮工件。</summary>
    public bool Invert { get; set; }

    /// <summary>最小斑点面积（像素）。</summary>
    public int MinBlobArea { get; set; } = 200;

    /// <summary>最大斑点面积（像素）。</summary>
    public int MaxBlobArea { get; set; } = 1_000_000;

    /// <summary>单帧最多返回多少个目标。</summary>
    public int MaxParts { get; set; } = 200;

    /// <summary>尝试把像素格式设为 Mono8（彩色相机可能不支持，会自动回退 Bayer8 灰度）。</summary>
    public bool RequestMono8 { get; set; } = true;
}
