using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// ImGui 窗口作用域（值类型 <c>using</c>，避免每帧闭包分配，并保证 <c>Begin</c> 返回 false 时仍配对 <c>End</c>）。
/// </summary>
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
