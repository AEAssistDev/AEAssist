using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using System.Numerics;

namespace AEAssist4.Home;

// 独立的职业档案实验窗，不持有战斗服务或更改当前循环。
[Service(typeof(IUiOverlayRenderer))]
public sealed class JobArchiveWindow(HostWindowSwitchboard windows, IArchiveRenderer renderer) : IUiOverlayRenderer
{
    internal static readonly string[] Codes = ["PLD", "WAR", "DRK", "GNB", "WHM", "SCH", "AST", "SGE", "MNK", "DRG", "NIN", "SAM", "RPR", "VPR", "BRD", "MCH", "DNC", "BLM", "SMN", "RDM", "PCT", "BLU", "BST"];
    private readonly ArchiveDeck _deck = new(Codes, renderer.Render);
    private bool _visible;

    public void Draw()
    {
        if (windows.NativeTerminal) return;
        if (!windows.ArchiveOpen)
        {
            if (_visible)
            {
                _deck.Reset();
                renderer.OnWindowClosed();
            }
            _visible = false;
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetIO().DisplaySize;
        var max = Vector2.Max(viewport * 0.96f, new Vector2(240, 160));
        ImGui.SetNextWindowSizeConstraints(Vector2.Min(new Vector2(600, 380) * scale, max), max);
        if (!_visible)
        {
            var main = App.Resolve<MainWindow>();
            var size = Vector2.Min(main.LastSize.X > 0 ? main.LastSize : new Vector2(940, 578) * scale, max);
            ImGui.SetNextWindowSize(size);
            ImGui.SetNextWindowPos(main.LastPosition);
            ImGui.SetNextWindowFocus();
        }
        _visible = true;
        using var theme = IslandTheme.Push(windowPaddingLogical: 0f);
        var open = true;
        using var window = UiWindow.Begin(App.Loc("home.archive_title"), ref open, // 职业档案（实验）
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground);
        windows.ArchiveOpen = open;
        if (!window.Visible || !open)
            return;

        _deck.Draw(App.Loc("home.archive_hint"), App.Loc("home.archive_back"), // 浏览提示、返回
            App.Loc("home.archive_jobs")); // 按档案顺序排列的职业名
        if (_deck.CloseRequested)
            windows.ArchiveOpen = false;
    }
}
