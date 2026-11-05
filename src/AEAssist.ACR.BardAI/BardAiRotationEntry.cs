using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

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

    // 运行期的规划器约束集：**包内唯一的一份**，由 resolver 每帧重写、由候选门读取。
    // 放在 rotation 入口而不是 `BardControl` 里：约束是"这一刻搜索域里什么不许做"，
    // 控制层是"玩家按了什么"——后者只是前者的一个来源。
    private readonly PlanConstraintSet _constraints = new();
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

    /// <summary>设置里的起手短名（`3g100` / `fr100` …）→ plan key；未知值回退默认起手。</summary>
    public static string OpenerPlanKey(string? openerSetting) => BardAiSettings.KeyForOpener(openerSetting);

    /// <summary>
    /// 这一套起手在**当前手动控制**下能不能整段跑完（训练器与包共用这一条判据）。
    /// 序列里只要有一个动作被关掉就整段不跑——固定序列不带候选集，mask 拦不住它。
    /// </summary>
    public static bool OpenerAllowedBy(string openerPlanKey, BardControl control) =>
        BardAiPlans.AllowedBy(openerPlanKey, control);

    /// <summary>不带宿主能力的构造：测试与工具用，控制面仍可用（只是没有聊天反馈）。</summary>
    public Rotation Create() => Create(new BardControl(), null, null);

    /// <summary>
    /// 生产装配。<paramref name="control"/> 由包入口持有并跨 rotation 重建复用：
    /// 玩家按下的"临时关爆发"不该因为一次热重载就被悄悄清掉。
    ///
    /// <para>
    /// <paramref name="valueModel"/> 是包入口装载好的离线价值模型，一路传到
    /// <c>BardPlannerBridge</c>。<b>可以为 null</b>：测试、工具、benchmark 都不该被一份
    /// 159 KB 的产物拴住，它们用闭式兜底（模型没接之前的行为）。
    /// </para>
    /// </summary>
    public Rotation Create(BardControl control, ICombatRoutineHostAbilities? host, LoadedPlanModel? valueModel = null, BardCandidatePrior? candidatePrior = null)
    {
        var policy = CreatePolicy(control, host, valueModel, candidatePrior);
        var commands = new BardAiCommands(control, host);
        return Rotation.Create()
            .ActionCatalog(BardActions.Catalog)
            // **这里没有 `.Plans(...)`，也没有 Always lane 的起手请求**（计划 §5 W2 的删除项）。
            //
            // 以前这里声明 `BardAiPlans.Build(control)`，再由 Always lane 在倒计时/开打后 3 秒内
            // 把选中的那套起手 `RequestPlan` 出来：起手是一份写死的 45 秒序列，plan 激活后
            // 每一步按序执行，策略在这段时间里根本不参与。它的存在理由是"每帧 argmax 表达不了
            // 顺序依赖"，但那说的是**旧的每帧打分**；现在的 owner 求的是整条轨迹（`PlanDeadlineSearch`），
            // 顺序依赖本来就是它的输出，不需要另一个人先抢 45 秒。
            //
            // 删掉之后，"开打前预铺 DoT"这类动作由 owner 自己在预拉窗口里签出来
            // （`PlanFirstIntentToken.IsPrePull` → `ActionIntent.PrePull`，宿主按
            // `ExecutionWindow.PrePullOpenMs` 封顶）。
            //
            // **不做可切回旧路径**：留一个"回退到固定起手"的开关，等于给任何新方案的缺陷
            // 准备了一条掩盖它的路；计划 §5 要求失败时修新方案。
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
            .OnEnter(_ => ResetForNewRotation(policy));
    }

    // 独立成方法给测试/工具注入假宿主用：装配结果（时间轴）与 `Create` 是同一份。
    internal BardPolicy CreatePolicy(BardControl control, ICombatRoutineHostAbilities? host, LoadedPlanModel? valueModel = null, BardCandidatePrior? candidatePrior = null)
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
            // 离线价值模型（W4）。**只有生产入口给得出它**——包入口在 `CreateRotation` 里
            // 从嵌入资源装载、校验拓扑，再传到这里。其余构造路径（测试、工具、
            // trainer、benchmark）传 null，走闭式兜底。
            ValueModel = valueModel,
            // 候选级先验（`BardCandidatePriorResource`）：**只给生产入口**。
            // 它不参与估值、不参与 `IsLegal`、不参与搜索预算，只在桥给出方案之后
            // 用先验给候选域打分、领先超过余量就替换首步——而且只替换 oGCD。
            CandidatePrior = candidatePrior,
        };
        var policy = BardPolicy.Create(options);
        LogTimelineState(_timelineSchedule, initial: true);
        return policy;
    }

    private void ResetForNewRotation(BardPolicy policy)
    {
        policy.Reset();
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

    // **固定起手的生产实现已删除**（计划 §5 W2）。
    //
    // 这里原来有 `StartOpener`（Always lane 的请求者）与 `OpenerDue`（倒计时/开打 3 秒内的去重边沿）。
    // 它们服务的是一条"写死 45 秒序列、策略在整段里不参与"的路径。删掉的理由写在上面的装配注释里；
    // 保留的任何一条"切回旧起手"的口子都会成为新方案缺陷的遮羞布。
    //
    // 下面三个方法**只剩离线用途**：训练器的对照组（`--opener=...`）要在同一套调度器里复现
    // "有固定起手时能打多少"，那是**测量**旧做法，不是生产决策。生产装配不再引用它们。
}
