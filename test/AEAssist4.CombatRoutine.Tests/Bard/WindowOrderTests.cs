using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// E2（`docs/plans/2026-10-23-window-order-and-dot-timing.md` §6）的纯逻辑面：
//
//   1. 前缀槽构造：`N` 个槽里只有前 `prefix.Count` 个被约束，其余 `null`（§4.1 的 `BardAction?[]`），
//      `ForcedGcdPlan.NextForced` 在提交回执推进时逐槽给出强制动作、耗尽后是 null；
//   2. 束剪枝：按目标值降序保留 `B`，平手按动作序列字典序，输入顺序不影响结果（确定性）；
//   3. 一槽候选集 = 策略 top-C ∪ 当时可用的 Maintain（去重、最多 C+3），并记下 DoT 的原始位次；
//   4. §6.4 判定：有效窗上 `median(r_window) ≥ 5 %` 且 `c − a > 0` 的窗 ≥ 70 % 才是 `lever`；
//      分母 0 / 没有完整顺序的窗不可评估、被排除；0 个有效窗是 `no-object`。
//
// 这里**不跑真实束搜索**（那要整条 parse 的 episode，是 `window-order` 的 CLI 冒烟）；本文件不建世界。
public class WindowOrderTests
{
    // ---------------------------------------------------------------- 前缀槽

    [Fact]
    public void PrefixSlotsConstrainOnlyThePrefixAndThePlanWalksThemInOrder()
    {
        // N = 4，前缀两个动作：前两槽被约束，后两槽 null = 不约束。
        var slots = WindowOrderExperiment.BuildPrefixSlots(
            4, [BardAction.IronJaws, BardAction.BurstShot]);
        Assert.Equal(4, slots.Length);
        Assert.Equal(BardAction.IronJaws, slots[0]);
        Assert.Equal(BardAction.BurstShot, slots[1]);
        Assert.Null(slots[2]);
        Assert.Null(slots[3]);

        var plan = new ForcedGcdPlan(3_000, 23_000, slots);
        Assert.Equal(3_000, plan.WindowStartMs);
        Assert.Equal(23_000, plan.WindowEndMs);

        // `NextForced` 随着"世界真的接受了这一发"按序号前进（`NoteSubmitted` 由提交回执调用）。
        Assert.Equal(BardAction.IronJaws, plan.NextForced);
        plan.NoteSubmitted();
        Assert.Equal(BardAction.BurstShot, plan.NextForced);
        plan.NoteSubmitted();
        // 前缀用尽：后面的槽不约束，也不该记 miss。
        Assert.Null(plan.NextForced);
        plan.NoteSubmitted();
        plan.NoteSubmitted();
        Assert.Equal(4, plan.SubmittedGcds);
        Assert.Equal(0, plan.Shortfall);
        Assert.True(plan.IsComplete);

        // 只强制第一槽时，第二发之后 `NextForced` 为 null，而 `Shortfall` 如实报"还没覆盖到的槽"。
        var single = new ForcedGcdPlan(5_000, 25_000, WindowOrderExperiment.BuildPrefixSlots(3, [BardAction.Stormbite]));
        Assert.Equal(3, single.Slots.Count);
        Assert.Equal(BardAction.Stormbite, single.NextForced);
        single.NoteSubmitted();
        Assert.Null(single.NextForced);
        Assert.Equal(2, single.Shortfall);

        // 前缀装不进槽数、槽数为负：都是构造错误，不当成"部分强制"。
        Assert.Throws<ArgumentException>(
            () => WindowOrderExperiment.BuildPrefixSlots(2, [BardAction.BurstShot, BardAction.Stormbite, BardAction.IronJaws]));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowOrderExperiment.BuildPrefixSlots(-1, []));
    }

    // ---------------------------------------------------------------- 束剪枝

    private sealed record BeamNode(double Objective, BardAction[] Order);

    private static IReadOnlyList<BeamNode> Prune(IEnumerable<BeamNode> nodes, int beamWidth) =>
        WindowOrderExperiment.PruneBeam(
            nodes.ToArray(), static node => node.Objective, static node => node.Order, beamWidth);

    private static string Describe(IEnumerable<BeamNode> nodes) =>
        string.Join("|", nodes.Select(node => string.Join(",", node.Order)));

    [Fact]
    public void BeamPruningKeepsBeamWidthAndBreaksTiesByActionSequence()
    {
        var nodes = new List<BeamNode>
        {
            new(10d, [BardAction.BurstShot]),
            new(10d, [BardAction.IronJaws]),
            new(12d, [BardAction.ApexArrow]),
            new(10d, [BardAction.BurstShot, BardAction.Stormbite]),
            new(5d, [BardAction.BurstShot, BardAction.ApexArrow]),
        };

        var beam = Prune(nodes, 3);
        Assert.Equal(3, beam.Count);
        // 12 分最高；10 分三发里 `BurstShot` (0) < `IronJaws` (4)，前缀短者（`BurstShot`）在
        // `[BurstShot, Stormbite]` 之前。5 分被剪掉。
        Assert.Equal(12d, beam[0].Objective);
        Assert.Equal(new[] { BardAction.BurstShot }, beam[1].Order);
        Assert.Equal(new[] { BardAction.BurstShot, BardAction.Stormbite }, beam[2].Order);

        // 确定性：输入顺序反过来，保留的序列与次序完全一样（总序严格，排序不是不稳定的选择）。
        var reversed = Prune(Enumerable.Reverse(nodes), 3);
        Assert.Equal(Describe(beam), Describe(reversed));

        // 束比节点多时全部保留，仍是同一顺序。
        Assert.Equal(5, Prune(nodes, 8).Count);
        Assert.Equal(Describe(Prune(nodes, 8)), Describe(Prune(Enumerable.Reverse(nodes), 8)));

        // 前缀短者在前（其余位相同）。
        Assert.True(WindowOrderExperiment.CompareOrders([BardAction.BurstShot], [BardAction.BurstShot, BardAction.ApexArrow]) < 0);
        Assert.True(WindowOrderExperiment.CompareOrders([BardAction.Stormbite], [BardAction.BurstShot]) > 0);
        Assert.Equal(0, WindowOrderExperiment.CompareOrders([BardAction.BurstShot], [BardAction.BurstShot]));

        Assert.Throws<ArgumentOutOfRangeException>(() => Prune(nodes, 0));
    }

    // ---------------------------------------------------------------- 一槽候选集

    [Fact]
    public void SlotCandidatesUnionTheTopCWithTheAvailableMaintainActions()
    {
        // 已按分数降序（`GcdCandidateSnapshot` 的契约）：top-3 里没有 DoT，IronJaws 排第 4、Stormbite 第 5。
        var candidates = new List<BardCandidateScore>
        {
            new(BardAction.BurstShot, 5f),
            new(BardAction.ApexArrow, 4f),
            new(BardAction.RefulgentArrow, 3f),
            new(BardAction.IronJaws, 1f),
            new(BardAction.Stormbite, 0.5f),
        };

        var choices = WindowOrderExperiment.BuildSlotCandidates(candidates, 3);
        Assert.Equal(
            new[]
            {
                BardAction.BurstShot, BardAction.ApexArrow, BardAction.RefulgentArrow,
                BardAction.IronJaws, BardAction.Stormbite,
            },
            choices.Select(static choice => choice.Action).ToArray());
        // top-C 的位次就是 0..C-1；硬塞的 DoT 记的是它在原候选表里的真实位次。
        Assert.Equal(0, choices[0].Rank);
        Assert.False(choices[0].DotInjected);
        Assert.Equal(2, choices[2].Rank);
        Assert.False(choices[2].DotInjected);
        Assert.Equal(3, choices[3].Rank);
        Assert.True(choices[3].DotInjected);
        Assert.Equal(4, choices[4].Rank);
        Assert.True(choices[4].DotInjected);
        Assert.Equal(2, choices.Count(static choice => choice.DotInjected));

        // 快照里 Maintain 三条的原始位次（报告里"DoT 原本排名第几"的来源）。
        var ranks = WindowOrderExperiment.MaintainRanks(candidates);
        Assert.Equal(new[] { BardAction.IronJaws, BardAction.Stormbite }, ranks.Select(static rank => rank.Action).ToArray());
        Assert.Equal(new[] { 3, 4 }, ranks.Select(static rank => rank.Rank).ToArray());

        // top-C 已经包含的 DoT 不重复塞；此时没有"硬塞"。
        var dotInTop = new List<BardCandidateScore>
        {
            new(BardAction.IronJaws, 9f),
            new(BardAction.BurstShot, 8f),
        };
        var two = WindowOrderExperiment.BuildSlotCandidates(dotInTop, 2);
        Assert.Equal(2, two.Count);
        Assert.Equal(BardAction.IronJaws, two[0].Action);
        Assert.Equal(0, two[0].Rank);
        Assert.False(two[0].DotInjected);

        // 候选表里没有的 Maintain（此刻不 ready / 被控制挡掉）不会凭空出现：C 再大也只有表里的动作。
        var noDot = new List<BardCandidateScore>
        {
            new(BardAction.BurstShot, 9f),
            new(BardAction.ApexArrow, 8f),
            new(BardAction.BlastArrow, 7f),
        };
        var three = WindowOrderExperiment.BuildSlotCandidates(noDot, 4);
        Assert.Equal(3, three.Count);
        Assert.All(three, static choice => Assert.False(choice.DotInjected));

        // 上限 C+3：C=1 时最多 4 个（1 个 top + 3 条 DoT，这里只有 2 条在表里）。
        var all = new List<BardCandidateScore>
        {
            new(BardAction.BurstShot, 9f),
            new(BardAction.CausticBite, 3f),
            new(BardAction.Stormbite, 2f),
            new(BardAction.IronJaws, 1f),
        };
        var capped = WindowOrderExperiment.BuildSlotCandidates(all, 1);
        Assert.Equal(4, capped.Count);
        Assert.Equal(3, capped.Count(static choice => choice.DotInjected));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowOrderExperiment.BuildSlotCandidates(all, 0));
    }

    // ---------------------------------------------------------------- 解析臂逐槽诊断

    [Fact]
    public void ParseArmSlotOutsideTheTopCButInsideTheCandidateTableIsInjected()
    {
        // 已按分数降序：解析要的 RefulgentArrow 在全部候选表的第 3 位（0 起 2）；C=2 的槽候选集只有
        // BurstShot / ApexArrow（三条 Maintain 都不在表里），所以它不在策略自己的槽候选集里。
        var candidates = new List<BardCandidateScore>
        {
            new(BardAction.BurstShot, 9f),
            new(BardAction.ApexArrow, 8f),
            new(BardAction.RefulgentArrow, 7f),
            new(BardAction.BlastArrow, 6f),
        };

        var injected = WindowOrderExperiment.ClassifyParseArmSlot(
            2, BardAction.RefulgentArrow, 12_345, candidates, BardAction.BurstShot,
            BardAction.RefulgentArrow, 2);

        Assert.Equal("injected", injected.Status);
        Assert.Equal(2, injected.Rank);
        Assert.False(injected.InSlotCandidateSet);
        Assert.Equal(BardAction.RefulgentArrow, injected.Actual);
        Assert.Equal(BardAction.BurstShot, injected.PolicyChosen);
        Assert.Equal(4, injected.CandidateCount);

        // "注入"只说明它不在策略的槽候选集里，不代表它不可用：它在全部候选表里，按原口径仍能强制。
        var plan = new ForcedGcdPlan(
            0, 20_000, WindowOrderExperiment.BuildPrefixSlots(1, [injected.ParseAction]));
        Assert.Equal(BardAction.RefulgentArrow, plan.NextForced);
        plan.NoteSubmitted();
        plan.NoteForcedApplied();
        Assert.Equal(1, plan.ForcedApplied);
        Assert.Equal(0, plan.ForcedMisses);
        Assert.Equal(0, plan.Shortfall);

        // 逐槽注入没有让这一臂变成"不可用"：注入的槽也是真的能打出去的一发。
        var usable = new WindowOrderExperiment.ParseArmReading(
            4, 4, 4, 0, 0, false, null, 123.0, [injected]);
        Assert.True(usable.Usable);
        Assert.Equal(123.0, usable.Objective);
    }

    [Fact]
    public void ParseArmSlotAbsentFromTheWholeCandidateTableIsUnreadyAndNamesStateDivergence()
    {
        // 解析打 BlastArrow 的那一帧，我们的 proc / 量谱不满足，全部候选表里没有它。
        var candidates = new List<BardCandidateScore>
        {
            new(BardAction.BurstShot, 9f),
            new(BardAction.ApexArrow, 8f),
        };

        var unready = WindowOrderExperiment.ClassifyParseArmSlot(
            3, BardAction.BlastArrow, 15_000, candidates, BardAction.BurstShot,
            BardAction.BurstShot, 4);

        Assert.Equal("unready", unready.Status);
        Assert.Equal(-1, unready.Rank);
        Assert.False(unready.InSlotCandidateSet);
        Assert.Null(unready.Note);
        // 不伪造候选：不可用的那一发不出现在任何槽候选集里。
        Assert.DoesNotContain(
            WindowOrderExperiment.BuildSlotCandidates(candidates, 4),
            static choice => choice.Action == BardAction.BlastArrow);

        var ready = WindowOrderExperiment.ClassifyParseArmSlot(
            2, BardAction.ApexArrow, 12_000, candidates, BardAction.BurstShot, BardAction.ApexArrow, 4);
        Assert.Equal("ready", ready.Status);
        Assert.True(ready.InSlotCandidateSet);

        // 任一槽 unready ⇒ 解析臂不可用，原因点名状态分叉（不是 0，也不是"这一发不值得打"）。
        Assert.Equal(
            "state-divergence",
            WindowOrderExperiment.ParseArmReason(0, 1, 3, 4, [ready, unready]));
        var unusable = new WindowOrderExperiment.ParseArmReading(
            4, 4, 3, 0, 1, false, "state-divergence", null, [ready, unready]);
        Assert.False(unusable.Usable);
        Assert.Null(unusable.Objective);
        Assert.Equal(1, unusable.Diagnostics.Count(static slot => slot.Status == "unready"));
        // 宿主侧 miss（即便诊断没扫到）同样记状态分叉，不再用 `miss` 顶。
        Assert.Equal(
            "state-divergence",
            WindowOrderExperiment.ParseArmReason(0, 1, 3, 4, [ready]));
        // 只有 ready、且强制全部生效 ⇒ 可用。
        Assert.Null(WindowOrderExperiment.ParseArmReason(0, 0, 1, 1, [ready]));
        // 短表优先于一切逐槽原因。
        Assert.Equal("shortfall", WindowOrderExperiment.ParseArmReason(1, 0, 1, 2, [ready, unready]));
    }

    [Fact]
    public void ParseArmInjectionDoesNotChangeThePolicySlotCandidateSet()
    {
        var candidates = new List<BardCandidateScore>
        {
            new(BardAction.BurstShot, 9f),
            new(BardAction.ApexArrow, 8f),
            new(BardAction.RefulgentArrow, 7f),
            new(BardAction.IronJaws, 6f),
        };
        var before = WindowOrderExperiment.BuildSlotCandidates(candidates, 2)
            .Select(static choice => (choice.Action, choice.DotInjected, choice.Rank))
            .ToArray();

        var injected = WindowOrderExperiment.ClassifyParseArmSlot(
            1, BardAction.RefulgentArrow, 5_000, candidates, BardAction.BurstShot, null, 2);
        Assert.Equal("injected", injected.Status);

        var after = WindowOrderExperiment.BuildSlotCandidates(candidates, 2)
            .Select(static choice => (choice.Action, choice.DotInjected, choice.Rank))
            .ToArray();
        // 纯函数：判定不改输入表，也不改策略自己的槽候选集（top-C ∪ Maintain）。
        Assert.Equal(before, after);
        Assert.Equal(4, candidates.Count);
        Assert.DoesNotContain(after, static choice => choice.Action == BardAction.RefulgentArrow);
        Assert.Contains(after, static choice => choice.Action == BardAction.IronJaws && choice.DotInjected);
    }

    // ---------------------------------------------------------------- 判定

    [Fact]
    public void TheVerdictUsesTheWrittenMedianAndPositiveShareGate()
    {
        // 6 个窗里 4 个可评估（r_window ≥ 5 %、c − a > 0），另外 2 个分母 0 ⇒ 不可评估、被排除。
        // 有效窗 4 个全正 ⇒ 一致率 100 %，中位 6 % ⇒ 杠杆。
        var leverSamples = new List<WindowOrderExperiment.WindowOrderSample>
        {
            new(0, 60d, 0.06, 0.010),
            new(0, 70d, 0.07, 0.012),
            new(1, 55d, 0.05, 0.008),
            new(1, 65d, 0.06, 0.010),
            new(2, 900d, null, null),
            new(3, 900d, null, null),
        };
        var lever = WindowOrderExperiment.Decide(leverSamples);
        Assert.Equal("lever", lever.Value);
        Assert.Equal(4, lever.ValidWindows);
        Assert.Equal(2, lever.ParsesWithValidWindows);
        Assert.Equal(1d, lever.PositiveShare, 6);
        Assert.True(lever.Median >= WindowOrderExperiment.LeverMedian);
        Assert.Equal(0.06, lever.Median, 6);

        // 6 个有效窗、3 个正 ⇒ 一致率 50 % < 70 %。中位 9.5 % 过得了中位门，但按写死的判定仍不是杠杆。
        var splitSamples = new List<WindowOrderExperiment.WindowOrderSample>();
        for (var index = 0; index < 6; index++)
        {
            splitSamples.Add(index < 3
                ? new WindowOrderExperiment.WindowOrderSample(index, 60d, 0.20, 0.01)
                : new WindowOrderExperiment.WindowOrderSample(index, -3d, -0.01, 0.0));
        }

        var blockedByShare = WindowOrderExperiment.Decide(splitSamples);
        Assert.Equal("not-lever", blockedByShare.Value);
        Assert.Equal(6, blockedByShare.ValidWindows);
        Assert.Equal(0.5, blockedByShare.PositiveShare, 6);
        Assert.True(blockedByShare.Median >= WindowOrderExperiment.LeverMedian);

        // 中位不到 5 %（哪怕全正）也不是杠杆。
        var lowMedian = new List<WindowOrderExperiment.WindowOrderSample>
        {
            new(0, 10d, 0.01, 0.001),
            new(1, 10d, 0.02, 0.002),
        };
        Assert.Equal("not-lever", WindowOrderExperiment.Decide(lowMedian).Value);

        // 0 个有效窗 ⇒ 无对象（不是"不是杠杆"）。分母 0 与"没有完整顺序"都不可评估。
        Assert.Equal("no-object", WindowOrderExperiment.Decide([]).Value);
        Assert.Equal(
            "no-object",
            WindowOrderExperiment.Decide([new WindowOrderExperiment.WindowOrderSample(0, 100d, null, null)]).Value);
    }
}
