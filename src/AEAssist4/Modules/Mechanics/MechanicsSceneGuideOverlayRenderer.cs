using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.Mechanics;

/// <summary>
/// 3D 场景安全点引导浮层：在 ImGui 背景绘制层上经 <see cref="WorldDraw3D"/> 绘制带近平面裁剪与深色描边的
/// 当段紧迫度引导折线（支持读条待机预告与拐点圆点/等待菱形/倒计时标签）、后续多段虚线预告路径以及
/// 4 态免疫门控的 FFXIV 风格贴地击退/吸引人字纹与落点安全标记（不拦截鼠标、严格零每帧堆分配）。
/// </summary>
[Service(typeof(IUiOverlayRenderer))]
public sealed class MechanicsSceneGuideOverlayRenderer : IUiOverlayRenderer
{
    private const float KnockbackDisplayHorizonSec = 8.0f;
    private const float KnockbackSimultaneousWindowSec = 0.5f;
    private const float CountdownDisplayThresholdSec = 3.0f;

    // 后续前瞻虚线采用柔和冷青蓝，与当段绿→琥珀→珊瑚红实线明确区分层级。
    private static readonly Vector4 FutureSkyCyan = new(0x7D / 255f, 0xD3 / 255f, 0xFC / 255f, 0.60f);
    private static readonly Vector4 FutureSkyCyanRing = new(0x7D / 255f, 0xD3 / 255f, 0xFC / 255f, 0.72f);

    // 击退/吸引人字纹色板：安全暖黄、即将过期琥珀橙、不可免疫深橙、危险落点珊瑚红。
    private static readonly Vector4 KbSafeBase = new(0xFB / 255f, 0xBF / 255f, 0x24 / 255f, 0.90f);
    private static readonly Vector4 KbSafeHighlight = new(0xFE / 255f, 0xF0 / 255f, 0x8A / 255f, 1.00f);
    private static readonly Vector4 KbExpiringBase = new(0xF5 / 255f, 0x9E / 255f, 0x0B / 255f, 0.90f);
    private static readonly Vector4 KbExpiringHighlight = new(0xFD / 255f, 0xE6 / 255f, 0x8A / 255f, 1.00f);
    private static readonly Vector4 KbUnblockableBase = new(0xEA / 255f, 0x58 / 255f, 0x0C / 255f, 0.94f);
    private static readonly Vector4 KbUnblockableHighlight = new(0xFD / 255f, 0xBA / 255f, 0x74 / 255f, 1.00f);
    private static readonly Vector4 KbDangerBase = new(0xF9 / 255f, 0x73 / 255f, 0x16 / 255f, 0.92f);
    private static readonly Vector4 KbDangerHighlight = new(0xFB / 255f, 0x71 / 255f, 0x85 / 255f, 1.00f);
    private static readonly Vector4 KbDangerCoral = new(0xFB / 255f, 0x71 / 255f, 0x85 / 255f, 0.95f);

    private readonly ICombatRoutineService _combat;
    private readonly Configuration _configuration;
    private readonly IMemApiWorldProjection? _worldProjection;
    private readonly IMechanicsRadarStateSource _stateSource;

    /// <summary>构造 3D 场景引导浮层渲染器。</summary>
    public MechanicsSceneGuideOverlayRenderer(
        ICombatRoutineService combat,
        Configuration configuration,
        IMemApiWorldProjection? worldProjection = null,
        IMechanicsRadarStateSource? stateSource = null)
    {
        _combat = combat;
        _configuration = configuration;
        _worldProjection = worldProjection;
        _stateSource = stateSource ?? NullMechanicsRadarStateSource.Instance;
    }

    /// <inheritdoc />
    public void Draw()
    {
        if (_configuration.ShouldDisableInPvp(_combat.IsPvpArea))
            return;

        if (!_stateSource.Is3DProjectionEnabled || !_stateSource.TryGetSnapshot(out var snapshot))
            return;

        if (_worldProjection is null || !_worldProjection.TryGetProjection(out var projection))
            return;

        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetBackgroundDrawList(viewport);
        if (drawList.IsNull)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        DrawSceneGuides(
            drawList,
            viewport.Pos,
            scale,
            in projection,
            snapshot,
            _configuration.Mechanics.Radar,
            _configuration.Mechanics.Debug);
    }

    /// <summary>绘制 3D 场景引导（向后兼容旧签名的重载）。</summary>
    internal static void DrawSceneGuides(
        ImDrawListPtr drawList,
        Vector2 origin,
        float scale,
        in WorldProjection projection,
        RadarRenderSnapshot snapshot,
        MechanicsDebugOverlaySettings? debug) =>
        DrawSceneGuides(drawList, origin, scale, in projection, snapshot, radarSettings: null, debug);

    /// <summary>在 3D 场景中绘制 Stage 0 紧迫度实线路径、后续阶段虚线预告与实时击退/吸引人字纹。</summary>
    internal static void DrawSceneGuides(
        ImDrawListPtr drawList,
        Vector2 origin,
        float scale,
        in WorldProjection projection,
        RadarRenderSnapshot snapshot,
        RadarUiSettings? radarSettings,
        MechanicsDebugOverlaySettings? debug)
    {
        var safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;
        var groundY = snapshot.SelfY;
        var liftedY = groundY + WorldDraw3D.GroundLiftY;

        if (radarSettings?.ShowFuturePathSegments ?? true)
            DrawFutureLookaheadSegments(drawList, origin, safeScale, in projection, snapshot, groundY, liftedY);

        DrawStage0WalkPath(drawList, origin, safeScale, in projection, snapshot, debug, groundY, liftedY);

        if (radarSettings?.ShowKnockbackChevrons ?? true)
            DrawKnockbackChevrons(drawList, origin, safeScale, in projection, snapshot, groundY);
    }

    private static void DrawStage0WalkPath(
        ImDrawListPtr drawList,
        Vector2 origin,
        float scale,
        in WorldProjection projection,
        RadarRenderSnapshot snapshot,
        MechanicsDebugOverlaySettings? debug,
        float groundY,
        float liftedY)
    {
        var showDebugWaypoints = debug?.ShowSippPath == true && snapshot.WaypointCount > 0;
        if (!snapshot.PlanNeedsMove && !snapshot.NeedsMove && !showDebugWaypoints)
            return;

        var tierCode = ResolveUrgencyTierCode(snapshot);
        WorldDraw3D.ComputeUrgencyVisual(
            tierCode,
            snapshot.Urgency01,
            snapshot.NowSec,
            out var guideCol,
            out var pulseFactor,
            out var widthMult);
        if ((guideCol >> 24) == 0u)
            return;

        var waitCol = WorldDraw3D.PackColor(UiColors.Warning with { W = 0.92f });
        var segCount = Math.Clamp(snapshot.TrajectorySegmentCount, 0, RadarRenderSnapshot.MaxTrajectorySegments);

        var stage0MoveCount = 0;
        var lastStage0MoveIdx = -1;
        for (var i = 0; i < segCount; i++)
        {
            ref readonly var seg = ref snapshot.TrajectorySegments[i];
            if ((seg.Flags & TrajectorySegmentFlags.IsFutureLookahead) != 0)
                break;
            if (seg.MoveMode is TrajectoryMoveMode.Knockback or TrajectoryMoveMode.Wait or TrajectoryMoveMode.Stop)
                continue;
            stage0MoveCount++;
            lastStage0MoveIdx = i;
        }

        var prev = snapshot.SelfPosition;
        var drewWaitMarker = false;
        var baseThick = 2.7f * scale * widthMult;
        var arrowThick = 3.0f * scale * widthMult;

        if (stage0MoveCount > 0)
        {
            for (var i = 0; i < segCount; i++)
            {
                ref readonly var seg = ref snapshot.TrajectorySegments[i];
                if ((seg.Flags & TrajectorySegmentFlags.IsFutureLookahead) != 0)
                    break;
                if (seg.MoveMode is TrajectoryMoveMode.Knockback or TrajectoryMoveMode.Stop)
                    continue;

                if (seg.MoveMode == TrajectoryMoveMode.Wait)
                {
                    WorldDraw3D.DrawWorldWaitDiamond(drawList, in projection, origin, seg.EndXZ, groundY, 0.55f, waitCol, 2.0f * scale);
                    drewWaitMarker = true;
                    continue;
                }

                var start3 = new Vector3(prev.X, liftedY, prev.Y);
                var end3 = new Vector3(seg.EndXZ.X, liftedY, seg.EndXZ.Y);
                if (i == lastStage0MoveIdx)
                {
                    WorldDraw3D.DrawOutlinedWorldArrow(drawList, in projection, origin, start3, end3, guideCol, arrowThick, scale);
                }
                else
                {
                    WorldDraw3D.DrawOutlinedWorldSegment(drawList, in projection, origin, start3, end3, guideCol, baseThick);
                    WorldDraw3D.DrawWorldCornerDot(drawList, in projection, origin, seg.EndXZ, groundY, 3.8f * scale, guideCol);
                }

                prev = seg.EndXZ;
            }
        }
        else if (snapshot.WaypointCount > 0 && (snapshot.NeedsMove || snapshot.PlanNeedsMove || showDebugWaypoints))
        {
            var wpCount = Math.Clamp(snapshot.WaypointCount, 0, RadarRenderSnapshot.MaxWaypoints);
            for (var i = 0; i < wpCount; i++)
            {
                var wp = snapshot.Waypoints[i];
                var start3 = new Vector3(prev.X, liftedY, prev.Y);
                var end3 = new Vector3(wp.X, liftedY, wp.Y);
                if (i == wpCount - 1)
                {
                    WorldDraw3D.DrawOutlinedWorldArrow(drawList, in projection, origin, start3, end3, guideCol, arrowThick, scale);
                }
                else
                {
                    WorldDraw3D.DrawOutlinedWorldSegment(drawList, in projection, origin, start3, end3, guideCol, baseThick);
                    WorldDraw3D.DrawWorldCornerDot(drawList, in projection, origin, wp, groundY, 3.8f * scale, guideCol);
                }

                prev = wp;
            }
        }
        else if (snapshot.PlanNeedsMove || snapshot.NeedsMove)
        {
            var start3 = new Vector3(prev.X, liftedY, prev.Y);
            var end3 = new Vector3(snapshot.TargetPointXZ.X, liftedY, snapshot.TargetPointXZ.Y);
            WorldDraw3D.DrawOutlinedWorldArrow(drawList, in projection, origin, start3, end3, guideCol, arrowThick, scale);
            prev = snapshot.TargetPointXZ;
        }

        if (snapshot.HasSippWait && !drewWaitMarker)
            WorldDraw3D.DrawWorldWaitDiamond(drawList, in projection, origin, snapshot.WaitPointXZ, groundY, 0.55f, waitCol, 2.0f * scale);

        var targetCenter = snapshot.PlanNeedsMove || snapshot.NeedsMove ? snapshot.TargetPointXZ : prev;
        var isHighUrgency = tierCode is WorldDraw3D.UrgencyCritical or WorldDraw3D.UrgencySprintRequired;
        var innerRadius = 0.55f;
        var outerRadius = isHighUrgency ? 1.02f + (0.16f * pulseFactor) : 1.05f;
        var outerAlphaScale = isHighUrgency ? 0.45f + (0.30f * pulseFactor) : 0.55f;

        WorldDraw3D.DrawWorldRing(drawList, in projection, origin, targetCenter, groundY, innerRadius, guideCol, 2.2f * scale * widthMult);
        WorldDraw3D.DrawWorldRing(drawList, in projection, origin, targetCenter, groundY, outerRadius, ScaleColorAlpha(guideCol, outerAlphaScale), 1.5f * scale);

        if (isHighUrgency && float.IsFinite(snapshot.EarliestThreatSec))
        {
            var remainingSec = snapshot.EarliestThreatSec - snapshot.NowSec;
            if (remainingSec >= 0f && remainingSec <= CountdownDisplayThresholdSec)
            {
                WorldDraw3D.DrawWorldCountdownLabel(
                    drawList,
                    in projection,
                    origin,
                    targetCenter,
                    groundY,
                    remainingSec,
                    guideCol,
                    new Vector2(0f, -18f * scale));
            }
        }
    }

    private static void DrawFutureLookaheadSegments(
        ImDrawListPtr drawList,
        Vector2 origin,
        float scale,
        in WorldProjection projection,
        RadarRenderSnapshot snapshot,
        float groundY,
        float liftedY)
    {
        var segCount = Math.Clamp(snapshot.TrajectorySegmentCount, 0, RadarRenderSnapshot.MaxTrajectorySegments);
        if (segCount <= 0)
            return;

        var dashCol = WorldDraw3D.PackColor(FutureSkyCyan);
        var ringCol = WorldDraw3D.PackColor(FutureSkyCyanRing);
        var waitCol = WorldDraw3D.PackColor(UiColors.Warning with { W = 0.65f });
        var dashThick = 1.9f * scale;

        for (var i = 0; i < segCount; i++)
        {
            ref readonly var seg = ref snapshot.TrajectorySegments[i];
            if ((seg.Flags & TrajectorySegmentFlags.IsFutureLookahead) == 0)
                continue;
            if (seg.MoveMode is TrajectoryMoveMode.Knockback or TrajectoryMoveMode.Stop)
                continue;

            if (seg.MoveMode == TrajectoryMoveMode.Wait)
            {
                WorldDraw3D.DrawWorldWaitDiamond(drawList, in projection, origin, seg.EndXZ, groundY, 0.42f, waitCol, 1.6f * scale);
                continue;
            }

            var start3 = new Vector3(seg.StartXZ.X, liftedY, seg.StartXZ.Y);
            var end3 = new Vector3(seg.EndXZ.X, liftedY, seg.EndXZ.Y);
            WorldDraw3D.DrawWorldDashedSegment(drawList, in projection, origin, start3, end3, dashCol, dashThick);

            if ((seg.Flags & TrajectorySegmentFlags.IsTerminalOfStage) != 0)
                WorldDraw3D.DrawWorldRing(drawList, in projection, origin, seg.EndXZ, groundY, 0.38f, ringCol, 1.6f * scale, segments: 20, outlineExtra: 1.8f);
        }
    }

    private static void DrawKnockbackChevrons(
        ImDrawListPtr drawList,
        Vector2 origin,
        float scale,
        in WorldProjection projection,
        RadarRenderSnapshot snapshot,
        float groundY)
    {
        var kbCount = Math.Clamp(snapshot.KnockbackCount, 0, RadarRenderSnapshot.MaxKnockbacks);
        if (kbCount <= 0)
            return;

        var nowSec = snapshot.NowSec;
        var pulse = 0.5f + (0.5f * MathF.Sin(nowSec * MathF.Tau * 2.8f));
        var hasEarliest = false;
        var earliestRemSec = 0f;

        for (var i = 0; i < kbCount; i++)
        {
            ref readonly var kb = ref snapshot.Knockbacks[i];
            if (kb.ImmunityState == KnockbackImmunityState.ImmuneCovered)
                continue;
            if (!float.IsFinite(kb.RemainingSec) || kb.RemainingSec > KnockbackDisplayHorizonSec)
                continue;

            if (!hasEarliest)
            {
                hasEarliest = true;
                earliestRemSec = kb.RemainingSec;
            }
            else if (kb.RemainingSec - earliestRemSec > KnockbackSimultaneousWindowSec)
            {
                break;
            }

            if (kb.LandingSafety == KnockbackLandingSafety.AmbiguousOrigin)
            {
                var warnCol = WorldDraw3D.PackColor(KbExpiringBase with { W = 0.70f + (0.28f * pulse) });
                WorldDraw3D.DrawWorldRing(drawList, in projection, origin, kb.OriginXZ, groundY, 0.85f, warnCol, 2.2f * scale);
                continue;
            }

            if (kb.LandingSafety == KnockbackLandingSafety.Safe)
            {
                uint baseCol;
                uint hiCol;
                if (kb.ImmunityState == KnockbackImmunityState.Unblockable)
                {
                    baseCol = WorldDraw3D.PackColor(KbUnblockableBase);
                    hiCol = WorldDraw3D.PackColor(KbUnblockableHighlight);
                }
                else if (kb.ImmunityState == KnockbackImmunityState.ImmunityExpiringBeforeImpact)
                {
                    var alphaScale = 0.72f + (0.28f * pulse);
                    baseCol = WorldDraw3D.PackColor(KbExpiringBase with { W = KbExpiringBase.W * alphaScale });
                    hiCol = WorldDraw3D.PackColor(KbExpiringHighlight with { W = alphaScale });
                }
                else
                {
                    baseCol = WorldDraw3D.PackColor(KbSafeBase);
                    hiCol = WorldDraw3D.PackColor(KbSafeHighlight);
                }

                WorldDraw3D.DrawWorldChevrons(
                    drawList,
                    in projection,
                    origin,
                    snapshot.SelfPosition,
                    kb.PredictedLandingXZ,
                    groundY,
                    baseCol,
                    hiCol,
                    nowSec,
                    thickness: 2.6f * scale);

                WorldDraw3D.DrawWorldRing(drawList, in projection, origin, kb.PredictedLandingXZ, groundY, 0.55f, baseCol, 2.1f * scale);
                if (kb.ImmunityState == KnockbackImmunityState.Unblockable)
                    WorldDraw3D.DrawWorldRing(drawList, in projection, origin, kb.PredictedLandingXZ, groundY, 0.88f, ScaleColorAlpha(hiCol, 0.75f), 1.6f * scale);

                continue;
            }

            // OutOfBounds 或 LandsInHazard：橙→珊瑚红危险人字纹 + 脉动危险 X + 警告圆环。
            var dangerEndXZ = Vector2.DistanceSquared(snapshot.SelfPosition, kb.ClampedLandingXZ) >= 0.04f
                ? kb.ClampedLandingXZ
                : kb.PredictedLandingXZ;
            var dangerBaseCol = WorldDraw3D.PackColor(KbDangerBase);
            var dangerHiCol = WorldDraw3D.PackColor(KbDangerHighlight);
            var dangerXCol = WorldDraw3D.PackColor(KbDangerCoral with { W = 0.65f + (0.35f * pulse) });

            WorldDraw3D.DrawWorldChevrons(
                drawList,
                in projection,
                origin,
                snapshot.SelfPosition,
                dangerEndXZ,
                groundY,
                dangerBaseCol,
                dangerHiCol,
                nowSec,
                thickness: 2.7f * scale);

            WorldDraw3D.DrawWorldDangerX(drawList, in projection, origin, dangerEndXZ, groundY, 0.65f, dangerXCol, 2.6f * scale);
            WorldDraw3D.DrawWorldRing(drawList, in projection, origin, dangerEndXZ, groundY, 0.78f, dangerXCol, 2.0f * scale);
            if (kb.ImmunityState == KnockbackImmunityState.Unblockable)
                WorldDraw3D.DrawWorldRing(drawList, in projection, origin, dangerEndXZ, groundY, 1.08f, ScaleColorAlpha(dangerBaseCol, 0.75f), 1.5f * scale);

            if (kb.HasTargetLanding)
            {
                // 仅在起跳安全点对应落点绘低透明参考小环，绝不叠画第二条人字纹链。
                var refCol = WorldDraw3D.PackColor(KbSafeBase with { W = 0.40f });
                WorldDraw3D.DrawWorldRing(drawList, in projection, origin, kb.TargetLandingXZ, groundY, 0.45f, refCol, 1.5f * scale, segments: 20, outlineExtra: 1.6f);
            }
        }
    }

    private static byte ResolveUrgencyTierCode(RadarRenderSnapshot snapshot)
    {
        var tierCode = (byte)snapshot.UrgencyTier;
        if (tierCode != WorldDraw3D.UrgencyNone)
            return tierCode;

        if (snapshot.IsUnavoidable)
            return WorldDraw3D.UrgencyUnavoidable;

        if (snapshot.PlanNeedsMove && !snapshot.NeedsMove)
            return WorldDraw3D.UrgencyPreviewHold;

        return WorldDraw3D.UrgencyComfortable;
    }

    private static uint ScaleColorAlpha(uint abgr, float factor)
    {
        var a = (abgr >> 24) & 0xFFu;
        var scaled = (uint)MathF.Round(Math.Clamp(a * factor, 0f, 255f));
        return (abgr & 0x00FF_FFFFu) | (scaled << 24);
    }
}
