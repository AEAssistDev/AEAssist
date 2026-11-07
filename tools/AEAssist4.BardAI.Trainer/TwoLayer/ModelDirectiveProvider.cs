using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>一次 L2 决策的快照（反事实训练与评估的样本单位）。</summary>
public sealed record DirectiveSnapshot(
    int Index,
    PlanActionKind Lane,
    long NowMs,
    float[] Features,
    BardDirective Directive);

/// <summary>
/// 模型版 L2：把 <see cref="DirectiveFeatures"/> 喂给 <see cref="DirectiveNet"/> 得位图。
///
/// <para>
/// 同一个实例可以当记录器（<see cref="Record"/> 非空时每次决策留快照）也可以当反事实探针
/// （<see cref="PatchStart"/> 指定从第几次决策起、把哪一位强制成什么值、持续多少次）。两者共用同一个
/// 决策计数，因此"第几次决策"在基线跑与探针跑之间是同一个坐标——这正是 CRN 对比需要的对齐。
/// </para>
/// </summary>
public sealed class ModelDirectiveProvider
{
    private readonly BardPlanningKernel _kernel;
    private readonly GreedyCandidate[] _candidates = new GreedyCandidate[GreedyCandidates.Capacity];
    private readonly float[] _features = new float[DirectiveFeatures.Length];

    /// <summary>构造：kernel 用于枚举候选算 Gain，初始位策略给定。</summary>
    public ModelDirectiveProvider(BardPlanningKernel kernel, DirectiveNet net)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        Net = net ?? throw new ArgumentNullException(nameof(net));
    }

    /// <summary>当前位策略。</summary>
    public DirectiveNet Net { get; set; }

    /// <summary>决策计数（每次 <see cref="For"/> 自增一）。</summary>
    public int Calls { get; private set; }

    /// <summary>非空时每次决策追加一份快照。</summary>
    public List<DirectiveSnapshot>? Record { get; set; }

    /// <summary>探针起始决策序号；负数表示不探针。</summary>
    public int PatchStart { get; set; } = -1;

    /// <summary>探针强制的组。</summary>
    public BardDirectiveGroup PatchGroup { get; set; }

    /// <summary>探针对该组置开（true）还是置关（false）。</summary>
    public bool PatchOn { get; set; }

    /// <summary>探针持续的决策次数（0 表示不限）。</summary>
    public int PatchHold { get; set; }

    /// <summary>
    /// 探针按时间截止：非 0 时探针只在 <c>state.NowMs &lt; PatchUntilMs</c> 内有效（与 <see cref="PatchHold"/> 同时给时都要满足）。
    /// 窗口价值标定用它表示“把这组按到窗口开始”。
    /// </summary>
    public long PatchUntilMs { get; set; }

    /// <summary>探针真正改动了位图的决策次数（0 说明探针没生效，ΔR 恒 0 不可信）。</summary>
    public int PatchChanges { get; private set; }

    /// <summary>按状态与车道给出位图；记录/探针都发生在这里。</summary>
    public BardDirective For(in PlannerState state, PlanActionKind lane)
    {
        Calls++;
        var baseDirective = BardDirective.ReleaseEverything;
        DirectiveFeatures.Build(_kernel, in state, lane, in baseDirective, _candidates, _features);
        var directive = Net.Decide(_features);

        if (PatchStart >= 0)
        {
            // long 运算：PatchHold 为 0（不限）时 PatchStart + int.MaxValue 会在 int 里溢出成负数，探针整段失效。
            var span = PatchHold <= 0 ? long.MaxValue / 2 : PatchHold;
            var inTime = PatchUntilMs == 0 || state.NowMs < PatchUntilMs;
            if (Calls > PatchStart && Calls <= (long)PatchStart + span && inTime)
            {
                var patched = directive.With(PatchGroup, PatchOn);
                if (patched != directive)
                    PatchChanges++;
                directive = patched;
            }
        }

        Record?.Add(new DirectiveSnapshot(Calls, lane, state.NowMs, (float[])_features.Clone(), directive));
        return directive;
    }
}

