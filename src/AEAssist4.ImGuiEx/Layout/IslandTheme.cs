using System.Numerics;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 浮岛主题：石墨灰底、细描边、大圆角、单一强调色。所有窗口在打开之前推入、结束之后释放，
/// 这样窗口本身、子窗口、弹层、提示和 ImGui 自带控件（按钮、输入框、下拉、勾选框、滚动条、表格）都是同一套配色，
/// 不再跟随宿主的默认样式。尺寸全部按界面缩放换算。
/// </summary>
public static class IslandTheme
{
    /// <summary>窗口圆角（逻辑像素）。</summary>
    public const float WindowRounding = 14f;

    /// <summary>窗口内边距默认值（逻辑像素）。</summary>
    public const float WindowPadding = 14f;

    /// <summary>控件圆角（逻辑像素）。</summary>
    public const float FrameRounding = 8f;

    /// <summary>
    /// 推入整套主题。<paramref name="accentColor"/> 为空时用全局强调色（<see cref="UiColors.Accent"/>）。
    /// 须在打开窗口之前调用，窗口结束之后释放。
    /// </summary>
    /// <param name="accentColor">强调色；为空时用全局强调色。</param>
    /// <param name="windowPaddingLogical">窗口内边距（逻辑像素）。</param>
    /// <param name="framePaddingYLogical">控件上下内边距（逻辑像素）。</param>
    /// <param name="fadeId">非 0 时这扇窗口带淡入：上一帧没画过（刚打开）就从透明匀速淡入。每扇窗口给一个固定的不同值。</param>
    public static Scope Push(Vector4? accentColor = null, float windowPaddingLogical = WindowPadding, float framePaddingYLogical = 5f, uint fadeId = 0)
        => PushCore(accentColor, windowPaddingLogical, framePaddingYLogical, fadeId, false);

    /// <summary>隔离终端配色，保持原有插件入口的二进制签名。</summary>
    public static Scope PushTerminal(Vector4? accentColor = null, float windowPaddingLogical = WindowPadding, float framePaddingYLogical = 5f, uint fadeId = 0)
        => PushCore(accentColor, windowPaddingLogical, framePaddingYLogical, fadeId, true);

    private static Scope PushCore(Vector4? accentColor, float windowPaddingLogical, float framePaddingYLogical, uint fadeId, bool terminal)
    {
        var previous = UiColors.Terminal;
        UiColors.Terminal = terminal || previous;
        var paper = UiColors.Terminal;
        var scale = ImGuiHelpers.GlobalScale;
        var accent = (accentColor ?? UiColors.Accent()) with { W = 1f };
        var line = MathF.Max(1f, scale);

        var style = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, (paper ? 3f : WindowRounding) * scale);
        if (fadeId != 0)
            style.Push(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * MathF.Max(0.02f, AEAssist4.ImGuiEx.Effects.UiAnim.Enter(fadeId)));
        style.Push(ImGuiStyleVar.WindowPadding, new Vector2(windowPaddingLogical * scale, windowPaddingLogical * scale));
        style.Push(ImGuiStyleVar.WindowBorderSize, line);
        style.Push(ImGuiStyleVar.WindowTitleAlign, new Vector2(0f, 0.5f));
        style.Push(ImGuiStyleVar.ChildRounding, (paper ? 2f : 12f) * scale);
        style.Push(ImGuiStyleVar.ChildBorderSize, line);
        style.Push(ImGuiStyleVar.PopupRounding, (paper ? 2f : 10f) * scale);
        style.Push(ImGuiStyleVar.PopupBorderSize, line);
        style.Push(ImGuiStyleVar.FrameRounding, (paper ? 2f : FrameRounding) * scale);
        style.Push(ImGuiStyleVar.FramePadding, new Vector2(10f * scale, framePaddingYLogical * scale));
        style.Push(ImGuiStyleVar.FrameBorderSize, 0f);
        style.Push(ImGuiStyleVar.ItemSpacing, new Vector2(8f * scale, 6f * scale));
        style.Push(ImGuiStyleVar.ItemInnerSpacing, new Vector2(6f * scale, 4f * scale));
        style.Push(ImGuiStyleVar.CellPadding, new Vector2(8f * scale, 5f * scale));
        style.Push(ImGuiStyleVar.ScrollbarSize, 10f * scale);
        style.Push(ImGuiStyleVar.ScrollbarRounding, 5f * scale);
        style.Push(ImGuiStyleVar.GrabMinSize, 10f * scale);
        style.Push(ImGuiStyleVar.GrabRounding, (paper ? 1f : 6f) * scale);
        style.Push(ImGuiStyleVar.TabRounding, FrameRounding * scale);

        // 毛玻璃生效时窗口底色半透明，后面被模糊的游戏画面透上来；弹出层、悬停提示仍是不透明底。
        var surface = UiColors.ActiveIslandSurface with { W = AEAssist4.ImGuiEx.Effects.UiGlass.SurfaceAlpha(1f, AEAssist4.ImGuiEx.Effects.UiGlass.WindowSurfaceAlpha) };
        var color = ImRaii.PushColor(ImGuiCol.Text, UiColors.ActiveIslandText);
        color.Push(ImGuiCol.TextDisabled, UiColors.ActiveIslandGrip);
        color.Push(ImGuiCol.WindowBg, surface);
        color.Push(ImGuiCol.ChildBg, Vector4.Zero);
        color.Push(ImGuiCol.PopupBg, UiColors.ActiveIslandSurface);
        color.Push(ImGuiCol.Border, UiColors.ActiveIslandBorder);
        color.Push(ImGuiCol.BorderShadow, Vector4.Zero);
        color.Push(ImGuiCol.FrameBg, UiColors.ActiveIslandTile);
        color.Push(ImGuiCol.FrameBgHovered, UiColors.ActiveIslandTileHovered);
        color.Push(ImGuiCol.FrameBgActive, UiColors.ActiveIslandChipOffHovered);
        color.Push(ImGuiCol.TitleBg, surface);
        color.Push(ImGuiCol.TitleBgActive, surface);
        color.Push(ImGuiCol.TitleBgCollapsed, surface);
        color.Push(ImGuiCol.MenuBarBg, UiColors.ActiveIslandRow);
        color.Push(ImGuiCol.ScrollbarBg, Vector4.Zero);
        color.Push(ImGuiCol.ScrollbarGrab, UiColors.ActiveIslandLine);
        color.Push(ImGuiCol.ScrollbarGrabHovered, UiColors.ActiveIslandChipOffBorder);
        color.Push(ImGuiCol.ScrollbarGrabActive, UiColors.ActiveIslandGrip);
        color.Push(ImGuiCol.CheckMark, accent);
        color.Push(ImGuiCol.SliderGrab, accent);
        color.Push(ImGuiCol.SliderGrabActive, UiColors.Mix(accent, UiColors.ActiveIslandText, 0.25f));
        color.Push(ImGuiCol.Button, UiColors.ActiveIslandTile);
        color.Push(ImGuiCol.ButtonHovered, UiColors.ActiveIslandTileHovered);
        color.Push(ImGuiCol.ButtonActive, UiColors.ActiveIslandChipOffHovered);
        color.Push(ImGuiCol.Header, UiColors.ActiveIslandTile);
        color.Push(ImGuiCol.HeaderHovered, UiColors.ActiveIslandTileHovered);
        color.Push(ImGuiCol.HeaderActive, UiColors.ActiveIslandChipOffHovered);
        color.Push(ImGuiCol.Separator, UiColors.ActiveIslandBorder);
        color.Push(ImGuiCol.SeparatorHovered, UiColors.ActiveIslandLine);
        color.Push(ImGuiCol.SeparatorActive, accent);
        color.Push(ImGuiCol.ResizeGrip, UiColors.ActiveIslandLine with { W = 0.5f });
        color.Push(ImGuiCol.ResizeGripHovered, accent with { W = 0.7f });
        color.Push(ImGuiCol.ResizeGripActive, accent);
        color.Push(ImGuiCol.Tab, UiColors.ActiveIslandTile);
        color.Push(ImGuiCol.TabHovered, UiColors.ActiveIslandTileHovered);
        color.Push(ImGuiCol.TabActive, UiColors.Mix(UiColors.ActiveIslandTile, accent, 0.35f));
        color.Push(ImGuiCol.TabUnfocused, UiColors.ActiveIslandTile);
        color.Push(ImGuiCol.TabUnfocusedActive, UiColors.Mix(UiColors.ActiveIslandTile, accent, 0.25f));
        color.Push(ImGuiCol.PlotLines, accent);
        color.Push(ImGuiCol.PlotHistogram, accent);
        color.Push(ImGuiCol.TableHeaderBg, UiColors.ActiveIslandTile);
        color.Push(ImGuiCol.TableBorderStrong, UiColors.ActiveIslandLine);
        color.Push(ImGuiCol.TableBorderLight, UiColors.ActiveIslandBorder);
        color.Push(ImGuiCol.TableRowBg, Vector4.Zero);
        color.Push(ImGuiCol.TableRowBgAlt, UiColors.ActiveIslandText with { W = 0.03f });
        color.Push(ImGuiCol.TextSelectedBg, accent with { W = 0.35f });
        color.Push(ImGuiCol.DragDropTarget, accent);
        color.Push(ImGuiCol.NavHighlight, accent);
        color.Push(ImGuiCol.ModalWindowDimBg, new Vector4(0f, 0f, 0f, 0.5f));
        return new Scope(style, color, previous);
    }

    /// <summary><see cref="Push"/> 返回的作用域；释放时按相反顺序弹出配色与样式。重复释放无副作用。</summary>
    public struct Scope : IDisposable
    {
        private IDisposable? _style;
        private IDisposable? _color;

        private readonly bool _previous;

        internal Scope(IDisposable style, IDisposable color, bool previous)
        {
            _previous = previous;
            _style = style;
            _color = color;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_color == null) return;
            UiColors.Terminal = _previous;
            _color.Dispose();
            _style?.Dispose();
            _color = null;
            _style = null;
        }
    }
}
