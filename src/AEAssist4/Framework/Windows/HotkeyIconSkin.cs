using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.Framework.Windows;

// 浮层与面板共用的一颗"格子"：图标（或文字）+ 底部角标 + 边框。
//
// 抽出来的理由是**同一格东西要在三处画**（浮层热键窗格、浮层开关窗格、面板热键页），而这三处画的必须
// 是同一种格子：各写一遍，"浮层上是图标、面板上还是文字"这种不一致没有任何测试能抓（画出来的样子
// 没有自动断言）。现在图标本体、三张边框图、底部角标只有这一份。
//
// **两种格子，同一个入口**：有图标就画图标（图标本身就是标签）；没有图标就把标签文字画在角标之上。
// 两种的高度都算得出来（`CellSize`），所以网格量出来的格子与画下去的那一颗不会差一像素。
//
// 角标（`badge`）是这一格唯一的"字"：热键写缩写键位（`C+B`），开关写状态（`开`/`关`）。
// 说明性文字一律不进格子——它进 tooltip（`ShowTooltip`），那才是能放一句话的地方。
//
// 边框图与充能图取不到不影响功能：没有边框的图标仍然能按，皮肤不该是派发的前提。
internal sealed class HotkeyIconSkin
{
    // 三张边框图与旧框架 `SpellHelper.DrawSpellInfo` 是同一套贴图（`Resources/Spells/Icon/`）。
    private const string FrameFile = "iconframe.png";
    private const string DisabledFrameFile = "icona_frame_disabled.png";
    private const string ActiveFrameFile = "activeaction.png";

    // "这一格现在不生效"的灰：关着的开关与被禁用的热键共用一份——
    // 两处的语义是同一句"按下去不会改变任何东西"，画成两种灰只会让用户去猜差别。
    private static readonly Vector4 InactiveFace = new(0.22f, 0.22f, 0.22f, 1f);
    private static readonly Vector4 InactiveHovered = new(0.26f, 0.26f, 0.26f, 1f);
    private static readonly Vector4 InactivePressed = new(0.30f, 0.30f, 0.30f, 1f);

    private readonly IMemApiIcon _icons;
    // 取不到也只试一次：纹理服务有缓存，但每帧每格都排队去要一遍没有收益。
    private bool _framesResolved;
    private ImTextureID? _frame;
    private ImTextureID? _frameDisabled;
    private ImTextureID? _frameActive;
    private bool _chargesResolved;
    private readonly ImTextureID?[] _charges = new ImTextureID?[4];

    public HotkeyIconSkin(IMemApiIcon icons) => _icons = icons;

    // 图标本体的边长（屏幕像素）。逻辑尺寸仍是 `OverlayLayoutLimits.IconButtonSize`，
    // 这里只把 DPI 乘进来——格子是正方的一整块。
    internal static float TileSide => OverlayLayoutLimits.IconButtonSize * ImGuiHelpers.GlobalScale;

    // 一个格子要多大多高。`label` 非空 = 还要画文字（没有图标的那条路），空 = 只有图标与角标。
    // 宽度取"图标/标签"与"角标"的较大者：长组合键（`C+S+PageDown`）比图标宽，
    // 按图标宽定格子会让角标压到旁边那一格上。
    internal static Vector2 CellSize(string? label, string badge)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var strip = BadgeStrip(badge);
        var badgeWidth = badge.Length == 0 ? 0f : KeyCap.Size(badge).X + 2f * scale;

        if (string.IsNullOrEmpty(label))
            return new Vector2(MathF.Max(TileSide, badgeWidth), TileSide + strip);

        var padding = ImGui.GetStyle().FramePadding;
        var text = ImGui.CalcTextSize(label);
        return new Vector2(
            MathF.Max(text.X + padding.X * 2f, badgeWidth),
            text.Y + padding.Y * 2f + strip);
    }

    // 图标本体的屏幕矩形。浮层要靠它在图标内叠冷却秒数与充能层数。
    internal static (Vector2 Min, Vector2 Max) IconRect(Vector2 cellMin, Vector2 cell)
    {
        var min = new Vector2(cellMin.X + (cell.X - TileSide) * 0.5f, cellMin.Y);
        return (min, new Vector2(min.X + TileSide, min.Y + TileSide));
    }

    // 画一个格子并返回是否被点。
    //
    // `enabled` 为假画灰（按下去不派发任何东西，画得和能用的一样就是假信号）；`active` 是刚按过的
    // 高亮；`troubled` 描一圈警示色（键位冲突只提示、不拦人）。
    // `face` 非空时用它当格面颜色（开关"开"时用主色，热键走主题色）。
    internal bool Draw(string id, Vector2 cell, ImTextureID? icon, string? label, string badge, bool enabled,
        bool active, bool troubled, Vector4? face = null, Action<Vector2, Vector2>? decorate = null)
    {
        // 三种格面：有主色（开关"开"）、主题默认（热键）、灰（不生效）。`condition` 传给 `PushColor`：
        // 为假时一条都不压，`Dispose` 自然也不弹——所以"主题默认"这一档不需要另写一条分支。
        var tint = enabled ? face : null;
        var painted = tint is not null || !enabled;
        using var colors = UiColors
            .Push(ImGuiCol.Button, tint ?? InactiveFace, painted)
            .Push(ImGuiCol.ButtonHovered, tint is { } hovered ? hovered * 1.15f : InactiveHovered, painted)
            .Push(ImGuiCol.ButtonActive, tint is { } pressedFace ? pressedFace * 0.9f : InactivePressed, painted);

        var pressed = ImGui.Button($"##{id}", cell);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var scale = ImGuiHelpers.GlobalScale;
        var drawList = ImGui.GetWindowDrawList();
        var strip = BadgeStrip(badge);

        if (icon is { } handle)
        {
            var (iconMin, iconMax) = IconRect(min, cell);
            // ① 图标本体：留出内边距，外圈由边框图补满（旧框架 `size * 0.1f` 起画、`size * 0.8f`）。
            var inset = TileSide * 0.1f;
            drawList.AddImage(handle, iconMin + new Vector2(inset, inset), iconMax - new Vector2(inset, inset),
                Vector2.Zero, Vector2.One, 0xFFFFFFFFu);

            // ② 边框：按下高亮优先于"正常/禁用"——按下去那一刻要立刻有反馈。
            EnsureFrames();
            var frame = active ? _frameActive : enabled ? _frame : _frameDisabled;
            if (frame is { } frameHandle)
                drawList.AddImage(frameHandle, iconMin, iconMax);
        }
        else if (!string.IsNullOrEmpty(label))
        {
            // 没有图标就把标签画在角标之上：文字对不齐不要紧，**丢了标签才是信息损失**。
            var text = ImGui.CalcTextSize(label);
            var region = cell.Y - strip;
            drawList.AddText(new Vector2(min.X + (cell.X - text.X) * 0.5f, min.Y + (region - text.Y) * 0.5f),
                ImGui.GetColorU32(ImGuiCol.Text), label);
        }

        // 图标内的附加信息（浮层的冷却秒数与充能层数）。**不给默认实现**：面板热键页没有世界状态
        // 可读，硬塞一份"永远 0 秒"的冷却进去就是编出来的信息。
        if (icon is not null && decorate is not null)
        {
            var (iconMin, iconMax) = IconRect(min, cell);
            decorate(iconMin, iconMax);
        }

        // ③ 底部角标。压在一条暗底上；长键位由 `KeyCap` 按格宽缩字号，不截断（截断过的键位是错的信息）。
        if (badge.Length > 0)
        {
            var room = cell.X - 2f * scale;
            var cap = KeyCap.Size(badge, room);
            var capMin = new Vector2(min.X + (cell.X - cap.X) * 0.5f, max.Y - cap.Y - scale);
            drawList.AddRectFilled(new Vector2(min.X, capMin.Y - scale), max, 0xC0000000u);
            KeyCap.Paint(capMin, badge, KeyCap.Ink, room);
        }

        if (troubled)
            drawList.AddRect(min, max, ImGui.GetColorU32(UiColors.Warning), ImGui.GetStyle().FrameRounding,
                ImDrawFlags.None, 1.5f * scale);
        else if (ImGui.IsItemHovered() && icon is not null)
            drawList.AddRect(min, max, ImGui.GetColorU32(ImGuiCol.ButtonHovered), ImGui.GetStyle().FrameRounding);

        return pressed;
    }

    // 充能层数的小 pip（多充能技能才有）。取不到返回 null，调用点就不画。
    internal ImTextureID? ChargePip(int charges)
    {
        if (charges < 0 || charges >= _charges.Length)
            return null;
        EnsureCharges();
        return _charges[charges];
    }

    // 角标那一条占的高度。角标为空时是 0——录制中的格子只显示提示语，没有角标。
    private static float BadgeStrip(string badge)
        => badge.Length == 0 ? 0f : KeyCap.Size(badge).Y + ImGuiHelpers.GlobalScale;

    private void EnsureFrames()
    {
        if (_framesResolved)
            return;
        _framesResolved = true;
        _frame = Load(FrameFile);
        _frameDisabled = Load(DisabledFrameFile);
        _frameActive = Load(ActiveFrameFile);
    }

    private void EnsureCharges()
    {
        if (_chargesResolved)
            return;
        _chargesResolved = true;
        for (var index = 0; index < _charges.Length; index++)
            _charges[index] = Load($"Charge{index}.png");
    }

    private ImTextureID? Load(string fileName)
    {
        var path = Path.Combine(App.BaseDirectory, "Resources", "Spells", "Icon", fileName);
        return _icons.TryGetTexture(path, out var texture) && texture is not null ? texture.Handle : null;
    }
}
