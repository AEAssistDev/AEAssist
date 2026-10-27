namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 样本所属的**随机场景**：固定 seed + 配对组标识。
///
/// <para>
/// 契约（<c>docs/contracts/planner-v1.md</c> "随机信息边界"）要求比较候选时用**配对**随机场景，
/// 否则抽样差异会被当成策略收益。配对组标识就是"这两个样本面对的是同一批随机"这件事的凭据，
/// 所以它必须进样本，而不是只留在生成脚本的变量名里。
/// </para>
/// <para>
/// <b>seed 只用于复现，不构成线上可知未来。</b>它是离线产物的一部分，绝不回灌成运行期输入——
/// 契约明令禁止"先知道 proc 结果再选择动作"的预知式规划。
/// </para>
/// </summary>
public readonly record struct PlanStochasticScenario(
    // 这个场景的种子（只用于离线复现）。
    long Seed,
    // 配对组标识：同一批随机下的样本共用它；空串表示未配对。
    string PairingId)
{
    /// <summary>未声明随机场景（离线确定性世界不需要 seed）。</summary>
    public static PlanStochasticScenario None { get; } = new(0, string.Empty);

    /// <summary>是否声明过随机场景（seed 为 0 且有配对组标识才算；空洞默认值不算）。</summary>
    public bool IsDeclared => !string.IsNullOrEmpty(PairingId);
}
