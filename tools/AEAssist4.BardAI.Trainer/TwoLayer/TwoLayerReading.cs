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
    IReadOnlyList<GreedyActionTally> ReferenceActions,
    // 三件自身爆发（猛者/战斗之声/光明神）同时在身的窗内，基础威力 ≥ 600 的 GCD 伤害次数（窗口对齐标签的数据源）。
    int BurstWindowGcds = 0,
    // 同一窗内、基础威力 ≥ 200 的 oGCD 伤害次数（KPI buff-covered-ogcds 的训练代理）。
    int BurstWindowOgcds = 0,
    // 两条 DoT 的覆盖率（与 BardEpisodeRunner 的 dot-uptime 同口径：DoT 威力 / (15 × 可计时长)，上限 1）。
    double DotUptime = 0d,
    // 独立 CD 技能的空转次数（代理：整场能放次数 − 实际提交，>0 部分求和）；越小越好，是 idle-aligned 的训练代理。
    double CdIdleCasts = 0d,
    // KPI 精确口径的 idle-free：自由组（九天/侧风/碎心/箭雨）按 dt÷世界复唱 积出的"丢掉几次施放"。
    double FreeIdleCasts = 0d,
    // KPI 精确口径的 idle-aligned：对齐组（猛者/战斗之声/光明神/纷乱/三首歌）的同一积分。
    double AlignedIdleCasts = 0d,
    // own-buff-align-share：基础威力 ≥ 600 的 GCD 伤害里，落在猛者窗内的威力占比（与 KPI 同口径）。
    double OwnBuffAlignShare = 0d,
    // 与 KPI burst-window-actions 同口径的窗内动作短缺总数（越接近 0 越好）。
    int BurstWindowShortfall = 0,
    // 整场爆发窗个数：窗越少期望动作也越少，这一项把「靠减少窗来降短缺」的捷径抵消掉。
    int BurstWindowCount = 0);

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

