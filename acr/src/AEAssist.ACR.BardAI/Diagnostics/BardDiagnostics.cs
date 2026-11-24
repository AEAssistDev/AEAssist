using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Diagnostics;

/// <summary>
/// 只读诊断面：oGCD 提交测量的接缝。只读、不改决策、不读时钟，也不持有策略或帧状态；
/// 帧事实与不可训参数按参数传入。生产恒为 <c>null</c> 观察者（零开销），训练器可挂
/// <see cref="IBardOgcdCommitObserver"/>。
/// </summary>
public sealed class BardDiagnostics
{
    /// <summary>oGCD 提交观察者（默认 <c>null</c> = 生产不记账）。</summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver { get; set; }

    /// <summary>按场清零：观察者读数归零。</summary>
    public void Reset()
    {
        OgcdCommitObserver?.Reset();
    }

    /// <summary>真的交出去一发 oGCD 时记一次；没有观察者时只多一次 null 判断。</summary>
    public void NoteSubmit(BardAction action, in BardState state) =>
        OgcdCommitObserver?.NoteSubmit(action, in state);

    /// <summary>
    /// 累计「这一帧想写进约束集、但表满且没有可淘汰的」条数：容量溢出不能静默。
    /// 只增不减，按帧重建约束集不归零，否则每帧清零等于永远读 0。
    /// </summary>
    public long ConstraintOverflowCount { get; private set; }

    /// <summary>记下这一帧被容量拒掉的约束条数。</summary>
    public void NoteConstraintOverflow(int count)
    {
        if (count > 0)
            ConstraintOverflowCount += count;
    }
}
