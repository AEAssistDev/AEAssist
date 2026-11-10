using System;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 本 GCD 周期还能提交几发 oGCD 的事实（改造方案 §6「本格还剩几发」）。
///
/// <para>
/// <see cref="RemainingOgcds"/> 统计的是**含本帧这一发在内**还能交出的 oGCD 总数：由宿主
/// <c>ExecutionWindow.RemainingWeaveCapacity</c> 与 resolver 自己已交出的
/// <c>_weaveSubmittedInCycle</c> 合成（取小）。因为内核的 <c>WeaveSlotsAvailable</c> 不随本格已交发数
/// 递减、宿主的剩余容量又只逐帧地走，两边单独看都不是"接下来还能打几发"的权威读数（见 §104）。
/// </para>
/// <para>
/// 阶段 1b 的依赖偏序把它作显式入参读：只有"选完这一发之后本格还留得下至少一发"时，
/// 「消费者必须排在销毁者之前」才成立；否则先手换来一点威力却让换歌晚一格，净亏（§104）。
/// 本类型只给出事实，不决定阈值——阈值由阶段 1b / 阶段 2 的依赖规则处理，避免把"≥ 2 发"写死在这里。
/// </para>
/// </summary>
/// <param name="RemainingOgcds">含本帧这一发在内，本 GCD 周期还能交出的 oGCD 发数；0 表示这一格已排满。</param>
public readonly record struct WeaveCapacityFact(int RemainingOgcds)
{
    /// <summary>
    /// 合成事实：宿主剩余插槽容量与「策略上限 − 本周期已交发数」取小，下限 0。
    /// 纯函数，生产 resolver 与单元测试共用同一份算术，不在两处各写一遍。
    /// </summary>
    public static WeaveCapacityFact Compose(int remainingWeaveCapacity, int submittedInCycle, int maxWeaves)
        => new(Math.Max(0, Math.Min(remainingWeaveCapacity, maxWeaves - submittedInCycle)));
}
