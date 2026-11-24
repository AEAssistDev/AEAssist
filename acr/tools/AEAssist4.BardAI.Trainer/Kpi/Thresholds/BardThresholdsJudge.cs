namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 相对门槛的判定粒度表：哪些指标按指标比、哪些必须按动作比、哪些不判。表是代码常量、不从汇总 JSON 推，出处见 `docs/ai-acr/evaluation.md`「相对门槛」与 `docs/contracts/brd-kpi-v1.md`「读数怎么用」：空转类必须逐动作读，诊断线不单独判红。
/// </summary>
internal static class BardThresholdsJudge
{
    /// <summary>按指标比：参考侧读数与世界的量同口径（对齐 / 爆发 / DoT）。</summary>
    public const string Metric = "metric";

    /// <summary>按动作比：指标级读数会被「本场不该按的技能」占住（单体场次里的死亡箭雨）。</summary>
    public const string PerAction = "per-action";

    /// <summary>不判：诊断线或报告类指标，`R` 只作读数。</summary>
    public const string None = "none";

    /// <summary>
    /// 不可比动作：`heartbreak-shot`（36975）与 `rain-of-death`（117）共用复唱组 9，且该组每吃一次诗心减 7 500 ms；参考侧逐动作独立重放、只用静态 15 s，两边"满层等待"不是同一个量，所以保留读数但 `judge = none`。
    /// 复唱组与加速在 `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs`（`RecastGroup = 9`）与 `BardGaugeModel.cs`（`HeartbreakRecastGroup = 9`、`BalladRecastReductionMs = 7_500`）；`BardActions` 表没有复唱组字段。
    /// </summary>
    public static readonly IReadOnlyList<string> IncomparableActions = ["heartbreak-shot", "rain-of-death"];

    /// <summary>两侧都未测的指标：世界与参考侧都没有观测面，所以门槛文件里既不是 `masked` 也不是样本不足。出处见 `docs/contracts/brd-kpi-v1.md`「未测与近似」表与 `BardKpiCalculator` 的 `MuseGcdsReason` / `ControlBlockedGcdsReason`。</summary>
    public static readonly IReadOnlyList<string> BothSidesUntested = ["muse-gcds", "control-blocked-gcds"];

    /// <summary>该指标是不是「两侧都未测」。</summary>
    public static bool IsBothSidesUntested(string id)
    {
        for (var index = 0; index < BothSidesUntested.Count; index++)
        {
            if (string.Equals(BothSidesUntested[index], id, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>不可比动作的固定原因（进 thresholds JSON 的 `reason`；沿用契约措辞，不编新文案）。</summary>
    public const string IncomparableActionReason =
        "shares a charge group with heartbreak-shot (RecastGroup 9) and is hasted per Repertoire; "
        + "the reference replays the static 15 s recast";

    /// <summary>
    /// 指标 → 判定粒度。现有 24 条代理 KPI 全部降为诊断（`judge = none`）、不当门槛：判据换成北极星 `WeightedPotency / 120s`（`EpisodeResult.ObjectiveValue`），保留 `measured` 读数只做归因；判红只剩 <see cref="BardKpiGate.AddHardRows"/> 里与阈值无关的两条安全硬项（`control-violations` / `dot-uptime`）。
    /// 全部降级的原因：`buff-covered-ogcds` 是计数水分、`dot-snapshot-net` 两侧不同尺子，且代理行会把真实威力提升判成 regression。
    /// </summary>
    public static string ForMetric(string id) => None;

    /// <summary>动作是否在不可比清单里（ordinal 比较；动作键是 `BardActions` 的 `Key`）。</summary>
    public static bool IsIncomparableAction(string action)
    {
        for (var index = 0; index < IncomparableActions.Count; index++)
        {
            if (string.Equals(IncomparableActions[index], action, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
