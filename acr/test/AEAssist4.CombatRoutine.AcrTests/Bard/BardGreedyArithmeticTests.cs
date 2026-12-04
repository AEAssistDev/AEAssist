using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 决策面剩余算术的对账门：Gain 必须与「跳数 × 每跳威力 × 快照倍率 × 发动率」的独立闭式相等，
/// 候选域只由合法性决定，选择规则只按 Gain 与目录序号。
/// 手算闭式而不调第二条路径：DoT 差值走 <c>kernel.Apply</c> 的结算，测试若也走同一入口，
/// 两边一起错时没有断言会红。闭式用 <c>CountTicksOver</c> + 状态槽快照字段，与 `DotDelta` 的"结算前后求差"是两条独立路径。
/// </summary>
public sealed class BardGreedyArithmeticTests
{
    // 职业事实：DoT 45 秒、3 秒一跳。这里写字面量而不是引用 BardJobFacts，
    // 是因为世界与包各自带一份同名类型（CS0433）；值必须与事实表一致，改动由世界侧测试兜底。
    private const long DotDurationMs = 45_000;
    private const long DotTickMs = 3_000;
    private const long GcdSlotMs = 2_500;

    private const int CausticBite = 7406;
    private const uint CausticBiteStatus = 1200;
    private const uint StormBiteStatus = 1201;
    private const int IronJaws = 3560;
    private const int BurstShot = 16495;
    private const int ApexArrow = 16496;
    private const int BlastArrow = 25784;
    private const uint BlastArrowReady = 2692;
    private const int PitchPerfect = 7404;
    private const int MagesBalladSong = 114;
    private const int HeartbreakShot = 36975;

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
    /// 药水是运行时事实：内核把它当参数传进来时，新刷 DoT 的快照锁住 ×1.10；到期时刻的估值不假设药水还在。
    /// </summary>
    [Fact]
    public void PotionActiveLocksRuntimePotionIntoTheNewSnapshot()
    {
        var plainKernel = new BardPlanningKernel(60_000);
        var potionKernel = new BardPlanningKernel(60_000) { PotionActive = true };
        var state = BareState();
        var action = PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyIdentity));

        Assert.True(plainKernel.Apply(state, action, out var plain, out var plainAt));
        Assert.True(potionKernel.Apply(state, action, out var withPotion, out var potionAt));
        Assert.Equal(plainAt, potionAt);

        var plainMilli = plain.Enemies[0].Statuses[0].DotSnapshot.DamageMultiplierMilli;
        var potionMilli = withPotion.Enemies[0].Statuses[0].DotSnapshot.DamageMultiplierMilli;
        Assert.Equal(1.10, potionMilli / (double)plainMilli, 2);

        // 快照锁在施加那一刻；之后的到期估值没有药水参数，不能再乘一次。
        var atExpiry = BardMechanics.PlanStatusBonus.At(
            in withPotion, potionAt + DotDurationMs).DamageMultiplierMilli;
        Assert.True(atExpiry < potionMilli, "potion must not leak into the deferred multiplier");
    }

    /// <summary>
    /// 伶牙俐齿的候选收益里，自身直伤只出现一次：扣掉 DirectRewardOf 之后，剩下的正好是续期价
    /// <see cref="BardExpectedGain.RefreshSlotGain"/>（一次续两条）。
    /// </summary>
    [Fact]
    public void IronJawsGainCountsItsOwnDirectDamageExactlyOnce()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();
        var old = new PlanStatusSlot { StatusId = CausticBiteStatus, Stacks = 1, Stamp = PlanFactStamp.Applied };
        old.RefreshDotUntil(40_000, 1, PlanFactStamp.Applied, 0, 1_250, 0, 1_600, 0, 1_250);
        state.Enemies[0].Statuses[0] = old;

        var action = PlanAction.Of(IronJaws, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyIdentity));
        var gain = BardExpectedGain.Of(kernel, state, action);
        Assert.True(float.IsFinite(gain));
        Assert.True(kernel.Apply(state, action, out var after, out var effectiveAtMs));

        var direct = BardRewardModel.DirectRewardOf(state, IronJaws, effectiveAtMs);
        var slotGain = BardExpectedGain.RefreshSlotGain(
            in state, in old, in after.Enemies[0].Statuses[0], effectiveAtMs, long.MaxValue, null);
        Assert.True(direct > 0f);
        Assert.Equal(slotGain, gain - direct, Relative(MathF.Abs(slotGain) + 1f));
    }

    /// <summary>
    /// 刷新一条还在跑的 DoT：只把手里剩余的跳从旧快照倍率换成新快照倍率，延长段按它自己到期时刻的倍率对账；
    /// 剩余跳那一项再按「已经过去的跳数占满存量的比例」折现。旧快照倍率更高时净收益为负——
    /// 刷新不是白送的，这条断言钉住「覆盖有代价」：判据不比整整一份 DoT 的差价，也不假装下一格再刷能拿到同样的倍率。
    /// </summary>
    [Fact]
    public void RefreshGainRepricesOnlyTheRemainingTicks()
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
        var oldTicks = BardRewardModel.CountTicksOver(effectiveAtMs, old.ExpiresAtMs);
        // 跳网格在全局 3 秒整点上：生效 2500 → 剩余 13 跳（3000…39000）。
        Assert.Equal(13, oldTicks);

        Assert.True(BardRewardModel.TryGetDotPotency(slot.StatusId, out var perTick));
        var oldMultiplier = old.DotSnapshot.DamageMultiplierMilli / 1000f;
        var newMultiplier = slot.DotSnapshot.DamageMultiplierMilli / 1000f;

        // 剩余 13 跳按 (新倍率 − 旧倍率) 重算，再乘新快照的期望发动率（旧快照是手搭的、发动率 0），
        // 以及「已经过去的跳数占满存量的比例」折现（(15−13)/15）：手里还剩 13 跳，说明这一续期已经
        // 提前消耗了 2 跳的未来重拍机会，只值 2/15。延长那 2 跳两侧倍率相同，所以结束项为 0。
        var snapshot = slot.DotSnapshot;
        var expectedFactor = (1f + snapshot.CriticalHitRateMilli / 1000f * (snapshot.CriticalHitMultiplierMilli / 1000f - 1f))
            * (1f + snapshot.DirectHitRateMilli / 1000f * (snapshot.DirectHitMultiplierMilli / 1000f - 1f));
        var fullTicks = DotDurationMs / DotTickMs;
        var elapsedFraction = (float)(fullTicks - oldTicks) / fullTicks;
        var expected = oldTicks * perTick * (newMultiplier - oldMultiplier) * expectedFactor * elapsedFraction;
        Assert.Equal(expected, gain - direct, Relative(expected));
        Assert.True(gain - direct < 0f, "refreshing at a worse snapshot must cost value, not create it");
    }

    /// <summary>
    /// 前置事实的合成算术：宿主剩余容量与「策略上限 − 本周期已交发数」取小，下限 0。
    /// </summary>
    [Theory]
    [InlineData(2, 0, 2, 2)] // 满格、还没交过：还能交 2 发（含本帧这一发）。
    [InlineData(2, 1, 2, 1)] // 本格已交过 1 发：含本帧只剩 1 发，依赖偏序不该在这里触发（歌会被挤出这一格）。
    [InlineData(1, 0, 2, 1)] // 宿主只给 1 个插槽：这一格打完就没了。
    [InlineData(0, 0, 2, 0)] // 宿主不给插槽：这一格排满，不该记"蒸发损失"。
    [InlineData(3, 0, 2, 2)] // 宿主多报也不能突破策略上限。
    [InlineData(2, 2, 2, 0)] // 自己记的预算已经用尽：0。
    public void WeaveCapacityComposeTakesTheSmallerBudget(int hostRemaining, int submitted, int maxWeaves, int expected)
        => Assert.Equal(expected, WeaveCapacityFact.Compose(hostRemaining, submitted, maxWeaves).RemainingOgcds);

    // ── 资源存续依赖偏序 ──────────────────────────────
    // 一个 GCD 周期两个织入槽，域里同时有「换歌 + 完美音调 + 碎心箭」。换歌 SingSong 会清 Repertoire，
    // 先打会让第二槽的 PP 根本打不出来；依赖偏序把 PP 前置。规则只认「常规规则会选中的那一发换歌」。

    private static GreedyCandidate PitchPerfectCandidate(float gain = 200f) =>
        new(BardAction.PitchPerfect, PlanAction.Of(PitchPerfect, PlanActionKind.Ogcd, PlanTarget.Self), gain);

    private static GreedyCandidate SongSwitchCandidate(float gain = 1300f) =>
        new(BardAction.MagesBallad, PlanAction.Of(MagesBalladSong, PlanActionKind.Ogcd, PlanTarget.Self), gain);

    private static GreedyCandidate HeartbreakCandidate(float gain = 300f) =>
        new(BardAction.HeartbreakShot, PlanAction.Of(HeartbreakShot, PlanActionKind.Ogcd, PlanTarget.Self), gain);

    /// <summary>本格还有 ≥2 发时，切歌前的 PP 越过那个换歌先打（碎心箭不被移出 Gain 比较）。</summary>
    [Fact]
    public void PitchPerfectBeatsTheSongSwitchThatWouldEraseIt()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(2);

        Assert.True(new GreedyPolicy().TrySelect(BareState(), candidates, PlanActionKind.Ogcd, in weave, out var chosen));
        Assert.Equal(PitchPerfect, chosen.Action.ActionId);
        Assert.Equal(BardAction.PitchPerfect, chosen.Catalog);
    }

    /// <summary>本格只剩 1 发时约束不触发：先打 PP 会把换歌挤出这一格，歌可能过期，交回最大 Gain。</summary>
    [Fact]
    public void DependencyRequiresAtLeastTwoWeaveSlots()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(1);

        Assert.True(new GreedyPolicy().TrySelect(BareState(), candidates, PlanActionKind.Ogcd, in weave, out var chosen));
        Assert.Equal(MagesBalladSong, chosen.Action.ActionId);
    }

    /// <summary>完美音调本身收益不为正时，不值得为它重排；交回常规规则。</summary>
    [Fact]
    public void ANonPositivePitchPerfectDoesNotTriggerTheDependency()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate(0f) };
        var weave = new WeaveCapacityFact(2);

        Assert.True(new GreedyPolicy().TrySelect(BareState(), candidates, PlanActionKind.Ogcd, in weave, out var chosen));
        Assert.Equal(MagesBalladSong, chosen.Action.ActionId);
    }

    /// <summary>其它动作靠更大 Gain 胜出时约束不介入：换歌不是销毁者，常规最大 Gain 说了算。</summary>
    [Fact]
    public void DependencyDoesNotFireWhenAnotherCandidateWinsOnGain()
    {
        var candidates = new[] { HeartbreakCandidate(2000f), SongSwitchCandidate(1300f), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(2);

        Assert.True(ResourceDependency.Applies(PlanActionKind.Ogcd, in weave));
        Assert.False(ResourceDependency.IsDestroyer(in candidates[0]));
        Assert.True(new GreedyPolicy().TrySelect(BareState(), candidates, PlanActionKind.Ogcd, in weave, out var chosen));
        Assert.Equal(HeartbreakShot, chosen.Action.ActionId);
    }

    /// <summary>没有换歌时约束不成立：常规最大 Gain 规则照旧（碎心箭 300 &gt; PP 200 时碎心胜出）。</summary>
    [Fact]
    public void WithoutASongSwitchTheNormalGainRuleStillDecides()
    {
        var candidates = new[] { HeartbreakCandidate(300f), PitchPerfectCandidate(200f) };
        var weave = new WeaveCapacityFact(2);

        Assert.False(ResourceDependency.IsDestroyer(in candidates[0]));
        Assert.False(ResourceDependency.IsDestroyer(in candidates[1]));
        Assert.True(new GreedyPolicy().TrySelect(BareState(), candidates, PlanActionKind.Ogcd, in weave, out var chosen));
        Assert.Equal(HeartbreakShot, chosen.Action.ActionId);
    }

    /// <summary>依赖关系本身只有结构面：GCD 车道不适用；被提前的那一发同样由选择规则排出（取 Gain 大的 PP）。</summary>
    [Fact]
    public void DependencyIsStructuralAndItsVictimIsChosenByTheSameOrdering()
    {
        var two = new WeaveCapacityFact(2);
        var songAndPp = new[] { SongSwitchCandidate(), PitchPerfectCandidate() };

        Assert.True(ResourceDependency.Applies(PlanActionKind.Ogcd, in two));
        Assert.True(ResourceDependency.IsDestroyer(in songAndPp[0]));
        Assert.True(ResourceDependency.IsDestroyedInput(in songAndPp[1]));
        Assert.False(ResourceDependency.Applies(PlanActionKind.Gcd, in two));

        var twoPp = new[] { SongSwitchCandidate(), PitchPerfectCandidate(220f), PitchPerfectCandidate(360f) };
        // 两条 PP 同 Catalog / 同 Ordinal，取 Gain 大的那一条：比较规则只有 GreedyPolicy 那一份。
        Assert.True(new GreedyPolicy().TrySelect(BareState(), twoPp, PlanActionKind.Ogcd, in two, out var chosen));
        Assert.Equal(360f, chosen.Gain);
    }

    /// <summary>
    /// 选择规则只剩两条：最大 Gain，并列取目录序号小者；oGCD 车道最优 ≤ 0 不打。
    /// </summary>
    [Fact]
    public void SelectionTakesLargestGainThenCatalogOrder()
    {
        var better = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Gcd, PlanTarget.Self), 500f);
        var worse = new GreedyCandidate(BardAction.ApexArrow, PlanAction.Of(ApexArrow, PlanActionKind.Gcd, PlanTarget.Self), 0f);
        Assert.True(new GreedyPolicy().TrySelect(BareState(), [worse, better], PlanActionKind.Gcd, default, out var chosen));
        Assert.Equal(BurstShot, chosen.Action.ActionId);

        var left = new GreedyCandidate(BardAction.CausticBite, PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.Self), 100f);
        var right = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Gcd, PlanTarget.Self), 100f);
        Assert.True(new GreedyPolicy().TrySelect(BareState(), [right, left], PlanActionKind.Gcd, default, out chosen));
        // 并列取目录序号小者：BurstShot 是第 0 号，CausticBite 是第 2 号。
        Assert.Equal(BurstShot, chosen.Action.ActionId);

        var zero = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Ogcd, PlanTarget.Self), 0f);
        Assert.False(new GreedyPolicy().TrySelect(BareState(), [zero], PlanActionKind.Ogcd, default, out _));
        Assert.True(new GreedyPolicy().TrySelect(BareState(), [zero], PlanActionKind.Gcd, default, out _));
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
        var countA = GreedyCandidates.Collect(kernel, state, PlanActionKind.Gcd, BardConstraintScope.None, a, out _);
        var countB = GreedyCandidates.Collect(kernel, state, PlanActionKind.Gcd, BardConstraintScope.None, b, out _);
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
    /// 不扣资源成本时，决策面会在灵魂之声 40 左右就打绝峰箭，而 <c>blast-ready(2692)</c> 只在施放瞬间
    /// 灵魂之声 ≥ 80 才授予，于是 700 威力的爆裂箭永远打不出来（ref-102 的参考序列有 8 发）。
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

    /// <summary>
    /// 收益读不出来（`NaN`）时，安全层点名的那一发仍然必须交得出去。
    /// DoT 施加了、到期也已知，但面板快照没锁时，<see cref="BardRewardModel"/> 的期望发动率读成"未知"，
    /// 候选收益整条变成 `NaN`。若这一发正好是安全层要续期的伶牙俐齿，在门之后把它当"不合格"剔掉
    /// 就会让改判在剔完的域里找不到人，于是静默少一次续期。
    /// 判据：点名的那一发只在"落在当前目标上 + 真的打得出去"时以 `Gain = 0` 收进域并记
    /// <see cref="BardDecisionAudit.NoteUnknownGain"/>；其余候选的 `NaN` 照旧记 <see cref="BardCandidateRejection.NonFiniteGain"/> 剔除。
    /// </summary>
    [Fact]
    public void UnknownGainCannotSwallowTheSafetyNamedRefresh()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();

        // 两条 DoT 都在、到期已知，快照留成 Unlocked（= 面板读不到）。
        var caustic = new PlanStatusSlot { StatusId = CausticBiteStatus, Stacks = 1, Stamp = PlanFactStamp.Applied };
        caustic.RefreshUntil(30_000, 1, PlanFactStamp.Applied);
        var storm = new PlanStatusSlot { StatusId = StormBiteStatus, Stacks = 1, Stamp = PlanFactStamp.Applied };
        storm.RefreshUntil(30_000, 1, PlanFactStamp.Applied);
        state.Enemies[0].Statuses[0] = caustic;
        state.Enemies[0].Statuses[1] = storm;
        Assert.False(state.Enemies[0].Statuses[0].DotSnapshot.IsLocked, "the fixture must keep the snapshot unknown");

        var ironJaws = PlanAction.Of(IronJaws, PlanActionKind.Gcd, PlanTarget.EnemyOf(EnemyIdentity));
        Assert.True(float.IsNaN(BardExpectedGain.Of(kernel, state, ironJaws)),
            "an unlocked snapshot must read as unknown, not as a finite 1.0 price");
        Assert.True(kernel.Apply(state, ironJaws, out _, out _),
            "the refresh itself is executable; only its price is unknown");

        // ① 没有改判：NaN 照旧剔除，原因落在 NonFiniteGain 上。
        var plainAudit = new BardDecisionAudit();
        var plain = new GreedyCandidate[GreedyCandidates.Capacity];
        var plainCount = GreedyCandidates.Collect(
            kernel, state, PlanActionKind.Gcd,
            new BardConstraintScope(null, null, BardConstraintProfile.Default, plainAudit),
            plain, out _);
        Assert.Equal(0, plainAudit.UnknownGain(BardAction.IronJaws));
        Assert.Equal(1, plainAudit.Rejected(BardAction.IronJaws, BardCandidateRejection.NonFiniteGain));
        Assert.Equal(-1, BardSafetyPolicy.IndexOf(plain.AsSpan(0, plainCount), BardAction.IronJaws));

        // ② 安全层点名了伶牙俐齿：它必须留在域里，而且 `IndexOf` 认领得到——这就是"交出 IronJaws"。
        var forcedAudit = new BardDecisionAudit();
        var forced = new GreedyCandidate[GreedyCandidates.Capacity];
        var forcedCount = GreedyCandidates.Collect(
            kernel, state, PlanActionKind.Gcd,
            new BardConstraintScope(null, null, BardConstraintProfile.Default, forcedAudit, BardAction.IronJaws),
            forced, out _);
        Assert.Equal(1, forcedAudit.UnknownGain(BardAction.IronJaws));
        Assert.Equal(0, forcedAudit.Rejected(BardAction.IronJaws, BardCandidateRejection.NonFiniteGain));

        var index = BardSafetyPolicy.IndexOf(forced.AsSpan(0, forcedCount), BardAction.IronJaws);
        Assert.True(index >= 0, "the safety layer must still find the refresh it named");
        Assert.Equal(BardAction.IronJaws, forced[index].Catalog);
        Assert.Equal(0f, forced[index].Gain);
        // 沉底：域里任何一条正收益候选都排在它前面，策略排序不会因为它进域而改主意。
        for (var other = 0; other < forcedCount; other++)
        {
            if (other != index && forced[other].Gain > 0f)
                Assert.True(forced[other].Gain > forced[index].Gain);
        }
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
