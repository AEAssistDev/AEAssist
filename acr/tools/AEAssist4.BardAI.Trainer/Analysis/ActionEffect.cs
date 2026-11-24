namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个动作授予的一条状态。`RefreshOnly` 表示只延长已有 DoT 的剩余时长，不新买到 tick 威力；
/// `Effect` 是 facts 与 `BardActionTable` 里能读到的效果声明，读不到就写 `no declared effect`。
/// </summary>
internal sealed record StatusGrant(
    // 状态 id（真机 Status 表口径）。
    uint StatusId,
    long DurationMs,
    // 只刷新，不新建（Iron Jaws 的两条 DoT）。
    bool RefreshOnly,
    // 挂在哪一侧：`self` / `target`（facts 的 `Side` 列）。
    string Side,
    // 触发率（千分比）；0 = 不是 proc。
    int ProcPermille,
    string Proc,
    // 层数取自哪个量谱字段；`none` = 固定层数。
    string StacksFromGauge,
    // 施加条件（facts 的条件词汇）；`none` = 无条件。
    string Condition,
    // 每 tick 威力；0 = 不是 DoT。
    float TickPotency,
    // tick 间隔毫秒；0 = 不是 DoT。
    long TickIntervalMs,
    // 效果的声明文本（`damage x1.15 (party)` / `crit +2%` / `dot 20/3s`）。
    string Effect);

/// <summary>动作对量谱的一次变更。</summary>
internal sealed record GaugeChange(
    string Field,
    // 增量；`set` 类操作为 0。
    int Delta,
    // `set` 类操作的目标值；`add` 类操作为 0。
    int Value,
    // 设置类操作的持续时长（毫秒）；0 = 不适用。
    long DurationMs,
    // `add` / `set` / `clear-codas`。
    string Kind,
    // 生效条件；`none` = 无条件。
    string Condition);

/// <summary>一条条件档：条件文本 + 该条件下的威力（线性缩放给满值那档）。</summary>
internal sealed record ConditionalTier(string Condition, double Potency);

/// <summary>
/// 一行动作效果账：基础威力、授予的状态、量谱变更、消耗、条件档与依赖边，全部只抄声明，
/// 不把 buff 折算成威力（facts 没有「一个 buff 值多少威力」的字段）。
/// </summary>
internal sealed record ActionEffect(
    // 动作 key（`BardActions.Defs` 的稳定名）。
    string Key,
    // gcd / gcd-dot / ogcd / song / burst / defensive / potion。
    string Category,
    // 真机动作 id（药水是物品 id）。
    uint ActionId,
    // facts 声明的基础威力。
    double BasePotency,
    // facts 声明的复唱毫秒。
    float RecastMs,
    int Charges,
    // 有资源/状态前提，不能用复唱折算可达速率。
    bool ResourceGated,
    IReadOnlyList<StatusGrant> Grants,
    IReadOnlyList<GaugeChange> Gauge,
    // 消耗（状态 id 与量谱项，人读文本）。
    IReadOnlyList<string> Consumes,
    // 使用前提的人读文本；`none` = 无前提。
    string Requirement,
    // 量谱变更的人读文本；`none` = 无量谱效果。
    string Resource,
    IReadOnlyList<ConditionalTier> Tiers,
    // 依赖图的反向边 / 正向边。
    IReadOnlyList<string> EnabledBy,
    IReadOnlyList<string> Enables,
    // 口径备注，例如「只刷新 DoT」。
    string Note);
