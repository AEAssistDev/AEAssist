using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// episode 评估的**唯一**装配点：一份权重 × 一组场景 → 聚合目标与逐场结果。`baseline` / `eval` /
/// `trace` / `train` 都从这里进，所以「同一个跑批里在 AI 与手写规则表之间切」只有一份实现。
/// 入口是 `EvaluateAll`（整族）与 `Evaluate`（单场）；`RunOnce` 才是真正建 runner 的那一步。
/// </summary>
internal static class EpisodeEvaluation
{
    // 同一份权重跑一组场景，返回聚合目标与每场结果。
    // 权重只影响**选择**，不影响任何单场读数；报告里的数字永远是未加权的原始值。
    // 聚合（120 秒折算 + 加权平均）只有一份实现：`EpisodeSuite.Aggregate`，训练族与选择集共用。
    internal static (double Objective, EpisodeResult[] Results) EvaluateAll(
        float[] weights, EpisodeOptions episode, IReadOnlyList<EpisodeScenario> scenarios)
    {
        // P4：plan 层开关随这一场的 `EpisodeOptions` 走（默认 `Off` = 不建层，读数与 P4 之前逐位相同）。
        // 实验臂（`--plans` / `--gcd-arbitration`）已移入包的 `Experimental/`（A8b-3）。
        var policy = BardPolicy.Create(episode.ToPolicyOptions(weights));
        var results = new EpisodeResult[scenarios.Count];
        for (var index = 0; index < scenarios.Count; index++)
            results[index] = RunOnce(policy, episode, scenarios[index]);

        return (EpisodeSuite.Aggregate(scenarios, results), results);
    }

    internal static EpisodeResult Evaluate(float[] weights, EpisodeOptions episode, EpisodeScenario scenario,
        Action<BardPolicy>? configure = null)
    {
        // 实验臂（`--plans` / `--gcd-arbitration`）已移入包的 `Experimental/`（A8b-3）。
        var policy = BardPolicy.Create(episode.ToPolicyOptions(weights));
        configure?.Invoke(policy);
        return RunOnce(policy, episode, scenario);
    }

    // 一篇 episode 的执行入口：**同一个跑批里可以在 AI 与手写规则表之间切**。
    // 两条路径共用 `BardEpisodeRunner` 的调度/世界/记账，只有 rotation 不同——这是"AI vs 手写"可比的前提。
    private static EpisodeResult RunOnce(BardPolicy? policy, EpisodeOptions episode, EpisodeScenario scenario) =>
        episode.Rotation == TrainerRotation.Handwritten
            ? new BardEpisodeRunner(new HandwrittenBardRotation(new BardControl()), episode.PullReady).Run(episode, scenario)
            : new BardEpisodeRunner(policy ?? throw new InvalidOperationException("AI rotation needs a policy."),
                episode.OpenerPlanKey, episode.PullReady).Run(episode, scenario);

    internal static void ReportViolations(EpisodeResult result)
    {
        if (result.ControlViolations == 0)
            return;
        Console.WriteLine($"  !! {result.ControlViolations} submission(s) violated scenario '{result.Scenario}'");
    }
}
