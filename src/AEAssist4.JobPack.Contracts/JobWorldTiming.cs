namespace AEAssist4.JobPack;

// 一个职业的时间口径。默认值取职业中立常量，职业包只覆盖自己真正不同项
//（例如诗人的 GCD 复唱与 DoT 间隔都还是默认值，就不必声明）。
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

    /// <summary>施加于自身的加速状态，以及生效时的咏唱和 GCD 复唱倍率。</summary>
    public uint HasteStatusId { get; init; }
    public float HasteMultiplier { get; init; } = 1f;
}
