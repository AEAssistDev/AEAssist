using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>参考侧的逐 parse 读数（Q1 的参考一边）：参考威力、按 SourceId 的威力、按动作的施放次数（gcd/ogcd 且在技能表内）。只用于评估。</summary>
/// <param name="Rank">parse 排名。</param>
/// <param name="ReferencePotency">参考重放威力（与 P2-c 的 R 分母同口径）。</param>
/// <param name="ReferenceBySource">参考重放按 SourceId 的威力（直接伤害为动作 id，DoT 为状态 id）。</param>
/// <param name="RefCasts">参考施放次数（日志 kind 为 gcd/ogcd 且能映射到 BardAction）。</param>
public sealed record P2DiagReferenceParse(
    int Rank,
    double ReferencePotency,
    IReadOnlyDictionary<uint, double> ReferenceBySource,
    IReadOnlyDictionary<BardAction, int> RefCasts)
{
    /// <summary>对一个 parse 做参考重放与施放计数。</summary>
    public static P2DiagReferenceParse Build(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var potency = Pi0ClosedLoop.ReferencePotency(parse);
        var bySource = Pi0ClosedLoop.ReferenceByAction(parse);
        var casts = new Dictionary<BardAction, int>();
        foreach (var row in parse.Actions)
        {
            if (row.Kind is not ("gcd" or "ogcd"))
                continue;
            if (!Pi0Candidates.TryActionOf(row.Id, out var action))
                continue;
            casts[action] = casts.GetValueOrDefault(action) + 1;
        }

        return new P2DiagReferenceParse(parse.Rank, potency, bySource, casts);
    }
}

