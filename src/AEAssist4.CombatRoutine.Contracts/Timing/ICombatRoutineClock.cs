namespace AEAssist4.CombatRoutine.Contracts;

// 宿主提供给 ACR 包的**亚帧单调时钟**，只读。
//
// 为什么包需要它：分包搜索一次要能在帧中途停下（"这一帧的预算用完了"）。包能看到的唯一时间量是
// `ICombatFrame.Header.SampledAtMs`，而它在**一帧之内是常量**——拿它当搜索的时钟，
// "预算用完了吗"这个判断永远返回"没有"，搜索于是跑满整个状态空间才回来，卡住那一帧。
//
// 为什么不给毫秒：一帧只有几毫秒，毫秒口径下预算只剩三个可区分的档。这里给的是微秒。
//
// **它不替代帧时间戳。** 调度链、计划推进、作者回调仍然只认 `Header.SampledAtMs`；
// 拿这个读数当"现在是什么时候"会让同一帧里的两次读数不一致。它只服务"这次搜索还能花多久"。
//
// 未注册时宿主返回 null（走 `ICombatRoutineHostServices.Get<T>()` 的一般约定），
// 包必须把"拿不到时钟"当成一种正常配置：那时只能退回按节点数封顶，而不是自己起表。
public interface ICombatRoutineClock
{
    /// <summary>宿主启动以来经过的微秒。单调，不受系统时钟调整影响。</summary>
    long ElapsedMicroseconds { get; }
}
