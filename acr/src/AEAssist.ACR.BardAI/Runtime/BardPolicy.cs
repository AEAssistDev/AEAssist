using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **决策层的外壳**：装配一次，之后每帧只做"投影 → 按约束集生成候选 → 选动作 → 翻成 intent"。
///
/// <para>
/// 内部只有一个执行面 <see cref="BardResolver"/>。它自己不做搜索：候选由目录枚举、
/// 价值由精确威力期望算、显式策略由宿主侧的 <c>IPolicyProvider</c> 注入。本类只持有跨帧对象
/// （观测 <see cref="BardObservation"/>、控制 <see cref="BardControl"/>、约束集
/// <see cref="PlanConstraintSet"/>、会话记忆 <see cref="BardSessionMemory"/>、死亡恢复
/// <see cref="BardRecoveryController"/>、诊断 <see cref="BardDiagnostics"/>）并把读数转发出去。
/// </para>
/// <para>
/// **装配入口只有一个**：<see cref="BardPolicy.Create"/> + <see cref="BardPolicyOptions"/>；
/// 构造函数私有。属性 setter 保留给生产的 `ReplaceTimeline` 与训练器/测试的后置赋值。
/// 不写文件、不读时钟，时间只来自帧头与观测层的 `ElapsedMs`。
/// </para>
/// </summary>
public sealed class BardPolicy
{
    private readonly BardObservation _observation = new();
    private readonly BardControl _control;
    private readonly PlanConstraintSet _constraints;

    // 死亡/复活恢复状态机：字段与判定整体在 `BardRecoveryController`，本类只转发读数与调用。
    private readonly BardRecoveryController _recovery = new();

    // 跨帧「会话记忆」：上一发 GCD、爆发窗起点、两条 DoT 的快照倍率与执行历史水位都在
    // `BardSessionMemory` 里；本类只按帧推进它、读它，不留这些字段。
    private readonly BardSessionMemory _memory = new();

    // 收益参数集：两层不读它（L1 的算术是闭式的），保留只因为观测层仍用它复算动作威力读数。

    // 只读诊断面：SecondOgcd 提交报告；本类只转发读数。
    private readonly BardDiagnostics _diagnostics = new();

    // 两条 lane 的执行 / 提交面：投影、候选、选择与 intent 拼装都在这里。
    private readonly BardResolver _resolver;

    // 伶牙俐齿安全冗余的入口值：首帧交给 resolver，之后每帧由它从设置项同步回自己的字段。
    // 本类保留一份是为了 `ResolverConfig` 能给出"还没被设置项覆盖过"时的初值。
    private long _ironJawsSafetyMs;

    // 防御类硬性规则的血量阈值入口值（同上：首帧给 resolver，之后它自己从设置项同步）。
    private int _defensiveHpPercent;

    // 起手期望的目标拍入口值（同上：首帧给 resolver，之后它自己从设置项 `opener` 同步）。
    private byte _openerTargetBurstGcd;

    // 起手这一段要不要喝爆发药（同上，首帧给 resolver）。
    private bool _openerUsePotion = true;

    // 整场禁用爆发药（训练器 `--potion=off`）：true 时固定序列的药水步与稳态药水规则都不生效。
    private bool _suppressPotion;

    /// <summary>
    /// **唯一装配入口**：<see cref="BardPolicyOptions"/> 的每一项落到下面同一批字段上；省略 = 生产默认。
    /// </summary>
    public static BardPolicy Create(BardPolicyOptions? options = null)
    {
        options ??= new();
        return new(options);
    }


    /// <summary>唯一构造函数：**私有**，外部只能经 `Create` 装配。</summary>
    private BardPolicy(BardPolicyOptions options)
    {
        _control = options.Control ?? new BardControl();
        // 约束集：**永远有一份**。给了就用调用方那份（生产入口每帧往里喂玩家控制），没给就自建一份。
        // 两层把这份集合直接交给内核：`IsLegal` 读的就是它，所以"玩家关掉爆发"不需要第二处判据。
        _constraints = options.Constraints ?? new PlanConstraintSet();
        // **同一个实例挂两份引用**：内核按 `PlanConstraintSet` 判、控制层按 `IsBlocked` 判。
        _control.Constraints = _constraints;
        _ironJawsSafetyMs = options.IronJawsSafetyMs;
        _defensiveHpPercent = options.DefensiveHpPercent;
        _openerTargetBurstGcd = options.OpenerTargetBurstGcd;
        _openerUsePotion = options.OpenerUsePotion;
        _suppressPotion = options.SuppressPotion;
        // 队伍支援窗起点：观测层的相位从这里读，排班锚点与估值模板由 resolver 首帧按同一份数下发。
        _observation.PartyWindowStartMs = options.PartyWindowStartMs;
        _resolver = new BardResolver(
            _observation,
            _control,
            _memory,
            _recovery,
            _diagnostics,
            _constraints,
            aoeCoverageRadiusYalms: options.AoeCoverageRadiusYalms,
            schedule: options.Schedule,
            parameters: options.Parameters,
            policy: options.Policy,
            constraintProfile: options.ConstraintProfile,
            audit: options.Audit);
        // 时间轴与诊断接缝。
        Timeline = options.Timeline ?? BardTimeline.Empty;
        _observation.Timeline = Timeline;
        OgcdCommitObserver = options.OgcdCommitObserver;
    }

    /// <summary>
    /// 本场是否整场禁用爆发药（构建起手 plan 与稳态药水规则都读它）。
    /// 训练器 `--potion=off` 走这里；生产恒为 false。
    /// </summary>
    public bool SuppressPotion => _suppressPotion;

    /// <summary>
    /// 外部时间轴。**默认没有**（`BardTimeline.Empty`）：拿不到就等于"什么都不知道"，策略退化成纯反应式。
    /// 换战斗/换时间轴只改这一个对象。
    /// </summary>
    public BardTimeline Timeline { get; set; } = BardTimeline.Empty;

    /// <summary>
    /// 换轴：替换快照并让下一帧重新投影。**下一帧生效**，不是重建 rotation；
    /// 跨帧记录不清（它们属于战斗进程）。
    /// </summary>
    public void ReplaceTimeline(BardTimeline timeline)
    {
        Timeline = timeline;
        // 目标表/黑名单与窗口是同一份快照：观测层下一帧必须看到同一份，否则会出现"窗口已经换了、
        // 目标表还是上一场"的混轴。这里直接投影，`Resolve` 每帧也会再同步一次。
        _observation.Timeline = timeline;
        // 换场 / 换轴：预案与投影全部作废，两条 lane 下一帧必须重新算。
        _resolver.InvalidateFrame();
    }

    /// <summary>
    /// 换排班：应对轴命中时用它的歌轴/窗头/暂缓条件与两个容差替换出厂值。
    /// **下一帧生效**；一帧都没交过时与构造时传入的效果等价。
    /// </summary>
    /// <param name="plan">新的排班表。</param>
    /// <param name="parameters">新的容差。</param>
    public void ReplaceSchedule(SchedulePlan plan, BardPolicyParameters parameters) =>
        _resolver.ReplaceSchedule(plan, parameters);

    /// <summary>当前排班表（诊断与测试读）。</summary>
    public SchedulePlan Schedule => _resolver.Schedule;

    /// <summary>当前两个容差（诊断与测试读）。</summary>
    public BardPolicyParameters Parameters => _resolver.Parameters;

    /// <summary>最近一帧第二层选中的 GCD（没有时为 <see cref="BardAction.BurstShot"/>，看 <see cref="HasGcd"/>）。</summary>
    public BardAction LastGcd => _resolver.LastGcd;

    /// <summary>最近一帧 oGCD 选中的动作。</summary>
    public BardAction LastOgcd => _resolver.LastOgcd;

    /// <summary>
    /// 最近一帧 GCD 选中的动作；没交出动作时是 null。
    /// 语义是"策略这一帧打了什么"——两层只有一个决策者，这一发不来自搜索结果。
    /// </summary>
    public BardAction? LastGcdCandidate => _resolver.HasGcd ? _resolver.LastGcd : null;

    /// <summary>最近一帧 oGCD 选中的动作；没交出动作时是 null。</summary>
    public BardAction? LastOgcdCandidate => _resolver.HasOgcd ? _resolver.LastOgcd : null;

    /// <summary>
    /// 两层没有序列分：L1 只比即时收益，恒返回 <see cref="float.NaN"/>。
    /// 留着这个成员是为了让"决策轨迹"这类只读诊断面继续有一列可写，该列恒为 NaN。
    /// </summary>
    public float LastGcdScore => float.NaN;

    /// <summary>语义同 <see cref="LastGcdScore"/>。</summary>
    public float LastOgcdScore => float.NaN;

    public bool HasGcd => _resolver.HasGcd;

    public bool HasOgcd => _resolver.HasOgcd;

    /// <summary>最近一帧 GCD 交出去时选的目标（自身动作是 <see cref="PlanTargetId.None"/>）。</summary>
    public PlanTargetId LastGcdTarget => _resolver.LastGcdTarget;

    /// <summary>本帧投影出来的规划状态（只读诊断面）。</summary>
    public PlannerState CurrentPlannerState => _resolver.CurrentState;

    /// <summary>最近一帧重建后约束集里的条数（`null` = 没有约束集）。</summary>
    public int? LastConstraintCount => _resolver.LastConstraintCount;

    /// <summary>约束集一共被重建过多少次（每帧至多一次）。</summary>
    public int ConstraintRebuilds => _resolver.ConstraintRebuilds;

    /// <summary>
    /// **把动作交出去过多少次**（分母）。与 <see cref="SubmissionConsumed"/> 之差
    /// = "交过但没拿到回执"的次数；拒绝**不偷走**这一发，所以这个数会涨到宿主收下为止。
    /// </summary>
    public int SubmissionHandedOut => _resolver.SubmissionHandedOut;

    /// <summary>**交出去之后拿到回执、因而被划掉的那几发**（分子）。</summary>
    public int SubmissionConsumed => _resolver.SubmissionConsumed;

    /// <summary>两条车道都没选出动作的帧数（oGCD 车道最优 ≤ 0 时是正常现象）。</summary>
    public int NoneChoices => _resolver.NoneChoices;

    /// <summary>最近一帧候选枚举出来的条数（掉到 0 说明合法性判据把整条车道掐死了）。</summary>
    public int LastCandidateCount => _resolver.LastCandidateCount;

    /// <summary>最近一帧投影掉了多少类事实（诊断，与 `BardStateProjector.ProjectionGaps` 同一份）。</summary>
    public int ProjectionGaps => _resolver.ProjectionGaps;

    /// <summary>因本 GCD 周期织入预算已满而被拒的 oGCD 数。</summary>
    public int WeaveBudgetRejections => _resolver.WeaveBudgetRejections;

    /// <summary>歌被整条搁置过几次（只读诊断；每次 = 歌轴停 5 秒）。</summary>
    public int SongBlockCount => _resolver.SongBlockCount;

    /// <summary>爆发排班项被搁置过几次（只读诊断；每次只停那一项）。</summary>
    public int BurstStepSkipCount => _resolver.BurstStepSkipCount;

    /// <summary>死亡恢复期从候选域里剔掉的爆发开关数（诊断）。</summary>
    public int RecoveryVetoes => _resolver.RecoveryVetoes;

    /// <summary>决策面审计（null = 没接审计；见 <see cref="BardPolicyOptions.Audit"/>）。</summary>
    public BardDecisionAudit? Audit => _resolver.Audit;

    /// <summary>当前生效的三种约束作用开关。</summary>
    public BardConstraintProfile ConstraintProfile => _resolver.ConstraintProfile;

    /// <summary>当前注入的选择规则。</summary>
    public IPolicyProvider Policy => _resolver.Policy;

    /// <summary>伶牙俐齿安全冗余改判过几次（诊断：安全层真的生效过几次）。</summary>
    public int IronJawsOverrides => _resolver.IronJawsOverrides;

    /// <summary>当前生效的伶牙俐齿安全冗余（毫秒）；0 = 关掉这条强制。</summary>
    public long IronJawsSafetyMs => _resolver.IronJawsSafetyMs;

    /// <summary>防御硬性规则改判过几次（诊断：时间轴请求与血量阈值合计生效过几次）。</summary>
    public int DefensiveOverrides => _resolver.DefensiveOverrides;

    /// <summary>当前生效的防御规则血量阈值（百分比）；0 = 关掉这条规则。</summary>
    public int DefensiveHpPercent => _resolver.DefensiveHpPercent;

    /// <summary>
    /// **训练器专用**的 `SecondOgcd` 落点观察者（默认 `null` = 生产不记账、不分配）。
    /// </summary>
    public IBardOgcdCommitObserver? OgcdCommitObserver
    {
        get => _diagnostics.OgcdCommitObserver;
        set => _diagnostics.OgcdCommitObserver = value;
    }

    /// <summary>手动控制状态。生产路径每帧从设置同步，训练器按场景直接写——mask 只有一套判据。</summary>
    public BardControl Control => _control;

    /// <summary>
    /// 烈毒咬箭身上那份快照的增伤倍率（诊断/离线复算用）。它是**策略私有的跨帧事实**，存在
    /// <see cref="BardSessionMemory"/> 里。
    /// </summary>
    public float CausticSnapshotMultiplier => _memory.CausticSnapshotMultiplier;

    /// <summary>狂风蚀箭身上那份快照的增伤倍率（语义同上）。</summary>
    public float StormSnapshotMultiplier => _memory.StormSnapshotMultiplier;

    // ── 死亡/恢复读数（诊断；不参与打分） ─────────────────────────────────────────────
    /// <summary>玩家此刻是否死亡（策略自己看的边沿，不依赖时间轴）。</summary>
    public bool IsDead => _recovery.IsDead;

    public int DeathCount => _recovery.DeathCount;

    public int ResurrectionCount => _recovery.ResurrectionCount;

    /// <summary>最近一次死亡边沿的毫秒；`NeverMs` = 本场还没死过。</summary>
    public long DeathAtMs => _recovery.DeathAtMs;

    /// <summary>最近一次复活边沿的毫秒；`NeverMs` = 本场还没复活过。</summary>
    public long ResurrectedAtMs => _recovery.ResurrectedAtMs;

    /// <summary>最近一次死亡时（死前最后一帧）的爆发相位。</summary>
    public BardBurstPhase BurstPhaseAtDeath => _recovery.BurstPhaseAtDeath;

    /// <summary>最近一次死亡时记录的**死前**事实（歌/DoT/资源/爆发 buff）。</summary>
    public BardDeathSnapshot LastDeath => _recovery.LastDeath;

    /// <summary>`BurstJustOpened` 后是否仍在"等下一窗"的爆发门里。</summary>
    public bool BurstSwitchesHeld => _recovery.BurstSwitchesHeld;

    /// <summary>复活后到恢复完成之间提交的 GCD 数；`-1` = 还没恢复完成。</summary>
    public int RecoveryGcds => _recovery.RecoveryGcds;

    /// <summary>恢复完成（歌在唱或按循环推迟 + 存活焦点两条 DoT 都在）的时刻；`NeverMs` = 还没完成。</summary>
    public long RecoveryCompletedAtMs => _recovery.RecoveryCompletedAtMs;

    /// <summary>恢复完成时歌是否按循环被推迟（死在军神后等爆发窗唱放浪神；诊断）。</summary>
    public bool RecoverySongDeferred => _recovery.RecoverySongDeferred;

    /// <summary>复活那一刻算出来的歌复唱网格摆位（先唱哪首、WM 网格目标、被迫空档、对齐误差）。</summary>
    public BardRecoverySongPlan RecoverySongPlan => _recovery.RecoverySongPlan;

    /// <summary>终章判据读到的尾声层数（0..3）；`-1` = 这次恢复里 RF 没量到。</summary>
    public int CodaAtRf => _recovery.CodaAtRf;

    /// <summary>那一发 Radiant Finale 真正落地时的尾声层数（0..3）；`-1` = 没量到。</summary>
    public int CodaAtCast => _recovery.CodaAtCast;

    /// <summary>终章判据是否按住过那一发 Radiant Finale（true = "不交"那一侧）。</summary>
    public bool CodaHeldAtRf => _recovery.CodaHeldAtRf;

    /// <summary>本次补交的爆发开关实际与本窗重叠的秒数（诊断，不进决策与门）。</summary>
    public double BurstOverlapS => _recovery.BurstOverlapS;

    /// <summary>
    /// 清掉首次观测时刻与跨帧记录（换目标/重开一场时调）：`BardAiRotationEntry` 的 `OnEnter` 与训练器
    /// 每场开头的 `Reset`。**没有独立的"进入战斗"边沿调用**——重锚由观测层识别，跨帧记录由
    /// `DropCrossFrameStateBefore` 按"记录时刻 ≥ 当前战斗时刻"作废（相等也算）。
    /// </summary>
    public void Reset()
    {
        _observation.Reset();
        _memory.Reset();
        _recovery.Reset();
        _diagnostics.Reset();
        _resolver.Reset();
    }

    /// <summary>
    /// 离线规划器在 `Fork()` 出来的世界上续跑时用：把策略眼里的战斗时刻锚到真实 episode 的同一时刻。
    /// **生产路径不调**。锚点换了必须让下一帧重新刷新，但跨帧记录**不清**——Fork 的语义是"接着打"。
    /// </summary>
    public void ResumeAt(long fightElapsedMs, long nowMs)
    {
        _observation.ResumeAt(fightElapsedMs, nowMs);
        _resolver.InvalidateFrame();
    }

    /// <summary>GCD lane 的决策：返回 catalog-backed intent 或不出手。</summary>
    /// <param name="context">
    /// resolver 上下文（生产路径传入）。**传了才同步手动控制的设置**；训练器传 null，
    /// 由场景直接写 <see cref="Control"/>，这样训练不会把玩家设置当成策略的一部分。
    /// </param>
    public ResolverResult ResolveGcd(ICombatFrame frame, ICallbackContext? context = null) =>
        _resolver.ResolveGcd(frame, context, ResolverConfig);

    /// <summary>oGCD lane 的决策：返回 catalog-backed intent 或不出手。</summary>
    /// <param name="context">resolver 上下文；语义与 <see cref="ResolveGcd"/> 相同。</param>
    public ResolverResult ResolveOgcd(ICombatFrame frame, ICallbackContext? context = null) =>
        _resolver.ResolveOgcd(frame, context, ResolverConfig);

    // 执行面配置快照：每帧读当时的值，resolver 不回读策略对象。
    private BardResolverConfig ResolverConfig => new()
    {
        Timeline = Timeline,
        IronJawsSafetyMs = _ironJawsSafetyMs,
        DefensiveHpPercent = _defensiveHpPercent,
        OpenerTargetBurstGcd = _openerTargetBurstGcd,
        OpenerUsePotion = _openerUsePotion,
        SuppressPotion = _suppressPotion,
        PartyWindowStartMs = _observation.PartyWindowStartMs,
    };
}

