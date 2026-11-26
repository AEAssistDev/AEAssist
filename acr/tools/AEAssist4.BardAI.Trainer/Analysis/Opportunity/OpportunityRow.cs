using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 报告里的一行：一个 oGCD 充能池在 120 秒团辅周期上的相位稳定性、窗内可达发数、与结构威力上界。
/// <para>
/// <see cref="Members"/> 是这个池的全部成员 key：单体/AoE 共用同一个充能池的动作合成一行
/// （例如 <c>heartbreak-shot|rain-of-death</c>），其余动作的池就是自己（单元素数组）。
/// 池聚合后 <see cref="Potency"/> 取池内最高的一发——实际只会用其中一发，单发高的是上界。
/// </para>
/// <para>
/// <see cref="GrossPotencyPerCycle"/> 只乘池内最高威力，不含团辅倍率；它是上界，不是预期收益。
/// <see cref="NeedsTargetedReading"/> 由 <see cref="GrossPermille"/> 是否低于可测下限决定。
/// <see cref="Note"/> 只在对读数含义有额外解释时出现（例如 proc 门控的复唱），不参与任何算术。
/// </para>
/// </summary>
internal sealed record OpportunityRow(
    string Resource,
    string Kind,
    long RecastMs,
    int Charges,
    decimal Potency,
    bool PhaseStable,
    decimal CastsPerCycle,
    decimal BaselineInWindow,
    int BestInWindow,
    decimal DeltaPerCycle,
    decimal GrossPotencyPerCycle,
    decimal GrossPermille,
    bool NeedsTargetedReading,
    string Why,
    IReadOnlyList<string> Members,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null);
