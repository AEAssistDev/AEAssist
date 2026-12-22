namespace AEAssist4.Trust;

/// <summary>
/// 协作式代际取消源（零锁、基于 <see cref="Volatile"/> 与 <see cref="Interlocked"/>，实例级预分配 0 B 稳态开销）。
/// </summary>
public sealed class SolveCancellationSource
{
    private long _latestGen;
    private int _disposed;

    /// <summary>当前最新的取消代际号。</summary>
    public long CurrentGeneration => Volatile.Read(ref _latestGen);

    /// <summary>是否已请求释放停止。</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>递增取消代际号，立即使所有旧代际令牌进入取消态。</summary>
    public long AdvanceGeneration() => Interlocked.Increment(ref _latestGen);

    /// <summary>标记取消源已释放，立即中止全部在途求解。</summary>
    public void MarkDisposed()
    {
        Interlocked.Exchange(ref _disposed, 1);
        Interlocked.Increment(ref _latestGen);
    }

    /// <summary>为指定目标代际构造零分配只读取消令牌。</summary>
    public SolveCancellationToken CreateToken(long targetGeneration) => new(this, targetGeneration);

    internal bool IsCancelledFor(long targetGeneration) =>
        Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _latestGen) != targetGeneration;
}

/// <summary>
/// 求解内核协作式取消令牌（纯值类型，热路径通过 <c>Volatile.Read(ref _latestGen) != myGen</c> 零开销检查抢占）。
/// </summary>
public readonly struct SolveCancellationToken
{
    private readonly SolveCancellationSource? _source;
    private readonly long _targetGeneration;

    /// <summary>永不取消的空令牌（便于纯单元测试直接调用内核）。</summary>
    public static SolveCancellationToken None => default;

    internal SolveCancellationToken(SolveCancellationSource source, long targetGeneration)
    {
        _source = source;
        _targetGeneration = targetGeneration;
    }

    /// <summary>本令牌绑定的目标代际号。</summary>
    public long TargetGeneration => _targetGeneration;

    /// <summary>当前求解任务是否已被更高优事件、纪元切换或宿主释放抢占取消。</summary>
    public bool IsCancellationRequested => _source is not null && _source.IsCancelledFor(_targetGeneration);
}

/// <summary>
/// 纯函数式后台战术求解内核接口。
/// 严禁在实现中访问任何 Dalamud、MemApi、ImGui 或配置服务；所有输入来自 <paramref name="input"/>，输出原地写入 <paramref name="output"/>。
/// </summary>
public interface ITacticalSolveKernel
{
    /// <summary>
    /// 基于只读输入快照原地求解时间参数化轨迹并写入 <paramref name="output"/>。
    /// 长循环须周期性轮询 <paramref name="cancel"/>.<see cref="SolveCancellationToken.IsCancellationRequested"/> 以响应 P0 抢占。
    /// </summary>
    void Solve(TacticalInputSlot input, CommittedTrajectoryPlan output, ref SolveCancellationToken cancel);
}

/// <summary>
/// 异步战术求解宿主配置参数（值类型）。
/// </summary>
public readonly struct AsyncTacticalHostOptions
{
    /// <summary>默认配置（初始估算 12ms，EWMA+P95 钳位 [8ms, 25ms]）。</summary>
    public static AsyncTacticalHostOptions Default => new()
    {
        InitialEstimateMs = 12f,
        MinEstimateMs = 8f,
        MaxEstimateMs = 25f,
        EwmaAlpha = 0.25f,
        WorkerWakePollMs = 50
    };

    /// <summary>尚未产生样本时的初始求解耗时估算（毫秒）。</summary>
    public float InitialEstimateMs { get; init; }

    /// <summary>前向预测估算下界（毫秒）。</summary>
    public float MinEstimateMs { get; init; }

    /// <summary>前向预测估算上界（毫秒）。</summary>
    public float MaxEstimateMs { get; init; }

    /// <summary>EWMA 平滑系数（0 &lt; alpha ≤ 1）。</summary>
    public float EwmaAlpha { get; init; }

    /// <summary>后台线程等待信号的安全轮询唤醒周期（毫秒）。</summary>
    public int WorkerWakePollMs { get; init; }
}

/// <summary>
/// 战术计算执行器统一接口：生产环境由专用后台线程 <see cref="AsyncTacticalComputeHost"/> 实现，
/// 离线确定性仿真测试可注入虚拟延迟执行器以消除真实线程调度抖动。
/// </summary>
public interface ITacticalComputeExecutor : IDisposable
{
    /// <summary>当前有效战斗/阶段纪元号。</summary>
    ulong CurrentEpoch { get; }

    /// <summary>最近一次提交的代际序号。</summary>
    long LatestGeneration { get; }

    /// <summary>当前前向预测求解耗时估算（毫秒，EWMA+P95）。</summary>
    float EstimatedSolveLatencyMs { get; }

    /// <summary>当前前向预测求解耗时估算（秒）。</summary>
    float EstimatedSolveLatencySec { get; }

    /// <summary>累计已完成并发布的求解次数。</summary>
    long CompletedSolveCount { get; }

    /// <summary>累计因 P0 抢占或纪元失效而中止丢弃的求解次数。</summary>
    long PreemptedSolveCount { get; }

    /// <summary>累计后台内核异常被兜底捕获的次数。</summary>
    long FailedSolveCount { get; }

    /// <summary>最近一次成功求解耗时（微秒）。</summary>
    long LastSolveDurationMicroseconds { get; }

    /// <summary>获取输入三缓冲私有写槽并清空旧字段，供主线程原地填充快照（0 B 分配）。</summary>
    TacticalInputSlot BeginSubmit();

    /// <summary>
    /// 完成快照打标（纪元、代际、前向预测起算时刻）并原子提交至求解通道。
    /// 若 <paramref name="priority"/> 为 <see cref="ComputeTriggerPriority.P0Critical"/> 则立即抢占取消在途旧求解。
    /// </summary>
    long CommitSubmit(ComputeTriggerPriority priority, long sampledAtMs, float nowSec);

    /// <summary>
    /// 尝试原子消费后台最新发布的有效轨迹方案；若无新方案或方案纪元已过期则返回 <c>false</c>。
    /// </summary>
    bool TryConsumeLatestPlan(out CommittedTrajectoryPlan plan);

    /// <summary>
    /// 获取最近一次已消费且仍属于当前纪元的轨迹方案（不执行通道交换）。
    /// </summary>
    bool TryGetActivePlan(out CommittedTrajectoryPlan plan);

    /// <summary>
    /// 递增纪元号与取消代际，立即抢占废弃所有在途及尚未消费的旧求解结果。
    /// </summary>
    void InvalidateEpoch();
}
