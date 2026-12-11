using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Safety;

/// <summary>
/// 集中定义的 UI 语义色常量，避免在调用点硬编码 Vector4。
/// </summary>
public static class UiColors
{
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
