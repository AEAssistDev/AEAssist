using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 策略读到的状态 id。集中在这里是因为它们同时被观测（读剩余时间）与评估（判断 proc）使用，
/// 散在策略里就会出现"读 1200、判 1201"这种只有真机才看得出来的错。
/// </summary>
public static class BardStatusIds
{
    public const uint CausticBite = 1200;
    public const uint Stormbite = 1201;
    public const uint RagingStrikes = 125;
    public const uint BattleVoice = 141;
    /// <summary>光明神的最终乐章增伤（按层数 2%/层）。</summary>
    public const uint RadiantFinale = 2964;
    public const uint HawksEye = 3861;
    public const uint Barrage = 128;
    public const uint BlastArrowReady = 2692;
    public const uint ResonantArrowReady = 3862;
    public const uint RadiantEncoreReady = 3863;
    /// <summary>放浪神的叙事谣团辅状态（暴击率 +2%）。</summary>
    public const uint WanderersMinuet = 2216;
    /// <summary>贤者的叙事谣团辅状态（伤害 +1%）。</summary>
    public const uint MagesBallad = 2217;
    /// <summary>军神的赞美歌团辅状态（直击率 +3%）。</summary>
    public const uint ArmysPaeon = 2218;
    /// <summary>
    /// 爆发药的增伤状态（「强化药」，30 秒，伤害 ×1.10）。世界表里是 `SimulatedActionSpec.BardPotionStatusId`；
    /// 读不到这条状态时 `BardState.HasPotionBuff` 为 false，倍率就不乘它（不猜）。
    /// </summary>
    public const uint Potion = 49;
}

