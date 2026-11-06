using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Diagnostics;

/// <summary>
/// oGCD 提交测量的**接缝**（离线诊断，生产不设置）。
/// 生产路径 <see cref="BardPolicy.OgcdCommitObserver"/> 恒为 null ⇒ 一个数都不记、不分配；
/// 训练器可以挂自己的实现读"规划了几发 / 交出去几发"。
/// <b>只剩一发一发的记账</b>：不存在"每帧一次周期边界观察"或"记录本帧的
/// SecondOgcd 计划"这类依赖搜索决策的钩子。
/// 调用时机与判据仍在调用方（生产恒记账），实现只记账：不改决策、不读时钟、不写回策略。
/// </summary>
public interface IBardOgcdCommitObserver
{
    /// <summary>按场清零（`BardPolicy.Reset()` 调用）。</summary>
    void Reset();

    /// <summary>真的交出去一发 oGCD 时记一次。</summary>
    void NoteSubmit(BardAction action, in BardState state);
}

