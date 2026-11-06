using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 决策空间里的动作下标。**枚举值就是权重数组里的动作下标**，追加只能落在末尾——
/// 中间的序号会同时改权重文件与训练器，改一次两边一起漂。
/// </summary>
public enum BardAction : byte
{
    BurstShot,
    RefulgentArrow,
    CausticBite,
    Stormbite,
    IronJaws,
    ApexArrow,
    BlastArrow,
    ResonantArrow,
    RadiantEncore,
    Ladonsbite,
    Shadowbite,
    RagingStrikes,
    BattleVoice,
    RadiantFinale,
    Barrage,
    EmpyrealArrow,
    HeartbreakShot,
    RainOfDeath,
    Sidewinder,
    PitchPerfect,
    WanderersMinuet,
    MagesBallad,
    ArmysPaeon,
    Troubadour,
    NaturesMinne,
    WardensPaean,
    SecondWind,
    ArmsLength,
}

