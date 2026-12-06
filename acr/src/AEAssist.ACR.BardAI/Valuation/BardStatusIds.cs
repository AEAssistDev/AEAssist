using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 策略读到的状态 id（全部转发自 <see cref="BardJobStatusIds"/> 唯一事实源）。
/// 集中在这里是因为它们同时被观测（读剩余时间）与评估（判断 proc）使用。
/// </summary>
public static class BardStatusIds
{
    public const uint CausticBite = BardJobStatusIds.CausticBite;
    public const uint Stormbite = BardJobStatusIds.Stormbite;
    public const uint RagingStrikes = BardJobStatusIds.RagingStrikes;
    public const uint BattleVoice = BardJobStatusIds.BattleVoice;
    /// <summary>光明神的最终乐章增伤（按层数 2%/层）。</summary>
    public const uint RadiantFinale = BardJobStatusIds.RadiantFinale;
    public const uint HawksEye = BardJobStatusIds.HawksEye;
    public const uint Barrage = BardJobStatusIds.Barrage;
    public const uint BlastArrowReady = BardJobStatusIds.BlastArrowReady;
    public const uint ResonantArrowReady = BardJobStatusIds.ResonantArrowReady;
    public const uint RadiantEncoreReady = BardJobStatusIds.RadiantEncoreReady;
    /// <summary>放浪神的叙事谣团辅状态（暴击率 +2%）。</summary>
    public const uint WanderersMinuet = BardJobStatusIds.WanderersMinuet;
    /// <summary>贤者的叙事谣团辅状态（伤害 +1%）。</summary>
    public const uint MagesBallad = BardJobStatusIds.MagesBallad;
    /// <summary>军神的赞美歌团辅状态（直击率 +3%）。</summary>
    public const uint ArmysPaeon = BardJobStatusIds.ArmysPaeon;
    /// <summary>
    /// 爆发药的增伤状态（「强化药」，30 秒，伤害 ×1.10）。读不到时 `BardState.HasPotionBuff` 为 false，
    /// 倍率就不乘它（不猜）。
    /// </summary>
    public const uint Potion = BardJobStatusIds.Potion;
}
