namespace AEAssist4.Trust;

/// <summary>
/// Trust v2 150ms 紧致延迟预算模型（纯值类型，零堆分配）。
/// 将 <see cref="MaxNetworkRttMs"/> 严格限定为网络往返项硬封顶，物理协议项（10Hz 坐标上报、帧周期、急停冲刷与服务端抖动）独立建模；
/// 空间硬裕度固定为 <see cref="HardSpatialMarginYalms"/>（0.20y），严禁再按 <c>v * 0.15s</c> 二次扩张。
/// </summary>
public readonly struct LatencyBudgetModel
{
    /// <summary>网络往返延迟硬封顶（毫秒）；实测超过该值时严格封顶不放大。</summary>
    public const float MaxNetworkRttMs = 150f;

    /// <summary>无 RTT 采样时的默认网络往返估算值（毫秒）。</summary>
    public const float DefaultNetworkRttMs = 150f;

    /// <summary>固定空间硬安全裕度（yalms，仅兜底追踪误差，不随移速二次扩张）。</summary>
    public const float HardSpatialMarginYalms = 0.20f;

    /// <summary>单帧步进耗时估算（毫秒，约 60Hz）。</summary>
    public const float FramePeriodMs = 17f;

    /// <summary>终点急停触发位置包冲刷的附加耗时（毫秒）。</summary>
    public const float StopFlushMs = 33f;

    /// <summary>客户端移动中坐标上报周期（毫秒，10Hz）。</summary>
    public const float PositionReportTickMs = 100f;

    /// <summary>外推脉冲波穿尾时的服务端 tick 抖动余量（毫秒）。</summary>
    public const float PredictedTrailingServerJitterMs = 80f;

    /// <summary>外推脉冲波穿尾时的网络抖动余量（毫秒）。</summary>
    public const float PredictedTrailingNetJitterMs = 40f;

    /// <summary>静止 / 热病 / 冻结提前截断时间上限（毫秒）。</summary>
    public const float MaxStillnessPreCutMs = 400f;

    /// <summary>静止 / 热病未观测到状态移除时的兜底解禁延后时长（秒）。</summary>
    public const float StillnessReleaseFallbackSec = 0.15f;

    /// <summary>转向指令生效与朝向同步裕度（毫秒）。</summary>
    public const float TurnCommitMs = 50f;

    /// <summary>回返定身（Return）前额外预留的定身包抖动裕度（毫秒）。</summary>
    public const float ReturnStunJitterMs = 50f;

    private const float ReleaseEpsilonSec = 1e-5f;

    /// <summary>使用指定的 P95 网络往返采样构造延迟预算模型。</summary>
    public LatencyBudgetModel(float measuredRttP95Ms, bool hasRttSample = true)
    {
        if (!hasRttSample || !float.IsFinite(measuredRttP95Ms) || measuredRttP95Ms < 0f)
        {
            HasRttSample = false;
            MeasuredRttP95Ms = DefaultNetworkRttMs;
        }
        else
        {
            HasRttSample = true;
            MeasuredRttP95Ms = measuredRttP95Ms;
        }
    }

    /// <summary>默认预算模型（无采样，有效网络 RTT 按 150ms 硬封顶）。</summary>
    public static LatencyBudgetModel Default => new(DefaultNetworkRttMs, hasRttSample: false);

    /// <summary>是否拥有有效的实测网络 RTT 采样。</summary>
    public bool HasRttSample { get; }

    /// <summary>原始实测 P95 网络 RTT（毫秒；无采样时为 <see cref="DefaultNetworkRttMs"/>）。</summary>
    public float MeasuredRttP95Ms { get; }

    /// <summary>经 150ms 硬封顶后的有效网络 RTT（毫秒）：<c>min(RTT_p95, 150ms)</c>。</summary>
    public float EffectiveRttMs =>
        HasRttSample && float.IsFinite(MeasuredRttP95Ms) && MeasuredRttP95Ms >= 0f
            ? Math.Clamp(MeasuredRttP95Ms, 0f, MaxNetworkRttMs)
            : MaxNetworkRttMs;

    /// <summary>有效网络 RTT（秒）。</summary>
    public float EffectiveRttSec => EffectiveRttMs * 0.001f;

    /// <summary>固定空间硬安全裕度（yalms，恒为 0.20y）。</summary>
    public float SpatialMarginYalms => HardSpatialMarginYalms;

    /// <summary>根据实测 P95 RTT（毫秒）创建延迟预算模型；非法或负值自动回落默认 150ms。</summary>
    public static LatencyBudgetModel FromMeasuredRttP95(float rttP95Ms) =>
        float.IsFinite(rttP95Ms) && rttP95Ms >= 0f
            ? new LatencyBudgetModel(rttP95Ms, hasRttSample: true)
            : Default;

    /// <summary>
    /// 计算离开危险区的时间提前量（秒）：
    /// 终点急停触发 stop-flush 为 <c>RTT_eff + 17 + 33 &lt;= 200ms</c>；
    /// 连续跑动切边受 10Hz 上报节拍约束为 <c>RTT_eff + 100 + 17 &lt;= 267ms</c>。
    /// </summary>
    public float ComputeExitMarginSec(bool willStopAtGoal)
    {
        var totalMs = willStopAtGoal
            ? EffectiveRttMs + FramePeriodMs + StopFlushMs
            : EffectiveRttMs + PositionReportTickMs + FramePeriodMs;
        return totalMs * 0.001f;
    }

    /// <summary>
    /// 计算穿尾踏入已结算区的反向延迟余量（秒）：
    /// 实测收到该波 <c>ActionEffect</c> 立即解封（<c>0ms</c>）；
    /// 无实测确认的外推脉冲波按 <c>80 + 40 = 120ms</c> 预留服务端与网络抖动。
    /// </summary>
    public float ComputeTrailingReentryMarginSec(bool confirmedByActionEffect) =>
        confirmedByActionEffect
            ? 0f
            : (PredictedTrailingServerJitterMs + PredictedTrailingNetJitterMs) * 0.001f;

    /// <summary>
    /// 计算静止 / 热病 / 冻结的提前截断时长（秒）：
    /// <c>min(400ms, RTT_eff + 200 + 17)</c>，确保快照前连续两拍坐标零差与零输入。
    /// </summary>
    public float ComputeStillnessPreCutSec()
    {
        var totalMs = MathF.Min(MaxStillnessPreCutMs, EffectiveRttMs + (2f * PositionReportTickMs) + FramePeriodMs);
        return totalMs * 0.001f;
    }

    /// <summary>
    /// 判定静止 / 热病 / 冻结护栏是否满足解禁红线：
    /// 必须实测观测到状态移除/结算，或当前时间达到 <c>scheduledEndSec + 0.15s</c> 兜底阈值。
    /// </summary>
    public bool ShouldReleaseStillness(bool statusRemovedOrResolved, float nowSec, float scheduledEndSec) =>
        statusRemovedOrResolved || (nowSec + ReleaseEpsilonSec >= scheduledEndSec + StillnessReleaseFallbackSec);

    /// <summary>
    /// 计算凝视背对与回返定身前的朝向提前锁定时长（秒）：
    /// 常规凝视 <c>RTT_eff + 100 + 50 &lt;= 300ms</c>；<c>Return</c> 定身前额外加 <c>50ms</c>（<c>&lt;= 350ms</c>）。
    /// </summary>
    public float ComputeFacingPreLockSec(bool isReturnStun)
    {
        var totalMs = EffectiveRttMs + PositionReportTickMs + TurnCommitMs + (isReturnStun ? ReturnStunJitterMs : 0f);
        return totalMs * 0.001f;
    }

    /// <summary>
    /// 计算未知突发机制首帧的冷启动附加反应时长（秒）；仅首帧一次性计入，不常驻叠加到稳态预算。
    /// </summary>
    public float ComputeColdStartReactionSec(float solveMs) =>
        float.IsFinite(solveMs) && solveMs > 0f
            ? solveMs * 0.001f
            : 0f;
}
