using System.Numerics;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.Mechanics.Tests;

/// <summary>
/// 复现错峰多波巨型圆形覆盖（如 M7N 42286 爆炸三连错峰大圆）下，Wave 0 降级误判原地 L0Stay 导致后续波次无解吃伤的纯库回归测试。
/// </summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class StaggeredMultiWavePrePositionRegressionTests
{
    private static readonly ArenaBounds P1Arena = ArenaBounds.CreateRect(new Vector2(100f, 100f), 20f, 20f);
    private static readonly Vector2 Bomb1Pos = new(86.14f, 108.00f);
    private static readonly Vector2 Bomb2Pos = new(113.85f, 108.00f);
    private static readonly Vector2 Bomb3Pos = new(99.99f, 83.97f);
    private const float BombRadius = 25.0f;

    [Fact]
    public void Wave0RelaxedPass_DoesNotFreezeInL0StayWhenDeferredBomb3IsUnescapableAfterBomb2Ends()
    {
        // 复现真实战斗日志 01:32.363 精确快照：
        // Bomb #1 刚结束，玩家位于北缘 (105.53, 83.06)（在 Bomb #2 外 +1.28y，但在 Bomb #3 深处 -19.39y）。
        // 此时西南安全区 (80.5, 100.5) 已对 Bomb #2 与 Bomb #3 同时安全，但 6.0y/s 步行略超 4.64s 快照窗。
        // 求解器绝不能在 Wave 0 降级中短路返回 L0Stay 原地发呆 2.5s，必须立刻朝西南双安全区撤离并申请疾跑。
        var domain = WalkableDomain.FromArena(P1Arena);
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var cfg = SolverConfig.Default with { SafetyMarginYalms = 0.25f, SnapshotCushionSec = 0.45f, TurretModeEnabled = true };
        var combat = CombatValueField.CreateCaster(
            new Vector2(100f, 100f), targetHitboxRadiusYalms: 3.0f,
            isCasting: true, remainingCastSec: 1.2f, slidecastReachYalms: 2.7f);

        const float nowSec = 92.363f;
        var bomb2 = HazardPrimitive.CreateCircle(Bomb2Pos, BombRadius, startSec: 94.505f, endSec: 94.855f, id: 42286u);
        var bomb3 = HazardPrimitive.CreateCircle(Bomb3Pos, BombRadius, startSec: 97.004f, endSec: 97.354f, id: 42287u);
        ReadOnlySpan<HazardPrimitive> hazards = [bomb2, bomb3];

        var player = new SolverPlayerState
        {
            Position = new Vector2(105.53f, 83.06f),
            MoveSpeedYalmsPerSec = 6.0f,
            IsCasting = true,
            RemainingCastSec = 1.2f,
            EffectiveGcdSec = 2.5f
        };

        var res = solver.Solve(ws, in domain, hazards, HardConstraintBuffer.Empty, in combat, in player, nowSec, in cfg);

        Assert.NotEqual(SolveTier.L0Stay, res.Tier);
        Assert.NotEqual(SolveTier.Unavoidable, res.Tier);
        Assert.True(res.PlanNeedsMove, $"Expected immediate move out of Bomb #3 instead of L0Stay, got tier={res.Tier}.");
        Assert.True(res.NeedsMove, "Expected NeedsMove=true because waiting for Bomb #2 is lethal.");
        Assert.True(res.WantSprint, "Expected WantSprint=true to cross 30.5y before Bomb #3 snapshot.");
        Assert.True(res.EarliestThreatSec <= 97.05f, $"Expected deferred Bomb #3 deadline <= 97.05s, got {res.EarliestThreatSec:F2}s.");
        Assert.True(
            bomb2.SignedDistance(res.TargetPoint) >= cfg.SafetyMarginYalms - 0.05f,
            $"Target {res.TargetPoint} must stay outside Bomb #2 (sdf={bomb2.SignedDistance(res.TargetPoint):F2}).");
        Assert.True(
            bomb3.SignedDistance(res.TargetPoint) >= cfg.SafetyMarginYalms - 0.05f,
            $"Target {res.TargetPoint} must exit Bomb #3 (sdf={bomb3.SignedDistance(res.TargetPoint):F2}).");

        // 沿求解器指令闭环推进至 Bomb #3 判定结束（触发 WantSprint 时按 7.8y/s 疾跑）：验证两颗炸弹均零命中。
        var pos = player.Position;
        var sprintActive = false;
        var runCombat = CombatValueField.CreateRanged(new Vector2(100f, 100f), maxRangeYalms: 25f);
        const float dt = 0.05f;
        var bomb2Checked = false;
        var bomb3Checked = false;
        var active = new HazardPrimitive[2];
        for (var t = nowSec; t <= 97.50f; t += dt)
        {
            // 先在炸弹判定时刻检验当前位置，再移除已结算炸弹并推进下一帧位移。
            if (!bomb2Checked && t >= bomb2.EndSec)
            {
                bomb2Checked = true;
                Assert.True(bomb2.SignedDistance(pos) >= 0f, $"Hit by Bomb #2 at t={t:F2}s, pos={pos}, sdf={bomb2.SignedDistance(pos):F2}.");
            }
            if (!bomb3Checked && t >= bomb3.EndSec)
            {
                bomb3Checked = true;
                Assert.True(bomb3.SignedDistance(pos) >= 0f, $"Hit by Bomb #3 at t={t:F2}s, pos={pos}, sdf={bomb3.SignedDistance(pos):F2}.");
            }

            var curSpeed = sprintActive ? cfg.SprintSpeedYalmsPerSec : 6.0f;
            var curPlayer = SolverPlayerState.Standing(pos, curSpeed);
            var n = 0;
            if (t < bomb2.EndSec) active[n++] = bomb2;
            if (t < bomb3.EndSec) active[n++] = bomb3;

            var stepRes = solver.Solve(ws, in domain, active.AsSpan(0, n), HardConstraintBuffer.Empty, in runCombat, in curPlayer, t, in cfg);
            if (stepRes.WantSprint)
                sprintActive = true;
            if (stepRes.NeedsMove)
            {
                var delta = stepRes.NextWaypoint - pos;
                var len = delta.Length();
                var stepDist = curSpeed * dt;
                pos = len <= stepDist ? stepRes.NextWaypoint : pos + (delta * (stepDist / len));
            }
        }

        Assert.True(bomb2Checked && bomb3Checked);
    }

    [Fact]
    public void ThreeStaggeredWallClampedBombs_PrePositionsDuringWave0AndEscapesAllWithoutSprint()
    {
        // 从 Bomb #3 刚开始读条的 88.393s 闭环模拟（全程仅 6.0y/s 常规步行、不使用疾跑）：
        // 88.393s..92.350s 三弹叠满全场时，求解器必须在北缘安全带内提前向西北预站位，
        // 使 Bomb #1 于 92.350s 结束后无需疾跑即可步行安全撤入西南安全区，三弹全零命中。
        var domain = WalkableDomain.FromArena(P1Arena);
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var cfg = SolverConfig.Default with { SafetyMarginYalms = 0.25f, SnapshotCushionSec = 0.45f, TurretModeEnabled = true };
        var combat = CombatValueField.CreateRanged(new Vector2(100f, 100f), maxRangeYalms: 25f);

        var bomb1 = HazardPrimitive.CreateCircle(Bomb1Pos, BombRadius, startSec: 92.000f, endSec: 92.350f, id: 42286u);
        var bomb2 = HazardPrimitive.CreateCircle(Bomb2Pos, BombRadius, startSec: 94.505f, endSec: 94.855f, id: 42287u);
        var bomb3 = HazardPrimitive.CreateCircle(Bomb3Pos, BombRadius, startSec: 97.004f, endSec: 97.354f, id: 42288u);

        var pos = new Vector2(105.53f, 83.06f);
        const float walkSpeed = 6.0f;
        const float dt = 0.05f;
        var checked1 = false;
        var checked2 = false;
        var checked3 = false;

        var active = new HazardPrimitive[3];
        for (var t = 88.40f; t <= 97.50f; t += dt)
        {
            // 先在炸弹判定时刻检验当前位置，再移除已结算炸弹并推进下一帧位移。
            if (!checked1 && t >= bomb1.EndSec)
            {
                checked1 = true;
                Assert.True(bomb1.SignedDistance(pos) >= 0f, $"Hit by Bomb #1 at t={t:F2}s, pos={pos}, sdf={bomb1.SignedDistance(pos):F2}.");
                Assert.True(pos.X < 98.0f, $"Expected player to pre-position west along North wall before Bomb #1 ended, got pos={pos}.");
            }
            if (!checked2 && t >= bomb2.EndSec)
            {
                checked2 = true;
                Assert.True(bomb2.SignedDistance(pos) >= 0f, $"Hit by Bomb #2 at t={t:F2}s, pos={pos}, sdf={bomb2.SignedDistance(pos):F2}.");
            }
            if (!checked3 && t >= bomb3.EndSec)
            {
                checked3 = true;
                Assert.True(bomb3.SignedDistance(pos) >= 0f, $"Hit by Bomb #3 without Sprint at t={t:F2}s, pos={pos}, sdf={bomb3.SignedDistance(pos):F2}.");
            }

            var n = 0;
            if (t < bomb1.EndSec) active[n++] = bomb1;
            if (t < bomb2.EndSec) active[n++] = bomb2;
            if (t < bomb3.EndSec) active[n++] = bomb3;

            var player = SolverPlayerState.Standing(pos, walkSpeed);
            var res = solver.Solve(ws, in domain, active.AsSpan(0, n), HardConstraintBuffer.Empty, in combat, in player, t, in cfg);
            if (res.NeedsMove)
            {
                var delta = res.NextWaypoint - pos;
                var len = delta.Length();
                var stepDist = walkSpeed * dt;
                pos = len <= stepDist ? res.NextWaypoint : pos + (delta * (stepDist / len));
            }
        }

        Assert.True(checked1 && checked2 && checked3);
    }

    [Fact]
    public void Wave0RelaxedPass_StaysPutWithoutJitterWhenAlreadyAtOptimalWave0Boundary()
    {
        // 反向边界验证：Wave 0 覆盖 X <= 106（t=2.5..3.0s），Wave 1 覆盖 X >= 94（t=3.8..4.3s）；
        // 两波重叠带达 12y，常规步行在 Wave 0 结束后无法跨过 12y，外层必进入 Wave 0 降级；
        // 但玩家已站在最优 Wave 0 安全边界 (106.5, 100)，没有任何 Wave 0 安全点能再显著缩短 Wave 1 逃生距离，必须稳态 L0Stay 不抖动。
        var domain = WalkableDomain.FromArena(P1Arena);
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var cfg = SolverConfig.Default with { SafetyMarginYalms = 0.25f, SnapshotCushionSec = 0.45f };

        var wave0West = HazardPrimitive.CreateRect(new Vector2(93f, 100f), 0f, 20f, 13f, 20f, startSec: 2.5f, endSec: 3.0f, id: 1u);
        var wave1East = HazardPrimitive.CreateRect(new Vector2(107f, 100f), 0f, 20f, 13f, 20f, startSec: 3.8f, endSec: 4.3f, id: 2u);
        ReadOnlySpan<HazardPrimitive> hazards = [wave0West, wave1East];

        var player = SolverPlayerState.Standing(new Vector2(106.5f, 100f), moveSpeedYalmsPerSec: 6.0f);
        var res = solver.Solve(ws, in domain, hazards, GoalSpec.None(), in player, nowSec: 0f, in cfg);

        Assert.Equal(SolveTier.L0Stay, res.Tier);
        Assert.False(res.PlanNeedsMove);
        Assert.False(res.NeedsMove);
    }

    [Fact]
    public void DeferredWavePrePositionHotPath_IsZeroAllocation()
    {
        var domain = WalkableDomain.FromArena(P1Arena);
        var solver = new HybridAvoidanceSolver();
        var ws = new SolverWorkspace();
        var cfg = SolverConfig.Default with { SafetyMarginYalms = 0.25f, SnapshotCushionSec = 0.45f, TurretModeEnabled = true };
        var combat = CombatValueField.CreateRanged(new Vector2(100f, 100f), maxRangeYalms: 25f);
        var bomb2 = HazardPrimitive.CreateCircle(Bomb2Pos, BombRadius, startSec: 94.505f, endSec: 94.855f, id: 42286u);
        var bomb3 = HazardPrimitive.CreateCircle(Bomb3Pos, BombRadius, startSec: 97.004f, endSec: 97.354f, id: 42287u);
        ReadOnlySpan<HazardPrimitive> hazards = [bomb2, bomb3];
        var player = SolverPlayerState.Standing(new Vector2(105.53f, 83.06f), moveSpeedYalmsPerSec: 6.0f);

        // Warmup JIT & caches
        var warm = solver.Solve(ws, in domain, hazards, HardConstraintBuffer.Empty, in combat, in player, nowSec: 92.363f, in cfg);
        Assert.True(warm.PlanNeedsMove);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 16; i++)
        {
            solver.ResetHysteresis();
            _ = solver.Solve(ws, in domain, hazards, HardConstraintBuffer.Empty, in combat, in player, nowSec: 92.363f, in cfg);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }
}
