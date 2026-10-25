namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// `SecondOgcd` 落点测量的**接缝**（离线诊断，生产不设置）。
/// 生产路径 <see cref="BardPolicy.OgcdCommitObserver"/> 恒为 null ⇒ 一个数都不记、不分配；
/// 训练器 `ogcd-loss` 挂自己的实现（`BardOgcdCommitDiagnostics`，在训练器工程里）读
/// planned / recovered / replaced / lost。
/// 三个方法在搬家前的同一时刻被调用（`BardDecisionLoop.EnsureSequenceDecision` 与
/// `BardResolver.ResolveOgcd`），**调用时机与判据仍在调用方**（生产恒记账），实现只记账：
/// 不改决策、不读时钟、不写回策略。
/// </summary>
public interface IBardOgcdCommitObserver
{
    /// <summary>按场清零（`BardPolicy.Reset()` 调用）。</summary>
    void Reset();

    /// <summary>每帧一次周期边界观察（`GcdRemainingMs` 上升沿 = 新 GCD 周期）。</summary>
    void ObserveCycle(in BardState state);

    /// <summary>记录这一帧搜索决策里的 `SecondOgcd` 计划。</summary>
    void NotePlan(in BardSequenceDecision decision, in BardState state);

    /// <summary>真的交出去一发 oGCD 时记一次。</summary>
    void NoteSubmit(BardAction action, in BardState state);
}
