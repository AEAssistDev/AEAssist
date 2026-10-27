using AEAssist.ACR.Shared.Planning;

namespace AEAssist4.Planner.Tests.Oracle;

/// <summary>
/// 玩具机制里的一个动作规格：一个动作"是什么"的全部信息，**没有任何隐藏状态**。
///
/// <para>
/// 刻意只用整数毫秒 + 显式倍率：这样测试里手算的最优值与 oracle 算出来的值可以精确相等地比较，
/// 不需要浮点容差——一旦需要容差，就说明"最优"本身没定义清楚。
/// </para>
/// <para>
/// 它也是后续职业接入的最小样板：真实职业的 `SimulatedActionSpec` 里那些字段（复唱、GCD、potency、
/// 增益窗口）在这里都有对应的一格，只是砍到只剩 oracle 需要的那几项。
/// </para>
/// </summary>
internal sealed class ToyActionSpec
{
    /// <summary>动作 id（机制侧标识，必须为正）。</summary>
    public required int ActionId { get; init; }

    /// <summary>动作种类。</summary>
    public PlanActionKind Kind { get; init; } = PlanActionKind.Gcd;

    /// <summary>GCD 时长；0 表示不占 GCD。</summary>
    public long GcdMs { get; init; } = 2_500;

    /// <summary>复唱时长；0 表示无复唱（每刻都能再打）。</summary>
    public long CooldownMs { get; init; }

    /// <summary>基础收益。</summary>
    public float Potency { get; init; }

    /// <summary>落在增益窗口内时的收益倍数；1 表示不看窗口。</summary>
    public float WindowMultiplier { get; init; } = 1f;

    /// <summary>增益窗口起点（含）。</summary>
    public long WindowStartMs { get; init; }

    /// <summary>增益窗口终点（不含）。</summary>
    public long WindowEndMs { get; init; }

    /// <summary>永远非法：用来造"义务无法完成"的不可行场景。</summary>
    public bool NeverLegal { get; init; }

    /// <summary>
    /// 这个动作要的目标。默认 <see cref="PlanTarget.Self"/>，所以不关心目标的旧夹具照常工作。
    ///
    /// <para>
    /// 它是 oracle 域覆盖测试的前提：契约要求 oracle 的域与求解器**同一个**
    /// <c>CandidateActions</c>，而"目标"正是其中一个维度（两个敌人、不同生命周期身份、
    /// 同一动作在不同目标上收益不同）。没有这一格，那条要求就无法被真正跑到。
    /// </para>
    /// </summary>
    public PlanTarget Target { get; init; } = PlanTarget.Self;

    /// <summary>
    /// 目标身份加成：动作落在<b>指定生命周期序号</b>的目标身上时额外加这么多收益。
    /// 用来造"两个敌人上同一动作收益不同"的手算夹具（<see cref="Target"/> 决定打谁）。
    /// </summary>
    public float TargetOrdinalBonus { get; init; }

    /// <summary>
    /// 目标加成生效的生命周期序号：只有 <see cref="Target"/> 的序号等于它时才加
    /// <see cref="TargetOrdinalBonus"/>。
    /// </summary>
    public int TargetOrdinalBonusFor { get; init; }

    /// <summary>这个时刻是否在增益窗口内（半开区间）。</summary>
    public bool IsInWindow(long atMs) =>
        WindowMultiplier != 1f && WindowEndMs > WindowStartMs && atMs >= WindowStartMs && atMs < WindowEndMs;

    /// <summary>在某个生效时刻的实际收益（含目标身份加成）。</summary>
    public float RewardAt(long effectiveAtMs)
    {
        var reward = IsInWindow(effectiveAtMs) ? Potency * WindowMultiplier : Potency;
        if (TargetOrdinalBonus != 0f && Target.IsEnemy && Target.Enemy.LifecycleOrdinal == TargetOrdinalBonusFor)
            reward += TargetOrdinalBonus;
        return reward;
    }
}
