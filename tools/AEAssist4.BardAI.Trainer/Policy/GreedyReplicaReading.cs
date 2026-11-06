namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>单个动作（或 DoT 状态）在一副本内的统计：提交次数、伤害事件数（段数计入）、威力合计。<see cref="IsDot"/> 为 true 时 <see cref="Action"/> 是 DoT 名。</summary>
public sealed record GreedyActionTally(string Action, bool IsDot, int Casts, int Events, double Potency);

/// <summary>贪心基线单副本读数：策略威力 / 同副本参考威力、提交次数、控制违规、NONE 次数、完成标记与按动作拆分。</summary>
public sealed record GreedyReplicaReading(
    string Set,
    int Rank,
    long DurationMs,
    double ReferencePotency,
    double PolicyPotency,
    double Ratio,
    int GcdSubmissions,
    int OgcdSubmissions,
    int ControlViolations,
    int NoneChoices,
    bool Completed,
    string? Error,
    IReadOnlyList<GreedyActionTally> PolicyActions,
    IReadOnlyList<GreedyActionTally> ReferenceActions);
