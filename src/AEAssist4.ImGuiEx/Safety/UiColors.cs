using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Safety;

/// <summary>
/// 集中定义的 UI 语义色、主题感知色板与间距/圆角设计令牌，避免在调用点硬编码 Vector4 与魔数。
/// </summary>
public static class UiColors
{
    /// <summary>超小间距（逻辑像素）。</summary>
    public const float SpaceXs = 4f;

    /// <summary>小间距（逻辑像素）。</summary>
    public const float SpaceSm = 6f;

    /// <summary>常规间距（逻辑像素）。</summary>
    public const float SpaceMd = 10f;

    /// <summary>大间距（逻辑像素）。</summary>
    public const float SpaceLg = 16f;

    /// <summary>小圆角半径（逻辑像素）。</summary>
    public const float RadiusSm = 4f;

    /// <summary>中圆角半径（逻辑像素）。</summary>
    public const float RadiusMd = 10f;

    /// <summary>胶囊全圆角哨兵值（绘制时按控件高度一半钳制）。</summary>
    public const float RadiusPill = 999f;

    /// <summary>成功/就绪状态（绿色）。</summary>
    public static readonly Vector4 Success = new(0.3f, 1f, 0.3f, 1f);

    /// <summary>警告/注意状态（橙色）。</summary>
    public static readonly Vector4 Warning = new(1f, 0.6f, 0.2f, 1f);

    /// <summary>错误/失败状态（红色）。</summary>
    public static readonly Vector4 Error = new(1f, 0.3f, 0.3f, 1f);

    /// <summary>信息/提示状态（蓝色）。</summary>
    public static readonly Vector4 Info = new(0.3f, 0.7f, 1f, 1f);

    /// <summary>高对比度主文本（白色）。</summary>
    public static readonly Vector4 TextPrimary = new(0.96f, 0.97f, 0.99f, 1f);

    /// <summary>浅色背景上的深色文本。</summary>
    public static readonly Vector4 TextDark = new(0.11f, 0.12f, 0.15f, 1f);

    /// <summary>强调背景上的纯白前景文本。</summary>
    public static readonly Vector4 TextOnAccent = new(1f, 1f, 1f, 1f);

    /// <summary>高亮指标值文本（浅青蓝）。</summary>
    public static readonly Vector4 Highlight = new(0.45f, 0.84f, 1f, 1f);

    /// <summary>胶囊开关关闭态背景（深板岩灰）。</summary>
    public static readonly Vector4 MutedPillBg = new(0.15f, 0.17f, 0.21f, 0.92f);

    /// <summary>胶囊开关关闭态悬停背景。</summary>
    public static readonly Vector4 MutedPillHovered = new(0.22f, 0.25f, 0.30f, 0.96f);

    /// <summary>胶囊开关关闭态按下背景。</summary>
    public static readonly Vector4 MutedPillActive = new(0.12f, 0.14f, 0.17f, 0.96f);

    /// <summary>胶囊开关关闭态细描边。</summary>
    public static readonly Vector4 MutedPillBorder = new(0.34f, 0.38f, 0.45f, 0.78f);

    /// <summary>胶囊开关关闭态弱化文本。</summary>
    public static readonly Vector4 MutedPillText = new(0.74f, 0.77f, 0.83f, 1f);

    /// <summary>运行状态主色（翠绿）。</summary>
    public static readonly Vector4 StateRunning = new(0.16f, 0.68f, 0.40f, 1f);

    /// <summary>暂停状态主色（琥珀）。</summary>
    public static readonly Vector4 StatePaused = new(0.86f, 0.58f, 0.14f, 1f);

    /// <summary>停止状态主色（绯红）。</summary>
    public static readonly Vector4 StateStopped = new(0.76f, 0.24f, 0.26f, 1f);

    /// <summary>进度条底槽背景。</summary>
    public static readonly Vector4 ProgressTrack = new(0.13f, 0.15f, 0.19f, 0.94f);

    /// <summary>进度条边框色。</summary>
    public static readonly Vector4 ProgressBorder = new(0.30f, 0.34f, 0.42f, 0.75f);

    private static readonly Vector4 DarkSurfaceCard = new(0x1F / 255f, 0x22 / 255f, 0x28 / 255f, 1f);
    private static readonly Vector4 LightSurfaceCard = new(0.95f, 0.96f, 0.98f, 1f);
    private static readonly Vector4 DarkSurfaceSubtle = new(0.15f, 0.17f, 0.21f, 0.92f);
    private static readonly Vector4 LightSurfaceSubtle = new(0.90f, 0.92f, 0.95f, 0.95f);
    private static readonly Vector4 DarkBorderSubtle = new(0x9B / 255f, 0xA0 / 255f, 0xA8 / 255f, 1f);
    private static readonly Vector4 LightBorderSubtle = new(0.35f, 0.40f, 0.48f, 1f);
    private static readonly Vector4 LightTextMuted = new(0.38f, 0.42f, 0.48f, 1f);
    private static readonly Vector4 DarkAccentFallback = new(0.26f, 0.59f, 0.98f, 1f);
    private static readonly Vector4 LightAccentFallback = new(0.16f, 0.46f, 0.86f, 1f);
    private static readonly Vector4 DarkKeyCapFace = new(0.09f, 0.10f, 0.13f, 0.92f);
    private static readonly Vector4 LightKeyCapFace = new(0.93f, 0.95f, 0.98f, 0.94f);
    private static readonly Vector4 DarkKeyCapEdge = new(0.46f, 0.50f, 0.58f, 0.85f);
    private static readonly Vector4 LightKeyCapEdge = new(0.55f, 0.60f, 0.68f, 0.85f);

    private static bool _imguiNativeUnavailable;

    /// <summary>当前是否存在活跃的 ImGui 上下文（无头测试下或缺少原生 cimgui 时安全返回 false）。</summary>
    public static bool HasActiveContext()
    {
        if (_imguiNativeUnavailable)
            return false;

        try
        {
            return !ImGui.GetCurrentContext().IsNull;
        }
        catch (TypeInitializationException)
        {
            _imguiNativeUnavailable = true;
            return false;
        }
        catch (DllNotFoundException)
        {
            _imguiNativeUnavailable = true;
            return false;
        }
    }

    /// <summary>计算线性 RGBA 颜色的相对感知亮度（<c>[0, 1]</c>）。</summary>
    public static float ComputeLuminance(Vector4 color)
        => 0.2126f * Math.Clamp(color.X, 0f, 1f)
           + 0.7152f * Math.Clamp(color.Y, 0f, 1f)
           + 0.0722f * Math.Clamp(color.Z, 0f, 1f);

    /// <summary>纯函数判定背景色是否属于浅色主题（亮度大于 0.5）。</summary>
    public static bool IsLightColor(Vector4 backgroundColor) => ComputeLuminance(backgroundColor) > 0.5f;

    /// <summary>检测当前 ImGui 主题是否为浅色主题；无活跃上下文时安全回退为深色主题（false）。</summary>
    public static bool IsLightTheme()
    {
        if (!HasActiveContext())
            return false;

        var windowBg = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg];
        return IsLightColor(windowBg);
    }

    /// <summary>获取与指定主题匹配的主文本颜色。</summary>
    public static Vector4 TextDefault(bool isLight) => isLight ? TextDark : TextPrimary;

    /// <summary>获取当前主题下的主文本颜色。</summary>
    public static Vector4 TextDefault() => TextDefault(IsLightTheme());

    /// <summary>获取与指定主题匹配的次要弱化文本颜色。</summary>
    public static Vector4 TextMuted(bool isLight) => isLight ? LightTextMuted : MutedPillText;

    /// <summary>获取当前主题下的次要弱化文本颜色。</summary>
    public static Vector4 TextMuted() => TextMuted(IsLightTheme());

    /// <summary>获取与指定主题匹配的卡片容器底色。</summary>
    public static Vector4 SurfaceCard(bool isLight) => isLight ? LightSurfaceCard : DarkSurfaceCard;

    /// <summary>获取当前主题下的卡片容器底色。</summary>
    public static Vector4 SurfaceCard() => SurfaceCard(IsLightTheme());

    /// <summary>获取与指定主题匹配的次级容器底色。</summary>
    public static Vector4 SurfaceSubtle(bool isLight) => isLight ? LightSurfaceSubtle : DarkSurfaceSubtle;

    /// <summary>获取当前主题下的次级容器底色。</summary>
    public static Vector4 SurfaceSubtle() => SurfaceSubtle(IsLightTheme());

    /// <summary>获取与指定主题匹配的弱边框色。</summary>
    public static Vector4 BorderSubtle(bool isLight) => isLight ? LightBorderSubtle : DarkBorderSubtle;

    /// <summary>获取当前主题下的弱边框色。</summary>
    public static Vector4 BorderSubtle() => BorderSubtle(IsLightTheme());

    /// <summary>获取与指定主题匹配的默认主题强调色。</summary>
    public static Vector4 AccentDefault(bool isLight) => isLight ? LightAccentFallback : DarkAccentFallback;

    /// <summary>获取当前主题的强调色（优先读取当前 ImGui 样式的 <c>CheckMark</c> 色，无上下文时回退默认强调色）。</summary>
    public static Vector4 Accent()
    {
        if (!HasActiveContext())
            return AccentDefault(false);

        var styleAccent = ImGui.GetStyle().Colors[(int)ImGuiCol.CheckMark];
        return styleAccent.W >= 0.5f ? styleAccent with { W = 1f } : AccentDefault(IsLightTheme());
    }

    /// <summary>根据背景色亮度自动选择高对比度前景色（深底白字、浅底深字）。</summary>
    public static Vector4 TextOnColor(Vector4 backgroundColor)
        => ComputeLuminance(backgroundColor) > 0.62f ? TextDark : TextOnAccent;

    /// <summary>获取与指定主题匹配的键位角标底色。</summary>
    public static Vector4 KeyCapFace(bool isLight) => isLight ? LightKeyCapFace : DarkKeyCapFace;

    /// <summary>获取当前主题下的键位角标底色。</summary>
    public static Vector4 KeyCapFace() => KeyCapFace(IsLightTheme());

    /// <summary>获取与指定主题匹配的键位角标边框色。</summary>
    public static Vector4 KeyCapEdge(bool isLight) => isLight ? LightKeyCapEdge : DarkKeyCapEdge;

    /// <summary>获取当前主题下的键位角标边框色。</summary>
    public static Vector4 KeyCapEdge() => KeyCapEdge(IsLightTheme());

    /// <summary>获取与指定主题匹配的键位角标文本色。</summary>
    public static Vector4 KeyCapInk(bool isLight) => TextDefault(isLight);

    /// <summary>获取当前主题下的键位角标文本色。</summary>
    public static Vector4 KeyCapInk() => KeyCapInk(IsLightTheme());

    /// <summary>
    /// 将颜色按比例缩放亮度，保留原始透明度（或指定透明度），并钳制到 <c>[0, 1]</c>。
    /// </summary>
    public static Vector4 ScaleRgb(Vector4 color, float factor, float? alpha = null)
        => new(
            Math.Clamp(color.X * factor, 0f, 1f),
            Math.Clamp(color.Y * factor, 0f, 1f),
            Math.Clamp(color.Z * factor, 0f, 1f),
            alpha ?? color.W);

    /// <summary>
    /// 条件推送颜色。condition=false 时不推送，Dispose 也不弹出。
    /// </summary>
    public static ImRaii.ColorDisposable Push(ImGuiCol col, Vector4 color, bool condition = true)
        => ImRaii.PushColor(col, color, condition);
}
