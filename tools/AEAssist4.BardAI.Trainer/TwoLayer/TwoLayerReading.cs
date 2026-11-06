using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>两层闭环单副本读数：R、提交次数、控制违规、L1 自有的观测（Fire 次数、目标回退）。</summary>
public sealed record TwoLayerReplicaReading(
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
    int FireSubmissions,
    int TargetFallbacks,
    int DirectiveChanges,
    bool Completed,
    string? Error,
    IReadOnlyList<GreedyActionTally> PolicyActions,
    IReadOnlyList<GreedyActionTally> ReferenceActions);

/// <summary>两层闭环单集汇总：R 的中位与 bootstrap 上下界、违规与完成数、Fire/回退计数。</summary>
public sealed record TwoLayerSetSummary(
    string Set,
    int Copies,
    double Median,
    double LowerOneSided95,
    double UpperOneSided95,
    int ControlViolations,
    int Completed,
    int NoneChoices,
    int FireSubmissions,
    int TargetFallbacks,
    IReadOnlyList<TwoLayerReplicaReading> Replicas);

/// <summary>按动作（或 DoT）汇总的施放次数与威力：策略 vs 参考。</summary>
public sealed record TwoLayerActionRow(
    string Action,
    bool IsDot,
    int PolicyCasts,
    int ReferenceCasts,
    double PolicyPotency,
    double ReferencePotency,
    double PotencyDelta);

/// <summary>两层架构报告（artifacts/reports/two-layer/two-layer-report.json）。</summary>
public sealed record TwoLayerEvalReport(
    string Schema,
    string Directive,
    string L1,
    string AoeMode,
    string AoeNote,
    int BootstrapResamples,
    ulong BootstrapSeed,
    IReadOnlyList<TwoLayerSetSummary> Sets,
    IReadOnlyList<TwoLayerActionRow> HeldOutActionTable,
    IReadOnlyList<string> Deviations);

/// <summary>L2 的占位实现：把"指挥"写成一组静态位，供 G0/G1 的读数对齐用。</summary>
public static class TwoLayerDirectives
{
    /// <summary>G0：放行全开（L2 不存在）。</summary>
    public static readonly BardDirective ReleaseEverything = BardDirective.ReleaseEverything;

    /// <summary>构造"按位点着"的指挥：参数是组与是否点着。</summary>
    public static BardDirective Of(params ReadOnlySpan<(BardDirectiveGroup Group, bool On)> bits)
    {
        var directive = BardDirective.ReleaseEverything;
        foreach (var (group, on) in bits)
            directive = directive.With(group, on);
        return directive;
    }
}

