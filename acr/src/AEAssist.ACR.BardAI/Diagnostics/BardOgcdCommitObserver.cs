using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Diagnostics;

/// <summary>
/// oGCD 提交测量的接缝（离线诊断，生产不设置）。生产路径 <see cref="BardPolicy.OgcdCommitObserver"/>
/// 恒为 null ⇒ 一个数都不记、不分配；训练器可挂实现读「规划了几发 / 交出去几发」。
/// 只做一发一发的记账：不改决策、不读时钟、不写回策略。
/// </summary>
public interface IBardOgcdCommitObserver
{
    /// <summary>按场清零（`BardPolicy.Reset()` 调用）。</summary>
    void Reset();

    /// <summary>真的交出去一发 oGCD 时记一次。</summary>
    void NoteSubmit(BardAction action, in BardState state);
}
