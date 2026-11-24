using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// episode 评估的唯一装配点：一份权重 × 一组场景 → 聚合目标与逐场结果。`baseline` / `eval` /
/// `trace` / `run` 都从这里进，所以「同一个跑批里在 AI 与手写规则表之间切」只有一份实现。
/// </summary>
internal static class EpisodeEvaluation
{
    // 同一套装配跑一组场景，返回聚合目标与每场结果。
    // 报告里的数字永远是未加权的原始值；聚合（120 秒率 + 加权平均）只有一份实现：`EpisodeSuite.Aggregate`。
    internal static (double Objective, EpisodeResult[] Results) EvaluateAll(
        EpisodeOptions episode, IReadOnlyList<EpisodeScenario> scenarios,
        Scenario.PolicyAssembly? assembly = null)
    {
        var policy = BardPolicy.Create(episode.ToPolicyOptions(assembly));
        var results = new EpisodeResult[scenarios.Count];
        for (var index = 0; index < scenarios.Count; index++)
            results[index] = RunOnce(policy, episode, scenarios[index]);

        return (EpisodeSuite.Aggregate(scenarios, results), results);
    }

    internal static EpisodeResult Evaluate(EpisodeOptions episode, EpisodeScenario scenario,
        Action<BardPolicy>? configure = null, Scenario.PolicyAssembly? assembly = null)
    {
        var policy = BardPolicy.Create(episode.ToPolicyOptions(assembly));
        configure?.Invoke(policy);
        return RunOnce(policy, episode, scenario);
    }

    /// <summary>
    /// 一组互相独立的场景并行跑，每场一份新 `BardPolicy`（策略跨场没有需要保留的状态）。
    /// 候选并行区之外才用它；内部再嵌一层只会把线程池撑爆。
    /// </summary>
    internal static EpisodeResult[] EvaluateIndependent(
        EpisodeOptions episode, IReadOnlyList<EpisodeScenario> scenarios, int workers,
        Scenario.PolicyAssembly? assembly = null)
    {
        var results = new EpisodeResult[scenarios.Count];
        if (workers <= 1 || scenarios.Count <= 1)
        {
            for (var index = 0; index < scenarios.Count; index++)
                results[index] = RunOnce(BardPolicy.Create(episode.ToPolicyOptions(assembly)), episode,
                    scenarios[index]);
            return results;
        }

        Parallel.For(
            0,
            scenarios.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(workers, scenarios.Count) },
            index => results[index] = RunOnce(
                BardPolicy.Create(episode.ToPolicyOptions(assembly)), episode, scenarios[index]));
        return results;
    }

    // 一篇 episode 的执行入口：AI 与手写规则表共用 `BardEpisodeRunner` 的调度/世界/记账，只有 rotation 不同。
    // 扰动的 GCD 余量在这里（建世界之前）落地；场景钉了 GCD 基准时场景优先，扰动的余量叠在它上面。
    private static EpisodeResult RunOnce(BardPolicy? policy, EpisodeOptions episode, EpisodeScenario scenario)
    {
        var perturbation = episode.PerturbSeed is { } perturbSeed
            ? TrainingPerturbation.For(perturbSeed, scenario)
            : (TrainingPerturbation?)null;
        var gcdDurationMs = scenario.GcdDurationMsFor(perturbation);
        return episode.Rotation == TrainerRotation.Handwritten
            ? new BardEpisodeRunner(new HandwrittenBardRotation(new BardControl()), episode.PullReady,
                    gcdDurationMs: gcdDurationMs, skillSpeed: episode.SkillSpeed,
                    lockProfile: episode.LockProfile)
                .Run(episode, scenario)
            : new BardEpisodeRunner(policy ?? throw new InvalidOperationException("AI rotation needs a policy."),
                    episode.OpenerPlanKey, episode.PullReady, gcdDurationMs: gcdDurationMs,
                    skillSpeed: episode.SkillSpeed, lockProfile: episode.LockProfile)
                .Run(episode, scenario);
    }

    internal static void ReportViolations(EpisodeResult result)
    {
        if (result.ControlViolations == 0)
            return;
        Console.WriteLine($"  !! {result.ControlViolations} submission(s) violated scenario '{result.Scenario}'");
    }
}
