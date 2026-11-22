using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **来源串 → (角色, 族) 的唯一映射**。来源串是约束自带的"谁写的"，角色与族是决策面要用的语义；
/// 两者分开存是为了让 <see cref="PlanConstraintSet"/> 保持通用（它只认 Kind/Hardness/Ownership/Source）。
///
/// <para>
/// 这张表只在**冷路径**上读：候选被挡时的归因、审计表的列名、报告文本。热路径（每帧每个候选）
/// 走的是ledger（裁剪）与 <c>TryFindProhibition</c>（硬过滤），都不做字符串比较。
/// </para>
/// </summary>
public static class BardConstraintRoleMap
{
    /// <summary>玩家控制层的总来源（定时抑制与设置开关共用一族）。</summary>
    public const string ControlSource = "ai.bard.control";

    /// <summary>玩家关掉爆发。</summary>
    public const string BurstSuppressionSource = "ai.bard: burst suppression (planner constraint)";

    /// <summary>玩家关掉 DoT。</summary>
    public const string DotSuppressionSource = "ai.bard: dot suppression (planner constraint)";

    /// <summary>玩家禁用名单里的单个动作。</summary>
    public const string BannedActionSource = "ai.bard: banned action (planner constraint)";

    /// <summary>复活后 10 秒内不许重上身上还剩得住的 DoT（剩余超过 3 秒的那条不重上）。</summary>
    public const string ResurrectionDotSource = "ai.bard: post-resurrection dot guard (planner constraint)";

    /// <summary>恢复期（刚开完爆发就死）的爆发开关裁剪。</summary>
    public const string RecoveryBurstHoldSource = "ai.bard: recovery burst hold (prune constraint)";

    /// <summary>歌轴覆盖时的换歌裁剪。</summary>
    public const string ScheduledSongSwitchSource = "ai.bard: scheduled song switch (prune constraint)";

    /// <summary>排班在爆发窗头交齐之前扣住的动作（队长是伶牙俐齿）。</summary>
    public const string ScheduledBurstHeadHoldSource = "ai.bard: scheduled burst head hold (prune constraint)";

    /// <summary>PP 持层 gate 扣住的 Pitch Perfect（诗心还差一层、下一次判定就在这一发里）。</summary>
    public const string ScheduledPitchPerfectHoldSource = "ai.bard: scheduled pitch perfect hold (prune constraint)";

    /// <summary>复活后按歌复唱网格选定第一首，它起唱之前挡住别的歌。</summary>
    public const string RecoverySongGridSource = "ai.bard: recovery song grid (prune constraint)";

    /// <summary>终章判据按住的 Radiant Finale（尾声层数不够，留到下一团辅窗）。</summary>
    public const string RecoveryCodaHoldSource = "ai.bard: recovery coda hold (prune constraint)";

    /// <summary>这条来源属于哪一族；不认识的来源归 <see cref="BardConstraintTag.Other"/>。</summary>
    /// <param name="source">约束的来源串。</param>
    public static BardConstraintTag TagOf(string? source)
    {
        if (string.Equals(source, BurstSuppressionSource, StringComparison.Ordinal))
            return BardConstraintTag.PlayerBurstSuppression;
        if (string.Equals(source, DotSuppressionSource, StringComparison.Ordinal))
            return BardConstraintTag.PlayerDotSuppression;
        if (string.Equals(source, BannedActionSource, StringComparison.Ordinal))
            return BardConstraintTag.PlayerBannedAction;
        if (string.Equals(source, ResurrectionDotSource, StringComparison.Ordinal))
            return BardConstraintTag.ResurrectionDotGuard;
        if (string.Equals(source, RecoveryBurstHoldSource, StringComparison.Ordinal))
            return BardConstraintTag.RecoveryBurstHold;
        if (string.Equals(source, ScheduledSongSwitchSource, StringComparison.Ordinal))
            return BardConstraintTag.ScheduledSongSwitch;
        if (string.Equals(source, ScheduledBurstHeadHoldSource, StringComparison.Ordinal))
            return BardConstraintTag.ScheduledBurstHeadHold;
        if (string.Equals(source, ScheduledPitchPerfectHoldSource, StringComparison.Ordinal))
            return BardConstraintTag.ScheduledPitchPerfectHold;
        if (string.Equals(source, RecoverySongGridSource, StringComparison.Ordinal))
            return BardConstraintTag.RecoverySongHold;
        if (string.Equals(source, RecoveryCodaHoldSource, StringComparison.Ordinal))
            return BardConstraintTag.RecoveryCodaHold;
        return string.IsNullOrEmpty(source) ? BardConstraintTag.None : BardConstraintTag.Other;
    }

    /// <summary>这条来源在决策面上的作用点。</summary>
    /// <param name="source">约束的来源串。</param>
    public static BardConstraintRole RoleOf(string? source) => TagOf(source) switch
    {
        BardConstraintTag.None => BardConstraintRole.None,
        BardConstraintTag.RecoveryBurstHold => BardConstraintRole.HeuristicPrune,
        BardConstraintTag.ScheduledSongSwitch => BardConstraintRole.HeuristicPrune,
        BardConstraintTag.ScheduledBurstHeadHold => BardConstraintRole.HeuristicPrune,
        BardConstraintTag.ScheduledPitchPerfectHold => BardConstraintRole.HeuristicPrune,
        BardConstraintTag.RecoverySongHold => BardConstraintRole.HeuristicPrune,
        BardConstraintTag.RecoveryCodaHold => BardConstraintRole.HeuristicPrune,
        _ => BardConstraintRole.HardFilter,
    };

    /// <summary>
    /// 这条来源是不是**本包自己写的**（每帧重建约束时可以丢掉上一帧的那一份）。
    ///
    /// <para>
    /// 判据从族表推出来，不手写清单：任何登记进 <see cref="TagOf"/> 的来源自动算自己人，
    /// 以后新加一族忘了往别处补一行也不会再静默漏掉（终章门那条 open-ended 的裁剪禁令
    /// 就是这样留到 episode 结束的）。控制层的总来源在族表上不属于任何族（<c>None</c>），单独放行。
    /// </para>
    /// </summary>
    /// <param name="source">约束的来源串。</param>
    public static bool IsOwnedSource(string? source)
    {
        if (string.Equals(source, ControlSource, StringComparison.Ordinal))
            return true;
        return TagOf(source) is not (BardConstraintTag.None or BardConstraintTag.Other);
    }

    /// <summary>家族对应的来源串（裁剪生产者写约束时用；硬族返回 null，因为它们的来源由控制层决定）。</summary>
    /// <param name="tag">来源族。</param>
    public static string? SourceOf(BardConstraintTag tag) => tag switch
    {
        BardConstraintTag.RecoveryBurstHold => RecoveryBurstHoldSource,
        BardConstraintTag.ScheduledSongSwitch => ScheduledSongSwitchSource,
        BardConstraintTag.ScheduledBurstHeadHold => ScheduledBurstHeadHoldSource,
        BardConstraintTag.ScheduledPitchPerfectHold => ScheduledPitchPerfectHoldSource,
        BardConstraintTag.RecoverySongHold => RecoverySongGridSource,
        BardConstraintTag.RecoveryCodaHold => RecoveryCodaHoldSource,
        _ => null,
    };
}
