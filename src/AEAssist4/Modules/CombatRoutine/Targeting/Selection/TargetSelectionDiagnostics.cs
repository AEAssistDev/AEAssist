using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 目标准入的只读计数：按结论分桶的拒绝数 + "来源不支持敌对列表"的帧数。只增不减，给面板与调试 RPC 读。
public readonly record struct TargetSelectionDiagnostics(
    // 帧实体表里找不到该 ObjectId 的次数。
    long RejectedMissing,
    // 目标已死的次数。
    long RejectedDead,
    // 目标不可选中的次数。
    long RejectedNotTargetable,
    // 刚被视线阻挡拒绝、仍在冷却里的次数。
    long RejectedBlocked,
    // 倒计时期间不是当前选中目标的次数。
    long RejectedNotCurrentTarget,
    // 不是敌对目标（队友）的次数。
    long RejectedNotHostile,
    // 默认阶段既不在敌对列表、也不是当前目标的次数。
    long RejectedNotListed,
    // 敌对列表来源不支持（Unavailable）的帧数。
    long EnemyListUnavailableFrames)
{
    /// <summary>被拒总次数。</summary>
    public long Rejected => RejectedMissing + RejectedDead + RejectedNotTargetable + RejectedBlocked
        + RejectedNotCurrentTarget + RejectedNotHostile + RejectedNotListed;

    /// <summary>记一次拒绝（按结论分桶；Admitted 不是拒绝，不计数）。</summary>
    public TargetSelectionDiagnostics RejectedAs(TargetAdmission admission) => admission switch
    {
        TargetAdmission.Missing => this with { RejectedMissing = RejectedMissing + 1 },
        TargetAdmission.Dead => this with { RejectedDead = RejectedDead + 1 },
        TargetAdmission.NotTargetable => this with { RejectedNotTargetable = RejectedNotTargetable + 1 },
        TargetAdmission.Blocked => this with { RejectedBlocked = RejectedBlocked + 1 },
        TargetAdmission.NotCurrentTarget => this with { RejectedNotCurrentTarget = RejectedNotCurrentTarget + 1 },
        TargetAdmission.NotHostile => this with { RejectedNotHostile = RejectedNotHostile + 1 },
        TargetAdmission.NotListed => this with { RejectedNotListed = RejectedNotListed + 1 },
        _ => this
    };

    /// <summary>记一帧"敌对列表来源不支持"。</summary>
    public TargetSelectionDiagnostics WithEnemyListUnavailableFrame() =>
        this with { EnemyListUnavailableFrames = EnemyListUnavailableFrames + 1 };
}
