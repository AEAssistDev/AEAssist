using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Diagnostics;

/// <summary>
/// 只读诊断面：**oGCD 提交测量的接缝**。
/// **只读、不改决策、不读时钟**：没有分数、没有 mask、没有跨帧决策状态，也不持有
/// <see cref="BardPolicy"/> / <see cref="BardObservation"/> / <see cref="BardTuning"/>；
/// 帧事实与不可训参数都按参数传入。`BardPolicy` 持有一个实例并把公开读数原样转发，`Reset()` 按场清零。
/// `SecondOgcd` 的落点报告**不在发布包里**：它挂在 <see cref="OgcdCommitObserver"/> 上，
/// **生产恒记账；训练器挂 `OgcdCommitObserver`**（默认 `null` = 零开销）。
/// </summary>
public sealed class BardDiagnostics
{
    /// <summary>
    /// oGCD 提交观察者（默认 `null` = 生产不记账）。只读诊断接缝，见
    /// <see cref="IBardOgcdCommitObserver"/>。
    /// </summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver { get; set; }

    /// <summary>
    /// 按场清零：观察者读数归零。
    /// </summary>
    public void Reset()
    {
        OgcdCommitObserver?.Reset();
    }

    /// <summary>
    /// 真的交出去一发 oGCD 时记一次。没有观察者时整条路径只多一次 null 判断。
    /// </summary>
    public void NoteSubmit(BardAction action, in BardState state) =>
        OgcdCommitObserver?.NoteSubmit(action, in state);

    /// <summary>
    /// 累计"这一帧想写进约束集、但表满且没有可淘汰的"条数。
    ///
    /// <para>
    /// 它存在的理由与其它计数器同源：**"满了"不能静默**。约束表装不下时少一条限制的症状是
    /// "某个禁令忽然不生效"，而那是最难归因的一类——没有计数器，事后连"发生过"都查不到。
    /// </para>
    /// <para>
    /// **只增不减**：它是"曾经丢过多少条"。按帧重建约束集不会把它归零，
    /// 否则每帧清零就等于永远读 0。
    /// </para>
    /// </summary>
    public long ConstraintOverflowCount { get; private set; }

    /// <summary>记下这一帧被容量拒掉的约束条数。</summary>
    public void NoteConstraintOverflow(int count)
    {
        if (count > 0)
            ConstraintOverflowCount += count;
    }
}

