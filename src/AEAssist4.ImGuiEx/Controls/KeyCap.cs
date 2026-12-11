using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 键位角标控件：将热键缩写绘制为圆角小牌。
/// <see cref="Draw"/> 参与布局占位，<see cref="Paint"/> 仅绘制角标；超宽时缩小字号而不截断键位文本。
/// </summary>
public static class KeyCap
{
    /// <summary>牌面（深色半透明，压在任意亮度的图标上也读得清）。</summary>
    private static readonly Vector4 Face = new(0.09f, 0.10f, 0.13f, 0.92f);

    /// <summary>牌子的描边。</summary>
    private static readonly Vector4 Edge = new(0.46f, 0.50f, 0.58f, 0.85f);

    /// <summary>牌面文字。</summary>
    public static readonly Vector4 Ink = new(0.96f, 0.97f, 0.99f, 1f);

    /// <summary>字号相对行高的比例（比正文小一号，压在图标上才不抢图标）。</summary>
    private const float FontScale = 0.85f;

    /// <summary>字号最多缩到正文的多少（再小就认不出了，宁可溢出）。</summary>
    private const float MinimumFontScale = 0.55f;

    /// <summary>画一枚键位牌并推进光标。</summary>
    public static void Draw(string text, Vector4? ink = null)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var min = ImGui.GetCursorScreenPos();
        var metrics = Measure(text, maxWidth: 0f);
        PaintCore(min, text, metrics, ink);
        ImGui.Dummy(metrics.Size);
    }

    /// <summary>计算一枚键位牌的屏幕像素尺寸（超出 <paramref name="maxWidth"/> 时缩小字号，不截断）。</summary>
    public static Vector2 Size(string text, float maxWidth = 0) => Measure(text, maxWidth).Size;

    /// <summary>在指定屏幕左上角绘制键位牌（不占布局位）。</summary>
    public static void Paint(Vector2 min, string text, Vector4? ink = null, float maxWidth = 0)
    {
        if (string.IsNullOrEmpty(text))
            return;

        PaintCore(min, text, Measure(text, maxWidth), ink);
    }

    // 单次绘制只调一次 ImGui.CalcTextSize 与 GetTextLineHeight，消除 Size/Paint/FittingFontScale 间的冗余 P/Invoke。
    private static Metrics Measure(string text, float maxWidth)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var padX = 5f * scale;
        var padY = 2f * scale;
        var rawTextWidth = ImGui.CalcTextSize(text).X;
        var fontScale = FittingFontScale(rawTextWidth, maxWidth, padX);
        var textWidth = rawTextWidth * fontScale;
        var fontSize = ImGui.GetTextLineHeight() * fontScale;
        var size = new Vector2(textWidth + padX * 2f, fontSize + padY * 2f);
        return new Metrics(size, padY, fontSize, textWidth);
    }

    private static void PaintCore(Vector2 min, string text, in Metrics metrics, Vector4? ink)
    {
        var font = ImGui.GetFont();
        var drawList = ImGui.GetWindowDrawList();
        var rounding = metrics.Size.Y * 0.28f;

        drawList.AddRectFilled(min, min + metrics.Size, ImGui.GetColorU32(Face), rounding);
        drawList.AddRect(min, min + metrics.Size, ImGui.GetColorU32(Edge), rounding);
        // 字在牌子里居中：`AddText` 收的是字形左上角，所以两边的余量都要减掉。
        drawList.AddText(font, metrics.FontSize,
            new Vector2(min.X + (metrics.Size.X - metrics.TextWidth) * 0.5f, min.Y + metrics.PadY),
            ImGui.GetColorU32(ink ?? Ink), text);
    }

    // 按可用宽度收紧字号（不截断键位，避免误导绑定键）。
    private static float FittingFontScale(float rawTextWidth, float maxWidth, float padX)
    {
        if (maxWidth <= 0f)
            return FontScale;

        var natural = rawTextWidth * FontScale + padX * 2f;
        if (natural <= maxWidth)
            return FontScale;

        var fitted = (maxWidth - padX * 2f) / MathF.Max(1f, rawTextWidth);
        return Math.Clamp(fitted, MinimumFontScale, FontScale);
    }

    // 单次测量的布局度量缓存。
    private readonly record struct Metrics(Vector2 Size, float PadY, float FontSize, float TextWidth);
}
