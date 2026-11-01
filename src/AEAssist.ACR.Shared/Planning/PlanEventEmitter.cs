namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 结算过程中的**事件发射器**：持有世代号与序号计数器，把
/// <see cref="PlanStateEvent"/> 编好身份后交给可选的 sink
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.2）。
///
/// <para>
/// <b>为什么是 <c>struct</c> 且按 <c>ref</c> 传。</b>推进与动作的结算路径上会穿五层私有方法
/// （<c>AdvanceTo</c> → <c>ApplySlice</c> → <c>JudgeProcBoundaries</c> → …）。
/// 用类就意味着一路分配，而 §6.5 要求稳态零分配；用 <c>ref</c> 传结构体则编译成同一个栈槽。
/// </para>
/// <para>
/// <b>没有 sink 时不是"什么都不做"，是"什么都不记"。</b>
/// <see cref="IsEnabled"/> 为假时 <see cref="Emit"/> 立刻返回——但**序号不前进**，
/// 于是"不收集事件"不会改变任何状态，也不会让两次结算的时间轴出现差别。
/// </para>
/// <para>
/// <b>序号从 1 起、只在一次结算内单调。</b>它回答"这是本次结算的第几条"，
/// 与绝对时刻无关：两跳 DoT 落在同一毫秒仍是第 3、第 4 条。跨结算的身份靠世代号区分。
/// </para>
/// </summary>
public struct PlanEventEmitter
{
    private readonly IPlanEventSink? _sink;
    private readonly int _epoch;
    private readonly PlanRandomPolicy _policy;
    private readonly PlanRandomOutcome _outcome;
    private readonly IPlanRandomSource? _source;
    private int _sequence;
    private PlanRandomRequest _request;
    private PlanRandomKey _pendingKey;
    private bool _stopped;

    /// <summary>建一个发射器。</summary>
    /// <param name="sink">接收端；<c>null</c> 表示不收集事件。</param>
    /// <param name="epoch">这次结算的世代号（调用方保证单调）。</param>
    public PlanEventEmitter(IPlanEventSink? sink, int epoch)
        : this(sink, epoch, PlanRandomPolicy.Quadrature, PlanRandomOutcome.None)
    {
    }

    /// <summary>建一个发射器，并指定随机裁决的策略与世界给出的 outcome。</summary>
    /// <param name="sink">接收端；<c>null</c> 表示不收集事件。</param>
    /// <param name="epoch">这次结算的世代号（调用方保证单调）。</param>
    /// <param name="policy">遇到未裁决判定时怎么办（见 <see cref="PlanRandomPolicy"/>）。</param>
    /// <param name="outcome">世界已裁决的结果；<see cref="PlanRandomOutcome.None"/> 表示没给。</param>
    public PlanEventEmitter(IPlanEventSink? sink, int epoch, PlanRandomPolicy policy, in PlanRandomOutcome outcome)
    {
        _sink = sink;
        _epoch = epoch;
        _policy = policy;
        _outcome = outcome;
        _source = null;
        _sequence = 0;
        _request = PlanRandomRequest.None;
        _pendingKey = PlanRandomKey.None;
        _stopped = false;
        Overflowed = false;
    }

    /// <summary>
    /// 建一个**按场景枚举**的发射器：每个待裁决判定交给 <paramref name="source"/> 裁决。
    ///
    /// <para>
    /// 这是替掉 `floor(n·p)` 单轨迹的那条路（见 <see cref="PlanRandomPolicy.Scenario"/>）：
    /// 同一条世界线上所有候选用同一个来源，于是"配对随机场景"成立；
    /// 换一个 seed 就是另一条世界线。**来源为 <c>null</c> 时退回求积**——
    /// 那仍然是"没有场景声明"的诚实口径，而不是"随机坏了"。
    /// </para>
    /// </summary>
    /// <param name="sink">接收端；<c>null</c> 表示不收集事件。</param>
    /// <param name="epoch">这次结算的世代号（调用方保证单调）。</param>
    /// <param name="source">场景来源；<c>null</c> 时退回 <see cref="PlanRandomPolicy.Quadrature"/>。</param>
    public PlanEventEmitter(IPlanEventSink? sink, int epoch, IPlanRandomSource? source)
    {
        _sink = sink;
        _epoch = epoch;
        _policy = source is null ? PlanRandomPolicy.Quadrature : PlanRandomPolicy.Scenario;
        _outcome = PlanRandomOutcome.None;
        _source = source;
        _sequence = 0;
        _request = PlanRandomRequest.None;
        _pendingKey = PlanRandomKey.None;
        _stopped = false;
        Overflowed = false;
    }

    /// <summary>是否在收集事件。</summary>
    public readonly bool IsEnabled => _sink is not null;

    /// <summary>世代号。</summary>
    public readonly int Epoch => _epoch;

    /// <summary>已经发出的条数。</summary>
    public readonly int Emitted => _sequence;

    /// <summary>
    /// 这次结算收到的**第一个**待裁决随机判定；没有就是 <see cref="PlanRandomRequest.None"/>。
    ///
    /// <para>
    /// 只留第一个，因为"一次转移最多产生一个待裁决判定"是本契约的形状：
    /// 结算推进到**下一个待裁决时刻**就停，等世界把 outcome 给它。
    /// 一条转移里冒出两个待裁决判定，说明切片粒度错了，而不是需要一张待裁决队列。
    /// </para>
    /// </summary>
    public readonly PlanRandomRequest RandomRequest => _request;

    /// <summary>
    /// 结算是否**在中途停下**等外部裁决。停下时状态已推进到那个判定的时刻，
    /// 判定本身的后果一个都还没施加。
    /// </summary>
    public readonly bool Stopped => _stopped;

    /// <summary>是否发生过溢出（sink 拒收）。</summary>
    public bool Overflowed { get; private set; }

    /// <summary>登记这次结算需要外部裁决的随机判定（只保留第一个）。</summary>
    public void RequestRandom(in PlanRandomRequest request)
    {
        if (_request.IsDeclared || !request.IsDeclared)
        {
            return;
        }

        _request = request;
    }

    /// <summary>
    /// 发一条事件。没有 sink 时立刻返回；sink 拒收时置 <see cref="Overflowed"/>。
    /// </summary>
    public void Emit(
        in PlanEventKey key,
        PlanEventEffect effect,
        PlanTargetId target,
        int causeId,
        long attemptId,
        float amount,
        long amountMs,
        PlanFactStamp stamp)
    {
        if (_sink is null)
        {
            return;
        }

        _sequence++;
        var stateEvent = new PlanStateEvent(
            _epoch,
            _sequence,
            key,
            effect,
            target,
            causeId,
            attemptId,
            amount,
            amountMs,
            stamp);

        if (!_sink.Add(stateEvent))
        {
            Overflowed = true;
        }
    }

    /// <summary>
    /// 请这个发射器裁决一次随机判定，返回它的结果。
    ///
    /// <para>
    /// <b>两档行为不同，这是设计而不是可配置项。</b><see cref="PlanRandomPolicy.Explicit"/>：
    /// 世界给的 outcome 正好答的是这个键就返回它；否则登记
    /// <see cref="RandomRequest"/>、置 <see cref="Stopped"/>、返回
    /// <see cref="PlanRandomOutcome.None"/>——调用方看到 <see cref="Stopped"/> 就必须**停在
    /// 这一刻**，把这个判定之前的状态交出去等世界裁决。<see cref="PlanRandomPolicy.Quadrature"/>：
    /// 按概率给一个确定性的结果（不是采样），于是搜索能在机会节点上看到期望值。
    /// </para>
    /// <para>
    /// 无 sink 也要裁决：裁决与"收不收集事件"是两件事，让 sink 为 null 改变推演结果是
    /// 最难查的一类 bug。
    /// </para>
    /// </summary>
    public readonly PlanRandomOutcome Judge(in PlanRandomRequest request)
    {
        _ = TryJudge(request, out var outcome);
        return outcome;
    }

    /// <summary>
    /// 裁决一次随机判定。返回 <c>false</c> 表示**这个世界线还没被裁决**：
    /// 此时 <see cref="Stopped"/> 为真，调用方必须放弃这次转移并把这个判定交回世界，
    /// 不能拿一个自己编的结果继续推演。
    /// </summary>
    public readonly bool TryJudge(in PlanRandomRequest request, out PlanRandomOutcome outcome)
    {
        outcome = PlanRandomOutcome.None;
        if (!request.IsDeclared)
        {
            return true;
        }

        if (_policy == PlanRandomPolicy.Quadrature)
        {
            outcome = new PlanRandomOutcome(request.Key, PlanRandomSampler.Quadrature(request));
            return true;
        }

        if (_policy == PlanRandomPolicy.Scenario)
        {
            // **来源答不了就退回求积**，而不是"停下等世界"：这一档的语义是
            // "我在按场景枚举"，一个答不了某个键的来源不是世界没裁决，
            // 而是这个场景没覆盖到它。退回求积让搜索继续，且与不声明场景时逐位一致。
            //
            // **答案必须对上被问的那个键**：这一句不是防御性编程，是"世界未来不可见"的
            // 唯一执行点。来源拿到的是 request，答回来的却是自己的 key——若它答的是
            // 一个未来时刻的判定（例如实现里按"最近一次请求"而不是"这次请求"裁决），
            // 照单全收就等于让当前决策读到未来的运气，而读数上只会显示"分数略高"。
            // Explicit 档一直有这个校验（见下面 `_outcome.Answers`），Scenario 档不能少。
            if (_source is not null
                && _source.TryJudge(request, out var scenario)
                && scenario.Answers(request.Key))
            {
                outcome = scenario;
                return true;
            }

            outcome = new PlanRandomOutcome(request.Key, PlanRandomSampler.Quadrature(request));
            return true;
        }

        if (!_outcome.Answers(request.Key))
        {
            return false;
        }

        outcome = _outcome;
        return true;
    }

    /// <summary>
    /// 记下"这里需要一个外部裁决，于是我停下了"。只在 <see cref="PlanRandomPolicy.Explicit"/>
    /// 且没拿到 outcome 时由调用方使用。
    /// </summary>
    public void StopForRandom(in PlanRandomRequest request)
    {
        if (!request.IsDeclared)
        {
            return;
        }

        RequestRandom(request);
        _stopped = true;
        _pendingKey = request.Key;
    }

    /// <summary>停下时等的是哪个键；没停下就是 <see cref="PlanRandomKey.None"/>。</summary>
    public readonly PlanRandomKey PendingKey => _pendingKey;
}
