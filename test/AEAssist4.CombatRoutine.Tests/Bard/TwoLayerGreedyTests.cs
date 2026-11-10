using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 两层架构 L1 的对账门：Gain 的算术必须与"跳数 × 每跳威力 × 快照倍率 × 发动率"的独立闭式相等，
/// 位过滤与并列规则必须能被单独钉住。
///
/// <para>
/// 为什么这里手算闭式而不调用 L1 的第二条路径：L1 的 DoT 差值走 <c>kernel.Apply</c> 的结算，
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
    private const int PitchPerfect = 7404;
    private const int MagesBalladSong = 114;
    private const int HeartbreakShot = 36975;
    private const int RagingStrikes = 101;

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
    /// 刷新一条还在跑的 DoT：只赚到"新到期 − 旧到期"的额外跳数，并且被覆盖的剩余跳按旧快照结算。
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

    /// <summary>
    /// 方案 §6 前置事实的合成算术：宿主剩余容量与「策略上限 − 本周期已交发数」取小，下限 0。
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

    /// <summary>
    /// 阶段 0 验收：把 <see cref="WeaveCapacityFact"/> 作显式入参透传，不改变任何选择结果。
    /// 同一组候选、同一条车道，两种 Select 入口必须逐位一致——阶段 1b 才允许读这个入参。
    /// </summary>
    [Fact]
    public void Stage0WeaveFactIsPassThroughForSelection()
    {
        var fire = new GreedyCandidate(BardAction.ApexArrow, PlanAction.Of(ApexArrow, PlanActionKind.Gcd, PlanTarget.Self), 0f, true);
        var better = new GreedyCandidate(BardAction.BurstShot, PlanAction.Of(BurstShot, PlanActionKind.Gcd, PlanTarget.Self), 500f, false);
        var candidates = new[] { better, fire };

        foreach (var weave in new[] { new WeaveCapacityFact(0), new WeaveCapacityFact(1), new WeaveCapacityFact(2) })
        {
            Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Gcd, out var plain));
            Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Gcd, out var wired, in weave));
            Assert.Equal(plain.Action.ActionId, wired.Action.ActionId);
            Assert.Equal(plain.Catalog, wired.Catalog);
        }
    }

    // ── 阶段 1b：资源存续依赖偏序（方案 §4 / §5.2）──────────────────────────────
    // 重建场景：一个 GCD 周期两个织入槽，域里同时有「换歌(Fire) + 完美音调(Release) + 碎心箭(Release)」。
    // 换歌 SingSong 会清 Repertoire，Fire 先打会让第二槽的 PP 根本打不出来；依赖偏序把 PP 前置。

    private static GreedyCandidate PitchPerfectCandidate(float gain = 200f) =>
        new(BardAction.PitchPerfect, PlanAction.Of(PitchPerfect, PlanActionKind.Ogcd, PlanTarget.Self), gain, false);

    // 生产里换歌从不是 Fire：L2 歌位常灭，songExempt 让它绕过 Skip 进域，靠 BardSongValue.Delta
    // 的 Gain 胜出（见 ResourceDependency 类型注释）。默认按这个真实形状构造；另留一个 Fire 变体
    // 证明规则同样能在「歌位被点亮」时工作。
    private static GreedyCandidate SongSwitchCandidate(float gain = 1300f, bool isFire = false) =>
        new(BardAction.MagesBallad, PlanAction.Of(MagesBalladSong, PlanActionKind.Ogcd, PlanTarget.Self), gain, isFire);

    private static GreedyCandidate HeartbreakCandidate(float gain = 300f) =>
        new(BardAction.HeartbreakShot, PlanAction.Of(HeartbreakShot, PlanActionKind.Ogcd, PlanTarget.Self), gain, false);

    private static GreedyCandidate RagingFireCandidate() =>
        new(BardAction.RagingStrikes, PlanAction.Of(RagingStrikes, PlanActionKind.Ogcd, PlanTarget.Self), 0f, true);

    /// <summary>本格还有 ≥2 发时，切歌前的 PP 越过那个换歌 Fire 先打（碎心箭不被移出 Gain 比较）。</summary>
    [Fact]
    public void PitchPerfectBeatsTheSongSwitchThatWouldEraseIt()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(2);

        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(PitchPerfect, chosen.Action.ActionId);
        Assert.Equal(BardAction.PitchPerfect, chosen.Catalog);
    }

    /// <summary>本格只剩 1 发时约束不触发：先打 PP 会把换歌挤出这一格，歌可能过期，交回 Fire 先打。</summary>
    [Fact]
    public void DependencyRequiresAtLeastTwoWeaveSlots()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(1);

        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(MagesBalladSong, chosen.Action.ActionId);
    }

    /// <summary>三参数版转发 default(0)，依赖偏序永不触发——只读参考臂 / 教学臂 / 单测保持 Fire 先打。</summary>
    [Fact]
    public void ThreeParameterSelectKeepsThePlainFireFirstRule()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate() };

        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var plain));
        Assert.Equal(MagesBalladSong, plain.Action.ActionId);

        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var wired, new WeaveCapacityFact(2)));
        Assert.Equal(PitchPerfect, wired.Action.ActionId);
    }

    /// <summary>完美音调本身收益不为正时，不值得为它重排；交回常规规则（换歌 Fire 仍可先打）。</summary>
    [Fact]
    public void ANonPositivePitchPerfectDoesNotTriggerTheDependency()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate(0f) };
        var weave = new WeaveCapacityFact(2);

        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(MagesBalladSong, chosen.Action.ActionId);
    }

    /// <summary>域里另有非歌 Fire（猛者）时它才是 Fire 胜者，依赖偏序不普遍压过所有 Fire。</summary>
    [Fact]
    public void DependencyYieldsOnlyToTheSongSwitchNotToAnyFire()
    {
        var candidates = new[]
        {
            HeartbreakCandidate(), SongSwitchCandidate(), PitchPerfectCandidate(), RagingFireCandidate(),
        };
        var weave = new WeaveCapacityFact(2);

        // 猛者作为 Fire 无论 Ordinal 大小都是胜者（Fire 优先）⇒ 换歌不是销毁者 ⇒ 不前置。
        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(RagingStrikes, chosen.Action.ActionId);
    }

    /// <summary>其它非 Fire 靠更大 Gain 胜出时也不介入：换歌不是销毁者，常规最大 Gain 说了算。</summary>
    [Fact]
    public void DependencyDoesNotFireWhenAnotherCandidateWinsOnGain()
    {
        var candidates = new[] { HeartbreakCandidate(2000f), SongSwitchCandidate(1300f), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(2);

        Assert.Equal(-1, ResourceDependency.PreferredIndex(candidates, PlanActionKind.Ogcd, in weave));
        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(HeartbreakShot, chosen.Action.ActionId);
    }

    /// <summary>歌位被点亮的 Fire 形状也能工作：胜者是换歌 Fire 时，PP 越过它先打。</summary>
    [Fact]
    public void DependencyAlsoWorksWhenTheSongSwitchIsFire()
    {
        var candidates = new[] { HeartbreakCandidate(), SongSwitchCandidate(0f, true), PitchPerfectCandidate() };
        var weave = new WeaveCapacityFact(2);

        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(PitchPerfect, chosen.Action.ActionId);
    }

    /// <summary>没有换歌 Fire 时约束不成立：常规最大 Gain 规则照旧（碎心箭 300 &gt; PP 200 时碎心胜出）。</summary>
    [Fact]
    public void WithoutASongSwitchTheNormalGainRuleStillDecides()
    {
        var candidates = new[] { HeartbreakCandidate(300f), PitchPerfectCandidate(200f) };
        var weave = new WeaveCapacityFact(2);

        Assert.Equal(-1, ResourceDependency.PreferredIndex(candidates, PlanActionKind.Ogcd, in weave));
        Assert.True(GreedyExecutor.Select(candidates, PlanActionKind.Ogcd, out var chosen, in weave));
        Assert.Equal(HeartbreakShot, chosen.Action.ActionId);
    }

    /// <summary>
    /// 起手期望在候选域上的落点：目标拍之前猛者不进域，到拍之后进域（用户 2026-11-10）。
    /// 这是**唯一**能表达"第几拍"的地方——三件零威力开关 L1 定不出价，L2 的位又没有拍数概念。
    /// </summary>
    [Fact]
    public void TheOpenerGateKeepsRagingStrikesOutOfTheDomainUntilItsWindow()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = BareState();
        var buffer = new GreedyCandidate[GreedyCandidates.Capacity];
        // 猛者与战斗之声同属 Party 组（Fire 位）：位点亮时才进域，这与生产里"L2 要开爆发"同形。
        var directive = BardDirective.Empty.With(BardDirectiveGroup.Party, true);

        // 4G 起手：猛者允许窗是第 2、3 拍，所以第 1 拍不进域。
        var held = GreedyCandidates.Collect(
            kernel, state, in directive, PlanActionKind.Ogcd, buffer, out _,
            null, new BardOpenerGate(targetBurstGcd: 4, ordinal: 1));
        Assert.DoesNotContain("raging-strikes", KeysOf(buffer, held));

        // 第 2 拍进了允许窗（`[max(1, target − 2), target − 1]`），猛者回到域里。
        var open = GreedyCandidates.Collect(
            kernel, state, in directive, PlanActionKind.Ogcd, buffer, out _,
            null, new BardOpenerGate(targetBurstGcd: 4, ordinal: 2));
        Assert.Contains("raging-strikes", KeysOf(buffer, open));

        // 没有期望时与引入前逐位相同。
        var none = GreedyCandidates.Collect(
            kernel, state, in directive, PlanActionKind.Ogcd, buffer, out _);
        Assert.True(none > 0, string.Join(",", KeysOf(buffer, none)));
    }

    private static List<string> KeysOf(GreedyCandidate[] buffer, int count)
    {
        var keys = new List<string>(count);
        for (var index = 0; index < count; index++)
            keys.Add(BardActions.Of(buffer[index].Catalog).Key.Value);
        return keys;
    }

    /// <summary>
    /// 诗心层数门接在 L1 候选域上：未满层且这首歌还落得下下一拍时，完美音调不进域（方案 §5.4）。
    ///
    /// <para>
    /// 这是"低层诗心"的唯一可落点：L2 的位是二值的，没有"这一发先不打"这个位，所以撤掉这道门之后
    /// 每场 26/37/45 发都落在 1 层（实测量见 `GreedyCandidates` 里的注释）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRepertoireGateKeepsLowStackPitchPerfectOutOfTheDomain()
    {
        var kernel = new BardPlanningKernel(60_000);
        var buffer = new GreedyCandidate[GreedyCandidates.Capacity];
        var directive = BardDirective.Empty.With(BardDirectiveGroup.PitchPerfect, true);

        // 放浪神（上限 3 层）还剩 40 秒、手上只有 1 层：下一拍落得下，门把这一发拦在域外。
        var low = StateWithSongRepertoire(BardSong.WanderersMinuet, 40_000, 1);
        var held = GreedyCandidates.Collect(kernel, low, in directive, PlanActionKind.Ogcd, buffer, out _);
        Assert.DoesNotContain("pitch-perfect", KeysOf(buffer, held));

        // 同一首歌、同样剩 40 秒，但已经 3 层：满了就该交，门放行。
        var full = StateWithSongRepertoire(BardSong.WanderersMinuet, 40_000, 3);
        var open = GreedyCandidates.Collect(kernel, full, in directive, PlanActionKind.Ogcd, buffer, out _);
        Assert.Contains("pitch-perfect", KeysOf(buffer, open));
    }

    // 带歌与诗心的最小状态：`MagesBallad` 的诗心上限是 0（读事实表），所以只有军神/放浪神有意义。
    private static PlannerState StateWithSongRepertoire(BardSong song, long remainingMs, int repertoire)
    {
        var state = BareState();
        state.BurstCycleMs = 120_000;
        state.SetGauge(PlanGaugeField.ActiveSong, (int)song, state.NowMs, PlanFactStamp.Observed);
        state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, state.NowMs + remainingMs, PlanFactStamp.Observed);
        state.SetGauge(PlanGaugeField.Repertoire, repertoire, state.NowMs, PlanFactStamp.Observed);
        return state;
    }

    /// <summary>纯函数本身：GCD 车道不触发、只有换歌 Fire 触发、多目标时取 Gain 最大的那条 PP。</summary>
    [Fact]
    public void PreferredIndexIsAPureStructuralRule()
    {
        var two = new WeaveCapacityFact(2);
        var songAndPp = new[] { SongSwitchCandidate(), PitchPerfectCandidate() };

        Assert.Equal(1, ResourceDependency.PreferredIndex(songAndPp, PlanActionKind.Ogcd, in two));
        Assert.Equal(-1, ResourceDependency.PreferredIndex(songAndPp, PlanActionKind.Gcd, in two));

        var twoPp = new[] { SongSwitchCandidate(), PitchPerfectCandidate(220f), PitchPerfectCandidate(360f) };
        // 两条 PP 同 Catalog / 同 Ordinal，取 Gain 大的那一条（下标 2）。
        Assert.Equal(2, ResourceDependency.PreferredIndex(twoPp, PlanActionKind.Ogcd, in two));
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

