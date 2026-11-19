using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死亡发生那一刻，玩家处在爆发周期的哪个相位。复活后的恢复策略按它分支：
/// 刚开完就死不能把爆发重开，还没开就死要赶当前窗，已经过完就只按普通循环回正轨。
/// </summary>
public enum BardBurstPhase : byte
{
    /// <summary>死亡时三件爆发 buff 仍在，或本窗刚开不到 5 秒。</summary>
    BurstJustOpened,

    /// <summary>死亡时没有爆发 buff，但爆发开关已就绪或即将就绪。</summary>
    BurstNotYet,

    /// <summary>死亡时爆发已经过去，复唱还远。</summary>
    BurstPassed,
}

