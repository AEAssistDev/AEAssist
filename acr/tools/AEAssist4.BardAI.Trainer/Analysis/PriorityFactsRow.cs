namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一行「纯事实」的静态投影：由 <see cref="ActionEffectModel"/> 的动作账在「无 buff、无状态」时算出。
/// <see cref="RecastRate"/> 是复唱折算率，不是可达速率，更不是优先级；DoT 只把「新买到」的 tick 计入
/// <see cref="ApplicationPotency"/>，`refreshOnly` 的 tick 单列。
/// </summary>
internal sealed record PriorityFactsRow(
    string Key,
    string Category,
    double BasePotency,
    float RecastMs,
    int Charges,
    // 基础威力 × 1000 / 复唱；不是可达速率。
    double RecastRate,
    // `recast-bound`（只受复唱限制）或 `resource-gated`（有资源/状态前提）。
    string RateBasis,
    // 新买到的 DoT 总量（非 refreshOnly 的 tick 之和）。
    double DotNewPotency,
    // 只刷新、不新买的 DoT 总量（Iron Jaws 的两条）。
    double DotRefreshOnlyPotency,
    // 无状态投影：基础威力 + 新买到的 DoT。
    double ApplicationPotency,
    string Resource,
    string Requirement,
    string Tiers,
    string Note);
