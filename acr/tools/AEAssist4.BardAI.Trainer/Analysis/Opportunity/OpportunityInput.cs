namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 探索器的输入：一个充能池的复唱/充能/威力，加上团辅周期与窗长。全部字段都是标量，
/// 所以 <see cref="OpportunityMath.Evaluate"/> 是纯函数，测试不用建世界、不用读动作表。
/// <para>
/// <see cref="Members"/> 为 <c>null</c> 表示这个池就是 <see cref="Resource"/> 自己；
/// <see cref="ProcGated"/> 是事实（动作有可用性前提），只用来决定要不要挂 <c>note</c>，不参与算术。
/// </para>
/// </summary>
internal sealed record OpportunityInput(
    string Resource,
    string Kind,
    long RecastMs,
    int Charges,
    decimal Potency,
    long CycleMs,
    long WindowMs,
    decimal CyclePotency,
    bool ProcGated = false,
    IReadOnlyList<string>? Members = null);
