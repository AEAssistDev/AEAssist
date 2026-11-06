using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>单副本诊断读数：与 P2-c 同口径的 <see cref="Reading"/>，外加世界提交数、宿主意图数、按动作施放与按 SourceId 威力。</summary>
/// <param name="Reading">P2-c 口径的副本读数。</param>
/// <param name="WorldSubmissions">世界成功提交总数（<c>ActionRequests</c>）。</param>
/// <param name="HostDecisions">宿主意图总数（GCD + oGCD）。</param>
/// <param name="PolicyCasts">策略按动作的施放意图次数。</param>
/// <param name="PolicyPotencyBySource">策略按 SourceId 的威力。</param>
public sealed record P2DiagReplicaResult(
    LearnedPolicyReplicaReading Reading,
    int WorldSubmissions,
    int HostDecisions,
    IReadOnlyDictionary<BardAction, int> PolicyCasts,
    IReadOnlyDictionary<uint, double> PolicyPotencyBySource);

