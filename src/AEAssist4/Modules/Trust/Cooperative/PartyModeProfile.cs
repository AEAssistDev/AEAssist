using System;

namespace AEAssist4.Trust;

/// <summary>
/// 小队协同运行模式。
/// </summary>
public enum PartyPlayMode : byte
{
    /// <summary>亲信/剧情辅助 NPC 小队模式：硬避险 &gt; 点名原语 &gt; NpcOracleGoal 软势场。</summary>
    NpcTrustMode = 0,

    /// <summary>真人小队 / 高难副本模式：强制禁用 NpcOracleGoal，全量启用 SRD 协同与防对称机制。</summary>
    HumanPartyMode = 1
}

/// <summary>
/// 亲信 NPC 与高难真人队友双模态统一参数配置。
/// 根据 <c>isHighEndDuty</c> 与小队是否包含 <c>IsNpcBuddy</c> 零配置自动判定。
/// </summary>
public readonly struct PartyModeProfile
{
    /// <summary>当前生效的小队模式。</summary>
    public PartyPlayMode Mode { get; init; }

    /// <summary>是否允许使用亲信 NPC 软势场参考目标（高难真人模式强制为 false）。</summary>
    public bool EnableNpcOracleGoal { get; init; }

    /// <summary>亲信 NPC 软势场权重（<see cref="PartyPlayMode.HumanPartyMode"/> 下恒为 0）。</summary>
    public float NpcOracleWeight { get; init; }

    /// <summary>是否启用队友引导动态危险（AllyOwnedDynamic）的 SRD 三态协同评估。</summary>
    public bool EnableCooperativeSrd { get; init; }

    /// <summary>是否启用分散防对称撞车优先级（RoleAnchorPriority）。</summary>
    public bool EnableRoleAnchorPriority { get; init; }

    /// <summary>是否启用分摊稳定锚点与 0.8y 死区（StackAnchorGoal）。</summary>
    public bool EnableStackAnchorDeadband { get; init; }

    /// <summary>是否启用踩塔静态优先级 + 占用锁定（TowerOccupancyTracker）。</summary>
    public bool EnableTowerOccupancyLock { get; init; }

    /// <summary>SRD 预备滑步提前窗（默认 1.0s，即 [t_SRD - 1.0s, t_SRD] 进入 AlertPrepare）。</summary>
    public float SrdAlertLeadSec { get; init; }

    /// <summary>SRD 快照与网络延迟缓冲 τ_snapshot（默认 0.45s）。</summary>
    public float SrdSnapshotCushionSec { get; init; }

    /// <summary>FallbackEvade 迟滞锁时长（默认 0.4s，防撤出边缘瞬间反复横跳）。</summary>
    public float SrdHysteresisSec { get; init; }

    /// <summary>队友反向加速逼近时的额外触发提前余量（默认 0.3s）。</summary>
    public float ReverseApproachExtraMarginSec { get; init; }

    /// <summary>反向逼近修正时的最小有效逃生速率下限 v_min（yalms/s）。</summary>
    public float MinEffectiveEscapeSpeedYalmsPerSec { get; init; }

    /// <summary>亲信 NPC 4 人本预设。</summary>
    public static PartyModeProfile NpcTrustPreset => new()
    {
        Mode = PartyPlayMode.NpcTrustMode,
        EnableNpcOracleGoal = true,
        NpcOracleWeight = 0.35f,
        EnableCooperativeSrd = true,
        EnableRoleAnchorPriority = false,
        EnableStackAnchorDeadband = true,
        EnableTowerOccupancyLock = false,
        SrdAlertLeadSec = 0.8f,
        SrdSnapshotCushionSec = 0.45f,
        SrdHysteresisSec = 0.4f,
        ReverseApproachExtraMarginSec = 0.3f,
        MinEffectiveEscapeSpeedYalmsPerSec = 1.5f
    };

    /// <summary>高难 / 真人小队预设（彻底禁用 NpcOracleGoal，全量启用协同机制）。</summary>
    public static PartyModeProfile HumanPartyPreset => new()
    {
        Mode = PartyPlayMode.HumanPartyMode,
        EnableNpcOracleGoal = false,
        NpcOracleWeight = 0f,
        EnableCooperativeSrd = true,
        EnableRoleAnchorPriority = true,
        EnableStackAnchorDeadband = true,
        EnableTowerOccupancyLock = true,
        SrdAlertLeadSec = 1.0f,
        SrdSnapshotCushionSec = 0.45f,
        SrdHysteresisSec = 0.4f,
        ReverseApproachExtraMarginSec = 0.3f,
        MinEffectiveEscapeSpeedYalmsPerSec = 1.5f
    };

    /// <summary>
    /// 零配置自动模式判定：仅当非高难副本且小队含亲信/辅助 NPC 时进入 <see cref="PartyPlayMode.NpcTrustMode"/>，
    /// 其余全部进入 <see cref="PartyPlayMode.HumanPartyMode"/>。
    /// </summary>
    public static PartyModeProfile Resolve(bool isHighEndDuty, bool partyHasNpcBuddy) =>
        (!isHighEndDuty && partyHasNpcBuddy) ? NpcTrustPreset : HumanPartyPreset;

    /// <summary>从当前队友快照自动判定运行模式（零分配）。</summary>
    public static PartyModeProfile Resolve(bool isHighEndDuty, ReadOnlySpan<AllySnapshot> allies)
    {
        if (isHighEndDuty)
            return HumanPartyPreset;

        for (var i = 0; i < allies.Length; i++)
        {
            if (allies[i].IsNpcBuddy)
                return NpcTrustPreset;
        }

        return HumanPartyPreset;
    }

    /// <summary>
    /// 按当前模式门控目标规约：在 <see cref="PartyPlayMode.HumanPartyMode"/> 下强制剥离 <see cref="GoalKind.NpcOracleGoal"/>，
    /// 在 <see cref="PartyPlayMode.NpcTrustMode"/> 下对齐软势场权重。
    /// </summary>
    public GoalSpec GateGoal(in GoalSpec goal)
    {
        if (goal.Kind != GoalKind.NpcOracleGoal)
            return goal;

        if (!EnableNpcOracleGoal || NpcOracleWeight <= 0f)
            return GoalSpec.None(goal.SoftMarginYalms);

        return goal with { UptimeWeight = MathF.Min(goal.UptimeWeight, NpcOracleWeight) };
    }
}
