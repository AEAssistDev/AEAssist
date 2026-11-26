namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个充能池：共享同一套 <c>(RecastMs, MaxCharges)</c> 的一条或多条动作。
/// <para>
/// 单/AoE 两种形态共用充能池时（例如碎心箭与死亡箭雨同属复唱组 9），一周期总共只发那么多发，
/// 所以必须先按池聚合再算一遍 Δ——按动作各算一笔会把上界抬高将近一倍。
/// </para>
/// <para>
/// <see cref="DeclaredGroup"/> 表示池来自事实表的 <c>RecastGroup</c>（声明），不是按
/// <c>(recast, charges) + Aoe</c> 推断；<see cref="ProcGated"/> 来自动作的可用性前提，只影响注记。
/// </para>
/// </summary>
internal sealed record OpportunityPool(
    string Resource,
    IReadOnlyList<string> Members,
    long RecastMs,
    int Charges,
    decimal Potency,
    bool DeclaredGroup,
    bool ProcGated);
