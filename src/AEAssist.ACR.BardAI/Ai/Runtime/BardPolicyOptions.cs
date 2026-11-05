using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **策略装配的唯一入口**：一份纯值交给 `BardPolicy.Create` 逐项落到同一批字段上，构造函数不再公开。
/// 每个初值都等于出厂行为（模型臂 + 束搜索 8/8 + `WindowPlan.Auto` + `SongPlan.Auto`），所以
/// 一份空的 <see cref="BardPolicyOptions"/> 就是"生产默认"，与 `BardPolicy.Create()` 同义。
/// 训练器把 `EpisodeOptions` 的决策开关经 `ToPolicyOptions` 映射成它（见 `Episode/EpisodePolicyOptions.cs`）。
/// </summary>
public sealed record BardPolicyOptions
{
    /// <summary>10 维基因组（<see cref="BardTuning.ToWeights"/> 顺序）；null = <see cref="BardTuning.Prior"/>。</summary>
    public float[]? Weights { get; init; }

    /// <summary>生产入口的参数集；与 <see cref="Weights"/> 同义，两者都给时以它为准（null = 先验）。</summary>
    public BardTuning? Tuning { get; init; }

    /// <summary>手动控制状态（爆发/DoT 开关、禁用技能）；null = 自建一份，生产每帧从设置同步。</summary>
    public BardControl? Control { get; init; }

    /// <summary>
    /// 规划器约束集；null = 没有约束（与 P1 之前逐位相同）。
    ///
    /// <para>
    /// 给了它就**真的生效**：候选门按 <see cref="PlanConstraintSet.IsProhibited"/> 过滤，
    /// 于是"玩家禁了爆发"这类事实对策略只有一个来源——规划器约束，
    /// 而不是 <see cref="BardControl"/> 与规划器各自一份判据。两份判据早晚会分叉，
    /// 而分叉时的症状只是"包没打某个技能"，看不出是哪一层挡的。
    /// </para>
    /// <para>
    /// 生产者是 <see cref="BardConstraintSource"/>；生产入口每帧把
    /// <see cref="BardControl"/> 的当前状态喂进去，于是热键按下的那一刻
    /// <see cref="PlanConstraintSet.ConstraintVersion"/> 就会变，缓存自动失效。
    /// </para>
    /// </summary>
    public PlanConstraintSet? Constraints { get; init; }

    /// <summary>束搜索深度（GCD 槽数）；训练器 `--beam-depth=` 扫视界用，线上保持默认。</summary>
    public int BeamDepth { get; init; } = BardSequenceSearch.DefaultDepth;

    /// <summary>束搜索束宽；训练器 `--beam-width=`。</summary>
    public int BeamWidth { get; init; } = BardSequenceSearch.DefaultBeamWidth;

    /// <summary>
    /// 每个 GCD 槽的 oGCD 预算（1..<see cref="BardSequenceSearch.MaxOgcdOptions"/>；默认 =
    /// <see cref="BardSequenceSearch.OgcdPerSlot"/>）。训练器 `--ogcd-per-slot=` 只用来做 D6 的结构扫描，
    /// 线上保持默认；不给时搜索与之前逐位相同。
    /// </summary>
    public int OgcdPerSlot { get; init; } = BardSequenceSearch.OgcdPerSlot;

    /// <summary>
    /// GCD 分支上限（默认 = <see cref="BardSequenceSearch.GcdBranches"/>）。训练器 `--gcd-branches=`。
    /// 结构动作（伶牙俐齿 / 烈毒咬箭 / 狂风蚀箭）不占这个额度，永远并进候选。
    /// </summary>
    public int GcdBranches { get; init; } = BardSequenceSearch.GcdBranches;

    /// <summary>开窗时机（Auto = 规划窗口起点）；训练器 `--window-plan=off|auto`。</summary>
    public BardWindowPlan WindowPlan { get; init; } = BardPolicy.DefaultWindowPlan;

    /// <summary>歌轴（Auto = 放浪神就绪且窗覆盖时重唱）；训练器 `--song-plan=off|auto`。</summary>
    public BardSongPlan SongPlan { get; init; } = BardPolicy.DefaultSongPlan;

    /// <summary>伶牙俐齿安全冗余（毫秒，≤0 = 关）；生产每帧从用户设置同步，训练器给固定值。</summary>
    public long IronJawsSafetyMs { get; init; } = BardSequenceSearch.DefaultIronJawsSafetyMs;

    /// <summary>诊断用的强制开窗时刻（毫秒，0 = 关）；训练器 `--force-window-ms=`。</summary>
    public long ForceWindowMs { get; init; }

    /// <summary>外部时间轴；null = <see cref="BardTimeline.Empty"/>（纯反应式）。生产用 `ReplaceTimeline` 换轴。</summary>
    public BardTimeline? Timeline { get; init; }

    /// <summary>`SecondOgcd` 落点观察者（训练器 `ogcd-loss` 挂实现）；null = 生产不记账、不分配。</summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver { get; init; }

    /// <summary>
    /// 宿主的**亚帧单调时钟**（微秒）；null = 不接线规划器执行回路。
    ///
    /// <para>
    /// 只服务"这次搜索还能花多久"：规划器在线搜索的停止机制是 <see cref="PlanDeadline.IsExpired"/>，
    /// 读的是微秒读数；而包能看到的唯一时间量 `frame.Header.SampledAtMs` 在一帧之内是常量，
    /// 拿它当预算时钟等于永不超时。所以没有这个时钟时**不能**假装能截止，
    /// 只能整条回路都不开，而不是用一个假的时钟跑出"按时完成"的读数。
    /// </para>
    /// <para>
    /// <b>这个时钟必须是"计算时钟"，不能是"环境时基"（R3.2）。</b>
    /// 第 84 轮把生产入口接到 `ICombatRoutineClock` 上实测出两件事：① `--ai-run` 墙钟
    /// **13.3s → 20.4s** 而决策读数逐位不变；② 它无界的原因不是预算给小了，而是
    /// `CombatRoutineClockProvider` 当时转发的是 `IClock`，而模拟环境把 `IClock` 换成只随
    /// `world.Advance()` 前进的虚拟时钟 ⇒ 一次 `Run` 内部读数恒定 ⇒ `IsExpired` 恒假 ⇒
    /// `Deadline` 这一档结构上不可达。
    /// </para>
    /// <para>
    /// 两处已一起改掉：provider 现在转发 `IComputeClock`（`Framework/Services/IComputeClock.cs`，
    /// 任何环境都不替换），读数消费者是 `BardPlannerBridge.DeadlineStops` /
    /// `LastPlanBudgetExercised` 与 `BardPlannerBridgeTests` 的两条对照测试。
    /// 生产入口从这里接上；**决策权仍然不在回路手里**（`Step` 交出的下一状态被丢弃，
    /// 选招仍是束搜索），那一层留给 R4.3。
    /// </para>
    /// </summary>
    public ICombatRoutineClock? Clock { get; init; }

    /// <summary>
    /// **W4 的离线价值模型**；null = 用闭式兜底（模型接入之前的行为）。
    ///
    /// <para>
    /// 它替换的是 <c>BardPlannerBridge.EstimateReturnToGo</c> 里那段手写的下界修正，
    /// <b>不碰合法性</b>：`IsLegal`、候选域、搜索预算都不读它。所以"给了模型"与
    /// "没给模型"可能选出不同的方案，但都不会交出非法动作。
    /// </para>
    /// <para>
    /// null 是正常状态：测试、工具、trainer、benchmark 都不该被一份 159 KB 的产物拴住。
    /// 生产路径由 <c>BardAiPackageEntry.CreateRotation</c> 从嵌入资源装载后传进来——
    /// 那条路径上如果装载失败，ACR 起不来（见 `BardModelBundleResource`）。
    /// </para>
    /// </summary>
    public LoadedPlanModel? ValueModel { get; init; }

    /// <summary>
    /// **候选级线性先验**（可选）。非 null 时，桥在搜索给出方案后用它给当帧候选域打分，
    /// 首选领先超过余量就替换方案首步。
    ///
    /// <para>
    /// 它与 <see cref="ValueModel"/> 是两种东西：估值模型给**状态**打分（参与搜索的叶值），
    /// 这个给**动作**打分（只做首步的最后一道选择）。前者两次实测都让表现变差，
    /// 后者在离线标签上前提成立（留出点 top-1 0.845 / 后悔值 37.8 威力，闭式是 0.211 / 543）。
    /// </para>
    /// <para>
    /// null 是正常状态：默认不装。装上之后的效果必须用 <c>run</c> 同 seed 配对读数判，
    /// 关掉再跑一遍就是它的对照。
    /// </para>
    /// </summary>
    public BardCandidatePrior? CandidatePrior { get; init; }
}
