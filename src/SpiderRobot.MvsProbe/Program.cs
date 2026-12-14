using System.Globalization;
using System.Text;
using SpiderRobot.Core;
using SpiderRobot.Core.Models;
using SpiderRobot.Vision.Mvs;

Console.OutputEncoding = Encoding.UTF8;

string mode = args.Length == 0 ? "--list" : args[0].ToLowerInvariant();
int deviceIndex = ParseInt(args, "--index", 0);
float exposureUs = ParseFloat(args, "--exposure", 5000f);
bool trigger = !args.Contains("--continuous", StringComparer.OrdinalIgnoreCase);

if (mode == "--list")
{
    OperationResult<List<MvsDeviceInfo>> devices = MvsVisionSystem.EnumerateDevices();
    if (!devices.Success)
    {
        Console.WriteLine("枚举失败：" + devices.Error);
        return 1;
    }

    Console.WriteLine($"找到 {devices.Value!.Count} 台相机：");
    foreach (MvsDeviceInfo device in devices.Value)
    {
        Console.WriteLine("  " + device);
    }
    return 0;
}

if (mode == "--grab")
{
    var options = new MvsCameraOptions
    {
        DeviceIndex = deviceIndex,
        SoftwareTrigger = trigger,
        ExposureTimeUs = exposureUs,
        TimeoutMs = 3000,
    };

    using var mvs = new MvsVisionSystem(options);
    OperationResult connected = mvs.Connect();
    if (!connected.Success)
    {
        Console.WriteLine("连接失败：" + connected.Error);
        return 1;
    }

    Console.WriteLine("已连接：" + mvs.Name);
    OperationResult<VisionFrame> result = await mvs.TriggerAndDetectAsync(
        1, TimeSpan.FromSeconds(3));

    if (!result.Success)
    {
        Console.WriteLine("取图失败：" + result.Error);
        return 1;
    }

    VisionFrame frame = result.Value!;
    Console.WriteLine(
        $"取图成功：{frame.ImageWidth}×{frame.ImageHeight}，检测到 {frame.Parts.Count} 个斑点。");
    foreach (DetectedPart part in frame.Parts.Take(20))
    {
        Console.WriteLine(
            $"  {part.Uid[..8]}  pixel=({part.PixelX:F1},{part.PixelY:F1}) " +
            $"angle={part.AngleDeg:F1}°");
    }

    if (frame.GrayImage != null)
    {
        string path = Path.Combine(
            Environment.CurrentDirectory, "data", "mvs-preview.pgm");
        SavePgm(path, frame.GrayImage, frame.ImageWidth, frame.ImageHeight);
        Console.WriteLine("灰度预览已保存：" + path);
    }

    return 0;
}

Console.WriteLine("用法：");
Console.WriteLine("  dotnet run --list");
Console.WriteLine("  dotnet run --grab --index 0 --exposure 5000");
Console.WriteLine("  dotnet run --grab --continuous");
return 0;

static int ParseInt(string[] args, string name, int fallback)
{
    int index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length
        && int.TryParse(args[index + 1], out int value)
        ? value
        : fallback;
}

static float ParseFloat(string[] args, string name, float fallback)
{
    int index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length
        && float.TryParse(args[index + 1], NumberStyles.Float,
            CultureInfo.InvariantCulture, out float value)
        ? value
        : fallback;
}

static void SavePgm(string path, byte[] gray, int width, int height)
{
    string? directory = Path.GetDirectoryName(path);
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

    using FileStream stream = File.Create(path);
    using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true);
    writer.Write($"P5\n{width} {height}\n255\n");
    writer.Flush();
    stream.Write(gray, 0, gray.Length);
}
