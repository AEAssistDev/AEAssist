using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 收益模型的门（<c>docs/contracts/planner-v1.md</c> "收益与标签"）。
///
/// <para>
/// 这一组守的是两个**读数看起来完全正常**的违规：
/// </para>
/// <list type="bullet">
/// <item><description><c>RewardOfTransition</c> 只算动作自身威力，漏掉被动累积（DoT 跳伤）。
/// 症状：挂着两条 DoT 与什么都没挂时"补一发"同价，搜索学不到"补 DoT 是投资"。</description></item>
/// <item><description><c>HorizonScore</c> / <c>EstimateTerminalValue</c> 恒返回 <c>0</c>。
/// 症状：<b>没有</b>。差值恒等式仍然成立、<c>Score</c> 仍然自洽，
/// 只是策略会被安静地训练到低估爆发窗的方向。</description></item>
/// </list>
/// <para>
/// 所以这里的判据都是**手算的绝对值**，不是"两次调用相等"：相等只能证明实现自洽，
/// 证明不了它算的是对的那个数。
/// </para>
/// </summary>
public sealed class BardRewardTests
{
    // 事实表里的两条 DoT：烈毒咬 20/跳、狂风蚀箭 25/跳（`GeneratedFacts.Statuses`）。
    private const uint CausticBiteStatus = 1200u;
    private const uint StormbiteStatus = 1201u;

    /// <summary>
    /// **区间内的 DoT 跳数是按全局 3 秒相位数出来的，不是"一跳"。**
    ///
    /// <para>
    /// 手算（<c>DotTickMs = 3000</c>，相位 0 ⇒ 跳伤落在 3000/6000/9000… 这些**绝对**时刻上）：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>(0, 3000]</c> → 1 跳，落在 3000，在支援窗外 ⇒ <c>20 × 1.0 = 20</c>；</description></item>
    /// <item><description><c>(0, 9000]</c> → 3 跳（3000/6000/9000）。3000 在窗外，
    /// 6000 与 9000 在 <c>[5 s, 25 s)</c> 内 ⇒ <c>20 + 20×1.15 + 20×1.15 = 20 + 23 + 23 = 66</c>。</description></item>
    /// </list>
    /// <para>
    /// 把跳数写成"一跳"（丢掉 <c>/DotTickMs</c>）会得到 20 与 20，两条断言都会红。
    /// 这也顺带钉住了"逐跳各按自己那一刻的窗口系数"，而不是整段取一个平均值——
    /// 平均会得到 <c>3 × 20 × (某个中间倍率)</c>，不等于 66。
    /// </para>
    /// </summary>
    [Fact]
    public void RewardIncludesDotTicksInTheInterval()
    {
        var state = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000);

        Assert.Equal(1, BardRewardModel.CountTicksOver(0, 3_000));
        Assert.Equal(3, BardRewardModel.CountTicksOver(0, 9_000));

        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);
        Assert.Equal(66f, BardRewardModel.PassiveValueOver(state, 0, 9_000), 3);

        // 区间左开右闭：连续两段必须恰好把边界那一跳算一次，不多不少。
        var firstHalf = BardRewardModel.PassiveValueOver(state, 0, 3_000);
        var secondHalf = BardRewardModel.PassiveValueOver(state, 3_000, 6_000);
        Assert.Equal(
            BardRewardModel.PassiveValueOver(state, 0, 6_000),
            firstHalf + secondHalf,
            3);

        // 空区间与反向区间是 0 跳（不是 NaN：这一段确实什么都没发生）。
        Assert.Equal(0, BardRewardModel.CountTicksOver(3_000, 3_000));
        Assert.Equal(0, BardRewardModel.CountTicksOver(6_000, 3_000));
        Assert.Equal(0f, BardRewardModel.PassiveValueOver(state, 6_000, 6_000), 3);
    }

    /// <summary>
    /// **DoT 收益读的是施加那一刻锁定的快照，不是"当下的面板"。**
    ///
    /// <para>
    /// 手算：锁定倍率 1.25、<c>(0, 3000]</c> 一跳、支援窗外 ⇒ <c>20 × 1.25 = 25</c>。
    /// 然后把提供这份倍率的那个自身 buff 到期清掉，**同一区间**的读数必须**一字不变**——
    /// 已挂上的 DoT 不会因为之后面板变了而改变每跳伤害。
    /// </para>
    /// <para>
    /// 这条针对的是"倍率读当前面板"的实现：那种实现在 buff 到期后会把 25 变成 20，
    /// 而两个数各自看起来都合理。把倍率恒读成 1.0 也会在这里红（20 ≠ 25）。
    /// </para>
    /// </summary>
    [Fact]
    public void DotRewardUsesTheLockedSnapshotNotTheCurrentPanel()
    {
        var locked = StateWithCausticBite(multiplierMilli: 1_250, expiresAtMs: 45_000);

        // 手算：20 × 1.25 = 25，落点 3000 在支援窗外所以不再乘窗系数。
        Assert.Equal(25f, BardRewardModel.PassiveValueOver(locked, 0, 3_000), 3);

        // 把"当下面板"改掉：施加时给倍率的那个自身 buff 到期。
        var expired = locked.Clone();
        expired.SelfStatuses[0].Expire();

        Assert.False(expired.SelfStatuses[0].IsUsed);
        Assert.Equal(25f, BardRewardModel.PassiveValueOver(expired, 0, 3_000), 3);

        // 快照本身没有跟着变：锁定倍率与锁定时刻都还在原处。
        Assert.True(expired.Enemies[0].Statuses[0].DotSnapshot.IsLocked);
        Assert.Equal(1_250, expired.Enemies[0].Statuses[0].DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(0, expired.Enemies[0].Statuses[0].DotSnapshot.LockedAtMs);

        // 反向确认：改的是**快照**时才该变（1.0 ⇒ 20）。否则上一条"不变"可能只是"什么都没读"。
        var relockedToZero = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000);
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(relockedToZero, 0, 3_000), 3);
    }

    /// <summary>
    /// **快照未锁定时收益是 <see cref="float.NaN"/>，不是按 1.0 算出来的数。**
    ///
    /// <para>
    /// "没锁"与"锁到 1.0"必须是两个不同的状态：前者是"我不知道它按多少结算"，
    /// 后者是"我知道它按原样结算"。按 1.0 兜底会让两者同价，于是期望伤害凭空多算或少算，
    /// 而状态、方案、读数全都看起来正常。
    /// </para>
    /// <para>
    /// 判据取两条：确实是 NaN，**且**不等于"按 1.0 算出来的那个数"（20）——
    /// 只断言 NaN 的话，一个在 NaN 与 20 之间摇摆的实现仍可能偶然通过。
    /// </para>
    /// </summary>
    [Fact]
    public void UnlockedSnapshotMakesTheRewardUnknown()
    {
        var state = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000);

        // 先确认"锁定到 1.0"确实读得出 20，这样下面的 NaN 才不是"什么都没读"。
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);

        var unlocked = state.Clone();
        unlocked.Enemies[0].Statuses[0].DotSnapshot.Unlock();
        Assert.False(unlocked.Enemies[0].Statuses[0].DotSnapshot.IsLocked);

        var value = BardRewardModel.PassiveValueOver(unlocked, 0, 3_000);
        Assert.True(float.IsNaN(value), "an unlocked DoT snapshot must make the passive reward unknown");
        Assert.NotEqual(0f, value);
        Assert.NotEqual(20f, value);

        // 整段转移收益也要一起变未知：局部返回 NaN 而上层把它当 0 加起来，等于把未知吞掉。
        var action = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(float.IsNaN(BardRewardModel.TransitionReward(unlocked, action, 0, 3_000)));

        // 到期时刻未知同样是"还剩几跳未知"，不能当成"永远跳下去"。
        var unknownExpiry = state.Clone();
        unknownExpiry.Enemies[0].Statuses[0].ExpiresAtMs = PlannerClock.UnknownMs;
        Assert.True(float.IsNaN(BardRewardModel.PassiveValueOver(unknownExpiry, 0, 3_000)));
    }

    /// <summary>
    /// **团队支援窗只乘窗口内的那部分。**
    ///
    /// <para>
    /// 基线模板：120 秒循环、玩家伤害 ×1.15 落在 <c>[5 s, 25 s)</c>（见 <see cref="PlanPartyProfile"/>）。
    /// 手算三种情形（一跳 20 × 锁定倍率 1.0）：
    /// </para>
    /// <list type="bullet">
    /// <item><description>完全在窗外 <c>(0, 3000]</c>：落点 3000 ⇒ <c>20 × 1.0 = 20</c>；</description></item>
    /// <item><description>完全在窗内 <c>(4000, 6000]</c>：落点 6000 ⇒ <c>20 × 1.15 = 23</c>；</description></item>
    /// <item><description>跨边界 <c>(2000, 8000]</c>：3000 在窗外、6000 在窗内 ⇒ <c>20 + 23 = 43</c>。</description></item>
    /// </list>
    /// <para>
    /// 第三种是这条测试的重点：整段取一个倍率（无论取哪一边）都得不到 43，
    /// 只有逐跳按各自那一刻结算才得到。窗口是**右开**的，所以 25000 那一跳不算窗内，这里也钉住。
    /// </para>
    /// </summary>
    [Fact]
    public void PartySupportWindowMultipliesOnlyInside()
    {
        var state = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000);

        // 先钉住模板本身的口径，免得下面三个数是照着错的窗口算的。
        var profile = BardRewardModel.PartyProfile;
        Assert.False(profile.IsInSupportWindow(3_000));
        Assert.True(profile.IsInSupportWindow(6_000));
        Assert.False(profile.IsInSupportWindow(25_000)); // 右开
        Assert.True(profile.IsInSupportWindow(24_999));

        // ① 完全在窗外。
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);
        // ② 完全在窗内。
        Assert.Equal(23f, BardRewardModel.PassiveValueOver(state, 4_000, 6_000), 3);
        // ③ 跨边界：20 + 23，不是 2 × 20 也不是 2 × 23。
        Assert.Equal(43f, BardRewardModel.PassiveValueOver(state, 2_000, 8_000), 3);
        Assert.NotEqual(40f, BardRewardModel.PassiveValueOver(state, 2_000, 8_000), 3);
        Assert.NotEqual(46f, BardRewardModel.PassiveValueOver(state, 2_000, 8_000), 3);

        // 窗口右开：落到 25000 的那一跳按窗外算（24 秒起算、跨过 25 秒边界）。
        // (24000, 27000] 只有 27000 一跳且在窗外 ⇒ 20。
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 24_000, 27_000), 3);
    }

    /// <summary>
    /// **每个目标各自一份快照，跳伤相位是全局的、刷新不重置。**
    ///
    /// <para>
    /// 三件事必须同时成立，缺一件都会让读数看起来正常而错：
    /// </para>
    /// <list type="number">
    /// <item><description><b>逐目标独立。</b>两个目标各挂一条 DoT、锁定倍率不同（1.25 与 1.0）时，
    /// 区间收益必须逐目标相加（25 + 20 = 45），而不是"取第一个目标的倍率乘跳数"（40 或 50）。
    /// 刷其中一个的快照不许动另一个。</description></item>
    /// <item><description><b>未知不补 1.0。</b>把第二个目标的快照解锁，整段收益必须变 <see cref="float.NaN"/>——
    /// 按 1.0 兜底会得到 45，与"两个都可知"逐位相同，而这正是被禁的乐观默认值。</description></item>
    /// <item><description><b>相位全局。</b>跳伤落在绝对时刻 <c>k × 3000</c> 上，与 DoT 何时挂上无关：
    /// 在 500 毫秒挂上的 DoT 仍然在 3000 跳第一跳（<c>(0,3000]</c> 读 20），
    /// 在 1000 毫秒刷新之后 <c>(0,9000]</c> 仍是 3 跳（3000/6000/9000 ⇒ 66），
    /// 不是"从刷新起算 3 秒"（那样会变成 2 跳、40 出头）。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void PerTargetSnapshotsAreIndependentAndTheTickPhaseIsGlobal()
    {
        // ① 两个目标，倍率 1.25 与 1.0。
        var state = StateWithCausticBite(multiplierMilli: 1_250, expiresAtMs: 45_000);
        state.Enemies[1] = state.Enemies[0];
        state.Enemies[1].Identity = PlanTargetId.For(401u, 1);
        state.Enemies[1].Statuses[0].RefreshDotUntil(
            45_000, 1, PlanFactStamp.Applied, 0, 1_000, 0, 1_600, 0, 1_250);
        state.EnemyCount = 2;

        // 25 + 20 = 45。取第一个目标的倍率会得到 50，取第二个会得到 40。
        Assert.Equal(45f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);
        Assert.NotEqual(50f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);
        Assert.NotEqual(40f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);

        // 只刷第二个目标（1.0 → 1.4）：25 + 28 = 53，第一个仍是 1.25。
        var refreshed = state.Clone();
        refreshed.Enemies[1].Statuses[0].RefreshDotUntil(
            45_000, 1, PlanFactStamp.Applied, 0, 1_400, 0, 1_600, 0, 1_250);
        Assert.Equal(53f, BardRewardModel.PassiveValueOver(refreshed, 0, 3_000), 3);
        Assert.Equal(1_250, refreshed.Enemies[0].Statuses[0].DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(1_400, refreshed.Enemies[1].Statuses[0].DotSnapshot.DamageMultiplierMilli);

        // ② 解锁第二个目标的快照 ⇒ 未知。按 1.0 补会得到 45（与"都可知"同值），必须不是它。
        var unknown = state.Clone();
        unknown.Enemies[1].Statuses[0].DotSnapshot.Unlock();
        var value = BardRewardModel.PassiveValueOver(unknown, 0, 3_000);
        Assert.True(float.IsNaN(value), "an unknown snapshot on the second target must make the interval unknown");
        Assert.NotEqual(45f, value);
        Assert.NotEqual(0f, value);

        // 第一个目标单独仍然算得出：未知只在它自己那段区间里传播，不是整个模型失效。
        var single = state.Clone();
        single.EnemyCount = 1;
        Assert.Equal(25f, BardRewardModel.PassiveValueOver(single, 0, 3_000), 3);

        // ③ 相位全局：在 500 毫秒挂上，第一跳仍落在 3000（不是从 500 起算的 3500）。
        var late = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000, lockedAtMs: 500);
        Assert.Equal(500, late.Enemies[0].Statuses[0].DotSnapshot.LockedAtMs);
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(late, 0, 3_000), 3);
        Assert.Equal(0, BardRewardModel.CountTicksOver(0, 3_499) - 1);

        // 在 1000 毫秒刷新（阶段不重置）：(0, 9000] 仍是 3 跳 ⇒ 20 + 23 + 23 = 66。
        var relocked = late.Clone();
        relocked.Enemies[0].Statuses[0].RefreshDotUntil(
            45_000, 1, PlanFactStamp.Applied, 1_000, 1_000, 0, 1_600, 0, 1_250);
        Assert.Equal(66f, BardRewardModel.PassiveValueOver(relocked, 0, 9_000), 3);
        // 从刷新起算的相位 (4000, 7000] 只有 2 跳 ⇒ 46，不是 66。
        Assert.NotEqual(46f, BardRewardModel.PassiveValueOver(relocked, 0, 9_000), 3);

        // ④ **锁定了但倍率读不到**是第三种状态，与"未锁定"不同、与"锁到 1.0"更不同。
        //
        // 这种状态在真机上很常见：施加看得到（所以快照锁定、锁定时刻是真的），
        // 而面板那一刻读不到（所以倍率是 Unknown）。它必须读成未知——
        // 按 1.0 兜底会得到 20，与"确认它按原样结算"逐位相同。
        var unreadablePanel = StateWithCausticBite(
            multiplierMilli: PlanDotSnapshot.UnknownMilli, expiresAtMs: 45_000);
        var unreadableSlot = unreadablePanel.Enemies[0].Statuses[0];
        Assert.True(unreadableSlot.DotSnapshot.IsLocked);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, unreadableSlot.DotSnapshot.DamageMultiplierMilli);
        Assert.False(BardRewardModel.TryResolveTickWindow(unreadableSlot, 0, 3_000, out _, out _, out _));
        var unreadable = BardRewardModel.PassiveValueOver(unreadablePanel, 0, 3_000);
        Assert.True(float.IsNaN(unreadable), "a locked snapshot with an unreadable multiplier must stay unknown");
        Assert.NotEqual(20f, unreadable);
        Assert.NotEqual(25f, unreadable);
    }

    /// <summary>
    /// **算不出视界分时是 <see cref="float.NaN"/>，不是 <c>0</c>；算得出时确实是 0。**
    ///
    /// <para>
    /// 这一条是整轮的核心。<c>0</c> 的意思是"确实没有未来了"：它只在区间已经走完时成立
    /// （剩余区间是空的，收益恰好是 0）。其余情形下"剩余部分值多少"取决于**还没做的决策**，
    /// 而函数拿到的是一个状态、不是一棵搜索树。
    /// </para>
    /// <para>
    /// 用 0 顶替的后果是安静地把策略训练到低估爆发窗的方向，而
    /// <c>Score = CumulativeReward + 0 + 0</c> 仍然自洽、差值恒等式仍然成立——
    /// 所以它没有任何可见症状，只能靠这一条把"未知"与"确实是 0"分开。
    /// </para>
    /// </summary>
    [Fact]
    public void HorizonScoreIsUnknownWhenItCannotBeComputed()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = kernel.CreateStart();

        // **区间没走完 ⇒ 读到的是"已经挂上的被动收益"，不是一个占位的常量。**
        //
        // 这条测试原来断言 `IsNaN`。P3 第六次评审指出那个立场与契约矛盾：
        // 契约说 `HorizonScore` 是"搜索区间**剩余部分**的收益（区间没走完时非零）"。
        // 而一律 `NaN` 的直接后果是 **战斗在视界之前结束时教师交不出任何方案**
        // （实测 `combatEnd=5000, h=12000` → `BudgetExhausted`，`unscored=330485`）。
        //
        // 现在的实现只补**被动那部分**：`PassiveValueOver`（已挂 DoT 在剩余区间跳多少），
        // 它不取决于还没做的决策。而"未来动作能赚多少"仍然不填——那个立场没变。
        //
        // 所以判据从"必须是 NaN"改成"必须**等于被动收益**"：
        // 一个挂上 DoT 的状态在剩余区间里必须读出正值，而裸状态的剩余被动收益确实是 0。
        var bareScore = kernel.HorizonScore(state, 30_000);
        Assert.Equal(0f, bareScore, 3);

        // 挂一条 DoT 之后，剩余区间的被动收益必须为正——这才证明它不是一个常量。
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 裸起点没有敌人，域里就没有带目标的动作 —— 得先放一个。
        var dotState = state.Clone();
        BardPlanningKernel.AddTarget(ref dotState, PlanTargetId.For(7UL, 1));
        var count = kernel.CandidateActions(dotState, buffer, out _);
        var dotApplied = false;
        for (var index = 0; index < count; index++)
        {
            if (buffer[index].Target.Enemy.IsNone)
                continue;

            kernel.Apply(dotState, buffer[index], out var afterDot, out _);
            dotState = afterDot;
            dotApplied = true;
            break;
        }

        Assert.True(dotApplied, "the fixture needs a hostile action to seed a passive effect");
        var passive = kernel.HorizonScore(dotState, 30_000);
        Assert.False(float.IsNaN(passive), "the unfinished horizon must not read as unknown");
        Assert.True(passive > 0f, $"a seeded passive effect must value the remaining interval, got {passive}");

        // 区间走完 ⇒ 剩余是空区间，收益恰好是 0。这是读数，不是占位。
        var atHorizon = state.Clone();
        atHorizon.NowMs = 30_000;
        Assert.Equal(0f, kernel.HorizonScore(atHorizon, 30_000), 3);

        var pastHorizon = state.Clone();
        pastHorizon.NowMs = 31_000;
        Assert.Equal(0f, kernel.HorizonScore(pastHorizon, 30_000), 3);

        // 截断补偿：只有"确实没有未来"的三种情形是 0，其余是 NaN。
        Assert.True(float.IsNaN(kernel.EstimateTerminalValue(state, 30_000)));
        Assert.NotEqual(0f, kernel.EstimateTerminalValue(state, 30_000));

        var ended = state.Clone();
        ended.IsCombatEnded = true;
        Assert.Equal(0f, kernel.EstimateTerminalValue(ended, 30_000), 3);

        var pastEnd = state.Clone();
        pastEnd.NowMs = pastEnd.CombatEndMs;
        Assert.Equal(0f, kernel.EstimateTerminalValue(pastEnd, 30_000), 3);

        var dead = state.Clone();
        dead.IsDead = true;
        Assert.Equal(0f, kernel.EstimateTerminalValue(dead, 30_000), 3);

        // 训练标签仍然未知：它与截断补偿是同一个函数作用在不同的参上，可算性不会更宽。
        // 为了"看起来完整"填 0 正是这一轮要消灭的错。
        Assert.True(float.IsNaN(kernel.EstimateReturnToGo(state, 30_000)));
    }

    // 造一个带一条已锁定 DoT 的状态。
    //
    // 敌人身上挂 1200（烈毒咬，20/跳），快照在 0 毫秒锁定、倍率按千分比给；
    // 自己身上挂一个"提供倍率的 buff"（测试 2 会把它到期清掉，验证快照不跟着变）。
    private static PlannerState StateWithCausticBite(int multiplierMilli, long expiresAtMs, long lockedAtMs = 0)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;

        // 施加时提供增伤倍率的自身 buff（具体是哪个状态无关，测试只用到"它会到期"这件事）。
        var buff = new PlanStatusSlot
        {
            StatusId = 125u,
            Stacks = 1,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        buff.RefreshUntil(20_000, 1, PlanFactStamp.Applied);
        state.SelfStatuses[0] = buff;
        state.SelfStatusCount = 1;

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
            lockedAtMs: lockedAtMs,
            damageMultiplierMilli: multiplierMilli,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);

        state.Enemies[0].Statuses[0] = dot;
        state.EnemyCount = 1;
        return state;
    }
}
