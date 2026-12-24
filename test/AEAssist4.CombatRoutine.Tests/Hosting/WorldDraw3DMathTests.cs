using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Safety;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Hosting;

/// <summary>验证 <see cref="WorldDraw3D"/> 的纯数学颜色打包、7 档紧迫度视觉、3D 人字纹几何、世界虚线与近平面裁剪行为。</summary>
public sealed class WorldDraw3DMathTests
{
    [Fact]
    public void PackColorProducesImGuiAbgrOrderAndClampsInvalidInputs()
    {
        var packed = WorldDraw3D.PackColor(new Vector4(1f, 0.5f, 0f, 0.75f));

        Assert.Equal(255u, packed & 0xFFu);
        Assert.Equal(128u, (packed >> 8) & 0xFFu);
        Assert.Equal(0u, (packed >> 16) & 0xFFu);
        Assert.Equal(191u, (packed >> 24) & 0xFFu);

        var clamped = WorldDraw3D.PackColor(new Vector4(float.NaN, -1f, 2f, float.PositiveInfinity));
        Assert.Equal(0u, clamped & 0xFFu);
        Assert.Equal(0u, (clamped >> 8) & 0xFFu);
        Assert.Equal(255u, (clamped >> 16) & 0xFFu);
        Assert.Equal(0u, (clamped >> 24) & 0xFFu);
    }

    [Fact]
    public void ComputeOutlineColorScalesAlphaWithForegroundAndUsesCharcoalBase()
    {
        var opaqueFg = WorldDraw3D.PackColor(UiColors.Success);
        var halfFg = WorldDraw3D.PackColor(UiColors.Success with { W = 0.5f });
        var invisibleFg = WorldDraw3D.PackColor(UiColors.Success with { W = 0f });

        var outlineOpaque = WorldDraw3D.ComputeOutlineColor(opaqueFg);
        var outlineHalf = WorldDraw3D.ComputeOutlineColor(halfFg);
        var outlineZero = WorldDraw3D.ComputeOutlineColor(invisibleFg);

        Assert.Equal(0u, outlineZero);
        Assert.Equal((uint)MathF.Round(UiColors.IslandSurface.X * 255f), outlineOpaque & 0xFFu);
        Assert.Equal((uint)MathF.Round(UiColors.IslandSurface.Y * 255f), (outlineOpaque >> 8) & 0xFFu);
        Assert.Equal((uint)MathF.Round(UiColors.IslandSurface.Z * 255f), (outlineOpaque >> 16) & 0xFFu);

        var opaqueAlpha = (outlineOpaque >> 24) & 0xFFu;
        var halfAlpha = (outlineHalf >> 24) & 0xFFu;
        Assert.InRange(opaqueAlpha, 175u, 190u);
        Assert.True(halfAlpha < opaqueAlpha && halfAlpha >= 85u);
    }

    [Fact]
    public void ComputeUrgencyVisualCoversAllSevenTiersWithNonGlaringColorsAndSmoothBreathing()
    {
        // 0 = None
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyNone, 0.5f, 1.0f, out var noneCol, out var nonePulse, out var noneWidth);
        Assert.Equal(0u, noneCol);
        Assert.Equal(0f, nonePulse);
        Assert.Equal(1f, noneWidth);

        // 1 = PreviewHold: 稳定低透明预告，不随时间闪烁
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyPreviewHold, 0.8f, 0.0f, out var prevCol0, out var prevPulse0, out var prevW);
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyPreviewHold, 0.8f, 0.2f, out var prevCol1, out var prevPulse1, out _);
        Assert.Equal(prevCol0, prevCol1);
        Assert.Equal(0f, prevPulse0);
        Assert.Equal(0f, prevPulse1);
        Assert.True(prevW < 1f);
        Assert.InRange((prevCol0 >> 24) & 0xFFu, 110u, 150u);

        // 2 = Comfortable: 翡翠绿基调，无脉动
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyComfortable, 0f, 1.0f, out var comfCol, out var comfPulse, out var comfW);
        Assert.Equal(0f, comfPulse);
        Assert.Equal(1f, comfW);
        Assert.True(((comfCol >> 8) & 0xFFu) > (comfCol & 0xFFu)); // G > R

        // 3 = Tightening: 琥珀过渡到柔和珊瑚红，无脉动且非纯刺眼红 (#FF0000)
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyTightening, 0f, 1.0f, out var tightLow, out var tightPulse, out _);
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyTightening, 1f, 1.0f, out var tightHigh, out _, out _);
        Assert.Equal(0f, tightPulse);
        Assert.NotEqual(tightLow, tightHigh);
        Assert.True(((tightHigh >> 16) & 0xFFu) >= 90u); // 保留蓝通道形成柔和珊瑚色

        // 4 = Critical & 5 = SprintRequired: 平滑呼吸脉动，永不归零硬闪
        var minCritAlpha = 255u;
        var maxCritAlpha = 0u;
        var minSprintAlpha = 255u;
        var maxSprintAlpha = 0u;
        for (var i = 0; i < 40; i++)
        {
            var now = i * 0.025f;
            WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyCritical, 0.9f, now, out var critCol, out var critPulse, out var critW);
            var critAlpha = (critCol >> 24) & 0xFFu;
            minCritAlpha = Math.Min(minCritAlpha, critAlpha);
            maxCritAlpha = Math.Max(maxCritAlpha, critAlpha);
            Assert.InRange(critPulse, 0f, 1f);
            Assert.True(critW >= 1.05f);
            Assert.True(((critCol >> 16) & 0xFFu) >= 100u); // 柔和珊瑚玫红，非纯红

            WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencySprintRequired, 1.0f, now, out var sprintCol, out var sprintPulse, out var sprintW);
            var sprintAlpha = (sprintCol >> 24) & 0xFFu;
            minSprintAlpha = Math.Min(minSprintAlpha, sprintAlpha);
            maxSprintAlpha = Math.Max(maxSprintAlpha, sprintAlpha);
            Assert.InRange(sprintPulse, 0f, 1f);
            Assert.True(sprintW >= 1.12f);
        }

        Assert.True(minCritAlpha >= 140u, $"Critical alpha dropped too low ({minCritAlpha}), causing hard blink.");
        Assert.True(maxCritAlpha - minCritAlpha >= 70u, "Critical breathing pulse range too narrow.");
        Assert.True(minSprintAlpha >= 135u, $"Sprint alpha dropped too low ({minSprintAlpha}), causing hard blink.");
        Assert.True(maxSprintAlpha - minSprintAlpha >= 80u, "Sprint breathing pulse range too narrow.");

        // 6 = Unavoidable 与非有限输入安全处理
        WorldDraw3D.ComputeUrgencyVisual(WorldDraw3D.UrgencyUnavoidable, float.NaN, float.PositiveInfinity, out var unavCol, out var unavPulse, out var unavW);
        Assert.NotEqual(0u, unavCol);
        Assert.True(float.IsFinite(unavPulse) && float.IsFinite(unavW));
    }

    [Fact]
    public void ComputeChevronGeometryAlignsWithPushAndPullDirectionsWithinBounds()
    {
        var start = new Vector2(2f, -3f);
        var end = new Vector2(12f, -3f); // 正东 10y 击退
        var count = WorldDraw3D.ComputeChevronLayout(start, end, spacingYalms: 1.1f, maxChevrons: 24, out var dir, out var right, out var totalLen, out var step);

        Assert.Equal(10f, totalLen, precision: 3);
        Assert.Equal(9, count);
        Assert.Equal(new Vector2(1f, 0f), dir);

        const float groundY = 4.5f;
        for (var i = 0; i < count; i++)
        {
            WorldDraw3D.ComputeChevronGeometry(
                start, dir, right, groundY, i, count, step,
                halfWidthYalms: 0.55f, chevronLengthYalms: 0.45f, nowSec: 0.25f, waveHz: 2.5f,
                out var left, out var tip, out var rightPt, out var wave);

            Assert.Equal(groundY + WorldDraw3D.GroundLiftY, left.Y, precision: 4);
            Assert.Equal(groundY + WorldDraw3D.GroundLiftY, tip.Y, precision: 4);
            Assert.Equal(groundY + WorldDraw3D.GroundLiftY, rightPt.Y, precision: 4);

            // 尖端严格在基边前方，且不越出 [start.X, end.X]。
            Assert.True(tip.X > left.X && tip.X > rightPt.X);
            Assert.InRange(tip.X, start.X, end.X);
            Assert.InRange(left.X, start.X, end.X);

            // 左右翼严格对称于中轴线 Z = -3。
            Assert.Equal(left.X, rightPt.X, precision: 4);
            Assert.Equal(start.Y, (left.Z + rightPt.Z) * 0.5f, precision: 4);
            Assert.Equal(1.10f, MathF.Abs(rightPt.Z - left.Z), precision: 3);
            Assert.InRange(wave, 0f, 1f);
        }

        // 反向拉拽（end -> start）：尖端指向 -X 方向。
        var pullCount = WorldDraw3D.ComputeChevronLayout(end, start, spacingYalms: 1.1f, maxChevrons: 24, out var pullDir, out var pullRight, out _, out var pullStep);
        Assert.Equal(count, pullCount);
        WorldDraw3D.ComputeChevronGeometry(
            end, pullDir, pullRight, groundY, 0, pullCount, pullStep,
            0.55f, 0.45f, 0f, 2.5f,
            out var pLeft, out var pTip, out var pRight, out _);
        Assert.True(pTip.X < pLeft.X && pTip.X < pRight.X);
    }

    [Fact]
    public void ComputeChevronWaveTravelsForwardFromStartToEnd()
    {
        var start = Vector2.Zero;
        var end = new Vector2(0f, 12f);
        var count = WorldDraw3D.ComputeChevronLayout(start, end, spacingYalms: 1.0f, maxChevrons: 24, out var dir, out var right, out _, out var step);
        Assert.Equal(12, count);

        int PeakIndexAt(float t)
        {
            var bestIdx = 0;
            var bestVal = -1f;
            for (var i = 0; i < count; i++)
            {
                WorldDraw3D.ComputeChevronGeometry(start, dir, right, 0f, i, count, step, 0.5f, 0.4f, t, waveHz: 2.0f, out _, out _, out _, out var wave);
                if (wave > bestVal)
                {
                    bestVal = wave;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        var peakEarly = PeakIndexAt(0.05f);
        var peakLater = PeakIndexAt(0.20f);
        Assert.True(peakLater > peakEarly, $"Expected wave peak to advance forward, got {peakEarly} -> {peakLater}.");
    }

    [Fact]
    public void ComputeChevronLayoutHandlesShortDegenerateAndCappedChains()
    {
        Assert.Equal(0, WorldDraw3D.ComputeChevronLayout(Vector2.Zero, new Vector2(0.05f, 0f), 1.1f, 24, out _, out _, out _, out _));
        Assert.Equal(0, WorldDraw3D.ComputeChevronLayout(new Vector2(float.NaN, 0f), Vector2.One, 1.1f, 24, out _, out _, out _, out _));

        // 短于单步距但大于阈值时仍保留 1 枚居中箭头。
        Assert.Equal(1, WorldDraw3D.ComputeChevronLayout(Vector2.Zero, new Vector2(0.6f, 0f), 1.1f, 24, out _, out _, out _, out _));

        // 超长击退钳制到 maxChevrons 上限。
        Assert.Equal(24, WorldDraw3D.ComputeChevronLayout(Vector2.Zero, new Vector2(100f, 0f), 1.1f, 32, out _, out _, out _, out _));
    }

    [Fact]
    public void ComputeDashedSubdivisionsPreservesUniformWorldSpacingAndCapsLongSegments()
    {
        var shortCount = WorldDraw3D.ComputeDashedSubdivisions(Vector3.Zero, new Vector3(3.6f, 0f, 0f), 0.7f, 0.5f, out var ratio);
        Assert.Equal(3, shortCount);
        Assert.InRange(ratio, 0.55f, 0.62f);

        var longCount = WorldDraw3D.ComputeDashedSubdivisions(Vector3.Zero, new Vector3(120f, 0f, 0f), 0.7f, 0.5f, out _);
        Assert.Equal(WorldDraw3D.MaxDashedSubdivisions, longCount);

        Assert.Equal(0, WorldDraw3D.ComputeDashedSubdivisions(Vector3.Zero, new Vector3(0.01f, 0f, 0f), 0.7f, 0.5f, out _));
    }

    [Fact]
    public void WorldProjectionClipsGroundSegmentCrossingBehindCameraNearPlane()
    {
        // 相机位于 (0, 5, -10) 看向 +Z 原点，视口 1920x1080。
        var view = Matrix4x4.CreateLookAt(new Vector3(0f, 5f, -10f), new Vector3(0f, 0f, 0f), Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 16f / 9f, 0.1f, 200f);
        var wp = new WorldProjection(view * proj, new Vector2(1920f, 1080f));

        var behindCamera = new Vector3(0f, 0f, -20f);
        var inFront = new Vector3(0f, 0f, 5f);

        // 单点投影对相机后方端点失败，但 TryProjectSegment 会沿近平面裁剪并保留可见部分。
        Assert.False(wp.TryProject(behindCamera, out _));
        Assert.True(wp.TryProjectSegment(behindCamera, inFront, out var sa, out var sb, out var clippedStart, out var clippedEnd));
        Assert.True(clippedStart);
        Assert.False(clippedEnd);
        Assert.True(float.IsFinite(sa.X) && float.IsFinite(sa.Y) && float.IsFinite(sb.X) && float.IsFinite(sb.Y));
    }

    [Fact]
    public void FormatCountdownSecondsFormatsZeroAllocAndRejectsInvalidValues()
    {
        Span<char> buf = stackalloc char[16];

        var len1 = WorldDraw3D.FormatCountdownSeconds(1.44f, buf);
        Assert.Equal("1.4s", buf[..len1].ToString());

        var len2 = WorldDraw3D.FormatCountdownSeconds(0f, buf);
        Assert.Equal("0.0s", buf[..len2].ToString());

        var len3 = WorldDraw3D.FormatCountdownSeconds(150f, buf);
        Assert.Equal("99.9s", buf[..len3].ToString());

        Assert.Equal(0, WorldDraw3D.FormatCountdownSeconds(-0.1f, buf));
        Assert.Equal(0, WorldDraw3D.FormatCountdownSeconds(float.NaN, buf));
        Assert.Equal(0, WorldDraw3D.FormatCountdownSeconds(float.PositiveInfinity, buf));
        Assert.Equal(0, WorldDraw3D.FormatCountdownSeconds(1.2f, buf[..3]));
    }
}
