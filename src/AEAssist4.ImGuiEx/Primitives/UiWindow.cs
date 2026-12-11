using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 裸 ImGui 窗口的作用域，一对一替换 <c>ImGui.Begin</c> / <c>ImGui.End</c>。
/// </summary>
/// <remarks>
/// <c>Begin</c> 返回 false（裁剪/折叠）时 <c>End</c> 仍必须调用，否则窗口栈错位，后续窗口都不显示。
/// 用 <c>readonly struct</c> + <c>using</c> 而非 lambda：它在浮层渲染器里每帧每窗格调用一次，闭包是每帧分配。
/// 只负责窗口本身；位置、尺寸与字体缩放属于窗格布局，不在此处。
/// </remarks>
public static class UiWindow
{
    /// <summary>开始一个窗口。<c>Visible</c> 为假时调用方跳过正文，但仍必须让作用域结束。</summary>
    public static Scope Begin(string id, ImGuiWindowFlags flags) => new(ImGui.Begin(id, flags));

    /// <summary>开始一个带关闭按钮的窗口；<paramref name="open"/> 由关闭按钮更新。</summary>
    public static Scope Begin(string id, ref bool open, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
        => new(ImGui.Begin(id, ref open, flags));

    /// <summary>窗口作用域。用法：<c>using var window = UiWindow.Begin(id, flags); if (window.Visible) { … }</c></summary>
    public readonly struct Scope : IDisposable
    {
        internal Scope(bool visible) => Visible = visible;

        /// <summary>这一帧窗口是否可见（= <c>ImGui.Begin</c> 的返回值）。为假时不要画正文。</summary>
        public bool Visible { get; }

        /// <summary>结束窗口。<c>Begin</c> 返回 false 时也要调。</summary>
        public void Dispose() => ImGui.End();
    }
}
