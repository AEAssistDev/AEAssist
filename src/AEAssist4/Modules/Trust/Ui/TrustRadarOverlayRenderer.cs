using System.Numerics;
using System.Text.Unicode;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.Trust;

/// <summary>
/// 2D 战术雷达与克制 3D 世界贴地投影浮层渲染器。
/// 严格遵循浮岛规范（<see cref="IslandTheme.Push"/> + <see cref="UiWindow.Begin"/> + PvP 自动隐藏），
/// 复用 <see cref="DrawListChannelsScope"/> 与 <see cref="UiRadarCanvas"/> 实现 5 层零分配矢量绘制；
/// 只读消费 <see cref="RadarRenderSnapshot"/>，严禁在 <see cref="Draw"/> 中执行任何求解计算或 Navex IPC。
/// </summary>
[Service(typeof(IUiOverlayRenderer))]
public sealed class TrustRadarOverlayRenderer : IUiOverlayRenderer
{
    /// <summary>5 层通道总数。</summary>
    internal const int ChannelCount = 5;

    /// <summary>Channel 0：场地边界轮廓或走廊滚动可行走位图。</summary>
    internal const int ChannelTerrain = 0;

    /// <summary>Channel 1：时序分层危险区（&lt;1.5s 强预警 / 1.5~4s 中预警 / &gt;4s 淡预览）。</summary>
    internal const int ChannelHazards = 1;

    /// <summary>Channel 2：高难队友协同三态差异化着色（TrustOwner / AlertPrepare / FallbackEvade）。</summary>
    internal const int ChannelCoopOverlay = 2;

    /// <summary>Channel 3：规划路径折线、SIPP 等待环、最终目标锚点、滑步箭头与近战身位扇区。</summary>
    internal const int ChannelPlanAndIntent = 3;

    /// <summary>Channel 4：Boss 目标圈与面向、队友 5 级优先分色、自身高亮与朝向锥。</summary>
    internal const int ChannelEntities = 4;

    private const uint RadarWindowFadeId = 0x5452_5244u; // "TRRD"
    private const float DefaultWindowSizeLogical = 296f;
    private const float MinWindowSizeLogical = 196f;
    private const float DefaultCorridorHalfExtentYalms = RollingWalkablePatch.PatchExtentYalms * 0.5f;
    private const float ImminentThresholdSec = 1.5f;
    private const float MidWarningThresholdSec = 4.0f;
    private const float TelemetryAmberLagMs = 130f;
    private const float TelemetryAlertLagMs = LatencyBudgetModel.MaxNetworkRttMs;
    private const int GroundRingSegments = 16;

    private const ImGuiWindowFlags RadarWindowFlags =
        ImGuiWindowFlags.NoScrollbar
        | ImGuiWindowFlags.NoScrollWithMouse
        | ImGuiWindowFlags.NoFocusOnAppearing;

    private readonly ICombatRoutineService _combat;
    private readonly Configuration _configuration;
    private readonly IMemApiWorldProjection? _worldProjection;
    private readonly ITrustRadarStateSource _stateSource;
    private readonly ILocalization? _localization;

    private string? _cachedTitleBase;
    private string _cachedWindowTitle = "Tactical Radar###ae4_trust_radar";

    /// <summary>初始化战术雷达浮层渲染器；缺少状态源时自动回退 <see cref="NullTrustRadarStateSource"/>，保证 DI 解析零异常。</summary>
    public TrustRadarOverlayRenderer(
        ICombatRoutineService combat,
        Configuration configuration,
        IMemApiWorldProjection? worldProjection = null,
        ITrustRadarStateSource? stateSource = null,
        ILocalization? localization = null)
    {
        _combat = combat;
        _configuration = configuration;
        _worldProjection = worldProjection;
        _stateSource = stateSource ?? NullTrustRadarStateSource.Instance;
        _localization = localization;
    }

    /// <inheritdoc />
    public void Draw()
    {
        // PvP 自动隐藏：遵守宿主浮层 PvP 保护红线。
        if (_configuration.ShouldDisableInPvp(_combat.IsPvpArea))
            return;

        if (!_stateSource.IsRadarVisible || !_stateSource.TryGetSnapshot(out var snapshot))
            return;

        var scale = ImGuiHelpers.GlobalScale;
        if (_stateSource.Is3DProjectionEnabled && _worldProjection is not null
            && _worldProjection.TryGetProjection(out var projection))
        {
            var viewport = ImGui.GetMainViewport();
            var bgDraw = ImGui.GetBackgroundDrawList(viewport);
            Draw3DProjection(bgDraw, viewport.Pos, scale, in projection, snapshot);
        }

        using var theme = IslandTheme.Push(windowPaddingLogical: 8f, fadeId: RadarWindowFadeId);
        ImGui.SetNextWindowSize(
            new Vector2(DefaultWindowSizeLogical * scale, (DefaultWindowSizeLogical + 40f) * scale),
            ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(
            new Vector2(MinWindowSizeLogical * scale, (MinWindowSizeLogical + 40f) * scale),
            new Vector2(720f * scale, 760f * scale));

        using var window = UiWindow.Begin(ResolveWindowTitle(), RadarWindowFlags);
        if (!window.Visible)
            return;

        DrawHeaderBar(snapshot, _stateSource.OrientationMode);

        var avail = ImGui.GetContentRegionAvail();
        if (avail.X < 32f || avail.Y < 32f)
            return;

        var canvasMin = ImGui.GetCursorScreenPos();
        ImGui.Dummy(avail);

        var transform = ComputeCanvasTransform(
            snapshot,
            canvasMin,
            avail,
            _stateSource.OrientationMode,
            _stateSource.ZoomScale,
            scale);
        if (!transform.IsValid)
            return;

        var drawList = ImGui.GetWindowDrawList();
        RenderCanvasLayers(drawList, in transform, snapshot);
    }

    /// <summary>
    /// 纯逻辑计算当前帧雷达画布坐标映射（Boss 场地自动贴合精确 AABB，走廊自动以玩家为中心贴合 24y 视野）。
    /// 零原生 ImGui 依赖，可供无头单元测试直接验证。
    /// </summary>
    internal static RadarCanvasTransform ComputeCanvasTransform(
        RadarRenderSnapshot snapshot,
        Vector2 canvasMinScreen,
        Vector2 canvasScreenSize,
        RadarOrientationMode orientation,
        float zoomScale,
        float dpiScale)
    {
        var safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        var logicalSize = new Vector2(
            MathF.Max(0f, canvasScreenSize.X) / safeDpi,
            MathF.Max(0f, canvasScreenSize.Y) / safeDpi);

        if (snapshot.AreaKind == RadarAreaKind.BossArena && snapshot.Arena.TryComputeAabb(out var min, out var max))
        {
            var center = (min + max) * 0.5f;
            var halfExtent = ((max - min) * 0.5f) + new Vector2(1.5f, 1.5f);
            if (snapshot.Arena.Kind == ArenaBoundsKind.Circle)
            {
                return RadarCanvasTransform.FitBounds(
                    canvasMinScreen,
                    logicalSize,
                    snapshot.Arena.Center,
                    snapshot.Arena.Param1 + 1.5f,
                    orientation,
                    snapshot.CameraAzimuthRadians,
                    zoomScale,
                    safeDpi);
            }

            return RadarCanvasTransform.FitBounds(
                canvasMinScreen,
                logicalSize,
                center,
                halfExtent,
                orientation,
                snapshot.CameraAzimuthRadians,
                zoomScale,
                safeDpi);
        }

        return RadarCanvasTransform.FitBounds(
            canvasMinScreen,
            logicalSize,
            snapshot.SelfPosition,
            DefaultCorridorHalfExtentYalms,
            orientation,
            snapshot.CameraAzimuthRadians,
            zoomScale,
            safeDpi);
    }

    /// <summary>纯逻辑：按剩余生效秒数划定时序危险等级（0=强预警 &lt;1.5s，1=中预警 1.5~4s，2=淡预览 &gt;4s）。</summary>
    internal static byte ClassifyHazardTimingTier(float remainingSec)
    {
        if (!float.IsFinite(remainingSec) || remainingSec < ImminentThresholdSec)
            return 0;
        if (remainingSec <= MidWarningThresholdSec)
            return 1;
        return 2;
    }

    /// <summary>纯逻辑：返回 5 级优先分色对应的语义色。</summary>
    internal static Vector4 ResolveAllyPriorityColor(byte priorityLevel) => priorityLevel switch
    {
        0 => UiColors.Warning,
        1 => UiColors.Info,
        2 => UiColors.Highlight,
        3 => UiColors.IslandGrip,
        _ => UiColors.StateStopped
    };

    /// <summary>纯逻辑：计算协同预备态的脉冲强度 [0, 1]（基于确定性快照秒数，零时钟依赖）。</summary>
    internal static float ComputePulseFactor(float nowSec)
        => float.IsFinite(nowSec) ? 0.5f + (0.5f * MathF.Sin(nowSec * 8f)) : 0.5f;

    /// <summary>纯逻辑：按延迟与护栏态分级顶栏遥测告警（0=正常，1=琥珀 &gt;130ms，2=高危 &gt;150ms 或 Guard 接管）。</summary>
    internal static byte ClassifyLatencyTelemetryLevel(float lagMs, bool guardFallbackActive)
    {
        if (guardFallbackActive || !float.IsFinite(lagMs) || lagMs > TelemetryAlertLagMs)
            return 2;
        if (lagMs > TelemetryAmberLagMs)
            return 1;
        return 0;
    }

    /// <summary>纯逻辑：解析动态耦合连线距离带对应的语义色（绿/琥珀/红）。</summary>
    internal static Vector4 ResolveTetherBandColor(RadarTetherBandStatus status) => status switch
    {
        RadarTetherBandStatus.Normal => UiColors.Success,
        RadarTetherBandStatus.Warning => UiColors.Warning,
        _ => UiColors.Error
    };

    /// <summary>使用 <see cref="DrawListChannelsScope"/> 执行 5 层矢量画布绘制（全程零堆分配）。</summary>
    private static void RenderCanvasLayers(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        if (drawList.IsNull || !transform.IsValid)
            return;

        using var clip = new ClipRectScope(drawList, transform.CanvasMin, transform.CanvasMax);
        using var channels = DrawListChannelsScope.Split(drawList, ChannelCount, ChannelTerrain);

        // Channel 0：画布底色、指北标记与地形轮廓（Boss 精确场地或走廊滚动可行走位图）。
        channels.SetCurrentChannel(ChannelTerrain);
        DrawTerrainLayer(drawList, in transform, snapshot);

        // Channel 1：时序分层危险区（<1.5s 强预警实心 / 1.5~4s 中预警 / >4s 淡预览）。
        channels.SetCurrentChannel(ChannelHazards);
        DrawTimedHazardsLayer(drawList, in transform, snapshot);

        // Channel 2：高难协同三态差异化着色（TrustOwner 虚线黄青 / AlertPrepare 脉冲边框 / FallbackEvade 实心高危红）。
        channels.SetCurrentChannel(ChannelCoopOverlay);
        DrawCooperativeHazardsLayer(drawList, in transform, snapshot);

        // Channel 3：近战身位扇区、规划路径折线、SIPP 等待环、最终安全锚点、滑步建议箭头。
        channels.SetCurrentChannel(ChannelPlanAndIntent);
        DrawPlanAndIntentLayer(drawList, in transform, snapshot);

        // Channel 4：Boss 目标圈/朝向、队友 5 级优先分色、自身高亮与朝向锥。
        channels.SetCurrentChannel(ChannelEntities);
        DrawEntitiesLayer(drawList, in transform, snapshot);
    }

    private static void DrawTerrainLayer(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var rounding = transform.ScaleLogical(UiColors.RadiusSm);
        var bgCol = ImGui.GetColorU32(UiColors.IslandSurface with { W = 0.78f });
        var borderCol = ImGui.GetColorU32(UiColors.IslandBorder);
        drawList.AddRectFilled(transform.CanvasMin, transform.CanvasMax, bgCol, rounding);
        drawList.AddRect(transform.CanvasMin, transform.CanvasMax, borderCol, rounding, ImDrawFlags.None, MathF.Max(1f, transform.ScaleLogical(1f)));

        if (snapshot.AreaKind == RadarAreaKind.BossArena && !snapshot.Arena.IsUnbounded)
        {
            var arena = snapshot.Arena;
            DrawArenaBounds(drawList, in transform, in arena, isHole: false);
        }
        else if (snapshot.AreaKind == RadarAreaKind.CorridorPatch && snapshot.HasCorridorPatch)
        {
            DrawCorridorPatch(drawList, in transform, snapshot);
        }

        DrawCompassNorthIndicator(drawList, in transform);
    }

    private static void DrawArenaBounds(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        in ArenaBounds arena,
        bool isHole)
    {
        var fill = ImGui.GetColorU32(isHole
            ? UiColors.Error with { W = 0.16f }
            : UiColors.SurfaceCard() with { W = 0.86f });
        var stroke = ImGui.GetColorU32(isHole
            ? UiColors.Error with { W = 0.75f }
            : UiColors.IslandLine);
        var insetStroke = ImGui.GetColorU32(UiColors.IslandBorder with { W = 0.55f });

        switch (arena.Kind)
        {
            case ArenaBoundsKind.Circle:
                UiRadarCanvas.DrawCircleFilled(drawList, in transform, arena.Center, arena.Param1, fill);
                UiRadarCanvas.DrawCircleOutline(drawList, in transform, arena.Center, arena.Param1, stroke, 1.6f);
                if (!isHole && arena.PlayerEdgeInsetYalms > 0.05f && arena.Param1 > arena.PlayerEdgeInsetYalms)
                    UiRadarCanvas.DrawCircleOutline(drawList, in transform, arena.Center, arena.Param1 - arena.PlayerEdgeInsetYalms, insetStroke, 1.0f);
                break;

            case ArenaBoundsKind.Rect:
                UiRadarCanvas.DrawRectFilled(drawList, in transform, arena.Center, arena.RotationRadians, arena.Param2, arena.Param1, arena.Param2, fill);
                UiRadarCanvas.DrawRectOutline(drawList, in transform, arena.Center, arena.RotationRadians, arena.Param2, arena.Param1, arena.Param2, stroke, 1.6f);
                if (!isHole && arena.PlayerEdgeInsetYalms > 0.05f
                    && arena.Param1 > arena.PlayerEdgeInsetYalms && arena.Param2 > arena.PlayerEdgeInsetYalms)
                {
                    var iw = arena.Param1 - arena.PlayerEdgeInsetYalms;
                    var il = arena.Param2 - arena.PlayerEdgeInsetYalms;
                    UiRadarCanvas.DrawRectOutline(drawList, in transform, arena.Center, arena.RotationRadians, il, iw, il, insetStroke, 1.0f);
                }
                break;

            case ArenaBoundsKind.ConvexPolygon when !arena.Vertices.IsDefaultOrEmpty:
            {
                var verts = arena.Vertices.AsSpan();
                UiRadarCanvas.DrawConvexPolygonFilled(drawList, in transform, verts, fill);
                UiRadarCanvas.DrawPolygonOutline(drawList, in transform, verts, stroke, 1.6f);
                break;
            }

            case ArenaBoundsKind.Composite when !arena.Holes.IsDefaultOrEmpty:
                DrawArenaBounds(drawList, in transform, arena.Holes[0], isHole: false);
                for (var i = 1; i < arena.Holes.Length; i++)
                    DrawArenaBounds(drawList, in transform, arena.Holes[i], isHole: true);
                break;
        }
    }

    private static void DrawCorridorPatch(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var cells = snapshot.CorridorCells;
        if (cells.Length < RadarRenderSnapshot.CorridorCellCount)
            return;

        var origin = snapshot.CorridorOriginMin;
        var cellSize = snapshot.CorridorCellSizeYalms;
        var walkableFill = ImGui.GetColorU32(UiColors.Mix(UiColors.SurfaceCard(), UiColors.Success, 0.14f) with { W = 0.65f });
        var blockedFill = ImGui.GetColorU32(UiColors.Mix(UiColors.ProgressTrack, UiColors.Error, 0.25f) with { W = 0.80f });
        var blockedBorder = ImGui.GetColorU32(UiColors.Error with { W = 0.45f });
        var gridBorder = ImGui.GetColorU32(UiColors.IslandBorder with { W = 0.28f });
        var thin = MathF.Max(1f, transform.ScaleLogical(0.8f));

        for (var gz = 0; gz < RadarRenderSnapshot.CorridorGridSide; gz++)
        {
            var z0 = origin.Y + (gz * cellSize);
            var z1 = z0 + cellSize;
            for (var gx = 0; gx < RadarRenderSnapshot.CorridorGridSide; gx++)
            {
                var state = cells[(gz * RadarRenderSnapshot.CorridorGridSide) + gx];
                if (state == WalkableCellState.Unknown)
                    continue;

                var x0 = origin.X + (gx * cellSize);
                var x1 = x0 + cellSize;

                var p0 = transform.WorldToScreen(new Vector2(x0, z0));
                var p1 = transform.WorldToScreen(new Vector2(x1, z0));
                var p2 = transform.WorldToScreen(new Vector2(x1, z1));
                var p3 = transform.WorldToScreen(new Vector2(x0, z1));

                if (!transform.IsScreenPointVisible(p0, cellSize * transform.PixelsPerYalm * 1.5f))
                    continue;

                if (state == WalkableCellState.Walkable)
                {
                    drawList.AddQuadFilled(p0, p1, p2, p3, walkableFill);
                    drawList.AddQuad(p0, p1, p2, p3, gridBorder, thin);
                }
                else
                {
                    drawList.AddQuadFilled(p0, p1, p2, p3, blockedFill);
                    drawList.AddQuad(p0, p1, p2, p3, blockedBorder, thin);
                }
            }
        }
    }

    private static void DrawCompassNorthIndicator(ImDrawListPtr drawList, in RadarCanvasTransform transform)
    {
        // 世界北方 = (0, -1)；在画布右上角绘微型指北箭头，清晰区分 NorthUp 与 CameraUp。
        var radius = transform.ScaleLogical(10f);
        var center = new Vector2(
            transform.CanvasMax.X - transform.ScaleLogical(16f),
            transform.CanvasMin.Y + transform.ScaleLogical(16f));
        var northDir = transform.WorldDirectionToScreen(new Vector2(0f, -1f));
        var perp = new Vector2(-northDir.Y, northDir.X);

        var tip = center + (northDir * radius);
        var baseL = center - (northDir * (radius * 0.45f)) + (perp * (radius * 0.45f));
        var baseR = center - (northDir * (radius * 0.45f)) - (perp * (radius * 0.45f));

        drawList.AddCircleFilled(center, radius * 1.15f, ImGui.GetColorU32(UiColors.IslandSurface with { W = 0.72f }), 16);
        drawList.AddCircle(center, radius * 1.15f, ImGui.GetColorU32(UiColors.IslandBorder), 16, MathF.Max(1f, transform.ScaleLogical(1f)));
        drawList.AddTriangleFilled(tip, baseR, baseL, ImGui.GetColorU32(UiColors.Error));
    }

    private static void DrawTimedHazardsLayer(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var hazards = snapshot.Hazards;
        // 按紧迫度从低到高分 3 趟绘制，确保 <1.5s 强预警始终压在远期预览之上。
        for (var tier = 2; tier >= 0; tier--)
        {
            var (fillVec, strokeVec, thickness) = tier switch
            {
                0 => (UiColors.Error with { W = 0.46f }, UiColors.Error with { W = 0.96f }, 2.0f),
                1 => (UiColors.Mix(UiColors.Warning, UiColors.Error, 0.45f) with { W = 0.28f }, UiColors.Warning with { W = 0.85f }, 1.4f),
                _ => (UiColors.Warning with { W = 0.13f }, UiColors.Warning with { W = 0.45f }, 1.0f)
            };
            var fill = ImGui.GetColorU32(fillVec);
            var stroke = ImGui.GetColorU32(strokeVec);

            for (var i = 0; i < hazards.Length; i++)
            {
                ref readonly var h = ref hazards[i];
                if (h.CoopState != RadarCoopState.None)
                    continue;
                if (ClassifyHazardTimingTier(h.RemainingSec) != tier)
                    continue;

                DrawHazardGeometry(drawList, in transform, in h, fill, stroke, thickness, dashedOutline: false);
            }
        }
    }

    private static void DrawCooperativeHazardsLayer(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var hazards = snapshot.Hazards;
        var pulse = ComputePulseFactor(snapshot.NowSec);

        // 先画 TrustOwner，再画 AlertPrepare，最后画 FallbackEvade（最高视觉权重）。
        for (var pass = 1; pass <= 3; pass++)
        {
            var targetState = (RadarCoopState)pass;
            for (var i = 0; i < hazards.Length; i++)
            {
                ref readonly var h = ref hazards[i];
                if (h.CoopState != targetState)
                    continue;

                switch (targetState)
                {
                    case RadarCoopState.TrustOwner:
                    {
                        var cyanYellow = UiColors.Mix(UiColors.Warning, UiColors.Info, 0.5f);
                        var fill = ImGui.GetColorU32(cyanYellow with { W = 0.10f });
                        var stroke = ImGui.GetColorU32(cyanYellow with { W = 0.82f });
                        DrawHazardGeometry(drawList, in transform, in h, fill, stroke, 1.5f, dashedOutline: true);
                        break;
                    }
                    case RadarCoopState.AlertPrepare:
                    {
                        var alertFill = ImGui.GetColorU32(UiColors.Warning with { W = 0.16f + (0.14f * pulse) });
                        var alertStroke = ImGui.GetColorU32(UiColors.Warning with { W = 0.65f + (0.35f * pulse) });
                        DrawHazardGeometry(drawList, in transform, in h, alertFill, alertStroke, 1.8f + (1.2f * pulse), dashedOutline: false);
                        break;
                    }
                    case RadarCoopState.FallbackEvade:
                    {
                        var dangerFill = ImGui.GetColorU32(UiColors.Error with { W = 0.48f });
                        var dangerStroke = ImGui.GetColorU32(UiColors.Error with { W = 1.0f });
                        DrawHazardGeometry(drawList, in transform, in h, dangerFill, dangerStroke, 2.4f, dashedOutline: false);
                        break;
                    }
                }
            }
        }

        // v2 Channel 2：队友分配槽位归位虚线与目标槽位环。
        DrawAllyAssignedSlotLines(drawList, in transform, snapshot);

        // v2 Channel 2：动态耦合连线 [d_min, d_max] 距离带（红/绿/琥珀着色 + 形状区分）。
        DrawTetherDistanceBands(drawList, in transform, snapshot);
    }

    private static void DrawAllyAssignedSlotLines(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var allies = snapshot.Allies;
        var lineCol = ImGui.GetColorU32(UiColors.Info with { W = 0.72f });
        var ringCol = ImGui.GetColorU32(UiColors.Info with { W = 0.85f });
        var thick = MathF.Max(1f, transform.ScaleLogical(1.3f));
        var dashPx = MathF.Max(3.5f, transform.ScaleLogical(5f));
        var ringRadius = MathF.Max(2.5f, transform.ScaleLogical(3.6f));

        for (var i = 0; i < allies.Length; i++)
        {
            ref readonly var ally = ref allies[i];
            if (!ally.HasAssignedAnchor || ally.IsIncapacitated)
                continue;

            var anchorScreen = transform.WorldToScreen(ally.AssignedAnchorXZ);
            drawList.AddCircle(anchorScreen, ringRadius, ringCol, 12, thick);

            if (Vector2.DistanceSquared(ally.Position, ally.AssignedAnchorXZ) > 0.04f)
            {
                var allyScreen = transform.WorldToScreen(ally.Position);
                DrawDashedSegment(drawList, allyScreen, anchorScreen, lineCol, thick, dashPx);
            }
        }
    }

    private static void DrawTetherDistanceBands(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var links = snapshot.TetherLinks;
        if (links.Length == 0)
            return;

        var dashPx = MathF.Max(4f, transform.ScaleLogical(5.5f));
        var markR = MathF.Max(3f, transform.ScaleLogical(4.0f));
        Span<Vector2> diamond = stackalloc Vector2[4];

        for (var i = 0; i < links.Length; i++)
        {
            ref readonly var link = ref links[i];
            var a = transform.WorldToScreen(link.SourceXZ);
            var b = transform.WorldToScreen(link.TargetXZ);
            var mid = (a + b) * 0.5f;
            var colVec = ResolveTetherBandColor(link.BandStatus);
            var col = ImGui.GetColorU32(colVec with { W = 0.92f });

            switch (link.BandStatus)
            {
                case RadarTetherBandStatus.Normal:
                {
                    var thick = MathF.Max(1.2f, transform.ScaleLogical(1.9f));
                    drawList.AddLine(a, b, col, thick);
                    drawList.AddCircleFilled(mid, markR * 0.65f, col, 10);
                    break;
                }
                case RadarTetherBandStatus.Warning:
                {
                    var thick = MathF.Max(1.4f, transform.ScaleLogical(2.1f));
                    DrawDashedSegment(drawList, a, b, col, thick, dashPx);
                    diamond[0] = mid + new Vector2(0f, -markR);
                    diamond[1] = mid + new Vector2(markR, 0f);
                    diamond[2] = mid + new Vector2(0f, markR);
                    diamond[3] = mid + new Vector2(-markR, 0f);
                    drawList.AddPolyline(ref diamond[0], 4, col, ImDrawFlags.Closed, thick);
                    break;
                }
                default:
                {
                    var thick = MathF.Max(1.8f, transform.ScaleLogical(2.6f));
                    drawList.AddLine(a, b, col, thick);
                    drawList.AddLine(mid - new Vector2(markR, markR), mid + new Vector2(markR, markR), col, thick);
                    drawList.AddLine(mid + new Vector2(-markR, markR), mid + new Vector2(markR, -markR), col, thick);
                    break;
                }
            }
        }
    }

    private static void DrawHazardGeometry(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        in RadarHazardEntry h,
        uint fillColor,
        uint strokeColor,
        float logicalThickness,
        bool dashedOutline)
    {
        switch (h.Kind)
        {
            case HazardKind.Circle:
                UiRadarCanvas.DrawCircleFilled(drawList, in transform, h.Origin, h.Param1, fillColor);
                if (dashedOutline)
                    DrawDashedCircle(drawList, in transform, h.Origin, h.Param1, strokeColor, logicalThickness);
                else
                    UiRadarCanvas.DrawCircleOutline(drawList, in transform, h.Origin, h.Param1, strokeColor, logicalThickness);
                break;

            case HazardKind.Donut:
                UiRadarCanvas.DrawDonutFilled(drawList, in transform, h.Origin, h.Param2, h.Param1, fillColor);
                if (dashedOutline)
                {
                    DrawDashedCircle(drawList, in transform, h.Origin, h.Param1, strokeColor, logicalThickness);
                    if (h.Param2 > 0f)
                        DrawDashedCircle(drawList, in transform, h.Origin, h.Param2, strokeColor, logicalThickness);
                }
                else
                {
                    UiRadarCanvas.DrawDonutOutline(drawList, in transform, h.Origin, h.Param2, h.Param1, strokeColor, logicalThickness);
                }
                break;

            case HazardKind.Cone:
                UiRadarCanvas.DrawConeFilled(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, fillColor);
                if (dashedOutline)
                    DrawDashedCone(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, strokeColor, logicalThickness);
                else
                    UiRadarCanvas.DrawConeOutline(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, strokeColor, logicalThickness);
                break;

            case HazardKind.DonutSector:
                UiRadarCanvas.DrawDonutSectorFilled(drawList, in transform, h.Origin, h.FacingRadians, h.Param2, h.Param1, h.Param3, fillColor);
                if (dashedOutline)
                    DrawDashedDonutSector(drawList, in transform, h.Origin, h.FacingRadians, h.Param2, h.Param1, h.Param3, strokeColor, logicalThickness);
                else
                    UiRadarCanvas.DrawDonutSectorOutline(drawList, in transform, h.Origin, h.FacingRadians, h.Param2, h.Param1, h.Param3, strokeColor, logicalThickness);
                break;

            case HazardKind.Rect:
                UiRadarCanvas.DrawRectFilled(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, h.Param3, fillColor);
                if (dashedOutline)
                    DrawDashedRect(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, h.Param3, strokeColor, logicalThickness);
                else
                    UiRadarCanvas.DrawRectOutline(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, h.Param3, strokeColor, logicalThickness);
                break;

            case HazardKind.Cross:
                UiRadarCanvas.DrawCrossFilled(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, fillColor);
                UiRadarCanvas.DrawCrossOutline(drawList, in transform, h.Origin, h.FacingRadians, h.Param1, h.Param2, strokeColor, logicalThickness);
                break;

            case HazardKind.Capsule:
                DrawCapsuleHazard(drawList, in transform, h.Origin, h.SecondaryPoint, h.Param1, fillColor, strokeColor, logicalThickness);
                break;

            case HazardKind.KnockbackPreImage:
                DrawKnockbackPreImageHint(drawList, in transform, in h, strokeColor, logicalThickness);
                break;
        }
    }

    private static void DrawCapsuleHazard(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 start,
        Vector2 end,
        float halfWidthYalms,
        uint fillColor,
        uint strokeColor,
        float logicalThickness)
    {
        var delta = end - start;
        var len = delta.Length();
        if (len <= 1e-4f)
        {
            UiRadarCanvas.DrawCircleFilled(drawList, in transform, start, halfWidthYalms, fillColor);
            UiRadarCanvas.DrawCircleOutline(drawList, in transform, start, halfWidthYalms, strokeColor, logicalThickness);
            return;
        }

        var facing = MathF.Atan2(delta.X, delta.Y);
        UiRadarCanvas.DrawRectFilled(drawList, in transform, start, facing, len, halfWidthYalms, 0f, fillColor);
        UiRadarCanvas.DrawCircleFilled(drawList, in transform, start, halfWidthYalms, fillColor);
        UiRadarCanvas.DrawCircleFilled(drawList, in transform, end, halfWidthYalms, fillColor);
        UiRadarCanvas.DrawRectOutline(drawList, in transform, start, facing, len, halfWidthYalms, 0f, strokeColor, logicalThickness);
    }

    private static void DrawKnockbackPreImageHint(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        in RadarHazardEntry h,
        uint strokeColor,
        float logicalThickness)
    {
        // 击退解析逆像：绘制击退方向指引与安全起跳区轮廓，避免整屏红色遮挡。
        var safeStroke = ImGui.GetColorU32(UiColors.Info with { W = 0.85f });
        switch (h.KnockbackMode)
        {
            case KnockbackPreImageMode.DirectionalInCircle:
            {
                var safeCenter = h.SecondaryPoint - (h.Origin * h.Param1);
                UiRadarCanvas.DrawCircleOutline(drawList, in transform, safeCenter, h.Param2, safeStroke, logicalThickness);
                DrawWorldArrow(drawList, in transform, h.SecondaryPoint, h.SecondaryPoint + (h.Origin * MathF.Min(h.Param1, 6f)), strokeColor, logicalThickness);
                break;
            }
            case KnockbackPreImageMode.DirectionalInRect:
            {
                var safeCenter = h.SecondaryPoint - (h.Origin * h.Param1);
                UiRadarCanvas.DrawRectOutline(drawList, in transform, safeCenter, h.FacingRadians, h.Param3, h.Param2, h.Param3, safeStroke, logicalThickness);
                DrawWorldArrow(drawList, in transform, h.SecondaryPoint, h.SecondaryPoint + (h.Origin * MathF.Min(h.Param1, 6f)), strokeColor, logicalThickness);
                break;
            }
            case KnockbackPreImageMode.RadialInCircle:
            case KnockbackPreImageMode.RadialInRect:
            {
                var safeRadius = MathF.Max(1f, MathF.Min(h.Param2, h.Param3 > 0f ? h.Param3 : h.Param2) - h.Param1);
                UiRadarCanvas.DrawCircleOutline(drawList, in transform, h.Origin, safeRadius, safeStroke, logicalThickness);
                DrawWorldArrow(drawList, in transform, h.Origin, h.Origin + new Vector2(0f, -MathF.Min(h.Param1, 5f)), strokeColor, logicalThickness);
                DrawWorldArrow(drawList, in transform, h.Origin, h.Origin + new Vector2(0f, MathF.Min(h.Param1, 5f)), strokeColor, logicalThickness);
                DrawWorldArrow(drawList, in transform, h.Origin, h.Origin + new Vector2(-MathF.Min(h.Param1, 5f), 0f), strokeColor, logicalThickness);
                DrawWorldArrow(drawList, in transform, h.Origin, h.Origin + new Vector2(MathF.Min(h.Param1, 5f), 0f), strokeColor, logicalThickness);
                break;
            }
        }
    }

    private static void DrawPlanAndIntentLayer(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var plan = snapshot.Plan;

        // 1. 近战期望身位扇区（依附 Boss 目标圈）。
        if (plan.DesiredPositional != RadarPositionalSector.None && snapshot.Boss.HasBoss && !snapshot.Boss.IsOmnidirectional)
        {
            var boss = snapshot.Boss;
            DrawDesiredPositionalSector(drawList, in transform, in boss, plan.DesiredPositional);
        }

        // 2. 规划路径折线（L1/L2 最终折线）。
        if (snapshot.PathPoints.Length >= 2)
        {
            var pathColor = ImGui.GetColorU32(plan.IsUrgentEvade ? UiColors.Warning : UiColors.Accent());
            UiRadarCanvas.DrawWorldPath(drawList, in transform, snapshot.PathPoints, pathColor, 2.2f);
        }

        // 3. SIPP 原地等待环。
        if (plan.HasSippWait)
        {
            var waitScreen = transform.WorldToScreen(plan.SippWaitPoint);
            var pulse = ComputePulseFactor(snapshot.NowSec);
            var ringRadius = transform.ScaleLogical(7f + (2f * pulse));
            var waitColor = ImGui.GetColorU32(UiColors.Info);
            var waitGlow = ImGui.GetColorU32(UiColors.Info with { W = 0.25f });
            drawList.AddCircleFilled(waitScreen, ringRadius, waitGlow, 20);
            drawList.AddCircle(waitScreen, ringRadius, waitColor, 20, MathF.Max(1.2f, transform.ScaleLogical(1.8f)));
            // 迷你时钟指针标识等待意图（不仅靠颜色）。
            var thick = MathF.Max(1f, transform.ScaleLogical(1.4f));
            drawList.AddLine(waitScreen, waitScreen + new Vector2(0f, -ringRadius * 0.65f), waitColor, thick);
            drawList.AddLine(waitScreen, waitScreen + new Vector2(ringRadius * 0.45f, 0f), waitColor, thick);
        }

        // 4. 最终安全目标锚点。
        if (plan.HasTargetPoint && plan.NeedsMove)
        {
            var targetScreen = transform.WorldToScreen(plan.TargetPoint);
            var r = transform.ScaleLogical(6f);
            var anchorColor = ImGui.GetColorU32(UiColors.Success);
            var thick = MathF.Max(1.2f, transform.ScaleLogical(1.8f));
            drawList.AddCircle(targetScreen, r, anchorColor, 16, thick);
            drawList.AddLine(targetScreen - new Vector2(r * 1.4f, 0f), targetScreen + new Vector2(r * 1.4f, 0f), anchorColor, thick * 0.85f);
            drawList.AddLine(targetScreen - new Vector2(0f, r * 1.4f), targetScreen + new Vector2(0f, r * 1.4f), anchorColor, thick * 0.85f);
            drawList.AddCircleFilled(targetScreen, transform.ScaleLogical(2.2f), anchorColor, 12);
        }

        // 5. 滑步微移建议箭头。
        if (plan.SlidecastDirection.LengthSquared() > 1e-4f)
        {
            var dir = Vector2.Normalize(plan.SlidecastDirection);
            var arrowColor = ImGui.GetColorU32(UiColors.Highlight);
            DrawWorldArrow(drawList, in transform, snapshot.SelfPosition, snapshot.SelfPosition + (dir * 2.5f), arrowColor, 2.0f);
        }

        // 6. v2 多阶段路径编号徽章（1 → 2 → 3，栈上 Utf8.TryWrite 零分配）。
        DrawStageWaypoints(drawList, in transform, snapshot);

        // 7. v2 Return 回返锚点标记。
        if (plan.HasReturnAnchor)
            DrawReturnAnchorMarker(drawList, in transform, plan.ReturnAnchorPoint);

        // 8. v2 冲刺触发点图标。
        if (plan.HasSprintTrigger)
            DrawSprintTriggerIcon(drawList, in transform, plan.SprintTriggerPoint);

        // 9. v3 黑板持久空间地标（如 NL-1 / NL-2 / NL-3 彩色标圆与 ASCII 标签，栈上零分配）。
        DrawLandmarks(drawList, in transform, snapshot);
    }

    private static void DrawLandmarks(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var landmarks = snapshot.Landmarks;
        if (landmarks.Length == 0)
            return;

        var defaultRingCol = ImGui.GetColorU32(UiColors.Highlight with { W = 0.92f });
        var defaultFillCol = ImGui.GetColorU32(UiColors.Highlight with { W = 0.20f });
        var labelBgCol = ImGui.GetColorU32(UiColors.IslandSurface with { W = 0.85f });
        var labelTextCol = ImGui.GetColorU32(UiColors.TextPrimary);
        var strokeThick = MathF.Max(1.2f, transform.ScaleLogical(1.6f));
        var dotR = MathF.Max(2.5f, transform.ScaleLogical(3.2f));
        var labelPadX = MathF.Max(2f, transform.ScaleLogical(3f));
        var labelPadY = MathF.Max(1f, transform.ScaleLogical(1.5f));
        var labelRounding = transform.ScaleLogical(2.5f);
        Span<byte> labelUtf8 = stackalloc byte[32];

        for (var i = 0; i < landmarks.Length; i++)
        {
            ref readonly var lm = ref landmarks[i];
            var ringCol = lm.ColorRgba != 0u ? lm.ColorRgba : defaultRingCol;
            var fillCol = lm.ColorRgba != 0u
                ? (lm.ColorRgba & 0x00FF_FFFFu) | 0x3800_0000u
                : defaultFillCol;

            // Kind 3 = LineLink
            if (lm.Kind == 3)
            {
                var p0 = transform.WorldToScreen(lm.PosXZ);
                var p1 = transform.WorldToScreen(lm.SecondaryXZ);
                drawList.AddLine(p0, p1, ringCol, strokeThick);
            }
            else if (lm.Kind != 2)
            {
                var radius = lm.RadiusYalms > 0.1f ? lm.RadiusYalms : 1.5f;
                UiRadarCanvas.DrawCircleFilled(drawList, in transform, lm.PosXZ, radius, fillCol);
                UiRadarCanvas.DrawCircleOutline(drawList, in transform, lm.PosXZ, radius, ringCol, 1.5f);
                var center = transform.WorldToScreen(lm.PosXZ);
                drawList.AddCircleFilled(center, dotR, ringCol, 12);
            }

            if (!string.IsNullOrEmpty(lm.Label)
                && Utf8.FromUtf16(lm.Label, labelUtf8, out _, out var written) == System.Buffers.OperationStatus.Done
                && written > 0)
            {
                var slice = labelUtf8[..written];
                var center = transform.WorldToScreen(lm.PosXZ);
                var textSize = ImGui.CalcTextSize(slice);
                var textPos = new Vector2(
                    MathF.Round(center.X - (textSize.X * 0.5f)),
                    MathF.Round(center.Y - textSize.Y - transform.ScaleLogical(5f)));
                drawList.AddRectFilled(
                    new Vector2(textPos.X - labelPadX, textPos.Y - labelPadY),
                    new Vector2(textPos.X + textSize.X + labelPadX, textPos.Y + textSize.Y + labelPadY),
                    labelBgCol,
                    labelRounding);
                drawList.AddText(textPos, labelTextCol, slice);
            }
        }
    }

    private static void DrawStageWaypoints(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        var waypoints = snapshot.StageWaypoints;
        if (waypoints.Length == 0)
            return;

        var accent = UiColors.Accent();
        var linkCol = ImGui.GetColorU32(accent with { W = 0.78f });
        var fillCol = ImGui.GetColorU32(UiColors.IslandSurface with { W = 0.92f });
        var textCol = ImGui.GetColorU32(UiColors.TextPrimary);
        var lineThick = MathF.Max(1.2f, transform.ScaleLogical(1.8f));
        var badgeR = MathF.Max(6.5f, transform.ScaleLogical(8.0f));
        var ringThick = MathF.Max(1.2f, transform.ScaleLogical(1.6f));

        // 连接多阶段顺序路径 1 → 2 → 3。
        for (var i = 1; i < waypoints.Length; i++)
        {
            var p0 = transform.WorldToScreen(waypoints[i - 1].Position);
            var p1 = transform.WorldToScreen(waypoints[i].Position);
            drawList.AddLine(p0, p1, linkCol, lineThick);
        }

        Span<byte> numUtf8 = stackalloc byte[8];
        for (var i = 0; i < waypoints.Length; i++)
        {
            ref readonly var wp = ref waypoints[i];
            var center = transform.WorldToScreen(wp.Position);
            var borderCol = ImGui.GetColorU32(wp.IsReturnAnchor ? UiColors.Info : accent);

            drawList.AddCircleFilled(center, badgeR, fillCol, 18);
            drawList.AddCircle(center, badgeR, borderCol, 18, ringThick);

            var displayNum = wp.StageIndex + 1;
            if (Utf8.TryWrite(numUtf8, $"{displayNum}", out var written) && written > 0)
            {
                var slice = numUtf8[..written];
                var textSize = ImGui.CalcTextSize(slice);
                var textPos = new Vector2(
                    MathF.Round(center.X - (textSize.X * 0.5f)),
                    MathF.Round(center.Y - (textSize.Y * 0.5f)));
                drawList.AddText(textPos, textCol, slice);
            }
        }
    }

    private static void DrawReturnAnchorMarker(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldPoint)
    {
        var center = transform.WorldToScreen(worldPoint);
        var r = MathF.Max(5f, transform.ScaleLogical(7.0f));
        var infoCol = ImGui.GetColorU32(UiColors.Info);
        var fillCol = ImGui.GetColorU32(UiColors.Info with { W = 0.22f });
        var thick = MathF.Max(1.2f, transform.ScaleLogical(1.6f));

        Span<Vector2> diamond = stackalloc Vector2[4];
        diamond[0] = center + new Vector2(0f, -r);
        diamond[1] = center + new Vector2(r, 0f);
        diamond[2] = center + new Vector2(0f, r);
        diamond[3] = center + new Vector2(-r, 0f);
        drawList.AddConvexPolyFilled(ref diamond[0], 4, fillCol);
        drawList.AddPolyline(ref diamond[0], 4, infoCol, ImDrawFlags.Closed, thick);
        drawList.AddCircle(center, r * 1.35f, ImGui.GetColorU32(UiColors.Info with { W = 0.55f }), 18, thick * 0.8f);
    }

    private static void DrawSprintTriggerIcon(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldPoint)
    {
        var center = transform.WorldToScreen(worldPoint);
        var r = MathF.Max(5.5f, transform.ScaleLogical(7.2f));
        var glowCol = ImGui.GetColorU32(UiColors.Warning with { W = 0.24f });
        var strokeCol = ImGui.GetColorU32(UiColors.Warning);
        var thick = MathF.Max(1.3f, transform.ScaleLogical(1.7f));

        drawList.AddCircleFilled(center, r, glowCol, 16);
        drawList.AddCircle(center, r, strokeCol, 16, thick * 0.85f);

        // 双右尖括号（>>）形态标识冲刺触发点，避免纯靠颜色辨识。
        var dx = r * 0.34f;
        var dy = r * 0.42f;
        var xL = center.X - (dx * 0.9f);
        var xR = center.X + (dx * 0.25f);
        drawList.AddLine(new Vector2(xL - dx * 0.5f, center.Y - dy), new Vector2(xL + dx * 0.5f, center.Y), strokeCol, thick);
        drawList.AddLine(new Vector2(xL + dx * 0.5f, center.Y), new Vector2(xL - dx * 0.5f, center.Y + dy), strokeCol, thick);
        drawList.AddLine(new Vector2(xR - dx * 0.5f, center.Y - dy), new Vector2(xR + dx * 0.5f, center.Y), strokeCol, thick);
        drawList.AddLine(new Vector2(xR + dx * 0.5f, center.Y), new Vector2(xR - dx * 0.5f, center.Y + dy), strokeCol, thick);
    }

    private static void DrawDesiredPositionalSector(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        in RadarBossEntry boss,
        RadarPositionalSector sector)
    {
        var inner = MathF.Max(0.5f, boss.HitboxRadiusYalms);
        var outer = inner + 2.5f;
        const float halfAngle = MathF.PI * 0.25f;
        var fill = ImGui.GetColorU32(UiColors.PositionalAttackRange with { W = 0.22f });
        var stroke = ImGui.GetColorU32(UiColors.PositionalAttackRange with { W = 0.78f });

        switch (sector)
        {
            case RadarPositionalSector.Rear:
            {
                var rearFacing = boss.FacingRadians + MathF.PI;
                UiRadarCanvas.DrawDonutSectorFilled(drawList, in transform, boss.Position, rearFacing, inner, outer, halfAngle, fill);
                UiRadarCanvas.DrawDonutSectorOutline(drawList, in transform, boss.Position, rearFacing, inner, outer, halfAngle, stroke, 1.3f);
                break;
            }
            case RadarPositionalSector.Flank:
            {
                var leftFacing = boss.FacingRadians + (MathF.PI * 0.5f);
                var rightFacing = boss.FacingRadians - (MathF.PI * 0.5f);
                UiRadarCanvas.DrawDonutSectorFilled(drawList, in transform, boss.Position, leftFacing, inner, outer, halfAngle, fill);
                UiRadarCanvas.DrawDonutSectorOutline(drawList, in transform, boss.Position, leftFacing, inner, outer, halfAngle, stroke, 1.3f);
                UiRadarCanvas.DrawDonutSectorFilled(drawList, in transform, boss.Position, rightFacing, inner, outer, halfAngle, fill);
                UiRadarCanvas.DrawDonutSectorOutline(drawList, in transform, boss.Position, rightFacing, inner, outer, halfAngle, stroke, 1.3f);
                break;
            }
            case RadarPositionalSector.Front:
                UiRadarCanvas.DrawDonutSectorFilled(drawList, in transform, boss.Position, boss.FacingRadians, inner, outer, halfAngle, fill);
                UiRadarCanvas.DrawDonutSectorOutline(drawList, in transform, boss.Position, boss.FacingRadians, inner, outer, halfAngle, stroke, 1.3f);
                break;
        }
    }

    private static void DrawEntitiesLayer(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        RadarRenderSnapshot snapshot)
    {
        // 1. Boss 目标圈与面向。
        if (snapshot.Boss.HasBoss)
        {
            var boss = snapshot.Boss;
            var bossFill = ImGui.GetColorU32(UiColors.Error with { W = 0.14f });
            var bossStroke = ImGui.GetColorU32(UiColors.Error with { W = 0.85f });
            if (boss.HitboxRadiusYalms > 0.1f)
            {
                UiRadarCanvas.DrawCircleFilled(drawList, in transform, boss.Position, boss.HitboxRadiusYalms, bossFill);
                UiRadarCanvas.DrawCircleOutline(drawList, in transform, boss.Position, boss.HitboxRadiusYalms, bossStroke, 1.6f);
            }

            UiRadarCanvas.DrawEntityWithFacing(
                drawList,
                in transform,
                boss.Position,
                boss.FacingRadians,
                logicalRadius: 5.5f,
                fillColor: ImGui.GetColorU32(UiColors.Error),
                outlineColor: ImGui.GetColorU32(UiColors.TextPrimary),
                logicalOutlineThickness: 1.2f);
        }

        // 2. 队友实体（5 级优先分色，从低优先到高优先绘制确保引导者置顶）。
        var allies = snapshot.Allies;
        Span<Vector2> diamond = stackalloc Vector2[4];
        for (var level = 4; level >= 0; level--)
        {
            var colorVec = ResolveAllyPriorityColor((byte)level);
            var fillCol = ImGui.GetColorU32(colorVec);
            var outlineCol = ImGui.GetColorU32(level == 0 ? UiColors.TextPrimary : UiColors.IslandSurface);

            for (var i = 0; i < allies.Length; i++)
            {
                ref readonly var ally = ref allies[i];
                if (ally.ResolvePriorityLevel() != level)
                    continue;

                var screenPos = transform.WorldToScreen(ally.Position);
                var radiusPx = MathF.Max(2f, transform.ScaleLogical(level == 0 ? 4.8f : 3.8f));

                if (ally.IsIncapacitated)
                {
                    var thick = MathF.Max(1.2f, transform.ScaleLogical(1.5f));
                    drawList.AddLine(screenPos - new Vector2(radiusPx, radiusPx), screenPos + new Vector2(radiusPx, radiusPx), fillCol, thick);
                    drawList.AddLine(screenPos + new Vector2(-radiusPx, radiusPx), screenPos + new Vector2(radiusPx, -radiusPx), fillCol, thick);
                    continue;
                }

                if (ally.IsMechanicOwner)
                    drawList.AddCircle(screenPos, radiusPx * 1.85f, ImGui.GetColorU32(UiColors.Warning with { W = 0.85f }), 16, MathF.Max(1.2f, transform.ScaleLogical(1.5f)));

                if (ally.IsNpcBuddy)
                {
                    // 亲信 NPC 用菱形区分真人队友（不仅靠颜色）。
                    diamond[0] = screenPos + new Vector2(0f, -radiusPx * 1.15f);
                    diamond[1] = screenPos + new Vector2(radiusPx * 1.15f, 0f);
                    diamond[2] = screenPos + new Vector2(0f, radiusPx * 1.15f);
                    diamond[3] = screenPos + new Vector2(-radiusPx * 1.15f, 0f);
                    drawList.AddConvexPolyFilled(ref diamond[0], 4, fillCol);
                    drawList.AddPolyline(ref diamond[0], 4, outlineCol, ImDrawFlags.Closed, MathF.Max(1f, transform.ScaleLogical(1.1f)));
                }
                else
                {
                    UiRadarCanvas.DrawEntityWithFacing(
                        drawList,
                        in transform,
                        ally.Position,
                        ally.FacingRadians,
                        logicalRadius: level == 0 ? 4.8f : 3.8f,
                        fillColor: fillCol,
                        outlineColor: outlineCol,
                        logicalOutlineThickness: 1.1f);
                }
            }
        }

        // 3. 玩家自身朝向锥与高亮核心。
        var accent = UiColors.Accent();
        UiRadarCanvas.DrawConeFilled(
            drawList,
            in transform,
            snapshot.SelfPosition,
            snapshot.SelfFacingRadians,
            radiusYalms: 2.6f,
            halfAngleRadians: MathF.PI / 6f,
            fillColor: ImGui.GetColorU32(accent with { W = 0.24f }),
            arcSegments: 10);

        UiRadarCanvas.DrawEntityWithFacing(
            drawList,
            in transform,
            snapshot.SelfPosition,
            snapshot.SelfFacingRadians,
            logicalRadius: 5.2f,
            fillColor: ImGui.GetColorU32(accent),
            outlineColor: ImGui.GetColorU32(UiColors.TextPrimary),
            logicalOutlineThickness: 1.6f);
    }

    /// <summary>
    /// 克制的 3D 世界贴地投影：仅投影「最终安全落点标记」与「紧急撤离指引线」两项，绝不每帧投影全量 AOE。
    /// </summary>
    private static void Draw3DProjection(
        ImDrawListPtr drawList,
        Vector2 viewportOrigin,
        float scale,
        in WorldProjection projection,
        RadarRenderSnapshot snapshot)
    {
        if (drawList.IsNull)
            return;

        var plan = snapshot.Plan;
        if (!plan.HasTargetPoint || !plan.NeedsMove)
            return;

        var targetWorld = new Vector3(plan.TargetPoint.X, plan.TargetPointY, plan.TargetPoint.Y);
        var shadow = ImGui.GetColorU32(UiColors.ProgressTrack with { W = 0.85f });
        var targetCol = ImGui.GetColorU32(UiColors.Success);

        // 1. 最终安全落点标记（贴地小圆环 + 中心点）。
        Span<Vector2> ring = stackalloc Vector2[GroundRingSegments + 1];
        var ringCount = 0;
        const float markerRadiusYalms = 0.55f;
        for (var i = 0; i <= GroundRingSegments; i++)
        {
            var angle = MathF.Tau * (i % GroundRingSegments) / GroundRingSegments;
            var (sin, cos) = MathF.SinCos(angle);
            var sample = new Vector3(targetWorld.X + (sin * markerRadiusYalms), targetWorld.Y, targetWorld.Z + (cos * markerRadiusYalms));
            if (projection.TryProject(sample, out var screenPt, out _))
            {
                ring[ringCount++] = screenPt + viewportOrigin;
            }
            else
            {
                Flush3DPolyline(drawList, ring[..ringCount], shadow, targetCol, 2.0f, scale);
                ringCount = 0;
            }
        }

        Flush3DPolyline(drawList, ring[..ringCount], shadow, targetCol, 2.0f, scale);

        if (projection.TryProject(targetWorld, out var targetScreen))
        {
            var pt = targetScreen + viewportOrigin;
            drawList.AddCircleFilled(pt, 4.5f * scale, shadow, 12);
            drawList.AddCircleFilled(pt, 3.0f * scale, targetCol, 12);
        }

        // 2. 紧急撤离指引线（仅在紧急撤离或 L1/L2 多波次穿行时绘制）。
        var showUrgentLine = plan.IsUrgentEvade
            || snapshot.Stats.Tier is SolveTier.L1CoarseSipp or SolveTier.L2AnalyticRefined;
        if (!showUrgentLine)
            return;

        var selfWorld = new Vector3(snapshot.SelfPosition.X, snapshot.SelfPositionY, snapshot.SelfPosition.Y);
        if (projection.TryProject(selfWorld, out var selfPt, out _)
            && projection.TryProject(targetWorld, out var destPt, out _))
        {
            var a = selfPt + viewportOrigin;
            var b = destPt + viewportOrigin;
            var lineCol = ImGui.GetColorU32(plan.IsUrgentEvade ? UiColors.Warning : UiColors.Accent());
            drawList.AddLine(a, b, shadow, 4.0f * scale);
            drawList.AddLine(a, b, lineCol, 2.2f * scale);

            var dir = b - a;
            var len = dir.Length();
            if (len > 12f * scale)
            {
                dir /= len;
                var perp = new Vector2(-dir.Y, dir.X);
                var headLen = 9f * scale;
                var headW = 4.5f * scale;
                var p1 = b - (dir * headLen) + (perp * headW);
                var p2 = b - (dir * headLen) - (perp * headW);
                drawList.AddTriangleFilled(b, p1, p2, lineCol);
            }
        }
    }

    private static void Flush3DPolyline(
        ImDrawListPtr drawList,
        Span<Vector2> points,
        uint shadow,
        uint color,
        float logicalThickness,
        float scale)
    {
        if (points.Length < 2)
            return;

        drawList.AddPolyline(ref points[0], points.Length, shadow, ImDrawFlags.None, (logicalThickness + 2f) * scale);
        drawList.AddPolyline(ref points[0], points.Length, color, ImDrawFlags.None, logicalThickness * scale);
    }

    private void DrawHeaderBar(RadarRenderSnapshot snapshot, RadarOrientationMode orientation)
    {
        var stats = snapshot.Stats;
        var plan = snapshot.Plan;
        var tierTag = stats.Tier switch
        {
            SolveTier.L0Stay => "L0",
            SolveTier.L0Analytic => "L0+",
            SolveTier.L1CoarseSipp => "L1",
            SolveTier.L2AnalyticRefined => "L2",
            SolveTier.Unavoidable => "!",
            _ => "--"
        };

        var modeText = stats.PartyMode == PartyPlayMode.NpcTrustMode
            ? ResolveLoc(TrustRadarLocKeys.ModeNpc, "NPC")
            : ResolveLoc(TrustRadarLocKeys.ModeParty, "Party");

        var orientText = orientation == RadarOrientationMode.CameraUp
            ? ResolveLoc(TrustRadarLocKeys.OrientationCamera, "Cam")
            : ResolveLoc(TrustRadarLocKeys.OrientationNorth, "N");

        // 零堆分配栈上 UTF-8 状态条第一行："[L2] 142us | NPC | N" + 冲刺状态标签。
        Span<byte> utf8 = stackalloc byte[128];
        if (Utf8.TryWrite(utf8, $"[{tierTag}] {stats.ElapsedMicroseconds}us | {modeText} | {orientText}", out var written)
            && written > 0)
        {
            ImGui.TextUnformatted(utf8[..written]);
        }

        // 冲刺状态标签：Active / Reserved(63s) / Ready / CD XXs。
        Vector4 sprintCol;
        int sprintWritten;
        if (plan.SprintBuffRemainingSec > 0.05f)
        {
            sprintCol = UiColors.Success;
            var activeText = ResolveLoc(TrustRadarLocKeys.SprintActive, "Active");
            Utf8.TryWrite(utf8, $"| {activeText}", out sprintWritten);
        }
        else if (plan.SprintReservedByTimeline)
        {
            sprintCol = UiColors.Warning;
            var reservedText = ResolveLoc(TrustRadarLocKeys.SprintReserved, "Reserved(63s)");
            Utf8.TryWrite(utf8, $"| {reservedText}", out sprintWritten);
        }
        else if (plan.SprintCooldownSec <= 0.05f)
        {
            sprintCol = UiColors.Info;
            var readyText = ResolveLoc(TrustRadarLocKeys.SprintReady, "Ready");
            Utf8.TryWrite(utf8, $"| {readyText}", out sprintWritten);
        }
        else
        {
            sprintCol = UiColors.TextMuted();
            var cdSec = (int)MathF.Ceiling(plan.SprintCooldownSec);
            Utf8.TryWrite(utf8, $"| CD {cdSec}s", out sprintWritten);
        }

        if (sprintWritten > 0)
        {
            UiLayout.SameLine();
            using (UiColors.Push(ImGuiCol.Text, sprintCol))
                ImGui.TextUnformatted(utf8[..sprintWritten]);
        }

        // v2 顶栏第二行遥测："Async X.Xms | Lag XXX/150ms"（>130ms 琥珀、>150ms 高亮 + Guard 标识）。
        if (stats.AsyncSolverActive || stats.AsyncComputeMicroseconds > 0 || stats.SnapshotStalenessMs > 0 || stats.GuardFallbackActive)
        {
            var asyncMs = stats.AsyncComputeMicroseconds * 0.001f;
            var lagMs = stats.SnapshotStalenessMs > 0
                ? (float)stats.SnapshotStalenessMs
                : (stats.GuardFallbackActive ? stats.EffectiveLatencyMs : 0f);
            var lagLevel = ClassifyLatencyTelemetryLevel(lagMs, stats.GuardFallbackActive);
            var lagColor = lagLevel switch
            {
                2 => UiColors.Error,
                1 => UiColors.Warning,
                _ => UiColors.TextMuted()
            };

            var lagInt = (long)MathF.Round(MathF.Max(0f, lagMs));
            var capInt = (long)MathF.Round(LatencyBudgetModel.MaxNetworkRttMs);
            var ok = stats.GuardFallbackActive
                ? Utf8.TryWrite(utf8, $"Async {asyncMs:0.0}ms | Lag {lagInt}/{capInt}ms [{ResolveLoc(TrustRadarLocKeys.GuardActive, "Guard")}]", out written)
                : Utf8.TryWrite(utf8, $"Async {asyncMs:0.0}ms | Lag {lagInt}/{capInt}ms", out written);
            if (ok && written > 0)
            {
                using (UiColors.Push(ImGuiCol.Text, lagColor))
                    ImGui.TextUnformatted(utf8[..written]);
            }
        }

        // v3 轻量机制状态机 / 流式流程节点遥测（零分配栈编码）。
        var hasPhase = !string.IsNullOrEmpty(snapshot.EncounterPhaseId);
        var hasState = !string.IsNullOrEmpty(snapshot.EncounterStateName);
        var hasFlowNode = !string.IsNullOrEmpty(snapshot.FlowNodeId);
        if (hasPhase || hasState || hasFlowNode)
        {
            var wroteTelemetry = false;
            var telWritten = 0;
            if (hasPhase && hasState)
                wroteTelemetry = Utf8.TryWrite(utf8, $"{snapshot.EncounterPhaseId} / {snapshot.EncounterStateName}", out telWritten);
            else if (hasPhase)
                wroteTelemetry = Utf8.TryWrite(utf8, $"{snapshot.EncounterPhaseId}", out telWritten);
            else if (hasState)
                wroteTelemetry = Utf8.TryWrite(utf8, $"{snapshot.EncounterStateName}", out telWritten);
            else if (hasFlowNode)
                wroteTelemetry = Utf8.TryWrite(utf8, $"Flow: {snapshot.FlowNodeId}", out telWritten);

            if (wroteTelemetry && telWritten > 0)
            {
                using (UiColors.Push(ImGuiCol.Text, UiColors.Info))
                    ImGui.TextUnformatted(utf8[..telWritten]);
            }
        }
    }

    private string ResolveWindowTitle()
    {
        var baseTitle = ResolveLoc(TrustRadarLocKeys.WindowTitle, "Tactical Radar");
        if (!string.Equals(baseTitle, _cachedTitleBase, StringComparison.Ordinal))
        {
            _cachedTitleBase = baseTitle;
            _cachedWindowTitle = $"{baseTitle}###ae4_trust_radar";
        }

        return _cachedWindowTitle;
    }

    private string ResolveLoc(string key, string fallbackAscii)
    {
        if (_localization is null)
            return fallbackAscii;

        var translated = _localization.Translate(key);
        return string.IsNullOrEmpty(translated) || string.Equals(translated, key, StringComparison.Ordinal)
            ? fallbackAscii
            : translated;
    }

    private static void DrawWorldArrow(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldFrom,
        Vector2 worldTo,
        uint color,
        float logicalThickness)
    {
        var a = transform.WorldToScreen(worldFrom);
        var b = transform.WorldToScreen(worldTo);
        var thick = MathF.Max(1f, transform.ScaleLogical(logicalThickness));
        drawList.AddLine(a, b, color, thick);

        var dir = b - a;
        var len = dir.Length();
        if (len <= 1e-3f)
            return;

        dir /= len;
        var perp = new Vector2(-dir.Y, dir.X);
        var headLen = transform.ScaleLogical(6.5f);
        var headW = transform.ScaleLogical(3.6f);
        drawList.AddTriangleFilled(b, b - (dir * headLen) + (perp * headW), b - (dir * headLen) - (perp * headW), color);
    }

    private static void DrawDashedCircle(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldCenter,
        float radiusYalms,
        uint strokeColor,
        float logicalThickness)
    {
        if (!transform.IsWorldCircleVisible(worldCenter, radiusYalms))
            return;

        Span<Vector2> pts = stackalloc Vector2[UiRadarCanvas.MaxCircleSegments];
        var count = UiRadarCanvas.SampleCircle(in transform, worldCenter, radiusYalms, pts);
        DrawDashedClosedPolygon(drawList, pts[..count], strokeColor, MathF.Max(1f, transform.ScaleLogical(logicalThickness)));
    }

    private static void DrawDashedCone(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldOrigin,
        float facingRadians,
        float radiusYalms,
        float halfAngleRadians,
        uint strokeColor,
        float logicalThickness)
    {
        if (!transform.IsWorldCircleVisible(worldOrigin, radiusYalms))
            return;

        Span<Vector2> pts = stackalloc Vector2[UiRadarCanvas.MaxCircleSegments + 2];
        var count = UiRadarCanvas.SampleCone(in transform, worldOrigin, facingRadians, radiusYalms, halfAngleRadians, pts);
        DrawDashedClosedPolygon(drawList, pts[..count], strokeColor, MathF.Max(1f, transform.ScaleLogical(logicalThickness)));
    }

    private static void DrawDashedDonutSector(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldOrigin,
        float facingRadians,
        float innerRadiusYalms,
        float outerRadiusYalms,
        float halfAngleRadians,
        uint strokeColor,
        float logicalThickness)
    {
        if (!transform.IsWorldCircleVisible(worldOrigin, outerRadiusYalms))
            return;

        Span<Vector2> pts = stackalloc Vector2[(UiRadarCanvas.MaxCircleSegments + 1) * 2];
        var count = UiRadarCanvas.SampleDonutSector(in transform, worldOrigin, facingRadians, innerRadiusYalms, outerRadiusYalms, halfAngleRadians, pts);
        DrawDashedClosedPolygon(drawList, pts[..count], strokeColor, MathF.Max(1f, transform.ScaleLogical(logicalThickness)));
    }

    private static void DrawDashedRect(
        ImDrawListPtr drawList,
        in RadarCanvasTransform transform,
        Vector2 worldOrigin,
        float facingRadians,
        float lengthYalms,
        float halfWidthYalms,
        float backLengthYalms,
        uint strokeColor,
        float logicalThickness)
    {
        Span<Vector2> pts = stackalloc Vector2[4];
        var count = UiRadarCanvas.SampleRect(in transform, worldOrigin, facingRadians, lengthYalms, halfWidthYalms, backLengthYalms, pts);
        if (count == 4)
            DrawDashedClosedPolygon(drawList, pts, strokeColor, MathF.Max(1f, transform.ScaleLogical(logicalThickness)), dashPx: MathF.Max(4f, transform.ScaleLogical(6f)));
    }

    private static void DrawDashedSegment(
        ImDrawListPtr drawList,
        Vector2 a,
        Vector2 b,
        uint color,
        float thickness,
        float dashPx = 6f)
    {
        var delta = b - a;
        var len = delta.Length();
        if (len < 1f)
            return;

        var gapPx = dashPx * 0.65f;
        var stride = dashPx + gapPx;
        var dir = delta / len;
        var pos = 0f;
        while (pos < len)
        {
            var end = MathF.Min(pos + dashPx, len);
            drawList.AddLine(a + (dir * pos), a + (dir * end), color, thickness);
            pos += stride;
        }
    }

    private static void DrawDashedClosedPolygon(
        ImDrawListPtr drawList,
        ReadOnlySpan<Vector2> polygon,
        uint color,
        float thickness,
        float dashPx = 6f)
    {
        if (polygon.Length < 3)
            return;

        var gapPx = dashPx * 0.65f;
        var stride = dashPx + gapPx;

        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            var delta = b - a;
            var len = delta.Length();
            if (len < 1f)
                continue;

            var dir = delta / len;
            var pos = 0f;
            while (pos < len)
            {
                var end = MathF.Min(pos + dashPx, len);
                drawList.AddLine(a + (dir * pos), a + (dir * end), color, thickness);
                pos += stride;
            }
        }
    }
}
