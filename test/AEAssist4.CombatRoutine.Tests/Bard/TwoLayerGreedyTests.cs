using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 两层架构 L1 的对账门：Gain 的算术必须与"跳数 × 每跳威力 × 快照倍率 × 发动率"的独立闭式相等，
/// 位过滤与并列规则必须能被单独钉住。
///
/// <para>
/// **为什么这里手算闭式而不调用 L1 的第二条路径**：L1 的 DoT 差值走 <c>kernel.Apply</c> 的结算，
/// 如果测试也走同一个入口，两边一起错时不会有任何断言变红。闭式用的是
/// <c>CountTicksOver</c> + 状态槽快照字段，与 <see cref="BardExpectedGain.DotDelta"/> 的
/// "结算前后槽位求差"是两条独立路径。
/// </para>
/// </summary>
public sealed class TwoLayerGreedyTests
{
    // 职业事实：DoT 45 秒、3 秒一跳。这里写字面量而不是引用 BardJobFacts，
    // 是因为世界与包各自带一份同名类型（CS0433）；值必须与事实表一致，改动由世界侧测试兜底。
    private const long DotDurationMs = 45_000;
    private const long DotTickMs = 3_000;

    private const int CausticBite = 7406;
    private const uint CausticBiteStatus = 1200;
    private const int BurstShot = 16495;
    private const int ApexArrow = 16496;
    private const int BlastArrow = 25784;
    private const uint BlastArrowReady = 2692;

    private static readonly PlanTargetId EnemyIdentity = PlanTargetId.For(400UL, 1);

    /// <summary>
    /// 新铺一条 DoT：Gain 的 DoT 部分 = 有效跳数 × 每跳威力 × 快照倍率 × 期望发动率；
    /// 快照锁定在生效时刻，到期 = 生效 + <see cref="DotDurationMs"/>。
    /// </summary>
    [Fact]
    public void FreshDotGainEqualsTicksTimesPerTickTimesSnapshot()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();
        var action = PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyIdentity));

        Assert.True(kernel.IsLegal(state, action, out var reason), reason);
        var gain = BardExpectedGain.Of(kernel, state, action);
        Assert.True(float.IsFinite(gain), "a freshly applied DoT on a known target must have a finite gain");

        Assert.True(kernel.Apply(state, action, out var after, out var effectiveAtMs));
        var slot = after.Enemies[0].Statuses[0];
        Assert.True(slot.IsUsed);
        Assert.Equal(CausticBiteStatus, slot.StatusId);
        Assert.Equal(effectiveAtMs, slot.DotSnapshot.LockedAtMs);
        Assert.Equal(effectiveAtMs + DotDurationMs, slot.ExpiresAtMs);

        var direct = BardRewardModel.DirectRewardOf(state, CausticBite, effectiveAtMs);
        var ticks = BardRewardModel.CountTicksOver(effectiveAtMs, slot.ExpiresAtMs);
        Assert.Equal(DotDurationMs / DotTickMs, ticks);
        Assert.Equal(ClosedForm(in slot, ticks), gain - direct, Relative(ClosedForm(in slot, ticks)));
    }

    /// <summary>
    /// 刷新一条还在跑的 DoT：只赚到"新到期 − 旧到期"的额外跳数，并且被覆盖的剩余跳按**旧快照**结算。
    /// 旧快照倍率更高时净收益为负——刷新不是白送的，这条断言钉住"覆盖有代价"。
    /// </summary>
    [Fact]
    public void RefreshGainSubtractsTicksAtTheOldSnapshot()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();

        // 旧 DoT：0 毫秒锁定、倍率 1250、40000 到期（相对新铺的 45000 少了 2 跳）。
        var old = new PlanStatusSlot { StatusId = CausticBiteStatus, Stacks = 1, Stamp = PlanFactStamp.Applied };
        old.RefreshDotUntil(40_000, 1, PlanFactStamp.Applied, 0, 1_250, 0, 1_600, 0, 1_250);
        state.Enemies[0].Statuses[0] = old;

        var action = PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyIdentity));
        var gain = BardExpectedGain.Of(kernel, state, action);
        Assert.True(float.IsFinite(gain));

        Assert.True(kernel.Apply(state, action, out var after, out var effectiveAtMs));
        var slot = after.Enemies[0].Statuses[0];
        Assert.Equal(effectiveAtMs + DotDurationMs, slot.ExpiresAtMs);

        var direct = BardRewardModel.DirectRewardOf(state, CausticBite, effectiveAtMs);
        var newTicks = BardRewardModel.CountTicksOver(effectiveAtMs, slot.ExpiresAtMs);
        var oldTicks = BardRewardModel.CountTicksOver(effectiveAtMs, old.ExpiresAtMs);
        // 旧到期之后那几跳本来会按基准倍率重挂，不算刷新赚到的（反事实基线）。
        var baseline = ClosedForm(in slot, newTicks - oldTicks) / (slot.DotSnapshot.DamageMultiplierMilli / 1000f);
        var expected = ClosedForm(in slot, newTicks) - ClosedForm(in old, oldTicks) - baseline;
        Assert.Equal(expected, gain - direct, Relative(expected));
        Assert.True(gain - direct < 0f, "refreshing at a worse snapshot must cost value, not create it");
    }

    /// <summary>
    /// 位过滤：Fire 组点着 = 必须打（Fire），Release 组点着 = 允许，未点着 = Skip，无组动作永远允许。
    /// </summary>
    [Fact]
    public void DirectiveJudgesFireAndReleaseGroups()
    {
        Assert.Equal(BardDirectiveVerdict.Allow, DirectiveApplier.Judge(BardDirective.ReleaseEverything, ApexArrow));
        Assert.Equal(BardDirectiveVerdict.Skip, DirectiveApplier.Judge(BardDirective.Empty, ApexArrow));

        // Apex 是释放组：点着 = 放行，未点着 = Hold；只有 Party/Finale/Song/BarragePotion 是直接触发。
        var fireApex = BardDirective.ReleaseEverything.With(BardDirectiveGroup.Apex, true);
        Assert.Equal(BardDirectiveVerdict.Allow, DirectiveApplier.Judge(fireApex, ApexArrow));

        var fireParty = BardDirective.Empty.With(BardDirectiveGroup.Party, true);
        Assert.Equal(BardDirectiveVerdict.Fire, DirectiveApplier.Judge(fireParty, 101));
        // Fire 是组级的：Party 组里两个动作一起"必须打"，不是只打第一个。
        Assert.Equal(BardDirectiveVerdict.Fire, DirectiveApplier.Judge(fireParty, 118));

        // 无组动作不受任何位影响。
        Assert.Equal(BardDirectiveVerdict.Allow, DirectiveApplier.Judge(BardDirective.Empty, BurstShot));
        Assert.Equal(BardDirectiveVerdict.Allow, DirectiveApplier.Judge(BardDirective.Empty, 99_999));
    }

    /// <summary>
    /// 候选域只由"位 + 合法性"决定：全关时只有无组动作留下，点着 Apex 时 Apex 才进入（若合法）。
    /// </summary>
    [Fact]
    public void CollectOnlyEmitsActionsTheDirectiveAllows()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();
        var buffer = new GreedyCandidate[GreedyCandidates.Capacity];

        var closed = GreedyCandidates.Collect(kernel, state, BardDirective.Empty, PlanActionKind.Gcd, buffer, out _);
        Assert.True(closed > 0, "filler GCDs must never be held: the GCD lane cannot be empty");
        for (var index = 0; index < closed; index++)
            Assert.Equal(BardDirectiveGroup.None, BardDirectiveGroups.GroupOf(buffer[index].Action.ActionId));

        var released = GreedyCandidates.Collect(kernel, state, BardDirective.ReleaseEverything, PlanActionKind.Gcd, buffer, out _);
        Assert.True(released >= closed);
    }

    /// <summary>
    /// 并列规则：Fire 优先（组内按目录序号取小），否则最大 Gain、并列按目录序号；oGCD 车道最优 ≤ 0 不打。
    /// </summary>
    [Fact]
    public void SelectionPrefersFireThenGainThenCatalogOrder()
    {
        var fire = new GreedyCandidate(BardAction.ApexArrow, PlanAction.Of(ApexArrow, PlanActionKind.Gcd, PlanTarget.Self), 0f, true);
        var better = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Gcd, PlanTarget.Self), 500f, false);
        Assert.True(GreedyExecutor.Select([better, fire], PlanActionKind.Gcd, out var chosen));
        Assert.Equal(ApexArrow, chosen.Action.ActionId);

        var lowOrdinal = new GreedyCandidate(BardAction.ApexArrow, PlanAction.Of(ApexArrow, PlanActionKind.Gcd, PlanTarget.Self), 0f, true);
        var highOrdinal = new GreedyCandidate(BardAction.RadiantEncore, PlanAction.Of(36977, PlanActionKind.Gcd, PlanTarget.Self), 0f, true);
        Assert.True(GreedyExecutor.Select([highOrdinal, lowOrdinal], PlanActionKind.Gcd, out chosen));
        Assert.Equal(ApexArrow, chosen.Action.ActionId);

        var left = new GreedyCandidate(BardAction.CausticBite, PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.Self), 100f, false);
        var right = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Gcd, PlanTarget.Self), 100f, false);
        Assert.True(GreedyExecutor.Select([right, left], PlanActionKind.Gcd, out chosen));
        // 并列取目录序号小者：BurstShot 是第 0 号，CausticBite 是第 2 号。
        Assert.Equal(BurstShot, chosen.Action.ActionId);

        var zero = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Ogcd, PlanTarget.Self), 0f, false);
        Assert.False(GreedyExecutor.Select([zero], PlanActionKind.Ogcd, out _));
        Assert.True(GreedyExecutor.Select([zero], PlanActionKind.Gcd, out _));
    }

    /// <summary>同一状态两次求值必须逐位相同——这是反事实实验与复现检查的前提。</summary>
    [Fact]
    public void GainAndCandidatesAreDeterministic()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();
        var action = PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyIdentity));

        var first = BardExpectedGain.Of(kernel, state, action);
        var second = BardExpectedGain.Of(kernel, state, action);
        Assert.Equal(first, second);

        var a = new GreedyCandidate[GreedyCandidates.Capacity];
        var b = new GreedyCandidate[GreedyCandidates.Capacity];
        var countA = GreedyCandidates.Collect(kernel, state, BardDirective.ReleaseEverything, PlanActionKind.Gcd, a, out _);
        var countB = GreedyCandidates.Collect(kernel, state, BardDirective.ReleaseEverything, PlanActionKind.Gcd, b, out _);
        Assert.Equal(countA, countB);
        for (var index = 0; index < countA; index++)
        {
            Assert.Equal(a[index].Action.ActionId, b[index].Action.ActionId);
            Assert.Equal(a[index].Gain, b[index].Gain);
        }
    }

    /// <summary>
    /// 绝峰箭要把消耗掉的灵魂之声按同一发的边际价扣回去：档位威力正好是"每点 7 威力"，
    /// 所以灵魂之声不满 80 时净收益为 0（不如填充 GCD），满 80 时净收益恰好是爆裂箭那一段。
    ///
    /// <para>
    /// 这条钉住的是一个真实缺口：不扣资源成本时，L1 会在灵魂之声 40 左右就打绝峰箭，
    /// 而 <c>blast-ready(2692)</c> 只在施放瞬间灵魂之声 ≥ 80 才授予，于是 700 威力的爆裂箭
    /// 永远打不出来（ref-102 的参考序列有 8 发）。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(60, 0f)]
    [InlineData(100, 1f)]
    public void ApexArrowChargesSoulVoiceAtItsOwnMarginalPrice(int soulVoice, float blastShare)
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();
        Assert.True(state.SetGauge(PlanGaugeField.SoulVoice, soulVoice, 0, PlanFactStamp.Observed));
        var action = PlanAction.Of(ApexArrow, PlanActionKind.Gcd, PlanTarget.Self);

        Assert.True(kernel.IsLegal(state, action, out var reason), reason);
        var gain = BardExpectedGain.Of(kernel, state, action);
        Assert.True(float.IsFinite(gain), "Apex Arrow gain must stay finite");

        Assert.True(kernel.Apply(state, action, out var after, out var effectiveAtMs));
        var blast = BardRewardModel.DirectRewardOf(state, BlastArrow, effectiveAtMs);
        Assert.Equal(blast * blastShare, gain, Relative(blast));
        // 满灵魂之声这一发确实给了爆裂箭预备，不满则不给——缺口就在这里。
        Assert.Equal(soulVoice >= 80, BardMechanics.IndexOfSelfStatus(in after, BlastArrowReady) >= 0);
    }

    // 跳数 × 每跳威力 × 快照倍率 × 期望发动率（期望 = 暴击与直击两条独立乘区）。
    private static float ClosedForm(in PlanStatusSlot slot, long ticks)
    {
        Assert.True(BardRewardModel.TryGetDotPotency(slot.StatusId, out var perTick));
        var snapshot = slot.DotSnapshot;
        var multiplier = snapshot.DamageMultiplierMilli / 1000f;
        var expected = (1f + snapshot.CriticalHitRateMilli / 1000f * (snapshot.CriticalHitMultiplierMilli / 1000f - 1f))
            * (1f + snapshot.DirectHitRateMilli / 1000f * (snapshot.DirectHitMultiplierMilli / 1000f - 1f));
        return ticks * perTick * multiplier * expected;
    }

    private static float Relative(float value) => MathF.Max(MathF.Abs(value) * 1e-4f, 1e-3f);

    // 一个最小可用状态：GCD 就绪、120 秒战斗、一个可打且寿命未知的敌人（没有 DoT）。
    private static PlannerState BareState()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.GcdRemainingMs = 0;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = EnemyIdentity,
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            DistanceMilliYalms = 0,
            EstimatedRemainingLifeMs = PlanEnemySlot.UnknownRemainingLifeMs,
            Stamp = PlanFactStamp.Observed,
        };
        state.EnemyCount = 1;
        return state;
    }
}

