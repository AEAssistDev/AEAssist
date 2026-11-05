using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>单份 parse 的数据集产出（决策点 + 计数）。</summary>
public sealed record Pi0ParseDataset(
    IReadOnlyList<Pi0DecisionPoint> Points,
    int GcdAnchors,
    int ForcedGcd,
    int ForcedOgcd);

/// <summary>
/// π₀ 数据集构建：对单份 parse 用 <see cref="DirectWorldReplay"/> 逐行重放（FightSchedule.Free、CRN 种子固定、
/// 步长 <see cref="Pi0Constants.StepMs"/>），在每条 GCD 行产出一对决策点。
/// </summary>
public static class Pi0Dataset
{
    /// <summary>构建一份 parse 的决策点。<paramref name="labelN"/> = oGCD 标签的前瞻槽数（主 N=1，敏感性 N=3）。</summary>
    public static Pi0ParseDataset BuildParse(FflogsReferenceSequence parse, string set, int parseIndex, int labelN)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var sorted = Pi0Labels.Executable(parse.Actions);
        var anchors = new Dictionary<FflogsReferenceSequence.ActionRow, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < sorted.Count; index++)
        {
            if (sorted[index].Kind != "gcd")
                continue;
            anchors[sorted[index]] = Pi0Labels.OgcdLabelAt(sorted, index, labelN);
        }

        var observer = new Pi0DatasetObserver(set, parseIndex, parse.DurationMs, anchors);
        DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: DecisionDatasetRunner.MedianGcd(parse.Actions),
            dotPhaseMs: 0,
            stepMs: Pi0Constants.StepMs,
            procScript: ProcScriptDeriver.Derive(parse.Actions),
            observer: observer,
            procSeed: Pi0Constants.ProcSeed);
        return new Pi0ParseDataset(observer.Points, anchors.Count, observer.ForcedGcd, observer.ForcedOgcd);
    }
}
