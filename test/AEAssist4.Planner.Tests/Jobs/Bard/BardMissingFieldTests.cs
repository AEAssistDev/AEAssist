using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 读不到的量必须是 <b>未知</b>，不能是 0、不能是满值，也不能干脆不存在于状态里而让人以为"读得到"。
///
/// <para>
/// 这一组守的是契约里最容易被"顺手补一个默认值"抹掉的一条：<b>未知与已知零必须不同形</b>。
/// 一个 <c>SongProcCount = 0</c> 与一个"根本没读过"的 <c>SongProcCount</c> 在字节上完全一样，
/// 但结论完全不同——前者说"一次判定都没成功"，后者说"我不知道判到第几拍了"。
/// 把后者当成前者，规划器就会自信地从"下一次判定必然成功"这一步开始推演，
/// 而真实相位可能是 4/5 里的任何一拍。
/// </para>
/// <para>
/// <b>本文件曾经把"两个量没有格子"钉成一条期望的红。</b> P1 修复轮补上了
/// <see cref="PlanGaugeField.GlobalProcTicks"/>（4/5 节拍的全局相位），于是那条断言按它自己的
/// 约定转成了正面断言：字段存在、起点写成"已知的 0"、且节拍真的按 4/5 给资源。
/// 另一半仍然成立并且继续被钉着：<c>SongProcCount</c>（"这首歌判了几次"）**不是**独立字段，
/// 它由 <c>SongDurationMs − SongRemainingMs</c> 派生——再存一份就是第二处记账。
/// </para>
/// </summary>
public sealed class BardMissingFieldTests
{
    /// <summary>
    /// **4/5 节拍的相位有格子且起点是"已知的 0"**；"这首歌判了几次"是派生量，不占格子。
    ///
    /// <para>
    /// 判据刻意用"枚举里有没有这个名字"而不是"值是不是 0"：后者在任何时候都可能是 0，
    /// 断言它等于 0 反而会把"根本没读"钉成"读到 0"，正是要防的那件事。
    /// 而相位恰恰相反——它**必须**有一个格子，因为"下一拍给不给诗心"只能是状态的函数。
    /// </para>
    /// <para>
    /// 第二半（派生量不存第二份）同样是这一族：歌内的判定次数可以由
    /// <c>SongDurationMs − SongRemainingMs</c> 与判定间隔算出来，多存一个字段就多一处要同步的记账。
    /// </para>
    /// </summary>
    [Fact]
    public void ProcPhaseHasACellButTheSongLocalCountDoesNot()
    {
        var fields = Enum.GetNames<PlanGaugeField>();

        // 相位要有格子：没有它，"下一拍给不给诗心"在状态上不可表达。
        Assert.Contains("GlobalProcTicks", fields);

        // 歌内判定次数是派生量：名字里带 Proc / Phase / Ordinal 的**只许有那一个**。
        var procLike = fields.Where(static name =>
            name.Contains("Proc", StringComparison.Ordinal)
            || name.Contains("Phase", StringComparison.Ordinal)
            || name.Contains("Ordinal", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["GlobalProcTicks"], procLike);

        // 更根本的一条：**未知的标记不能读成已知**。这条与上面无关地为真，
        // 且是"未知不许当 0"在类型层面的唯一凭据。
        Assert.False(PlanFactStamp.Unknown.IsKnown);
        Assert.False(PlanFactStamp.Unknown.IsReliable);

        // 内核起点不能靠"把未知写成 0"来表达相位：它写进去的每个已用格子都必须是"已施加"，
        // 而不是"未知"。
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        for (var index = 0; index < start.GaugeSlotCount; index++)
        {
            var slot = start.GaugeSlots[index];
            if (!slot.IsUsed)
                continue;
            Assert.True(slot.Stamp.IsKnown, $"gauge field {slot.Field} starts out unreadable, which contradicts the start state's contract");
        }

        // 相位起点是**已知的 0**（战斗开始时一次都没判过），不是"未知"。
        Assert.True(start.TryGetGauge(PlanGaugeField.GlobalProcTicks, out var ticks));
        Assert.Equal(0, ticks);
        Assert.True(start.GaugeSlots[start.IndexOfGaugeField(PlanGaugeField.GlobalProcTicks)].Stamp.IsKnown);
    }

    /// <summary>
    /// **4/5 的节拍真的在内核里给资源**：一首 45 秒的歌判 14 次，其中 4 次一个周期地给 11 层。
    ///
    /// <para>
    /// 手算（<c>SongProcIntervalMs = 3000</c>、<c>SongDurationMs = 45000</c>）：
    /// 边界是 3、6、…、42 秒共 14 个（45.0 秒那次是到期，不判）。4/5 节拍下
    /// 序号 0..13 里 <c>序号 % 5 &lt; 4</c> 的有 11 个，所以军神在整首歌里攒 11 层诗心，
    /// 但**军神的上限是 4**，于是最终停在 4 层、灵魂之声 4×5 = 20。
    /// </para>
    /// <para>
    /// 这条针对的是"诗心永不增长"：那种实现下灵魂之声恒 0，而绝峰箭/爆裂箭/共鸣箭/返场余音
    /// 全部永不合法——它们不会让任何断言变红，只是搜索域静默地少掉一半。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProcGridActuallyGrantsResourcesInsideTheKernel()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        Assert.True(kernel.Apply(state, PlanAction.Of(116, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));

        // 推进到**歌自然到期那一刻**为止（不是"推进到 46 秒"：那会顺带把 Ethos 也减掉一段，
        // 于是这条断言读到的剩余时长取决于后面还有没有别的复唱事件——一个与本题无关的量）。
        while (BardMechanics.SongOf(state) != 0)
        {
            if (!kernel.AdvanceToNextEvent(state, 120_000, out var next, out _))
                Assert.Fail("the song should expire inside a 120-second horizon");
            state = next;
        }

        // 歌在**45 000 ms 整**到期（不是 45 600：起唱那一发本身不再占一个动画锁，
        // 见 `BardPlanningKernel.EffectiveInstantOf`）。边界严格早于歌时长，所以 45.0 秒那次不判。
        Assert.Equal(45_000, state.NowMs);
        Assert.Equal(14, BardMechanics.GaugeOf(state, PlanGaugeField.GlobalProcTicks));

        // 军神自然到期：诗心归零，层数存成 Ethos；灵魂之声留下（它不随歌结束而清）。
        Assert.Equal(0, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
        Assert.Equal(4, BardMechanics.GaugeOf(state, PlanGaugeField.EthosStacks));
        Assert.Equal((int)BardMechanics.EthosDurationMs, BardMechanics.GaugeOf(state, PlanGaugeField.EthosRemainingMs));
        // 14 次机会的求积命中 floor(14 * .8) = 11 次；满层之后仍给灵魂之声。
        Assert.Equal(55, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));
    }

    /// <summary>
    /// **状态里没有任何一个有效状态槽默认成"满时长"**：到期未知（<see cref="PlannerClock.UnknownMs"/>）
    /// 与可信度未知必须严格同真同假。
    ///
    /// <para>
    /// 反射遍历 <see cref="PlannerState"/> 里所有 <see cref="PlanStatusSlot"/> 表
    /// （自身状态表与每个敌人的状态表），对**每一个**格子检查双向蕴含：
    /// </para>
    /// <list type="bullet">
    /// <item><description>到期时刻是未知哨兵 ⇒ 标记必须不可信；</description></item>
    /// <item><description>标记不可信 ⇒ 到期时刻必须是未知哨兵。</description></item>
    /// </list>
    /// <para>
    /// 单向检查漏掉的正是最危险的一半：一个"标记写了未知、时刻却填了满值"的格子，
    /// 会让 <see cref="PlanStatusSlot.RemainingAtMs"/> 算出一个看起来完全正常的剩余时长，
    /// 于是所有下游都不觉得有问题。<c>PlanStatusSlot</c> 头部那条禁令说的就是这件事。
    /// </para>
    /// </summary>
    [Fact]
    public void NoFieldDefaultsToFullDuration()
    {
        var kernel = new BardPlanningKernel(30_000);
        var start = kernel.CreateStart();

        var checkedSlots = 0;
        for (var index = 0; index < PlanCapacity.SelfStatuses; index++)
            CheckSlot(start.SelfStatuses[index], $"SelfStatuses[{index}]", ref checkedSlots);

        for (var enemy = 0; enemy < PlanCapacity.Enemies; enemy++)
        {
            for (var status = 0; status < PlanCapacity.EnemyStatusesPerEnemy; status++)
                CheckSlot(start.Enemies[enemy].Statuses[status], $"Enemies[{enemy}].Statuses[{status}]", ref checkedSlots);
        }

        // 确实遍历到了表里的每一格：反射若只碰到一两个格子，"全都合规"就是空话。
        Assert.Equal(
            PlanCapacity.SelfStatuses + PlanCapacity.Enemies * PlanCapacity.EnemyStatusesPerEnemy,
            checkedSlots);

        // **起点全是空格子，所以上面那轮什么也没证明。** 诗人内核今天不写状态槽
        // （它只写量谱），于是一个只遍历起点的测试永远只会走"未使用"那条分支。
        // 真正要钉的是**已使用**格子上的双向蕴含，那一半必须自己构造出来。
        var populated = new PlannerState
        {
            NowMs = 0,
            CombatEndMs = 120_000,
            SelfStatusCount = 3
        };
        populated.SelfStatuses[0].RefreshUntil(30_000, 1, PlanFactStamp.Applied);
        populated.SelfStatuses[0].StatusId = 124;

        // 到期未知的格子：**到期是哨兵就必须同时把标记标成未知**。
        // 这是 PlanStatusSlot 头部那条禁令的方向："到期未知时必须是哨兵且标记为未知"，
        // 也就是"已知标记 + 未知到期"是不允许的组合——一个可信的标记声称它知道这件事，
        // 却给不出到期时刻，下游任何一处按"可信"分支走都会拿到哨兵去做减法。
        populated.SelfStatuses[1].StatusId = 120;
        populated.SelfStatuses[1].Stacks = 1;
        populated.SelfStatuses[1].ExpiresAtMs = PlannerClock.UnknownMs;
        populated.SelfStatuses[1].Stamp = PlanFactStamp.Unknown;

        // 一个到期后清空的格子：必须完全回到未知编码。
        populated.SelfStatuses[2].RefreshUntil(10_000, 2, PlanFactStamp.Applied);
        populated.SelfStatuses[2].StatusId = 100;
        populated.SelfStatuses[2].Expire();

        // 已知到期的那一格：到期是实数，且不是满时长冒充。
        Assert.True(PlannerClock.IsKnown(populated.SelfStatuses[0].ExpiresAtMs));
        Assert.Equal(30_000, populated.SelfStatuses[0].ExpiresAtMs);
        Assert.True(populated.SelfStatuses[0].Stamp.IsKnown);

        // 到期未知的那一格：到期必须是哨兵，且不许被算出一个剩余时长。
        Assert.Equal(PlannerClock.UnknownMs, populated.SelfStatuses[1].ExpiresAtMs);
        Assert.False(populated.SelfStatuses[1].HasKnownExpiry);
        Assert.Throws<ArgumentOutOfRangeException>(() => populated.SelfStatuses[1].RemainingAtMs(0));

        // 清空的那一格：id 与到期一起清，不留"刚刷新过"的残值。
        Assert.False(populated.SelfStatuses[2].IsUsed);
        Assert.Equal(PlannerClock.UnknownMs, populated.SelfStatuses[2].ExpiresAtMs);
        Assert.False(populated.SelfStatuses[2].Stamp.IsKnown);
        Assert.Equal(0, populated.SelfStatuses[2].Stacks);

        // 三个已使用格子上分别复核"已知到期 ⇒ 到期是正的实数，未知到期 ⇒ 标记仍可区分"。
        Assert.True(populated.SelfStatuses[0].ExpiresAtMs > 0);
        Assert.False(populated.SelfStatuses[1].IsActiveAt(0));

        // **"到期未知"只有一个写入口：不许把未知悄悄换成满时长。**
        // 把哨兵喂给 RefreshUntil 必须抛，而不是安静地写成一个看起来正常的到期时刻——
        // 那正是"用满时长冒充未知"，且它一旦发生就再也看不出原来的读数是未知。
        var guarded = default(PlanStatusSlot);
        guarded.StatusId = 100;
        Assert.Throws<ArgumentOutOfRangeException>(
            () => guarded.RefreshUntil(PlannerClock.UnknownMs, 1, PlanFactStamp.Applied));
        Assert.Equal(0, guarded.ExpiresAtMs);

        // 已锁定的 DoT 快照不许把锁定时刻往回挪：那会让"刷新"变成"继承旧快照"。
        var dot = default(PlanStatusSlot);
        dot.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 1_000, 1_250, 0, 1_500, 0, 1_250);
        Assert.True(dot.DotSnapshot.IsLocked);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => dot.RefreshDotUntil(30_000, 1, PlanFactStamp.Applied, 500, 1_300, 0, 1_500, 0, 1_250));
        Assert.Equal(1_250, dot.DotSnapshot.DamageMultiplierMilli);
    }

    /// <summary>
    /// **未观测的 DoT 快照倍率是未知，不是 1.0。**
    ///
    /// <para>
    /// 禁止继承 <c>BardSessionMemory</c> 里那个"从未观察到 = 1.0（倾向于刷）"的乐观默认值。
    /// 那个默认值在包侧的语境里是有意的赌注，但它一旦进到规划状态里，就变成"把未知当已知"：
    /// 每一跳伤害都会按一个**从没观测过**的倍率结算，而结果看起来完全正常——
    /// 偏差只体现在长期读数上（1–2 %），单场测试永远抓不住。
    /// </para>
    /// <para>
    /// 判据用"不等于"而不是"等于某个哨兵"：<c>1.0</c> 与 <c>0</c> 都是**具体的**语义值，
    /// 前者声称"没有增伤"，后者声称"伤害归零"，两者都是断言。未知不能是其中任何一个。
    /// </para>
    /// </summary>
    [Fact]
    public void SnapshotMultiplierIsNeverAssumedToOne()
    {
        // 未锁定的快照：三个倍率与锁定时刻全部未知。
        var unobserved = PlanDotSnapshot.Unlocked;

        Assert.False(unobserved.IsLocked);
        Assert.Equal(PlannerClock.UnknownMs, unobserved.LockedAtMs);
        Assert.Equal(PlanFactStamp.Unknown, unobserved.Stamp);

        foreach (var (label, milli) in new[]
                 {
                     ("DamageMultiplier", unobserved.DamageMultiplierMilli),
                     ("CriticalHitRate", unobserved.CriticalHitRateMilli),
                     ("CriticalHitMultiplier", unobserved.CriticalHitMultiplierMilli),
                     ("DirectHitRate", unobserved.DirectHitRateMilli),
                     ("DirectHitMultiplier", unobserved.DirectHitMultiplierMilli)
                 })
        {
            // 不等于 1.0（乐观默认值），也不等于 0（"伤害归零"这个断言），
            // 更不等于任何正数——未观测的快照不存在"值"，只存在"没有值"。
            Assert.NotEqual(PlanDotSnapshot.OneMilli, milli);
            Assert.NotEqual(0, milli);
            Assert.NotEqual(PlanDotSnapshot.UnknownMilli + 1, milli);

            // 唯一合法编码就是未知哨兵本身。
            Assert.Equal(PlanDotSnapshot.UnknownMilli, milli);
            Assert.True(milli < 0, $"{label} reads as a value ({milli}) although nothing was observed");
        }

        // 一个**已施加**的状态槽挂着一个未锁定的快照：状态这一层说"我知道它生效了"，
        // 但快照这一层仍然必须说"我不知道它每跳打多少"。两层不许互相冒充。
        var slot = new PlanStatusSlot
        {
            StatusId = 124,
            ExpiresAtMs = 30_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied
        };

        Assert.True(slot.Stamp.IsKnown);
        Assert.False(slot.DotSnapshot.IsLocked);
        Assert.Equal(PlanDotSnapshot.UnknownMilli, slot.DotSnapshot.DamageMultiplierMilli);
        Assert.NotEqual(PlanDotSnapshot.OneMilli, slot.DotSnapshot.DamageMultiplierMilli);

        // 锁定必须显式发生，且锁定值就是给定值——不是"锁定后仍然是 1.0"。
        var locked = PlanDotSnapshot.Unlocked;
        locked.Lock(
            lockedAtMs: 1_500,
            damageMultiplierMilli: 1_300,
            criticalHitRateMilli: 250,
            criticalHitMultiplierMilli: 1_500,
            directHitRateMilli: 300,
            directHitMultiplierMilli: 1_250,
            stamp: PlanFactStamp.Applied);
        Assert.True(locked.IsLocked);
        Assert.Equal(1_500, locked.LockedAtMs);
        Assert.Equal(1_300, locked.DamageMultiplierMilli);
        Assert.NotEqual(PlanDotSnapshot.UnknownMilli, locked.DamageMultiplierMilli);
        Assert.NotEqual(PlannerClock.UnknownMs, locked.LockedAtMs);
    }

    // 逐格检查"到期未知 ⇔ 标记不可信"，两个方向都查。
    //
    // **只检查已使用的格子。** 未使用的格子来自 `default(PlanStatusSlot)`，它的
    // `ExpiresAtMs` 是 0 而不是未知哨兵——那是"结构体零值"这个语言事实，不是某人填的默认值，
    // 而且每一个读它的地方（`IsActiveAt`、`HoldDotUntil`、`BardRewardModel` 的到期判定）
    // 都先过 `IsUsed`，所以今天没有可观测后果。把它写成断言就等于要求
    // "零值必须是哨兵"，那是另一种"用哨兵冒充全部语义"的错误。
    private static void CheckSlot(in PlanStatusSlot slot, string path, ref int checkedSlots)
    {
        checkedSlots++;

        if (!slot.IsUsed)
            return;

        var expiryUnknown = !PlannerClock.IsKnown(slot.ExpiresAtMs);
        var stampUnknown = !slot.Stamp.IsKnown;

        Assert.Equal(expiryUnknown, stampUnknown);

        if (expiryUnknown != stampUnknown)
        {
            Assert.Fail(
                $"{path}: expiry {(expiryUnknown ? "is unknown" : "is a known instant")} but the stamp says "
                + $"{(stampUnknown ? "unknown" : "known")} (ExpiresAtMs={slot.ExpiresAtMs}, Stamp={slot.Stamp})");
        }

        // 已知到期必须给出一个晚于起点的时刻：0 与负数不是"满时长"，是"立刻过期"。
        if (!expiryUnknown)
            Assert.True(slot.ExpiresAtMs > 0, $"{path}: a known expiry must be a real instant, got {slot.ExpiresAtMs}");
    }
}
