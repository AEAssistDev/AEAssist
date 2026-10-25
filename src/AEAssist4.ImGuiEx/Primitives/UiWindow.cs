using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 裸 ImGui 窗口的作用域。一对一替换 <c>ImGui.Begin</c> / <c>ImGui.End</c> 这一对。
/// </summary>
/// <remarks>
/// <para>
/// 存在的理由是"这一对**必须**成对，哪怕 <c>Begin</c> 返回 false"：被裁剪/折叠时 `Begin` 返回 false，
/// 但 `End` 照样要调，否则 ImGui 的窗口栈错位，后面所有窗口都画不出来。手写就是
/// <c>if (!Begin(..)) { End(); return; }</c> + 正文外面再套一层 <c>try/finally { End(); }</c>——
/// 那正是"漏一处就整屏消失"的形状，而且它分散在正文前后两处。
/// </para>
/// <para>
/// **没有走 lambda**（<c>Window(id, flags, Action)</c> 那种）：它在浮层渲染器上每帧每窗格各跑一次，
/// 闭包就是一笔每帧分配。这里是 `readonly struct` + <c>using</c>，零分配，`Dispose` 无条件 `End`。
/// </para>
/// <para>
/// 只管窗口本身的 Begin/End。位置/尺寸（`SetNextWindow*`、`GetWindowPos/Size`）与字体缩放不在这里——
/// 它们是"窗格布局"的概念，不是"作用域"的概念。
/// </para>
/// </remarks>
public static class UiWindow
{
    /// <summary>开始一个窗口。<c>Visible</c> 为假时调用方跳过正文，但**仍然必须**让作用域结束。</summary>
    public static Scope Begin(string id, ImGuiWindowFlags flags) => new(ImGui.Begin(id, flags));

    /// <summary>窗口作用域。用法：<c>using var window = UiWindow.Begin(id, flags); if (window.Visible) { … }</c></summary>
    public readonly struct Scope : IDisposable
    {
        internal Scope(bool visible) => Visible = visible;

        /// <summary>这一帧窗口是否可见（= <c>ImGui.Begin</c> 的返回值）。为假时不要画正文。</summary>
        public bool Visible { get; }

        /// <summary>结束窗口。<c>Begin</c> 返回 false 时**也要**调。</summary>
        public void Dispose() => ImGui.End();
    }
}
