using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SpiderRobot.Ui;

/// <summary>灰度字节数组（行优先，8bpp）→ 灰阶 Bitmap。</summary>
internal static class GrayBitmapFactory
{
    /// <summary>
    /// 从图片文件读 8 位灰度（BMP/JPG/PNG/TIF）。彩色图按 BT.601 加权转灰度，
    /// 用于“相机设置→载入图片→框 ROI→学习模板”的离线选模板。
    /// </summary>
    public static (byte[] Gray, int Width, int Height) FromFile(string path)
    {
        using var source = new Bitmap(path);
        int width = source.Width;
        int height = source.Height;
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("图片宽高为 0。");
        }

        using var rgb = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(rgb))
        {
            graphics.Clear(Color.White); // PNG 透明区域按白底处理
            graphics.DrawImage(source, 0, 0, width, height);
        }

        var gray = new byte[width * height];
        BitmapData data = rgb.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format24bppRgb);
        try
        {
            int stride = data.Stride;
            var buffer = new byte[stride * height];
            Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);

            for (int y = 0; y < height; ++y)
            {
                int row = y * stride;
                for (int x = 0; x < width; ++x)
                {
                    int i = row + x * 3;
                    byte b = buffer[i];
                    byte g = buffer[i + 1];
                    byte r = buffer[i + 2];
                    gray[y * width + x] =
                        (byte)((r * 299 + g * 587 + b * 114) / 1000);
                }
            }
        }
        finally
        {
            rgb.UnlockBits(data);
        }

        return (gray, width, height);
    }

    public static Bitmap FromGray(byte[] gray, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "宽高必须为正数。");
        }
        if (gray.Length < width * height)
        {
            throw new ArgumentException("灰度数据长度不足。", nameof(gray));
        }

        var bitmap = new Bitmap(width, height, PixelFormat.Format8bppIndexed);
        ColorPalette palette = bitmap.Palette;
        for (int i = 0; i < 256; ++i)
        {
            palette.Entries[i] = Color.FromArgb(i, i, i);
        }
        bitmap.Palette = palette;

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format8bppIndexed);
        try
        {
            for (int y = 0; y < height; ++y)
            {
                Marshal.Copy(gray, y * width,
                    IntPtr.Add(data.Scan0, y * data.Stride), width);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }
}
