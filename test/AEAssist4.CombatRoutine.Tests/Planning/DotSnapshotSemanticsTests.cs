using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// DoT 快照（<c>docs/contracts/planner-v1.md</c> "状态"：每个敌人一组需要"自身 DoT 快照"，
/// 内容是"施加那一刻锁定的倍率与发动率"）。
///
/// <para>
/// 要钉住的事实只有一条：**快照在施加/刷新那一刻锁定，之后面板怎么变都不影响已经挂着的 DoT**。
/// 世界侧同一件事由 <c>test/AEAssist4.Simulation/SimulatedCombatWorld.Effects.cs</c> 的
/// <c>ApplyStatus</c> 承担——刷新分支写的是 <c>_statusRuntimes[index] = RuntimeFor(status, targetObjectId)</c>
/// （同处注释原文是"刷新 = 重拍快照（旧面板作废）"），而 <c>RuntimeFor</c> 取的是
/// <c>DamageMultiplierFor(targetObjectId)</c> 与 <c>CurrentHitRates()</c>。
/// 所以本文件的两条语义都照抄世界：施加锁一次、刷新**重锁**一次（不是"保留旧快照"）。
/// </para>
/// <para>
/// 另一半对手是**乐观默认值**：把未知快照的倍率读成 1.0。那会让"不知道它按多少结算"与
/// "知道它按原样结算"同形，期望伤害凭空多算或少算，而状态看起来完全正常。
/// </para>
/// </summary>
public sealed class DotSnapshotTests
{
    /// <summary>
    /// 施加那一刻锁定的倍率与发动率，之后改"当下的面板"不影响这份快照。
    ///
    /// <para>
    /// 对应世界侧的 <c>ApplyStatus</c> → <c>RuntimeFor</c>（`SimulatedCombatWorld.Effects.cs`）：
    /// 快照是施加时刻拍的 <c>DamageMultiplierFor</c> + <c>CurrentHitRates()</c>，跳伤读的是快照，
    /// 不是当下的率。
    /// </para>
    /// </summary>
    [Fact]
    public void DotSnapshotIsFrozenAtApplyInstant()
    {
        var slot = MakeDotSlot();
        slot.RefreshDotUntil(
            expirationAtMs: 30_000,
            stacks: 1,
            stamp: PlanFactStamp.Applied,
            lockedAtMs: 0,
            damageMultiplierMilli: 1_250,
            criticalHitRateMilli: 300,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 200,
            directHitMultiplierMilli: 1_250);

        Assert.True(slot.DotSnapshot.IsLocked);
        Assert.Equal(0, slot.DotSnapshot.LockedAtMs);
        Assert.Equal(1_250, slot.DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(300, slot.DotSnapshot.CriticalHitRateMilli);
        Assert.Equal(1_600, slot.DotSnapshot.CriticalHitMultiplierMilli);
        Assert.Equal(200, slot.DotSnapshot.DirectHitRateMilli);
        Assert.Equal(1_250, slot.DotSnapshot.DirectHitMultiplierMilli);

        // 时间推进、面板"变了"：快照一动不动。规划器里没有任何一条路径会在推进时间时重读面板——
        // 唯一的重锁入口是施加/刷新（见下一条测试）。
        var state = MakeStateWithDot();
        state.AdvanceTo(15_000);
        Assert.Equal(1_250, state.Enemies[0].Statuses[0].DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(0, state.Enemies[0].Statuses[0].DotSnapshot.LockedAtMs);
        Assert.Equal(300, state.Enemies[0].Statuses[0].DotSnapshot.CriticalHitRateMilli);
        Assert.Equal(15_000, state.NowMs);
    }

    /// <summary>
    /// 刷新**重拍**快照：新面板覆盖旧的那一份，锁定时刻跟着走。
    ///
    /// <para>
    /// 照抄世界的行为，不是我选的语义：`SimulatedCombatWorld.Effects.cs` 的 <c>ApplyStatus</c>
    /// 在"已经挂着"的分支里把 <c>_statusRuntimes[index]</c> 整条换成
    /// <c>RuntimeFor(status, targetObjectId)</c>，注释是"刷新 = 重拍快照（旧面板作废）"。
    /// 同时刷新**不重置**跳伤相位——相位是目标身上的全局 3 秒节拍
    /// （`SimulatedCombatWorld.Time.cs` 的 <c>_dotTickPhaseMs</c>），所以这里也不该有相位字段。
    /// </para>
    /// </summary>
    [Fact]
    public void RefreshReLocksTheSnapshot()
    {
        var slot = MakeDotSlot();
        slot.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 0, 1_250, 300, 1_600, 200, 1_250);

        // 面板在两次施加之间变了（多了一层团辅、战斗之声挂上）：刷新时重拍。
        slot.RefreshDotUntil(60_000, 1, PlanFactStamp.Applied, 20_000, 1_400, 450, 1_600, 400, 1_250);

        Assert.Equal(20_000, slot.DotSnapshot.LockedAtMs);
        Assert.Equal(1_400, slot.DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(450, slot.DotSnapshot.CriticalHitRateMilli);
        Assert.Equal(400, slot.DotSnapshot.DirectHitRateMilli);

        // 刷新只动到期与快照，不动"这个槽位是谁"。
        Assert.Equal(60_000, slot.ExpiresAtMs);
        Assert.Equal(MakeDotSlot().StatusId, slot.StatusId);
    }

    /// <summary>
    /// 刷新不得把锁定时刻改早：快照只能被重拍成"现在"，不能被改成"更早"。
    /// 时间在规划器里不倒退（<see cref="PlannerClock"/> 的同一条口径），快照时刻跟着它。
    /// </summary>
    [Fact]
    public void ReLockNeverMovesTheInstantBackwards()
    {
        var slot = MakeDotSlot();
        slot.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 20_000, 1_250, 300, 1_600, 200, 1_250);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            slot.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 19_999, 1_250, 300, 1_600, 200, 1_250));

        // 抛过之后快照仍是上一份，没有被写坏。
        Assert.Equal(20_000, slot.DotSnapshot.LockedAtMs);
        Assert.Equal(1_250, slot.DotSnapshot.DamageMultiplierMilli);
    }

    /// <summary>
    /// **从未锁定的快照读出来是未知，不是 1.0。**
    ///
    /// <para>
    /// "没锁"与"锁到 1.0"必须是两个不同的状态：前者是"我不知道它按多少结算"（不能据此算期望伤害），
    /// 后者是"我知道它按原样结算"（可以算）。把未知读成 1000 会让两者同形，
    /// 而且期望伤害会凭空按"没有增伤"算出来——一个看起来完全正常的错数。
    /// </para>
    /// </summary>
    [Fact]
    public void UnobservedSnapshotIsUnknownNotOne()
    {
        var never = MakeDotSlot().DotSnapshot;

        Assert.False(never.IsLocked);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, never.DamageMultiplierMilli);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, never.CriticalHitRateMilli);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, never.DirectHitRateMilli);
        Assert.Equal(PlannerClock.UnknownMs, never.LockedAtMs);
        Assert.Equal(PlanFactStamp.Unknown, never.Stamp);

        // 关键一条：未知**不是** 1.0，也不是 0。
        Assert.NotEqual(PlanDotSnapshot.OneMilli, never.DamageMultiplierMilli);
        Assert.NotEqual(0, never.DamageMultiplierMilli);

        // 而"锁到 1.0"是一个真实且不同的状态：不相等，且读出来就是 1000。
        var lockedToOne = MakeDotSlot();
        lockedToOne.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 0, 1_000, 0, 1_600, 0, 1_250);
        Assert.True(lockedToOne.DotSnapshot.IsLocked);
        Assert.Equal(PlanDotSnapshot.OneMilli, lockedToOne.DotSnapshot.DamageMultiplierMilli);
        Assert.False(never.ValueEquals(lockedToOne.DotSnapshot));
        Assert.NotEqual(never.ComputeCheapKey(), lockedToOne.DotSnapshot.ComputeCheapKey());
    }

    /// <summary>
    /// 快照的构造入口拒绝"看起来像读数"的默认值：0 倍率、越界发动率、未知锁定时刻、
    /// 未知来源都直接抛。宁可在施加那一刻炸，也不要在搜索里静默算出一个 0。
    /// </summary>
    [Fact]
    public void LockRejectsDefaultedNumbers()
    {
        var snapshot = default(PlanDotSnapshot);

        // 0 倍率不是读数。
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            snapshot.Lock(0, 0, 300, 1_600, 200, 1_250, PlanFactStamp.Applied));
        // 发动率超过 100% 不成立。
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            snapshot.Lock(0, 1_250, 1_001, 1_600, 200, 1_250, PlanFactStamp.Applied));
        // 发动率为负不成立。
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            snapshot.Lock(0, 1_250, 300, 1_600, -1, 1_250, PlanFactStamp.Applied));
        // 锁定时刻未知。
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            snapshot.Lock(PlannerClock.UnknownMs, 1_250, 300, 1_600, 200, 1_250, PlanFactStamp.Applied));
        // 来源未知：锁定了却说不清凭什么可信。
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            snapshot.Lock(0, 1_250, 300, 1_600, 200, 1_250, PlanFactStamp.Unknown));

        // 一次都没成功，所以还是未锁定。
        Assert.False(snapshot.IsLocked);

        // 单个数值允许未知（施加看得到、面板读不到）；其余照常锁定。
        snapshot.Lock(0, PlanDotSnapshot.UnknownMilli, 300, 1_600, 200, 1_250, PlanFactStamp.Applied);
        Assert.True(snapshot.IsLocked);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, snapshot.DamageMultiplierMilli);
        Assert.Equal(300, snapshot.CriticalHitRateMilli);
    }

    /// <summary>
    /// **敌人的相等判定必须覆盖 DoT 快照。**
    ///
    /// <para>
    /// 同一个到期时刻、不同锁定倍率的两个状态：每跳伤害不同，于是"补一发"与"不补"的最优性可能就不同。
    /// 只比 <c>StatusId</c>/<c>Stacks</c>/<c>ExpiresAtMs</c> 会让它们同形，缓存把第二条分支吃掉。
    /// </para>
    /// </summary>
    [Fact]
    public void EnemyEqualityCoversDotSnapshot()
    {
        var baseline = MakeStateWithDot();
        var same = baseline.Clone();
        Assert.True(baseline.ValueEquals(same));

        // 只改锁定倍率。
        var differentMultiplier = baseline.Clone();
        differentMultiplier.Enemies[0].Statuses[0].RefreshDotUntil(
            30_000, 1, PlanFactStamp.Applied, 0, 1_400, 300, 1_600, 200, 1_250);
        Assert.False(baseline.ValueEquals(differentMultiplier));

        // 只改锁定时刻（倍率一模一样）：还剩 2 跳与还剩 8 跳不是同一个状态。
        var differentInstant = baseline.Clone();
        differentInstant.Enemies[0].Statuses[0].RefreshDotUntil(
            30_000, 1, PlanFactStamp.Applied, 10_000, 1_250, 300, 1_600, 200, 1_250);
        Assert.False(baseline.ValueEquals(differentInstant));

        // 只改直击率（战斗之声挂着时挂的 DoT 与没挂时挂的，倍率可以相同）。
        var differentRate = baseline.Clone();
        differentRate.Enemies[0].Statuses[0].RefreshDotUntil(
            30_000, 1, PlanFactStamp.Applied, 0, 1_250, 300, 1_600, 400, 1_250);
        Assert.False(baseline.ValueEquals(differentRate));

        // 只把快照从"锁定"改成"未知"：这必须是最明显的一处不相等。
        var unlocked = baseline.Clone();
        unlocked.Enemies[0].Statuses[0].DotSnapshot.Unlock();
        Assert.False(baseline.ValueEquals(unlocked));
        Assert.False(unlocked.ValueEquals(baseline));

        // 自己身上的状态槽位走同一条比较。
        var selfDifferent = baseline.Clone();
        selfDifferent.SelfStatuses[0].DotSnapshot.Unlock();
        Assert.False(baseline.ValueEquals(selfDifferent));
    }

    /// <summary>
    /// **缓存键必须覆盖 DoT 快照**，方向与 <see cref="PlannerState.ValueEquals"/> 一致：
    /// 相等 ⇒ 同键。这里直接构造"只差快照"的两个状态，要求它们的键不同——
    /// 否则两个不相等的状态挤进同一个桶，去重退化成每次都复检。
    /// </summary>
    [Fact]
    public void CheapKeyCoversDotSnapshot()
    {
        var left = MakeStateWithDot();
        var right = left.Clone();
        right.Enemies[0].Statuses[0].RefreshDotUntil(
            30_000, 1, PlanFactStamp.Applied, 0, 1_400, 300, 1_600, 200, 1_250);

        Assert.False(left.ValueEquals(right));
        Assert.NotEqual(left.ComputeCheapKey(), right.ComputeCheapKey());

        // 自己身上的快照同样进键。
        var selfLeft = MakeStateWithDot();
        var selfRight = selfLeft.Clone();
        selfRight.SelfStatuses[0].DotSnapshot.Unlock();
        Assert.False(selfLeft.ValueEquals(selfRight));
        Assert.NotEqual(selfLeft.ComputeCheapKey(), selfRight.ComputeCheapKey());

        // 反向：完全相同的两个状态必须同键（正向约定，撞不撞是另一回事）。
        Assert.Equal(left.ComputeCheapKey(), left.Clone().ComputeCheapKey());
    }

    /// <summary>到期清空槽位时快照必须一起清：残值绝不能被当成"刚锁定过"。</summary>
    [Fact]
    public void ExpireClearsTheSnapshot()
    {
        var slot = MakeDotSlot();
        slot.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 0, 1_250, 300, 1_600, 200, 1_250);

        slot.Expire();

        Assert.False(slot.IsUsed);
        Assert.False(slot.DotSnapshot.IsLocked);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, slot.DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(PlannerClock.UnknownMs, slot.DotSnapshot.LockedAtMs);
    }

    /// <summary>从"未锁定"到"锁定"必须是一个可见的相等性变化：这正是快照进状态的用处。</summary>
    [Fact]
    public void LockingTheSnapshotChangesStateEquality()
    {
        var state = MakeStateWithDot();
        var noSnapshot = state.Clone();
        noSnapshot.Enemies[0].Statuses[0].DotSnapshot.Unlock();

        Assert.False(state.ValueEquals(noSnapshot));
        Assert.NotEqual(state.ComputeCheapKey(), noSnapshot.ComputeCheapKey());
    }

    // 一个挂着的 DoT 槽位（快照未锁定）。
    private static PlanStatusSlot MakeDotSlot() => new()
    {
        StatusId = 1200,
        ExpiresAtMs = 30_000,
        Stacks = 1,
        SourceObjectId = 0,
        Stamp = PlanFactStamp.Applied
    };

    // 造一个带敌人 DoT（快照已锁定）的状态。
    private static PlannerState MakeStateWithDot()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;

        var self = MakeDotSlot();
        self.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 0, 1_250, 300, 1_600, 200, 1_250);
        state.SelfStatuses[0] = self;
        state.SelfStatusCount = 1;

        var enemyStatus = MakeDotSlot();
        enemyStatus.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 0, 1_250, 300, 1_600, 200, 1_250);
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400u, 1),
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            Stamp = PlanFactStamp.Observed
        };
        state.Enemies[0].Statuses[0] = enemyStatus;
        state.EnemyCount = 1;
        state.CombatEndMs = 120_000;
        return state;
    }
}
