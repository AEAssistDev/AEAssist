using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 状态纯度与置信度（<c>docs/contracts/planner-v1.md</c> "状态"）：
/// 复制必须互不影响、未知必须是一等值、版本四分量的缓存键语义。
///
/// <para>
/// 这些用例的对手不是别的代码，而是**乐观默认值**：给未知字段填 0、给未知时长填满时长、
/// 用一个版本号糊住四次变化。每一种都能让状态"看起来正常"而规划结果悄悄偏掉。
/// </para>
/// </summary>
public sealed class PlannerStateTests
{
    /// <summary>复制后改副本不影响原件：这是"纯值拷贝"的最低要求，也是搜索能并发/回溯的前提。</summary>
    [Fact]
    public void CloneIsIndependent()
    {
        var original = MakeState();
        var copy = original.Clone();

        copy.GcdRemainingMs = 1;
        copy.EnemyCount = 0;
        copy.SelfStatuses[0] = default;

        Assert.Equal(2_500, original.GcdRemainingMs);
        Assert.Equal(1, original.EnemyCount);
        Assert.NotEqual(0u, original.SelfStatuses[0].StatusId);
    }

    /// <summary>内联表复制是真的深拷贝：改副本的复唱槽位不影响原件。</summary>
    [Fact]
    public void InlineTablesCopyByValue()
    {
        var original = MakeState();
        var copy = original;
        copy.RecastGroups[0].NextChargeAtMs = 99_999;

        Assert.Equal(6_000, original.RecastGroups[0].NextChargeAtMs);
    }

    /// <summary>推进时间只动"由此必然变化"的剩余量，且时间不许倒退。</summary>
    [Fact]
    public void AdvanceMovesRemainingQuantities()
    {
        var state = MakeState();
        state.AdvanceTo(1_000);

        Assert.Equal(1_000, state.NowMs);
        Assert.Equal(1_500, state.GcdRemainingMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.AdvanceTo(999));
    }

    /// <summary>未知来源/置信度是显式的：<see cref="PlanFactConfidence.Unknown"/> 不等于"0 值可信"。</summary>
    [Fact]
    public void UnknownConfidenceIsFirstClass()
    {
        Assert.False(PlanFactStamp.Unknown.IsKnown);
        Assert.False(PlanFactStamp.Unknown.IsReliable);
        Assert.True(PlanFactStamp.Observed.IsKnown);
        Assert.True(PlanFactStamp.Applied.IsReliable);
        Assert.False(PlanFactStamp.Estimated.IsReliable);
    }

    /// <summary>
    /// **零值即未知（fix 16）**：<c>default(PlanFactStamp)</c> 必须**就是**
    /// <see cref="PlanFactStamp.Unknown"/>，因为一个从没被写过的状态槽位天然是零值。
    ///
    /// <para>
    /// 修复前有两种编码："零值的"是 <c>(Observed, Unknown)</c>，而 <c>Unknown</c> 是
    /// <c>(Inferred, Unknown)</c>，两者不相等。于是"未知"这个事实有两个互不相等的表示，
    /// 缓存键与相等判定会同时被两种写法命中——而其中一种（"观测到的未知"）在语义上根本不成立。
    /// </para>
    /// </summary>
    [Fact]
    public void DefaultStampIsUnknown()
    {
        var zero = default(PlanFactStamp);

        Assert.Equal(PlanFactStamp.Unknown, zero);
        Assert.Equal(PlanFactOrigin.Inferred, zero.Origin);
        Assert.Equal(PlanFactConfidence.Unknown, zero.Confidence);
        Assert.False(zero.IsKnown);
        Assert.False(zero.IsReliable);

        // 零值本身就是"最不可信"的那一档：来源枚举的 0 必须是 Inferred 而不是 Observed。
        Assert.Equal(PlanFactOrigin.Inferred, (PlanFactOrigin)0);
        // 顺便钉住默认状态里的槽位也是未知（不是"观测到的"）。
        var state = default(PlannerState);
        Assert.Equal(PlanFactStamp.Unknown, state.SelfStatuses[0].Stamp);
    }

    /// <summary>推断不得冒充精确：构造入口直接拒绝这种组合，而不是事后检查。</summary>
    [Fact]
    public void InferredFactsCannotClaimExactness()
    {
        Assert.Equal(PlanFactConfidence.Estimated, PlanFactStamp.FromInference().Confidence);
        Assert.Equal(PlanFactConfidence.Unknown, PlanFactStamp.FromInference(PlanFactConfidence.Unknown).Confidence);
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanFactStamp.FromInference(PlanFactConfidence.Exact));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanFactStamp.FromInference(PlanFactConfidence.Measured));
    }

    /// <summary>置信度取低者：两个事实合取时"最不可信的那个"决定整体可信度。</summary>
    [Fact]
    public void MeetTakesLowerConfidence()
    {
        var result = PlanFactStamp.Applied.Meet(PlanFactStamp.Estimated);
        Assert.Equal(PlanFactConfidence.Estimated, result.Confidence);
        Assert.Equal(PlanFactOrigin.Inferred, result.Origin);
    }

    /// <summary>状态到期未知时不得被认为"仍然有效"：拿不准就不据此规划。</summary>
    [Fact]
    public void StatusWithUnknownExpiryIsNotActive()
    {
        var slot = new PlanStatusSlot { StatusId = 100, ExpiresAtMs = PlannerClock.UnknownMs, Stamp = PlanFactStamp.Unknown };
        Assert.False(slot.IsActiveAt(0));
        Assert.False(slot.HasKnownExpiry);

        slot.RefreshUntil(10_000, 1, PlanFactStamp.Applied);
        Assert.True(slot.IsActiveAt(9_999));
        Assert.False(slot.IsActiveAt(10_000));
        Assert.Equal(500, slot.RemainingAtMs(9_500));
    }

    /// <summary>
    /// 四个版本分量必须**各自**推进：把四次变化折进一个数字，会让"约束变了但状态没变"
    /// 和"状态变了"看起来一样，缓存就会拿错键。
    /// </summary>
    [Fact]
    public void VersionComponentsAdvanceIndependently()
    {
        var initial = PlanStateVersions.Initial;
        Assert.Equal(0, initial.StateVersion);

        var afterState = initial.WithNextState();
        Assert.Equal(1, afterState.StateVersion);
        Assert.Equal(0, afterState.ConstraintVersion);

        var afterConstraints = afterState.WithNextConstraints();
        Assert.Equal(1, afterConstraints.ConstraintVersion);
        Assert.Equal(1, afterConstraints.StateVersion);

        Assert.False(initial.CanReusePlanWith(afterState));
        Assert.True(initial.CanReusePlanWith(PlanStateVersions.Initial));
    }

    /// <summary>推进时间会动状态版本；这是"状态变了就不能复用旧方案"的最基本一处。</summary>
    [Fact]
    public void AdvancingTimeBumpsStateVersion()
    {
        var state = MakeState();
        var before = state.Versions.StateVersion;
        state.AdvanceTo(500);
        Assert.Equal(before + 1, state.Versions.StateVersion);
    }

    /// <summary>值相等比较只认决策相关字段：时刻不同但其余相同，不应被判成两个不同状态。</summary>
    [Fact]
    public void ValueEqualsIgnoresTimeAndDiagnostics()
    {
        var left = MakeState();
        var right = left;
        right.NowMs = 12_345;
        right.Versions = new PlanStateVersions(9, 9, 9, 9);
        Assert.True(left.ValueEquals(right));

        right.GcdRemainingMs = 1;
        Assert.False(left.ValueEquals(right));
    }

    /// <summary>义务进度进状态：完成与否必须影响状态相等性，否则缓存会把"做完了"和"没做"混为一谈。</summary>
    [Fact]
    public void ObligationProgressIsPartOfStateEquality()
    {
        var left = MakeState();
        var right = left;
        // 义务进度是**表项的状态**（P2-WP2 起）：登记同一条义务、把它标满足，状态就必须不等。
        Assert.True(right.TryAddObligation(
            PlanConstraintKind.ActionObligation, 97, 0, 30_000, PlanFactStamp.Applied));
        var obligation = right.IndexOfObligation(PlanConstraintKind.ActionObligation, 97, 0, 30_000);
        Assert.True(obligation >= 0);
        right.Obligations[obligation].Satisfy(PlanFactStamp.Applied);
        Assert.False(left.ValueEquals(right));
        Assert.NotEqual(left.ComputeCheapKey(), right.ComputeCheapKey());
    }

    /// <summary>敌人身份查表：同一 ObjectId 不同生命周期序号是两个不同目标。</summary>
    [Fact]
    public void EnemyLookupUsesLifecycleIdentity()
    {
        var state = MakeState();
        var before = PlanTargetId.For(400u, 1);
        var afterRebirth = before.NextLifecycle();

        Assert.Equal(0, state.IndexOfEnemy(before));
        Assert.Equal(-1, state.IndexOfEnemy(afterRebirth));
        Assert.Equal(400u, afterRebirth.ObjectId);
        Assert.NotEqual(before, afterRebirth);
    }

    /// <summary>无目标身份与真实目标不相等，也不允许为 0 号对象造身份。</summary>
    [Fact]
    public void NoneTargetIsDistinctFromRealTarget()
    {
        Assert.True(PlanTargetId.None.IsNone);
        Assert.False(PlanTargetId.For(1u, 1).IsNone);
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanTargetId.For(0u, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanTargetId.For(1u, 0));
        Assert.Throws<InvalidOperationException>(() => PlanTargetId.None.NextLifecycle());
    }

    /// <summary>未知组的诊断：没接线的组必须显式报未知，而不是静默为"已知且为 0"。</summary>
    [Fact]
    public void UnknownGroupsReportsUnwiredGroups()
    {
        var empty = default(PlannerState);
        var groups = empty.UnknownGroups();
        Assert.True(groups.HasFlag(PlannerStateGroups.Self));
        Assert.True(groups.HasFlag(PlannerStateGroups.Enemies));

        var wired = MakeState();
        Assert.False(wired.UnknownGroups().HasFlag(PlannerStateGroups.Enemies));
    }

    // 一个"接线完整"的起点：GCD、一个复唱组、一个敌人、一个 buff。
    private static PlannerState MakeState()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 2_500;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.Mp = 10_000;
        state.SelfStatuses[0] = new PlanStatusSlot
        {
            StatusId = 120,
            ExpiresAtMs = 30_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied
        };
        state.SelfStatusCount = 1;
        state.RecastGroups[0] = new PlanRecastSlot
        {
            GroupKey = 7,
            Charges = 1,
            MaxCharges = 1,
            PerChargeMs = 6_000,
            NextChargeAtMs = 6_000,
            Stamp = PlanFactStamp.Observed
        };
        state.RecastGroupCount = 1;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400u, 1),
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            DistanceMilliYalms = 5_000,
            HitboxRadiusMilliYalms = 1_000,
            Stamp = PlanFactStamp.Observed
        };
        state.EnemyCount = 1;
        state.CombatEndMs = 120_000;
        return state;
    }

    // ── 量谱槽与等价判定的漏项（P1-WP2） ─────────────────────────────────────

    /// <summary>
    /// **只改一个量谱字段，两个状态就必须不相等。**
    ///
    /// <para>
    /// 量谱改变合法性（军神期间才有完美音调、灵魂之声够了才有光辉箭），所以量谱不同 = 状态不同。
    /// 若这条不成立，搜索会把"灵魂之声 100"与"灵魂之声 0"当成同一个节点缓存，
    /// 第二条分支直接被吃掉，而且不会有任何测试变红。
    /// </para>
    /// <para>
    /// 牙在这里：只改 `Value`、只改 `ExpiresAtMs`、只改 `Stamp` 三种改法都各断言一次——
    /// 少了后两种就是"值对了但时间或可信度不对"，那种状态在搜索里同样会让错的动作被判合法。
    /// </para>
    /// </summary>
    [Fact]
    public void GaugeSlotsParticipateInValueEquality()
    {
        var baseline = WithGauge(MakeState(), PlanGaugeField.Repertoire, value: 3, expiresAtMs: 30_000);

        // 同一个状态复一遍：必须相等（防止"永远不等"这种假通过）。
        var same = WithGauge(MakeState(), PlanGaugeField.Repertoire, value: 3, expiresAtMs: 30_000);
        Assert.True(baseline.ValueEquals(same));

        // 只改值。
        var differentValue = WithGauge(MakeState(), PlanGaugeField.Repertoire, value: 4, expiresAtMs: 30_000);
        Assert.False(baseline.ValueEquals(differentValue));

        // 只改到期时刻。
        var differentExpiry = WithGauge(MakeState(), PlanGaugeField.Repertoire, value: 3, expiresAtMs: 29_000);
        Assert.False(baseline.ValueEquals(differentExpiry));

        // 只改可信度。
        var differentStamp = MakeState();
        Assert.True(differentStamp.SetGauge(PlanGaugeField.Repertoire, 3, 30_000, PlanFactStamp.Estimated));
        Assert.False(baseline.ValueEquals(differentStamp));

        // 字段数不同也要不等（"有灵魂之声这一格"与"没有这一格"不是同一个状态）。
        var extraField = WithGauge(baseline, PlanGaugeField.SoulVoice, value: 50, expiresAtMs: PlannerClock.UnknownMs);
        Assert.False(baseline.ValueEquals(extraField));
    }

    /// <summary>
    /// **复唱槽的 `PerChargeMs` 与 `MaxCharges` 必须参与比较。**
    ///
    /// <para>
    /// 技能速度会按此刻的动作速度重写单次时长，而"还要多久"与"用掉一层之后怎么计"
    /// 都读它。只比层数与下一层时刻，会把"同一层数、不同单次时长"的两个槽判成相同——
    /// 这是本轮修掉的一个真实漏项（`PlannerState.cs` 的比较里当时只有 GroupKey/Charges/NextChargeAtMs）。
    /// </para>
    /// </summary>
    [Fact]
    public void RecastEqualityCoversPerChargeAndMaxCharges()
    {
        var baseline = MakeState();
        var sameSlot = baseline.Clone();
        Assert.True(baseline.ValueEquals(sameSlot));

        // 只改单次时长。
        var differentPerCharge = baseline.Clone();
        differentPerCharge.RecastGroups[0].PerChargeMs = 5_000;
        Assert.False(baseline.ValueEquals(differentPerCharge));

        // 只改满层数。
        var differentMax = baseline.Clone();
        differentMax.RecastGroups[0].MaxCharges = 3;
        Assert.False(baseline.ValueEquals(differentMax));
    }

    /// <summary>
    /// **敌人的血量与 DoT 快照必须参与比较。**
    ///
    /// <para>
    /// DoT 还剩几跳决定要不要补、补哪一发；血量决定"这一个还值不值得打"。
    /// 以前只比"可攻击/免疫"，于是"还剩 3 跳"与"没挂 DoT"同形（`PlannerState.cs:282` 那处漏项）。
    /// </para>
    /// </summary>
    [Fact]
    public void EnemyEqualityCoversHpAndDotSnapshot()
    {
        var baseline = MakeState();
        var same = baseline.Clone();
        Assert.True(baseline.ValueEquals(same));

        // 只改血量。
        var differentHp = baseline.Clone();
        differentHp.Enemies[0].Hp = 499_000;
        Assert.False(baseline.ValueEquals(differentHp));

        // 只改一条 DoT 的到期时刻。
        var differentDot = baseline.Clone();
        differentDot.Enemies[0].Statuses[0] = new PlanStatusSlot
        {
            StatusId = 1200,
            ExpiresAtMs = 21_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied
        };
        Assert.False(baseline.ValueEquals(differentDot));

        // 只改同一条 DoT 的层数。
        var differentStacks = differentDot.Clone();
        differentStacks.Enemies[0].Statuses[0].Stacks = 2;
        Assert.False(differentDot.ValueEquals(differentStacks));
    }

    /// <summary>
    /// **环境一组必须参与比较。**
    ///
    /// <para>
    /// 这一组此前**完全没比**。后果不是"少一次改变判定"，而是：已知的战斗终点不同的两个状态
    /// 会被判成同一个节点，于是搜索以为还有很久，把动作排到战斗结束之后。
    /// </para>
    /// </summary>
    [Fact]
    public void EnvironmentFieldsParticipateInValueEquality()
    {
        var baseline = MakeState();
        var same = baseline.Clone();
        Assert.True(baseline.ValueEquals(same));

        // 只改战斗终点。
        var differentEnd = baseline.Clone();
        differentEnd.CombatEndMs = 90_000;
        Assert.False(baseline.ValueEquals(differentEnd));

        // 只改阶段。
        var differentPhase = baseline.Clone();
        differentPhase.Phase = 2;
        Assert.False(baseline.ValueEquals(differentPhase));

        // 只改事件数（塞一条已知事件）。
        var withEvent = baseline.Clone();
        withEvent.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 10_000,
            EndMs = 20_000
        };
        withEvent.TimelineEventCount = 1;
        Assert.False(baseline.ValueEquals(withEvent));
        Assert.False(withEvent.ValueEquals(baseline));
    }

    /// <summary>
    /// **条数相同、内容不同的两个状态不是同一个状态。**
    ///
    /// <para>
    /// 这条守的是一个"看起来正常"的缺口：环境比较最初只比 <see cref="PlannerState.TimelineEventCount"/>。
    /// 后果不能靠"少一次改变判定"来描述——两个条数相同、事件不同的状态被判成同一个节点，
    /// 于是**把事件真正填进状态之后，搜索仍然看不见它们**。所有既有测试依然全绿，
    /// 因为它们测的只是"条数变了会被发现"。
    /// </para>
    /// <para>
    /// 四组判据分别钉住四件事：① 时刻变了必须不等；② 种类变了；③ 只有置信度变了也必须不等
    /// ——硬可行性只认可靠戳，于是"同一个窗口，一个观测得到、一个只是估计"是两个不同的状态；
    /// ④ 目标身份变了。每一组同时断言 <see cref="PlannerState.ComputeCheapKey"/> 也跟着变：
    /// 那是单向约定——<c>ValueEquals</c> 比的字段，便宜键必须混进去，否则同一个桶里装着不同状态。
    /// </para>
    /// </summary>
    [Fact]
    public void TimelineEventContentParticipatesInValueEquality()
    {
        var baseline = MakeState();
        baseline.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 10_000,
            EndMs = 20_000,
            Stamp = PlanFactStamp.Observed
        };
        baseline.TimelineEventCount = 1;

        // 逐字节复制必须相等且同键（否则下面四条不说明任何事）。
        var same = baseline.Clone();
        Assert.True(baseline.ValueEquals(same));
        Assert.Equal(baseline.ComputeCheapKey(), same.ComputeCheapKey());

        // ① 条数不变、时刻变了。
        var differentAt = baseline.Clone();
        differentAt.TimelineEvents[0].AtMs = 10_001;
        Assert.False(baseline.ValueEquals(differentAt));
        Assert.NotEqual(baseline.ComputeCheapKey(), differentAt.ComputeCheapKey());

        // ② 条数不变、种类变了。
        var differentKind = baseline.Clone();
        differentKind.TimelineEvents[0].Kind = PlanTimelineEventKind.PhaseChange;
        Assert.False(baseline.ValueEquals(differentKind));
        Assert.NotEqual(baseline.ComputeCheapKey(), differentKind.ComputeCheapKey());

        // ③ 条数不变、只有置信度变了。
        var differentStamp = baseline.Clone();
        differentStamp.TimelineEvents[0].Stamp = PlanFactStamp.Estimated;
        Assert.False(baseline.ValueEquals(differentStamp));
        Assert.NotEqual(baseline.ComputeCheapKey(), differentStamp.ComputeCheapKey());

        // ④ 条数不变、目标身份变了。
        var differentSubject = baseline.Clone();
        differentSubject.TimelineEvents[0].Subject = PlanTargetId.For(0x4000_0001UL, 1);
        Assert.False(baseline.ValueEquals(differentSubject));
        Assert.NotEqual(baseline.ComputeCheapKey(), differentSubject.ComputeCheapKey());
    }

    /// <summary>
    /// **`ComputeCheapKey` 与 `ValueEquals` 的方向必须一致**：相等 ⇒ 同键。
    ///
    /// <para>
    /// 反向不成立（键可以撞，撞了退化成一次 `ValueEquals` 复检），但正向必须成立——
    /// 否则两个相等的状态落在两个缓存桶里，去重彻底失效而结果仍然"看起来对"。
    /// 这里用 1 000 个随机变异状态直接搜反例。
    /// </para>
    /// </summary>
    [Fact]
    public void CheapKeyIsCompatibleWithValueEquals()
    {
        var random = new Random(20261027);
        var states = new List<PlannerState>(1_001);
        for (var index = 0; index < 1_000; index++)
            states.Add(Mutate(MakeState(), random));

        foreach (var left in states)
        {
            foreach (var right in states)
            {
                if (!left.ValueEquals(right))
                    continue;
                Assert.True(
                    left.ComputeCheapKey() == right.ComputeCheapKey(),
                    "ValueEquals says these two states are the same, but ComputeCheapKey disagrees.");
            }
        }
    }

    // 随机改动一个状态的一个分量；用来造"几乎相同"的状态对。
    private static PlannerState Mutate(PlannerState state, Random random)
    {
        var mutated = state.Clone();
        switch (random.Next(12))
        {
            case 0:
                mutated.GcdRemainingMs = random.Next(0, 3_000);
                break;
            case 1:
                mutated.AnimationLockRemainingMs = random.Next(0, 1_000);
                break;
            case 2:
                mutated.Resource = random.Next(0, 101);
                break;
            case 3:
                mutated.Hp += (uint)random.Next(-100, 100);
                break;
            case 4:
                mutated.SelfStatuses[0].ExpiresAtMs = random.Next(0, 40_000);
                break;
            case 5:
                mutated.RecastGroups[0].Charges = (byte)random.Next(0, 2);
                break;
            case 6:
                mutated.RecastGroups[0].PerChargeMs = random.Next(1_000, 10_000);
                break;
            case 7:
                mutated.Enemies[0].Hp = (uint)random.Next(400_000, 500_001);
                break;
            case 8:
                mutated.Enemies[0].Statuses[0] = new PlanStatusSlot
                {
                    StatusId = 1200,
                    ExpiresAtMs = random.Next(0, 30_000),
                    Stacks = (byte)random.Next(0, 3),
                    Stamp = PlanFactStamp.Applied
                };
                break;
            case 9:
                mutated.Phase = random.Next(0, 3);
                break;
            case 10:
                mutated.CombatEndMs = random.Next(60_000, 120_001);
                break;
            default:
                mutated.SetGauge(PlanGaugeField.Repertoire, random.Next(0, 5), random.Next(0, 45_000), PlanFactStamp.Observed);
                break;
        }

        return mutated;
    }

    // 给状态挂一格量谱字段。
    private static PlannerState WithGauge(PlannerState state, PlanGaugeField field, int value, long expiresAtMs)
    {
        Assert.True(state.SetGauge(field, value, expiresAtMs, PlanFactStamp.Observed));
        return state;
    }
}
