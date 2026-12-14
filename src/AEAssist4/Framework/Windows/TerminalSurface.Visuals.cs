using System.Runtime.InteropServices;

namespace AEAssist4.Framework.Windows;

// 以物理像素缓存磨砂片和刻度，不在每帧重算折射纹理。
internal sealed partial class TerminalSurface
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize, X, Y, Used, Important;
    }
    [DllImport(Gdi)] private static extern unsafe int StretchDIBits(nint dc, int x, int y, int w, int h, int a, int b, int sw, int sh, void* pixels, ref BitmapInfo format, uint usage, uint operation);
    [DllImport(User)] private static extern bool OpenClipboard(nint h);
    [DllImport(User)] private static extern bool CloseClipboard();
    [DllImport(User)] private static extern bool EmptyClipboard();
    [DllImport(User)] private static extern nint SetClipboardData(uint type, nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint h);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint h);
    internal void Copy(string value)
    {
        if (!OpenClipboard(_window)) return;
        var memory = GlobalAlloc(2, (nuint)((value.Length + 1) * 2));
        try
        {
            var address = GlobalLock(memory);
            if (address == 0) return;
            Marshal.Copy((value + "\0").ToCharArray(), 0, address, value.Length + 1);
            GlobalUnlock(memory);
            if (EmptyClipboard() && SetClipboardData(13, memory) != 0) memory = 0;
        }
        finally { if (memory != 0) GlobalFree(memory); CloseClipboard(); }
    }

    private readonly Dictionary<int, uint[]> _art = new();
    private static uint Mix(uint a, uint b, float t)
    {
        var k = (uint)(Math.Clamp(t, 0, 1) * 256);
        var j = 256 - k;
        return ((((a & 0xff00ff) * j + (b & 0xff00ff) * k) >> 8) & 0xff00ff) | ((((a & 0xff00) * j + (b & 0xff00) * k) >> 8) & 0xff00);
    }

    private unsafe void Fins(int x, int y, int width, int height, int kind)
    {
        int w = kind == 0 ? 720 : 560, h = kind == 0 ? 160 : kind == 1 ? 312 : 180;
        if (!_art.TryGetValue(kind, out var pixels))
        {
            pixels = new uint[w * h];
            uint bg = kind == 2 ? Ink : Paper;
            for (int i = 0; i < w; i++)
            {
                float u = i / (float)w;
                float weight = MathF.Sin(u * MathF.PI);
                for (int j = 0; j < h; j++)
                {
                    var v = j / (float)h;
                    float z = (i + j * .43f) / (kind == 2 ? 18 : 21f);
                    float f = z - MathF.Floor(z);
                    float ridge = .32f + .2f * MathF.Cos(MathF.Floor(z) * .24f + kind);
                    float q = v - ridge;
                    float fade = weight * Math.Clamp((1 - v) * 2.5f, 0, 1) * Math.Clamp(v * 5, 0, 1);
                    float a = q < 0 ? .27f + .45f * f : .18f + .81f * f;
                    uint tint = Mix(0xfffdf8, kind == 2 ? 0x61584eu : 0xa68a73u, a);
                    tint = Mix(tint, 0xffffff, Math.Max(1 - 12 * f, 1 - MathF.Abs(q) * 46));
                    pixels[j * w + i] = Mix(bg, tint, fade * (kind == 2 ? Math.Clamp(2 * u - .5f, 0, 1) : .82f));
                }
            }
            if (kind != 2)
            {
                int cx = kind == 1 ? 324 : 546, cy = h / 2, r = kind == 1 ? 116 : 67;
                for (int j = 0; j < h; j++)
                    for (int i = cx - r - 21; i <= cx + r + 21; i++)
                    {
                        float dx = i - cx, dy = j - cy;
                        var dist = MathF.Sqrt(dx * dx + dy * dy);
                        ref var p = ref pixels[j * w + i];
                        if (dist < r * .76f) p = Mix(p, Paper, .78f);
                        p = Mix(p, Ink, 1.6f - MathF.Abs(dist - r));
                        p = Mix(p, 0xffffff, 2.4f - MathF.Abs(dist - .82f * r));
                        p = Mix(p, Muted, 1.2f - MathF.Abs(dist - .51f * r));
                        if (kind == 1 && dist > r + 7 && dist < r + 18)
                            p = Mix(p, Muted, 1.3f - MathF.Abs(MathF.Sin(30 * MathF.Atan2(dy, dx))) * 4.7f);
                        if (kind == 0 && dist < 6) p = Ink;
                    }
            }
            _art[kind] = pixels;
        }
        var fmt = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
        fixed (uint* ptr = pixels) StretchDIBits(_dc, Px(x), Px(y), Px(width), Px(height), 0, 0, w, h, ptr, ref fmt, 0, 0xcc0020);
        if (kind == 2) return;
        int center = x + (kind == 1 ? width * 162 / 280 : 273), mid = y + height / 2;
        float theta = (_time % 30000) * MathF.Tau / 30000f + _phase;
        var radius = kind == 1 ? height * 58 / 156 : 33;
        for (int i = 0; i < 3; i++)
        {
            float angle = i == 0 ? theta : -2 * theta + (i - 1) * MathF.PI;
            float rr = i == 0 ? radius : radius * .82f;
            int ax = center + (int)(rr * MathF.Cos(angle)), ay = mid + (int)(rr * MathF.Sin(angle));
            int size = i == 0 ? 4 : 3;
            for (int k = -size; k <= size; k++)
            {
                int dx = (int)MathF.Sqrt(size * size - k * k);
                Fill(ax - dx, ay + k, dx * 2 + 1, 1, i == 0 ? Ink : Orange);
            }
        }
    }

    internal void Dial(string job)
    {
        if (_right - _left < 600) return;
        int h = Math.Clamp(H - 410, 207, 279) - 61;
        int width = h * 280 / 156;
        int x = _right - width;
        Fins(x, _y, width, h, 1);
        Text(x + width * 162 / 280 - 45, _y + h / 2 - 14, 90, 28, job, 17, Ink, true, true);
        _y += (h - 146) / 2;
    }
    internal bool Archive(string label)
    {
        var r = Place(_right - _left, 88);
        var w = r.R - r.X;
        Fill(r.X, r.Y, w, 88, Ink);
        var offset = Hot ? 6 : 0;
        Fins(r.R - Math.Min(w, 273), r.Y, Math.Min(w, 273), 88, 2);
        Text(r.X + 15 + offset, r.Y + 16, w - 28, 22, "A R C H I V E    /    04", 12, Orange, true);
        Text(r.X + 15 + offset, r.Y + 38, w - 28, 31, label, 17, White, true);
        if (Hot) Fill(r.X, r.Y, 4, 88, Orange);
        return Pick();
    }
}
