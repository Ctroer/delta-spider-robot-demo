namespace SpiderRobot.Core.Models;

/// <summary>
/// 可保存的模板预设：模板图（8 位灰度，Base64）+ 模板匹配参数。
/// 保存成 .json 文件，载入后可以复用模板和角度/缩放/查找个数等设置。
/// </summary>
public sealed class TemplatePreset
{
    public string Name { get; set; } = "模板1";
    public string Source { get; set; } = "图片文件";
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>模板灰度图，行优先，Base64。</summary>
    public string GrayImageBase64 { get; set; } = "";

    public double AngleMinDeg { get; set; } = -180;
    public double AngleMaxDeg { get; set; } = 180;
    public double AngleStepDeg { get; set; } = 15;
    public double ScaleMin { get; set; } = 0.90;
    public double ScaleMax { get; set; } = 1.10;
    public double ScaleStep { get; set; } = 0.10;
    public int FindCount { get; set; } = 5;
    public double MinConfidence { get; set; } = 0.70;
    public string Polarity { get; set; } = "暗物体 / 亮背景";
    public string DetectMode { get; set; } = "模板匹配（角度/缩放）";
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.Now;

    public byte[] GetGrayImage()
    {
        try
        {
            return Convert.FromBase64String(GrayImageBase64);
        }
        catch (FormatException)
        {
            return Array.Empty<byte>();
        }
    }

    public void SetGrayImage(byte[] gray)
    {
        GrayImageBase64 = Convert.ToBase64String(gray);
    }

    public bool HasValidImage
    {
        get
        {
            byte[] gray = GetGrayImage();
            return Width > 0 && Height > 0 && gray.Length >= Width * Height;
        }
    }
}
