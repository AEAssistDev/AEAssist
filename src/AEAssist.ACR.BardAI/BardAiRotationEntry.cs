using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 唯一 rotation 的组合入口：动作目录 + 两条 lane 各一个 resolver + 手动控制的 UI/命令。
/// **决策在 <see cref="BardPolicy"/>（每帧编排）与 <see cref="BardDecisionLoop"/>（搜索 / 选招 / 开窗，A1-4）里**，
/// 这里只做"契约接线"——换一版权重不需要动这个文件。
/// </summary>
public sealed class BardAiRotationEntry
{
    /// <summary>rotation 的稳定 id。</summary>
    public const string RotationId = "ai.bard";

    // 起手只对"这一把"请求一次。**不能拿宿主的执行历史当"这一把还没出手"**：`ExecutionHistory`
    // 是跨场滚动的（`AttemptLedger` 只在容量满时淘汰，不在换场时清空），第一场之后它永远非空，
    // 于是第二把起手再也不会被请求。这里用倒计时/战斗状态自己的边沿做去重。
    private bool _openerRequested;

    // 运行期的规划器约束集：**包内唯一的一份**，由 resolver 每帧重写、由候选门读取。
    // 放在 rotation 入口而不是 `BardControl` 里：约束是"这一刻搜索域里什么不许做"，
    // 控制层是"玩家按了什么"——后者只是前者的一个来源。
    private readonly PlanConstraintSet _constraints = new();
    private bool _wasInCountdown;
    private bool _wasInCombat;
    private long? _lastCombatElapsedMs;
    // 时间轴来源与最后一次已投影的快照。`Create` 之后时间轴可能才被宿主解析出来，
    // 所以两条决策 lane 每帧调一次 `RefreshTimeline`；引用没变就不重建。
    private ICombatTimeline? _timelineSource;
    private TimelineSchedule? _timelineSchedule;
    private IGameLogHost? _timelineLog;

    /// <summary>按给定权重构造策略（训练器用这个入口，保证与生产同一份实现）。</summary>
    public static BardPolicy CreatePolicy(float[] weights) => BardPolicy.Create(weights);

    /// <summary>
    /// 本包声明的起手 plan 集合（与生产 `Create` 里 `.Plans(...)` 的同一份数据）。
    /// **给离线跑批用**：训练器要在同一套调度器里复现生产起手，不能自己抄一份序列——
    /// 抄一份就等于"训练与交付两个世界"，而对不上不会报错，只会让读数悄悄变好。
    /// </summary>
    public static IReadOnlyList<PlanDefinition> CreateOpenerPlans() => BardAiPlans.Build();

    /// <summary>
    /// 构建起手 plan，**并把 <paramref name="control"/> 作为每一步的复检判据**。
    ///
    /// <para>
    /// 与无参重载的区别就是"每一步提交前问不问玩家控制"。无参版本只用在不带控制语义的
    /// 场合（例如列 plan 清单）；生产装配走这个，于是"起手跑到一半关爆发"能挡住后续步骤。
    /// </para>
    /// </summary>
    public static IReadOnlyList<PlanDefinition> CreateOpenerPlans(BardControl control) =>
        BardAiPlans.Build(control);

    /// <summary>设置里的起手短名（`3g100` / `prepull` …）→ plan key；未知值回退默认起手。</summary>
    public static string OpenerPlanKey(string? openerSetting) => BardAiSettings.KeyForOpener(openerSetting);

    /// <summary>
    /// 这一套起手在**当前手动控制**下能不能整段跑完（训练器与包共用这一条判据）。
    /// 序列里只要有一个动作被关掉就整段不跑——固定序列不带候选集，mask 拦不住它。
    /// </summary>
    public static bool OpenerAllowedBy(string openerPlanKey, BardControl control) =>
        BardAiPlans.AllowedBy(openerPlanKey, control);

    /// <summary>不带宿主能力的构造：测试与工具用，控制面仍可用（只是没有聊天反馈）。</summary>
    public Rotation Create() => Create(new BardControl(), null);

    /// <summary>
    /// 生产装配。<paramref name="control"/> 由包入口持有并跨 rotation 重建复用：
    /// 玩家按下的"临时关爆发"不该因为一次热重载就被悄悄清掉。
    /// </summary>
    public Rotation Create(BardControl control, ICombatRoutineHostAbilities? host)
    {
        var policy = CreatePolicy(control, host);
        var commands = new BardAiCommands(control, host);
        return Rotation.Create()
            .ActionCatalog(BardActions.Catalog)
            // 起手是**数据**（`Ai/Runtime/BardAiPlans.cs`，与手写包共用同一份序列）：显式请求、固定执行，
            // 起手之后才交回策略。见 `BardAiPlans` 的注释与设计文档 §31。
            .Plans(BardAiPlans.Build(control))
            // Always lane 只有一条规则：**在倒计时里/开打后 3 秒内**把用户选的那套起手请求出来。
            // 它排在两条决策 lane 之前，所以起手一定先于策略的逐帧决策接管。
            .Resolver(ResolverLane.Always, "opener", (frame, context) => StartOpener(frame, context, control))
            // 两条 lane 各只有一个 resolver：意图与动作都在 policy 内部分别算，声明序不参与优先级。
            // context 是**唯一**的设置入口——policy 只在拿到它时才同步手动控制。
            .Resolver(ResolverLane.Gcd, "policy", (frame, context) =>
            {
                RefreshTimeline(policy);
                return policy.ResolveGcd(frame, context);
            })
            .Resolver(ResolverLane.Ogcd, "policy", (frame, context) =>
            {
                RefreshTimeline(policy);
                return policy.ResolveOgcd(frame, context);
            })
            // 热键绑的两个命名命令（"临时关爆发/DoT"）：mutation 只能写固定值，表达不了时长。
            .Command(commands.SuppressBurst)
            .Command(commands.SuppressDot)
            .Ui(BardAiSettings.Ui)
            // 被选中/重开一场时清掉"首次观测时刻"，否则时间特征会沿用上一场的起点。
            // 起手去重也一起清：换回来时可能正好是新的一把。
            .OnEnter(_ => ResetForNewRotation(policy));
    }

    // 独立成方法给测试/工具注入假宿主用：装配结果（时间轴）与 `Create` 是同一份。
    internal BardPolicy CreatePolicy(BardControl control, ICombatRoutineHostAbilities? host)
    {
        _timelineSource = host?.Services.Get<ICombatTimeline>();
        _timelineLog = host?.Log;
        _timelineSchedule = _timelineSource?.Current;
        BardPolicyOptions options = new()
        {
            Tuning = BardTuning.Prior,
            Control = control,
            Timeline = BardTimelineAdapter.From(_timelineSchedule),
            // **约束链的生产端**：包第一次在运行期持有并发一份规划器约束集。
            // 集合由 `BardResolver.Refresh` 每帧从 `control` 重写（先清过期、再重新贡献），
            // 于是"热键按下 → 下一帧候选门就看得见"是一条真链，而不是一份只有测试在用的类型。
            Constraints = _constraints,
            // **规划器执行回路的预算时钟**（R3.2）。
            //
            // 第 84 轮把这个位置接到 `ICombatRoutineClock` 上，实测 `--ai-run` 墙钟
            // **13.3s → 20.4s** 而决策读数逐位不变，于是被回退并写下"两个前置"。
            // 两个前置现在都补上了：
            //   ① **一个能让预算真的到期的时钟来源**：`CombatRoutineClockProvider` 以前转发的是
            //      `IClock`，而模拟环境把 `IClock` 换成只随 `world.Advance()` 前进的虚拟时钟
            //      ⇒ 一次 `Run` 内部读数恒定 ⇒ `PlanDeadline.IsExpired` 恒假 ⇒ `Deadline`
            //      结构上不可达。现在它转发 `IComputeClock`（任何环境都不替换）。
            //   ② **一个读数消费者**：`DeadlineStops` / `LastPlanBudgetExercised` /
            //      `LastPlanElapsedMicroseconds` + `BardPlannerBridgeTests` 的两条对照
            //      （会动 vs 只在帧间动的时钟），"预算有没有绑住搜索"从此有证据可挂。
            //
            // 但仍然**只接预算，不接决策权**：`Step` 交出的下一状态被丢弃，选招仍是束搜索。
            // 那一层要按"决策权变更"单独一轮做（计划 §12 的 R4.3）。
            Clock = host?.Services.Get<ICombatRoutineClock>(),
        };
        var policy = BardPolicy.Create(options);
        LogTimelineState(_timelineSchedule, initial: true);
        return policy;
    }

    private void ResetForNewRotation(BardPolicy policy)
    {
        policy.Reset();
        _openerRequested = false;
        _wasInCountdown = false;
        _wasInCombat = false;
        _lastCombatElapsedMs = null;
        // 重新进 rotation 时让下一帧重新投影时间轴：宿主可能已经换了一场/换了一份轴。
        _timelineSchedule = null;
        policy.ReplaceTimeline(BardTimeline.Empty);
    }

    // 时间轴在 `Create` 之后才被宿主解析出来是正常路径（rotation 先选中、首帧才 ResolveActiveTimeline）。
    // 每帧比较引用，变了才重建 `BardTimeline`；日志只在切换时打一条，不刷屏。
    private void RefreshTimeline(BardPolicy policy)
    {
        if (_timelineSource is null)
            return;
        var schedule = _timelineSource.Current;
        if (ReferenceEquals(schedule, _timelineSchedule))
            return;

        _timelineSchedule = schedule;
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        LogTimelineState(schedule, initial: false);
    }

    private void LogTimelineState(TimelineSchedule? schedule, bool initial)
    {
        if (_timelineLog is not { } log)
            return;
        if (_timelineSource is null)
        {
            log.Info("Bard AI: ICombatTimeline is not registered; timeline input stays empty (reactive behaviour).");
            return;
        }

        if (schedule is null)
        {
            log.Info(initial
                ? "Bard AI: no active timeline at rotation creation; will re-check each frame."
                : "Bard AI: active timeline cleared; timeline input is empty.");
            return;
        }

        log.Info($"Bard AI: timeline active ({schedule.Segments.Count} windows, {schedule.Targets.Count} targets, length={schedule.LengthMs}ms).");
    }

    // 起手的时机口径与手写包（`BardTriggerTable.OpenerDue`）一致：倒计时里、或者开打后 3 秒内。
    // 去重不用宿主的全局执行历史，见字段注释。
    //
    // **手动控制比起手更硬**：倒计时里两条决策 lane 不跑，控制状态不会由 `SyncControl` 刷新，
    // 所以这里自己读一次设置同步进 `control`，再问"这一整套序列允不允许跑完"。玩家关掉爆发之后，
    // 起手不该照样把猛者/战斗之声/光明神/纷乱箭按出去（此前受限场景实测出 5 次违规提交）。
    private ResolverResult StartOpener(ICombatFrame frame, IResolverContext context, BardControl control)
    {
        if (!OpenerDue(frame))
            return ResolverResult.NoDecision;

        control.ApplySettings(
            burstDisabled: !context.ReadBool(BardAiSettings.BurstEnabled),
            dotDisabled: !context.ReadBool(BardAiSettings.DotEnabled),
            banned: BardControl.ParseBannedActions(context.ReadStringList(BardAiSettings.BannedActions)));
        var openerKey = BardAiSettings.KeyForOpener(context.ReadOption(BardAiSettings.Opener));
        if (!BardAiPlans.AllowedBy(openerKey, control))
            return ResolverResult.NoDecision;

        // 请求交出去就记下"这一把已经起手"。宿主拒绝（Busy/UnknownPlan）时不重试：plan key 与
        // 目录是同一份声明，UnknownPlan 属于装配错误，该在启动/测试里暴露，而不是每帧重试掩盖。
        _openerRequested = true;
        return ResolverResult.RequestPlan(new PlanRequest(openerKey, "ai.bard.opener"));
    }

    private bool OpenerDue(ICombatFrame frame)
    {
        var countdown = frame.Encounter.CountdownRemainingMs is >= 0;
        var inCombat = frame.Encounter.InCombat == true;

        // 新一次倒计时 = 新的一把（取消后重新 /countdown 也算）。这是最可靠的"开打前"边沿。
        if (countdown && !_wasInCountdown)
            _openerRequested = false;
        _wasInCountdown = countdown;

        // 一场战斗结束（InCombat true→false）后允许下一把重新起手。**不在"倒计时结束、InCombat
        // 还没翻真"的那几帧清**：那会把倒计时里已经请求过的起手忘掉，归零后再请求一次，整段重来。
        if (!inCombat && _wasInCombat)
            _openerRequested = false;
        _wasInCombat = inCombat;

        // 部分环境没有 CombatElapsedMs；真机有。它回退（新一场）时同样允许重新起手。
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
        {
            if (_lastCombatElapsedMs is { } last && elapsed < last)
                _openerRequested = false;
            _lastCombatElapsedMs = elapsed;
        }

        if (_openerRequested)
            return false;
        // 倒计时里只要这一把还没有请求过就请求：起手自己的第一步带 `countdown: 1_500`，会等到锚点。
        if (countdown)
            return true;
        if (!inCombat)
            return false;
        return frame.Encounter.CombatElapsedMs is { } combatElapsed
            ? combatElapsed <= 3_000
            // 没有"这场打了多久"这个事实（模拟器/采样缺口）时，退到"这一战还没有任何提交"。
            // 这是唯一还会读全局历史的地方，只在事实缺失时生效。
            : frame.ExecutionHistory.Entries.IsEmpty;
    }
}
