using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **优势标签**（P4 第一条的后半段）：<c>A(s,a) = r + V(s') − V(s)</c>。
///
/// <para>
/// 这一组钉三件事，每一件都对应一条契约硬要求：
/// </para>
/// <list type="number">
/// <item><description><c>max_a A(s,a) = 0</c>——优势与 V 自洽的唯一可机械检查判据；</description></item>
/// <item><description>**动作身份 / 目标 / 状态后果三维可区分**（`planner-v1.md` 第 247 行，
/// 碰撞是硬项，见 `planner-acceptance-v1.md` §2.2）；</description></item>
/// <item><description>**负优势与未知**：真实域上确实存在负优势，而缺失分量必须是 `NaN` 而不是 0。</description></item>
/// </list>
/// </summary>
public sealed class PlanAdvantageLabelTests
{
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>把一组候选动作标成优势标签。</summary>
    private static PlanAdvantageLabel[] LabelCandidates(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> buffer,
        out int count)
    {
        var value = BardExactValue.ReturnToGo(kernel, state, horizonMs, limits, buffer);
        var candidateCount = kernel.CandidateActions(state, buffer, out _);
        var labels = new PlanAdvantageLabel[candidateCount];
        count = 0;
        for (var index = 0; index < candidateCount; index++)
        {
            var action = buffer[index];
            if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                continue;

            var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
            var nextValue = BardExactValue.ReturnToGo(kernel, next, horizonMs, limits, buffer);
            labels[count++] = new PlanAdvantageLabel(
                StateKey: state.ComputeCheapKey(),
                AtMs: state.NowMs,
                ActionId: action.ActionId,
                ActionKind: action.Kind,
                Target: action.Target,
                Reward: reward,
                NextValue: nextValue,
                Value: value)
            {
                Consequence = new PlanAdvantageConsequence(
                    NextStateKey: next.ComputeCheapKey(),
                    // **数的是"用了几个槽位"，不是"有没有敌人"。**
                    // 上一版写 `next.EnemyCount > 0 ? 1 : 0`，那是"场上还有敌人"，
                    // 与"这一发挂了几个状态"无关——评审指出它对每个动作都恒为 1。
                    TargetStatusDelta: CountTargetStatuses(next) - CountTargetStatuses(state),
                    SelfStatusDelta: next.SelfStatusCount - state.SelfStatusCount,
                    GaugeSlotDelta: next.GaugeSlotCount - state.GaugeSlotCount,
                    // `ResourceCost` 来自动作事实表；这里如实填 0 是因为
                    // `PlanAction` 不携带它（要查表），而不是"资源没花"。
                    ResourceSpent: 0)
            };
        }

        return labels;
    }

    /// <summary>
    /// **`max_a A(s,a) = 0`**：优势与 V 必须自洽。
    ///
    /// <para>
    /// 这条是 <c>A = Q − V</c> 且 <c>V = max_a Q</c> 的直接推论，也是唯一能机械检验
    /// "优势标签是否与 V 同一套口径"的判据。若 V 用了不同的视界、不同的算式，
    /// 或者优势里把 <c>V(s)</c> 加成而不是减去，最大值都会偏离 0。
    /// </para>
    /// <para>
    /// 实测（真实诗人内核，视界 1200）：`V(s)=660.00`，33 个候选，
    /// `maxA=0.0000`（两个动作并列最优），`minA=-260.0000`。
    /// </para>
    /// </summary>
    [Fact]
    public void TheMaximumAdvantageIsZero()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small;
        var horizon = start.NowMs + 1_200;

        var labels = LabelCandidates(kernel, start, horizon, limits, buffer, out var count);
        Assert.True(count > 10, $"the fixture needs a broad candidate set, got {count}");

        var max = PlanAdvantageLabel.MaxAdvantage(labels.AsSpan(0, count));
        Assert.False(float.IsNaN(max), "at least one candidate must be labelable");
        Assert.InRange(max, -0.01f, 0.01f);
    }

    /// <summary>
    /// **真实域上确实存在负优势**（计划 P4 第 2 条点名要求"负优势"测试）。
    ///
    /// <para>
    /// 只断言"有优势"不够：一个恒返回 0 的实现、或一个只保留最优动作的实现，
    /// 都会让"负优势"这一格空着。判据是"至少存在一个显著为负的候选"，
    /// 且**最优的那几个不显著为负**——否则说明优势的符号整体错了。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealDomainContainsNegativeAdvantages()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_200;

        var labels = LabelCandidates(kernel, start, horizon, PlanOracleLimits.Small, buffer, out var count);
        var usable = 0;
        var negative = 0;
        var best = float.NaN;
        for (var index = 0; index < count; index++)
        {
            var advantage = labels[index].Advantage;
            if (float.IsNaN(advantage))
                continue;
            usable++;
            if (advantage < -1f)
                negative++;
            if (float.IsNaN(best) || advantage > best)
                best = advantage;
        }

        Assert.True(usable > 10, $"the fixture needs many labelable candidates, got {usable}");
        Assert.True(negative > 0, "the real domain must contain choices that are worse than the best one");
        // 最优不显著为负（符号正确）。
        Assert.True(best > -0.01f, $"the best advantage must be at least zero, got {best}");
    }

    /// <summary>
    /// **缺失的分量是 `NaN`，不是 0**（契约"未知不是零"）。
    ///
    /// <para>
    /// 把读不到的 <c>V(s')</c> 当 0 会让每个"后继估不出来"的动作得到巨大负优势，
    /// 模型于是学会避开**恰好没算出来**的动作，而不是避开真正差的。这条钉住那个错误。
    /// </para>
    /// </summary>
    [Fact]
    public void AMissingComponentMakesTheAdvantageUnknownRatherThanZero()
    {
        var incomplete = new PlanAdvantageLabel(
            StateKey: 1, AtMs: 0, ActionId: 100, ActionKind: PlanActionKind.Gcd,
            Target: PlanTarget.Self,
            Reward: 50f,
            // 后继价值读不到。
            NextValue: float.NaN,
            Value: 400f);

        Assert.True(float.IsNaN(incomplete.Advantage), "an unreadable component must make the advantage NaN");
        Assert.False(incomplete.IsUsable);

        // 三分量齐全时才可算。
        var complete = incomplete with { NextValue = 380f };
        Assert.Equal(30f, complete.Advantage, 4);
        Assert.True(complete.IsUsable);
    }

    /// <summary>
    /// **`MaxAdvantage` 不会被不完整的集合骗成 0。**
    ///
    /// <para>
    /// 若某个候选的优势是 `NaN`，它不参与取最大；而**全部**都是 `NaN` 时结果必须是 `NaN`
    /// ——"没算出来"与"最大优势确实是 0"是两件事，压成 0 会给出**假自洽**。
    /// </para>
    /// </summary>
    [Fact]
    public void MaxAdvantageReportsUnknownWhenNothingIsLabelable()
    {
        var unknown = new PlanAdvantageLabel(
            StateKey: 1, AtMs: 0, ActionId: 100, ActionKind: PlanActionKind.Gcd,
            Target: PlanTarget.Self, Reward: float.NaN, NextValue: float.NaN, Value: float.NaN);
        Assert.True(float.IsNaN(PlanAdvantageLabel.MaxAdvantage([unknown])));
        Assert.True(float.IsNaN(PlanAdvantageLabel.MaxAdvantage([])));

        // 有可用项时只看可用项（NaN 不参与、也不把结果拉成 NaN）。
        var usable = unknown with { Reward = 10f, NextValue = 90f, Value = 100f };
        Assert.Equal(0f, PlanAdvantageLabel.MaxAdvantage([unknown, usable]), 4);
    }

    /// <summary>
    /// **编码碰撞硬判据**（`planner-acceptance-v1.md` §2.2）：两类"语义不同"的选择
    /// 不得被编码成同一份输入。
    ///
    /// <para>
    /// 契约给的两组判据在这里各取一个**真实**案例：
    /// </para>
    /// <list type="bullet">
    /// <item><description><b>同威力、不同后果</b>：`stormbite`(7407) 与 `rain-of-death`(117)
    /// 威力都是 100，前者挂 DoT、后者什么都不挂。若表示只编码威力，这两个选择同形，
    /// 模型永远分不出它们。</description></item>
    /// <item><description><b>同动作、不同目标</b>：同一个动作瞄两个不同的生命周期身份。</description></item>
    /// </list>
    /// <para>
    /// 判据用 `Equals` 而不是"训练后准确率还过得去"——契约明确禁止用拟合结果替代编码检查。
    /// </para>
    /// </summary>
    [Fact]
    public void SemanticallyDifferentChoicesNeverEncodeToTheSameLabel()
    {
        // ① 同威力、不同后果：两个真实动作，威力都是 100。
        var venomous = BardActionTable.Find(7_407);
        var rainOfDeath = BardActionTable.Find(117);
        Assert.NotNull(venomous);
        Assert.NotNull(rainOfDeath);
        Assert.Equal(venomous!.Potency, rainOfDeath!.Potency, 3);
        // 它们的后果确实不同（一个挂目标 DoT，一个不挂）。
        Assert.NotEqual(venomous.AppliedStatuses.Length > 0, rainOfDeath.AppliedStatuses.Length > 0);

        var a = MakeLabel(venomous.ActionId, venomous.Kind, PlanTarget.Self);
        var b = MakeLabel(rainOfDeath.ActionId, rainOfDeath.Kind, PlanTarget.Self);
        Assert.NotEqual(a, b);
        Assert.NotEqual(a.Describe(), b.Describe());

        // ② 同动作、不同目标：同一个动作 id，两个不同的生命周期身份 ⇒ 不是同一个选择。
        var targetOne = MakeLabel(100, PlanActionKind.Gcd, PlanTarget.EnemyOf(7UL, 1));
        var targetTwo = MakeLabel(100, PlanActionKind.Gcd, PlanTarget.EnemyOf(7UL, 2));
        Assert.NotEqual(targetOne, targetTwo);
        Assert.NotEqual(targetOne.Describe(), targetTwo.Describe());

        // ③ 同动作、同目标 ⇒ **必须**同形（否则每个分支都是新选择，比较失去意义）。
        var sameAgain = MakeLabel(100, PlanActionKind.Gcd, PlanTarget.EnemyOf(7UL, 1));
        Assert.Equal(targetOne, sameAgain);

        static PlanAdvantageLabel MakeLabel(int actionId, PlanActionKind kind, PlanTarget target) =>
            new(StateKey: 1, AtMs: 0, ActionId: actionId, ActionKind: kind, Target: target,
                Reward: 10f, NextValue: 90f, Value: 100f);
    }

    /// <summary>
    /// **真实域上的优势标签与真实动作的身份一致**：同一帧上，
    /// "同威力不同后果"的那两个动作都要出现在候选里，且它们的标签不同。
    ///
    /// <para>
    /// 上面那条用构造的标签验编码；这条验**生产中真的会产生这种一对**。
    /// 没有它，编码正确可能只是"没人用得上"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealCandidateSetContainsTheSamePotencyDifferentConsequencePair()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var candidateCount = kernel.CandidateActions(start, buffer, out _);

        var venomous = -1;
        var rainOfDeath = -1;
        for (var index = 0; index < candidateCount; index++)
        {
            if (buffer[index].ActionId == 7_407)
                venomous = index;
            if (buffer[index].ActionId == 117)
                rainOfDeath = index;
        }

        Assert.True(venomous >= 0, "stormbite(7407) must be a candidate at this state");
        Assert.True(rainOfDeath >= 0, "rain-of-death(117) must be a candidate at this state");

        // **必须比较"标签"，不是"动作"。**
        //
        // 上一版这里写 `Assert.NotEqual(buffer[venomous], buffer[rainOfDeath])`——
        // 那两个 `PlanAction` 的 `ActionId` 本来就不同（7407 vs 117），断言恒真，
        // 而它**从未碰到** `PlanAdvantageLabel` 或 `Consequence`。
        // 评审把它判成 blocker 是对的：测试名承诺"同威力不同后果可区分"，
        // 实际只证明了"两个不同 id 的动作不相等"。
        var labels = LabelCandidates(kernel, start, start.NowMs + 1_200, PlanOracleLimits.Small, buffer, out var count);
        PlanAdvantageLabel? venomousLabel = null;
        PlanAdvantageLabel? rainLabel = null;
        for (var index = 0; index < count; index++)
        {
            if (labels[index].ActionId == 7_407)
                venomousLabel = labels[index];
            if (labels[index].ActionId == 117)
                rainLabel = labels[index];
        }

        Assert.NotNull(venomousLabel);
        Assert.NotNull(rainLabel);

        // 两条标签必须不同（record 相等含 ActionId / Target / Consequence）。
        Assert.NotEqual(venomousLabel!.Value, rainLabel!.Value);

        // 而且**后果确实不同**：一个挂目标 DoT、一个不挂。
        Assert.NotEqual(
            venomousLabel.Value.Consequence.TargetStatusDelta,
            rainLabel.Value.Consequence.TargetStatusDelta);
    }

    /// <summary>
    /// **终止状态没有任何候选动作**（P4 第 2 条点名的"终止状态"测试）。
    ///
    /// <para>
    /// 实测暴露的真实缺陷：`IsTerminal` 判对了（已死 / 战斗已结束 / 越过视界），
    /// 但**候选枚举从不问它**。于是一个 `IsCombatEnded = true` 的状态仍报
    /// **33 个候选、且 33 个都过 `IsLegal`**。
    /// </para>
    /// <para>
    /// 它为什么有害：任何"在终止状态上比较还剩哪些选择"的调用方——优势标签、候选模型、
    /// 逐点估值——都会拿到 33 个假选择，并在它们之间**比出一个假优势**。
    /// 这不会让任何既有断言变红，因为那些调用方本身也正在被新建。
    /// </para>
    /// <para>
    /// 判据两侧：终止状态必须 0；同一个起点在非终止时必须**仍然**有候选
    /// （否则"返回 0"可能只是引擎坏了）。
    /// </para>
    /// </summary>
    [Fact]
    public void ATerminalStateHasNoCandidatesAtAll()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // ① 非终止：有候选（对照组）。
        Assert.False(kernel.IsTerminal(start, 1_200));
        Assert.True(kernel.CandidateActions(start, buffer, out _) > 0);

        // ② 战斗已结束：0 候选。
        var combatEnded = start.Clone();
        combatEnded.IsCombatEnded = true;
        Assert.True(kernel.IsTerminal(combatEnded, 1_200));
        Assert.Equal(0, kernel.CandidateActions(combatEnded, buffer, out var endedTruncated));
        Assert.False(endedTruncated, "an empty domain is not a truncated one");

        // ③ 已死：0 候选。
        var dead = start.Clone();
        dead.IsDead = true;
        Assert.True(kernel.IsTerminal(dead, 1_200));
        Assert.Equal(0, kernel.CandidateActions(dead, buffer, out _));

        // **`IsLegal` 必须与 `CandidateActions` 同源。**
        //
        // 评审 M3：修完 `CandidateActions` 之后，`IsLegal` 仍是第二个真相源——
        // 实测同一帧上 `candidates=0` 而 `legalPerIsLegal=33`。
        // 那条矛盾只在"逐点问 `IsLegal`"的调用方上显形（今天的三个消费者都先查
        // `IsTerminal`，所以是潜伏的），但潜伏不等于没有。
        var probe = PlanAction.Of(7_407, PlanActionKind.Gcd, PlanTarget.EnemyOf(7UL, 1));
        foreach (var terminal in new[] { combatEnded, dead })
        {
            Assert.False(
                kernel.IsLegal(terminal, probe, out var why),
                "a terminal state must reject every action, so IsLegal and CandidateActions agree");
            Assert.False(string.IsNullOrWhiteSpace(why), "the rejection must carry a reason");
        }

        // 对照：非终止状态上同一个动作仍然合法（否则上面两条可能只是"全拒"）。
        Assert.True(kernel.IsLegal(start, probe, out _));

    }

    /// <summary>
    /// **终止状态的 V 读数是 0，而不是 `NaN`**——"确实没有未来"与"算不出"必须可分。
    ///
    /// <para>
    /// 战斗已结束时 oracle 报 `Feasible, steps=0, proven=True, score=0`，
    /// 所以 `BardExactValue` 在那里给出 `0.00` 是正确读数。若它返回 `NaN`，
    /// 所有终止样本都会被当成"没算出来"，而训练里"终点的价值是 0"是一条基本事实。
    /// </para>
    /// </summary>
    [Fact]
    public void ATerminalStateHasZeroValueNotUnknownValue()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var combatEnded = start.Clone();
        combatEnded.IsCombatEnded = true;
        var value = BardExactValue.ReturnToGo(
            kernel, combatEnded, combatEnded.NowMs + 1_200, PlanOracleLimits.Small, buffer);

        Assert.False(float.IsNaN(value), "a combat-ended state has a knowable value: nothing is left to gain");
        Assert.Equal(0f, value, 4);
    }

    /// <summary>
    /// **缺失条件必须可解释，而不是"这个动作就是不在域里"**（P4 第 2 条"缺失条件"）。
    ///
    /// <para>
    /// 实测（真实诗人起手）：40 个动作里 32 个进域，8 个被拒；被拒的**每一个**都带一条可读原因，
    /// 分四类：`owns-status` 3 个、`owns-any-status` 2 个、`gauge-at-least` 2 个、`gauge-equals` 1 个。
    /// </para>
    /// <para>
    /// 这条钉两件事：
    /// </para>
    /// <list type="number">
    /// <item><description>**没有动作"合法但缺席"**：凡 `IsLegal` 为真的动作都出现在候选域里。
    /// 若两者不一致，调用方就分不清"这个动作不该用"与"枚举漏了它"。</description></item>
    /// <item><description>被拒时 `reason` **非空**。一个只返回 `false` 的 `IsLegal` 会让
    /// "资源不够"与"被硬禁"在读数上同形，而两者的处置完全不同。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void EveryMissingCandidateCarriesAReadableReason()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var domainCount = kernel.CandidateActions(start, buffer, out _);
        Assert.True(domainCount > 0);

        var rejectedWithReason = 0;
        var rejectedWithoutReason = 0;
        var legalButAbsent = 0;

        foreach (var spec in BardActionTable.Actions)
        {
            // **被替换掉的低级形态不在候选域里，跳过。**
            //
            // 候选域会挡掉那七对替换边（`97 heavy-shot` 在 76 级之后不存在了），
            // 而这条测试的形状是"候选域里有的，`IsLegal` 必须也说可以"。
            // 拿一条按设计就不进域的动作去比对，只会得到恒假的 `legalButAbsent`
            // ——实测正好是 7，就是那七对。
            if (BardActionTable.IsSuperseded(spec.ActionId))
                continue;

            var target = BardActionTable.RequiresHostileTarget(spec)
                ? PlanTarget.EnemyOf(7UL, 1)
                : PlanTarget.Self;
            var action = PlanAction.Of(spec.ActionId, spec.Kind, target);
            var legal = kernel.IsLegal(start, action, out var reason);

            var inDomain = false;
            for (var index = 0; index < domainCount; index++)
            {
                if (buffer[index].ActionId == spec.ActionId && buffer[index].Target.Equals(target))
                {
                    inDomain = true;
                    break;
                }
            }

            if (legal && !inDomain)
                legalButAbsent++;
            if (legal)
                continue;
            if (string.IsNullOrWhiteSpace(reason))
                rejectedWithoutReason++;
            else
                rejectedWithReason++;
        }

        Assert.Equal(0, legalButAbsent);
        Assert.Equal(0, rejectedWithoutReason);
        Assert.True(rejectedWithReason > 0, "the fixture must actually reject something, or this test proves nothing");
    }

    // 数"第一个敌人身上用了几个状态槽位"。目标状态条数的变化就是"这一发挂了什么"。
    private static int CountTargetStatuses(in PlannerState state)
    {
        if (state.EnemyCount == 0)
            return 0;

        var used = 0;
        var statuses = state.Enemies[0].Statuses;
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            if (statuses[index].IsUsed)
                used++;
        }

        return used;
    }
}
