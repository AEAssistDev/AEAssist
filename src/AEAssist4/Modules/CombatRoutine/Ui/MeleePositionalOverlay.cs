using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.CombatRoutine;

// 贴地身位弧带绘在窗口下方，不创建可拦截鼠标的 ImGui 窗口。
[Service(typeof(IUiOverlayRenderer))]
internal sealed class MeleePositionalOverlay(CombatRoutineService combat, Configuration configuration) : IUiOverlayRenderer
{
    private const int Segments = 24;

    public void Draw()
    {
        if (!configuration.CombatRoutine.ShowMeleePositionalIndicator || combat.PositionalHint is not { } hint)
            return;

        var viewport = ImGui.GetMainViewport();
        var draw = ImGui.GetBackgroundDrawList(viewport);
        var scale = ImGuiHelpers.GlobalScale;
        for (var i = 0; i < hint.SectorCount; i++)
            DrawSector(draw, viewport.Pos, scale, in hint, hint.SectorFacing(i));
    }

    private static void DrawSector(ImDrawListPtr draw, Vector2 origin, float scale, in MeleePositionalHint hint, float facing)
    {
        var tint = hint.Aligned ? UiColors.StateRunning : UiColors.StatePaused;
        var edge = ImGui.GetColorU32(tint);
        var fill = ImGui.GetColorU32(tint with { W = 0.24f });
        var shadow = ImGui.GetColorU32(UiColors.ProgressTrack);
        var inner = hint.Radius + 0.10f;
        var outer = inner + 1.20f;
        var valid = false;
        Vector2 lastInner = default, lastOuter = default;
        for (var i = 0; i <= Segments; i++)
        {
            var angle = facing + MeleePositionalHint.HalfArc * (2f * i / Segments - 1f);
            var direction = Geometry.Direction(angle);
            if (!hint.Projection.TryProject(hint.Center + inner * direction, out var a)
                || !hint.Projection.TryProject(hint.Center + outer * direction, out var b))
            {
                // 不跨过画面外或相机背后的点连线。
                valid = false;
                continue;
            }

            a += origin;
            b += origin;
            if (valid)
            {
                draw.AddQuadFilled(lastInner, lastOuter, b, a, fill);
                draw.AddLine(lastOuter, b, shadow, 4f * scale);
                draw.AddLine(lastOuter, b, edge, 2f * scale);
                // 内弧沿 GCD 进度点亮，外弧始终保留完整身位范围。
                var fraction = Math.Clamp(hint.Progress * Segments - (i - 1), 0f, 1f);
                if (fraction > 0f)
                    draw.AddLine(lastInner, Vector2.Lerp(lastInner, a, fraction), edge, 2f * scale);
            }
            if (i == 0 || i == Segments)
                draw.AddLine(a, b, edge, 1.5f * scale);
            lastInner = a;
            lastOuter = b;
            valid = true;
        }

        if (!hint.Projection.TryProject(hint.Center + (inner + 0.6f) * Geometry.Direction(facing), out var marker))
            return;

        // 用勾号和向下箭头区分站位结果，避免只依赖颜色。
        marker += origin;
        draw.AddCircleFilled(marker, 9f * scale, shadow, 20);
        var left = hint.Aligned ? new Vector2(-4.5f, 0) : new Vector2(-4.5f, -2);
        var middle = hint.Aligned ? new Vector2(-1, 3) : new Vector2(0, 2.5f);
        var right = hint.Aligned ? new Vector2(4.5f, -3.5f) : new Vector2(4.5f, -2);
        draw.AddLine(marker + left * scale, marker + middle * scale, edge, 2.2f * scale);
        draw.AddLine(marker + middle * scale, marker + right * scale, edge, 2.2f * scale);
    }
}
