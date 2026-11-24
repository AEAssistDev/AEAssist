using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>一帧的约束上下文：候选生成读的东西全在这里，而不是散在六个参数里。</summary>
/// <para><see cref="Constraints"/> 是硬过滤与排序读的集合（可空）；<see cref="Ledger"/> 是本帧的裁剪 ledger；
/// <see cref="Profile"/> 是三种作用的开关；<see cref="Audit"/> 是拒绝原因的落点（可空 = 不审计）。</para>
/// <para><see cref="SafetyForced"/> 是安全层当帧点名的目录动作（可空 = 这一帧没有改判），只用来给「读数未知」的那一发开口子，不参与选择。</para>
/// <para>readonly struct 且不含可变状态，每帧构造不分配；两个宿主各自逐帧重建一份。<c>default</c> 的含义是「三档全关、没有约束集、不审计」，
/// 即纯机制合法集——这让「忘了配置」表现为可观察的退化（域变大），而不是约束静默消失。</para>
public readonly struct BardConstraintScope
{
    /// <summary>构造一帧的约束上下文。</summary>
    /// <param name="constraints">硬过滤与排序读的约束集；null = 这一侧不接约束集。</param>
    /// <param name="ledger">本帧的裁剪 ledger；null = 这一侧不做启发式裁剪。</param>
    /// <param name="profile">三种作用的开关；<c>Default</c> 三档全开。</param>
    /// <param name="audit">拒绝原因的落点；null = 不审计。</param>
    /// <param name="safetyForced">安全层当帧点名的目录动作；null = 这一帧没有改判。</param>
    public BardConstraintScope(
        PlanConstraintSet? constraints,
        BardConstraintLedger? ledger,
        BardConstraintProfile profile,
        BardDecisionAudit? audit,
        BardAction? safetyForced = null)
    {
        Constraints = constraints;
        Ledger = ledger;
        Profile = profile;
        Audit = audit;
        SafetyForced = safetyForced;
    }

    /// <summary>硬过滤与排序读的约束集。</summary>
    public PlanConstraintSet? Constraints { get; }

    /// <summary>本帧的裁剪 ledger。</summary>
    public BardConstraintLedger? Ledger { get; }

    /// <summary>三种作用的开关。</summary>
    public BardConstraintProfile Profile { get; }

    /// <summary>拒绝原因的落点。</summary>
    public BardDecisionAudit? Audit { get; }

    /// <summary>安全层当帧点名的目录动作（<c>BardSafetyPolicy.TryGetForcedRefresh</c> 的判决）；它不参与选择，改判仍发生在 resolver 的 IndexOf 处。</summary>
    /// <para>唯一用处：候选生成看到这一发是安全层点名的，就把未知读数记成 0 收进域，不许静默剔掉。</para>
    public BardAction? SafetyForced { get; }

    /// <summary>三档全关、无集合、无ledger、不审计（纯机制合法集）。</summary>
    public static BardConstraintScope None => default;
}
