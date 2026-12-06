using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>
/// 键位角标：一枚圆角小牌子，装"这个东西按什么键"的缩写（<c>C+B</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 它替掉的是"把键位写成一行灰色文本"：键位是**按键的代号**，不是句子的一部分，画成牌子才和
/// 它描述的那个控件是一个整体。文本由调用点给（缩写由 <c>HotkeyFormatter</c> 生成），本类不拼键位。
/// </para>
/// <para>
/// 两个入口分工明确：<see cref="Draw"/> 走布局（占位、把光标推到牌子右边），
/// <see cref="Paint"/> 只画不占位（叠在图标右下角、叠在按钮右端这类"角标"用法）。
/// 叠放时高度与宽度都算得出来（<see cref="Size"/>），调用点据此自己定位。
/// </para>
/// <para>
/// 牌子里的字**不跟着 DPI 走两遍**：字号由当前行高派生，内边距才乘 <c>GlobalScale</c>。
/// 长键位（<c>C+S+PageDown</c>）会按 <c>maxWidth</c> 缩字号而不是截断——截断过的键位是错的信息。
/// </para>
/// </remarks>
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

    /// <summary>画一枚键位牌并把光标推到它右边。</summary>
    /// <param name="text">显示文本（调用点已本地化/已缩写）。</param>
    /// <param name="ink">牌面文字颜色；不传用默认白。</param>
    public static void Draw(string text, Vector4? ink = null)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var min = ImGui.GetCursorScreenPos();
        var metrics = Measure(text, maxWidth: 0f);
        PaintCore(min, text, metrics, ink);
        ImGui.Dummy(metrics.Size);
    }

    /// <summary>一枚键位牌占多大（屏幕像素）。</summary>
    /// <param name="text">显示文本。</param>
    /// <param name="maxWidth">可用的最大宽度；0 表示不限制。超出时缩字号，不截断。</param>
    public static Vector2 Size(string text, float maxWidth = 0) => Measure(text, maxWidth).Size;

    /// <summary>把一枚键位牌画在给定左上角（不占布局位）。</summary>
    /// <param name="min">左上角（屏幕坐标）。</param>
    /// <param name="text">显示文本。</param>
    /// <param name="ink">牌面文字颜色；不传用默认白。</param>
    /// <param name="maxWidth">可用的最大宽度；0 表示不限制。</param>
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

    // 字号按可用宽度收：先按默认比例，放不下就按比例缩，缩到底线为止。
    // 不截断文本——"C+S+Page"这种读数比缩小字号更糟，用户会以为自己绑的是另一个键。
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
