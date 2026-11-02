namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **定序特征表**：把 <see cref="PlannerState"/> 写成一行固定长度、固定顺序的浮点数，
/// 外加一份**平行的"知道 / 不知道"掩码**。
///
/// <para>
/// 契约 <c>planner-v1.md</c> §7.2 的要求有四条被这里强制：
/// </para>
/// <list type="number">
/// <item><description><b>特征名/顺序/维度/单位与正常范围固定</b>——<see cref="Count"/> 是常量，
/// 每个下标都有名字（<see cref="OffsetRemainingMs"/> 之类），改顺序就是改语义，
/// 而不只是"重组一个数组"。</description></item>
/// <item><description><b>未知 mask 与数值分开，禁止 NaN 进入网络</b>——
/// 本类型**永远不写 `NaN`**：读不到的量写 0，同时把对应掩码位置 1。
/// 把"读不到"编码成 `NaN` 会让第一层矩阵乘法把整行污染成 `NaN`，
/// 而症状是"模型输出恒为 NaN"，不是"某个特征缺失"。</description></item>
/// <item><description><b>多目标槽排序稳定且不依赖 report/actor 原始编号</b>——
/// 目标按 <see cref="PlanTargetId.LifecycleOrdinal"/>（本仓自己的生命周期身份）排，
/// **不按 <see cref="PlanTargetId.ObjectId"/>**。报告/游戏分配的编号会在重登、
/// 换场、重新进场时变，用它排序会让同一场战斗的两个阶段得到不同的特征行。</description></item>
/// <item><description><b>超过容量要有明确的策略与截断标志</b>——不是静默取前 N 个：
/// <see cref="FlagEnemiesTruncated"/> / <see cref="FlagSelfStatusesTruncated"/>
/// 两个掩码位把"还有更多、但没进这行"这件事写进同一份向量。</description></item>
/// </list>
/// <para>
/// <b>为什么是手写的定序表而不是反射/字典。</b> 每帧都要算一次，一次反射就比整个前向传播贵；
/// 更要紧的是<b>顺序必须被钉死</b>：字典的枚举顺序在 .NET 里是实现细节，
/// 一次运行内的稳定性不等于跨版本的稳定性，而权重是按顺序睡的。
/// </para>
/// <para>
/// **单位**：时间一律毫秒（`long` 转 `float`），生命/资源一律原始整数，
/// 百分比一律 0–100，距离一律毫央里（`milli-yalms`）。所有量都**不做归一化**——
/// 归一化统计是训练产物的一部分（见 <c>PlanModelBundle</c>），不是特征表的职责：
/// 同一个状态必须永远给出同一行原始值，否则"用训练集统计归一"这句话就没有落点。
/// </para>
/// </summary>
public static class PlanFeatures
{
    /// <summary>目标槽上限。超过这个数在 <see cref="FlagEnemiesTruncated"/> 里报。</summary>
    public const int EnemySlots = 4;

    /// <summary>自身状态槽上限。超过这个数在 <see cref="FlagSelfStatusesTruncated"/> 里报。</summary>
    public const int SelfStatusSlots = 6;

    // ── 头部：把一整行切成"总览 + 目标槽 + 自身状态槽"三段。 ──

    /// <summary>总览段的下标（从 0 开始）。</summary>
    public const int OffsetSummary = 0;

    /// <summary>总览段的条数。</summary>
    public const int SummaryCount = 32;

    /// <summary>目标槽段的下标。</summary>
    public const int OffsetEnemies = OffsetSummary + SummaryCount;

    /// <summary>每个目标槽的条数：HP 比例、状态条数、可打性、无敌、距离、剩余寿命。</summary>
    public const int EnemyStride = 6;

    /// <summary>目标槽段的条数。</summary>
    public const int EnemySectionCount = EnemySlots * EnemyStride;

    /// <summary>自身状态槽段的下标。</summary>
    public const int OffsetSelfStatuses = OffsetEnemies + EnemySectionCount;

    /// <summary>每个自身状态槽的条数：剩余时间、层数。</summary>
    public const int SelfStatusStride = 2;

    /// <summary>自身状态槽段的条数。</summary>
    public const int SelfStatusSectionCount = SelfStatusSlots * SelfStatusStride;

    /// <summary>特征总条数。</summary>
    public const int Count = OffsetSelfStatuses + SelfStatusSectionCount;

    /// <summary>掩码需要的字节数（一位一特征）。</summary>
    public const int MaskBytes = (Count + 7) / 8;

    /// <summary>
    /// **特征行往后看的固定跨度**（毫秒）= 15 个 GCD 槽 = 37 500。
    ///
    /// <para>
    /// <see cref="OffsetRemainingMs"/> 这个下标**必须**是它，而不是"本段搜索的视界"。
    /// 两者在训练期会悄悄分叉：搜索视界是工程参数（课程六格 600…20 000，为了在节点预算内
    /// 自证最优而故意压小），而"还能打多久"是局面事实。用搜索视界写这一维等于把
    /// "我的搜索框多大"当成特征喂给网络，而生产侧根本没有"搜索框"这个概念。
    /// </para>
    /// <para>
    /// <b>实测的后果。</b>2026-11-02：训练侧写 `<c>NowMs + step.HorizonMs</c>`，
    /// 这一维在全部 265 个样本里只有六个取值；生产侧传 `<c>NowMs + 37 500</c>`
    /// （`BardPlannerBridge.EventHorizonMs`），**完全落在训练分布外**。模型因此在这一维上
    /// 拟合出虚假的负相关（剩余 4 000 → 估值 117 490，剩余 37 500 → 117 392），
    /// 而 <c>PlanDeadlineSearch.RankOf</c> 用 <c>V(next) − V(start)</c> 做最大化排序，
    /// 于是"让时间前进"被读成"价值更高" ⇒ 方案首步全是 `Wait` ⇒ 两条 lane 都不出手。
    /// 读数：装模型的臂五个种子全部 `gcd=0`；把模型换成常数 0 的对照臂 `gcd=53/56`。
    /// </para>
    /// <para>
    /// 两侧现在用同一个常量（`BardPlannerBridge.EventHorizonMs` 也改成引用它），
    /// 于是"从此刻起往后看多久"这件事逐位相同。改这个值等于改特征语义，
    /// 会让已有产物全部对不上，所以它是常量而不是参数。
    /// </para>
    /// <para>
    /// 写成字面量而不是 `15 * BardJobFacts.GcdSlotMs`：本类型被多个工程以
    /// <c>&lt;Compile Include&gt;</c> 链进来，其中几个同时嵌入一份事实表源码，
    /// 引用它会撞 CS0433（双程序集歧义）。注释里写明它的来源与推导即可。
    /// </para>
    /// </summary>
    public const int LookAheadMs = 37_500;

    // ── 总览段：每个下标的含义。下标本身常量，避免"第 7 个是什么"这种问题。 ──

    /// <summary>
    /// 距视界还有多少毫秒。**写进去的视界必须是 <see cref="LookAheadMs"/>**，
    /// 不是本段搜索的视界——理由见 <see cref="LookAheadMs"/> 的注释。
    /// </summary>
    public const int OffsetRemainingMs = 0;

    /// <summary>GCD 剩余毫秒。</summary>
    public const int OffsetGcdRemainingMs = 1;

    /// <summary>GCD 时长毫秒。</summary>
    public const int OffsetGcdDurationMs = 2;

    /// <summary>动画锁剩余毫秒。</summary>
    public const int OffsetAnimationLockRemainingMs = 3;

    /// <summary>读条剩余毫秒。</summary>
    public const int OffsetCastRemainingMs = 4;

    /// <summary>是否在读条（1/0）。</summary>
    public const int OffsetCastPresent = 5;

    /// <summary>自身 HP 比例（0–1）。</summary>
    public const int OffsetHpFraction = 6;

    /// <summary>MP。</summary>
    public const int OffsetMp = 7;

    /// <summary>主资源（量谱里那个 <see cref="PlannerState.Resource"/>）。</summary>
    public const int OffsetResource = 8;

    /// <summary>自身状态条数。</summary>
    public const int OffsetSelfStatusCount = 9;

    /// <summary>敌人槽数。</summary>
    public const int OffsetEnemyCount = 10;

    /// <summary>可打的敌人槽数。</summary>
    public const int OffsetTargetableEnemyCount = 11;

    /// <summary>在途动作条数。</summary>
    public const int OffsetInFlightCount = 12;

    /// <summary>未结算（已提交未确认）条数。</summary>
    public const int OffsetUnsettledCount = 13;

    /// <summary>义务条数。</summary>
    public const int OffsetObligationCount = 14;

    /// <summary>当前仍未完成的义务条数。</summary>
    public const int OffsetOutstandingObligationCount = 15;

    /// <summary>已经错过的义务条数。</summary>
    public const int OffsetMissedObligationCount = 16;

    /// <summary>量谱槽数。</summary>
    public const int OffsetGaugeSlotCount = 17;

    /// <summary>复唱组条数。</summary>
    public const int OffsetRecastGroupCount = 18;

    /// <summary>阶段号。</summary>
    public const int OffsetPhase = 19;

    /// <summary>连击步数。</summary>
    public const int OffsetComboStep = 20;

    /// <summary>连击剩余毫秒。</summary>
    public const int OffsetComboRemainingMs = 21;

    /// <summary>减伤百分比（0–100）。</summary>
    public const int OffsetMitigationPercent = 22;

    /// <summary>护盾百分比（0–100）。</summary>
    public const int OffsetShieldPercent = 23;

    /// <summary>是否免疫（1/0）。</summary>
    public const int OffsetIsImmune = 24;

    /// <summary>是否死亡（1/0）。</summary>
    public const int OffsetIsDead = 25;

    /// <summary>是否被动作锁住（1/0）。</summary>
    public const int OffsetIsActionLocked = 26;

    /// <summary>距战斗终点还有多少毫秒。</summary>
    public const int OffsetCombatRemainingMs = 27;

    /// <summary>目标槽是否被截断（1/0）。**不截断就是 0，不是"不知道"**。</summary>
    public const int OffsetEnemiesTruncated = 28;

    /// <summary>自身状态槽是否被截断（1/0）。</summary>
    public const int OffsetSelfStatusesTruncated = 29;

    /// <summary>是否已结束战斗（1/0）。</summary>
    public const int OffsetIsCombatEnded = 30;

    /// <summary>动作使用记录的条数（`ActionUseCounts`）。</summary>
    public const int OffsetActionUseCount = 31;

    // ── 掩码位（"这个值是真的读到了，还是写进去的 0"）。 ──

    /// <summary>读不到的量：GCD 剩余未知。</summary>
    public const int FlagGcdRemainingUnknown = 1;

    /// <summary>读不到的量：动画锁未知。</summary>
    public const int FlagAnimationLockUnknown = 2;

    /// <summary>读不到的量：战斗终点未知。</summary>
    public const int FlagCombatEndUnknown = 3;

    /// <summary>读不到的量：HP 上限未知（于是比例写 0）。</summary>
    public const int FlagHpUnknown = 4;

    /// <summary>目标槽被截断（不是"没有目标"）。</summary>
    public const int FlagEnemiesTruncated = 5;

    /// <summary>自身状态槽被截断。</summary>
    public const int FlagSelfStatusesTruncated = 6;

    /// <summary>读不到的量：某个目标槽的 HP 未知。</summary>
    public const int FlagEnemyHpUnknown = 7;

    /// <summary>读不到的量：某个目标槽的剩余寿命未知。</summary>
    public const int FlagEnemyLifeUnknown = 8;

    /// <summary>读不到的量：某个自身状态槽的到期时刻未知。</summary>
    public const int FlagSelfStatusExpiryUnknown = 9;

    /// <summary>视界未知（于是"距视界还有多少"写 0）。</summary>
    public const int FlagHorizonUnknown = 10;

    /// <summary>
    /// 把状态写进 <paramref name="destination"/>（长度必须等于 <see cref="Count"/>），
    /// 并把掩码清零后按位设置。
    ///
    /// <para>
    /// 掩码**由本方法自己清零**：调用方复用同一个数组时，上一次的运行留下的位
    /// 会让"这一次读得到"变成"上一次读不到"，而那种污染只在特定序列下出现。
    /// </para>
    /// </summary>
    public static void Write(in PlannerState state, long horizonMs, Span<float> destination, Span<byte> mask)
    {
        if (destination.Length != Count)
            throw new ArgumentOutOfRangeException(nameof(destination), destination.Length, $"the feature row is exactly {Count} wide");
        if (mask.Length != MaskBytes)
            throw new ArgumentOutOfRangeException(nameof(mask), mask.Length, $"the feature mask is exactly {MaskBytes} bytes");

        destination.Clear();
        mask.Clear();

        var nowMs = state.NowMs;

        // 视界：未知时写 0 并置位——"还有 0 毫秒"与"不知道还有多少"是两件事。
        if (PlannerClock.IsKnown(horizonMs))
            destination[OffsetRemainingMs] = horizonMs > nowMs ? horizonMs - nowMs : 0;
        else
            Set(mask, FlagHorizonUnknown);

        if (state.GcdRemainingUnknown)
            Set(mask, FlagGcdRemainingUnknown);
        else
            destination[OffsetGcdRemainingMs] = state.GcdRemainingMs;

        destination[OffsetGcdDurationMs] = state.GcdDurationMs;

        if (state.AnimationLockUnknown)
            Set(mask, FlagAnimationLockUnknown);
        else
            destination[OffsetAnimationLockRemainingMs] = state.AnimationLockRemainingMs;

        destination[OffsetCastRemainingMs] = state.CastRemainingMs;
        destination[OffsetCastPresent] = state.CastActionId != 0 ? 1 : 0;

        if (state.MaxHp > 0)
            destination[OffsetHpFraction] = (float)state.Hp / state.MaxHp;
        else
            Set(mask, FlagHpUnknown);

        destination[OffsetMp] = state.Mp;
        destination[OffsetResource] = state.Resource;
        destination[OffsetSelfStatusCount] = state.SelfStatusCount;
        destination[OffsetEnemyCount] = state.EnemyCount;

        var targetable = 0;
        for (var index = 0; index < state.EnemyCount && index < PlanCapacity.Enemies; index++)
        {
            if (state.Enemies[index].IsActionable)
                targetable++;
        }

        destination[OffsetTargetableEnemyCount] = targetable;

        destination[OffsetInFlightCount] = state.InFlightCount;
        destination[OffsetUnsettledCount] = state.UnsettledCount;
        destination[OffsetObligationCount] = state.ObligationCount;
        destination[OffsetOutstandingObligationCount] = state.OutstandingObligationCount(nowMs);
        destination[OffsetMissedObligationCount] = state.MissedObligationCount;
        destination[OffsetGaugeSlotCount] = state.GaugeSlotCount;
        destination[OffsetRecastGroupCount] = state.RecastGroupCount;
        destination[OffsetPhase] = state.Phase;
        destination[OffsetComboStep] = state.ComboStep;
        destination[OffsetComboRemainingMs] = state.ComboRemainingMs;
        destination[OffsetMitigationPercent] = state.MitigationPercent;
        destination[OffsetShieldPercent] = state.ShieldPercent;
        destination[OffsetIsImmune] = state.IsImmune ? 1 : 0;
        destination[OffsetIsDead] = state.IsDead ? 1 : 0;
        destination[OffsetIsActionLocked] = state.IsActionLocked ? 1 : 0;
        destination[OffsetIsCombatEnded] = state.IsCombatEnded ? 1 : 0;
        destination[OffsetActionUseCount] = state.ActionUseCount;

        if (PlannerClock.IsKnown(state.CombatEndMs))
            destination[OffsetCombatRemainingMs] = state.CombatEndMs > nowMs ? state.CombatEndMs - nowMs : 0;
        else
            Set(mask, FlagCombatEndUnknown);

        WriteEnemySlots(state, destination, mask, nowMs);
        WriteSelfStatusSlots(state, destination, mask, nowMs);
    }

    // 目标槽：按生命周期序数排序后取前 EnemySlots 个。
    private static void WriteEnemySlots(in PlannerState state, Span<float> destination, Span<byte> mask, long nowMs)
    {
        Span<int> order = stackalloc int[PlanCapacity.Enemies];
        var used = 0;
        for (var index = 0; index < state.EnemyCount && index < PlanCapacity.Enemies; index++)
        {
            if (state.Enemies[index].IsUsed)
                order[used++] = index;
        }

        // 插入排序：最多 4 个元素，而且它**必须稳定**——同序数的两个槽
        // 只有在身份完全相同时才出现，那条路径上顺序无关紧要。
        for (var index = 1; index < used; index++)
        {
            var slot = order[index];
            var ordinal = state.Enemies[slot].Identity.LifecycleOrdinal;
            var probe = index - 1;
            while (probe >= 0 && state.Enemies[order[probe]].Identity.LifecycleOrdinal > ordinal)
            {
                order[probe + 1] = order[probe];
                probe--;
            }

            order[probe + 1] = slot;
        }

        if (used > EnemySlots)
        {
            Set(mask, FlagEnemiesTruncated);
            used = EnemySlots;
        }

        destination[OffsetEnemiesTruncated] = (mask[FlagEnemiesTruncated >> 3] & (1 << (FlagEnemiesTruncated & 7))) != 0 ? 1 : 0;

        for (var index = 0; index < used; index++)
        {
            var enemy = state.Enemies[order[index]];
            var offset = OffsetEnemies + index * EnemyStride;

            if (enemy.HasKnownHp && enemy.MaxHp > 0)
                destination[offset] = (float)enemy.Hp / enemy.MaxHp;
            else
                Set(mask, FlagEnemyHpUnknown);

            var statuses = 0;
            for (var status = 0; status < PlanCapacity.EnemyStatusesPerEnemy; status++)
            {
                if (enemy.Statuses[status].IsUsed)
                    statuses++;
            }

            destination[offset + 1] = statuses;
            destination[offset + 2] = enemy.IsActionable ? 1 : 0;
            destination[offset + 3] = enemy.IsInvulnerable ? 1 : 0;
            destination[offset + 4] = enemy.DistanceMilliYalms;

            // 剩余寿命：只有声明过可打窗口才读得到。**不拿血量推**——那是另一个量。
            var remaining = RemainingTargetableMs(state, enemy.Identity, nowMs);
            if (remaining.HasValue)
                destination[offset + 5] = remaining.Value;
            else
                Set(mask, FlagEnemyLifeUnknown);
        }
    }

    // 目标槽的剩余可打时间：走状态自己的声明窗口，读不到返回 null。
    private static long? RemainingTargetableMs(in PlannerState state, PlanTargetId identity, long nowMs)
    {
        var inside = state.IsInsideDeclaredTargetableWindow(nowMs, identity);
        if (inside is null)
            return null;
        // 只回答"现在在不在窗内"不够：要在窗内还要知道窗什么时候关。
        // 声明的窗口在义务表里，按主体找。
        for (var index = 0; index < state.ObligationCount && index < PlanCapacity.Obligations; index++)
        {
            var slot = state.Obligations[index];
            if (!slot.IsUsed || slot.Kind != PlanConstraintKind.TargetObligation)
                continue;
            if (slot.StartMs > nowMs || slot.EndMs <= nowMs)
                continue;
            return slot.EndMs - nowMs;
        }

        return inside.Value ? 0 : null;
    }

    // 自身状态槽：按剩余时间降序（最要紧的先占槽），同剩余按 statusId 升序保证确定性。
    private static void WriteSelfStatusSlots(in PlannerState state, Span<float> destination, Span<byte> mask, long nowMs)
    {
        Span<int> order = stackalloc int[PlanCapacity.SelfStatuses];
        var used = 0;
        for (var index = 0; index < state.SelfStatusCount && index < PlanCapacity.SelfStatuses; index++)
        {
            if (state.SelfStatuses[index].IsUsed && state.SelfStatuses[index].IsActiveAt(nowMs))
                order[used++] = index;
        }

        // 选择排序：条数受 PlanCapacity.SelfStatuses 限制，且必须确定性。
        for (var index = 0; index < used; index++)
        {
            var best = index;
            for (var probe = index + 1; probe < used; probe++)
            {
                var left = state.SelfStatuses[order[probe]];
                var right = state.SelfStatuses[order[best]];
                var leftRemaining = left.RemainingAtMs(nowMs);
                var rightRemaining = right.RemainingAtMs(nowMs);
                if (leftRemaining > rightRemaining
                    || (leftRemaining == rightRemaining && left.StatusId < right.StatusId))
                {
                    best = probe;
                }
            }

            if (best != index)
                (order[index], order[best]) = (order[best], order[index]);
        }

        if (used > SelfStatusSlots)
        {
            Set(mask, FlagSelfStatusesTruncated);
            used = SelfStatusSlots;
        }

        destination[OffsetSelfStatusesTruncated] =
            (mask[FlagSelfStatusesTruncated >> 3] & (1 << (FlagSelfStatusesTruncated & 7))) != 0 ? 1 : 0;

        for (var index = 0; index < used; index++)
        {
            var status = state.SelfStatuses[order[index]];
            var offset = OffsetSelfStatuses + index * SelfStatusStride;
            if (status.HasKnownExpiry)
                destination[offset] = status.RemainingAtMs(nowMs);
            else
                Set(mask, FlagSelfStatusExpiryUnknown);
            destination[offset + 1] = status.Stacks;
        }
    }

    /// <summary>某个掩码位是否被置上（供训练侧读"这一行缺了什么"）。</summary>
    public static bool IsSet(ReadOnlySpan<byte> mask, int flag) =>
        (mask[flag >> 3] & (1 << (flag & 7))) != 0;

    // 置位。
    private static void Set(Span<byte> mask, int flag) => mask[flag >> 3] |= (byte)(1 << (flag & 7));
}
