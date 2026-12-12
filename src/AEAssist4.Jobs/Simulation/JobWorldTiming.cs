namespace AEAssist4.Jobs;

/// <summary>职业在模拟世界中的时间与复唱口径，默认采用职业中立常量，职业定义按需覆写。</summary>
public sealed class JobWorldTiming
{
    /// <summary>GCD 单次复唱毫秒。</summary>
    public float GcdRecastMs { get; init; } = SimulatedActionTiming.GcdRecastMs;

    /// <summary>GCD 复唱组下标。</summary>
    public ushort GcdRecastGroup { get; init; } = SimulatedActionTiming.GcdRecastGroup;

    /// <summary>DoT 跳动间隔毫秒。</summary>
    public long DotTickMs { get; init; } = SimulatedActionTiming.DefaultDotTickMs;

    /// <summary>动作的默认动画锁毫秒。</summary>
    public float DefaultAnimationLockMs { get; init; } = SimulatedActionTiming.DefaultAnimationLockMs;

    /// <summary>施加于自身的加速状态 ID（0 表示无加速状态）。</summary>
    public uint HasteStatusId { get; init; }

    /// <summary>加速状态生效时的咏唱与 GCD 复唱倍率（1 表示无缩放）。</summary>
    public float HasteMultiplier { get; init; } = 1f;
}
