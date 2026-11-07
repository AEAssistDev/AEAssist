using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// episode 评估的唯一装配点：一份权重 × 一组场景 → 聚合目标与逐场结果。`baseline` / `eval` /
/// `trace` / `train` 都从这里进，所以「同一个跑批里在 AI 与手写规则表之间切」只有一份实现。
/// 入口是 `EvaluateAll`（整族）与 `Evaluate`（单场）；`RunOnce` 才是真正建 runner 的那一步。
/// </summary>
internal static class EpisodeEvaluation
{
    // 同一份权重跑一组场景，返回聚合目标与每场结果。
    // 权重只影响选择，不影响任何单场读数；报告里的数字永远是未加权的原始值。
    // 聚合（120 秒折算 + 加权平均）只有一份实现：`EpisodeSuite.Aggregate`，训练族与选择集共用。
    internal static (double Objective, EpisodeResult[] Results) EvaluateAll(
        float[] weights, EpisodeOptions episode, IReadOnlyList<EpisodeScenario> scenarios)
    {
        // 实验臂（`--plans` / `--gcd-arbitration`）已随 X0 删除；这里的装配只剩单通道。
        var policy = BardPolicy.Create(episode.ToPolicyOptions(weights));
        var results = new EpisodeResult[scenarios.Count];
        for (var index = 0; index < scenarios.Count; index++)
            results[index] = RunOnce(policy, episode, scenarios[index]);

        return (EpisodeSuite.Aggregate(scenarios, results), results);
    }

    // 与 `EvaluateAll` 同义，但场景之间并行：给 `train` 里那些已经不在候选并行区里的评估用
    //（每代选优、末代的标准/留出场次）。候选并行区内部仍必须用 `EvaluateAll`——嵌一层 `Parallel.For`
    // 只会把线程池撑爆，见 `EvaluateIndependent`。
    internal static (double Objective, EpisodeResult[] Results) EvaluateAllIndependent(
        float[] weights, EpisodeOptions episode, IReadOnlyList<EpisodeScenario> scenarios, int workers)
    {
        var results = EvaluateIndependent(weights, episode, scenarios, workers);
        return (EpisodeSuite.Aggregate(scenarios, results), results);
    }

    internal static EpisodeResult Evaluate(float[] weights, EpisodeOptions episode, EpisodeScenario scenario,
        Action<BardPolicy>? configure = null, DirectiveNet? net = null)
    {
        // 实验臂（`--plans` / `--gcd-arbitration`）已随 X0 删除；这里的装配只剩单通道。
        var policy = BardPolicy.Create(episode.ToPolicyOptions(weights, net));
        configure?.Invoke(policy);
        return RunOnce(policy, episode, scenario);
    }

    /// <summary>
    /// 一组互相独立的场景并行跑。每场一份新 `BardPolicy`：策略跨场没有需要保留的状态（同一份权重、
    /// 同一份观测口径），2026-10-26 已按「每场新 policy」与「整族共用一个 policy」逐场对数，读数逐位相同
    /// （selection 5 场全部相同，aggregate 29 058.59；换成当前世界采样后是 29 092.31，这条结论不变）。
    /// 候选并行区之外才用它：`train` 的每代选优 / 末代报告（那些调用在 `Parallel.For` 之后或之前），
    /// 以及 `eval --suite`。候选并行区内部不要用——再嵌一层只会把线程池撑爆。
    /// </summary>
    internal static EpisodeResult[] EvaluateIndependent(
        float[] weights, EpisodeOptions episode, IReadOnlyList<EpisodeScenario> scenarios, int workers)
    {
        var results = new EpisodeResult[scenarios.Count];
        if (workers <= 1 || scenarios.Count <= 1)
        {
            for (var index = 0; index < scenarios.Count; index++)
                results[index] = RunOnce(BardPolicy.Create(episode.ToPolicyOptions(weights)), episode, scenarios[index]);
            return results;
        }

        Parallel.For(
            0,
            scenarios.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(workers, scenarios.Count) },
            index => results[index] = RunOnce(
                BardPolicy.Create(episode.ToPolicyOptions(weights)), episode, scenarios[index]));
        return results;
    }

    // 一篇 episode 的执行入口：同一个跑批里可以在 AI 与手写规则表之间切。
    // 两条路径共用 `BardEpisodeRunner` 的调度/世界/记账，只有 rotation 不同——这是"AI vs 手写"可比的前提。
    // 扰动的 GCD 余量在这里（建世界之前）落地；DoT 相位 / 队友窗 / 目标寿命由 `Run` 按同一个纯函数补齐。
    // 不开扰动时 `perturbation` 是 null，构造函数收到的 null 与没有这个参数逐位相同。
    private static EpisodeResult RunOnce(BardPolicy? policy, EpisodeOptions episode, EpisodeScenario scenario)
    {
        var perturbation = episode.PerturbSeed is { } perturbSeed
            ? TrainingPerturbation.For(perturbSeed, scenario)
            : (TrainingPerturbation?)null;
        return episode.Rotation == TrainerRotation.Handwritten
            ? new BardEpisodeRunner(new HandwrittenBardRotation(new BardControl()), episode.PullReady,
                    gcdDurationMs: perturbation?.GcdDurationMs)
                .Run(episode, scenario)
            : new BardEpisodeRunner(policy ?? throw new InvalidOperationException("AI rotation needs a policy."),
                    episode.OpenerPlanKey, episode.PullReady, gcdDurationMs: perturbation?.GcdDurationMs)
                .Run(episode, scenario);
    }

    internal static void ReportViolations(EpisodeResult result)
    {
        if (result.ControlViolations == 0)
            return;
        Console.WriteLine($"  !! {result.ControlViolations} submission(s) violated scenario '{result.Scenario}'");
    }
}

