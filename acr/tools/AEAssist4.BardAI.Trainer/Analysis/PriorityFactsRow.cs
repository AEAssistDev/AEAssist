namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一行「纯事实」的静态投影：由 <see cref="ActionEffectModel"/> 的动作账在「无 buff、无状态」时算出来。
///
/// <para>
/// 口径：威力取 facts 的基础档；<see cref="RecastRate"/> = 基础威力 × 1000 / 复唱，是**复唱折算率**，
/// 不是可达速率（资源门控的行标注 `resource-gated`），更不是优先级；DoT 只把「新买到」的 tick
/// 计入 <see cref="ApplicationPotency"/>，`refreshOnly` 的 tick 单列在 <see cref="DotRefreshOnlyPotency"/>，
/// 因为它只延长已有 DoT 的剩余时长。
/// </para>
/// </summary>
internal sealed record PriorityFactsRow(
    // 动作 key（`BardActions.Defs` 的稳定名，也是策略数据里的名字）。
    string Key,
    // gcd / gcd-dot / ogcd / song / burst / defensive / potion。
    string Category,
    // facts 声明的基础威力（无 proc、无资源时的档）。
    double BasePotency,
    // facts 声明的单次复唱毫秒。
    float RecastMs,
    // facts 声明的层数上限。
    int Charges,
    // 复唱折算率：基础威力 × 1000 / 复唱；不是可达速率。
    double RecastRate,
    // `recast-bound`（只受复唱限制）或 `resource-gated`（有资源/状态前提）。
    string RateBasis,
    // 新买到的 DoT 总量（非 refreshOnly 的 tick 之和）。
    double DotNewPotency,
    // 只刷新、不新买的 DoT 总量（Iron Jaws 的两条）。
    double DotRefreshOnlyPotency,
    // 无状态投影：基础威力 + 新买到的 DoT。
    double ApplicationPotency,
    // 量谱变更的人读文本；`none` = 无量谱效果。
    string Resource,
    // 使用前提的人读文本；`none` = 无前提。
    string Requirement,
    // 条件档（分档与线性缩放的人读文本）。
    string Tiers,
    // 口径备注（例如 `refresh-only: …`）。
    string Note);
