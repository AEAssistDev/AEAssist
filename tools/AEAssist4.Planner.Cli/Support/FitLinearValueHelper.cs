using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.Planner.Cli;

/// <summary>
/// 线性价值函数拟合辅助类。
/// </summary>
internal static class FitLinearValueHelper
{
    /// <summary>在可达状态上拟合一个线性 V（一次性训练成本，bench 不把它计入每帧读数）。</summary>
    internal static PlanLinearValue FitLinearValue(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        Span<PlanAction> candidateBuffer)
    {
        var reachable = new PlannerState[512];
        var reachCount = PlanCoverage.EnumerateReachable(
            kernel, [state], depth: 3, reachable, default, candidateBuffer, out _);

        var window = horizonMs - state.NowMs;
        var features = new List<float[]>();
        var targets = new List<float>();
        for (var index = 0; index < reachCount; index++)
        {
            var sample = reachable[index];
            var sampleHorizon = sample.NowMs + window;
            var target = BardExactValue.ReturnToGo(
                kernel, sample, sampleHorizon, PlanOracleLimits.Small, candidateBuffer);
            if (float.IsNaN(target))
                continue;
            features.Add(PlanLinearValue.FeaturesOf(sample, sampleHorizon));
            targets.Add(target);
        }

        return PlanLinearValue.Fit(features.ToArray(), targets.ToArray());
    }
}
