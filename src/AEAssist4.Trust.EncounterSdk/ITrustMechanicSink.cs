namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 机制模块向宿主 Trust 求解器与 2D 雷达提交结构化机制信号的统一零分配输出契约。
/// </summary>
public interface ITrustMechanicSink
{
    /// <summary>提交单个危险区域原语。</summary>
    void SubmitHazard(in SdkHazardSpec hazard);

    /// <summary>设置当前活跃场地边界。</summary>
    void SetArenaBounds(in SdkArenaBounds bounds);

    /// <summary>提交走位目标规约。</summary>
    void SubmitGoal(in SdkGoalSpec goal);

    /// <summary>提交 8 人槽位组合分配规约。</summary>
    void SubmitSlotAssignment(in SdkSlotAssignmentSpec assignment);

    /// <summary>提交双边距离带 / 极值引导 / 友方水晶 Minkowski 禁区规约。</summary>
    void SubmitCoupledBand(in SdkCoupledBandSpec band);

    /// <summary>提交时间回返锚点与定身前锁向规约。</summary>
    void SubmitTemporalAnchor(in SdkTemporalAnchorSpec anchor);

    /// <summary>提交分身/幻影投影危险规约。</summary>
    void SubmitCloneProjection(in SdkCloneProjectionSpec clone);

    /// <summary>提交 Debuff 多波次规约。</summary>
    void SubmitDebuffWave(in SdkDebuffWaveSpec wave);

    /// <summary>提交穿尾行进波规约。</summary>
    void SubmitTrailingWave(in SdkTrailingWaveSpec wave);

    /// <summary>提交运动学与控场覆写规约。</summary>
    void SubmitKinematicsOverride(in SdkKinematicsSpec kinematics);

    /// <summary>提交非阻塞疾跑窗口规约。</summary>
    void SubmitSprintWindow(in SdkSprintWindowSpec sprintWindow);

    /// <summary>提交转火/打断/驱散优先目标规约。</summary>
    void SubmitPriorityTarget(in SdkPriorityTargetSpec priorityTarget);

    /// <summary>提交 2D 战术雷达标注。</summary>
    void SubmitRadarMarker(in SdkRadarMarkerSpec marker);

    /// <summary>提交坦克换仇/减伤/驱散/定向格挡等战斗提示。</summary>
    void SubmitCombatHint(in SdkCombatHintSpec hint);

    /// <summary>更新当前随机分支可见性位掩码与已锁定的分支 ID。</summary>
    void SetBranchState(byte activeBranchMask, byte resolvedBranchId = 0);
}
