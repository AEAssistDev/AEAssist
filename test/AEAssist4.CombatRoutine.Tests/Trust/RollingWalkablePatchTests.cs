using System.Numerics;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 走廊滚动局部可行走位图（胶囊预填、限流脏格、锚点滑动、Epoch 失效与无 Navex 降级凸包/软障碍）行为测试。
/// </summary>
public sealed class RollingWalkablePatchTests
{
    [Fact]
    public void PrefillFromNavexPolylineStampsTwoYalmCapsuleWithoutOverwritingBlockedWalls()
    {
        var patch = new RollingWalkablePatch();
        patch.UpdateAnchor(Vector2.Zero, sessionEpoch: 1);

        // 先将 (0, 1.5) 标为已确认墙体，胶囊预填绝不可覆盖墙体。
        Assert.True(patch.MarkBlockedAt(new Vector2(0f, 1.5f)));

        ReadOnlySpan<Vector2> path = [new Vector2(-6f, 0f), new Vector2(6f, 0f)];
        var marked = patch.PrefillFromNavexPolyline(path, capsuleRadiusYalms: 2.0f);

        Assert.True(marked > 8);
        Assert.Equal(WalkableCellState.Walkable, patch.GetCellState(new Vector2(0f, 0f)));
        Assert.Equal(WalkableCellState.Walkable, patch.GetCellState(new Vector2(4.5f, 0.5f)));
        Assert.Equal(WalkableCellState.Blocked, patch.GetCellState(new Vector2(0f, 1.5f)));
        Assert.Equal(WalkableCellState.Unknown, patch.GetCellState(new Vector2(0f, 8.0f)));
    }

    [Fact]
    public void CollectDirtyProbeCellsRespectsRateLimitAndSortsNearestFirst()
    {
        var patch = new RollingWalkablePatch();
        patch.UpdateAnchor(Vector2.Zero, sessionEpoch: 1);

        Span<Vector2> probes = stackalloc Vector2[8];
        var count = patch.CollectDirtyProbeCells(Vector2.Zero, probes, maxProbes: 6);

        Assert.Equal(6, count);
        var prevDistSq = 0f;
        for (var i = 0; i < count; i++)
        {
            var dSq = probes[i].LengthSquared();
            Assert.True(dSq >= prevDistSq - 1e-4f);
            prevDistSq = dSq;
            Assert.Equal(WalkableCellState.Unknown, patch.GetCellState(probes[i]));
        }

        // 写回探针结果后，下一轮不应重复返回已探测格。
        for (var i = 0; i < count; i++)
            patch.ApplyProbeResult(probes[i], isWalkable: i % 2 == 0);

        Span<Vector2> nextProbes = stackalloc Vector2[6];
        var nextCount = patch.CollectDirtyProbeCells(Vector2.Zero, nextProbes, maxProbes: 6);
        Assert.Equal(6, nextCount);
        for (var i = 0; i < nextCount; i++)
            Assert.Equal(WalkableCellState.Unknown, patch.GetCellState(nextProbes[i]));
    }

    [Fact]
    public void SlidingAnchorPreservesKnownCellsAndEpochChangeInvalidatesEntirePatch()
    {
        var patch = new RollingWalkablePatch();
        patch.UpdateAnchor(new Vector2(0f, 0f), sessionEpoch: 10);
        patch.MarkWalkableAt(new Vector2(3.2f, 1.7f));
        patch.MarkBlockedAt(new Vector2(4.7f, 1.7f));

        // 玩家平移 3.0y（跨越 2 格），同纪元下重叠区已知格必须保留！
        var invalidatedSameEpoch = patch.UpdateAnchor(new Vector2(3.0f, 0f), sessionEpoch: 10);
        Assert.False(invalidatedSameEpoch);
        Assert.Equal(WalkableCellState.Walkable, patch.GetCellState(new Vector2(3.2f, 1.7f)));
        Assert.Equal(WalkableCellState.Blocked, patch.GetCellState(new Vector2(4.7f, 1.7f)));

        // Navex SessionEpoch 变更后整张 256 格位图必须完全失效清零。
        var invalidatedNewEpoch = patch.UpdateAnchor(new Vector2(3.0f, 0f), sessionEpoch: 11);
        Assert.True(invalidatedNewEpoch);
        Assert.Equal(WalkableCellState.Unknown, patch.GetCellState(new Vector2(3.2f, 1.7f)));
        Assert.Equal(WalkableCellState.Unknown, patch.GetCellState(new Vector2(4.7f, 1.7f)));
    }

    [Fact]
    public void NoNavexFallbackModeUsesFootprintCapsulesEntityConvexHullAndExpiringSoftObstacles()
    {
        var patch = new RollingWalkablePatch { HasNavexSupport = false };
        patch.UpdateAnchor(Vector2.Zero, sessionEpoch: 1);

        // 无足迹且无实体凸包时，未知格在降级模式下不可走。
        Assert.False(patch.ContainsWalkable(new Vector2(5f, 5f), nowSec: 0f));

        // 1. 记录足迹胶囊（沿 X 轴从 0 走到 4）。
        patch.RecordFootprint(new Vector2(0f, 0f));
        patch.RecordFootprint(new Vector2(2f, 0f));
        patch.RecordFootprint(new Vector2(4f, 0f));
        Assert.True(patch.ContainsWalkable(new Vector2(2.5f, 0.8f), nowSec: 0f));

        // 2. 构建队友/怪物保守凸包（外扩 1.5y）。
        ReadOnlySpan<Vector2> entities =
        [
            new Vector2(0f, 0f),
            new Vector2(6f, 0f),
            new Vector2(6f, 6f),
            new Vector2(0f, 6f),
            new Vector2(3f, 3f) // 内部点，凸包应只保留 4 个外顶点
        ];
        var hullVerts = patch.UpdateFallbackEntityHull(entities, expandRadiusYalms: 1.5f);
        Assert.Equal(4, hullVerts);
        Assert.True(patch.ContainsWalkable(new Vector2(3f, 3f), nowSec: 0f));
        Assert.True(patch.ContainsWalkable(new Vector2(7.0f, 3f), nowSec: 0f)); // 凸包边外 1.0y <= 1.5y 外扩
        Assert.False(patch.ContainsWalkable(new Vector2(9.5f, 3f), nowSec: 0f)); // 远离凸包

        // 3. 受阻方向 3s 软障碍：t=1.0s 记录向 +X 受阻，t=2.5s 阻挡同向移动、放行正交方向，t=4.1s 自动过期。
        patch.RecordBlockedDirection(new Vector2(3f, 3f), new Vector2(1f, 0f), nowSec: 1.0f, durationSec: 3.0f);
        Assert.True(patch.IsBlockedBySoftObstacle(new Vector2(3f, 3f), new Vector2(5f, 3.2f), nowSec: 2.5f));
        Assert.False(patch.IsBlockedBySoftObstacle(new Vector2(3f, 3f), new Vector2(3f, 5f), nowSec: 2.5f));
        Assert.False(patch.IsBlockedBySoftObstacle(new Vector2(3f, 3f), new Vector2(5f, 3.2f), nowSec: 4.1f));
    }

    [Fact]
    public void RollingPatchOperationsAreZeroAllocationOnHotPath()
    {
        var patch = new RollingWalkablePatch { HasNavexSupport = false };
        ReadOnlySpan<Vector2> path = [new Vector2(-4f, 0f), new Vector2(4f, 0f)];
        ReadOnlySpan<Vector2> entities = [new Vector2(-3f, -3f), new Vector2(3f, -3f), new Vector2(3f, 3f), new Vector2(-3f, 3f)];
        Span<Vector2> probes = stackalloc Vector2[8];

        // 预热。
        patch.UpdateAnchor(Vector2.Zero, 1);
        patch.PrefillFromNavexPolyline(path);
        patch.CollectDirtyProbeCells(Vector2.Zero, probes, 8);
        patch.UpdateFallbackEntityHull(entities);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 50; i++)
        {
            var pos = new Vector2((i % 5) * 1.6f, 0f);
            patch.UpdateAnchor(pos, 1);
            patch.PrefillFromNavexPolyline(path);
            patch.CollectDirtyProbeCells(pos, probes, 8);
            patch.RecordFootprint(pos);
            patch.UpdateFallbackEntityHull(entities);
            patch.RecordBlockedDirection(pos, new Vector2(0f, 1f), i * 0.1f);
            _ = patch.ContainsWalkable(pos + new Vector2(1f, 1f), i * 0.1f);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }
}
