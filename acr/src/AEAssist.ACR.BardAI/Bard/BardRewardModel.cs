using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>诗人内核的收益模型：把「一段区间真正结算出多少」与「未来还值多少」从一处算出来。</summary>
/// <para>契约要求 <see cref="IPlanningKernel.RewardOfTransition"/> 同时包含被动累积（DoT）与这个动作自身的效果——只算前者会让「挂着两条 DoT 时补一发」与「什么都没挂时补一发」同价。</para>
/// <para>本类型只做「算得出就精确算，算不出就 NaN」，不做近似。契约点名禁止「还能打几下 × 单发威力」这类闭式替代量：它漏掉窗口倍率，
/// 标签会系统性低估临近窗口的状态，而 Bellman 检查偏偏会在那些状态上失败、在起点上因巧合通过。</para>
/// <para><c>HorizonScore</c> / <c>EstimateTerminalValue</c> 不许用 <c>0</c> 顶替「读不到」——<c>0</c> 的意思是「确实没有未来了」，
/// 用 0 顶替等于对每个末端都断言「战斗到此为止还值 0」，而差值恒等式仍然成立，所以没有任何可见症状（<c>docs/contracts/planner-v1.md</c>「收益与标签」）。</para>
public static class BardRewardModel
{
    /// <summary>千分比的分母。<see cref="PlanDotSnapshot"/> 里的倍率都是千分比整数。</summary>
    public const int MilliScale = 1_000;

    /// <summary>DoT 跳伤的全局相位（毫秒）：跳伤落在 <c>k × DotTickMs</c> 这些绝对时刻上，与 DoT 何时挂上无关（刷新不重置相位）。</summary>
    /// <para>世界侧由 <c>SetDotTickPhase</c> 设置，默认 0；规划状态里没有相位字段，所以这里取默认值，并把「非 0 相位」如实登记为未建模项，而不是猜一个。</para>
    public const long TickPhaseMs = 0;

    /// <summary>契约冻结的团队模板（默认那一份）；收益模型的入口都可以传一份自己的 profile，不传就是它。</summary>
    /// <para>队伍支援窗的起点跟着「起手打几发 GCD」走（<c>N × 2500</c>），而 <see cref="PlanPartyProfile.Baseline"/> 是冻结的 5 秒模板、不能改；
    /// 生产由 <c>BardPlanningKernel.PartyProfile</c> 按设置派生一份、逐入口透传——不做静态可变字段，训练器的并行 episode 会互相踩。</para>
    public static PlanPartyProfile PartyProfile => PlanPartyProfile.Baseline;

    // DoT 跳伤威力表：从生成事实里筛出「每跳威力 > 0」的状态。判「是不是 DoT」只认这一张表，不认这个状态挂在谁身上。
    private static readonly DotFact[] DotFacts = BuildDotFacts();

    private readonly record struct DotFact(uint StatusId, float PotencyPerTick);

    /// <summary>跳伤落在 <c>(fromMs, toMs]</c> 里的跳数。区间左开右闭：连续两段必须恰好把边界那一跳算一次（右边闭是世界的口径——「正好在边界到期算最后一跳」）。</summary>
    public static long CountTicksOver(long fromMs, long toMs)
    {
        if (toMs <= fromMs)
            return 0;
        var tickMs = GeneratedFacts.Gauge.DotTickMs;
        return FloorDiv(toMs + TickPhaseMs, tickMs) - FloorDiv(fromMs + TickPhaseMs, tickMs);
    }

    /// <summary>区间内被动累积的收益：已挂 DoT 在这段时间里真实跳出来的伤害。</summary>
    /// <para>逐跳精确累加（不是「跳数 × 平均倍率」）：每一跳按它自己那一刻的团队支援窗系数结算，所以跨越窗口边界的区间不会整段取一个平均值。</para>
    /// <para>未知返回 <see cref="float.NaN"/>，不返回 0、也不按 1.0 算：快照未锁定意味着「不知道这条 DoT 按多少结算」，
    /// 按 1.0 算正是被禁的乐观默认值，会让「不知道」与「知道它按原样结算」两个状态同价。</para>
    /// <para>自动攻击按 0 处理并显式登记为未建模项：<c>facts.json</c> 里既没有间隔也没有威力，凭空造一个会让收益与真实结算脱钩。</para>
    public static float PassiveValueOver(in PlannerState state, long fromMs, long toMs)
    {
        if (toMs <= fromMs)
            return 0f;

        var total = 0f;
        for (var enemyIndex = 0; enemyIndex < state.EnemyCount; enemyIndex++)
        {
            for (var statusIndex = 0; statusIndex < PlanCapacity.EnemyStatusesPerEnemy; statusIndex++)
            {
                var slot = state.Enemies[enemyIndex].Statuses[statusIndex];
                if (!slot.IsUsed)
                    continue;
                if (!TryGetDotPotency(slot.StatusId, out var tickPotency))
                    continue;

                var value = DotSlotValueOver(slot, tickPotency, fromMs, toMs);
                if (float.IsNaN(value))
                    return float.NaN;
                total += value;
            }
        }

        // 自己身上的状态不参与：诗人没有"对自己跳伤"的 DoT，把 SelfStatuses 也扫一遍
        // 反而多一个误把自身 buff 当成伤害来源的入口。
        return total;
    }

    /// <summary>一次转移的收益 = 这个动作自身的效果 + 区间内的被动累积。</summary>
    /// <para>动作自身的伤害按生效时刻（<paramref name="toMs"/>）的团队支援窗系数结算：伤害是在生效那一刻落下的，不是在这一段里均匀分布的；被动累积则逐跳各按自己那一刻算。</para>
    /// <para>等待不产生自身效果，但照样累积被动——否则「挂着 DoT 等窗口」会被算成零收益，而它恰恰是诗人在爆发窗前的标准动作。</para>
    public static float TransitionReward(
        in PlannerState before, in PlanAction action, long fromMs, long toMs, PlanPartyProfile? partyProfile = null)
    {
        var direct = action.IsWait ? 0f : DirectRewardOf(in before, action.ActionId, toMs, partyProfile);
        if (float.IsNaN(direct))
            return float.NaN;

        var passive = PassiveValueOver(before, fromMs, toMs);
        if (float.IsNaN(passive))
            return float.NaN;

        return direct + passive;
    }

    /// <summary>一次转移收益的三段拆账：自身直伤 / DoT 跳伤 / 团队支援窗增量。</summary>
    /// <para>三段互斥且穷尽——<c>Direct + Dot + Party</c> 恒等于 <see cref="TransitionReward"/> 的返回值（NaN 时一起是 NaN）。少一段、多一段、或某一段被重复折进另一段，都会当场破掉它。</para>
    /// <para>拆开才读得出「队伍那份贡献到底多大」：把 +15% 折在 <see cref="BardDamageModifiers.ProductAt"/> 的返回里，会与猛者强击、光明神混成一个数，
    /// 既不能与外部参考线对账，也不能在改团队模板时被单独复核。拆出来之后 <c>Party</c> 就是队伍那一段的绝对量。</para>
    /// <para>已知的不可分项：DoT 跳伤读的是施加那一刻锁住的快照倍率，那个数已是「自身 buff × 队伍支援」的乘积，事后无法还原队伍那一份，
    /// 所以 <c>Party</c> 只覆盖自身直伤那一段、快照里的队伍份留在 <c>Dot</c> 里——这个口径让 <c>Party</c> 系统性偏低，但它是可算的，比按比例摊派的假数诚实。</para>
    public static PlanRewardSplit TransitionRewardSplit(
        in PlannerState before, in PlanAction action, long fromMs, long toMs, PlanPartyProfile? partyProfile = null)
    {
        // 等待不是「什么都没发生」：它照样累积被动（DoT 在等待期间照跳），所以这里只把 direct 置零，passive 仍要算。
        var direct = action.IsWait ? 0f : DirectRewardOf(in before, action.ActionId, toMs, partyProfile);
        var passive = PassiveValueOver(before, fromMs, toMs);
        if (float.IsNaN(direct) || float.IsNaN(passive))
            return new PlanRewardSplit(float.NaN, float.NaN, float.NaN);

        if (direct <= 0f)
            return new PlanRewardSplit(0f, passive, 0f);

        // 队伍那份从直伤里剥出来而不是另外加一遍：`DirectRewardOf` 已经把 `PartyProfile.PlayerDamageFactorAt` 乘进去了，再单列一份就是双算。
        // 用同一个乘区反解，所以三段之和逐位回到 `TransitionReward`。
        var partyFactor = (partyProfile ?? PartyProfile).PlayerDamageFactorAt(toMs);
        var party = partyFactor > 0f ? direct * (partyFactor - 1f) / partyFactor : 0f;
        return new PlanRewardSplit(direct - party, passive, party);
    }

    /// <summary>搜索区间剩余部分的收益（<see cref="IPlanningKernel.HorizonScore"/>）。</summary>
    /// <para>只有一种情形是精确算得出的：区间已经走完（<c>NowMs &gt;= horizonMs</c>），于是「剩余部分」是空区间、收益恰好是 0——那不是占位，那是读数。
    /// 其余情形里真实收益取决于还没做的决策，而本函数拿到的是一个状态、不是一棵搜索树；用一个「看起来单调」的闭式量去填就是契约点名禁止的替代量。</para>
    public static float HorizonScore(in PlannerState state, long horizonMs) =>
        // 剩余区间里「已经挂上的」那部分收益是可算的（DoT 跳数由到期时刻与相位定死），只有「还没做决策才产生」的那部分不可算。
        // 全判 NaN 会连前一部分一起丢掉，后果比「少一项」更重：`PlanOracle` 只在末端可评分时收答案（可评分 ⟺ `NowMs == horizon`），
        // 于是战斗在视界之前结束时教师交不出任何方案，而「剩余战斗时间 < 规划视界」在真机上是常态。
        // 所以只补 PassiveValueOver；区间走完时 from == to，它自然返回 0，不必特判。「未来动作能赚多少」仍然不填——那确实是不算的部分。
        state.NowMs >= horizonMs
            ? 0f
            : PassiveValueOver(state, state.NowMs, horizonMs);

    /// <summary>视界截断补偿 <c>V(状态, 剩余环境与契约)</c>（<see cref="IPlanningKernel.EstimateTerminalValue"/>）。</summary>
    /// <para>只有「确实没有未来」时才返回 0：战斗已结束、已越过已知的战斗终点、玩家已死。这三种情形下 <c>0</c> 是精确的读数。</para>
    /// <para>其余情形一律 <see cref="float.NaN"/>：精确的 <c>V</c> 等于把这个状态到战斗终点的整个 MDP 解出来。不许退化成「剩余 DoT 跳伤之和」或「剩余支援窗 × 还能打几下」——
    /// 那些替代量漏掉未来动作、爆发窗与资源，会让标签系统性低估，而差值恒等式仍然成立，于是错标签看不出来。</para>
    /// <para>已挂 DoT 的剩余跳与剩余支援窗没被丢掉：它们是 <see cref="PassiveValueOver"/> 的输入，通过 <see cref="TransitionReward"/> 逐段结算进 <c>CumulativeReward</c>；
    /// 再算一遍塞进 <c>TerminalValue</c> 就是重复计算存量。</para>
    public static float TerminalValue(in PlannerState state, long horizonMs)
    {
        // 战斗显式结束了。
        if (state.IsCombatEnded)
            return 0f;

        // 越过了已知的战斗终点。
        if (PlannerClock.IsKnown(state.CombatEndMs) && state.NowMs >= state.CombatEndMs)
            return 0f;

        // 死了就再也打不出伤害。
        if (state.IsDead)
            return 0f;

        return float.NaN;
    }

    // 动作自身在某个生效时刻的伤害：威力 × 段数 × 档位 × 自身增伤 × 绝对期望系数 × 团队支援窗系数。
    // 动作不在事实表里时没有伤害（0 是读数：这个 id 不产生伤害），不是 NaN。
    // 段数要乘进来：`spec.Potency` 是「一段」的威力。纷乱箭让下一发单体武器技能打 3 段（`BardHitScalings`），
    // 少了这一乘，「打纷乱箭再打辉煌箭」与「直接打辉煌箭」在搜索眼里同价甚至更差，于是搜索永远不排这一对。
    // 档位也要算进来（`BardPotencyScalings`）：绝峰箭按灵魂之声线性取档、完美音调按诗心、返场余音按尾声种类数、影噬箭/百首龙牙箭在纷乱箭下变 300/220。
    // 自身增伤同样要算（`BardDamageModifiers`）：少了这一层，爆发窗内的一次转移与窗外同价，而推进边会结算被动 ⇒ 搜索偏爱「先推进再看」。
    // 发动率也要算（`BardRateModifiers`）：战斗之声 141、放歌 2216、军神 2218 改的是判定概率而不是伤害倍率，少了这一层 118（威力 0）在搜索眼里恰好值 0 分。
    // 段数、档位、增伤、概率是四件不同的事，依次相乘。
    public static float DirectRewardOf(
        in PlannerState state, int actionId, long effectiveAtMs, PlanPartyProfile? partyProfile = null)
    {
        var spec = BardKernelActionTable.Find(actionId);
        if (spec is null)
            return 0f;
        if (spec.Potency <= 0f)
            return 0f;

        var potency = BardPotencyScalings.PotencyOf(in state, actionId, spec.Potency);
        var hits = BardHitScalings.HitsOf(in state, actionId);
        var buffs = BardDamageModifiers.ProductAt(in state, effectiveAtMs);
        // 绝对期望系数，不是「相对无增益时刻的倍数」：世界侧每一发都乘了裸装那 1.02（5% × 1.4），约掉它等于让规划器的伤害尺度与世界差 2%，
        // 而 DoT 快照按绝对口径走 ⇒「直伤 vs DoT」的相对权重被悄悄扭掉。
        var rates = BardRateModifiers.ExpectedFactorAt(in state, effectiveAtMs);
        return potency * hits * buffs * rates * (partyProfile ?? PartyProfile).PlayerDamageFactorAt(effectiveAtMs);
    }

    // 一条 DoT 在一段区间里跳出来的总伤害。任何一个数读不到就是 NaN（不是 0、不是按 1.0 算）。
    // 每跳只读快照，不读当下的团队支援窗相位：再乘一次 `PartyProfile.PlayerDamageFactorAt(TickAtMs(tick))` 会与快照里已锁住的 1.15 叠加，
    // 窗口内挂的 DoT 被算成 1.15 × 1.15 = 1.32。世界侧只有一处：`RuntimeFor` 在施加那一刻把含 `PartySupportMultiplier` 的倍率拍进 `SnapshotMultiplier`。
    public static float DotSlotValueOver(in PlanStatusSlot slot, float tickPotency, long fromMs, long toMs)
    {
        if (!TryResolveTickWindow(slot, fromMs, toMs, out var firstTick, out var lastTick, out var multiplier))
            return float.NaN;

        if (lastTick < firstTick)
            return 0f;

        // 快照里的发动率也要算：战斗之声挂着时挂上去的 DoT，buff 到期之后每跳仍按 20% 直击结算（世界侧锁的是完整暴击/直击率）。
        // 读不到发动率时不按 0 或 1 兜底——那是一个会被当成读数的默认值；`UnknownMilli` ⇒ 整条收益未知。
        var expected = ExpectedFactorOf(in slot);
        if (float.IsNaN(expected))
            return float.NaN;

        var total = 0f;
        for (var tick = firstTick; tick <= lastTick; tick++)
            total += tickPotency * multiplier * expected;

        return total;
    }

    // 一条快照锁定的 (暴击率, 直击率) 折算成期望系数，与世界侧同形。任一发动率是 `UnknownMilli` ⇒ NaN（按 1.0 兜底会让「不知道」与「我知道它不暴击」同价）。
    public static float ExpectedFactorOf(in PlanStatusSlot slot)
    {
        var snapshot = slot.DotSnapshot;
        var criticalRateMilli = snapshot.CriticalHitRateMilli;
        var criticalMultiplierMilli = snapshot.CriticalHitMultiplierMilli;
        var directRateMilli = snapshot.DirectHitRateMilli;
        var directMultiplierMilli = snapshot.DirectHitMultiplierMilli;

        if (criticalRateMilli == PlanDotSnapshot.UnknownMilli
            || criticalMultiplierMilli == PlanDotSnapshot.UnknownMilli
            || directRateMilli == PlanDotSnapshot.UnknownMilli
            || directMultiplierMilli == PlanDotSnapshot.UnknownMilli)
            return float.NaN;

        var criticalRate = criticalRateMilli / (float)MilliScale;
        var criticalMultiplier = criticalMultiplierMilli / (float)MilliScale;
        var directRate = directRateMilli / (float)MilliScale;
        var directMultiplier = directMultiplierMilli / (float)MilliScale;

        return (1f + (criticalRate * (criticalMultiplier - 1f)))
               * (1f + (directRate * (directMultiplier - 1f)));
    }

    /// <summary>一条 DoT 在 <c>[fromMs, toMs]</c> 里落几跳、每跳按多少倍率结算。</summary>
    /// <para>只在这里定义一次：否则收益合计与逐跳事件会各算一遍边界，「事件加起来不等于收益」这种对不上只能靠人肉发现。
    /// 返回 <c>false</c> 表示这条状态读不出（未知到期、未锁快照），调用方必须把它当「不知道」，不是按 1.0 算。</para>
    public static bool TryResolveTickWindow(
        in PlanStatusSlot slot,
        long fromMs,
        long toMs,
        out long firstTick,
        out long lastTick,
        out float multiplier)
    {
        firstTick = 0;
        lastTick = -1;
        multiplier = 0f;

        // 到期时刻未知 ⇒ 还剩几跳未知。
        if (!slot.HasKnownExpiry)
            return false;

        var snapshot = slot.DotSnapshot;

        // 倍率读不到 ⇒「我不知道它按多少结算」，不能按 1.0 兜底。这一条同时挡住「从未锁定」与「锁定了但面板那一刻读不到」两种状态，
        // 而 `PlanDotSnapshot.DamageMultiplierMilli` 自己就会把未锁定掩成 `UnknownMilli`，所以不另写 `IsLocked` 判据——写了也永远走不到第二条。
        var multiplierMilli = snapshot.DamageMultiplierMilli;
        if (multiplierMilli == PlanDotSnapshot.UnknownMilli)
            return false;

        multiplier = multiplierMilli / (float)MilliScale;

        // DoT 不能在挂上之前跳；也不会在到期之后跳。
        var begin = Math.Max(fromMs, snapshot.LockedAtMs);
        var end = Math.Min(toMs, slot.ExpiresAtMs);
        if (end <= begin)
            return true;

        var tickMs = GeneratedFacts.Gauge.DotTickMs;
        firstTick = FloorDiv(begin + TickPhaseMs, tickMs) + 1;
        lastTick = FloorDiv(end + TickPhaseMs, tickMs);
        return true;
    }

    /// <summary>第 <paramref name="tick"/> 跳落在哪一刻（DoT 相位全局，刷新不重置）。</summary>
    public static long TickAtMs(long tick) => (tick * GeneratedFacts.Gauge.DotTickMs) - TickPhaseMs;

    /// <summary>一条 DoT 的每跳威力；不是 DoT 状态返回 <c>false</c>（判据只认 <c>DotFacts</c>：每跳威力为 0 的状态不算 DoT）。</summary>
    public static bool TryGetDotPotency(uint statusId, out float potency)
    {
        var low = 0;
        var high = DotFacts.Length - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            var middleId = DotFacts[middle].StatusId;
            if (middleId == statusId)
            {
                potency = DotFacts[middle].PotencyPerTick;
                return true;
            }

            if (middleId < statusId)
                low = middle + 1;
            else
                high = middle - 1;
        }

        potency = 0f;
        return false;
    }

    private static DotFact[] BuildDotFacts()
    {
        var facts = new List<DotFact>();
        foreach (var status in GeneratedFacts.Statuses)
        {
            if (status.PotencyPerTick > 0f)
                facts.Add(new DotFact(status.Id, status.PotencyPerTick));
        }

        var array = facts.ToArray();
        Array.Sort(array, static (left, right) => left.StatusId.CompareTo(right.StatusId));
        return array;
    }

    // 向下取整的整数除法：C# 的 `/` 对负数是向零截断，相位偏移后可能落到负数上。
    private static long FloorDiv(long value, long divisor)
    {
        var quotient = value / divisor;
        if ((value % divisor != 0) && ((value < 0) != (divisor < 0)))
            quotient--;
        return quotient;
    }
}
