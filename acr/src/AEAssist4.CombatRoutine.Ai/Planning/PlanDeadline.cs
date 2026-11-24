using System.Diagnostics;

namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 可注入的时间源：搜索按截止时刻停下，直接读 <see cref="Stopwatch"/> 就没法断言节点数。
/// 生产用 <see cref="HostMicrosecondClock"/>（或粒度粗一档的 <see cref="HostMonotonicClock"/>），测试用 <see cref="FakeClock"/>。
/// </summary>
public interface IPlanClock
{
    /// <summary>单调递增的微秒读数。只用于求差，绝对值无意义。</summary>
    long ElapsedMicroseconds { get; }
}

/// <summary>
/// 把宿主注入的单调毫秒读数适配成微秒。本层不自己起表（`AEAS0008` 禁止 `Stopwatch.StartNew`），
/// 也不引用 Core 的 `IClock`；必须用单调读数，墙钟被 NTP 校正会把预算变成负数。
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
/// 把宿主的单调微秒读数适配成 <see cref="IPlanClock"/>。与毫秒版只差单位，但喂错会让预算瞬间用尽或永不到期，
/// 所以单位写进类型名——两个类收同一个 <c>Func&lt;long&gt;</c>，编译器分不出对错。
/// </summary>
public sealed class HostMicrosecondClock : IPlanClock
{
    private readonly Func<long> _elapsedMicroseconds;
    private readonly long _originMicroseconds;

    /// <summary>
    /// 用宿主的单调微秒读数构造。构造时取一次原点，之后所有读数都是相对它的差。
    /// </summary>
    /// <param name="elapsedMicroseconds">返回单调递增微秒数的委托（宿主 `ICombatRoutineClock`）。</param>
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
/// 测试用的时间源：时间只在被读取时前进，于是"搜索在截止时刻必须停下"可断言。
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
/// 按截止时刻搜索的预算：只回答"在给定截止时刻前还能不能再展开一个节点"，
/// 并让"搜完了"与"没时间了"可分——后者不能报成"这就是最好的"。
/// </summary>
public readonly struct PlanDeadline
{
    private readonly IPlanClock _clock;
    private readonly long _deadlineMicroseconds;
    private readonly long _startMicroseconds;

    // default(PlanDeadline)（_clock 为 null）表示零预算、立刻到期，搜索的零预算路径依赖这条语义。
    // Unbounded 档表示时间上永不到期，由调用方的节点预算兜底。
    private readonly bool _unbounded;

    private PlanDeadline(IPlanClock clock, long startMicroseconds, long deadlineMicroseconds, bool unbounded = false)
    {
        _clock = clock;
        _startMicroseconds = startMicroseconds;
        _deadlineMicroseconds = deadlineMicroseconds;
        _unbounded = unbounded;
    }

    /// <summary>
    /// 时间上永不到期的预算，给"确定性由节点预算提供"的装配用（训练器、脚本宿主、不传时钟的包装配）。
    /// <c>Clock</c> 不能同时扮演"亚帧时钟"与"要不要开规划器"的开关：没有时钟只说明不能按墙钟截止。
    /// 用它的调用方必须同时给 <c>nodeBudget</c>，否则搜索会跑到前沿耗尽为止。
    /// </summary>
    public static PlanDeadline Unbounded => new(null!, 0, long.MaxValue, unbounded: true);

    /// <summary>
    /// 从当前读数开始、给出 <paramref name="budgetMicroseconds"/> 的预算；<c>&lt;= 0</c> 表示一点预算都没有。
    /// </summary>
    /// <param name="clock">时间源。</param>
    /// <param name="budgetMicroseconds">预算微秒数。</param>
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

    /// <summary>是否有时间上界；<see cref="Unbounded"/> 档没有，不能算进"按时完成"的分母。</summary>
    public bool IsTimeBounded => !_unbounded;

    /// <summary>是否应该停（与 <see cref="HasBudget"/> 同一判断的另一面：展开前问能否，展开后问该不该停）。</summary>
    public bool IsExpired => !HasBudget;
}

/// <summary>
/// 搜索为什么停下。各档对"能不能用这个结果"含义不同，必须可分。
/// </summary>
public enum PlanSearchStopReason : byte
{
    /// <summary>没停：要么还在跑，要么搜索自然穷尽（<see cref="Exhausted"/>）。</summary>
    None = 0,

    /// <summary>搜索空间穷尽：所有可达节点都展开了，结果是完整的。</summary>
    Exhausted = 1,

    /// <summary>节点预算用尽：还有节点没展开，结果是"到目前为止最好的"。</summary>
    NodeBudget = 2,

    /// <summary>时间预算用尽：到截止时刻了。与 <see cref="NodeBudget"/> 分开是因为处置方向不同（形状太宽 vs 这一帧不够用）。</summary>
    Deadline = 3,

    /// <summary>深度上限：到了允许的最大步数。</summary>
    Depth = 4,

    /// <summary>容量溢出：内核给出的候选装不下缓冲区（<see cref="PlanSearchTruncation.Candidates"/>）。要抬的是 <see cref="PlanCapacity.CandidateActions"/>。</summary>
    Capacity = 5,

    /// <summary>信息缺口：某条转移的收益或末端估值读不出（<see cref="PlanSearchTruncation.Information"/>）。要靠补一条事实改善。</summary>
    InformationGap = 6
}

/// <summary>
/// 给 <see cref="PlanSearchStopReason"/> 用的可读说明与"能不能当成结论"的判据。
/// </summary>
public static class PlanSearchStopReasons
{
    /// <summary>这个结果能不能被当作完整结论；只有 <see cref="PlanSearchStopReason.Exhausted"/> 可以。</summary>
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
