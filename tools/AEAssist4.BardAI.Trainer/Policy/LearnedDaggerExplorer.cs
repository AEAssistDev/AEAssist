using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-d 单副本探索：与 <see cref="LearnedPolicyClosedLoop.RunReplica"/> 同一世界设置（FightSchedule.Free、中位 GCD、ProcScript、ProcSeed、步长、同帧两次求值），
/// 但决策宿主换成 <see cref="LearnedDaggerExploreHost"/>（ε-贪心），并记录实际提交的动作形成探索轨迹。
/// 不计算威力读数（探索只为产生状态），不做违规判定（违规门在闭环复评中做）。
/// </summary>
public static class LearnedDaggerExplorer
{
    /// <summary>对一份 parse 跑一次 ε-贪心探索，返回探索轨迹。</summary>
    public static LearnedDaggerExplorationResult Explore(
        FflogsReferenceSequence parse,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary,
        int epsilonPercent,
        ulong exploreSeed)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vocabulary);
        var gcd = DecisionDatasetRunner.MedianGcd(parse.Actions);
        var rows = PrefixReplay.SortedRows(parse);
        var duration = parse.DurationMs;
        var world = TrainingWorld.Create(pullReady: true, gcdDurationMs: gcd);
        world.SetSchedule(FightSchedule.Free);
        world.SetDotTickPhase(0);
        world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
        world.DeclareProcSeed(Pi0Constants.ProcSeed);
        var host = new LearnedDaggerExploreHost(
            world, model, vocabulary, t => LearnedPolicyClosedLoop.ContextAt(rows, t, duration), epsilonPercent, exploreSeed);
        var recorder = new LearnedDaggerTrajectoryRecorder(world, host);
        var pump = new WorldFramePump(world, host);
        pump.Run((int)duration, Pi0Constants.StepMs, evaluationsPerStep: 2, onFrame: _ => recorder.Observe());
        recorder.Observe();

        var trajectory = parse with
        {
            Actions = recorder.Rows.OrderBy(row => row.T).ToList(),
            DurationMs = duration,
        };
        return new LearnedDaggerExplorationResult(
            trajectory,
            host.EpsilonPicks,
            host.GreedyPicks,
            host.NoneChoices,
            host.Decisions.Count,
            recorder.MissedSubmissions);
    }
}
