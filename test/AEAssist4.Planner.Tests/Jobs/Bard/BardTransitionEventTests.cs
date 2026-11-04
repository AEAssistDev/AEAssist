using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 转移结果契约的门（<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.2，
/// 交付判据"时间推进与动作都计 reward"）。
///
/// <para>
/// 这一组守的是三个**读数看起来完全正常**的违规：
/// </para>
/// <list type="bullet">
/// <item><description>推进只推进、不计被动收益。症状：挂着 DoT 干等 3 秒与站着不动同价，
/// 搜索于是永远觉得"等一等不要钱"。</description></item>
/// <item><description>事件与收益各写一份边界算术。症状：数得出 3 跳、收益却按 2 跳算，
/// 两者都在合理范围内，任何"两次调用相等"的断言都看不出来。</description></item>
/// <item><description>同刻两条数值相同的事件被去重成一条。症状：双目标同威力的 DoT 跳伤少算一半，
/// 而按内容去重的实现看起来还很"干净"。</description></item>
/// </list>
/// <para>
/// 所以判据是**手算的绝对值**与**条数**，不是"跑通不抛"。
/// </para>
/// </summary>
public sealed class BardTransitionEventTests
{
    private const uint CausticBiteStatus = 1200u; // 20/跳，3 秒一跳
    private const int HeavyShot = 97;
    private const int UnknownActionId = 999_999;

    /// <summary>
    /// **推进也计被动收益，且收益与事件是同一段结算的两种读法。**
    ///
    /// <para>
    /// 手算（相位 0 ⇒ 跳伤落在 3000/6000/9000 这些绝对时刻，快照增伤 1.0、期望发动率 1.0
    /// ⇒ 每跳 20）：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>[0, 3000)</c> 一跳，落在 3000 ⇒ 收益 <c>20</c>，事件 1 条、
    /// 金额合计 <c>20</c>。**两者必须相等**。</description></item>
    /// <item><description><c>[0, 9000)</c> 三跳 ⇒ 收益 <c>3 × 20 = 60</c>，事件金额合计同样是
    /// <c>60</c>——支援窗系数只在施加那一刻进快照，不在每跳上再乘一遍
    /// （见 <c>BardRewardTests.PartySupportWindowDoesNotMultiplyAgainPerTick</c>），
    /// 所以这里两条读数**应当相等**。</description></item>
    /// </list>
    /// <para>
    /// 2026-11-04 之前这个差是 6（66 vs 60），来源是"快照锁一份窗系数、每跳又乘一份"。
    /// 那个双乘在支援窗里挂的 DoT 上会把 1.15 算成 1.32，与真机不符，已按世界侧口径改掉。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceRewardsThePassiveValueAndEmitsTheTicksBehindIt()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        var log = new PlanEventLog();
        var shortHop = kernel.AdvanceTo(state, 3_000, PlanRandomOutcome.None, log);

        Assert.True(shortHop.IsValid, shortHop.Reason);
        Assert.Equal(20f, shortHop.Reward, 3);
        Assert.Equal(1, log.CountOf(PlanEventEffect.DotTick));
        Assert.Equal(20f, log.SumOf(PlanEventEffect.DotTick), 3);
        Assert.False(log.Overflowed);

        log.Clear();
        var longHop = kernel.AdvanceTo(state, 9_000, PlanRandomOutcome.None, log);

        Assert.True(longHop.IsValid, longHop.Reason);
        Assert.Equal(60f, longHop.Reward, 3);
        Assert.Equal(3, log.CountOf(PlanEventEffect.DotTick));

        // 收益与事件同源：三跳各 20，合计 60，差额 0。
        Assert.Equal(60f, log.SumOf(PlanEventEffect.DotTick), 3);
        Assert.Equal(0f, longHop.Reward - log.SumOf(PlanEventEffect.DotTick), 3);
    }

    /// <summary>
    /// **等待动作与推进走同一套结算**：都要计被动收益，且事件一致。
    ///
    /// <para>
    /// 这是 §4.2 那句"<c>ApplyAction</c> 与 <c>AdvanceTo</c> 必须用同一套结算规则"的可执行版本：
    /// 同一个状态、同一段区间，两条入口的收益与事件条数必须逐字相同。
    /// 只查"两者都不抛"证明不了这一点——等待曾经完全不发事件。
    /// </para>
    /// </summary>
    [Fact]
    public void WaitingSettlesExactlyLikeAdvancing()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        var advanceLog = new PlanEventLog();
        var advance = kernel.AdvanceTo(state, 9_000, PlanRandomOutcome.None, advanceLog);

        var waitLog = new PlanEventLog();
        var wait = kernel.ApplyAction(state, PlanAction.Wait(9_000), PlanRandomOutcome.None, waitLog);

        Assert.True(advance.IsValid, advance.Reason);
        Assert.True(wait.IsValid, wait.Reason);
        Assert.Equal(advance.Reward, wait.Reward, 3);
        Assert.Equal(advance.EffectiveAtMs, wait.EffectiveAtMs);
        Assert.Equal(advanceLog.CountOf(PlanEventEffect.DotTick), waitLog.CountOf(PlanEventEffect.DotTick));
        Assert.Equal(advanceLog.SumOf(PlanEventEffect.DotTick), waitLog.SumOf(PlanEventEffect.DotTick), 3);
    }

    /// <summary>
    /// **动作与它内部那段推进都算进同一个 reward。**
    ///
    /// <para>
    /// 手算（烈毒咬基础威力 150、瞬发 ⇒ 生效时刻就是提交时刻、支援窗外 ⇒ 增伤 1.0；
    /// 期望发动率按裸装 5% 暴击 ×1.4 结算 ⇒ ×1.02）：
    /// 动作收益 <c>150 × 1.02 = 153</c>；区间 <c>[0, 0)</c> 没有跳伤 ⇒ 合计 <c>153</c>。
    /// 若有人把动作收益与推进收益相加两次，会得到 306；若漏掉动作，会得到 0。
    /// 两个错都"看起来正常"。
    /// </para>
    /// <para>
    /// 2026-11-04 之前这里钉的是 <c>150</c>：那时直伤用**相对**发动率系数，裸装 1.02 被约掉。
    /// 用户要求"按实际生效价值算"之后改成与 DoT 同一个绝对口径，于是裸装那一发也要乘 1.02。
    /// </para>
    /// </summary>
    [Fact]
    public void AnActionTransitionCarriesTheActionValue()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        var log = new PlanEventLog();
        var applied = kernel.ApplyAction(
            state,
            PlanAction.Of(7406, PlanActionKind.Gcd, PlanTarget.EnemyOf(state.Enemies[0].Identity)),
            PlanRandomOutcome.None,
            log);

        Assert.True(applied.IsValid, applied.Reason);
        Assert.Equal(153f, applied.Reward, 3);
        Assert.Equal(state.NowMs, applied.EffectiveAtMs);
        Assert.Equal(0, log.CountOf(PlanEventEffect.DotTick));
    }

    /// <summary>
    /// **事件身份是世代号加序号，不是内容。**
    ///
    /// <para>
    /// 两个敌人在同一刻各自被跳一跳、威力与倍率完全相同：这是合法的两条事件，
    /// 按内容去重会把它们压成一条，于是"双目标 DoT 的收益"少算一半而没人看得见。
    /// 判据因此只能是 <see cref="PlanStateEvent.SameIdentityAs"/>，它比的是
    /// 世代号与序号。
    /// </para>
    /// </summary>
    [Fact]
    public void EqualAmountsOnTwoTargetsStayTwoEvents()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        // 第二个目标：同样的 DoT、同样的快照，于是金额逐字相同。
        state.Enemies[1] = state.Enemies[0];
        state.Enemies[1].Identity = PlanTargetId.For(401u, 1);
        state.EnemyCount = 2;

        var log = new PlanEventLog();
        var advanced = kernel.AdvanceTo(state, 3_000, PlanRandomOutcome.None, log);

        Assert.True(advanced.IsValid, advanced.Reason);
        Assert.Equal(2, log.CountOf(PlanEventEffect.DotTick));
        Assert.Equal(20f, log[0].Amount, 3);
        Assert.Equal(20f, log[1].Amount, 3);
        Assert.False(log[0].SameIdentityAs(log[1]));
        Assert.NotEqual(log[0].Target, log[1].Target);

        // 两条事件必须按总序落位，而不是按"谁先被走到"。
        Assert.True(PlanEventOrder.Compare(log[0].Key, log[1].Key) <= 0);
        Assert.Equal(1, log[0].Sequence);
        Assert.Equal(2, log[1].Sequence);
        Assert.Equal(1, log[0].Epoch);
    }

    /// <summary>
    /// **不收集事件不改变任何结算结果。**
    ///
    /// <para>
    /// 事件是旁路。若发事件会改变状态或收益（例如序号推进影响排序、或事件路径少算一跳），
    /// 那么"开诊断"就成了一次行为变更——而诊断最需要的不变量正是"它只看，不改"。
    /// </para>
    /// </summary>
    [Fact]
    public void NoSinkMeansIdenticalStateAndReward()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        var quiet = kernel.AdvanceTo(state, 9_000, PlanRandomOutcome.None, events: null);
        var loud = kernel.AdvanceTo(state, 9_000, PlanRandomOutcome.None, new PlanEventLog());

        Assert.True(quiet.IsValid, quiet.Reason);
        Assert.True(loud.IsValid, loud.Reason);
        Assert.Equal(loud.Reward, quiet.Reward, 3);
        Assert.True(loud.NextState.ValueEquals(quiet.NextState));
    }

    /// <summary>
    /// **溢出可判定，而不是静默丢掉后半段。**
    ///
    /// <para>
    /// 容量 1 收 3 跳：收下的必须是第一条（总序最靠前那条），
    /// <see cref="PlanEventLog.Overflowed"/> 必须为真。只返回 <c>Count == 1</c> 的实现
    /// 会让调用方以为"这段时间只有一条事件"，而它其实是"我看到的不全"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnOverflowingSinkSaysSo()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        var log = new PlanEventLog(capacity: 1);
        var advanced = kernel.AdvanceTo(state, 9_000, PlanRandomOutcome.None, log);

        Assert.True(advanced.IsValid, advanced.Reason);
        Assert.Equal(1, log.Count);
        Assert.True(log.Overflowed);
        Assert.Equal(1, log[0].Sequence);
        Assert.Equal(3_000L, log[0].Key.DueAtMs);
    }

    /// <summary>
    /// **推进不得跳过中间的事件**：落到 GCD 就绪那一刻时，
    /// 那一刻恢复的那一层也要作为事件出现。
    ///
    /// <para>
    /// 这是"推进逐段走"的可执行判据。一次性把时间拨到终点只算末态，
    /// 中间恢复的复唱、到期的状态、判定的诗心全都不留痕——收益看起来还对，
    /// 但"这一刻发生了什么"彻底丢失，重放器与教师标签都无从对账。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvancingSettlesTheIntermediateEventsItPasses()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();

        var acted = kernel.ApplyAction(
            start,
            PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self),
            PlanRandomOutcome.None,
            events: null);
        Assert.True(acted.IsValid, acted.Reason);

        var untilReady = acted.NextState.NowMs + acted.NextState.GcdRemainingMs;
        Assert.True(untilReady > acted.NextState.NowMs);

        var log = new PlanEventLog();
        var advanced = kernel.AdvanceTo(acted.NextState, untilReady, PlanRandomOutcome.None, log);

        Assert.True(advanced.IsValid, advanced.Reason);
        Assert.True(log.CountOf(PlanEventEffect.ChargeRestored) >= 1);
        Assert.True(advanced.NextState.IsGcdReady, "advancing to the GCD-ready instant must leave the GCD ready");
    }

    /// <summary>
    /// **不成立的转移带原因、<c>NaN</c> 收益、原样状态**——不是异常，也不是 0 收益。
    ///
    /// <para>
    /// <c>0</c> 是"这段确实没有收益"，<c>NaN</c> 是"这段不成立"。
    /// 把后者写成前者，搜索会把非法分支当成合法的零收益分支继续展开。
    /// 状态原样返回则是为了让调用方"跳过这一支"而不必先备份。
    /// </para>
    /// </summary>
    [Fact]
    public void InvalidTransitionsCarryTheReasonAndNoValue()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = StateWithCausticBite(expiresAtMs: 45_000);

        var backwards = kernel.AdvanceTo(state, state.NowMs, PlanRandomOutcome.None, events: null);
        Assert.False(backwards.IsValid);
        Assert.Equal("advance must move strictly forward", backwards.Reason);
        Assert.True(float.IsNaN(backwards.Reward));
        Assert.Equal(PlannerClock.UnknownMs, backwards.EffectiveAtMs);
        Assert.True(backwards.NextState.ValueEquals(state));

        var unknown = kernel.AdvanceTo(state, PlannerClock.UnknownMs, PlanRandomOutcome.None, events: null);
        Assert.False(unknown.IsValid);
        Assert.Equal("advance target time is unknown", unknown.Reason);

        var unknownAction = kernel.ApplyAction(
            state,
            PlanAction.Of(UnknownActionId, PlanActionKind.Gcd, PlanTarget.Self),
            PlanRandomOutcome.None,
            events: null);
        Assert.False(unknownAction.IsValid);
        Assert.Equal("action produced no effect", unknownAction.Reason);
        Assert.True(float.IsNaN(unknownAction.Reward));
        Assert.True(unknownAction.NextState.ValueEquals(state));
    }

    /// <summary>
    /// 与 <c>BardRewardTests</c> 同口径的状态：一个敌人身上挂着烈毒咬，
    /// 快照倍率 1.0（千分之一千），到期时刻由调用方给。
    /// </summary>
    private static PlannerState StateWithCausticBite(long expiresAtMs)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;

        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400u, 1),
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            Stamp = PlanFactStamp.Observed
        };

        var dot = new PlanStatusSlot
        {
            StatusId = CausticBiteStatus,
            Stacks = 1,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        dot.RefreshDotUntil(
            expirationAtMs: expiresAtMs,
            stacks: 1,
            stamp: PlanFactStamp.Applied,
            lockedAtMs: 0,
            damageMultiplierMilli: 1_000,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);

        state.Enemies[0].Statuses[0] = dot;
        state.EnemyCount = 1;
        return state;
    }
}
