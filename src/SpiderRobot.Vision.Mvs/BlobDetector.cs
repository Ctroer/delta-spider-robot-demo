using SpiderRobot.Core.Models;

namespace SpiderRobot.Vision.Mvs;

/// <summary>
/// 极简二值斑点检测：阈值 → 4 邻域连通域 → 质心/面积/二阶矩角度。
/// 适合背光/高对比度的工件；复杂工件请换 OpenCvSharp 模板匹配或 YOLO。
/// </summary>
internal static class BlobDetector
{
    public static List<DetectedPart> Detect(
        byte[] gray, int width, int height, MvsCameraOptions options)
    {
        var result = new List<DetectedPart>();
        if (width <= 0 || height <= 0 || gray.Length < width * height)
        {
            return result;
        }

        var visited = new bool[width * height];
        var stack = new Stack<int>();

        for (int index = 0; index < width * height; ++index)
        {
            if (visited[index] || !IsInk(gray[index], options))
            {
                continue;
            }

            stack.Push(index);
            visited[index] = true;

            long area = 0;
            double sumX = 0, sumY = 0, sumXX = 0, sumYY = 0, sumXY = 0;

            while (stack.Count > 0)
            {
                int current = stack.Pop();
                int x = current % width;
                int y = current / width;

                ++area;
                sumX += x;
                sumY += y;
                sumXX += (double)x * x;
                sumYY += (double)y * y;
                sumXY += (double)x * y;

                TryPush(x - 1, y);
                TryPush(x + 1, y);
                TryPush(x, y - 1);
                TryPush(x, y + 1);
            }

            if (area < options.MinBlobArea || area > options.MaxBlobArea)
            {
                continue;
            }

            double cx = sumX / area;
            double cy = sumY / area;
            double mu20 = sumXX / area - cx * cx;
            double mu02 = sumYY / area - cy * cy;
            double mu11 = sumXY / area - cx * cy;
            double angleRad = 0.5 * Math.Atan2(2 * mu11, mu20 - mu02);
            double angleDeg = angleRad * 180.0 / Math.PI;

            result.Add(new DetectedPart
            {
                Uid = Guid.NewGuid().ToString("N"),
                PartType = "blob",
                PixelX = cx,
                PixelY = cy,
                AngleDeg = NormalizeAngle(angleDeg),
                Confidence = 1.0,
            });

            if (result.Count >= options.MaxParts)
            {
                break;
            }
        }

        return result;

        void TryPush(int x, int y)
        {
            if (x < 0 || x >= width || y < 0 || y >= height)
            {
                return;
            }
            int next = y * width + x;
            if (visited[next] || !IsInk(gray[next], options))
            {
                return;
            }
            visited[next] = true;
            stack.Push(next);
        }
    }

    private static bool IsInk(byte value, MvsCameraOptions options)
    {
        byte adjusted = options.Invert ? (byte)(255 - value) : value;
        return adjusted >= options.Threshold;
    }

    private static double NormalizeAngle(double angle)
    {
        while (angle >= 90) angle -= 180;
        while (angle < -90) angle += 180;
        return angle;
    }
}
