using System.Globalization;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一个动作或一段推进**结算完成后的完整转移结果**：
/// <c>nextState + emittedEvents + nextRandomRequest + validity</c>
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.2）。
///
/// <para>
/// <b>为什么单独一个类型而不是多 out 参数。</b>§4.2 点名"<c>ApplyAction</c> 与
/// <c>AdvanceTo</c> 必须用同一套结算规则"。用同一种返回值形状，才能让调用方对两者
/// 写同一段消费代码；多 out 参数会让它们悄悄长成两个函数。
/// </para>
/// <para>
/// <b>名字为什么不是 <c>PlanTransition</c>。</b>那个名字在宿主契约里已经存在
/// （<c>PlanTransition</c> 属于 <c>AEAssist4.CombatRoutine.Contracts</c>，描述投递历史），
/// 共享 Planning 侧再用同名会让有别名引用的测试与读者都分不清。
/// </para>
/// <para>
/// <b>不可行不是异常。</b>转移不成立（动作非法、目标已消失）返回
/// <see cref="Invalid"/>，<see cref="NextState"/> 等于入口状态——调用方据此跳过分支，
/// 而不是靠捕获异常来控流（热路径上异常代价不可接受）。
/// </para>
/// </summary>
public readonly struct PlanTransitionResult
{
    /// <summary>构造一个成立的转移。</summary>
    public PlanTransitionResult(
        in PlannerState nextState,
        long effectiveAtMs,
        float reward,
        in PlanRandomRequest randomRequest)
    {
        IsValid = true;
        NextState = nextState;
        EffectiveAtMs = effectiveAtMs;
        Reward = reward;
        RandomRequest = randomRequest;
        Reason = null;
    }

    private PlanTransitionResult(in PlannerState unchangedState, string reason)
    {
        IsValid = false;
        NextState = unchangedState;
        EffectiveAtMs = PlannerClock.UnknownMs;
        Reward = float.NaN;
        RandomRequest = PlanRandomRequest.None;
        Reason = reason;
    }

    private PlanTransitionResult(in PlannerState unchangedState, in PlanRandomRequest randomRequest)
    {
        IsValid = false;
        NextState = unchangedState;
        EffectiveAtMs = PlannerClock.UnknownMs;
        Reward = float.NaN;
        RandomRequest = randomRequest;
        Reason = "awaiting a random outcome";
    }

    /// <summary>转移不成立：<see cref="NextState"/> 就是入口状态，<see cref="Reason"/> 说明原因。</summary>
    public static PlanTransitionResult Invalid(in PlannerState unchangedState, string reason) =>
        new(unchangedState, reason ?? "invalid transition");

    /// <summary>
    /// 转移**走到一半需要世界裁决**：这条世界线在 <see cref="PlanRandomRequest.AtMs"/> 那一刻
    /// 遇到一个还没被裁决的随机判定，于是停下、把分布交回（§4.3 的显式 outcome）。
    ///
    /// <para>
    /// <b>与 <see cref="Invalid"/> 的区别是"这不是死路"。</b>不成立意味着"这条路本来就不通"
    /// （动作非法、目标没了、收益读不出），调用方该剪枝；这里意味着"缺一个输入"，
    /// 调用方拿到 <see cref="RandomRequest"/> 之后要么向世界要裁决再来一次，要么在规划侧
    /// 换成 <see cref="PlanRandomPolicy.Quadrature"/> 求期望。把两者混成一个会让搜索
    /// 把"还不知道"读成"不可能"，于是带随机的分支整体消失而没有任何断言看得见。
    /// </para>
    /// <para>
    /// <see cref="NextState"/> 仍是**入口状态**：半条转移不提交。随机判定之后的结算
    /// （诗心层数、复唱推进）依赖裁决结果，先提交一半就是造一个既没发生也不干净的状态。
    /// </para>
    /// </summary>
    public static PlanTransitionResult Pending(in PlannerState unchangedState, in PlanRandomRequest randomRequest) =>
        new(unchangedState, randomRequest);

    /// <summary>转移是否成立。</summary>
    public bool IsValid { get; }

    /// <summary>结算后的状态；不成立时等于入口状态。</summary>
    public PlannerState NextState { get; }

    /// <summary>这个动作真正生效的时刻；推进转移时是落点时刻。不成立时 <c>UnknownMs</c>。</summary>
    public long EffectiveAtMs { get; }

    /// <summary>这段转移的奖励；不成立时 <c>NaN</c>（**不是 0**，0 是"确实没有收益"）。</summary>
    public float Reward { get; }

    /// <summary>这段转移产生的待裁决随机判定；没有就是 <see cref="PlanRandomRequest.None"/>。</summary>
    public PlanRandomRequest RandomRequest { get; }

    /// <summary>不成立时的原因；成立时为 <c>null</c>。</summary>
    public string? Reason { get; }

    /// <summary>是否有待外部裁决的随机判定。</summary>
    public bool NeedsRandomOutcome => RandomRequest.IsDeclared;

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。</summary>
    public override string ToString() => IsValid
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"valid at={EffectiveAtMs} reward={Reward} next={NextState.NowMs} random={RandomRequest}")
        : $"invalid {Reason}";
}
