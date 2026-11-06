using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>
/// 诊断闭环单副本：口径与 <see cref="LearnedPolicyClosedLoop.RunReplica"/> 相同（FightSchedule.Free、median GCD、
/// 日志推出的 ProcScript、ProcSeed、StepMs、两次求值），但使用 <see cref="P2DiagPolicyHost"/> 以支持特征消融与按动作计数。
/// 违规计数此处不做（无禁用判据，恒 0）。
/// </summary>
public static class P2DiagReplicaRunner
{
    /// <summary>跑一个副本。<paramref name="reference"/> 为同 parse 的参考读数（只读，用于分母与对照）。</summary>
    public static P2DiagReplicaResult Run(
        FflogsReferenceSequence parse,
        P2DiagReferenceParse reference,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary,
        int[] maskDims)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(reference);
        const string set = "reference-102";
        try
        {
            var gcd = ReferenceCadence.MedianGcd(parse.Actions);
            var rows = PrefixReplay.SortedRows(parse);
            var duration = parse.DurationMs;
            var world = TrainingWorld.Create(pullReady: true, gcdDurationMs: gcd);
            world.SetSchedule(FightSchedule.Free);
            world.SetDotTickPhase(0);
            world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
            world.DeclareProcSeed(Pi0Constants.ProcSeed);
            var host = new P2DiagPolicyHost(world, model, vocabulary, t => LearnedPolicyClosedLoop.ContextAt(rows, t, duration), maskDims);
            var pump = new WorldFramePump(world, host);
            var finished = pump.Run((int)duration, Pi0Constants.StepMs, evaluationsPerStep: 2);
            var potency = LearnedPolicyClosedLoop.SumPotency(world.DamageLog);
            var bySource = Pi0ClosedLoop.PotencyByAction(world.DamageLog);
            var completed = finished && !world.IsPlayerDead;
            var reading = new LearnedPolicyReplicaReading(
                set,
                parse.Rank,
                duration,
                reference.ReferencePotency,
                potency,
                reference.ReferencePotency > 0 ? potency / reference.ReferencePotency : double.NaN,
                host.GcdActions,
                host.OgcdActions,
                0,
                host.NoneChoices,
                completed,
                null);
            return new P2DiagReplicaResult(
                reading,
                world.ActionRequests,
                host.GcdActions + host.OgcdActions,
                new Dictionary<BardAction, int>(host.Casts),
                bySource);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            var reading = new LearnedPolicyReplicaReading(
                set, parse.Rank, parse.DurationMs, reference.ReferencePotency, 0, double.NaN, 0, 0, 0, 0, false, exception.Message);
            return new P2DiagReplicaResult(
                reading, 0, 0, new Dictionary<BardAction, int>(), new Dictionary<uint, double>());
        }
    }
}

