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

        return state;
    }

    private static void SetGauge(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);
}
