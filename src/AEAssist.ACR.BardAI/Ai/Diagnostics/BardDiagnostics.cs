namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 只读诊断面：**oGCD 提交测量的接缝**。
/// **只读、不改决策、不读时钟**：没有分数、没有 mask、没有跨帧决策状态，也不持有
/// <see cref="BardPolicy"/> / <see cref="BardObservation"/> / <see cref="BardTuning"/>；
/// 帧事实与不可训参数都按参数传入。`BardPolicy` 持有一个实例并把公开读数原样转发，`Reset()` 按场清零。
/// `SecondOgcd` 的落点报告**不在发布包里**：它挂在 <see cref="OgcdCommitObserver"/> 上，
/// **生产恒记账；训练器挂 `OgcdCommitObserver`**（默认 `null` = 零开销，`ogcd-loss` 挂训练器侧的
/// `BardOgcdCommitDiagnostics` 实现）。
/// </summary>
public sealed class BardDiagnostics
{
    /// <summary>
    /// `SecondOgcd` 落点观察者（默认 `null` = 生产不记账）。只读诊断接缝，见
    /// <see cref="IBardOgcdCommitObserver"/>；由训练器在跑 `ogcd-loss` 时设置。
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
    /// 记录这一帧搜索决策里的 `SecondOgcd` 计划。
    /// </summary>
    public void NotePlan(in BardSequenceDecision decision, in BardState state) =>
        OgcdCommitObserver?.NotePlan(in decision, in state);

    /// <summary>
    /// 每帧一次周期边界观察（`GcdRemainingMs` 上升沿 = 新 GCD 周期）。
    /// </summary>
    public void ObserveCycle(in BardState state) =>
        OgcdCommitObserver?.ObserveCycle(in state);
}
