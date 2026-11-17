using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 一帧的**约束上下文**：候选生成读的东西全在这里，而不是散在六个参数里。
///
/// <para>
/// 四个字段对应四件事：<see cref="Constraints"/> 是硬过滤与排序读的集合（可空 = 这一侧没有约束集）；
/// <see cref="Ledger"/> 是本帧的裁剪 ledger；<see cref="Profile"/> 是三种作用的开关；
/// <see cref="Audit"/> 是拒绝原因的落点（可空 = 不审计）。
/// </para>
/// <para>
/// 它是 <c>readonly struct</c> 且**不含可变状态**，所以每帧构造不分配；两个宿主（生产 resolver 与
/// 训练器 host）各自持有一份，逐帧用当帧的集合与ledger重建。默认值 <c>default</c> 的含义是
/// "三种作用全关、没有约束集、不审计"，即纯机制合法集——这个含义是刻意的，它让"忘了配置"表现为
/// 可观察的退化（域变大），而不是表现为"约束静默消失、域看起来正常"。
/// </para>
/// </summary>
public readonly struct BardConstraintScope
{
    /// <summary>构造一帧的约束上下文。</summary>
    /// <param name="constraints">硬过滤与排序读的约束集；null = 这一侧不接约束集。</param>
    /// <param name="ledger">本帧的裁剪 ledger；null = 这一侧不做启发式裁剪。</param>
    /// <param name="profile">三种作用的开关；<c>Default</c> 三档全开。</param>
    /// <param name="audit">拒绝原因的落点；null = 不审计。</param>
    public BardConstraintScope(
        PlanConstraintSet? constraints,
        BardConstraintLedger? ledger,
        BardConstraintProfile profile,
        BardDecisionAudit? audit)
    {
        Constraints = constraints;
        Ledger = ledger;
        Profile = profile;
        Audit = audit;
    }

    /// <summary>硬过滤与排序读的约束集。</summary>
    public PlanConstraintSet? Constraints { get; }

    /// <summary>本帧的裁剪 ledger。</summary>
    public BardConstraintLedger? Ledger { get; }

    /// <summary>三种作用的开关。</summary>
    public BardConstraintProfile Profile { get; }

    /// <summary>拒绝原因的落点。</summary>
    public BardDecisionAudit? Audit { get; }

    /// <summary>三档全关、无集合、无ledger、不审计（纯机制合法集）。</summary>
    public static BardConstraintScope None => default;
}
