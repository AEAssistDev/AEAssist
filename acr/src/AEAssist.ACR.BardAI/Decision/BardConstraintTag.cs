namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 约束的**来源族**，只用于归因与审计表：一条动作一个候选都没进域时，要能说出"被哪一族挡住"，
/// 而不是笼统地写"被约束挡住"。
///
/// <para>
/// 标签与角色是两件事：同一族（例如玩家禁用名单）永远是硬过滤，但同一角色（例如启发式裁剪）下
/// 有多个族。审计表按 (族, 角色) 两个维度读，才能区分"这条规则本来就该拦"与"这条裁剪误伤"。
/// </para>
/// </summary>
public enum BardConstraintTag : byte
{
    /// <summary>没有标签。</summary>
    None = 0,

    /// <summary>玩家关掉爆发（定时抑制或设置开关）。</summary>
    PlayerBurstSuppression = 1,

    /// <summary>玩家关掉 DoT（定时抑制或设置开关）。</summary>
    PlayerDotSuppression = 2,

    /// <summary>玩家禁用名单里的单个动作。</summary>
    PlayerBannedAction = 3,

    /// <summary>复活后不许重上目标身上还剩得住的 DoT（剩余超过 3 秒的那条不重上）。</summary>
    ResurrectionDotGuard = 4,

    /// <summary>恢复期（刚开完爆发就死）不许交爆发开关。</summary>
    RecoveryBurstHold = 5,

    /// <summary>歌轴覆盖时的换歌（只能由排班强制交出）。</summary>
    ScheduledSongSwitch = 6,

    /// <summary>不属于以上任何一族的来源（外部系统写进来的）。</summary>
    Other = 7,

    /// <summary>排班暂缓绝峰箭（猛者窗对齐；只能由排班不要让）。</summary>
    ScheduledApexHold = 8,

    /// <summary>排班在爆发窗头交齐之前扣住的动作（DoT 续期要等增益落地）。</summary>
    ScheduledBurstHeadHold = 9,

    /// <summary>PP 持层 gate 扣住的 Pitch Perfect（下一次诗心判定就落在这一发 GCD 里）。</summary>
    ScheduledPitchPerfectHold = 10,

    /// <summary>复活后按歌复唱网格选定第一首，它起唱之前把别的歌挡在候选域外。</summary>
    RecoverySongHold = 11,

    /// <summary>终章判据按住的那一发 Radiant Finale（尾声层数不够，留到下一团辅窗）。</summary>
    RecoveryCodaHold = 12,

    /// <summary>标签个数（审计表的列数；不是合法标签）。</summary>
    Count = 13,
}
