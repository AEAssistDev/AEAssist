using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// E1（`docs/plans/2026-10-23-window-order-and-dot-timing.md` §5）的读数、三臂计划构造与判定。
//
// 四块必须成立的性质：
//   1. `EpisodeOptions.WatchWindows` 是**只读观测面**：切成覆盖全场的若干窗，窗内期望伤害之和 ≈ 整场
//      `ExpectedDamage`（相邻窗用同一个边界快照，不重不漏），且单窗非负；
//   2. `move-force`：`slots` 长度 = 窗内 GCD 提交数、只有末槽是窗前最后一发 DoT，ban 到基线末发 GCD；
//   3. `move-natural`：没有 plan，ban 只到窗起点（不含 start）；`clip`：没有 ban，强制槽 =
//      窗内**最后一个 Filler 意图**的 GCD；窗内没有 Filler ⇒ 如实返回 `no-filler-slot`；
//   4. 判定按 §5.3 写死：中位 `Σ_窗 Δ / obj_A ≥ 0.5 %` **且**方向一致率 ≥ 70 % 才是 `lever`；
//      0 个有效窗是 `no-object`。
//
// 不在这里跑 20 条 parse 的完整实验（那是 `dot-timing` 的 CLI 冒烟）：这里的 episode 最长 12 秒。
public class DotTimingTests
{
    // 研究 profile 是训练器的唯一口径：与命令行 `--allow-research` 同一个开关。
    static DotTimingTests() => TrainingWorld.Configure(allowResearch: true);

    private static uint CanonicalId(BardAction action) => BardActions.Of(action).CanonicalId;

    private static DotTimingExperiment.WindowDelta Window(
        int parse, double delta, double objective, bool valid = true) => new(parse, delta, objective, valid);

    // 窗口 [5_000, 25_000) 的合成轨迹：窗前 6 秒里 last DoT = iron-jaws（3_000）；
    // 窗内 3 发 GCD：apex-arrow（Burst）/ burst-shot（Filler）/ apex-arrow（Burst）。
    private static List<EpisodeTrace> SyntheticTrace() =>
    [
        new(1_000, CanonicalId(BardAction.CausticBite), true),      // 回看窗里的 DoT
        new(3_000, CanonicalId(BardAction.IronJaws), true),         // 回看窗里**最后**一发 DoT
        new(4_500, CanonicalId(BardAction.BurstShot), true),        // 回看窗里的普通 GCD
        new(5_000, CanonicalId(BardAction.RagingStrikes), false),   // 窗起点：oGCD 不占 GCD 槽
        new(5_500, CanonicalId(BardAction.ApexArrow), true),        // 窗内第 0 槽（Burst）
        new(8_000, CanonicalId(BardAction.BurstShot), true),        // 窗内第 1 槽（Filler，最后一个）
        new(11_900, CanonicalId(BardAction.ApexArrow), true),       // 窗内第 2 槽（Burst）
        new(25_100, CanonicalId(BardAction.BurstShot), true),       // 窗外，不计
    ];

    [Fact]
    public void WindowExpectedDamagePartitionsAWholeEpisode()
    {
        const int durationMs = 12_000;
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        // 四段首尾相接、覆盖整场：每一段的终点快照就是下一段的起点快照。
        var options = new EpisodeOptions(
            DurationMs: durationMs,
            OpenerPlanKey: null,
            WatchWindows: [(0, 3_000), (3_000, 6_000), (6_000, 9_000), (9_000, 12_000)]);
        var result = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), openerPlanKey: null, pullReady: true)
            .Run(options, scenario);

        Assert.Equal(4, result.WindowExpectedDamage.Count);
        Assert.All(result.WindowExpectedDamage, value => Assert.True(value >= 0d, $"window damage must be >= 0, got {value}"));
        Assert.True(result.ExpectedDamage > 0d);
        var sum = result.WindowExpectedDamage.Sum();
        Assert.True(
            Math.Abs(sum - result.ExpectedDamage) <= result.ExpectedDamage * 0.01,
            $"sum(window)={sum} expected={result.ExpectedDamage} (tolerance <= 1%)");
        // 边界对齐时是精确划分，不是"1 % 以内"：差值只可能来自浮点末位。
        Assert.Equal(result.ExpectedDamage, sum, 6);

        // 不给观察窗 = 空数组（不是 null、不是一场的空窗），读数与不传时逐位相同。
        var noWatch = new BardEpisodeRunner(BardPolicy.Create(BardTuning.Prior), openerPlanKey: null, pullReady: true)
            .Run(new EpisodeOptions(DurationMs: 6_000, OpenerPlanKey: null), EpisodeScenario.Free with { DurationMs = 6_000 });
        Assert.Empty(noWatch.WindowExpectedDamage);
    }

    [Fact]
    public void TheMoveForcePlanMovesTheLastPreWindowDotIntoTheLastSlot()
    {
        var planned = DotTimingExperiment.BuildWindowPlan(
            SyntheticTrace(), 5_000, DotTimingExperiment.DotArm.MoveForce, out var skipReason);
        Assert.Null(skipReason);
        Assert.True(planned.HasValue);
        var window = planned!.Value;

        Assert.Equal(3, window.GcdCount);          // oGCD 与窗外那一发都不算
        Assert.Equal(11_900, window.LastAtMs);
        Assert.Equal(3_000, window.TPreMs);        // [5_000-6_000, 5_000) 里最后一发 DoT
        Assert.Equal(BardAction.IronJaws, window.DotAction);

        // 只有最后一槽受约束，其余 null = 不约束（前缀数组表达不了"只有末槽"）。
        Assert.NotNull(window.Plan);
        Assert.Equal(3, window.Plan!.Slots.Count);
        Assert.Null(window.Plan.Slots[0]);
        Assert.Null(window.Plan.Slots[1]);
        Assert.Equal(BardAction.IronJaws, window.Plan.Slots[2]);
        Assert.Equal(5_000, window.Plan.WindowStartMs);
        Assert.Equal(25_000, window.Plan.WindowEndMs);

        // ban 从 t_pre 到基线窗内最后一发 GCD（把窗外的刷新也禁掉，只有 forced 末槽能刷）。
        Assert.NotNull(window.Ban);
        Assert.Equal(3_000, window.Ban!.FromMs);
        Assert.Equal(11_900, window.Ban.ToMs);
        Assert.Equal(3, window.Ban.Actions.Count);
        Assert.Contains(BardAction.Stormbite, window.Ban.Actions);
        Assert.Contains(BardAction.CausticBite, window.Ban.Actions);
        Assert.Contains(BardAction.IronJaws, window.Ban.Actions);

        // 窗前没有 DoT：返回 null，原因单列（**不是** Δ=0，也不是"空窗"）。
        var withoutDot = SyntheticTrace().Where(entry => entry.AtMs >= 4_500).ToList();
        var missing = DotTimingExperiment.BuildWindowPlan(
            withoutDot, 5_000, DotTimingExperiment.DotArm.MoveForce, out var missingReason);
        Assert.Null(missing);
        Assert.Equal("no-movable-refresh", missingReason);

        // 窗内没有 GCD 提交：空窗与"没有可移动刷新"分开报。
        var empty = DotTimingExperiment.BuildWindowPlan(
            [new EpisodeTrace(1_000, CanonicalId(BardAction.IronJaws), true)],
            5_000, DotTimingExperiment.DotArm.MoveForce, out var emptyReason);
        Assert.Null(empty);
        Assert.Equal("empty-window", emptyReason);
    }

    [Fact]
    public void TheMoveNaturalArmBansOnlyUpToTheWindowStartAndForcesNothing()
    {
        var planned = DotTimingExperiment.BuildWindowPlan(
            SyntheticTrace(), 5_000, DotTimingExperiment.DotArm.MoveNatural, out var skipReason);
        Assert.Null(skipReason);
        Assert.True(planned.HasValue);
        var window = planned!.Value;

        // 没有 plan：窗内刷不刷、刷哪一条由策略自己决定。
        Assert.Null(window.Plan);
        Assert.NotNull(window.Ban);
        // ban 到窗起点（**不含** start）：窗外那次刷新被禁掉，窗内不受约束。
        Assert.Equal(3_000, window.Ban!.FromMs);
        Assert.Equal(5_000, window.Ban.ToMs);
        Assert.Contains(BardAction.IronJaws, window.Ban.Actions);
        Assert.Equal(-1, window.FillerSlot);
        Assert.Equal(3, window.GcdCount);
    }

    [Fact]
    public void TheClipArmForcesTheLastFillerSlotAndDoesNotBan()
    {
        var planned = DotTimingExperiment.BuildWindowPlan(
            SyntheticTrace(), 5_000, DotTimingExperiment.DotArm.Clip, out var skipReason);
        Assert.Null(skipReason);
        Assert.True(planned.HasValue);
        var window = planned!.Value;

        // 窗内第 1 槽（8_000，burst-shot）是最后一个 Filler；第 2 槽 apex-arrow 是 Burst。
        Assert.Equal(1, window.FillerSlot);
        Assert.NotNull(window.Plan);
        Assert.Equal(3, window.Plan!.Slots.Count);
        Assert.Null(window.Plan.Slots[0]);
        Assert.Equal(BardAction.IronJaws, window.Plan.Slots[1]);
        Assert.Null(window.Plan.Slots[2]);
        Assert.Equal(5_000, window.Plan.WindowStartMs);
        Assert.Equal(25_000, window.Plan.WindowEndMs);
        // 不 ban：窗外那次刷新保留，窗内再补一次（提前重刷 = clip）。
        Assert.Null(window.Ban);

        // 窗内没有任何 Filler 意图的 GCD ⇒ 如实返回 no-filler-slot（不是 0，也不是跳过整个 parse）。
        var noFiller = SyntheticTrace();
        noFiller[5] = new EpisodeTrace(8_000, CanonicalId(BardAction.ApexArrow), true);
        var missing = DotTimingExperiment.BuildWindowPlan(
            noFiller, 5_000, DotTimingExperiment.DotArm.Clip, out var missingReason);
        Assert.Null(missing);
        Assert.Equal("no-filler-slot", missingReason);
    }

    [Fact]
    public void TheVerdictUsesTheWrittenMedianAndDirectionGate()
    {
        // 10 个有效窗（每条 parse 一窗）：6 正 4 负 ⇒ 方向一致率 60 % < 70 %。
        // 即使中位 2 % ≥ 0.5 %，按 §5.3 写死的门也**不是**杠杆——6/10 就是 60 %，不能凑成杠杆。
        var sixOfTen = new List<DotTimingExperiment.WindowDelta>();
        for (var index = 0; index < 10; index++)
            sixOfTen.Add(Window(index, index < 6 ? 20d : -10d, 1_000d));
        var blockedByDirection = DotTimingExperiment.Decide(sixOfTen);
        Assert.Equal("not-lever", blockedByDirection.Value);
        Assert.True(blockedByDirection.Median >= DotTimingExperiment.LeverMedian);
        Assert.Equal(0.6, blockedByDirection.PositiveShare, 6);
        Assert.Equal(10, blockedByDirection.ValidWindows);

        // 7 正 3 负 = 70 % 且中位 2 % ⇒ 杠杆。
        var sevenOfTen = new List<DotTimingExperiment.WindowDelta>();
        for (var index = 0; index < 10; index++)
            sevenOfTen.Add(Window(index, index < 7 ? 20d : -10d, 1_000d));
        var lever = DotTimingExperiment.Decide(sevenOfTen);
        Assert.Equal("lever", lever.Value);
        Assert.Equal(0.7, lever.PositiveShare, 6);

        // 5 正 5 负且中位 < 0.5 % ⇒ 不是杠杆。
        var fiveOfFive = new List<DotTimingExperiment.WindowDelta>();
        for (var index = 0; index < 10; index++)
            fiveOfFive.Add(Window(index, index < 5 ? 20d : -50d, 1_000d));
        Assert.Equal("not-lever", DotTimingExperiment.Decide(fiveOfFive).Value);

        // 单窗 Δ/obj_A 被整场摊薄：两个窗各 0.3 %、同一条 parse ⇒ Σ = 0.6 % ≥ 0.5 % ⇒ 杠杆。
        var aggregated = new List<DotTimingExperiment.WindowDelta>
        {
            Window(0, 3d, 1_000d),
            Window(0, 3d, 1_000d),
        };
        var sumVerdict = DotTimingExperiment.Decide(aggregated);
        Assert.Equal("lever", sumVerdict.Value);
        Assert.Equal(1, sumVerdict.ParsesWithValidWindows);

        // 0 个有效窗 ⇒ 无对象（不是"不是杠杆"）。
        Assert.Equal("no-object", DotTimingExperiment.Decide([]).Value);
        Assert.Equal("no-object", DotTimingExperiment.Decide([Window(0, 20d, 1_000d, valid: false)]).Value);
    }
}
