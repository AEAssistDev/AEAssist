using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using OpenTK.Graphics.OpenGL4;
using SkiaSharp;
using PixelFormat = OpenTK.Graphics.OpenGL4.PixelFormat;

namespace AEAssist4.Simulator.Automation;

// 离屏帧缓冲像素截图采集器：使用 GL.ReadPixels (PackAlignment=1) 针对性捕获整屏、单窗体紧致裁剪或组合工作区，
// 并支持生成带控件边界框的标注副本用于排查定位与重叠问题。
internal sealed class FrameCapture(OffscreenFramebuffer framebuffer)
{
    private readonly OffscreenFramebuffer _framebuffer = framebuffer;

    /// <summary>捕获整个离线视口为 PNG。</summary>
    public ScreenshotCaptureResult CaptureFullViewport(string outputPath)
        => CaptureRegion(0, 0, _framebuffer.Width, _framebuffer.Height, outputPath);

    /// <summary>按单窗口几何（含外边距）精准裁剪并保存为 PNG。</summary>
    public ScreenshotCaptureResult CaptureWindow(ImGuiWindowSnapshot window, string outputPath, int paddingPx = 8)
    {
        var x = (int)MathF.Floor(window.Pos.X) - paddingPx;
        var y = (int)MathF.Floor(window.Pos.Y) - paddingPx;
        var w = (int)MathF.Ceiling(window.Size.X) + paddingPx * 2;
        var h = (int)MathF.Ceiling(window.Size.Y) + paddingPx * 2;
        return CaptureRegion(x, y, w, h, outputPath);
    }

    /// <summary>捕获多个目标窗口的联合外接矩形区域。</summary>
    public ScreenshotCaptureResult CaptureComposite(IReadOnlyList<ImGuiWindowSnapshot> windows, string outputPath, int paddingPx = 12)
    {
        if (windows.Count == 0)
            return CaptureFullViewport(outputPath);

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        for (var i = 0; i < windows.Count; i++)
        {
            var win = windows[i];
            minX = MathF.Min(minX, win.Pos.X);
            minY = MathF.Min(minY, win.Pos.Y);
            maxX = MathF.Max(maxX, win.Pos.X + win.Size.X);
            maxY = MathF.Max(maxY, win.Pos.Y + win.Size.Y);
        }

        var x = (int)MathF.Floor(minX) - paddingPx;
        var y = (int)MathF.Floor(minY) - paddingPx;
        var w = (int)MathF.Ceiling(maxX - minX) + paddingPx * 2;
        var h = (int)MathF.Ceiling(maxY - minY) + paddingPx * 2;
        return CaptureRegion(x, y, w, h, outputPath);
    }

    /// <summary>将指定屏幕坐标矩形从离屏 FBO 回读并保存为 PNG（自动上下翻转）。</summary>
    public ScreenshotCaptureResult CaptureRegion(int screenX, int screenY, int width, int height, string outputPath)
    {
        var left = Math.Clamp(screenX, 0, _framebuffer.Width - 1);
        var top = Math.Clamp(screenY, 0, _framebuffer.Height - 1);
        var right = Math.Clamp(screenX + width, left + 1, _framebuffer.Width);
        var bottom = Math.Clamp(screenY + height, top + 1, _framebuffer.Height);
        var cropW = right - left;
        var cropH = bottom - top;

        // OpenGL 帧缓冲原点在左下角；屏幕坐标 (left, bottom) 对应 GL 原点起点。
        var glY = _framebuffer.Height - bottom;
        var byteCount = cropW * cropH * 4;
        var raw = new byte[byteCount];

        _framebuffer.Bind();
        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        GL.ReadPixels(left, glY, cropW, cropH, PixelFormat.Bgra, PixelType.UnsignedByte, raw);
        _framebuffer.Unbind();

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var flipped = new byte[byteCount];
        var srcRowBytes = cropW * 4;
        for (var dstRow = 0; dstRow < cropH; dstRow++)
        {
            var srcRow = cropH - 1 - dstRow;
            Array.Copy(raw, srcRow * srcRowBytes, flipped, dstRow * srcRowBytes, srcRowBytes);
        }

        using var bmp = new SKBitmap(new SKImageInfo(cropW, cropH, SKColorType.Bgra8888, SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(flipped, 0, bmp.GetPixels(), byteCount);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(outputPath);
        data.SaveTo(stream);
        return new ScreenshotCaptureResult(outputPath, left, top, cropW, cropH);
    }

    /// <summary>在截图副本上叠加控件语义包围盒与角色标签，方便调试布局问题。</summary>
    public static void SaveAnnotatedCopy(
        string sourcePngPath,
        string annotatedPath,
        Vector2 cropOrigin,
        IReadOnlyList<UiWidgetNode> nodes)
    {
        if (!File.Exists(sourcePngPath))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(annotatedPath)!);
        using var src = SKBitmap.Decode(sourcePngPath);
        using var copy = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(copy))
        {
            canvas.DrawBitmap(src, 0, 0);
            using var font = new SKFont(SKTypeface.Default, 11f);
            using var bgPaint = new SKPaint { Color = new SKColor(18, 22, 28, 190), Style = SKPaintStyle.Fill };
            using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };

            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (!node.Visible || node.Role is UiWidgetRole.Text or UiWidgetRole.Card)
                    continue;

                var rx = node.Min.X - cropOrigin.X;
                var ry = node.Min.Y - cropOrigin.Y;
                var rw = node.Width;
                var rh = node.Height;
                if (rw < 2f || rh < 2f || rx + rw < 0 || ry + rh < 0 || rx > src.Width || ry > src.Height)
                    continue;

                var penColor = node.Role switch
                {
                    UiWidgetRole.PillToggle or UiWidgetRole.StateSegment => new SKColor(0, 220, 255, 220),
                    UiWidgetRole.HotkeyTile => new SKColor(255, 190, 40, 220),
                    UiWidgetRole.Tab or UiWidgetRole.NavItem => new SKColor(120, 255, 120, 220),
                    _ => new SKColor(255, 95, 150, 200),
                };

                using var penPaint = new SKPaint { Color = penColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1f };
                canvas.DrawRect(rx, ry, rw, rh, penPaint);

                if (rh >= 16f && rw >= 24f)
                {
                    var tag = string.IsNullOrEmpty(node.Label)
                        ? node.Role.ToString()
                        : $"{node.Role}:{node.Label}";
                    if (tag.Length > 24)
                        tag = tag[..24];
                    var tagWidth = font.MeasureText(tag);
                    var tagHeight = font.Size + 2f;
                    var labelX = Math.Clamp(rx, 0f, Math.Max(0f, src.Width - tagWidth));
                    var labelY = ry >= tagHeight ? ry - tagHeight : ry;
                    canvas.DrawRect(labelX, labelY, tagWidth, tagHeight, bgPaint);
                    canvas.DrawText(tag, labelX, labelY + font.Size, font, textPaint);
                }
            }
        }

        using var image = SKImage.FromBitmap(copy);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(annotatedPath);
        encoded.SaveTo(stream);
    }
}

/// <summary>单次截图输出坐标与尺寸信息。</summary>
public readonly record struct ScreenshotCaptureResult(string FilePath, int OriginX, int OriginY, int Width, int Height);
