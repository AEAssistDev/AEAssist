namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 相对门槛的判定粒度表：哪些指标的 `R` 按指标比、哪些必须按动作比、哪些不判。
/// 这张表是代码常量，不从汇总 JSON 推——出处是 `docs/ai-acr/evaluation.md` 的「相对门槛」一节与
/// `docs/contracts/brd-kpi-v1.md` 的「读数怎么用」：空转类必须逐动作读，诊断线不单独判红。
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
    /// 不可比动作：`heartbreak-shot`（36975）与 `rain-of-death`（117）共用复唱组 9，
    /// 且那一组每吃一次诗心就减 7 500 ms；参考侧逐动作独立重放、只用静态 15 s。
    /// 两边的「满层等待」不是同一个量，所以它们保留读数但 `judge = none`。
    /// 出处：复唱组与加速在 `test/AEAssist4.Simulation/SimulatedActionSpec.cs`（`RecastGroup = 9` 的
    /// bloodletter / rain-of-death / heartbreak-shot）与 `test/AEAssist4.Simulation/BardGaugeModel.cs`
    /// （`HeartbreakRecastGroup = 9`、`BalladRecastReductionMs = 7_500`）——`BardActions` 表没有复唱组字段；
    /// 读法见 `docs/ai-acr/evaluation.md`「相对门槛」第 1 条与 `docs/contracts/brd-kpi-v1.md`
    /// 「动作行是逐动作独立重放的，不模拟复唱组共享」。
    /// </summary>
    public static readonly IReadOnlyList<string> IncomparableActions = ["heartbreak-shot", "rain-of-death"];

    /// <summary>
    /// 两侧都未测的指标：世界侧与参考侧都没有观测面，所以门槛文件里既不是 `masked`
    /// （参考侧拿不到）也不是样本不足。出处：`docs/contracts/brd-kpi-v1.md` 的「未测与近似」表与
    /// `BardKpiCalculator` 的两条契约原因（`MuseGcdsReason` / `ControlBlockedGcdsReason`）。
    /// </summary>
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
    /// 指标 → 判定粒度。按指标比的含 DoT 与爆发两组，加上 `cd-skill-coverage` 与 `buff-covered-*`（用户 m00533 要求加判据，
    /// buff 口径只用自身 buff）；按动作比三个；其余（含两条诊断线与 `dot-casts`）不判：
    /// `empyreal-drift` 与 `first-use-offset` 都是诊断线，`evaluation.md` 明确「不单独判红」，
    /// 判据随 `idle-free` / `idle-aligned`——读数保留（`status = measured`、`r` / CI 照出），只是不进 A7 判红。
    /// </summary>
    public static string ForMetric(string id) => id switch
    {
        "burst-window-actions" or "own-buff-align-share" or "dot-uptime" or "dot-snapshot-net"
            or "cd-skill-coverage" or "buff-covered-gcds" or "buff-covered-ogcds" => Metric,
        "idle-free" or "idle-aligned" or "dot-clip-per-min" => PerAction,
        _ => None,
    };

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
