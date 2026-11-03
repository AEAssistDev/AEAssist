namespace AEAssist4.CombatRoutine;

// GCD 周期跟踪：统计本次战斗内的 GCD 周期号（每转完一圈 +1）。
// 判断依据是"GCD 结束时刻"（now + 剩余时长）：正常每转一圈，结束时刻会整体前移约一个 GCD 时长，
// 据此进入新周期；排队裁剪和采样抖动造成的小幅前移/回退不算新周期。
// 公开类型：Trainer 工具与测试直接引用此类进行离线帧推进与回放。
public sealed class GcdCycleTracker
{
    // 新周期阈值：结束时刻前移超过 250ms 才算新的一圈 GCD；排队裁剪的延迟远小于它。
    private const float WrapThresholdMs = 250;
    private long _lastProjectedEndMs;
    private bool _initialized;

    public long Cycle { get; private set; }

    // 按本帧采样推进并返回当前周期号；GCD 没在转（时长/剩余 ≤ 0）时周期不变。
    public long Advance(long nowMs, float gcdRemainingMs, float gcdDurationMs)
    {
        if (gcdDurationMs <= 0 || gcdRemainingMs <= 0)
        {
            // GCD 没在转：把结束时刻记为当前时刻，下次 GCD 开始时会自然进入新周期。
            _initialized = true;
            _lastProjectedEndMs = nowMs;
            return Cycle;
        }

        var projectedEndMs = nowMs + (long)gcdRemainingMs;
        if (!_initialized)
        {
            _initialized = true;
            _lastProjectedEndMs = projectedEndMs;
            return Cycle;
        }

        if (projectedEndMs > _lastProjectedEndMs + WrapThresholdMs)
        {
            Cycle++;
            _lastProjectedEndMs = projectedEndMs;
            return Cycle;
        }

        // 同一周期内的自然流逝（结束时刻小幅前移）：只把跟踪点往前挪，避免误差累积。
        if (projectedEndMs > _lastProjectedEndMs)
            _lastProjectedEndMs = projectedEndMs;
        return Cycle;
    }
}
