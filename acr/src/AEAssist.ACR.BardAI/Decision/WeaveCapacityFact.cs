using System;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>本 GCD 周期还能提交几发 oGCD 的事实。</summary>
/// <para><see cref="RemainingOgcds"/> 含本帧这一发在内：由宿主 <c>ExecutionWindow.RemainingWeaveCapacity</c> 与 resolver 自己已交出的
/// <c>_weaveSubmittedInCycle</c> 取小（内核的 <c>WeaveSlotsAvailable</c> 不随本格已交发数递减，单独看不是权威读数）。</para>
/// <para>依赖偏序读它来判「选完这一发之后本格还留得下一发」；阈值由依赖规则给，不写死在这里。</para>
/// <param name="RemainingOgcds">含本帧这一发在内，本 GCD 周期还能交出的 oGCD 发数；0 表示这一格已排满。</param>
public readonly record struct WeaveCapacityFact(int RemainingOgcds)
{
    /// <summary>合成事实：宿主剩余插槽与「策略上限 − 本周期已交发数」取小，下限 0；纯函数，生产与测试共用。</summary>
    public static WeaveCapacityFact Compose(int remainingWeaveCapacity, int submittedInCycle, int maxWeaves)
        => new(Math.Max(0, Math.Min(remainingWeaveCapacity, maxWeaves - submittedInCycle)));
}
