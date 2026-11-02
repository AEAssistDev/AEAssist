using System.Diagnostics;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **可注入的时间源**：让"按截止时刻搜索"可以被确定性地测试。
///
/// <para>
/// 搜索需要知道"还剩多少微秒"，但如果它直接读 <see cref="Stopwatch"/>，
/// 那个类就没法测——同样的输入每次跑出的节点数都不同，任何断言都会变成"大概"。
/// 所以时间从外面注入：生产用 <see cref="HostMicrosecondClock"/>（或粒度粗一档的
/// <see cref="HostMonotonicClock"/>），测试用 <see cref="FakeClock"/>，
/// 三者对搜索而言是同一种东西。
/// </para>
/// <para>
/// <b>为什么不是"节点预算"。</b> 实测（真实诗人内核，同一次决策）：
/// </para>
/// <code>
/// 节点  p50 耗时   比值
///   20    1143us   1.0x
///   60    4359us   3.8x
///  200   22652us  19.8x
/// </code>
/// <para>
/// 节点数翻 3 倍耗时翻 3.8 倍，再翻 3.3 倍耗时翻 5.2 倍——**两者不是线性关系**。
/// 所以"给我 3 毫秒"**无法**换算成节点数；要按时间截止，搜索本身就得看时间。
/// 这也是 P5 第一项（可行 incumbent 与 deadline）必须新写而不是复用节点预算的原因。
/// </para>
/// </summary>
public interface IPlanClock
{
    /// <summary>单调递增的微秒读数。只用于求差，绝对值无意义。</summary>
    long ElapsedMicroseconds { get; }
}

/// <summary>
/// 把宿主的单调时钟**适配**成微秒读数。
///
/// <para>
/// **本层不自己起表。** 分析器 `AEAS0008` 禁止直接 `Stopwatch.StartNew`：
/// 帧内要用 `frame.Header.SampledAtMs`，帧外要用宿主的 `IClock`。
/// 而 `src/AEAssist.ACR.Shared` 不能引用 Core 的 `IClock`（那是跨层引用），
/// 所以正确做法是**由宿主注入一个单调毫秒读数**，这里只负责换算与包装：
/// 搜索看到的是 `IPlanClock`，宿主看到的仍是它自己的时钟。
/// </para>
/// <para>
/// 选单调毫秒而不是墙钟：后者会被系统对时影响，而"这一帧还剩多少微秒"必须单调——
/// 一次 NTP 校正就能把预算变成负数，让搜索莫名其妙地立刻放弃。
/// </para>
/// </summary>
public sealed class HostMonotonicClock : IPlanClock
{
    private readonly Func<long> _elapsedMs;
    private readonly long _originMs;

    /// <summary>
    /// 用宿主的单调毫秒读数构造。
    /// </summary>
    /// <param name="elapsedMs">返回单调递增毫秒数的委托（宿主 `IClock` 或帧采样时刻）。</param>
    public HostMonotonicClock(Func<long> elapsedMs)
    {
        _elapsedMs = elapsedMs ?? throw new ArgumentNullException(nameof(elapsedMs));
        _originMs = elapsedMs();
    }

    /// <inheritdoc />
    public long ElapsedMicroseconds => (_elapsedMs() - _originMs) * 1_000;
}

/// <summary>
/// 把宿主的**微秒**单调读数适配成 <see cref="IPlanClock"/>。
///
/// <para>
/// 与 <see cref="HostMonotonicClock"/> 只差单位，但那点差别在这里是致命的：
/// 后者把毫秒乘 1000，把微秒喂进去会得到**高出一千倍**的读数，于是预算一瞬间就用完了，
/// 每次搜索都在第一个节点前放弃。反过来把毫秒喂给本类，预算就永远用不完。
/// 两个类都收同一个 <c>Func&lt;long&gt;</c>，编译器分不出对错——所以**单位写进类型名**，
/// 让选错这件事必须在代码里看得见。
/// </para>
/// <para>
/// 存在这个类的前提是宿主能给出亚毫秒读数：一帧只有几毫秒，毫秒口径下"还剩多少"只有三个
/// 可区分的档，做不了预算。`ICombatRoutineClock` 给的就是微秒，本类是它在规划器侧的落点。
/// </para>
/// </summary>
public sealed class HostMicrosecondClock : IPlanClock
{
    private readonly Func<long> _elapsedMicroseconds;
    private readonly long _originMicroseconds;

    /// <summary>
    /// 用宿主的单调微秒读数构造。构造时取一次原点，之后所有读数都是相对它的差。
    /// </summary>
    /// <param name="elapsedMicroseconds">返回单调递增**微秒**数的委托（宿主 `ICombatRoutineClock`）。</param>
    public HostMicrosecondClock(Func<long> elapsedMicroseconds)
    {
        _elapsedMicroseconds = elapsedMicroseconds
            ?? throw new ArgumentNullException(nameof(elapsedMicroseconds));
        _originMicroseconds = elapsedMicroseconds();
    }

    /// <inheritdoc />
    public long ElapsedMicroseconds => _elapsedMicroseconds() - _originMicroseconds;
}

/// <summary>
/// 测试用的时间源：时间只在被要求时前进。
///
/// <para>
/// 它让"搜索在截止时刻必须停下"变成一个**可断言的**性质：
/// 固定每次查询推进 <see cref="MicrosecondsPerRead"/>，则停下时的节点数是确定值。
/// </para>
/// </summary>
public sealed class FakeClock : IPlanClock
{
    private long _elapsed;

    /// <summary>每次读 <see cref="ElapsedMicroseconds"/> 时推进多少微秒（默认 0 = 不推进）。</summary>
    public long MicrosecondsPerRead { get; init; }

    /// <inheritdoc />
    public long ElapsedMicroseconds
    {
        get
        {
            var value = _elapsed;
            _elapsed += MicrosecondsPerRead;
            return value;
        }
    }

    /// <summary>手动推进（用于"搜索中途超时"这类场景）。</summary>
    public void Advance(long microseconds) => _elapsed += microseconds;
}

/// <summary>
/// **按截止时刻搜索的预算**：既要"还能不能继续"，也要能说清"为什么停了"。
///
/// <para>
/// 它只回答一件事：**在给定截止时刻前，还能不能再展开一个节点**。
/// 停下的原因必须可分（<see cref="PlanSearchStopReason"/>）——"搜完了"与"没时间了"
/// 是两件不同的事，后者不能报成"这就是最好的"。
/// </para>
/// </summary>
public readonly struct PlanDeadline
{
    private readonly IPlanClock _clock;
    private readonly long _deadlineMicroseconds;
    private readonly long _startMicroseconds;

    // **"没有时间预算"与"时间预算为零"必须是两件事。**
    //
    // `default(PlanDeadline)`（`_clock` 为 null）今天表示"零预算、立刻到期"，
    // 这条语义被 `PlanDeadlineSearch` 的"零预算先问时间"用着，不能改。
    // 但离线/训练器装配里根本没有亚帧时钟，它们的确定性来自**节点预算**：
    // 没有时钟就跑不了搜索，只能不搜索——于是"唯一 owner"退化成"只有生产才有 owner"，
    // 而 §5 要求 Wait 与 NoDecision 在任何装配下都必须分开（owner 得先发话）。
    // 所以额外开一个显式的 `Unbounded` 档：时间上永不到期，由调用方的节点预算兜底。
    private readonly bool _unbounded;

    private PlanDeadline(IPlanClock clock, long startMicroseconds, long deadlineMicroseconds, bool unbounded = false)
    {
        _clock = clock;
        _startMicroseconds = startMicroseconds;
        _deadlineMicroseconds = deadlineMicroseconds;
        _unbounded = unbounded;
    }

    /// <summary>
    /// **时间上永不到期的预算**：给"确定性边界由节点预算提供"的装配用。
    ///
    /// <para>
    /// 它存在是因为 `Clock` 曾经同时扮演两个角色——"亚帧时钟"与"要不要开规划器"的开关。
    /// 后者是错的：没有时钟只能说明**不能按墙钟截止**，不能说明"不该决策"。
    /// 训练器、fidelity 的脚本宿主、`BardPolicy.Create()` 全都不传时钟，于是那些装配里
    /// 规划器整条链不存在、`TryReadFirstIntent` 恒 false，两条 lane 只能各自去问束搜索——
    /// 那正是"唯一 owner"不成立的地方。
    /// </para>
    /// <para>
    /// <b>用它的调用方必须同时给 <c>nodeBudget</c></b>，否则搜索会跑到前沿耗尽为止。
    /// 这不是约定而是用法：`PlanDeadlineSearch.Run` 的两个预算本来就是正交的。
    /// </para>
    /// </summary>
    public static PlanDeadline Unbounded => new(null!, 0, long.MaxValue, unbounded: true);

    /// <summary>
    /// 从"现在"开始、给出 <paramref name="budgetMicroseconds"/> 的预算。
    /// </summary>
    /// <param name="clock">时间源。</param>
    /// <param name="budgetMicroseconds">预算微秒数；<c>&lt;= 0</c> 表示一点预算都没有。</param>
    public static PlanDeadline After(IPlanClock clock, long budgetMicroseconds)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var start = clock.ElapsedMicroseconds;
        return new PlanDeadline(clock, start, start + Math.Max(0, budgetMicroseconds));
    }

    /// <summary>还剩多少微秒（可能为负，表示已经超了）。</summary>
    public long RemainingMicroseconds =>
        _unbounded ? long.MaxValue : _clock is null ? 0 : _deadlineMicroseconds - _clock.ElapsedMicroseconds;

    /// <summary>到目前用掉多少微秒。</summary>
    public long ElapsedMicroseconds =>
        _unbounded ? 0 : _clock is null ? 0 : _clock.ElapsedMicroseconds - _startMicroseconds;

    /// <summary>是否还有预算继续展开。</summary>
    public bool HasBudget => _unbounded || (_clock is not null && RemainingMicroseconds > 0);

    /// <summary>
    /// 这一份预算是否有时间上界。
    ///
    /// <para>
    /// 读数是给"超预算率"那类统计用的：<see cref="Unbounded"/> 那档没有时间上界，
    /// 把它算进"按时完成"的分母会让那个比值永远是 1。
    /// </para>
    /// </summary>
    public bool IsTimeBounded => !_unbounded;

    /// <summary>
    /// 是否**应该停**：没有预算了，或者已经超时。
    ///
    /// <para>
    /// 与 <see cref="HasBudget"/> 是同一个判断的两面，分开写是因为调用点的语义不同：
    /// 展开前问"还能不能"，展开后问"该不该停"。
    /// </para>
    /// </summary>
    public bool IsExpired => !HasBudget;
}

/// <summary>
/// **搜索为什么停下**。三档必须可分，因为它们对"能不能用这个结果"含义完全不同。
/// </summary>
public enum PlanSearchStopReason : byte
{
    /// <summary>没停：要么还在跑，要么搜索自然穷尽（<see cref="Exhausted"/>）。</summary>
    None = 0,

    /// <summary>**搜索空间穷尽**：所有可达节点都展开了，结果是完整的。</summary>
    Exhausted = 1,

    /// <summary>**节点预算用尽**：还有节点没展开，结果是"到目前为止最好的"。</summary>
    NodeBudget = 2,

    /// <summary>
    /// **时间预算用尽**：到截止时刻了。与 <see cref="NodeBudget"/> 分开是刻意的——
    /// 前者说明"这个形状太宽"，后者说明"这一帧不够用"，处置方向不同。
    /// </summary>
    Deadline = 3,

    /// <summary>**深度上限**：到了允许的最大步数。</summary>
    Depth = 4,

    /// <summary>
    /// **容量溢出**：内核给出的候选装不下缓冲区（<see cref="PlanSearchTruncation.Candidates"/>）。
    ///
    /// <para>
    /// 与 <see cref="Depth"/> 分开是刻意的：深度是"轨迹还没走完"，容量是"这一格装不下"，
    /// 前者要抬 <c>maxDepth</c>，后者要抬 <see cref="PlanCapacity.CandidateActions"/>。
    /// 挤成 <see cref="Exhausted"/> 会让一次缩水的搜索自称穷举——而那正是本轮要修的缺陷。
    /// </para>
    /// </summary>
    Capacity = 5,

    /// <summary>
    /// **信息缺口**：某条转移的收益或末端估值读不出（<see cref="PlanSearchTruncation.Information"/>）。
    ///
    /// <para>
    /// 它与容量、深度都不同：那两档靠"加预算"能改善，这一档要靠**补一条事实**
    /// （DoT 快照未锁定、战斗终点未知）。分开记才知道该去补什么。
    /// </para>
    /// </summary>
    InformationGap = 6
}

/// <summary>
/// 给 <see cref="PlanSearchStopReason"/> 用的可读说明与"能不能当成结论"的判据。
/// </summary>
public static class PlanSearchStopReasons
{
    /// <summary>
    /// **这个结果能不能被当作完整结论。** 只有 <see cref="PlanSearchStopReason.Exhausted"/> 可以。
    ///
    /// <para>
    /// 其余三档都是"有界搜索的结果"，把它报成"最优"就是本项目反复出现的那个错误形状。
    /// </para>
    /// </summary>
    public static bool IsComplete(this PlanSearchStopReason reason) =>
        reason == PlanSearchStopReason.Exhausted;

    /// <summary>一行可读描述（不含中文，进读数）。</summary>
    public static string Describe(this PlanSearchStopReason reason) => reason switch
    {
        PlanSearchStopReason.None => "none",
        PlanSearchStopReason.Exhausted => "exhausted",
        PlanSearchStopReason.NodeBudget => "node-budget",
        PlanSearchStopReason.Deadline => "deadline",
        PlanSearchStopReason.Depth => "depth",
        PlanSearchStopReason.Capacity => "capacity",
        PlanSearchStopReason.InformationGap => "information-gap",
        _ => "unknown"
    };
}
