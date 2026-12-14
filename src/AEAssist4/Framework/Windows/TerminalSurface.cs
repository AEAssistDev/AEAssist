using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AEAssist4.Framework.Windows;

// 使用游戏拥有的无边框工具窗。所有消息仅限本窗，不挂接游戏的输入或交换链。
internal sealed partial class TerminalSurface : IDisposable
{
    private const string User = "user32.dll", Gdi = "gdi32.dll";
    // STATIC 默认命中测试返回 HTTRANSPARENT。SS_NOTIFY 让系统把鼠标消息派给本窗。
    private const uint SsNotify = 0x0100;
    private const int CornerRadius = 14;
    [DllImport(Gdi)] private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);
    [DllImport(User)] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    private const uint Ink = 0x171615, Paper = 0xeeeae6, White = 0xfcfaf8, Orange = 0xff790e, Muted = 0x635d57, Rule = 0xcac3bb;
    private nint _window, _dc, _bitmap, _old, _edit;
    private readonly Dictionary<(int, bool), nint> _fonts = new();
    private readonly Dictionary<uint, nint> _brushes = new();
    private readonly Callback _handler;
    private GCHandle _pin;
    private int _width, _height, _scale = 100;
    private int _mx, _my, _pressX, _pressY, _wheel;
    private bool _down, _click, _start, _end, _escape, _shown;
    private string? _editing;
    private long _time;
    [DllImport(User)] private static extern nint SetCursor(nint cursor);
    [DllImport(User)] private static extern nint LoadCursorW(nint instance, nint id);
    private bool _pointer;
    private int _drag;
    private Rect _bounds;
    private Point _anchor;
    internal nint WindowHandle => _window;
    internal nint BackBuffer => _bitmap;
    internal int W => _width * 100 / _scale;
    internal int H => _height * 100 / _scale;
    internal Vector2 Position { get; private set; }
    internal Vector2 Size => new(_width, _height);
    internal bool CloseRequested;
    private int Px(int v) => (int)MathF.Round(v * _scale * .01f);
    private int Unit(int v) => v * 100 / _scale;
    private readonly record struct Point(int X, int Y);
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int X, Y, R, B; public Rect(int x, int y, int r, int b) { X = x; Y = y; R = r; B = b; } }
    private delegate nint Callback(nint hwnd, uint msg, nint w, nint l, nuint id, nuint data);
    [DllImport(User, CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint owner, nint menu, nint instance, nint param);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint h, Callback proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint h, Callback proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint h, uint msg, nint w, nint l);
    [DllImport(User)] private static extern bool DestroyWindow(nint h);
    [DllImport(User)] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport(User)] private static extern bool SetWindowPos(nint h, nint z, int x, int y, int w, int height, uint flags);
    [DllImport(User)] private static extern bool GetWindowRect(nint h, out Rect rect);
    [DllImport(User)] private static extern bool GetClientRect(nint h, out Rect rect);
    [DllImport(User)] private static extern bool GetCursorPos(out Point pt);
    [DllImport(User)] private static extern bool ClientToScreen(nint h, ref Point p);
    [DllImport(User)] private static extern nint SetCapture(nint h);
    [DllImport(User)] private static extern bool ReleaseCapture();
    [DllImport(User)] private static extern nint SetFocus(nint h);
    [DllImport(User)] private static extern nint GetFocus();
    [DllImport(User)] private static extern uint GetDpiForWindow(nint h);
    [DllImport(User)] private static extern nint GetDC(nint h);
    [DllImport(User)] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport(User)] private static extern nint SendMessageW(nint h, uint msg, nint w, nint l);
    [DllImport(User)] private static extern bool PostMessageW(nint h, uint msg, nint w, nint l);
    [DllImport(User, CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint h, StringBuilder text, int count);
    [DllImport(User, CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int count, ref Rect area, uint flags);
    [DllImport(User)] private static extern int FillRect(nint dc, ref Rect area, nint brush);
    [DllImport(Gdi)] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport(Gdi)] private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport(Gdi)] private static extern bool DeleteDC(nint dc);
    [DllImport(Gdi)] private static extern bool DeleteObject(nint obj);
    [DllImport(Gdi)] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport(Gdi)] private static extern nint CreateSolidBrush(uint color);
    [DllImport(Gdi)] private static extern int SetBkMode(nint dc, int mode);
    [DllImport(Gdi)] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport(Gdi)] private static extern int SaveDC(nint dc);
    [DllImport(Gdi)] private static extern bool RestoreDC(nint dc, int saved);
    [DllImport(Gdi)] private static extern int IntersectClipRect(nint dc, int x, int y, int r, int b);
    [DllImport(Gdi)] private static extern bool BitBlt(nint dc, int x, int y, int w, int h, nint src, int sx, int sy, uint op);
    [DllImport(Gdi, CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int angle, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint precision, uint clip, uint quality, uint family, string face);

    public TerminalSurface() => _handler = Message;

    private nint Message(nint h, uint msg, nint w, nint l, nuint id, nuint data)
    {
        switch (msg)
        {
            case 0x8001: DestroyWindow(h); return 0;
            case 0x14: return 1; // 双缓冲绘制，无需擦除。
            case 0x10: CloseRequested = true; return 0;
            case 0x100 when w == 27: _escape = true; return 0;
            case 0x201: // WM_LBUTTONDOWN
            case 0x203: // WM_LBUTTONDBLCLK 取代连续点击的第二次按下
                _pressX = Unit((short)l); _pressY = Unit((short)(l >> 16));
                _start = _down = true;
                if (_shown) SetCapture(h);
                if (_edit != 0) SetFocus(h);
                return 0;
            case 0x202:
                _click = _down; _down = false; _end = true;
                if (_shown) ReleaseCapture();
                return 0;
            case 0x215: _down = false; _drag = 0; return 0;
            case 0x20: // WM_SETCURSOR
                SetCursor(LoadCursorW(0, _mx >= W - 20 && _my >= H - 20 ? 32642 : _pointer ? 32649 : 32512));
                return 1;
            case 0x20a: _wheel += (short)(w >> 16); return 0;
            case 0x82:
                RemoveWindowSubclass(h, _handler, id);
                _window = 0;
                if (_pin.IsAllocated) _pin.Free();
                break;
        }
        return DefSubclassProc(h, msg, w, l);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Hwnd;
        public uint Type;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public Point Point;
        public uint Reserved;
    }
    [DllImport(User)] private static extern bool PeekMessageW(out NativeMessage message, nint window, uint from, uint to, uint remove);
    [DllImport(User)] private static extern bool TranslateMessage(ref NativeMessage message);
    [DllImport(User)] private static extern nint DispatchMessageW(ref NativeMessage message);
    [DllImport(User)] private static extern void PostQuitMessage(int code);

    // 某些宿主在独立渲染线程调用 Draw，仅读取本终端及其编辑框的消息。
    internal bool NeedsPaint(long now, bool archive)
    {
        if (_window == 0 || !_shown) return true;
        for (int i = 0; i < 64 && _window != 0 && PeekMessageW(out var m, _window, 0, 0, 1); i++)
        {
            if (m.Type == 0x12) { PostQuitMessage((int)m.WParam); break; }
            TranslateMessage(ref m);
            DispatchMessageW(ref m);
        }
        return _start || _end || _down || _wheel != 0 || _escape || CloseRequested || now - _time >= (archive ? 14 : 20);
    }

    internal void Show(nint owner, long time)
    {
        _time = time;

        var origin = new Point();
        if (owner != 0) ClientToScreen(owner, ref origin);
        if (_window == 0)
        {
            _scale = owner == 0 ? 100 : Math.Clamp((int)GetDpiForWindow(owner) * 100 / 96, 100, 200);
            GetClientRect(owner, out var parent);
            if (owner != 0) _scale = Math.Clamp(Math.Min(_scale, Math.Min(parent.R * 100 / 700, parent.B * 100 / 490)), 100, 200);
            var width = Px(996);
            var height = Px(686);
            if (owner != 0)
            {
                width = Math.Min(width, Math.Max(620, parent.R - 20));
                height = Math.Min(height, Math.Max(400, parent.B - 20));
            }
            _window = CreateWindowExW(0x80, "STATIC", "AEAssist4", 0x82000000 | SsNotify,
                origin.X + Math.Max(0, (parent.R - width) / 2), origin.Y + Math.Max(0, (parent.B - height) / 2), width, height, owner, 0, 0, 0);
            if (_window == 0 || !SetWindowSubclass(_window, _handler, 1, 0))
            {
                if (_window != 0) DestroyWindow(_window);
                _window = 0;
                throw new InvalidOperationException("Cannot open AEAssist terminal");
            }
            _pin = GCHandle.Alloc(this);
        }
        if (!_shown && owner != 0) { ShowWindow(_window, 4); _shown = true; }
        GetCursorPos(out var pt);
        GetWindowRect(_window, out var rect);
        _mx = Unit(pt.X - rect.X); _my = Unit(pt.Y - rect.Y);
        if (owner == 0) { _mx = _pressX; _my = _pressY; }
        Position = new(rect.X - origin.X, rect.Y - origin.Y);
        if (_start && _down)
        {
            _drag = _pressX >= W - 20 && _pressY >= H - 20 ? 2 : _pressY < 98 && _pressX < W - 60 ? 1 : 0;
            _anchor = pt; _bounds = rect;
        }
        if (_drag != 0 && _down)
        {
            int dx = pt.X - _anchor.X, dy = pt.Y - _anchor.Y;
            if (_drag == 1) SetWindowPos(_window, 0, _bounds.X + dx, _bounds.Y + dy, 0, 0, 0x15);
            else SetWindowPos(_window, 0, 0, 0, Math.Clamp(_bounds.R - _bounds.X + dx, Px(650), 4096), Math.Clamp(_bounds.B - _bounds.Y + dy, Px(440), 2880), 0x16);
        }
        GetClientRect(_window, out var client);
        if (client.R != _width || client.B != _height || _dc == 0)
        {
            FreeBuffer();
            _width = client.R; _height = client.B;
            // 轮廓同时限制绘制与鼠标命中，右下角保留内部缩放区。
            var diameter = Px(CornerRadius * 2);
            var region = CreateRoundRectRgn(0, 0, _width + 1, _height + 1, diameter, diameter);
            if (region != 0 && SetWindowRgn(_window, region, true) == 0)
                DeleteObject(region); // 成功后由 Windows 接管区域。
            var screen = GetDC(_window);
            _dc = CreateCompatibleDC(screen);
            _bitmap = CreateCompatibleBitmap(screen, _width, _height);
            ReleaseDC(_window, screen);
            if (_dc == 0 || _bitmap == 0)
            {
                FreeBuffer();
                throw new InvalidOperationException("Unable to allocate native terminal buffer");
            }
            _old = SelectObject(_dc, _bitmap);
            SetBkMode(_dc, 1);
            SetStretchBltMode(_dc, 4);
            SetBrushOrgEx(_dc, 0, 0, 0);
        }
        _pointer = false;
        _editSeen = false;
        _tip = null;
        Fill(0, 0, W + 1, H + 1, Paper);
    }

    internal void Present()
    {
        if (!_editSeen) EndEdit();
        if (!_shown) { _start = _end = _click = _escape = false; _wheel = 0; _sliderY = int.MinValue; return; }
        var dc = GetDC(_window);
        BitBlt(dc, 0, 0, _width, _height, _dc, 0, 0, 0xcc0020);
        ReleaseDC(_window, dc);
        if (_end || !_down) _sliderY = int.MinValue;
        _start = _end = _click = _escape = false; _wheel = 0;
    }

    internal void Hide()
    {
        if (_down && _shown) ReleaseCapture();
        EndEdit();
        if (_window != 0 && _shown) ShowWindow(_window, 0);
        _shown = _down = _start = _click = _end = _escape = CloseRequested = false;
        _wheel = _drag = 0;
    }

    private void FreeBuffer()
    {
        if (_dc == 0) return;
        SelectObject(_dc, _old);
        DeleteObject(_bitmap); DeleteDC(_dc);
        _dc = 0;
    }

    public void Dispose()
    {
        if (_window != 0 && !DestroyWindow(_window)) PostMessageW(_window, 0x8001, 0, 0);
        FreeBuffer();
        foreach (var font in _fonts.Values) DeleteObject(font);
        foreach (var brush in _brushes.Values) DeleteObject(brush);
        _fonts.Clear(); _brushes.Clear();
    }

    private static uint Rgb(uint c) => ((c & 255) << 16) | (c & 0xff00) | ((c >> 16) & 255);
    [DllImport(Gdi)] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport(Gdi)] private static extern bool SetBrushOrgEx(nint dc, int x, int y, nint previous);

    private nint Font(int size, bool bold = false)
    {
        if (!_fonts.TryGetValue((size, bold), out var f))
            _fonts[(size, bold)] = f = CreateFontW(-Px(size), 0, 0, 0, bold ? 750 : 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        return f;
    }
    private void Fill(int x, int y, int width, int height, uint color)
    {
        if (width <= 0 || height <= 0) return;
        var r = new Rect(Px(x), Px(y), Px(x + width), Px(y + height));
        if (!_brushes.TryGetValue(color, out var b))
            _brushes[color] = b = CreateSolidBrush(Rgb(color));
        FillRect(_dc, ref r, b);
    }
    private void Text(int x, int y, int width, int height, string text, int size = 15, uint color = Ink, bool bold = false, bool center = false, bool wrap = false)
    {
        var r = new Rect(Px(x), Px(y), Px(x + width), Px(y + height));
        SelectObject(_dc, Font(size, bold)); SetTextColor(_dc, Rgb(color));
        DrawTextW(_dc, text, -1, ref r, 0x800 | (wrap ? 0x2010u : 0x8024u) | (center ? 1u : 0u));
    }
    private (int Width, int Height) Measure(string text, int width = 0, int size = 15, bool bold = false)
    {
        SelectObject(_dc, Font(size, bold));
        var r = new Rect(0, 0, Px(width), 0);
        DrawTextW(_dc, text, -1, ref r, 0xc00 | (width > 0 ? 0x2010u : 0x20u));
        return (Unit(r.R) + 2, Unit(r.B) + 2);
    }
}
