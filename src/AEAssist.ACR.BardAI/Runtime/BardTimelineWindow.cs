using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 时间轴上的一个窗口：**战斗时刻** [<see cref="StartMs"/>, <see cref="EndMs"/>) 之间的限制。
/// 用战斗时刻（进战起算的毫秒），不是墙钟、也不是帧时刻——时间轴是战斗数据，只有这一个时基。
/// 策略侧把它对齐到 <see cref="BardState.TimelineElapsedMs"/>（战斗开始起算），
/// 没有这条事实时才退回 <see cref="BardState.ElapsedMs"/>；训练器则用"世界从 0 开始"让两者数值相同。
/// </summary>
public readonly record struct BardTimelineWindow(
    long StartMs,
    long EndMs,
    BardTimelineFlags Flags);

/// <summary>窗口限制的位标志。三种限制正交，可以同时挂在一个窗口上。</summary>
[Flags]
public enum BardTimelineFlags
{
    /// <summary>没有限制（空窗口，占位用）。</summary>
    None = 0,
    /// <summary>目标不可选中：敌对动作打不出去。</summary>
    Untargetable = 1,
    /// <summary>目标免疫：能打、打得中，伤害不结算。</summary>
    Invulnerable = 2,
    /// <summary>玩家被锁行动：什么动作都放不出去。</summary>
    ActionLocked = 4,
}

