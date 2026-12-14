using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.Home;
using AEAssist4.ImGuiEx.Controls;

namespace AEAssist4.Framework.Windows;

// 直接在主窗口合成档案 GPU 画面和原生文字，主界面及档案共用同一套输入。
internal sealed partial class TerminalSurface
{
    private ArchiveDeck? _deck;
    private uint[]? _pixels;
    private long _lastFrame;
    private string[]? _jobs;
    private string? _jobList;
    private bool _ready;
    private Vector4[] _submitted = new Vector4[32], _visible = new Vector4[32];
    private (Vector2 Start, Vector2 End) _pendingSticker, _sticker;

    internal void ResetDeck(IArchiveRenderer renderer)
    {
        _deck?.Reset();
        _ready = false;
        _lastFrame = 0;
        renderer.OnWindowClosed();
    }

    internal unsafe bool ArchiveFrame(IArchiveRenderer renderer)
    {
        _deck ??= new ArchiveDeck(JobArchiveWindow.Codes, renderer.Render);
        _pixels ??= new uint[1128 * 648];
        var labels = App.Loc("home.archive_jobs"); // 职业
        if (_jobList != labels) { _jobList = labels; _jobs = labels.Split('|'); }
        float scale = MathF.Min(W / 940f, H / 540f);
        int x = (W - (int)(940 * scale)) / 2, y = (H - (int)(540 * scale)) / 2;
        int X(float u) => x + (int)(u * scale);
        int Y(float v) => y + (int)(v * scale);
        void Write(float u, float v, int w, int h, string text, int size, bool bold = false, uint color = Ink, bool center = false)
            => Text(X(u), Y(v), (int)(w * scale), (int)(h * scale), text, Math.Max(9, (int)(size * scale)), color, bold, center);

        var mouse = new Vector2((_mx - x) / scale, (_my - y) / scale);
        bool close = Vector2.DistanceSquared(mouse, new(906, 31)) < 21 * 21;
        if ((close && _click) || CloseRequested || (_escape && _submitted[2].Z < 0))
        {
            CloseRequested = false;
            ResetDeck(renderer);
            return false;
        }
        var dt = _lastFrame == 0 ? .016f : Math.Clamp((_time - _lastFrame) * .001f, 0, .05f);
        _lastFrame = _time;
        Span<Vector4> scene = stackalloc Vector4[32];
        _pointer = _deck.Advance(scene, mouse, Hover(0, 0, W, H), _click && !close && mouse.Y > 55, close, _escape, dt);
        scene[27].Z = 1;
        var sticker = _deck.StickerBounds(new(scene[3].X, scene[3].Y, scene[3].Z));
        var received = renderer.RenderPixels(scene, _pixels);
        if (received)
        {
            _ready = true;
            (_submitted, _visible) = (_visible, _submitted);
            _sticker = _pendingSticker;
        }
        if (!_ready || received)
        {
            scene.CopyTo(_submitted);
            _pendingSticker = sticker;
        }
        Fill(0, 0, W + 1, H + 1, 0xeee9e5);
        if (_ready)
        {
            var fmt = new BitmapInfo { Size = 40, Width = 1128, Height = -648, Planes = 1, Bits = 32 };
            fixed (uint* ptr = _pixels)
                StretchDIBits(_dc, Px(x), Px(y), Px((int)(940 * scale)), Px((int)(540 * scale)), 0, 0, 1128, 648, ptr, ref fmt, 0, 0xcc0020);
        }
        var time = _ready ? _visible[2].W : 0;
        var index = (int)_visible[2].Y;
        var code = JobArchiveWindow.Codes[index];
        var name = _jobs != null && index < _jobs.Length ? _jobs[index] : code;
        var rise = _visible[1].Z;
        var turn = _visible[1].W;
        Write(29, 43, 230, 37, "AE  LAB", 31, true);
        Write(30, 77, 260, 16, "COMBAT  INFORMATION", 12, true);
        Write(29, 91, 220, 24, "ARCHIVE   OS", 19);
        if (time < .47f)
        {
            float k = 1 - .62f * Math.Clamp((time - .09f) / .38f, 0, 1);
            uint tone = Mix(Ink, Paper, Math.Clamp((time - .25f) / .22f, 0, 1));
            Write(320, 270 - 48 * k, 300, 44, "AE ASSIST", Math.Max(10, (int)(36 * k)), true, tone, true);
            Fill(X(470 - 98 * k), Y(270), (int)(196 * k * scale), (int)(31 * k * scale), tone);
            Write(320, 270, 300, (int)(31 * k), "ARCHIVE   /   OS", (int)(20 * k), true, White, true);
        }
        if (time < 1.1f) Write(887, 11, 38, 38, "×", 23, false, Ink, true);
        if (time > .7f && rise < .5f) Write(482, 247, 350, 26, $"FILE   /   A-{index + 1:000}    {code}", 17, true);
        if (rise > .5f && turn < .65f) Write(606, 237, 280, 32, code + "   " + name, 18, true);
        if (turn > .65f)
        {
            Write(725, 210, 205, 22, $"JOB   /   A-{index + 1:000}", 14);
            Write(725, 232, 205, 36, code, 29, true);
            Write(725, 271, 205, 24, name, 19);
        }
        if (_visible[2].X > .3f || rise > .05f)
        {
            var start = _sticker.Start;
            var end = _sticker.End;
            if (end.X - start.X > 45)
            {
                Write(start.X + 2, start.Y, 94, 15, "AE LAB  /  INFO", 10, true);
                Write(start.X + 2, start.Y + 15, 94, 19, $"A-{index + 1:000}   {code}", 12, true);
            }
        }
        if (time > 1.02f)
        {
            Write(31, 477, 710, 28, App.Loc(rise > .3f ? "home.archive_back" : "home.archive_hint"), 15); // 返回或抽取
            Write(777, 477, 130, 27, "AEASSIST   /   04", 13, true);
        }
        return true;
    }
}
