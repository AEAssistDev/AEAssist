using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 诗人内核的收益模型：把"一段区间真正结算出多少"与"未来还值多少"从一处算出来。
///
/// <para>
/// 它补的是两个**硬违规**，而且两个都属于"读数看起来完全正常"的那一类：
/// </para>
/// <list type="bullet">
/// <item><description><b>区间收益只算了这一发自己的威力。</b>契约要求
/// <see cref="IPlanningKernel.RewardOfTransition"/> "同时包含被动累积（DoT/自动攻击）与这个动作自身的效果"。
/// 只算前者会让"挂着两条 DoT 时补一发"与"什么都没挂时补一发"同价，于是搜索学不到"补 DoT 是投资"。</description></item>
/// <item><description><b><c>HorizonScore</c> / <c>EstimateTerminalValue</c> 恒返回 0。</b>
/// 契约与 <see cref="IPlanningKernel"/> 的文档都写着"读不到时返回 <c>NaN</c>，<b>不许</b>用 <c>0</c> 顶替"
/// ——<c>0</c> 的意思是"确实没有未来了"。用 0 顶替等于对每个末端都断言"战斗到此为止还值 0"，
/// 而 <c>Score = CumulativeReward + 0 + 0</c> 仍然自洽、差值恒等式仍然成立，
/// 所以它**没有任何可见症状**：策略会被安静地训练到低估爆发窗的方向
/// （<c>docs/contracts/planner-v1.md</c> "收益与标签"）。</description></item>
/// </list>
/// <para>
/// <b>本类型只做"算得出就精确算，算不出就 NaN"，不做近似。</b>契约点名禁止"还能打几下 × 单发威力"
/// 这类闭式替代量：它把窗口倍率整段漏掉，于是标签系统性低估临近窗口的状态，
/// 而 Bellman 检查偏偏会在那些状态上失败、在起点上因巧合通过。
/// </para>
/// </summary>
public static class BardRewardModel
{
    /// <summary>千分比的分母。<see cref="PlanDotSnapshot"/> 里的倍率都是千分比整数。</summary>
    public const int MilliScale = 1_000;

    /// <summary>
    /// DoT 跳伤的**全局相位**（毫秒）。世界侧由 <c>SetDotTickPhase</c> 设置，默认 0；
    /// 规划状态里**没有**相位字段（见 <see cref="PlannerState"/> 的字段清单），
    /// 所以这里取世界的默认值，并把"非 0 相位"如实登记为未建模项，而不是猜一个。
    ///
    /// <para>
    /// 相位为 0 的含义是：跳伤落在 <c>k × DotTickMs</c> 这些绝对时刻上，与 DoT 何时挂上**无关**——
    /// 这正是世界的口径（刷新不重置相位，"2.9 秒时补的 DoT 在 3.0 秒就跳第一跳"）。
    /// 按"从施加起算 3 秒"去数跳数是错的，那会让 45 秒的 DoT 数出 15 跳而不是 14～15 跳。
    /// </para>
    /// </summary>
    public const long TickPhaseMs = 0;

    /// <summary>
    /// 契约冻结的团队模板（<b>默认</b>那一份）。收益模型的入口都可以传一份自己的 profile；不传就是它。
    ///
    /// <para>
    /// 为什么要能传：队伍支援窗的起点跟着"起手打几发 GCD"走（`N × 2500`），而
    /// <see cref="PlanPartyProfile.Baseline"/> 是契约冻结的 5 秒模板，不能改。生产由
    /// <c>BardPlanningKernel.PartyProfile</c> 按设置派生一份、逐入口透传——**不做静态可变字段**，
    /// 训练器的并行 episode 会互相踩。
    /// </para>
    /// </summary>
    public static PlanPartyProfile PartyProfile => PlanPartyProfile.Baseline;

    // DoT 跳伤威力表：从生成事实里筛出"每跳威力 > 0"的状态。
    // 判"是不是 DoT"只认这一张表，不认这个状态挂在谁身上：一个状态每跳威力为 0 就不是 DoT，
    // 于是它的快照未锁定也**不会**把整段收益污染成 NaN。
    private static readonly DotFact[] DotFacts = BuildDotFacts();

    private readonly record struct DotFact(uint StatusId, float PotencyPerTick);

    /// <summary>
    /// 跳伤落在 <c>(fromMs, toMs]</c> 里的跳数。
    ///
    /// <para>
    /// 区间**左开右闭**：连续两段 <c>[0,3000]</c> 与 <c>[3000,6000]</c> 必须恰好把 3000 那一跳算一次。
    /// 右边闭是照世界的口径——"正好在边界到期算最后一跳"。
    /// </para>
    /// </summary>
    public static long CountTicksOver(long fromMs, long toMs)
    {
        if (toMs <= fromMs)
            return 0;
        var tickMs = GeneratedFacts.Gauge.DotTickMs;
        return FloorDiv(toMs + TickPhaseMs, tickMs) - FloorDiv(fromMs + TickPhaseMs, tickMs);
    }

    /// <summary>
    /// 区间内**被动累积**的收益：已挂 DoT 在这段时间里真实跳出来的伤害。
    ///
    /// <para>
    /// 逐跳精确累加（不是"跳数 × 平均倍率"）：每一跳按**它自己那一刻**的团队支援窗系数结算，
    /// 所以跨越窗口边界的区间会被算成"窗口外的按 1.0、窗口内的按 1.15"，而不是整段取一个平均值。
    /// </para>
    /// <para>
    /// <b>未知返回 <see cref="float.NaN"/>，不返回 0，也不按 1.0 算。</b>
    /// 快照未锁定意味着"我不知道这条 DoT 按多少结算"——按 1.0 算正是被禁的乐观默认值，
    /// 它会让"不知道"与"知道它按原样结算"两个状态同价。
    /// </para>
    /// <para>
    /// <b>自动攻击按 0 处理，并显式登记为未建模项。</b> <c>facts.json</c> 里没有自动攻击事实
    /// （既没有间隔也没有威力），所以这里**没有**可用的数——凭空造一个（例如"每 3 秒 × 100"）
    /// 会让收益与真实结算脱钩，而它在任何断言上都看不出来；所以这里显式登记为未建模项。
    /// </para>
    /// </summary>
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
                if (!TryGetDotTickPotency(slot.StatusId, out var tickPotency))
                    continue;

                var value = DotSlotValueOver(slot, tickPotency, fromMs, toMs);
                if (float.IsNaN(value))
                    return float.NaN;
                total += value;
            }
        }

        // 自己身上的状态不参与：诗人没有"对自己跳伤"的 DoT，把 SelfStatuses 也扫一遍
        // 只会在将来误把某个自身 buff 当成伤害来源。
        return total;
    }

    /// <summary>
    /// 一次转移的收益 = 这个动作**自身**的效果 + 区间内的被动累积。
    ///
    /// <para>
    /// 动作自身的伤害按**生效时刻**（<paramref name="toMs"/>）的团队支援窗系数结算：
    /// 伤害是在生效那一刻落下的，不是在这一段里均匀分布的。被动累积（DoT）则逐跳各按自己那一刻算。
    /// </para>
    /// <para>
    /// 等待不产生自身效果，但**照样累积被动**——否则"挂着 DoT 等窗口"会被算成零收益，
    /// 而它恰恰是诗人在爆发窗前的标准动作。
    /// </para>
    /// </summary>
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

    /// <summary>
    /// 一次转移收益的三段拆账：**自身直伤 / DoT 跳伤 / 团队支援窗增量**。
    ///
    /// <para>
    /// 三段**互斥且穷尽**——<c>Direct + Dot + Party</c> 恒等于 <see cref="TransitionReward"/> 的返回值
    /// （两者都是 `NaN` 时一起是 `NaN`）。这条恒等式是拆账能当读数用的前提：
    /// 少一段、多一段、或者某一段被重复折进另一段，都会当场破掉它。
    /// </para>
    /// <para>
    /// <b>为什么需要这一段拆分。</b>把团队支援的 +15% 折在
    /// <see cref="BardDamageModifiers.ProductAt"/> 的返回里，会与"猛者强击 ×1.15""光明神 ×1+2%×尾声"
    /// 混成一个数。于是"队伍那份贡献到底多大"没有读数——它既不能与外部参考线对账，
    /// 也不能在改团队模板时被单独复核。拆出来之后 `Party` 就是队伍那一段的绝对量。
    /// </para>
    /// <para>
    /// <b>已知的不可分项（如实登记，不猜）。</b>DoT 的跳伤读的是施加那一刻**锁住的**快照倍率，
    /// 那个数已经是"自身 buff × 队伍支援"的乘积，事后无法再把队伍那一份还原出来。
    /// 所以 `Party` **只覆盖自身直伤的那一段**；快照里的队伍份留在 `Dot` 里。
    /// 这个口径会让 `Party` 系统性偏低，但它是可算的——比一个按比例摊派的假数诚实。
    /// </para>
    /// </summary>
    public static PlanRewardSplit TransitionRewardSplit(
        in PlannerState before, in PlanAction action, long fromMs, long toMs, PlanPartyProfile? partyProfile = null)
    {
        // 等待不是"什么都没发生"：它照样累积被动（DoT 在等待期间照跳），
        // 所以这里只把 direct 置零，passive 仍要算——否则等待的拆账会低估 0 而不是 DoT 那一段。
        var direct = action.IsWait ? 0f : DirectRewardOf(in before, action.ActionId, toMs, partyProfile);
        var passive = PassiveValueOver(before, fromMs, toMs);
        if (float.IsNaN(direct) || float.IsNaN(passive))
            return new PlanRewardSplit(float.NaN, float.NaN, float.NaN);

        if (direct <= 0f)
            return new PlanRewardSplit(0f, passive, 0f);

        // 队伍那份从直伤里**剥出来**而不是另外加一遍：`DirectRewardOf` 已经把
        // `PartyProfile.PlayerDamageFactorAt` 乘进去了，再单列一份就是双算。
        // 用同一个乘区反解，所以三段之和逐位回到 `TransitionReward`。
        var partyFactor = (partyProfile ?? PartyProfile).PlayerDamageFactorAt(toMs);
        var party = partyFactor > 0f ? direct * (partyFactor - 1f) / partyFactor : 0f;
        return new PlanRewardSplit(direct - party, passive, party);
    }

    /// <summary>
    /// 搜索区间**剩余部分**的收益（<see cref="IPlanningKernel.HorizonScore"/>）。
    ///
    /// <para>
    /// 只有一种情形是**精确算得出**的：区间已经走完（<c>NowMs &gt;= horizonMs</c>），
    /// 于是"剩余部分"是个空区间，收益恰好是 0。那不是占位，那是读数。
    /// </para>
    /// <para>
    /// 其余情形一律 <see cref="float.NaN"/>：剩余区间的真实收益取决于**还没做的决策**，
    /// 而本函数拿到的是一个状态、不是一棵搜索树。用一个"看起来单调"的闭式量去填，
    /// 就是契约点名禁止的替代量。
    /// </para>
    /// </summary>
    public static float HorizonScore(in PlannerState state, long horizonMs) =>
        // **剩余区间里"已经挂上的"那部分收益是可算的；只有"还没做决策才产生"的那部分不可算。**
        //
        // 契约写的是"搜索区间**剩余部分**的收益（区间没走完时非零）"，
        // 所以"一律 `NaN`（除区间走完）"与之矛盾。
        //
        // 后果比"少一项"严重：`PlanOracle` 只在末端可评分时收答案，
        // 而可评分 ⟺ `NowMs == horizon`（见 `TerminalValue` 的分支）
        // ⇒ **战斗在视界之前结束时，教师交不出任何方案**。
        // 真机上"剩余战斗时间 < 规划视界"是常态。
        //
        // 所以**只补被动那部分**：`PassiveValueOver` 算的是"已经挂上的 DoT 在剩余区间跳多少"，
        // 它不取决于还没做的决策，所以是可诚实的读数。
        // 而"未来动作能赚多少"仍然不填——那确实是不算的部分。
        //
        // 区间走完时 `from == to`，`PassiveValueOver` 自然返回 0，不必特判。
        state.NowMs >= horizonMs
            ? 0f
            : PassiveValueOver(state, state.NowMs, horizonMs);

    /// <summary>
    /// 视界截断补偿 <c>V(状态, 剩余环境与契约)</c>（<see cref="IPlanningKernel.EstimateTerminalValue"/>）。
    ///
    /// <para>
    /// <b>只有"确实没有未来"时才返回 0</b>：战斗已结束、或已越过已知的战斗终点、或玩家已死。
    /// 这三种情形下 <c>0</c> 是精确的读数——"再来多少收益"的答案真的是 0。
    /// </para>
    /// <para>
    /// 其余情形一律 <see cref="float.NaN"/>。精确的 <c>V</c> 等于"把这个状态到战斗终点的整个 MDP 解出来"，
    /// 拿不到就只能说拿不到。**不许**退化成"剩余 DoT 跳伤之和"或"剩余支援窗 × 还能打几下"：
    /// 那些是被点名的替代量，会让标签系统性低估（它们漏掉了未来动作、爆发窗与资源），
    /// 而差值恒等式仍然成立，于是错标签看不出来。
    /// </para>
    /// <para>
    /// 已挂 DoT 的剩余跳与剩余支援窗**没有**被丢掉：它们是
    /// <see cref="PassiveValueOver"/> 的输入，通过 <see cref="TransitionReward"/> 逐段结算进
    /// <c>CumulativeReward</c>。把它们再算一遍塞进 <c>TerminalValue</c> 就是重复计算存量。
    /// </para>
    /// </summary>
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

    // 动作自身在某个生效时刻的伤害：威力 × 段数 × 那一刻的团队支援窗系数。
    // 动作不在事实表里时**没有伤害**（0 是读数：这个 id 不产生伤害），不是 NaN。
    //
    // **段数要乘进来**：`spec.Potency` 是"一段"的威力。纷乱箭让下一发单体武器技能打 3 段
    // （`BardHitScalings`），而 128 自己 0 威力、在状态表里只活 10 秒。少了这一乘，
    // "打纷乱箭再打辉煌箭"与"直接打辉煌箭"在搜索眼里同价甚至更差，于是搜索永远不排这一对。
    //
    // **档位也要算进来**：`spec.Potency` 是"基础档"。绝峰箭按灵魂之声线性取档
    // （20→140、100→700）、完美音调按诗心取档（100/220/360）、返场余音按尾声种类数取档
    // （700/800/1100）、影噬箭/百首龙牙箭在纷乱箭下威力变 300/220。少了这一层，
    // 满资源时绝峰箭被低估 5 倍，于是"攒着不用"成了搜索眼里的最优。
    // 与段数是**两件事**：段数管"打几段"，档位管"一段值多少"，两个都要乘。
    //
    // **自身增伤同样要算**：猛者强击 ×1.15、光明神的最终乐章 1+2%×尾声、贤者的叙事谣 ×1.01
    // （`BardDamageModifiers`）。少了这一层，爆发窗内的一次转移与窗外同价，而推进边会结算被动
    // ⇒ 搜索偏爱"先推进再看"，爆发从"该抓住的窗口"退化成"随手打的技能"。
    // 它与上面两层仍是三件不同的事：段数管"打几段"、档位管"一段值多少"、增伤管"这一刻乘多少"。
    //
    // **发动率也要算**（`BardRateModifiers`）：战斗之声 141（直击 +20%）、放浪神的小步舞曲 2216
    // （暴击 +2%）、军神的赞美歌 2218（直击 +3%）改的是**判定概率**，不是伤害倍率，所以不在
    // `BardDamageModifiers` 里。少了这一层，`118` 这一发（威力 0、141 又不在增伤表里）在搜索眼里
    // **恰好值 0 分**——它只能靠结构豁免被唱出来。这是四件不同的事里的第四件：
    // 段数、档位、增伤、概率。
    public static float DirectRewardOf(
        in PlannerState state, int actionId, long effectiveAtMs, PlanPartyProfile? partyProfile = null)
    {
        var spec = BardActionTable.Find(actionId);
        if (spec is null)
            return 0f;
        if (spec.Potency <= 0f)
            return 0f;

        var potency = BardPotencyScalings.PotencyOf(in state, actionId, spec.Potency);
        var hits = BardHitScalings.HitsOf(in state, actionId);
        var buffs = BardDamageModifiers.ProductAt(in state, effectiveAtMs);
        // **绝对期望系数**，不是"相对无增益时刻的倍数"（2026-11-04 用户定：「按实际生效价值 ×
        // 当前获得的所有 buff 的总增益来计算」）。世界侧每一发都乘了裸装那 1.02
        // （5% × 1.4），约掉它等于让规划器的伤害尺度与世界差 2%，而 DoT 快照按绝对口径走
        // ⇒ "直伤 vs DoT"的相对权重被悄悄扭掉。
        var rates = BardRateModifiers.ExpectedFactorAt(in state, effectiveAtMs);
        return potency * hits * buffs * rates * (partyProfile ?? PartyProfile).PlayerDamageFactorAt(effectiveAtMs);
    }

    // 一条 DoT 在一段区间里跳出来的总伤害。任何一个数读不到就是 NaN（不是 0、不是按 1.0 算）。
    //
    // **每跳只读快照，不读当下的团队支援窗相位**（2026-11-04 用户定）。
    //
    // 若再乘一次 `PartyProfile.PlayerDamageFactorAt(TickAtMs(tick))`，就会与快照里
    // 已经锁住的 1.15 叠加 ⇒ 窗口内挂的 DoT 被算成 1.15 × 1.15 = 1.32。
    // 世界侧只有一处：`RuntimeFor` 在施加那一刻把
    // `DamageMultiplierFor`（含 `PartySupportMultiplier`）拍进 `SnapshotMultiplier`，
    // 之后每跳都不再看窗相位。这里同口径。
    public static float DotSlotValueOver(in PlanStatusSlot slot, float tickPotency, long fromMs, long toMs)
    {
        if (!TryResolveTickWindow(slot, fromMs, toMs, out var firstTick, out var lastTick, out var multiplier))
            return float.NaN;

        if (lastTick < firstTick)
            return 0f;

        // **快照里的发动率也要算**：战斗之声挂着时挂上去的 DoT，buff 到期之后每跳仍按 20% 直击结算
        // （世界侧 `RuntimeFor` 锁的是完整暴击/直击率，注释逐字写了这一条）。
        // 读不到发动率时**不按 0 或 1 兜底**——那是一个会被当成读数的默认值，
        // 而世界侧那一刻确实按某个概率结算。`UnknownMilli` ⇒ 整条收益未知。
        var expected = ExpectedFactorOf(in slot);
        if (float.IsNaN(expected))
            return float.NaN;

        var total = 0f;
        for (var tick = firstTick; tick <= lastTick; tick++)
            total += tickPotency * multiplier * expected;

        return total;
    }

    // 一条快照锁定的 (暴击率, 直击率) 折算成期望系数，与世界侧同形。
    //
    // **未知就是未知**：任一发动率是 `UnknownMilli` ⇒ `NaN`。按 1.0 兜底会让
    // "我不知道它按多少结算"与"我知道它不暴击"同价——后者是一个会被当成读数的断言。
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

    /// <summary>
    /// 一条 DoT 在 <c>[fromMs, toMs]</c> 里落几跳、每跳按多少倍率结算。
    ///
    /// <para>
    /// <b>只在这里定义一次</b>："哪一跳落在哪一刻"如果没有唯一出处，
    /// 收益合计与逐跳事件就会各算一遍边界，于是"事件加起来不等于收益"这种对不上
    /// 只能靠人肉发现。返回 <c>false</c> 表示这条状态读不出（未知到期、未锁快照），
    /// 调用方必须把它当"不知道"，**不是**按 1.0 算。
    /// </para>
    /// </summary>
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

        // 倍率读不到 ⇒ "我不知道它按多少结算"。**不能**按 1.0 兜底。
        //
        // 这一条同时挡住两种状态，而它们的原因是同一个：**从未锁定**，与
        // **锁定了但面板那一刻读不到**（真机上"施加看得到、面板读不到"很常见）。
        // `PlanDotSnapshot.DamageMultiplierMilli` 自己就会把未锁定掩成 `UnknownMilli`
        // （`PlanDotSnapshot.cs:73`），所以这里**不另写一条 `IsLocked` 判据**——
        // 写了也永远走不到第二条：把 `IsLocked` 那条短路掉并重跑，没有任何测试会红。
        // 与其留一条"看起来在防守"的重复判据，不如把"哪几种情形算未知"说清楚一次。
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

    /// <summary>一条 DoT 的每跳威力；不是 DoT 状态返回 <c>false</c>。</summary>
    public static bool TryGetDotPotency(uint statusId, out float potency) =>
        TryGetDotTickPotency(statusId, out potency);

    private static bool TryGetDotTickPotency(uint statusId, out float potency)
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
