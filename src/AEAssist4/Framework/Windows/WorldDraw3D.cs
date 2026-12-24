using System.Globalization;
using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.Framework.Windows;

/// <summary>
/// 零堆分配的 3D 贴地场景绘制工具：统一经 <see cref="WorldProjection.TryProjectSegment"/> 执行近平面与视口保护带裁剪，
/// 并内置双遍深色描边衬底、世界空间等距虚线、贴地人字纹、紧迫度色阶与无分配倒计时标签，供机制避险与副本流程浮层共用。
/// </summary>
internal static class WorldDraw3D
{
    /// <summary>贴地几何的垂直抬升量（雅尔姆），避免线段陷入地板或角色脚底。</summary>
    public const float GroundLiftY = 0.08f;

    /// <summary>深色描边衬底的默认最大不透明度。</summary>
    public const float DefaultOutlineAlpha = 0.72f;

    /// <summary>深色描边衬底相对前景线宽的默认增量（像素）。</summary>
    public const float DefaultOutlineExtraPx = 2.5f;

    /// <summary>地面圆环最大分段数。</summary>
    public const int MaxRingSegments = 64;

    /// <summary>单条虚线段最大子段数上限。</summary>
    public const int MaxDashedSubdivisions = 48;

    /// <summary>单条击退/拉拽指示链最多绘制的人字纹数量。</summary>
    public const int MaxChevronCount = 24;

    private const float MinSegmentLengthYalms = 0.05f;
    private const float MinChevronChainLengthYalms = 0.15f;
    private const float DiagonalHalfUnit = 0.70710678f;

    // 紧迫度档位数字编码（与 AEAssist4.Mechanics.GuideUrgencyTier 严格一致，避免 Framework 反向依赖具体模块枚举）。
    internal const byte UrgencyNone = 0;
    internal const byte UrgencyPreviewHold = 1;
    internal const byte UrgencyComfortable = 2;
    internal const byte UrgencyTightening = 3;
    internal const byte UrgencyCritical = 4;
    internal const byte UrgencySprintRequired = 5;
    internal const byte UrgencyUnavoidable = 6;

    // 柔和珊瑚玫红与冲刺高峰提亮色：相对游戏原生橙红 AoE 拉开色相，同时避免纯红刺眼。
    private static readonly Vector4 SoftCoralRose = new(0xFB / 255f, 0x71 / 255f, 0x85 / 255f, 1f);
    private static readonly Vector4 SprintPeakRose = new(0xFD / 255f, 0xA4 / 255f, 0xAF / 255f, 1f);
    private static readonly Vector4 UnavoidableRose = Vector4.Lerp(UiColors.Error, UiColors.PositionalAttackRange, 0.35f) with { W = 1f };
    private static readonly Vector4 PreviewHoldTint = Vector4.Lerp(UiColors.Success, UiColors.Info, 0.35f) with { W = 0.52f };

    /// <summary>将浮点 RGBA 颜色打包为 ImGui 原生 ABGR (<c>0xAABBGGRR</c>) 整数，纯托管零原生调用，可无头单测。</summary>
    public static uint PackColor(Vector4 color)
    {
        var r = PackChannel(color.X);
        var g = PackChannel(color.Y);
        var b = PackChannel(color.Z);
        var a = PackChannel(color.W);
        return r | (g << 8) | (b << 16) | (a << 24);
    }

    /// <summary>按前景色的透明度成比例生成深石墨描边色，确保半透明或呼吸态线条不会留下厚重黑底。</summary>
    public static uint ComputeOutlineColor(uint foregroundColor, float outlineAlpha = DefaultOutlineAlpha)
    {
        var fgAlpha = ((foregroundColor >> 24) & 0xFFu) / 255f;
        var safeMax = float.IsFinite(outlineAlpha) ? Math.Clamp(outlineAlpha, 0f, 1f) : DefaultOutlineAlpha;
        var a = fgAlpha * safeMax;
        if (a <= 0f)
            return 0u;

        return PackColor(UiColors.IslandSurface with { W = a });
    }

    /// <summary>在两个 ABGR 颜色之间执行逐通道线性插值。</summary>
    public static uint LerpColor(uint fromAbgr, uint toAbgr, float t)
    {
        var k = float.IsFinite(t) ? Math.Clamp(t, 0f, 1f) : 0f;
        var r = LerpByte(fromAbgr & 0xFFu, toAbgr & 0xFFu, k);
        var g = LerpByte((fromAbgr >> 8) & 0xFFu, (toAbgr >> 8) & 0xFFu, k);
        var b = LerpByte((fromAbgr >> 16) & 0xFFu, (toAbgr >> 16) & 0xFFu, k);
        var a = LerpByte((fromAbgr >> 24) & 0xFFu, (toAbgr >> 24) & 0xFFu, k);
        return r | (g << 8) | (b << 16) | (a << 24);
    }

    /// <summary>
    /// 按 7 档紧迫度编码计算主色、平滑正弦呼吸脉冲因子 <c>[0..1]</c> 与线宽倍率：
    /// 充裕翡翠绿 → 紧张琥珀 → 临近死线柔和珊瑚玫红，高紧迫档位使用不灭式正弦呼吸（透明度不低于 0.55）。
    /// </summary>
    public static void ComputeUrgencyVisual(
        byte urgencyTierCode,
        float urgency01,
        float nowSec,
        out uint primaryColor,
        out float pulseFactor,
        out float widthMultiplier)
    {
        var u = float.IsFinite(urgency01) ? Math.Clamp(urgency01, 0f, 1f) : 0f;
        var t = float.IsFinite(nowSec) ? nowSec : 0f;

        switch (urgencyTierCode)
        {
            case UrgencyNone:
                primaryColor = 0u;
                pulseFactor = 0f;
                widthMultiplier = 1f;
                return;

            case UrgencyPreviewHold:
                primaryColor = PackColor(PreviewHoldTint);
                pulseFactor = 0f;
                widthMultiplier = 0.85f;
                return;

            case UrgencyComfortable:
            {
                // 充裕期以翡翠绿为主，临近紧张区间前仅轻微暖化（最多 35% 混入琥珀）。
                var warmBlend = u * 0.35f;
                var rgb = Vector4.Lerp(UiColors.Success, UiColors.Warning, warmBlend);
                primaryColor = PackColor(rgb with { W = 0.92f });
                pulseFactor = 0f;
                widthMultiplier = 1.0f;
                return;
            }

            case UrgencyTightening:
            {
                // 紧张期由暖琥珀平滑过渡至柔和珊瑚红（UiColors.Error），避免纯红刺眼与 AoE 混色。
                var rgb = Vector4.Lerp(UiColors.Warning, UiColors.Error, u);
                primaryColor = PackColor(rgb with { W = 0.95f });
                pulseFactor = 0f;
                widthMultiplier = 1.06f;
                return;
            }

            case UrgencyCritical:
            {
                var wave = 0.5f + (0.5f * MathF.Sin(t * MathF.Tau * 2.6f));
                var baseRgb = Vector4.Lerp(UiColors.Error, SoftCoralRose, MathF.Max(u, 0.5f));
                var alpha = 0.58f + (0.42f * wave);
                primaryColor = PackColor(baseRgb with { W = alpha });
                pulseFactor = wave;
                widthMultiplier = 1.05f + (0.20f * wave);
                return;
            }

            case UrgencySprintRequired:
            {
                var wave = 0.5f + (0.5f * MathF.Sin(t * MathF.Tau * 3.2f));
                var baseRgb = Vector4.Lerp(SoftCoralRose, SprintPeakRose, wave * 0.35f);
                var alpha = 0.55f + (0.45f * wave);
                primaryColor = PackColor(baseRgb with { W = alpha });
                pulseFactor = wave;
                widthMultiplier = 1.12f + (0.24f * wave);
                return;
            }

            default:
            {
                // UrgencyUnavoidable (6) 及越界防御回退。
                var wave = 0.5f + (0.5f * MathF.Sin(t * MathF.Tau * 2.0f));
                var alpha = 0.62f + (0.33f * wave);
                primaryColor = PackColor(UnavoidableRose with { W = alpha });
                pulseFactor = wave;
                widthMultiplier = 1.08f + (0.14f * wave);
                return;
            }
        }
    }

    /// <summary>计算世界空间虚线的分段数量与实线占比，保证近大远小的真实透视比例。</summary>
    public static int ComputeDashedSubdivisions(
        Vector3 startWorld,
        Vector3 endWorld,
        float dashYalms,
        float gapYalms,
        out float dashRatio)
    {
        dashRatio = 0.58f;
        if (!IsFinite(startWorld) || !IsFinite(endWorld))
            return 0;

        var totalLen = Vector3.Distance(startWorld, endWorld);
        if (!float.IsFinite(totalLen) || totalLen < MinSegmentLengthYalms)
            return 0;

        var safeDash = float.IsFinite(dashYalms) && dashYalms > 0.05f ? dashYalms : 0.7f;
        var safeGap = float.IsFinite(gapYalms) && gapYalms >= 0.05f ? gapYalms : 0.5f;
        var step = safeDash + safeGap;
        dashRatio = Math.Clamp(safeDash / step, 0.2f, 0.85f);

        var rawCount = (int)MathF.Ceiling(totalLen / step);
        return Math.Clamp(rawCount, 1, MaxDashedSubdivisions);
    }

    /// <summary>计算地面人字纹链的单位方向、右向量、总长度、步长与数量（推离与拉拽均按 <paramref name="startXZ"/>→<paramref name="endXZ"/> 统一处理）。</summary>
    public static int ComputeChevronLayout(
        Vector2 startXZ,
        Vector2 endXZ,
        float spacingYalms,
        int maxChevrons,
        out Vector2 unitDirXZ,
        out Vector2 rightXZ,
        out float totalLength,
        out float stepYalms)
    {
        unitDirXZ = Vector2.Zero;
        rightXZ = Vector2.Zero;
        totalLength = 0f;
        stepYalms = 0f;

        if (!IsFinite(startXZ) || !IsFinite(endXZ))
            return 0;

        var delta = endXZ - startXZ;
        totalLength = delta.Length();
        if (!float.IsFinite(totalLength) || totalLength < MinChevronChainLengthYalms)
            return 0;

        var cap = Math.Clamp(maxChevrons, 0, MaxChevronCount);
        if (cap == 0)
            return 0;

        unitDirXZ = delta / totalLength;
        rightXZ = new Vector2(unitDirXZ.Y, -unitDirXZ.X);

        var safeSpacing = float.IsFinite(spacingYalms) && spacingYalms > 0.1f ? spacingYalms : 1.1f;
        var count = Math.Clamp((int)MathF.Floor(totalLength / safeSpacing), 1, cap);
        stepYalms = totalLength / count;
        return count;
    }

    /// <summary>计算第 <paramref name="index"/> 枚 3D 贴地人字纹的左翼、尖端、右翼世界坐标以及沿位移方向行进的高亮波强度 <c>[0..1]</c>。</summary>
    public static void ComputeChevronGeometry(
        Vector2 startXZ,
        Vector2 unitDirXZ,
        Vector2 rightXZ,
        float groundY,
        int index,
        int count,
        float stepYalms,
        float halfWidthYalms,
        float chevronLengthYalms,
        float nowSec,
        float waveHz,
        out Vector3 leftWorld,
        out Vector3 tipWorld,
        out Vector3 rightWorld,
        out float waveIntensity)
    {
        var safeHalfW = float.IsFinite(halfWidthYalms) && halfWidthYalms > 0.05f ? halfWidthYalms : 0.55f;
        var safeLen = float.IsFinite(chevronLengthYalms) && chevronLengthYalms > 0.05f ? chevronLengthYalms : 0.45f;
        var effectiveLen = MathF.Min(safeLen, stepYalms * 0.85f);
        var effectiveHalfW = MathF.Min(safeHalfW, stepYalms * 0.95f);

        var centerDist = (index + 0.5f) * stepYalms;
        var halfLen = effectiveLen * 0.5f;
        var tipXZ = startXZ + (unitDirXZ * (centerDist + halfLen));
        var baseXZ = startXZ + (unitDirXZ * (centerDist - halfLen));
        var leftXZ = baseXZ - (rightXZ * effectiveHalfW);
        var rightXZPt = baseXZ + (rightXZ * effectiveHalfW);

        var y = (float.IsFinite(groundY) ? groundY : 0f) + GroundLiftY;
        leftWorld = new Vector3(leftXZ.X, y, leftXZ.Y);
        tipWorld = new Vector3(tipXZ.X, y, tipXZ.Y);
        rightWorld = new Vector3(rightXZPt.X, y, rightXZPt.Y);

        // 相位随时间向前推进：index * spatialStep = nowSec * waveHz 时取得波峰，使高亮从起点扫向落点。
        var safeTime = float.IsFinite(nowSec) ? nowSec : 0f;
        var safeHz = float.IsFinite(waveHz) && waveHz > 0f ? waveHz : 2.5f;
        var spatialStep = count > 1 ? MathF.Min(0.22f, 1.0f / count) : 0f;
        var phase = (safeTime * safeHz) - (index * spatialStep);
        var cosine = 0.5f + (0.5f * MathF.Cos(phase * MathF.Tau));
        waveIntensity = Math.Clamp(cosine * cosine, 0f, 1f);
    }

    /// <summary>零堆分配格式化倒计时文本（如 <c>"1.4s"</c>），返回写入字符数；无效或负值返回 0。</summary>
    public static int FormatCountdownSeconds(float remainingSec, Span<char> destination)
    {
        if (destination.Length < 4 || !float.IsFinite(remainingSec) || remainingSec < 0f)
            return 0;

        var clamped = MathF.Min(remainingSec, 99.9f);
        if (!clamped.TryFormat(destination, out var written, "F1", CultureInfo.InvariantCulture))
            return 0;

        if (written >= destination.Length)
            return 0;

        destination[written] = 's';
        return written + 1;
    }

    /// <summary>绘制带深色描边衬底的 3D 世界线段（矩阵与视口尺寸重载，自动经齐次裁剪空间近平面裁剪）。</summary>
    public static void DrawOutlinedWorldSegment(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector3 startWorld,
        Vector3 endWorld,
        uint color,
        float thickness,
        float outlineExtra = DefaultOutlineExtraPx,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawOutlinedWorldSegment(drawList, in projection, viewportOrigin, startWorld, endWorld, color, thickness, outlineExtra);
    }

    /// <summary>绘制带深色描边衬底的 3D 世界线段（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawOutlinedWorldSegment(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector3 startWorld,
        Vector3 endWorld,
        uint color,
        float thickness,
        float outlineExtra = DefaultOutlineExtraPx)
    {
        if (drawList.IsNull || thickness <= 0f || (color >> 24) == 0u)
            return;

        if (!projection.TryProjectSegment(startWorld, endWorld, out var sa, out var sb))
            return;

        var pa = sa + viewportOrigin;
        var pb = sb + viewportOrigin;
        if (outlineExtra > 0f)
        {
            var outlineCol = ComputeOutlineColor(color);
            if (outlineCol != 0u)
                drawList.AddLine(pa, pb, outlineCol, thickness + outlineExtra);
        }

        drawList.AddLine(pa, pb, color, thickness);
    }

    /// <summary>绘制带深色描边衬底的 3D 世界箭头（若终点被近平面裁剪则自动省略箭头以免伪影）。</summary>
    public static void DrawOutlinedWorldArrow(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector3 startWorld,
        Vector3 endWorld,
        uint color,
        float thickness,
        float scale = 1f,
        float outlineExtra = DefaultOutlineExtraPx,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawOutlinedWorldArrow(drawList, in projection, viewportOrigin, startWorld, endWorld, color, thickness, scale, outlineExtra);
    }

    /// <summary>绘制带深色描边衬底的 3D 世界箭头（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawOutlinedWorldArrow(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector3 startWorld,
        Vector3 endWorld,
        uint color,
        float thickness,
        float scale = 1f,
        float outlineExtra = DefaultOutlineExtraPx)
    {
        if (drawList.IsNull || thickness <= 0f || (color >> 24) == 0u)
            return;

        if (!projection.TryProjectSegment(startWorld, endWorld, out var sa, out var sb, out _, out var clippedEnd))
            return;

        var pa = sa + viewportOrigin;
        var pb = sb + viewportOrigin;
        var outlineCol = outlineExtra > 0f ? ComputeOutlineColor(color) : 0u;

        if (outlineCol != 0u)
            drawList.AddLine(pa, pb, outlineCol, thickness + outlineExtra);
        drawList.AddLine(pa, pb, color, thickness);

        if (clippedEnd)
            return;

        var safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;
        var dir = pb - pa;
        var len = dir.Length();
        if (len < 6f * safeScale)
            return;

        var unit = dir / len;
        var perp = new Vector2(-unit.Y, unit.X);
        var headLen = 9.5f * safeScale;
        var headWidth = 5.2f * safeScale;
        var backCenter = pb - (unit * headLen);
        var leftPt = backCenter + (perp * headWidth);
        var rightPt = backCenter - (perp * headWidth);

        if (outlineCol != 0u)
            drawList.AddTriangle(pb, leftPt, rightPt, outlineCol, MathF.Max(1.5f, outlineExtra * 0.85f));
        drawList.AddTriangleFilled(pb, leftPt, rightPt, color);
    }

    /// <summary>绘制世界空间等距虚线（矩阵与视口尺寸重载，每段经近平面裁剪并带深色描边）。</summary>
    public static void DrawWorldDashedSegment(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector3 startWorld,
        Vector3 endWorld,
        uint color,
        float thickness,
        float dashYalms = 0.7f,
        float gapYalms = 0.5f,
        float outlineExtra = 2.0f,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldDashedSegment(drawList, in projection, viewportOrigin, startWorld, endWorld, color, thickness, dashYalms, gapYalms, outlineExtra);
    }

    /// <summary>绘制世界空间等距虚线（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldDashedSegment(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector3 startWorld,
        Vector3 endWorld,
        uint color,
        float thickness,
        float dashYalms = 0.7f,
        float gapYalms = 0.5f,
        float outlineExtra = 2.0f)
    {
        if (drawList.IsNull || thickness <= 0f || (color >> 24) == 0u)
            return;

        var count = ComputeDashedSubdivisions(startWorld, endWorld, dashYalms, gapYalms, out var dashRatio);
        if (count <= 0)
            return;

        var invCount = 1f / count;
        for (var i = 0; i < count; i++)
        {
            var t0 = i * invCount;
            var t1 = MathF.Min(1f, t0 + (invCount * dashRatio));
            var a = Vector3.Lerp(startWorld, endWorld, t0);
            var b = Vector3.Lerp(startWorld, endWorld, t1);
            DrawOutlinedWorldSegment(drawList, in projection, viewportOrigin, a, b, color, thickness, outlineExtra);
        }
    }

    /// <summary>绘制贴地圆环（矩阵与视口尺寸重载，自动抬升 <see cref="GroundLiftY"/>，先统一画深描边再画前景避免接缝压黑）。</summary>
    public static void DrawWorldRing(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector2 centerXZ,
        float groundY,
        float radiusYalms,
        uint color,
        float thickness,
        int segments = 28,
        float outlineExtra = 2.2f,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldRing(drawList, in projection, viewportOrigin, centerXZ, groundY, radiusYalms, color, thickness, segments, outlineExtra);
    }

    /// <summary>绘制贴地圆环（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldRing(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector2 centerXZ,
        float groundY,
        float radiusYalms,
        uint color,
        float thickness,
        int segments = 28,
        float outlineExtra = 2.2f)
    {
        if (drawList.IsNull || thickness <= 0f || (color >> 24) == 0u
            || !IsFinite(centerXZ) || !float.IsFinite(groundY) || !float.IsFinite(radiusYalms) || radiusYalms <= 0.01f)
        {
            return;
        }

        var segs = Math.Clamp(segments, 4, MaxRingSegments);
        Span<Vector2> screenStarts = stackalloc Vector2[segs];
        Span<Vector2> screenEnds = stackalloc Vector2[segs];
        var projectedCount = 0;

        var y = groundY + GroundLiftY;
        var step = MathF.Tau / segs;
        var prev = new Vector3(centerXZ.X + radiusYalms, y, centerXZ.Y);
        for (var i = 1; i <= segs; i++)
        {
            var angle = step * i;
            var next = new Vector3(
                centerXZ.X + (MathF.Cos(angle) * radiusYalms),
                y,
                centerXZ.Y + (MathF.Sin(angle) * radiusYalms));
            if (projection.TryProjectSegment(prev, next, out var sa, out var sb))
            {
                screenStarts[projectedCount] = sa + viewportOrigin;
                screenEnds[projectedCount] = sb + viewportOrigin;
                projectedCount++;
            }

            prev = next;
        }

        if (projectedCount == 0)
            return;

        if (outlineExtra > 0f)
        {
            var outlineCol = ComputeOutlineColor(color);
            if (outlineCol != 0u)
            {
                var outlineThick = thickness + outlineExtra;
                for (var i = 0; i < projectedCount; i++)
                    drawList.AddLine(screenStarts[i], screenEnds[i], outlineCol, outlineThick);
            }
        }

        for (var i = 0; i < projectedCount; i++)
            drawList.AddLine(screenStarts[i], screenEnds[i], color, thickness);
    }

    /// <summary>绘制贴地菱形（用于 SIPP 原地等待点，形状与圆环区分以提升色盲可读性）。</summary>
    public static void DrawWorldWaitDiamond(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector2 centerXZ,
        float groundY,
        float radiusYalms,
        uint color,
        float thickness,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldWaitDiamond(drawList, in projection, viewportOrigin, centerXZ, groundY, radiusYalms, color, thickness);
    }

    /// <summary>绘制贴地菱形（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldWaitDiamond(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector2 centerXZ,
        float groundY,
        float radiusYalms,
        uint color,
        float thickness)
    {
        if (drawList.IsNull || thickness <= 0f || (color >> 24) == 0u
            || !IsFinite(centerXZ) || !float.IsFinite(groundY) || !float.IsFinite(radiusYalms) || radiusYalms <= 0.01f)
        {
            return;
        }

        var y = groundY + GroundLiftY;
        var p0 = new Vector3(centerXZ.X, y, centerXZ.Y - radiusYalms);
        var p1 = new Vector3(centerXZ.X + radiusYalms, y, centerXZ.Y);
        var p2 = new Vector3(centerXZ.X, y, centerXZ.Y + radiusYalms);
        var p3 = new Vector3(centerXZ.X - radiusYalms, y, centerXZ.Y);

        Span<Vector2> starts = stackalloc Vector2[4];
        Span<Vector2> ends = stackalloc Vector2[4];
        var count = 0;
        CollectProjected(in projection, viewportOrigin, p0, p1, starts, ends, ref count);
        CollectProjected(in projection, viewportOrigin, p1, p2, starts, ends, ref count);
        CollectProjected(in projection, viewportOrigin, p2, p3, starts, ends, ref count);
        CollectProjected(in projection, viewportOrigin, p3, p0, starts, ends, ref count);

        EmitOutlinedSegments(drawList, starts[..count], ends[..count], color, thickness, 2.2f);
    }

    /// <summary>绘制贴地危险 X 标记（用于场外落点或落入 AoE 的不安全击退终点）。</summary>
    public static void DrawWorldDangerX(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector2 centerXZ,
        float groundY,
        float radiusYalms,
        uint color,
        float thickness,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldDangerX(drawList, in projection, viewportOrigin, centerXZ, groundY, radiusYalms, color, thickness);
    }

    /// <summary>绘制贴地危险 X 标记（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldDangerX(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector2 centerXZ,
        float groundY,
        float radiusYalms,
        uint color,
        float thickness)
    {
        if (drawList.IsNull || thickness <= 0f || (color >> 24) == 0u
            || !IsFinite(centerXZ) || !float.IsFinite(groundY) || !float.IsFinite(radiusYalms) || radiusYalms <= 0.01f)
        {
            return;
        }

        var y = groundY + GroundLiftY;
        var d = radiusYalms * DiagonalHalfUnit;
        var a1 = new Vector3(centerXZ.X - d, y, centerXZ.Y - d);
        var b1 = new Vector3(centerXZ.X + d, y, centerXZ.Y + d);
        var a2 = new Vector3(centerXZ.X - d, y, centerXZ.Y + d);
        var b2 = new Vector3(centerXZ.X + d, y, centerXZ.Y - d);

        Span<Vector2> starts = stackalloc Vector2[2];
        Span<Vector2> ends = stackalloc Vector2[2];
        var count = 0;
        CollectProjected(in projection, viewportOrigin, a1, b1, starts, ends, ref count);
        CollectProjected(in projection, viewportOrigin, a2, b2, starts, ends, ref count);

        EmitOutlinedSegments(drawList, starts[..count], ends[..count], color, thickness, 2.4f);
    }

    /// <summary>绘制带深色外框的绕行拐点圆点（凸显绕开毒圈的折线顶点）。</summary>
    public static void DrawWorldCornerDot(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector2 posXZ,
        float groundY,
        float screenRadiusPx,
        uint color,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldCornerDot(drawList, in projection, viewportOrigin, posXZ, groundY, screenRadiusPx, color);
    }

    /// <summary>绘制带深色外框的绕行拐点圆点（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldCornerDot(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector2 posXZ,
        float groundY,
        float screenRadiusPx,
        uint color)
    {
        if (drawList.IsNull || screenRadiusPx <= 0f || (color >> 24) == 0u
            || !IsFinite(posXZ) || !float.IsFinite(groundY))
        {
            return;
        }

        var world = new Vector3(posXZ.X, groundY + GroundLiftY, posXZ.Y);
        if (!projection.TryProject(world, out var screen))
            return;

        var center = screen + viewportOrigin;
        var outlineCol = ComputeOutlineColor(color, 0.80f);
        if (outlineCol != 0u)
            drawList.AddCircleFilled(center, screenRadiusPx + 1.5f, outlineCol, 12);

        drawList.AddCircleFilled(center, screenRadiusPx, color, 12);
    }

    /// <summary>
    /// 绘制 FFXIV 风格的 3D 贴地连续人字纹（<c>&gt; &gt; &gt; &gt; &gt;</c>），从 <paramref name="startXZ"/> 指向 <paramref name="endXZ"/>，
    /// 支持击退与拉拽双向位移，自带深色描边与沿位移方向行进的高亮波。
    /// </summary>
    public static void DrawWorldChevrons(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector2 startXZ,
        Vector2 endXZ,
        float groundY,
        uint baseColor,
        uint highlightColor,
        float nowSec,
        float spacingYalms = 1.1f,
        float halfWidthYalms = 0.55f,
        float chevronLengthYalms = 0.45f,
        float thickness = 2.6f,
        int maxChevrons = MaxChevronCount,
        float waveHz = 2.5f,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldChevrons(
            drawList,
            in projection,
            viewportOrigin,
            startXZ,
            endXZ,
            groundY,
            baseColor,
            highlightColor,
            nowSec,
            spacingYalms,
            halfWidthYalms,
            chevronLengthYalms,
            thickness,
            maxChevrons,
            waveHz);
    }

    /// <summary>绘制 3D 贴地连续人字纹（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldChevrons(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector2 startXZ,
        Vector2 endXZ,
        float groundY,
        uint baseColor,
        uint highlightColor,
        float nowSec,
        float spacingYalms = 1.1f,
        float halfWidthYalms = 0.55f,
        float chevronLengthYalms = 0.45f,
        float thickness = 2.6f,
        int maxChevrons = MaxChevronCount,
        float waveHz = 2.5f)
    {
        if (drawList.IsNull || thickness <= 0f || ((baseColor >> 24) == 0u && (highlightColor >> 24) == 0u))
            return;

        var count = ComputeChevronLayout(startXZ, endXZ, spacingYalms, maxChevrons, out var unitDir, out var right, out _, out var stepYalms);
        if (count <= 0)
            return;

        for (var i = 0; i < count; i++)
        {
            ComputeChevronGeometry(
                startXZ,
                unitDir,
                right,
                groundY,
                i,
                count,
                stepYalms,
                halfWidthYalms,
                chevronLengthYalms,
                nowSec,
                waveHz,
                out var leftWorld,
                out var tipWorld,
                out var rightWorld,
                out var wave);

            var col = LerpColor(baseColor, highlightColor, wave);
            if ((col >> 24) == 0u)
                continue;

            var wingThick = thickness * (1f + (0.18f * wave));
            var outlineCol = ComputeOutlineColor(col, 0.78f);
            var outlineThick = wingThick + 2.4f;

            var okLeft = projection.TryProjectSegment(leftWorld, tipWorld, out var l0, out var l1);
            var okRight = projection.TryProjectSegment(rightWorld, tipWorld, out var r0, out var r1);

            if (outlineCol != 0u)
            {
                if (okLeft) drawList.AddLine(l0 + viewportOrigin, l1 + viewportOrigin, outlineCol, outlineThick);
                if (okRight) drawList.AddLine(r0 + viewportOrigin, r1 + viewportOrigin, outlineCol, outlineThick);
            }

            if (okLeft) drawList.AddLine(l0 + viewportOrigin, l1 + viewportOrigin, col, wingThick);
            if (okRight) drawList.AddLine(r0 + viewportOrigin, r1 + viewportOrigin, col, wingThick);
        }
    }

    /// <summary>在 3D 投影点旁零堆分配绘制带深色阴影的简短倒计时文本（如 <c>"1.4s"</c>）。</summary>
    public static void DrawWorldCountdownLabel(
        ImDrawListPtr drawList,
        in Matrix4x4 viewProj,
        Vector2 screenSize,
        Vector2 posXZ,
        float groundY,
        float remainingSec,
        uint color,
        Vector2 pixelOffset = default,
        Vector2 viewportOrigin = default)
    {
        var projection = new WorldProjection(viewProj, screenSize);
        DrawWorldCountdownLabel(drawList, in projection, viewportOrigin, posXZ, groundY, remainingSec, color, pixelOffset);
    }

    /// <summary>在 3D 投影点旁零堆分配绘制带深色阴影的简短倒计时文本（<see cref="WorldProjection"/> 重载）。</summary>
    public static void DrawWorldCountdownLabel(
        ImDrawListPtr drawList,
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector2 posXZ,
        float groundY,
        float remainingSec,
        uint color,
        Vector2 pixelOffset = default)
    {
        if (drawList.IsNull || (color >> 24) == 0u || !IsFinite(posXZ) || !float.IsFinite(groundY))
            return;

        Span<char> buffer = stackalloc char[16];
        var len = FormatCountdownSeconds(remainingSec, buffer);
        if (len <= 0)
            return;

        var world = new Vector3(posXZ.X, groundY + GroundLiftY, posXZ.Y);
        if (!projection.TryProject(world, out var screen))
            return;

        ReadOnlySpan<char> text = buffer[..len];
        var textSize = ImGui.CalcTextSize(text);
        var pos = new Vector2(
            screen.X + viewportOrigin.X + pixelOffset.X - (textSize.X * 0.5f),
            screen.Y + viewportOrigin.Y + pixelOffset.Y - (textSize.Y * 0.5f));

        var shadowCol = ComputeOutlineColor(color, 0.88f);
        if (shadowCol != 0u)
        {
            drawList.AddText(pos + new Vector2(-1f, 0f), shadowCol, text);
            drawList.AddText(pos + new Vector2(1f, 0f), shadowCol, text);
            drawList.AddText(pos + new Vector2(0f, -1f), shadowCol, text);
            drawList.AddText(pos + new Vector2(0f, 1f), shadowCol, text);
        }

        drawList.AddText(pos, color, text);
    }

    private static void CollectProjected(
        in WorldProjection projection,
        Vector2 viewportOrigin,
        Vector3 worldA,
        Vector3 worldB,
        Span<Vector2> starts,
        Span<Vector2> ends,
        ref int count)
    {
        if (projection.TryProjectSegment(worldA, worldB, out var sa, out var sb))
        {
            starts[count] = sa + viewportOrigin;
            ends[count] = sb + viewportOrigin;
            count++;
        }
    }

    private static void EmitOutlinedSegments(
        ImDrawListPtr drawList,
        ReadOnlySpan<Vector2> starts,
        ReadOnlySpan<Vector2> ends,
        uint color,
        float thickness,
        float outlineExtra)
    {
        if (starts.IsEmpty)
            return;

        if (outlineExtra > 0f)
        {
            var outlineCol = ComputeOutlineColor(color);
            if (outlineCol != 0u)
            {
                var outlineThick = thickness + outlineExtra;
                for (var i = 0; i < starts.Length; i++)
                    drawList.AddLine(starts[i], ends[i], outlineCol, outlineThick);
            }
        }

        for (var i = 0; i < starts.Length; i++)
            drawList.AddLine(starts[i], ends[i], color, thickness);
    }

    private static uint PackChannel(float value)
    {
        if (!float.IsFinite(value))
            return 0u;

        return (uint)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
    }

    private static uint LerpByte(uint a, uint b, float t)
        => (uint)MathF.Round(a + (((float)b - a) * t));

    private static bool IsFinite(Vector2 v)
        => float.IsFinite(v.X) && float.IsFinite(v.Y);

    private static bool IsFinite(Vector3 v)
        => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
