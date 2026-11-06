using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// 把 G1（参考推导指令）当监督信号：跑参考副本时同时记录每个决策点的特征与位图。
///
/// <para>
/// G1 只在闭环评估里作上界代理（它逐决策偷看参考动作，R 到 0.98），但同一份标签可以离线蒸馏：
/// 状态 → 位图是确定性映射，模型学它就能在不看参考的推理期复现"按时开爆发、按时续 DoT"的节奏。
/// 与反事实 DAgger 的差别是标签密度（每步 10 位都有标签）与标签含义（模仿而非因果）。
/// </para>
/// </summary>
public sealed class TeacherDirectiveProvider
{
    private readonly BardPlanningKernel _kernel;
    private readonly ReferenceDirectiveProvider _teacher;
    private readonly GreedyCandidate[] _candidates = new GreedyCandidate[GreedyCandidates.Capacity];
    private readonly float[] _features = new float[DirectiveFeatures.Length];
    private readonly long _sampleIntervalMs;
    private readonly long[] _lastSampleMs = [-1, -1];
    private readonly BardDirective[] _lastDirective = [BardDirective.Empty, BardDirective.Empty];

    public TeacherDirectiveProvider(BardPlanningKernel kernel, ReferenceDirectiveProvider teacher, long sampleIntervalMs = 1000)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(teacher);
        _kernel = kernel;
        _teacher = teacher;
        _sampleIntervalMs = Math.Max(0, sampleIntervalMs);
        Samples = new List<DirectiveSample>();
    }

    /// <summary>本副本收集到的模仿样本（每个决策点 10 条，每组一条）。</summary>
    public List<DirectiveSample> Samples { get; }

    /// <summary>决策次数。</summary>
    public int Calls { get; private set; }

    /// <summary>按 G1 给出指令，并在同一状态上记一组监督标签。</summary>
    public BardDirective For(in PlannerState state, PlanActionKind lane)
    {
        var directive = _teacher.For(state, lane);
        Calls++;
        var slot = lane == PlanActionKind.Ogcd ? 1 : 0;
        var changed = directive != _lastDirective[slot];
        var due = _lastSampleMs[slot] < 0 || state.NowMs - _lastSampleMs[slot] >= _sampleIntervalMs;
        if (!changed && !due)
            return directive;

        _lastDirective[slot] = directive;
        _lastSampleMs[slot] = state.NowMs;
        DirectiveFeatures.Build(_kernel, state, lane, BardDirective.ReleaseEverything, _candidates, _features);
        var features = (float[])_features.Clone();
        foreach (var group in Enum.GetValues<BardDirectiveGroup>())
        {
            if (group is BardDirectiveGroup.None)
                continue;

            Samples.Add(new DirectiveSample(lane, group, directive.Has(group), 1f, state.NowMs, features));
        }

        return directive;
    }
}

