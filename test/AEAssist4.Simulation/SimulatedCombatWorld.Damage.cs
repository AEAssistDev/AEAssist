using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.Simulation;

// 伤害账与 DoT 快照（锁面板）。
//
// 世界实现的是会改变观察结果、以及"这段推演打了多少"的那几条性质：
//   1. 直伤按 `威力 × 段数 × 增伤倍率 × 信念倍率 × 暴击/直击倍率` 记账，按段数逐段记；
//   2. DoT 在施加那一刻把增伤倍率与暴击/直击的发动率、倍率一起拍成快照，之后每跳都用快照；
//      刷新时重拍（旧快照作废）。战斗之声的 +20% 直击、战歌的率增益同样锁在这一份里——
//      真机上"在爆发里挂 DoT"值钱，靠的就是它。
//   3. 威力与段数按动作落下前的量谱取档（`ResolvePotency` / `ResolveHits`）。
//
// 暴击/直击不再是"每第 N 次"的固定节拍，而是由面板属性算出的发动率：
//   `SimulatedCombatStats`（暴击/直击/信念）→ `SimulatedHitRates`（率与倍率），战歌与战斗之声这类
//   发动率增益（`SimulatedRateModifier`）在判定那一刻叠上去（直伤如此；DoT 用施加时的快照）。
//   项目禁止随机数，所以"掷骰子"换成累加器节拍：每次伤害事件把发动率加进累加器，满 1 就触发、
//   减 1。长期频率精确等于发动率，序列确定可复现（发动率 25% 就是每 4 次一发，50% 就是隔一发）。
//
// 三份账分开记，因为它们是不同的问题：
//   * 加权威力（`TotalWeightedPotency` 与直伤/DoT 两张分表）是 v3 的判据：每次结算的威力乘上本次
//     增伤倍率，不含信念/暴击/直击/DoT 速度（`docs/contracts/objective-v3.md`，历史存档）；
//     计权威力（`TotalRatedPotency`）是 v4 起的判据：加权威力再乘本次结算的期望发动率系数 `e`
//     （`docs/contracts/objective-v4.md`）；
//   * 原始威力（`TotalPotency` 与 `PotencyByAction`/`PotencyByStatus`）是"这段推演的输出量"，
//     与真机 ACT 的 potency 口径对齐，只做对照与诊断，不进评分；
//   * 伤害（`TotalDamageDealt`）是乘完增伤/信念/暴击/直击之后的数。
//
// 伤害不扣 HP——扣 HP 会让木桩在推演中途死掉，把 `--combat-run` 的计数基线变成"这次伤害够不够高"。
public sealed partial class SimulatedCombatWorld
{
    // 威力分表按 id 记：直伤按动作 id，DoT 按状态 id（跳伤害的那条状态才是源头，动作只管施加）。
    // 两张表分开是因为同一个数字域里两种 id 会撞（动作 1200 与状态 1200 不是一回事）。
    private readonly Dictionary<uint, double> _potencyByAction = [];
    private readonly Dictionary<uint, double> _potencyByStatus = [];
    // 诊断：逐次 DoT 跳与直伤的绝对时刻/来源/目标；只读，不参与结算、不影响读数。
    // 小容量起步避开 LOH，达到上限时批量截断而非逐条 RemoveAt(0)。
    private const int MaxDamageLogEntries = 65_536;
    private readonly List<DiagnosticDamageEvent> _damageLog = new(64);
    public IReadOnlyList<DiagnosticDamageEvent> DamageLog => _damageLog;

    /// <summary>整场累计伤害（威力 × 增伤 × 信念 × 暴击/直击，逐段）；换场景时随其余战斗态归零。</summary>
    public long TotalDamageDealt { get; private set; }

    /// <summary>整场累计威力（不含增伤与暴击/直击，逐段累加）。这是"这段推演打了多少威力"的读数。</summary>
    public double TotalPotency { get; private set; }

    /// <summary>累计直伤威力（动作每一段各记一次）。</summary>
    public double DirectPotency { get; private set; }

    /// <summary>累计 DoT 威力（每跳各记一次，含刷新前后）。</summary>
    public double DotPotency { get; private set; }

    /// <summary>
    /// 整场累计**加权威力**：每次伤害结算按 `本次威力 × 本次增伤倍率` 累加——直伤取结算当帧的
    /// `DamageMultiplierFor`，DoT 每跳取施加那一刻锁定的 `SnapshotMultiplier`。它是 v3 判据的分子
    /// （历史口径）：含增伤，不含信念/暴击/直击/DoT 速度。v4 起判据改读
    /// <see cref="TotalRatedPotency"/>，这本保留原值供历史对照与诊断。
    /// </summary>
    public double TotalWeightedPotency { get; private set; }

    /// <summary>
    /// 整场累计**计权威力**（v4 起训练判据的分子）：每次伤害结算按
    /// `本次威力 × 本次增伤倍率 × 本次期望发动率系数` 累加，其中
    /// `e = (1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))`。
    ///
    /// 率取自本次结算：直伤是结算当帧的 <see cref="CurrentHitRates"/>（含当帧成立的发动率增益），
    /// DoT 每跳是 `StatusRuntime` 里施加那一刻锁下的快照。信念与 DoT 速度**不在**这里——
    /// 它们仍在 <see cref="TotalExpectedDamage"/> 的诊断账里。
    ///
    /// 与 <see cref="TotalWeightedPotency"/> 的关系：旧账 = 只含增伤（v3），新账 = 旧账再乘 `e`（v4）。
    /// 旧账与 <see cref="WeightedDirectPotency"/> / <see cref="WeightedDotPotency"/> 保留原值，
    /// 供历史对照与诊断；判据只读这一本（`docs/contracts/objective-v4.md`）。
    /// </summary>
    public double TotalRatedPotency { get; private set; }

    /// <summary>累计直伤加权威力（动作每一段各记一次；含增伤，不含信念/暴击/直击）。</summary>
    public double WeightedDirectPotency { get; private set; }

    /// <summary>
    /// 累计 DoT 加权威力（每跳各记一次，含刷新前后；倍率是施加那一刻的快照，含增伤，
    /// 不含信念/暴击/直击/DoT 速度）。
    /// </summary>
    public double WeightedDotPotency { get; private set; }

    /// <summary>
    /// 落进队友支援窗口的原始威力（诊断账，只进报告）：`TotalPotency` 里有多少点是在
    /// `PartySupportActive` 成立时打出去的。它回答"这套计划有没有把高威力技能留到窗口里"，
    /// 而不改 `TotalPotency`/`DirectPotency`/`DotPotency` 任何一个——那三本是"不含增伤"的
    /// 原始口径，只服务 ACT/FFLogs 对照与诊断；判据读的是 `TotalRatedPotency`
    /// （`docs/contracts/objective-v4.md`）。
    /// </summary>
    public double PotencyInSupportWindow { get; private set; }

    /// <summary>
    /// 累计暴击/直击调整后的威力：每段/每跳按实际判出的暴击/直击乘上对应倍率，但不含增伤与信念。
    /// 它回答的是"暴击/直击属性与发动率增益把这段推演的输出抬了多少"——与 `TotalPotency`（原始威力）相比，
    /// 差值就是暴击/直击带来的那一份。与 `TotalDamageDealt` 的区别是后者还乘了增伤/信念。
    /// </summary>
    public double TotalAdjustedPotency { get; private set; }

    /// <summary>伤害事件个数：直伤按段数、DoT 按跳数。用它把"总威力"与"打了几下"分开看。</summary>
    public int DamageEvents { get; private set; }

    /// <summary>
    /// 期望伤害：把每次伤害事件里的"这一下暴不暴击/直不直击"换成它的期望值
    /// （按当时的发动率），其余（威力 / 增伤 / 信念 / DoT 速度）与 <see cref="TotalDamageDealt"/> 同口径。
    ///
    /// 为什么需要它：暴击/直击在本环境里是确定性累加器节拍，计划里换一个动作就会让后面所有判定
    /// 整体错位——于是"重新对齐相位"能凭空刷出 6~8% 的伤害，而那不是策略变强了（实测）。
    /// 期望值对相位不敏感：它回答的是"这份计划在平均意义上值多少"。
    /// 训练评分用它，报告里仍然报实际伤害。
    /// </summary>
    public double TotalExpectedDamage { get; private set; }

    /// <summary>
    /// 已挂 DoT 的剩余期望伤害：目标身上每条 DoT 还没跳的那些跳，按它自己的快照折算成期望伤害。
    /// 这是一笔存量——回答"现在身上这两条 DoT 放着，未来还值多少"，与已经打出去多少无关。
    ///
    /// 为什么需要它：短视界推演里"刷新已有 DoT"与"重新铺两条 DoT"打出的直伤几乎一样（iron-jaws 只有
    /// 100 威力），差价全在这笔存量上，而 45 秒的 DoT 周期装不进 6 秒 rollout。把它当期末存量加进
    /// 搜索/rollout 的值，就不必逼着 6 秒窗口去比 45 秒的账。
    /// 口径与 <see cref="TotalExpectedDamage"/> 逐项相同（威力 × 快照倍率 × 信念 × 暴击/直击期望 × DoT 速度）。
    /// </summary>
    public double RemainingDotExpectedDamage
    {
        get
        {
            var total = 0d;
            for (var index = 0; index < _statusCount; index++)
            {
                var runtime = _statusRuntimes[index];
                if (!runtime.IsDot || _statuses[index].RemainingMs is not { } remaining)
                    continue;
                var ticks = DotTicksLeft(remaining);
                if (ticks <= 0)
                    continue;
                var perTick = (double)runtime.Potency * runtime.SnapshotMultiplier * _determinationMultiplier
                              * (1 + runtime.CriticalHitRate * (runtime.CriticalHitMultiplier - 1))
                              * (1 + runtime.DirectHitRate * (runtime.DirectHitMultiplier - 1))
                              * _dotSpeedMultiplier;
                total += ticks * perTick;
            }

            return total;
        }
    }

    // 剩余跳数：DoT 跳伤害是目标身上的全局 3 秒时钟（`_dotTickPhaseMs`），所以"还剩几跳"取决于相位，
    // 不是 `RemainingMs / 3000`。与 `AdvanceStatuses` 同口径：正好落在到期边界的那一跳算（`remaining < offset` 才跳过）。
    private int DotTicksLeft(long remainingMs)
    {
        var toFirstTick = _dotTickIntervalMs - _dotTickPhaseMs;
        if (remainingMs < toFirstTick)
            return 0;
        return (int)((remainingMs - toFirstTick) / _dotTickIntervalMs) + 1;
    }

    /// <summary>
    /// 总威力系数：`TotalDamageDealt / TotalPotency`——每 1 点威力最终换回多少伤害。
    /// 它把暴击/直击/信念/增伤/DoT 速度强度全都折进去了，是"这段推演的输出效率"的一个数；
    /// 不含攻击力/武器伤害那条绝对刻度（那需要主属性与武器面板）。没有威力时是 0。
    /// </summary>
    public double DamageCoefficient => TotalPotency > 0 ? TotalDamageDealt / TotalPotency : 0;

    /// <summary>按动作 id 的直伤威力合计（刷新场景时清空）。</summary>
    public IReadOnlyDictionary<uint, double> PotencyByAction => _potencyByAction;

    /// <summary>按状态 id 的 DoT 威力合计（刷新场景时清空）。</summary>
    public IReadOnlyDictionary<uint, double> PotencyByStatus => _potencyByStatus;

    /// <summary>最近一次伤害事件的数值；没造成过伤害时是 0。</summary>
    public long LastDamageAmount { get; private set; }

    /// <summary>最近一次伤害（最后一段/最后一跳）是否暴击/直击（按当时的发动率逐段/逐跳判定）。</summary>
    public bool LastDamageWasCritical { get; private set; }

    public bool LastDamageWasDirectHit { get; private set; }

    /// <summary>当前生效的增伤倍率（玩家 buff/条件 × 目标易伤 × 队友支援窗口，按层数的乘上去）。
    /// DoT 快照就是它在施加那一刻的值。</summary>
    private float DamageMultiplierFor(ulong targetObjectId)
    {
        var multiplier = 1f;
        for (var modifierIndex = 0; modifierIndex < _damageModifierCount; modifierIndex++)
            multiplier *= SingleModifierMultiplier(_damageModifiers[modifierIndex], targetObjectId);

        // 这里是玩家伤害（直伤 + DoT 快照，`ApplyStatus` 拍的就是这个方法）唯一的增伤入口，
        // 所以支援窗口的 +15% 只在这里乘一次就够了，两条路都覆盖。
        // 不乘队友账：队友走的是 `PartyDamageMultiplier`（含 `PartyWide` 团辅的那一份），
        // 两边都乘等于把同一份 15% 算两遍——一次在玩家伤害里、一次在 `PartyBuffDamage` 里。
        return multiplier * PartySupportMultiplier;
    }

    // 一条修正的倍率（条件不成立 / 状态不在身上 → 1）。抽出来是因为团辅（`PartyWide`）要走同一份判据：
    // 同一批数字在两个地方各写一遍，早晚会有一边改漏。
    private float SingleModifierMultiplier(in SimulatedDamageModifier modifier, ulong targetObjectId)
    {
        if (modifier.Condition is { } condition && !ConditionMet(condition, CurrentGauge))
            return 1f;

        // 纯条件修正（战歌那类）：不查状态表。
        if (modifier.StatusId == 0)
            return modifier.Multiplier;

        var owner = modifier.Side == SimulatedDamageSide.Player ? _player.ObjectId : targetObjectId;
        for (var statusIndex = 0; statusIndex < _statusCount; statusIndex++)
        {
            var status = _statuses[statusIndex];
            if (status.TargetObjectId != owner || status.StatusId != modifier.StatusId)
                continue;
            // 按层数：Radiant Finale 是 1 种尾声 2% / 2 种 4% / 3 种 6%，层数就是尾声种类数。
            return modifier.Multiplier + modifier.PerStackBonus * (status.Stacks ?? 1);
        }

        return 1f;
    }

    // 判定那一刻的发动率/倍率：面板折算出来的基准 + 所有成立的条件增益（战歌、战斗之声）。
    // 直伤每次事件都重算；DoT 不走这里——它在施加那一刻就拍下同一组数（`RuntimeFor`），
    // 之后每跳都用快照。两条路的差别正是"爆发里挂的 DoT 值钱"这件事的来源。
    private (double CriticalHitRate, double CriticalHitMultiplier, double DirectHitRate, double DirectHitMultiplier) CurrentHitRates()
    {
        var criticalRate = _hitRates.CriticalHitRate;
        var directHitRate = _hitRates.DirectHitRate;
        if (_rateModifierCount > 0)
        {
            var gauge = CurrentGauge;
            for (var index = 0; index < _rateModifierCount; index++)
            {
                var modifier = _rateModifiers[index];
                if (!ConditionMet(modifier.Condition, gauge))
                    continue;
                criticalRate += modifier.CriticalHitRateBonus;
                directHitRate += modifier.DirectHitRateBonus;
            }
        }

        // 发动率是概率，钳到 [0, 1]：状态叠满时 20%+3% 之类不会"超过必然"。
        return (Math.Clamp(criticalRate, 0, 1), _hitRates.CriticalHitMultiplier,
            Math.Clamp(directHitRate, 0, 1), _hitRates.DirectHitMultiplier);
    }

    // 分段威力：档按声明顺序取第一个成立的；都不成立退回规格里的固定威力。
    // 判据用动作落下之前的量谱（`castGauge`）——Apex Arrow 会把灵魂之声打空，用它之后的读数会算成 140。
    internal float ResolvePotency(in SimulatedActionSpec spec, in JobGaugePayload gauge)
    {
        var basePotency = ResolveBasePotency(spec, gauge);
        if (_simulationHooks is not { } hooks)
            return basePotency;

        _hookCastGauge = gauge;
        _hasHookCastGauge = true;
        try
        {
            if (hooks.AdjustPotency(spec.ActionId, (int)MathF.Round(basePotency), HookWorldView) is { } adjusted)
                return Math.Max(0, adjusted);
        }
        finally
        {
            _hasHookCastGauge = false;
            _hookCastGauge = default;
        }

        return basePotency;
    }

    private float ResolveBasePotency(in SimulatedActionSpec spec, in JobGaugePayload gauge)
    {
        // 线性形式先查（每一点都涨的：绝峰箭）。它只有一个字段，读不到就退回固定威力。
        for (var linearIndex = 0; linearIndex < _linearPotencyScalingCount; linearIndex++)
        {
            var linear = _linearPotencyScalings[linearIndex];
            if (linear.ActionId != spec.ActionId)
                continue;
            if (TryReadGaugeFieldOf(gauge, linear.Field.Id, out var fieldValue)
                && fieldValue >= linear.FieldBase)
                return linear.PotencyAtBase + linear.PotencyPerPoint * (fieldValue - linear.FieldBase);
            break;
        }

        for (var scalingIndex = 0; scalingIndex < _potencyScalingCount; scalingIndex++)
        {
            var scaling = _potencyScalings[scalingIndex];
            if (scaling.ActionId != spec.ActionId)
                continue;

            for (var tierIndex = 0; tierIndex < scaling.Tiers.Count; tierIndex++)
            {
                var tier = scaling.Tiers[tierIndex];
                if (ConditionMet(tier.Condition, gauge))
                    return tier.Potency;
            }

            break;
        }

        return spec.ComboFromActionId != 0 && IsComboAfter(spec.ComboFromActionId) ? spec.ComboPotency : spec.Potency;
    }

    // 分段段数：与威力表同一份判定、同一份"落下之前"的量谱。没有声明就是 1 段。
    // 段数是这一发的属性——纷乱箭的 128 会在伤害结算之后被消耗掉，所以这里读到的就是"落下时还在不在"。
    internal int ResolveHits(in SimulatedActionSpec spec, in JobGaugePayload gauge)
    {
        for (var scalingIndex = 0; scalingIndex < _hitScalingCount; scalingIndex++)
        {
            var scaling = _hitScalings[scalingIndex];
            if (scaling.ActionId != spec.ActionId)
                continue;

            for (var tierIndex = 0; tierIndex < scaling.Tiers.Count; tierIndex++)
            {
                var tier = scaling.Tiers[tierIndex];
                if (ConditionMet(tier.Condition, gauge))
                    return Math.Max(1, tier.Hits);
            }

            break;
        }

        return 1;
    }

    // 一个伤害事件（直伤）：发动率取当下的，目标取这一发实际解析出来的那个。
    //
    // 直伤也要记目标。不带 `targetObjectId` 时，`_damageLog` 里每一条直伤的
    // `TargetObjectId` 都是 0：双目标场次里"这一发打的是主 boss 还是第二 boss"在账上读不出来，
    // 逐目标对账只能把它当成无主伤害。所以 `DealDamage` 的这个参数没有默认值可省。
    private void DealDamage(uint sourceId, float potency, float multiplier, bool isDot, ulong? targetObjectId = null,
        bool guaranteedHit = false)
    {
        var (criticalRate, criticalMultiplier, directHitRate, directHitMultiplier) = CurrentHitRates();
        DealDamage(sourceId, potency, multiplier, isDot, guaranteedHit ? 1 : criticalRate, criticalMultiplier,
            guaranteedHit ? 1 : directHitRate, directHitMultiplier,
            targetObjectId);
    }

    // 伤害事件的核心：发动率/倍率由调用方给——直伤传当下，DoT 传施加那一刻的快照（`StatusRuntime`）。
    // 分成两个入口而不是加个 bool：读错来源是这一块最容易犯的错，而它不会抛，只会让数字悄悄变小。
    private void DealDamage(uint sourceId, float potency, float multiplier, bool isDot,
        double criticalRate, double criticalMultiplier, double directHitRate, double directHitMultiplier,
        ulong? targetObjectId = null, long? atMs = null, long? statusRemainingMs = null)
    {
        if (potency <= 0f)
            return;

        // 免疫窗口：这一发没有伤害事件，不是"伤害显示为 0"。所以暴击/直击节拍不推进、威力账不动、
        // 分表也不记——这些数的作用是"这个计划打出了多少"，而免疫窗口里的输入不产生任何输出。
        // 与"不可选中"是两个独立事实：这里能选中、能提交，只是白打。
        if ((_window & FightWindow.Invulnerable) != 0)
            return;

        // 暴击/直击是每次伤害事件单独判定的（含 DoT 每跳、纷乱箭的每一段）。累加器节拍：
        // 发动率 25% 时序列是"否否否是"，50% 时是"否是否"，100% 时次次触发。
        _damageHitIndex++;
        LastDamageWasCritical = NextOutcome(ref _criticalAccumulator, criticalRate);
        LastDamageWasDirectHit = NextOutcome(ref _directHitAccumulator, directHitRate);

        var amount = potency * multiplier * (float)_determinationMultiplier;
        var adjustedPotency = (double)potency;
        // 速度强度只乘 DoT/HoT：直伤的速度收益已经以"GCD 更短、打更多发"的形式存在，不能再乘一次。
        if (isDot)
        {
            amount *= (float)_dotSpeedMultiplier;
            adjustedPotency *= _dotSpeedMultiplier;
        }
        if (LastDamageWasCritical)
        {
            amount *= (float)criticalMultiplier;
            adjustedPotency *= criticalMultiplier;
        }
        if (LastDamageWasDirectHit)
        {
            amount *= (float)directHitMultiplier;
            adjustedPotency *= directHitMultiplier;
        }

        var rounded = (long)MathF.Round(amount);
        if (rounded <= 0)
            rounded = 1;
        TotalDamageDealt += rounded;
        LastDamageAmount = rounded;

        // 期望伤害：同一份威力，但暴击/直击按这组发动率取期望，而不是按这一下的判定结果。
        // 判定出来的那两位（`NextOutcome`）只影响 `TotalDamageDealt` 与 `TotalAdjustedPotency`。
        var expected = (double)potency * multiplier * _determinationMultiplier
                       * (1 + criticalRate * (criticalMultiplier - 1))
                       * (1 + directHitRate * (directHitMultiplier - 1));
        if (isDot)
            expected *= _dotSpeedMultiplier;
        TotalExpectedDamage += expected;

        DamageEvents++;
        TotalPotency += potency;
        // 加权威力：本次威力 × 本次增伤倍率（直伤是当帧的 `DamageMultiplierFor`，DoT 是施加时的快照）。
        // 旧账只到这一层；v4 的判据读下一行那本「再乘期望发动率」的账（`docs/contracts/objective-v4.md`）。
        TotalWeightedPotency += potency * multiplier;
        // 计权威力：旧账 × 本次结算的期望发动率系数。直伤用当帧率、DoT 用快照率——两者都是传进来的
        // 这组 rate（`HandleDotTick` 传的是 `StatusRuntime` 的快照），不另取一次当前值。
        // 信念与 DoT 速度刻意不在这里（它们在下面的 `TotalExpectedDamage` 诊断账里）。
        TotalRatedPotency += potency * multiplier
                             * (1 + criticalRate * (criticalMultiplier - 1))
                             * (1 + directHitRate * (directHitMultiplier - 1));
        // 复活后 30 秒恢复窗里的原始威力（与 `TotalPotency` 同口径；DoT 每跳也走这个入口）。
        if (InRecoveryWindow(_clock.ElapsedMs))
            PostResurrectionPotency += potency;
        // 诊断账与威力账分开记：这一行只统计"窗口里打了多少威力"，不改上面那几本（原始威力是
        // FFLogs 对照的口径，加了 +15% 就没法跟 ACT 的 potency 比了）。
        if (PartySupportActive)
            PotencyInSupportWindow += potency;
        TotalAdjustedPotency += adjustedPotency;
        if (isDot)
        {
            DotPotency += potency;
            WeightedDotPotency += potency * multiplier;
            _potencyByStatus[sourceId] = _potencyByStatus.GetValueOrDefault(sourceId) + potency;
        }
        else
        {
            DirectPotency += potency;
            WeightedDirectPotency += potency * multiplier;
            _potencyByAction[sourceId] = _potencyByAction.GetValueOrDefault(sourceId) + potency;
        }

        // 诊断账：DoT 跳与直伤都记。只记 DoT 时，"世界打了这一发直伤吗"在报告里无从回答，
        // 而 `critical-mapping` 要的正是这件事。直伤与 DoT 用同一个 SourceId 空间：
        // DoT 的 sourceId 是 `1000000 + statusId`（与日志 `ability.guid` 同构），直伤是动作 id。
        if (RecordDiagnostics)
        {
            if (_damageLog.Count >= MaxDamageLogEntries)
                _damageLog.RemoveRange(0, MaxDamageLogEntries / 4);
            _damageLog.Add(new DiagnosticDamageEvent(
                atMs ?? _clock.ElapsedMs,
                sourceId,
                targetObjectId ?? 0,
                potency,
                statusRemainingMs,
                isDot));
        }
    }

    // AoE 的溅射段：圆心 = 主目标位置，半径 = 动作声明；圈内（含被判定方 hitbox）可选中、敌对、活着的
    // 其余实体各按同一份威力与段数结算一次。主目标那一份已经在调用方结算过，这里跳过它。
    // 每个溅射目标走完整的 `DealDamage`（含暴击/直击节拍与 ledger），所以多目标时序列会比单体更长——
    // 这是真机行为（每个命中目标各自判定），不是实现细节。
    private void DealAoeSplash(uint actionId, float potency, int hits, ulong mainTargetObjectId, in SimulatedActionSpec spec,
        bool guaranteedHit)
    {
        var hasPrimary = !spec.AoeFromSelf;
        ulong? preferredPrimary = null;
        if (spec.AoeFromSelf && spec.AoeSecondaryPotencyMultiplier != 1f && _currentTarget.ObjectId is { } selected
            && TryGetEntity(selected, out var target) && IsAoeSplashTarget(spec, mainTargetObjectId, target.Snapshot))
            preferredPrimary = selected;

        for (var index = 0; index < _entityCount; index++)
        {
            var entity = _entities[index].Snapshot;
            if (!IsAoeSplashTarget(spec, mainTargetObjectId, entity))
                continue;

            var primary = !hasPrimary && (preferredPrimary == null || preferredPrimary == entity.ObjectId);
            hasPrimary |= primary;
            var splashPotency = primary ? potency : potency * spec.AoeSecondaryPotencyMultiplier;
            var multiplier = DamageMultiplierFor(entity.ObjectId);
            for (var hit = 0; hit < hits; hit++)
                DealDamage(actionId, splashPotency, multiplier, isDot: false,
                    targetObjectId: entity.ObjectId, guaranteedHit: guaranteedHit);
        }
    }

    // 累加器节拍：加一份发动率，满 1 触发并减 1。rate=0/1 两端单独处理，避免累加器留下残值。
    private static bool NextOutcome(ref double accumulator, double rate)
    {
        if (rate <= 0)
        {
            accumulator = 0;
            return false;
        }

        if (rate >= 1)
        {
            accumulator = 0;
            return true;
        }

        accumulator += rate;
        if (accumulator < 1)
            return false;
        accumulator -= 1;
        return true;
    }

    private void ResetDamage()
    {
        TotalDamageDealt = 0;
        TotalPotency = 0;
        DirectPotency = 0;
        DotPotency = 0;
        TotalWeightedPotency = 0;
        TotalRatedPotency = 0;
        WeightedDirectPotency = 0;
        WeightedDotPotency = 0;
        TotalAdjustedPotency = 0;
        TotalExpectedDamage = 0;
        DamageEvents = 0;
        _damageLog.Clear();
        _potencyByAction.Clear();
        _potencyByStatus.Clear();
        LastDamageAmount = 0;
        LastDamageWasCritical = false;
        LastDamageWasDirectHit = false;
        _damageHitIndex = 0;
        // 属性与命中率也是场景输入：Reset 之后回到裸装面板，场景要改就在 setup 里改。
        _combatStats = SimulatedCombatStats.Level100Base;
        _hitRates = SimulatedCombatStats.Level100Base.ToHitRates();
        _determinationMultiplier = 1.0;
        _criticalAccumulator = 0;
        _directHitAccumulator = 0;
    }
}

/// <summary>
/// 只读诊断：一次伤害事件的绝对时刻、来源 id、目标与原始威力；不参与结算。
///
/// `SourceId` 的取值按类别不同，这不是笔误：
/// 直伤记动作 id（它就是日志 `ability.guid` 那一列的值）；
/// DoT 记状态 id 本身（`1_200`/`1_201`），因为世界的状态机以状态 id 为键，
/// 而日志侧 `ability.guid` 是 `1_000_000 + statusId`——两者差的那一百万在
/// `FidelityMeasurement.DotStatusOf` 里补，不在这里伪造：伪造之后
/// `FidelityFightRunner.WorldDotTicks` 那条 `IsDot(SourceId)` 会一条都收不到。
///
/// `IsDot` 标出这一条是持续伤害还是直伤：`critical-mapping` 与 DoT 覆盖率读同一本账，靠这个位分开。
/// 只记 DoT 时，直伤根本没记，于是"世界打了这一发直伤吗"在报告里无从回答。
/// </summary>
public readonly record struct DiagnosticDamageEvent(
    long AtMs,
    uint SourceId,
    ulong TargetObjectId,
    float Potency,
    long? StatusRemainingMs = null,
    bool IsDot = false);
