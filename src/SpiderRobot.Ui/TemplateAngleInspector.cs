using System.Runtime.InteropServices;
using OpenCvSharp;
using SpiderRobot.Application;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Vision;
using SpiderRobot.Vision.Mvs;
using CvSize = OpenCvSharp.Size;

namespace SpiderRobot.Ui;

/// <summary>
/// 下相机取图源：MVS 下相机 / 图片文件。
/// 只负责“拿一帧灰度图”，测角逻辑在 <see cref="LowerCameraTemplateMatcher"/>。
/// </summary>
internal interface ILowerCameraFrameSource
{
    string Name { get; }
    bool IsConnected { get; }

    Task<OperationResult<VisionFrame>> GrabAsync(
        long frameId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

/// <summary>包装一个已经连接的 MvsVisionSystem；不负责打开/关闭相机。</summary>
internal sealed class MvsLowerCameraFrameSource : ILowerCameraFrameSource
{
    private readonly MvsVisionSystem _mvs;

    public MvsLowerCameraFrameSource(MvsVisionSystem mvs)
    {
        _mvs = mvs;
    }

    public string Name => _mvs.Name;
    public bool IsConnected => _mvs.IsConnected;

    public Task<OperationResult<VisionFrame>> GrabAsync(
        long frameId, TimeSpan timeout, CancellationToken cancellationToken = default)
        => _mvs.TriggerAndGrabAsync(frameId, timeout, cancellationToken);
}

/// <summary>
/// 图片文件下相机：载入一张下相机视角的照片，可虚拟旋转指定角度，
/// 用于没有下相机时验证测角/纠偏逻辑。
/// </summary>
internal sealed class ImageFileLowerCameraFrameSource : ILowerCameraFrameSource
{
    public string Name =>
        string.IsNullOrWhiteSpace(FilePath) ? "图片文件" : Path.GetFileName(FilePath);

    public bool IsConnected => CurrentGray != null;
    public string? FilePath { get; private set; }
    public byte[]? OriginalGray { get; private set; }
    public byte[]? CurrentGray { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double VirtualAngleDeg { get; private set; }

    public OperationResult Load(string path)
    {
        try
        {
            (byte[] gray, int width, int height) = GrayBitmapFactory.FromFile(path);
            if (width <= 0 || height <= 0 || gray.Length < width * height)
            {
                return OperationResult.Fail("图片宽高或灰度数据无效。");
            }

            FilePath = path;
            OriginalGray = gray;
            CurrentGray = gray;
            Width = width;
            Height = height;
            VirtualAngleDeg = 0;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail("载入图片失败：" + ex.Message);
        }
    }

    /// <summary>把原图旋转指定角度（度）；0 表示恢复原图。</summary>
    public OperationResult SetVirtualAngle(double angleDeg)
    {
        if (OriginalGray == null)
        {
            return OperationResult.Fail("图片文件未载入。");
        }

        VirtualAngleDeg = angleDeg;
        if (Math.Abs(angleDeg) < 1e-6)
        {
            CurrentGray = OriginalGray;
            return OperationResult.Ok();
        }

        try
        {
            using Mat src = Mat.FromPixelData(
                Height, Width, MatType.CV_8UC1, OriginalGray);
            using Mat dst = new();
            var center = new Point2f(Width / 2f, Height / 2f);
            using Mat rotation = Cv2.GetRotationMatrix2D(center, angleDeg, 1.0);
            Cv2.WarpAffine(
                src, dst, rotation, new CvSize(Width, Height),
                InterpolationFlags.Linear, BorderTypes.Replicate);

            var rotated = new byte[Width * Height];
            Marshal.Copy(dst.Data, rotated, 0, rotated.Length);
            CurrentGray = rotated;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail("虚拟旋转失败：" + ex.Message);
        }
    }

    public Task<OperationResult<VisionFrame>> GrabAsync(
        long frameId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (CurrentGray == null || Width <= 0 || Height <= 0)
        {
            return Task.FromResult(
                OperationResult<VisionFrame>.Fail("图片文件未载入。"));
        }

        var frame = new VisionFrame
        {
            FrameId = frameId,
            Timestamp = DateTimeOffset.UtcNow,
            GrayImage = CurrentGray,
            ImageWidth = Width,
            ImageHeight = Height,
            Parts = new List<DetectedPart>(),
        };
        return Task.FromResult(OperationResult<VisionFrame>.Ok(frame));
    }
}

/// <summary>
/// 下相机模板测角：用模板匹配的最佳角度作为“测量角”，再走 AngleCorrection
/// 计算 参考角 - 测量角、对称归一化、方向和限幅。
/// 与上相机模板分开使用 <see cref="TemplateStore"/>（OfflineWorkcell.LowerTemplates）。
/// </summary>
internal static class LowerCameraTemplateMatcher
{
    public static OperationResult<(DetectedPart Part, InspectionResult Result)> Measure(
        VisionFrame frame,
        TemplateSnapshot? template,
        LowerCameraSettings settings)
    {
        if (frame.GrayImage == null ||
            frame.ImageWidth <= 0 ||
            frame.ImageHeight <= 0)
        {
            return OperationResult<(DetectedPart, InspectionResult)>.Fail(
                "下相机没有返回灰度图。");
        }

        if (template == null || !template.HasValidImage)
        {
            return OperationResult<(DetectedPart, InspectionResult)>.Fail(
                "请先学习下相机模板（框 ROI → 学习模板）。");
        }

        int maxMatches = Math.Clamp(settings.MaxMatches, 1, 10);
        IReadOnlyList<DetectedPart> matches = SimpleTemplateMatcher.Match(
            frame.GrayImage,
            frame.ImageWidth,
            frame.ImageHeight,
            template.GrayImage,
            template.Width,
            template.Height,
            settings.AngleMinDeg,
            settings.AngleMaxDeg,
            settings.AngleStepDeg,
            settings.ScaleMin,
            settings.ScaleMax,
            settings.ScaleStep,
            maxMatches,
            settings.ScoreThreshold);

        if (matches.Count == 0)
        {
            return OperationResult<(DetectedPart, InspectionResult)>.Fail(
                $"下相机模板匹配失败：分数低于 {settings.ScoreThreshold:F2}。");
        }

        DetectedPart best = matches
            .OrderByDescending(m => m.Confidence)
            .First();

        InspectionResult result = AngleCorrection.Compute(best.AngleDeg, settings);
        result.Confidence = best.Confidence;

        return OperationResult<(DetectedPart, InspectionResult)>.Ok((best, result));
    }
}

/// <summary>
/// 真机/图片下相机 Inspector：实现 PickPlaceRunner 需要的 ILowerCameraInspector。
/// 它不拥有相机；页面关闭/断开时由 UI 负责 ResetLowerCameraInspector + 释放相机。
/// </summary>
internal sealed class TemplateAngleInspector : ILowerCameraInspector
{
    private readonly ILowerCameraFrameSource _source;
    private readonly TemplateStore _templates;
    private long _frameId;

    public TemplateAngleInspector(
        ILowerCameraFrameSource source,
        TemplateStore templates)
    {
        _source = source;
        _templates = templates;
    }

    public string Name => _source.Name;

    public async Task<OperationResult<InspectionResult>> InspectAsync(
        PickTarget target,
        LowerCameraSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (!_source.IsConnected)
        {
            return OperationResult<InspectionResult>.Fail(
                $"下相机未连接/未载入图片（{_source.Name}）。");
        }

        OperationResult<VisionFrame> grabbed = await _source.GrabAsync(
            ++_frameId,
            TimeSpan.FromSeconds(3),
            cancellationToken).ConfigureAwait(false);
        if (!grabbed.Success)
        {
            return OperationResult<InspectionResult>.Fail(
                grabbed.Error ?? "下相机取图失败。");
        }

        OperationResult<(DetectedPart Part, InspectionResult Result)> measured =
            LowerCameraTemplateMatcher.Measure(
                grabbed.Value!, _templates.Current, settings);
        return measured.Success
            ? OperationResult<InspectionResult>.Ok(measured.Value.Result)
            : OperationResult<InspectionResult>.Fail(
                measured.Error ?? "下相机测角失败。");
    }
}
