using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// ImGui 窗口作用域（值类型 <c>using</c>，避免每帧闭包分配，并保证 <c>Begin</c> 返回 false 时仍配对 <c>End</c>）。
/// </summary>
public static class UiWindow
{
    /// <summary>开始一个窗口。<c>Visible</c> 为假时调用方跳过正文，但仍必须让作用域结束。</summary>
    public static Scope Begin(string id, ImGuiWindowFlags flags)
    {
        var visible = ImGui.Begin(id, flags | ImGuiWindowFlags.NoCollapse);
        try
        {
            Backdrop(visible, flags);
        }
        catch
        {
            ImGui.End();
            throw;
        }

        return new Scope(visible);
    }

    /// <summary>开始一个带关闭按钮的窗口；<paramref name="open"/> 由关闭按钮更新。</summary>
    public static Scope Begin(string id, ref bool open, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
    {
        var visible = ImGui.Begin(id, ref open, flags | ImGuiWindowFlags.NoCollapse);
        try
        {
            Backdrop(visible, flags);
        }
        catch
        {
            ImGui.End();
            throw;
        }

        return new Scope(visible);
    }

    // 有自己底色的窗口：毛玻璃生效时模糊窗口后面的画面，并画鼠标背景光（自己画垫底的浮岛面板由 IslandPanel 处理）。
    private static void Backdrop(bool visible, ImGuiWindowFlags flags)
    {
        if (visible && (flags & ImGuiWindowFlags.NoBackground) == 0)
            AEAssist4.ImGuiEx.Effects.UiGlass.WindowBackdrop();
    }

    /// <summary>窗口作用域。用法：<c>using var window = UiWindow.Begin(id, flags); if (window.Visible) { … }</c></summary>
    public readonly struct Scope : IDisposable
    {
        private readonly bool _active;

        internal Scope(bool visible)
        {
            _active = true;
            Visible = visible;
        }

        /// <summary>这一帧窗口是否可见（= <c>ImGui.Begin</c> 的返回值）。为假时不要画正文。</summary>
        public bool Visible { get; }

        /// <summary>结束窗口。<c>Begin</c> 返回 false 时也要调。</summary>
        public void Dispose()
        {
            if (_active)
                ImGui.End();
        }
    }
}
