using System.Numerics;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Effects;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>透视投影的透明档案架。场景以 940×540 为基准，文字和几何共用同一缩放。</summary>
public sealed class ArchiveDeck
{
    private const float Gap = 40;
    private static readonly Vector3 Width = new(426, 0, 0);
    private static readonly Vector3 Down = new(0, -280, 0);
    private static readonly Vector3 Depth = new(0, 0, 16);
    private ArchiveCamera _camera;
    private const uint Paper = 0xeee9e5;
    private readonly Func<ReadOnlySpan<Vector4>, nint> _render;
    private bool _drag;
    private float _closeHover;
    /// <summary>由档案场景内的关闭按钮发出。</summary>
    public bool CloseRequested { get; private set; }

    private readonly string[] _codes;
    private readonly string[] _numbers;
    private readonly float[] _lift;
    private readonly float[] _velocity;
    private string _labels = "";
    private string[] _names = [];
    private int _picked = -1;
    private int _last;
    private bool _front;
    private float _time, _turn, _focus;
    private Vector3 _anchor;
    private float _drift;
    private Vector2 _origin;
    private Vector2 _margin;
    private float _scale;
    private ImDrawListPtr _draw;

    /// <summary>每个代号对应一张卡片。</summary>
    public ArchiveDeck(string[] codes, Func<ReadOnlySpan<Vector4>, nint> render)
    {
        _render = render;
        _codes = codes;
        _lift = new float[codes.Length];
        _velocity = new float[codes.Length];
        _numbers = new string[codes.Length];
        for (var i = 0; i < codes.Length; i++)
            _numbers[i] = $"A-{i + 1:000}";
        Reset();
    }

    /// <summary>关闭时清理动画，不保留上次的选择。</summary>
    public void Reset()
    {
        CloseRequested = _drag = false;
        _closeHover = 0;
        Array.Clear(_lift);
        Array.Clear(_velocity);
        _picked = -1;
        _last = _codes.Length / 2;
        _front = false;
        _time = _turn = _focus = _drift = 0;
    }

    private float Lane(int index) => (index - (_codes.Length - 1) * 0.5f) * Gap;

    /// <summary>绘制档案并响应鼠标，点击背板或正面均可收回。</summary>
    public void Draw(string hint, string back, string labels)
    {
        if (_labels != labels)
        {
            _labels = labels;
            _names = labels.Split('|');
        }
        var size = ImGui.GetContentRegionAvail();
        if (size.X <= 1 || size.Y <= 1 || _codes.Length == 0)
            return;
        var pos = ImGui.GetCursorScreenPos();
        _scale = MathF.Min(size.X / 940, size.Y / 540);
        _origin = pos + size * 0.5f - new Vector2(470, 270) * _scale;
        _margin = (_origin - pos) / _scale;
        _draw = ImGui.GetWindowDrawList();
        var previousFlags = _draw.Flags;
        try
        {
            _draw.Flags |= ImDrawListFlags.AntiAliasedLines | ImDrawListFlags.AntiAliasedFill;
            DrawScene(pos, size, hint, back);
        }
        finally
        {
            _draw.Flags = previousFlags;
        }
    }

    /// <summary>档案架与抽取镜头的共享状态。原生窗口直接传入舞台坐标与输入。</summary>
    public bool Advance(Span<Vector4> scene, Vector2 mouse, bool hovered, bool clicked, bool close, bool escape, float delta)
    {
        _closeHover = UiAnim.GlideStep(_closeHover, close ? 1 : 0, delta, 0.12f);
        var rackView = new ArchiveCamera(new(_drift, 0, 0), 1.02f, 0.39f, 1);
        var slot = (rackView.PickDepth(mouse) - Depth.Z / 2) / Gap + (_codes.Length - 1) * 0.5f;
        var over = _time >= 1.12f && hovered && mouse.Y is >= 60 and <= 480
            && slot >= -0.5f && slot < _codes.Length - 0.5f;
        int index = over ? (int)(slot + 0.5f) : -1;
        var hand = close || over || (_front && hovered && mouse.Y >= 56);
        if (_picked < 0 && over)
        {
            _last = index;
            if (clicked)
            {
                _picked = index;
                _front = true;
                _anchor = Top(index);
            }
        }
        else if (_front && (clicked || escape))
            _front = false;

        var dt = Math.Clamp(delta, 0, 0.05f);
        _time += dt;
        _turn = UiAnim.Step(_turn, _front ? 1 : 0, dt, _front ? 1.24f : 0.82f);
        if (!_front && _turn <= 0)
            _picked = -1;

        _focus = UiAnim.GlideStep(_focus, over && _picked < 0 ? 1 : 0, dt, 0.16f);
        _drift = UiAnim.FollowStep(_drift, over ? (mouse.X - 470) * 0.04f : 0, dt, 0.15f);
        for (var i = 0; i < _codes.Length; i++)
        {
            var d = i - slot;
            var wave = over && _picked < 0 ? MathF.Exp(-d * d * 0.54f) : 0;
            UiAnim.SpringStep(ref _lift[i], ref _velocity[i], wave, dt, 160, 0.82f);
        }


        var rise = Range(_turn, 0, 0.46f);
        var turn = Range(_turn, 0.49f, 1);
        var clear = Range(_turn, 0.70f, 0.99f);
        var z = _picked >= 0 ? Lane(_picked) : 0;
        // 摄像机先跟随抽出的片盒升高，再绕到正面；背景用同一个视图矩阵。
        var target = Vector3.Lerp(new(_drift, 0, 0), new(44, 166, z + 130), rise);
        target = Vector3.Lerp(target, new(15, 139, z + 16), turn);
        float yaw = 1.02f - 0.135f * rise - 0.885f * turn;
        float pitch = 0.39f - 0.105f * rise - 0.136f * turn;
        float zoom = 1 + 0.055f * rise + 0.025f * turn;
        var intro = 1 - Range(_time, .36f, 1.25f);
        yaw += .36f * intro;
        pitch += .16f * intro;
        zoom += .16f * intro;
        target.X -= 138 * intro;
        _camera = new(target, yaw, pitch, zoom);
        var pulled = Vector3.Lerp(_anchor, new Vector3(-213, 325, z), rise);
        pulled.Y += 24 * MathF.Sin(MathF.PI * rise) - 45 * turn;

        scene.Clear();
        scene[0] = new(target, yaw);
        scene[1] = new(pitch, zoom, rise, turn);
        scene[2] = new(_focus, _last, _picked, _time);
        scene[3] = new(pulled, clear);
        for (var i = 0; i < _codes.Length; i++)
            scene[4 + i].X = Top(i).Y;
        scene[27] = new(_closeHover, Range(_time,.33f,1.1f), 0, 0);
        return hand;
    }

    /// <summary>贴纸在投影后的两个对角点。</summary>
    public (Vector2 Start, Vector2 End) StickerBounds(Vector3 pulled)
    {
        var p = (_picked >= 0 ? pulled : Top(_last)) + Depth + new Vector3(46, -27, 0);
        return (P(p), P(p + new Vector3(88, -37, 0)));
    }

    private void DrawScene(Vector2 pos, Vector2 size, string hint, string back)
    {
        var clicked = ImGui.InvisibleButton("##archive-stage", size);
        var mouse = (ImGui.GetMousePos() - _origin) / _scale;
        var close = ImGui.IsItemHovered() && Vector2.DistanceSquared(mouse, new(906, 31)) < 21 * 21;
        if (ImGui.IsItemActivated())
            _drag = !close && mouse.Y < 56;
        if (_drag && ImGui.IsItemActive())
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        if (close && clicked)
            CloseRequested = true;
        clicked &= !close && !_drag;
        Span<Vector4> scene = stackalloc Vector4[32];
        if (Advance(scene, mouse, ImGui.IsItemHovered(), clicked, close, ImGui.IsWindowFocused() && ImGui.IsKeyPressed(ImGuiKey.Escape), ImGui.GetIO().DeltaTime))
            UiMouse.Hand();
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Button, "##archive-stage", isChecked: _front);
        _draw.AddRectFilled(pos, pos + size, Ink(Paper));
        var rise = scene[1].Z;
        var turn = scene[1].W;
        var clear = scene[3].W;
        var pulled = new Vector3(scene[3].X, scene[3].Y, scene[3].Z);
        var texture = _render(scene);
        if (texture != 0)
        {
            _draw.AddImage(new ImTextureID(texture), At(Vector2.Zero), At(new(940, 540)));
            if (_picked >= 0)
                Sticker(pulled + Depth, 1, true);
            else if (_focus > 0.15f)
                Sticker(Top(_last) + Depth, _focus, true);
            Hud(hint, back, rise, turn, true);
            Entry();
            return;
        }

        // 设备不支持计算着色器时保留可操作的几何回退。
        Stroke(898, 23, 914, 39, Ink(0x222222), 1.5f);
        Stroke(914, 23, 898, 39, Ink(0x222222), 1.5f);
        for (int row = 2; row >= -2; row--)
        {
            for (var i = -7; i < _codes.Length + 8; i++)
            {
                if (row == 0 && i == _picked)
                    continue;
                var p = Top(i);
                if (row != 0)
                {
                    p.X += row * 448;
                    p.Y = (row < 0 ? -60 : -25) * (1 - turn);
                }
                p.Y -= (p.Y + 4 + MathF.Abs(i - _last) * 13) * turn;
                var alpha = row == 0 ? 1 : 1 - turn;
                if (turn > 0 && i < _last)
                    alpha *= 1 - turn;
                if (alpha < 0.01f)
                    continue;
                var start = P(p);
                var end = P(p + Width);
                if (end.X < -80 || start.X > 985 || end.Y > 550 || start.Y < -370)
                    continue;
                Slab(p, row, i, alpha, rise, turn);
            }
        }
        Fog(rise, turn);
        // 将窗口非标准比例的留边与雾层合并，避免在画布边缘露出几何体。
        if (_margin.Y > 0)
        {
            _draw.AddRectFilled(pos, At(new(940, 0.5f)), Ink(Paper));
            _draw.AddRectFilled(At(new(0, 539.5f)), pos + size, Ink(Paper));
        }
        if (_margin.X > 0)
        {
            _draw.AddRectFilled(pos, At(new(0, 540)), Ink(Paper));
            _draw.AddRectFilled(At(new(940, 0)), pos + size, Ink(Paper));
        }
        if (_picked >= 0)
        {
            Cover(pulled, clear, rise, turn);
        }
        Hud(hint, back, rise, turn);
        Entry();
    }

    private Vector2 P(Vector3 world) => _camera.Project(world);
    private static float Range(float t, float a, float b) => Smooth(Math.Clamp((t - a) / (b - a), 0, 1));
    private Vector3 Top(int i)
    {
        var lift = (uint)i < _lift.Length ? _lift[i] : 0;
        return new(-213, 8 * MathF.Sin(i * 0.41f + _time * 1.2f) + lift * 103, Lane(i));
    }

    private void Surface(Vector3 p, Vector3 u, Vector3 v, uint a, uint b, uint c, uint d) =>
        Shade(P(p), P(p + u), P(p + u + v), P(p + v), a, b, c, d);

    private void Panel(Vector3 p, Vector3 u, Vector3 v, uint color) => Surface(p, u, v, color, color, color, color);

    private void Slab(Vector3 p, int row, int i, float alpha, float rise, float turn)
    {
        var a = p + Depth;
        var b = a + Width;
        var heat = i == _last && row is 0 or -1 ? MathF.Max(_focus, rise) * (1 - turn) : 0;
        var pale = Ink(0xfffaf3, 0.71f * alpha);
        var shell = Ink(0xeee0d2, 0.68f * alpha);
        var dark = Ink(0x967453, 0.60f * alpha);
        var warm = Ink(0xb59777, 0.78f * alpha);
        var transparent = Ink(0xfff9ed, 0);
        float shine = _camera.Shine(Vector3.Normalize(Vector3.UnitY - Vector3.UnitX));
        Surface(a, Width, Down, shell, warm, dark, warm);
        var edge = Down * 0.18f;
        Surface(a, Width, edge, shell, shell, Ink(0x71471e, alpha * 0.46f), Ink(0x845933, alpha * 0.54f));
        Surface(a + edge, Width, Down * 0.46f, Ink(0x845933, alpha * 0.5f), Ink(0x71471e, alpha * 0.28f), transparent, transparent);
        Surface(p, Depth * 0.56f, Down, pale, shell, pale, warm);
        Surface(p + Depth * 0.56f, Depth * 0.44f, Down, shell, warm, pale, pale);
        Surface(p, Width, Depth, shell, shell, warm, shell);
        Surface(p, Width, Depth * 0.23f, pale, shell, transparent, transparent);
        Line(P(p), P(p + Width), Ink(0xfffbf3, alpha * (0.28f + shine * 0.55f)), 1.2f);
        if (heat > 0)
        {
            var middle = p + Depth * 0.55f;
            for (int k = 1; k <= 5; k++)
            {
                var glow = Ink(0xffbf65, heat * 0.16f);
                Line(P(middle), P(middle + Width), glow, 9 * k);
                Line(P(middle), P(middle + Down), glow, 8 * k);
            }
            Line(P(middle), P(middle + Width), Ink(0xffefbe, heat), 6);
        }
        var tab = a + Width * 0.047f;
        Panel(tab, Width * 0.055f, -Depth * 0.58f, pale);
        Surface(tab, Width * 0.055f, Down * 0.056f, pale, shell, dark, shell);
        Screw(P(b + Down * 0.043f - Width * 0.022f), 4, alpha);
        if (heat > 0 && row == 0)
        {
            Panel(a, Width, Down, Ink(0xfffaf6, 0.56f * heat));
            Sticker(a, heat);
        }
    }

    // 相邻截面共用投影顶点与颜色。首尾的透明过渡带按屏幕像素计算，避免硬切圆边。
    private void Reel(Vector3 center, float radius, float clear, bool small)
    {
        var feather = 1.35f / MathF.Max(0.5f, _scale);
        var inner = radius * (small ? 0.39f : 0.53f);
        var blur = 16 * (1 - clear) + feather;
        var smoke = Ink(0x735a51, (1 - clear) * 0.30f);
        if (clear < 1)
        {
            ReadOnlySpan<RingPoint> diffuse = [
                new(MathF.Max(0, inner - blur), 0, Ink(0x735a51, 0)),
                new(inner + 3, 0, smoke),
                new(radius - 10, 0, smoke),
                new(radius + blur, 0, Ink(0x735a51, 0))];
            Lathe(center, diffuse, 72, 0);
        }
        if (clear <= 0.001f)
            return;

        uint Tint(uint rgb, float alpha = 1) => Ink(rgb, alpha * clear);
        // 烟灰树脂的厚边比中段更吸光，内外各保留一条柔和的模具分型线。
        float r = radius;
        var amber = Tint(0xaf632c, 0.93f);
        var frost = Tint(0xded6cd, 0.49f);
        if (small)
        {
            ReadOnlySpan<RingPoint> spindle = [
                new(inner - feather, 2, Tint(0x9e5d2e, 0)),
                new(inner, 3, Tint(0x97522a)),
                new(r * 0.45f, 4, Tint(0xbc743a)),
                new(r * 0.535f, 4, amber),
                new(r * 0.565f, 5, Tint(0xe8d8c8, 0.91f)),
                new(r * 0.59f, 5, Tint(0x8c7770)),
                new(r * 0.69f, 5, Tint(0x745850, 0.76f)),
                new(r * 0.74f, 5, Tint(0x927469, 0.80f)),
                new(r * 0.81f, 6, Tint(0xb8afa9, 0.65f)),
                new(r * 0.89f, 6, Tint(0xdad1ca, 0.75f)),
                new(r * 0.93f, 5, Tint(0x948983, 0.48f)),
                new(r * 0.96f, 4, frost),
                new(r, 3, Tint(0x938981, 0.48f)),
                new(r + feather, 2, Tint(0x938981, 0))];
            Lathe(center, spindle, 112, clear);
            Arc(center, r * 0.31f, 0, MathF.Tau, 1.1f, Tint(0x908079, 0.53f));
            Arc(center, r * 0.83f, 0.38f, 2.24f, 1.2f, Tint(0xfffaf2, 0.29f));
            return;
        }

        ReadOnlySpan<RingPoint> shell = [
            new(inner - feather, 2, Tint(0x6e6460, 0)),
            new(inner, 3, Tint(0x736764, 0.94f)),
            new(r * 0.558f, 4, Tint(0x574f50, 0.92f)),
            new(r * 0.60f, 5, Tint(0x908884, 0.86f)),
            new(r * 0.625f, 5, Tint(0xf5ebe1, 0.85f)),
            new(r * 0.645f, 6, Tint(0xa39a94, 0.71f)),
            new(r * 0.68f, 7, Tint(0xe5ded6, 0.62f)),
            new(r * 0.695f, 7, Tint(0x988b83, 0.44f)),
            new(r * 0.74f, 7, Tint(0xb1a9a4, 0.62f)),
            new(r * 0.82f, 7, Tint(0xc2b9b4, 0.54f)),
            new(r * 0.89f, 7, Tint(0xb9b3af, 0.60f)),
            new(r * 0.93f, 6, Tint(0xaaa39f, 0.69f)),
            new(r * 0.953f, 5, Tint(0x817978, 0.74f)),
            new(r * 0.975f, 4, Tint(0xada39e, 0.62f)),
            new(r, 2, Tint(0x6f6661, 0.63f)),
            new(r + feather, 2, Tint(0x6f6661, 0))];
        Lathe(center, shell, 144, clear);

        // 琥珀色嵌件位于雾面壳内，刻线随盘芯缓慢移动。
        var angle = _time * 0.08f;
        Arc(center, r * 0.977f, 4.13f, 2.18f, 4.0f, amber);
        Arc(center, r * 0.577f, 1.98f, 1.84f, 3.45f, amber);
        Arc(center, r * 0.81f, 3.90f, 1.74f, 8, Tint(0xfff7ea, 0.065f));
        for (int i = 0; i < 3; i++)
        {
            var dir = Radial(angle + 1.44f + i * MathF.Tau / 3);
            var offset = new Vector3(-dir.Y, dir.X, 0);
            var root = center + Vector3.UnitZ * 7 + dir * (r * 0.69f);
            var end = root + dir * (r * 0.24f);
            Line(P(root), P(end), Tint(0x63544c, 0.26f), 1.1f);
            Line(P(root + offset * 2), P(end + offset * 2), Tint(0xfffaf2, 0.34f), 1.8f);
            Line(P(root), P(root + offset * 7), Tint(0x695b54, 0.24f), 1);
        }
    }

    private readonly record struct RingPoint(float Radius, float Z, uint Color);
    private static Vector3 Radial(float a) => new(MathF.Cos(a), MathF.Sin(a), 0);

    // 旋转体表面逐顶点着色，亮度由曲面法线和相机方向决定。
    private void Lathe(Vector3 center, ReadOnlySpan<RingPoint> profile, int count, float clear)
    {
        Span<Vector2> last = stackalloc Vector2[profile.Length];
        Span<uint> colors = stackalloc uint[profile.Length];
        for (int j = 0; j <= count; j++)
        {
            var dir = Radial(j == count ? 0 : j * MathF.Tau / count);
            Vector2 prev = default, old = default;
            uint prevColor = 0, oldColor = 0;
            for (int k = 0; k < profile.Length; k++)
            {
                var node = profile[k];
                var point = P(center + dir * node.Radius + Vector3.UnitZ * node.Z);
                var color = node.Color;
                if (clear > 0 && k > 0 && k < profile.Length - 1)
                {
                    var before = profile[k - 1];
                    var after = profile[k + 1];
                    var normal = Vector3.Normalize(dir * (before.Z - after.Z) + Vector3.UnitZ * (after.Radius - before.Radius));
                    // 大面积漫射代替周期性镜面亮斑，光线穿过厚边后衰减。
                    var diffuse = 0.033f * dir.X - 0.050f * dir.Y + 0.049f * dir.X * dir.Y;
                    var light = 0.056f * _camera.Shine(normal) + diffuse;
                    color = Light(color, light);
                }
                if (j != 0 && k != 0)
                    Shade(old, last[k], point, prev, oldColor, colors[k], color, prevColor);
                old = last[k];
                oldColor = colors[k];
                last[k] = prev = point;
                colors[k] = prevColor = color;
            }
        }
    }

    private static uint Light(uint color, float amount)
    {
        uint Channel(int shift)
        {
            var c = (color >> shift) & 255;
            return (uint)(amount > 0 ? c + (255 - c) * amount : c * (1 + amount));
        }
        return (color & 0xff000000) | Channel(0) | (Channel(8) << 8) | (Channel(16) << 16);
    }

    private void Arc(Vector3 center, float radius, float start, float sweep, float width, uint color)
    {
        var pos = center + Vector3.UnitZ * 8;
        int segments = Math.Clamp((int)(radius * sweep * 0.30f), 12, 96);
        for (int i = 0; i <= segments; i++)
            _draw.PathLineTo(At(P(pos + Radial(start + sweep * i / segments) * radius)));
        _draw.PathStroke(color, ImDrawFlags.None, width * _scale);
    }

    private void Cover(Vector3 p, float clear, float rise, float turn)
    {
        var a = p + Depth;
        var right = a + Width;
        var bottom = a + Down;
        var pearl = Ink(0xfffbf7, 0.95f);
        var rim = Ink(0xa18d7e, 0.34f);
        var milk = Ink(0xe8ded4, 0.96f);
        // 软接触阴影把外壳与下一张档案分开。
        for (int j = 1; j <= 9; j++)
        {
            var offset = Vector3.UnitY * (-j * 1.45f) - Vector3.UnitZ * 4;
            var shadow = Ink(0x80634a, 0.019f * clear);
            Surface(bottom + offset, Width, Down * 0.06f, shadow, shadow, Ink(0x80634a, 0), Ink(0x80634a, 0));
        }
        var brass = Ink(0xc3a689, 0.86f);
        Surface(p, Width, Down, milk, milk, milk, Ink(0xf0e8e0));
        Surface(p, Depth, Down, pearl, milk, rim, pearl);
        Surface(p, Width, Depth, pearl, pearl, rim, milk);
        var hub = p + Width * 0.413f + Down * 0.51f;
        var spool = p + Width * 0.724f + Down * 0.33f;
        // 密封槽、晶片触点与内层的传动带。
        var groove = Ink(0x9b867a, clear * 0.33f);
        var softWhite = Ink(0xfffefa, clear * 0.85f);
        var inner = p + new Vector3(97, -51, 1);
        var size = new Vector3(268, -174, 0);
        Line(P(inner), P(inner + Vector3.UnitX * size.X), groove, 1);
        Line(P(inner), P(inner + Vector3.UnitY * size.Y), groove, 1);
        Line(P(inner + size), P(inner + Vector3.UnitX * size.X), groove, 1);
        Line(P(inner + size), P(inner + Vector3.UnitY * size.Y), groove, 1);
        for (int j = 0; j < 5; j++)
        {
            var x = a + new Vector3(57 + j * 7, -233, 0);
            Panel(x, Vector3.UnitX * 4, -Vector3.UnitY * 10, Ink(0xb39069, clear * 0.8f));
            Line(P(x), P(x - Vector3.UnitY * 9), softWhite, 1);
        }
        var belt = Ink(0x968175, clear * 0.31f);
        // 半透传动带从大盘下沿卷向小盘内侧，透过树脂能看到前后层的交叠。
        var tail = hub + new Vector3(2, -77, 0);
        var tip = spool + new Vector3(-40, 9, 0);
        var guide = hub + new Vector3(140, -65, 0);
        var bend = hub + new Vector3(96, -38, 0);
        var film = Ink(0x907d72, 0.102f * clear);
        var edge = Ink(0x8d7a70, 0.20f * clear);
        var previous = P(tail);
        var inside = previous;
        for (var j = 1; j <= 40; j++)
        {
            float t = j / 40f;
            var chord = tail * ((1 - t) * (1 - t)) + tip * (t * t);
            var outer = P(chord + guide * (2 * t * (1 - t)));
            var insideEdge = P(chord + bend * (2 * t * (1 - t)));
            Shade(previous, outer, insideEdge, inside, film, film, film, film);
            Line(previous, outer, edge, 1);
            Line(inside, insideEdge, edge, 0.8f);
            previous = outer;
            inside = insideEdge;
        }
        Line(P(hub + new Vector3(-14, 76, 0)), P(spool + new Vector3(-7, 47, 0)), belt, 1);
        Line(P(hub + new Vector3(40, -66, 0)), P(spool + new Vector3(23, -41, 0)), belt, 1);
        Reel(hub, 79, clear, false);
        Reel(spool, 49, clear, true);
        // 在盘芯前方盖雾面板，斜看时遮蔽内部细节，正视时逐渐显出轮毂。
        var fog = Ink(0xfbf8f6, 0.68f - clear * 0.57f);
        var tint = Ink(0xe4dbd3, 0.48f - clear * 0.37f);
        Surface(a, Width, Down, fog, tint, fog, tint);
        var gleam = Width * (0.05f + turn * 0.72f);
        var zero = Ink(0xffffff, 0);
        var glint = Ink(0xffffff, 0.36f - clear * 0.26f);
        Surface(a, Width, Down * 0.18f, Ink(0xffffff, clear * 0.37f), zero, zero, zero);
        Surface(a, Width * 0.065f, Down, softWhite, zero, zero, Ink(0xfffdf9, clear * 0.44f));
        Surface(right - Width * 0.035f, Width * 0.035f, Down, zero, softWhite, softWhite, zero);
        Surface(a + gleam, Width * 0.12f, Down, zero, glint, glint, zero);
        Surface(a + gleam + Width * 0.12f, Width * 0.10f, Down, glint, zero, zero, glint);
        Line(P(p), P(p + Width), pearl, 2);
        Line(P(a), P(right), rim, 1.5f);
        Line(P(bottom), P(bottom + Width), rim, 1.6f);
        Line(P(a), P(bottom), pearl, 2.2f);
        Line(P(right), P(right + Down), pearl, 2);
        ReadOnlySpan<Vector2> trace = [new(10, 71), new(20, 60), new(20, 32), new(35, 17),
            new(147, 17), new(157, 21), new(245, 21), new(252, 26), new(316, 26), new(325, 18),
            new(392, 18), new(407, 32), new(407, 228), new(376, 262), new(45, 262),
            new(37, 255), new(37, 80)];
        for (int k = 1; k < trace.Length; k++)
        {
            var m = a + new Vector3(trace[k - 1].X, -trace[k - 1].Y, 0);
            var n = a + new Vector3(trace[k].X, -trace[k].Y, 0);
            Line(P(m), P(n), Ink(0x978071, clear * 0.57f), 1.1f);
            Line(P(m - Vector3.UnitY * 2), P(n - Vector3.UnitY * 2), Ink(0xffffff, clear * 0.84f), 1);
        }
        for (var k = 0; k < 12; k++)
        {
            var m = bottom + new Vector3(290 + 6 * k, 25, 0);
            Line(P(m), P(m + new Vector3(7, 11, 0)), rim, 1.5f);
        }
        var seal = a + new Vector3(365, -237, 0);
        Arc(seal, 13, -0.8f, 5.4f, 1.3f, groove);
        Arc(seal, 10, -0.6f, 5.2f, 1.2f, softWhite);
        Screw(P(seal), 4, clear);
        Screw(P(right + new Vector3(-10, -12, 0)), 7, 1);
        Screw(P(bottom + new Vector3(11, 11, 0)), 7, 1);
        Panel(a + Width * 0.04f, Width * 0.054f, Down * 0.06f, brass);
        Sticker(a, 1);
        var scan = rise * (1 - Range(turn, 0, 0.6f));
        if (scan > 0.001f)
        {
            var offset = new Vector3(28, -39, 0);
            var ink = Ink(0x292522, scan);
            var x = bottom + new Vector3(28, 39, 0);
            var y = right - new Vector3(28, 39, 0);
            Line(P(Vector3.Lerp(x, y, 0.06f)), P(Vector3.Lerp(x, y, 0.94f)), ink, 1.2f);
            ReadOnlySpan<Vector3> markers = [x, y, a + offset, bottom + Width - offset];
            foreach (var marker in markers)
                Panel(marker - new Vector3(3, -3, 0), Vector3.UnitX * 6, -Vector3.UnitY * 6, ink);
        }
    }

    private void Screw(Vector2 p, float r, float alpha)
    {
        Dot(p.X, p.Y, r * 1.28f, Ink(0xb29880, alpha * 0.61f));
        Dot(p.X + 0.7f, p.Y + 0.7f, r, Ink(0xfff8f1, alpha));
        Dot(p.X, p.Y, r * 0.52f, Ink(0x736978, alpha * 0.79f));
        Dot(p.X - 0.4f, p.Y - 0.6f, r * 0.23f, Ink(0xffffff, alpha));
    }

    private void Sticker(Vector3 corner, float alpha, bool labelsOnly = false)
    {
        var p = corner + new Vector3(46, -27, 0);
        var ink = Ink(0x211f1b, alpha);
        if (!labelsOnly)
        {
            Panel(p, Vector3.UnitX * 88, -Vector3.UnitY * 37, Ink(0xfffcf9, 0.89f * alpha));
            Panel(p - Vector3.UnitY * 15, Vector3.UnitX * 88, -Vector3.UnitY, Ink(0x9c8875, alpha * 0.55f));
        }
        Label(p + new Vector3(3, -1, 0), "AE   LAB   /   INFO", 11, ink);
        Label(p + new Vector3(3, -16, 0), _numbers[_last], 16, ink);
        Label(p + new Vector3(53, -18, 0), _codes[_last], 13, ink);
    }

    // 将标签字形顶点放到档案正面，随同一台相机投影。
    private unsafe void Label(Vector3 corner, string text, float size, uint color)
    {
        var first = _draw.VtxBuffer.Size;
        _draw.AddText(ImGui.GetFont(), size, _origin + new Vector2(150, 150), color, text);
        var vertices = _draw.VtxBuffer.Data;
        var start = UiFont.Snap(_origin + new Vector2(150, 150));
        for (int i = first; i < _draw.VtxBuffer.Size; i++)
        {
            var offset = vertices[i].Pos - start;
            vertices[i].Pos = At(P(corner + new Vector3(offset.X, -offset.Y, 0)));
        }
    }

    private void Wash(float x, float y, float right, float bottom, uint a, uint b, uint c, uint d) =>
        _draw.AddRectFilledMultiColor(At(new(x, y)), At(new(right, bottom)), a, b, c, d);

    private void Fog(float rise, float turn)
    {
        var fog = Ink(Paper);
        var clear = Ink(Paper, 0);
        float horizon = 51 + rise * 148 + turn * 182;
        Wash(0, 0, 940, horizon, fog, fog, fog, fog);
        Wash(0, horizon, 940, horizon + 202, fog, fog, clear, clear);
        float lower = 395 + 141 * turn;
        Wash(0, lower, 940, lower + 90, clear, clear, fog, fog);
        if (lower + 90 < 540)
            Wash(0, lower + 90, 940, 540, fog, fog, fog, fog);
        Wash(0, 0, 270, 540, Ink(Paper, 0.88f), clear, clear, Ink(Paper, 0.57f));
        Wash(685, 0, 940, 540, clear, Ink(Paper, 0.76f), Ink(Paper, 0.68f), clear);
        Wash(0, 0, 940, 540, Ink(Paper, 0.29f), Ink(Paper, 0.29f), clear, clear);
    }

    private void Entry()
    {
        if (_time >= 1.12f) return;
        var t = Range(_time, .06f, .46f);
        var sweep = Range(_time, .33f, 1.12f);
        var edge = -160 + sweep * 1280;
        var white = Ink(0xfffdfb, 1 - sweep);
        var veil = Ink(Paper, 1 - Range(_time, .82f, 1.12f));
        Wash(0, 0, 940, 540, white, white, white, white);
        Wash(edge, 0, 940, 540, veil, veil, veil, veil);
        Wash(edge - 160, 0, edge, 540, Ink(Paper,0), veil, veil, Ink(Paper,0));
        var ink = Ink(0x161514, 1-t);
        var k = 1-.55f*t;
        Text(470-82*k,270-45*k,"AE ASSIST",35*k,ink);
        Wash(470-86*k,270-3*k,470+86*k,270+27*k,ink,ink,ink,ink);
        Text(470-76*k,270+2*k,"ARCHIVE   /   OS",20*k,Ink(Paper,1-t));
        Dot(470,270+43*k,4*k,Ink(0xff7900,1-t));
        if (_time < .75f)
        {
            Text(29,45,"AE  LAB",32,Ink(0x161514));
            Text(30,78,"COMBAT  INFORMATION",12,Ink(0x161514));
            Text(29,92,"ARCHIVE   OS",19,Ink(0x161514));
        }
        Stroke(898,23,914,39,Ink(0x161514,1-sweep),1.5f);
        Stroke(914,23,898,39,Ink(0x161514,1-sweep),1.5f);
    }

    private void Hud(string hint, string back, float rise, float turn, bool gpu = false)
    {
        var ink = Ink(0x161514);
        Text(29, 45, "AE  LAB", 32, ink);
        Text(30, 78, "COMBAT  INFORMATION", 12, ink);
        Text(29, 92, "ARCHIVE   OS", 19, ink);
        var tag = Ink(0x1c1714, 1 - rise);
        if (rise < 1)
        {
            for (int j = 0; !gpu && j < 6; j++)
            {
                var x = 39 + 180 * j;
                if (j == 2 && _last is >= 9 and <= 13)
                    continue;
                Wash(x, 234, x + 5, 239, tag, tag, tag, tag);
                Wash(x, 280, x + 5, 285, tag, tag, tag, tag);
            }
            if (!gpu) Stroke(470, 297, 940, 297, tag, 1);
            Text(482, 250, "FILE    /", 17, tag);
            Text(548, 249, _numbers[_last], 18, tag);
            Text(617, 249, _codes[_last], 18, tag);
        }
        var detail = Ink(0x201e1b, rise * (1 - turn));
        Text(611, 245, _codes[_last], 18, detail);
        Text(663, 245, Name(_last), 18, detail);
        Text(31, 484, _front ? back : hint, 15, Ink(0x403b34, 0.84f));
        Text(777, 483, "AEASSIST    /    04", 14, ink);
        if (!gpu) Stroke(901, 491, 916, 491, ink, 3);
        if (turn > 0)
        {
            var info = Ink(0x251f1a, turn);
            var fine = Ink(0x6b5f55, turn);
            var accent = Ink(0xb57232, turn);
            var left = 725 + 12 * (1 - turn);
            Text(left, 215, "JOB   /   ", 14, fine);
            Text(left + 55, 215, _numbers[_last], 14, fine);
            Text(left, 235, _codes[_last], 29, info);
            Text(left, 271, Name(_last), 19, info);
            if (gpu)
                return;
            Stroke(698, 301, 908, 301, fine, 1);
            Dot(698, 301, 2.5f, accent);
            for (int i = 0; i < _codes.Length; i++)
            {
                var x = left + 8 * i;
                var active = i == _last;
                Stroke(x, 309, x, active ? 324 : 315, active ? accent : fine, active ? 3 : 1);
            }
        }
    }

    // 保留四色矩形的索引和 UV，仅投影本次新增的四个顶点。
    private unsafe void Shade(Vector2 a, Vector2 b, Vector2 c, Vector2 d, uint ca, uint cb, uint cc, uint cd)
    {
        int first = _draw.VtxBuffer.Size;
        _draw.AddRectFilledMultiColor(Vector2.Zero, Vector2.One, ca, cb, cc, cd);
        if (_draw.VtxBuffer.Size != first + 4)
            return;
        var verts = _draw.VtxBuffer.Data + first;
        verts[0].Pos = At(a);
        verts[1].Pos = At(b);
        verts[2].Pos = At(c);
        verts[3].Pos = At(d);
    }

    private string Name(int i) => i < _names.Length ? _names[i] : _codes[i];
    private static float Smooth(float t) => t * t * (3 - 2 * t);
    private static uint Ink(uint rgb, float alpha = 1) =>
        (rgb >> 16) | (rgb & 0xff00) | ((rgb & 255) << 16) | ((uint)(255 * Math.Clamp(alpha, 0, 1)) << 24);

    private Vector2 At(Vector2 p) => _origin + p * _scale;
    private void Text(float x, float y, string value, float size, uint color) =>
        _draw.AddText(ImGui.GetFont(), size * _scale, At(new(x, y)), color, value);
    private void Dot(float x, float y, float radius, uint color) =>
        _draw.AddCircleFilled(At(new(x, y)), radius * _scale, color, 24);
    private void Stroke(float x, float y, float x2, float y2, uint color, float width) =>
        Line(new(x, y), new(x2, y2), color, width);
    private void Line(Vector2 a, Vector2 b, uint color, float width) =>
        _draw.AddLine(At(a), At(b), color, width * _scale);

}
