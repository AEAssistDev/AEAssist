namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 只读诊断面：派生意图标签与 **oGCD 提交测量的接缝**。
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
    /// **只给离线消融**：非 null 时它就是 <see cref="CurrentIntent"/> 的诊断标签，跳过派生分类。
    /// 不影响任何动作；生产路径永远是 null。
    /// </summary>
    public BardIntent? PinnedIntent { get; set; }

    /// <summary>
    /// 最近一帧的**派生诊断标签**（`PinnedIntent ?? ClassifyIntent(...)`）：死亡 → Defend；爆发 buff/开关
    /// 就绪 → Burst；DoT 缺失或较短剩余 &lt; `dotRefreshWindowMs` → Maintain；否则 Filler。
    /// **它不是决策**：动作排序只看 `ObjectiveDamage`，标签只写进 trace 与诊断。
    /// </summary>
    public BardIntent CurrentIntent { get; internal set; }

    /// <summary>
    /// 按场清零：观察者读数归零；`PinnedIntent` / `CurrentIntent` **不清**（同搬家前）。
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

    /// <summary>
    /// 派生诊断标签（不参与动作排序，见 <see cref="CurrentIntent"/>）。判据顺序就是相位优先级：
    /// 死亡 → 爆发（buff 在 或 开关就绪）→ 维持 DoT → 填充。
    /// `dotRefreshWindowMs` 即 `BardTuning.DotRefreshWindowMs`；`anyBurstSwitchReady` 是
    /// `BardPolicy.AnyBurstSwitchReady()` 的结果（本类型不持有观测层），只在 `PinnedIntent` 为空时求值。
    /// </summary>
    public BardIntent ClassifyIntent(in BardState state, long dotRefreshWindowMs, bool anyBurstSwitchReady)
    {
        if (state.IsDead)
            return BardIntent.Defend;
        if (BardCandidateGate.IsBurstWindowOpen(in state) || anyBurstSwitchReady)
            return BardIntent.Burst;
        return MinDotRemainingMs(in state) < dotRefreshWindowMs
            ? BardIntent.Maintain
            : BardIntent.Filler;
    }

    // 两条 DoT 里较短的剩余毫秒（任一条不在记 0），与 `IronJawsDue` 的"DoT 剩余"同一口径。
    private static long MinDotRemainingMs(in BardState state) => Math.Min(
        state.CausticRemainingMs <= 0 ? 0 : state.CausticRemainingMs,
        state.StormRemainingMs <= 0 ? 0 : state.StormRemainingMs);
}
