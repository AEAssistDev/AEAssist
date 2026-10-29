using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **规划器在生产帧上的最小接通**：每帧把观测投影成规划起点，走一步机制推进。
///
/// <para>
/// 它存在的理由是一条阶段级事实（P2 阶段评审的头条）：P0–P2 建起来的整条链
/// ——状态机、机制模型、事件全序、义务推进、非法性判定——**从未在战斗路径上执行过一次**。
/// <see cref="BardPlanningKernel"/> 在 `src/` 里零构造点，46 处引用全在 `test/`。
/// </para>
/// <para>
/// <b>它今天不参与选招。</b> 选招仍由 <c>BardSequenceSearch</c> 的束搜索做。
/// 规划器进选招需要先有"它给的方案比束搜索好"的证据，而那要先让它在真实帧上跑起来、
/// 把它的读数露出来——这正是本类型的作用。直接接进选招、同时没有任何对照，
/// 等于用一个没被验证过的求解器替换一个已经调好的，而那是最难回退的一类改动。
/// </para>
/// <para>
/// <b>为什么只走一步而不是每帧 <see cref="PlanOracle.Solve"/>：</b> 完整 oracle 是
/// 离线/短时域工具（实测 h=2400 需要 25 秒、400 万节点），每帧跑一次会把帧预算烧穿。
/// 推进步是 O(状态) 的，可以在每帧上跑。
/// </para>
/// <para>
/// <b>它不改变任何决策。</b> 读数是只读的，供诊断与后续阶段消费。
/// </para>
/// </summary>
public sealed class BardPlannerBridge
{
    // 每帧推进只需要一个"下一个事件"的视界；它不必等于选招的搜索深度。
    // 2 秒覆盖一个 GCD 周期，够看到下一个机制边界。
    private const long EventHorizonMs = 2_000;

    private readonly BardPlanningKernel _kernel;

    // 把帧上的 ObjectId 折成规划器的生命周期身份。**它必须是跨帧的**：
    // 序号的意义就是"这一次出现"与"上一次出现"不同，单帧内发号发不出这个区别。
    private readonly PlannerTargetLifecycles _targets = new();

    // 缓存键四元组的派生。**同样必须跨帧复用**：每帧新建一个的话状态版本永远从 1 开始，
    // "世界变了"这一档就永远是死的（见 `PlanDeclaredVersions` 的文档）。
    private PlanDeclaredVersions _versions;

    // 每帧从当帧观测**重投影**，而不是接着上一帧的状态往下滚。
    //
    // 为什么不接着滚：规划状态是"从此刻往后看"的起点，而战斗里状态每帧都在被外部改变
    // （buff 到期、目标切换、量谱变化）。接着滚等于假设世界只在规划器自己动作时变化，
    // 而那会让状态与现实静默分叉——分叉的读数看起来正常，只是越算越不对。
    private PlannerState _state;

    /// <summary>构造一个桥；<paramref name="constraints"/> 非 null 时规划器会看见玩家控制。</summary>
    public BardPlannerBridge(PlanConstraintSet? constraints = null) =>
        _kernel = new BardPlanningKernel(EventHorizonMs, constraints: constraints);

    /// <summary>最近一次推进解出的事件种类；还没推进过或视界内无事件时是 <c>null</c>。</summary>
    public PlanEventKind? LastEventKind { get; private set; }

    /// <summary>最近一次推进解出的事件时刻；没有时是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long LastEventAtMs { get; private set; } = PlannerClock.UnknownMs;

    /// <summary>累计推进次数（诊断用）。</summary>
    public long AdvanceCount { get; private set; }

    /// <summary>当前投影出的规划状态（只读快照，供诊断与后续阶段读）。</summary>
    public PlannerState State => _state;

    /// <summary>最近一帧投影出的敌人槽位数（含当前目标与焦点目标，按 ObjectId 去重）。</summary>
    public int ProjectedTargetCount => _state.EnemyCount;

    /// <summary>
    /// 累计因为容量已满而**没有**进投影的目标数。
    ///
    /// <para>
    /// 它单独暴露而不是让 `AddTarget` 抛：容量是 <see cref="PlanCapacity.Enemies"/>，
    /// 而一帧最多三个目标（当前 + 两个焦点），正常路径走不到。但"走不到"不等于"不许有读数"——
    /// 一旦有人往投影里加第四个目标，这里会先涨，而不是让帧循环里抛一个
    /// `InvalidOperationException`。
    /// </para>
    /// </summary>
    public long DroppedTargets { get; private set; }

    /// <summary>
    /// **本帧投影对应的版本四元组**——即调用方该拿去当缓存键 / 传给执行回路的那一份。
    ///
    /// <para>
    /// 它由 <see cref="PlanDeclaredVersions"/> 从离散观测事实派生；同一份观测连续投影两次返回相等版本，
    /// 只有世界真的变了（HP、量谱、死亡、敌人集合形状、约束、模型、环境）才动。
    /// <b>不是</b> <see cref="PlannerState.Versions"/>：那个字段每改一次时间就递增一次，
    /// 拿它当缓存键会让缓存永不命中。
    /// </para>
    /// </summary>
    public PlanStateVersions DeclaredVersions { get; private set; }

    /// <summary>
    /// 新一场：生命周期序号全部作废，读数归零。
    ///
    /// <para>
    /// **必须与战斗/rotation 的边界同步调用**。不调的话，上一场的 ObjectId 会带着旧序号
    /// 跨到下一场，而序号正是"旧快照作废"的依据——于是上一场的 DoT 快照会被当成这一场的。
    /// </para>
    /// </summary>
    public void Reset()
    {
        _targets.Reset();
        _versions.Reset();
        _state = default;
        DeclaredVersions = default;
        LastEventKind = null;
        LastEventAtMs = PlannerClock.UnknownMs;
        AdvanceCount = 0;
        DroppedTargets = 0;
    }

    /// <summary>
    /// 从当帧观测重投影规划起点，然后推进到下一个事件。
    ///
    /// <para>
    /// 视界内没有事件时**不抛也不算错**：那是正常情形（GCD 还远、也没有别的到期），
    /// 读数会如实变成 <c>LastEventKind = null</c>。
    /// </para>
    /// </summary>
    public void AdvanceThroughOneEvent(BardObservation observation, ICombatFrame frame)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(frame);

        var now = frame.Header.SampledAtMs;
        var horizonMs = now + EventHorizonMs;
        _state = Project(observation, horizonMs);

        // 版本派生必须在**投影之后、推进之前**：推进会把 `NowMs` 推向前，
        // 而"世界声明的版本"描述的是本帧投影出的起点，不是推进后的推演状态。
        DeclaredVersions = _versions.Next(_kernel, in _state);

        if (!_kernel.AdvanceToNextEvent(_state, horizonMs, out var next, out var atMs))
        {
            LastEventKind = null;
            LastEventAtMs = PlannerClock.UnknownMs;
            return;
        }

        _state = next;
        LastEventKind = atMs.Kind;
        LastEventAtMs = atMs.DueAtMs;
        AdvanceCount++;
    }

    /// <summary>
    /// 把当帧观测投影成规划起点状态。
    ///
    /// <para>
    /// **这个投影放在包内，不放在共享内核里**：内核（`AEAssist.ACR.Shared/Planning/`）
    /// 被链接进 `Planner.Tests` 与 `Planner.Cli`，而那两个工程**不引用** `AEAssist.ACR.BardAI`
    /// ——在内核里写 `BardObservation` 会让它们编译不过。这是真实的跨层约束，不是风格问题。
    /// </para>
    /// <para>
    /// **只投影观测层真的有的量。** 观测层给不出的留未知，由 `PlannerState` 的既有语义
    /// 保守处理——不在这里编默认值。把"我不知道"写成"是 0"会让所有依赖它的动作
    /// 判成合法或非法，而两种结果都没有可见症状。
    /// </para>
    /// </summary>
    private PlannerState Project(BardObservation observation, long horizonMs)
    {
        var state = _kernel.CreateStart();
        var facts = observation.State;

        state.NowMs = facts.NowMs;
        state.GcdRemainingMs = Math.Max(0, facts.GcdRemainingMs);
        state.CombatEndMs = horizonMs;

        // 观测层只给**百分比** HP。按 100 缩放成自洽的相对量：机制判据（"会不会死"）
        // 只用比例，所以这个换算不引入误差；但它**不能**当真实 HP 用在伤害计算上
        // ——那属于 P3 的伤害模型，不在这里。
        state.MaxHp = 100;
        state.Hp = facts.IsDead ? 0u : (uint)Math.Clamp(facts.PlayerHpPercent, 0, 100);
        state.IsDead = facts.IsDead;

        // 量谱：给得出的照搬，给不出的留未知（不猜 0）。
        SetGauge(ref state, PlanGaugeField.ActiveSong, (int)facts.Song);
        SetGauge(ref state, PlanGaugeField.SongRemainingMs, (int)Math.Max(0, facts.SongRemainingMs));
        SetGauge(ref state, PlanGaugeField.Repertoire, facts.Repertoire);
        SetGauge(ref state, PlanGaugeField.SoulVoice, facts.SoulVoice);

        ProjectTargets(ref state, in facts);

        return state;
    }

    /// <summary>
    /// **把当帧的目标表投影成敌人槽位。**
    ///
    /// <para>
    /// 在这之前 <c>Project</c> 从不调用 <see cref="BardPlanningKernel.AddTarget"/>，
    /// 于是 <c>EnemyCount</c> 恒为 0。后果不是"少了一份读数"，而是两件事同时不成立：
    /// 规划器的环境哈希折的"敌人数量/身份/可打性"恒等于折 0，
    /// 而敌对动作在 <c>IsLegal</c> 里因为"没有可攻击目标"全部非法——
    /// 搜索能产出的方案只剩等待与推进。那是一份**看起来在跑、其实在空世界里的**方案。
    /// </para>
    /// <para>
    /// 三个槽位（当前目标 + 两个焦点）足以覆盖包内的目标模型（>`2` 时主目标 + AoE），
    /// 且按 <c>ObjectId</c> 去重：当前目标常常同时是焦点目标之一。
    /// </para>
    /// </summary>
    private void ProjectTargets(ref PlannerState state, in BardState facts)
    {
        // 属性/字段不能直接按 `in` 传给方法（CS8156），所以先落地成局部变量。
        // 这不复制整个 BardState —— `BardTarget` 本身很小，且投影本来就要读它们。
        var current = facts.CurrentTarget;
        var focusA = facts.FocusTargetA;
        var focusB = facts.FocusTargetB;

        _targets.BeginFrame();
        AddTarget(ref state, in current);
        AddTarget(ref state, in focusA);
        AddTarget(ref state, in focusB);
        _targets.EndFrame();
    }

    private void AddTarget(ref PlannerState state, in BardTarget target)
    {
        if (!target.IsValid)
            return;

        // 当前目标与焦点目标可以是同一个；同一个 ObjectId 只占一个槽位。
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].Identity.ObjectId == target.ObjectId)
                return;
        }

        if (state.EnemyCount >= PlanCapacity.Enemies)
        {
            DroppedTargets++;
            return;
        }

        // `AddTarget` 会按"观测到的满血"填默认值；下面随即用真实观测覆盖它。
        // 复用它是为了把身份发号、容量检查与 Stamp 三件事留在**一处**，
        // 而不是在包里再抄一份槽位构造。
        BardPlanningKernel.AddTarget(ref state, _targets.Observe(target.ObjectId));

        var slot = state.Enemies[state.EnemyCount - 1];
        slot.IsTargetable = target.IsTargetable;

        if (target.HpPercent is { } percent)
        {
            // 与自身 HP 同一口径：0..100 的相对量（观测层给的就是百分比）。
            // 不能把它当真实 HP 去算伤害——那属于 P3 的伤害模型。
            slot.Hp = (uint)Math.Clamp(percent, 0, 100);
            slot.MaxHp = 100;
            slot.HasKnownHp = true;
        }
        else
        {
            // 观测层读不到血量：**留未知**，不写 0 也不留 `AddTarget` 的"满血"默认值。
            // 后者更糟：它让"读不到"看起来像"满血"，而那份默认值会进 `ValueEquals` 与缓存键。
            slot.Hp = 0;
            slot.MaxHp = 0;
            slot.HasKnownHp = false;
        }

        if (target.DistanceYalms is { } distance)
            slot.DistanceMilliYalms = (int)Math.Round(distance * 1000f, MidpointRounding.AwayFromZero);

        // 碰撞箱半径观测层没有：保留 `AddTarget` 的未知值（-1）。
        // 射程判定对未知距离/未知碰撞箱是**放过**而不是建模（见 `IsLegal` 的注释），
        // 把未知填成 0 会让判定变成"更严"，而那个更严没有事实依据。
        state.Enemies[state.EnemyCount - 1] = slot;
    }

    private static void SetGauge(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);
}
