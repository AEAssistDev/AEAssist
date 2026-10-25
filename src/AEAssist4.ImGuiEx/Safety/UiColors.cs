using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Safety;

/// <summary>
/// 集中定义的 UI 颜色常量。消除散落的 Vector4 硬编码。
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

    /// <summary>禁用/次要文本（灰色）。</summary>
    public static readonly Vector4 Muted = new(0.5f, 0.5f, 0.5f, 1f);

    /// <summary>
    /// 条件推送颜色。condition=false 时不推送，Dispose 也不弹出。
    /// </summary>
    public static ImRaii.ColorDisposable Push(ImGuiCol col, Vector4 color, bool condition = true)
        => ImRaii.PushColor(col, color, condition);
}
