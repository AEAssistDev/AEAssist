using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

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

    // 裸装期望发动率系数：暴击 5% × 倍率 1.4 ⇒ 1.02，直击 0% ⇒ 1。直伤与 DoT 走同一个绝对口径。
    private const float BaseExpected = 1.02f;

    /// <summary>
    /// **区间内的 DoT 跳数是按全局 3 秒相位数出来的，不是"一跳"。**
    ///
    /// <para>
    /// 手算（<c>DotTickMs = 3000</c>，相位 0 ⇒ 跳伤落在 3000/6000/9000… 这些**绝对**时刻上；
    /// 快照在 0 毫秒锁定到增伤 ×1.0、期望发动率 ×1.0 ⇒ 每跳 20）：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>(0, 3000]</c> → 1 跳，落在 3000 ⇒ <c>20</c>；</description></item>
    /// <item><description><c>(0, 9000]</c> → 3 跳（3000/6000/9000）⇒ <c>3 × 20 = 60</c>。</description></item>
    /// </list>
    /// <para>
    /// 把跳数写成"一跳"（丢掉 <c>/DotTickMs</c>）会得到 20 与 20，两条断言都会红。
    /// </para>
    /// <para>
    /// <b>2026-11-04 起每跳不再乘团队支援窗系数</b>：窗口与世界侧 <c>DamageMultiplierFor</c> 同口径，
    /// 只在施加那一刻进快照（见 <see cref="PartySupportIsLockedIntoTheSnapshot"/>）。所以这里三个落点
    /// （3000 在窗外、6000 与 9000 在 <c>[5 s, 25 s)</c> 内）**同价**，合计 60 而不是旧实现的 66——
    /// 那 6 点差额来自"每跳再乘一遍窗相位"，与"爆发窗里挂的 DoT 被算成 1.15×1.15"是同一个错。
    /// </para>
    /// </summary>
    [Fact]
    public void RewardIncludesDotTicksInTheInterval()
    {
        var state = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000);

        Assert.Equal(1, BardRewardModel.CountTicksOver(0, 3_000));
        Assert.Equal(3, BardRewardModel.CountTicksOver(0, 9_000));

        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);
        Assert.Equal(60f, BardRewardModel.PassiveValueOver(state, 0, 9_000), 3);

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
        var action = PlanAction.Of(16_495, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(float.IsNaN(BardRewardModel.TransitionReward(unlocked, action, 0, 3_000)));

        // 到期时刻未知同样是"还剩几跳未知"，不能当成"永远跳下去"。
        var unknownExpiry = state.Clone();
        unknownExpiry.Enemies[0].Statuses[0].ExpiresAtMs = PlannerClock.UnknownMs;
        Assert.True(float.IsNaN(BardRewardModel.PassiveValueOver(unknownExpiry, 0, 3_000)));
    }

    /// <summary>
    /// **团队支援窗只进快照，不在每跳上再乘一遍。**
    ///
    /// <para>
    /// 这是 2026-11-04 用户定下「按实际生效价值 × 当前获得的所有 buff 的总增益算」之后
    /// 对齐世界侧的结果：<c>SimulatedCombatWorld.Damage.cs</c> 的 <c>DamageMultiplierFor</c> 是玩家伤害
    /// （直伤 <b>与 DoT 快照</b>）唯一的增伤入口，支援窗的 ×1.15 在那里乘一次、
    /// <c>RuntimeFor</c> 施加那一刻把它锁进 <c>StatusRuntime.SnapshotMultiplier</c>，
    /// 之后每跳读的是这个快照值——<b>不会再按跳的落点去查窗相位</b>。
    /// </para>
    /// <para>
    /// 旧实现两头都乘：<c>PlanStatusBonus.At</c> 锁了窗系数、<c>DotSlotValueOver</c> 又按
    /// <c>PlayerDamageFactorAt(TickAtMs(tick))</c> 乘一次。支援窗里挂的 DoT 因此被算成
    /// <c>1.15 × 1.15 = 1.32</c>，而真值只有 1.15。
    /// </para>
    /// <para>
    /// 手算（一跳 20、快照倍率锁在 1.0）：三个区间**同价**，都等于 <c>跳数 × 20</c>。
    /// 特别钉住 <c>(4000, 6000]</c>：它的落点在窗内，旧实现会得到 23。
    /// </para>
    /// </summary>
    [Fact]
    public void PartySupportWindowDoesNotMultiplyAgainPerTick()
    {
        var state = StateWithCausticBite(multiplierMilli: 1_000, expiresAtMs: 45_000);

        // 先钉住模板本身的口径，免得下面的推论是照着错的窗口算的。
        var profile = BardRewardModel.PartyProfile;
        Assert.False(profile.IsInSupportWindow(3_000));
        Assert.True(profile.IsInSupportWindow(6_000));
        Assert.False(profile.IsInSupportWindow(25_000)); // 右开
        Assert.True(profile.IsInSupportWindow(24_999));

        // ① 完全在窗外。
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 0, 3_000), 3);
        // ② 完全在窗内：快照没含窗系数 ⇒ 仍是 20，不是 23。
        Assert.Equal(20f, BardRewardModel.PassiveValueOver(state, 4_000, 6_000), 3);
        Assert.NotEqual(23f, BardRewardModel.PassiveValueOver(state, 4_000, 6_000), 3);
        // ③ 跨边界：两跳都是 20。
        Assert.Equal(40f, BardRewardModel.PassiveValueOver(state, 2_000, 8_000), 3);
        Assert.NotEqual(43f, BardRewardModel.PassiveValueOver(state, 2_000, 8_000), 3);

        // ④ 窗系数确实存在于**另一处**：施加时锁进快照的那一份。
        //    把它写进快照（1150 千分比）就得到 23/跳——证明这条测试不是"把窗系数删了"，
        //    而是"它只在快照里出现一次"。
        var lockedInsideWindow = StateWithCausticBite(multiplierMilli: 1_150, expiresAtMs: 45_000);
        Assert.Equal(23f, BardRewardModel.PassiveValueOver(lockedInsideWindow, 4_000, 6_000), 3);
    }

    /// <summary>
    /// **支援窗在施加那一刻进快照**：同一发 DoT，窗内挂与窗外挂，每跳差 15%。
    ///
    /// <para>
    /// 判的是 <see cref="BardMechanics.PlanStatusBonus.At"/> 的绝对值——它是内核里唯一
    /// "把状态折算成快照面板数"的地方。世界侧同口径：<c>RuntimeFor</c> 调
    /// <c>DamageMultiplierFor</c>，那份含 <c>PartySupportMultiplier</c>。
    /// </para>
    /// <para>
    /// 两个判据必须同时成立：窗内是 1150（含 1.15），窗外是 1000（不含）。
    /// 只断言窗内会把"永远乘 1.15"放过去；只断言窗外会把"从来不乘"放过去。
    /// </para>
    /// </summary>
    [Fact]
    public void PartySupportIsLockedIntoTheSnapshot()
    {
        var state = StateWithGauge(PlanGaugeField.SoulVoice, 0);

        var outside = BardMechanics.PlanStatusBonus.At(in state, 3_000);
        Assert.Equal(1_000, outside.DamageMultiplierMilli);

        var inside = BardMechanics.PlanStatusBonus.At(in state, 6_000);
        Assert.Equal(1_150, inside.DamageMultiplierMilli);

        // 边界：窗是右开的 [5 s, 25 s)。
        Assert.Equal(1_000, BardMechanics.PlanStatusBonus.At(in state, 25_000).DamageMultiplierMilli);
        Assert.Equal(1_150, BardMechanics.PlanStatusBonus.At(in state, 24_999).DamageMultiplierMilli);

        // 发动率也必须是绝对口径（裸装 5% 暴击 / 0% 直击 / 1.4 / 1.25），不是 Unknown。
        Assert.Equal(50, outside.CriticalHitRateMilli);
        Assert.Equal(0, outside.DirectHitRateMilli);
        Assert.Equal(1_400, outside.CriticalHitMultiplierMilli);
        Assert.Equal(1_250, outside.DirectHitMultiplierMilli);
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

        // 在 1000 毫秒刷新（阶段不重置）：(0, 9000] 仍是 3 跳 ⇒ 60（快照每跳 20）。
        var relocked = late.Clone();
        relocked.Enemies[0].Statuses[0].RefreshDotUntil(
            45_000, 1, PlanFactStamp.Applied, 1_000, 1_000, 0, 1_600, 0, 1_250);
        Assert.Equal(60f, BardRewardModel.PassiveValueOver(relocked, 0, 9_000), 3);
        // 从刷新起算的相位 (4000, 7000] 只有 2 跳 ⇒ 40，不是 60。
        Assert.NotEqual(40f, BardRewardModel.PassiveValueOver(relocked, 0, 9_000), 3);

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
            // **必须挑一个真的挂 DoT 的动作。** 上一版只要求"带敌对目标"，
            // 于是它可能挑到重斩这类只给资源、不留跳伤的动作，`HorizonScore` 读 0
            // 与"被动收益没实现"分不开。这里直接按 1201（Stormbite）过滤。
            if (buffer[index].ActionId != 7_407 || buffer[index].Target.Enemy.IsNone)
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

    /// <summary>
    /// **档位威力必须真的进到奖励里**，不是只在内核里有一张表。
    ///
    /// <para>
    /// 这条测试存在的理由是一次失败的自证：`BardPotencyScalingParityTests` 只验
    /// <see cref="BardPotencyScalings.PotencyOf"/> 与世界侧一致，**不经过奖励模型**。
    /// 把 `DirectRewardOf` 里的 `PotencyOf` 换回裸 `spec.Potency`，那一组照样全绿——
    /// 表是对的、没人用它。这正是 §32 记的"绕过被测层去验证那一层"的老陷阱。
    /// </para>
    /// <para>
    /// 手算（区间取 3000，落在支援窗 <c>[5 s, 25 s)</c> 之外，系数 1.0；状态里没有 DoT，被动 0）：
    /// </para>
    /// <list type="bullet">
    /// <item><description>绝峰箭（16496，事实表基础档 140）在灵魂之声 100 时
    /// <c>140 + 7 × (100 − 20) = 700</c>；没有这个量谱字段时退回 140；
    /// 灵魂之声为 0（低于基准 20）时也退回 140，**不是** <c>140 − 7 × 20 = 0</c>。</description></item>
    /// <item><description>完美音调（7404，基础档 220）在诗心 3 层时 360、1 层时 100。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TransitionRewardPricesTheDeclaredPotencyTier()
    {
        var apex = PlanAction.Of(16_496, PlanActionKind.Gcd, PlanTarget.Self);
        var pitch = PlanAction.Of(7_404, PlanActionKind.Ogcd, PlanTarget.Self);

        // 支援窗之外：系数恒 1.0，手算的秒数可以直接比对。
        Assert.False(BardRewardModel.PartyProfile.IsInSupportWindow(3_000));

        var fullSoulVoice = StateWithGauge(PlanGaugeField.SoulVoice, 100);
        Assert.Equal(700f * BaseExpected, BardRewardModel.TransitionReward(fullSoulVoice, apex, 0, 3_000), 3);

        var noGauge = StateWithGauge(PlanGaugeField.SoulVoice, 0);
        Assert.Equal(140f * BaseExpected, BardRewardModel.TransitionReward(noGauge, apex, 0, 3_000), 3);

        var threeRepertoire = StateWithGauge(PlanGaugeField.Repertoire, 3);
        Assert.Equal(360f * BaseExpected, BardRewardModel.TransitionReward(threeRepertoire, pitch, 0, 3_000), 3);

        var oneRepertoire = StateWithGauge(PlanGaugeField.Repertoire, 1);
        Assert.Equal(100f * BaseExpected, BardRewardModel.TransitionReward(oneRepertoire, pitch, 0, 3_000), 3);
    }

    /// <summary>
    /// 自身增伤（猛者强击 / 光明神的最终乐章 / 贤者的叙事谣）必须真的进奖励路径。
    /// </summary>
    /// <remarks>
    /// 这条与 `BardDamageModifierParityTests` 成对：那条只验表对不对，把 `ProductAt` 从
    /// `DirectRewardOf` 里摘掉时它**照样全绿**——表是对的、没人用。§32 与 §33 里那个陷阱
    /// 已经踩过两次，所以这里判的是 `TransitionReward` 上的绝对值。
    ///
    /// 取 3 000 毫秒：支援窗是 `[5 s, 25 s)`，窗外系数恒 1.0，手算的威力可以直接比。
    /// </remarks>
    [Fact]
    public void TransitionRewardPricesTheDeclaredDamageModifiers()
    {
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.False(BardRewardModel.PartyProfile.IsInSupportWindow(3_000));

        // 无自身 buff：辉煌箭基础档 280，乘裸装期望系数 1.02。
        var bare = StateWithGauge(PlanGaugeField.SoulVoice, 0);
        Assert.Equal(280f * BaseExpected, BardRewardModel.TransitionReward(bare, refulgent, 0, 3_000), 3);

        // 猛者强击 ×1.15。
        var raging = StateWithSelfStatus(StateWithGauge(PlanGaugeField.SoulVoice, 0),
            BardDamageModifiers.RagingStrikes, stacks: 1, expiresAtMs: 20_000);
        Assert.Equal(280f * BaseExpected * 1.15f, BardRewardModel.TransitionReward(raging, refulgent, 0, 3_000), 3);

        // 光明神的最终乐章：3 种尾声 ⇒ ×1.06。
        var finale = StateWithSelfStatus(StateWithGauge(PlanGaugeField.SoulVoice, 0),
            BardDamageModifiers.RadiantFinale, stacks: 3, expiresAtMs: 20_000);
        Assert.Equal(280f * BaseExpected * 1.06f, BardRewardModel.TransitionReward(finale, refulgent, 0, 3_000), 3);

        // 两者同时挂着时相乘，不是取大者。
        var both = StateWithSelfStatus(raging, BardDamageModifiers.RadiantFinale, stacks: 3, expiresAtMs: 20_000);
        Assert.Equal(280f * BaseExpected * 1.15f * 1.06f, BardRewardModel.TransitionReward(both, refulgent, 0, 3_000), 3);

        // 过期之后不再乘。判据要挑**两个口径都不重叠**的时刻：支援窗是 [5 s, 25 s)，
        // 所以 3 000（窗外、buff 在）与 26 000（窗外、buff 已到期）可以干净对比；
        // 19 999 落在窗内 ×1.15，拿它验"buff 过期"会混进第二项。
        Assert.Equal(280f * BaseExpected * 1.15f * 1.06f, BardRewardModel.TransitionReward(both, refulgent, 0, 3_000), 3);
        Assert.Equal(280f * BaseExpected, BardRewardModel.TransitionReward(both, refulgent, 25_000, 26_000), 3);
        Assert.True(BardRewardModel.PartyProfile.IsInSupportWindow(19_999), "19 999 落在支援窗内，不能拿来验 buff 过期");
        Assert.False(BardRewardModel.PartyProfile.IsInSupportWindow(26_000));
    }

    /// <summary>
    /// 发动率增益（战斗之声 141 / 放浪神的小步舞曲 2216 / 军神的赞美歌 2218）必须真的进奖励路径。
    /// </summary>
    /// <remarks>
    /// 这条与 `BardRateModifierParityTests` 成对：那条只验表对不对，把 `MultiplierAt` 从
    /// `DirectRewardOf` 里摘掉时它**照样全绿**——表是对的、没人用。§32 / §33 / 第六段
    /// 已踩过三次同一个陷阱，所以这里判的是 `TransitionReward` 上的绝对值。
    ///
    /// 取 3 000 毫秒：支援窗是 `[5 s, 25 s)`，窗外系数恒 1.0，手算的威力可以直接比。
    /// </remarks>
    [Fact]
    public void TransitionRewardPricesTheDeclaredRateModifiers()
    {
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.False(BardRewardModel.PartyProfile.IsInSupportWindow(3_000));

        // 无发动率增益：辉煌箭基础档 280 × 裸装期望系数 1.02（5% 暴击、1.4 倍）。
        var bare = StateWithGauge(PlanGaugeField.SoulVoice, 0);
        Assert.Equal(280f * BaseExpected, BardRewardModel.TransitionReward(bare, refulgent, 0, 3_000), 3);

        // 战斗之声：直击 +20% ⇒ 期望系数 1.02 × 1.05（世界侧 0.20 × (1.25 − 1)）。
        var voice = StateWithSelfStatus(StateWithGauge(PlanGaugeField.SoulVoice, 0),
            BardRateModifiers.BattleVoice, stacks: 1, expiresAtMs: 20_000);
        Assert.Equal(280f * BaseExpected * 1.05f, BardRewardModel.TransitionReward(voice, refulgent, 0, 3_000), 3);

        // 放浪神的小步舞曲：暴击 +2% ⇒ 期望系数 1.028（绝对，不是 1.028/1.02）。
        var minuet = StateWithSelfStatus(StateWithGauge(PlanGaugeField.SoulVoice, 0),
            BardRateModifiers.WanderersMinuet, stacks: 1, expiresAtMs: 45_000);
        Assert.Equal(280f * 1.028f, BardRewardModel.TransitionReward(minuet, refulgent, 0, 3_000), 3);

        // 军神的赞美歌：直击 +3% ⇒ 1.02 × 1.0075。
        var paeon = StateWithSelfStatus(StateWithGauge(PlanGaugeField.SoulVoice, 0),
            BardRateModifiers.ArmysPaeon, stacks: 1, expiresAtMs: 45_000);
        Assert.Equal(280f * BaseExpected * 1.0075f, BardRewardModel.TransitionReward(paeon, refulgent, 0, 3_000), 3);

        // 过期之后不再乘。挑两个口径都不重叠的时刻：3 000（窗外、buff 在）、26 000（窗外、已到期）。
        Assert.Equal(280f * BaseExpected * 1.05f, BardRewardModel.TransitionReward(voice, refulgent, 0, 3_000), 3);
        Assert.Equal(280f * BaseExpected, BardRewardModel.TransitionReward(voice, refulgent, 25_000, 26_000), 3);
    }

    /// <summary>
    /// 拆账必须与总数逐位相等（P1.3）：<c>Direct + Dot + Party</c> 恒等于
    /// <see cref="BardRewardModel.TransitionReward"/>。
    /// </summary>
    /// <remarks>
    /// 这条恒等式是拆账敢当读数用的唯一依据。它会在三种情况下变红：
    /// 某一段被重复折进另一段、某一段被漏掉、或者 `Party` 的剥法用错了乘区。
    /// 因此这是唯一必须守住的断言——单看某一段的数值漂了，只要总数没漂就还在容忍范围内；
    /// 总数漂了，整份拆账就不能用来对账。
    ///
    /// 覆盖四种形态：窗外普通 GCD、窗内普通 GCD、带 DoT 的推进、带量谱档位的绝峰箭。
    /// 窗内那一格是重点：`Party` 只有在支援窗里才非零，而它必须从 `Direct` 里剥出来，
    /// 不是额外加一份。
    /// </remarks>
    [Fact]
    public void TransitionRewardSplitAlwaysSumsToTheTotal()
    {
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        var apex = PlanAction.Of(16_496, PlanActionKind.Gcd, PlanTarget.Self);
        var wait = PlanAction.Wait(9_000);

        var bare = StateWithGauge(PlanGaugeField.SoulVoice, 0);
        var withSoulVoice = StateWithGauge(PlanGaugeField.SoulVoice, 100);
        var withDot = StateWithCausticBite(multiplierMilli: 1_150, expiresAtMs: 45_000);

        // (状态, 动作, 区间起, 区间止) —— 每个组合都单独对一次总数。
        var cases = new (PlannerState State, PlanAction Action, long FromMs, long ToMs)[]
        {
            (bare, refulgent, 0, 3_000),          // 支援窗外
            (bare, refulgent, 0, 6_000),          // 支援窗内 [5 s, 25 s)
            (bare, refulgent, 0, 20_000),         // 窗内且 DoT 跳数多
            (withSoulVoice, apex, 0, 6_000),      // 档位取满 + 窗内
            (withDot, wait, 0, 9_000),            // 等待：只有被动累积
            (withDot, refulgent, 0, 9_000),       // 被动 + 自身
        };

        foreach (var item in cases)
        {
            var expected = BardRewardModel.TransitionReward(in item.State, item.Action, item.FromMs, item.ToMs);
            var split = BardRewardModel.TransitionRewardSplit(in item.State, item.Action, item.FromMs, item.ToMs);

            Assert.True(split.IsKnown, $"{item.Action.ActionId} @{item.ToMs}: split should be readable");
            Assert.Equal(expected, split.Total, 3);
            Assert.Equal(expected, split.Direct + split.Dot + split.Party, 3);
        }
    }

    /// <summary>
    /// `Party` 只在支援窗内非零，且它是从直伤里**剥出来**的，不是额外加的一份。
    /// </summary>
    /// <remarks>
    /// 判据用绝对量：窗外 `Party == 0`；窗内 `Party == Direct_ref × (1.15 − 1) / 1.15`。
    /// 这条与 <see cref="TransitionRewardSplitAlwaysSumsToTheTotal"/> 分工不同——那条守总数，
    /// 这条守"队伍那一段真的被单独拿出来了"，否则拆账就退化成 `Party` 恒 0 的摆设。
    /// </remarks>
    [Fact]
    public void TransitionRewardSplitIsolatesThePartyWindow()
    {
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        var bare = StateWithGauge(PlanGaugeField.SoulVoice, 0);

        Assert.False(BardRewardModel.PartyProfile.IsInSupportWindow(3_000));
        var outside = BardRewardModel.TransitionRewardSplit(bare, refulgent, 0, 3_000);
        Assert.Equal(0f, outside.Party, 3);
        Assert.Equal(280f * BaseExpected, outside.Direct, 3);

        Assert.True(BardRewardModel.PartyProfile.IsInSupportWindow(6_000));
        var inside = BardRewardModel.TransitionRewardSplit(bare, refulgent, 0, 6_000);
        // 窗外 280×1.02，窗内多乘 1.15 ⇒ 队伍那一段是其中的 (0.15/1.15)。
        Assert.Equal(280f * BaseExpected * 1.15f, inside.Direct + inside.Party, 3);
        Assert.Equal(280f * BaseExpected * 1.15f * 0.15f / 1.15f, inside.Party, 3);
        Assert.Equal(280f * BaseExpected, inside.Direct, 3);
    }

    /// <summary>
    /// 固定状态上的**逐项对账**（P1.4）：三段各自等于它的独立来源，不是一个总数被拆成三段。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="TransitionRewardSplitAlwaysSumsToTheTotal"/> 的区别：那条只守"加起来对"，
    /// 一条把三段的账面胡乱摊派、但总和碰巧相等的实现也能通过它。这里逐段各自钉住来源：
    /// <list type="bullet">
    /// <item><description><c>Dot</c> 必须逐位等于 <see cref="BardRewardModel.PassiveValueOver"/>——它是同一个读数的另一个出口。</description></item>
    /// <item><description><c>Direct</c> 必须等于"同一发动作在支援窗外的价格"，即队伍那一份被剥掉之后剩下的本体。</description></item>
    /// <item><description><c>Party</c> 必须等于两者的差，而不是一个独立的估算。</description></item>
    /// </list>
    /// 这三条一起把"拆账"钉成**重构**（同一笔账换形状），而不是**第二个算子**。
    /// </remarks>
    [Fact]
    public void TransitionRewardSplitReconcilesEachSegmentAgainstItsOwnSource()
    {
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        // 窗口内、且带着一条已锁定的 DoT：三段同时非零，才验得出"谁来自哪里"。
        var state = StateWithCausticBite(multiplierMilli: 1_150, expiresAtMs: 45_000);

        const long FromMs = 0;
        const long ToMs = 9_000; // 支援窗 [5 s, 25 s) 内，DoT 跳 3 次。
        Assert.True(BardRewardModel.PartyProfile.IsInSupportWindow(ToMs));

        var split = BardRewardModel.TransitionRewardSplit(state, refulgent, FromMs, ToMs);

        // 1. DoT 段 = 被动累积。同一个读数、两个出口，必须逐位相同。
        Assert.Equal(BardRewardModel.PassiveValueOver(state, FromMs, ToMs), split.Dot, 3);
        Assert.True(split.Dot > 0f, "the fixture must actually tick a DoT, otherwise this reconciles nothing");

        // 2. 直伤段 = 同一发在支援窗外的价格（队伍那份已被剥走）。
        //    支援窗外的系数恒 1.0，所以这里直接拿窗外时刻算一次对照。
        var outside = BardRewardModel.TransitionRewardSplit(state, refulgent, 0, 3_000);
        Assert.Equal(outside.Direct, split.Direct, 3);

        // 3. 队伍段 = 总数里剩下的那一块，不是独立估值。
        var total = BardRewardModel.TransitionReward(state, refulgent, FromMs, ToMs);
        Assert.Equal(total - split.Direct - split.Dot, split.Party, 3);
        Assert.True(split.Party > 0f, "the party window must contribute when the action lands inside it");
    }

    // 往状态里再挂一条自身状态（不改动已有的那些）。
    private static PlannerState StateWithSelfStatus(PlannerState state, uint statusId, byte stacks, long expiresAtMs)
    {
        var slot = new PlanStatusSlot
        {
            StatusId = statusId,
            Stacks = stacks,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        slot.RefreshUntil(expiresAtMs, stacks, PlanFactStamp.Applied);
        state.SelfStatuses[state.SelfStatusCount] = slot;
        state.SelfStatusCount++;
        return state;
    }

    // 造一个只带一个量谱字段的状态（没有敌人、没有 DoT、没有自身状态）。
    private static PlannerState StateWithGauge(PlanGaugeField field, int value)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;
        Assert.True(state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Observed));
        return state;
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
