namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **按世界线放大的机会节点**：把 <see cref="PlanRandomSampler"/> 包成
/// <see cref="IPlanRandomSource"/>，供搜索在"枚举场景"这条路径上使用。
///
/// <para>
/// 它替掉的正是 `floor(n·p)` 那条单轨迹（<see cref="PlanRandomSampler.Quadrature"/>）：
/// 那条轨迹的均值在线性收益下恰好对得上，但 14 次 80% 的**真期望是 11.2**，不是 11；
/// 而资源上限、阈值档位、连击长度这些非线性处更不能拿一条确定轨迹冒充期望。
/// 用它跑 N 条独立世界线再做加权平均，均值会随 N 收敛到真期望。
/// </para>
/// <para>
/// <b>它与 <see cref="PlanRandomSampler"/> 是同一个算术</b>——不新写一套哈希，
/// 否则"搜索里的运气"与"世界里的运气"会变成两份真相。差别只在语义：
/// 那个类型的世界线 seed 由运行时决定，这里的 seed 由场景枚举给出，可以复现、可以配对。
/// </para>
/// </summary>
public sealed class ScenarioRandomSource : IPlanRandomSource
{
    private readonly PlanRandomSampler _sampler;

    /// <summary>用一条世界线的 seed 建来源。</summary>
    /// <param name="seed">世界线种子；同一 seed 必须给同一批裁决。</param>
    public ScenarioRandomSource(ulong seed) => _sampler = new PlanRandomSampler(seed);

    /// <summary>这条世界线的 seed。</summary>
    public ulong Seed => _sampler.Seed;

    /// <inheritdoc />
    public bool TryJudge(in PlanRandomRequest request, out PlanRandomOutcome outcome)
    {
        if (!request.IsDeclared)
        {
            // 未声明不是"答不了"：没有待裁决判定时任何来源都给得出答案（`None`）。
            outcome = PlanRandomOutcome.None;
            return true;
        }

        outcome = _sampler.Judge(request.Key, request);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => $"scenario(seed={_sampler.Seed})";
}
