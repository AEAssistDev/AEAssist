namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 状态版本四元组：缓存键的四个分量（状态 / 约束 / 环境 / 模型）。四个必须分开记——缓存键要含全部四个，
/// 任何一个变了都不能复用旧方案；合并成一个数字会让"约束变了但状态没变"和"状态变了"看起来一样，
/// 于是缓存拿着一张对得上的键去复用一个不该复用的方案。
///
/// <para>
/// 约束分量必须由约束集派生，不能靠调用方记得递增：<see cref="WithConstraints(PlanConstraintSet)"/> 从
/// <see cref="PlanConstraintSet.ConstraintVersion"/> 直接导出（后者把 <c>Epoch</c> 与 <c>Version</c> 都编进去了）。
/// "忘了递增"是静默失效，而契约要求这个联结是代码而不是约定。
/// </para>
/// </summary>
public readonly record struct PlanStateVersions(
    // 状态版本：状态内容每变一次递增。
    long StateVersion,
    // 约束版本：约束内容每变一次递增。
    long ConstraintVersion,
    // 环境版本：时间轴/敌人事实每变一次递增。
    long EnvironmentVersion,
    // 模型版本：机制/价值模型的编码版本（由 model hash 派生，未接模型时为 0）。
    long ModelVersion)
{
    /// <summary>全零版本：还没接过任何事实。</summary>
    public static PlanStateVersions Initial { get; } = new(0, 0, 0, 0);

    /// <summary>状态变了：只递增状态分量。</summary>
    public PlanStateVersions WithNextState() => this with { StateVersion = StateVersion + 1 };

    /// <summary>约束变了：只递增约束分量。</summary>
    public PlanStateVersions WithNextConstraints() => this with { ConstraintVersion = ConstraintVersion + 1 };

    /// <summary>
    /// 从约束集派生约束分量：加、整批替换、紧急覆盖三条路径都会改变
    /// <see cref="PlanConstraintSet.ConstraintVersion"/>，于是它们自动让缓存失效，不需要每个调用点各自记得动一下状态版本。
    /// </summary>
    public PlanStateVersions WithConstraints(PlanConstraintSet constraints)
    {
        ArgumentNullException.ThrowIfNull(constraints);
        return this with { ConstraintVersion = constraints.ConstraintVersion };
    }

    /// <summary>
    /// 从机制模型的哈希派生模型分量。没有机制模型时这个分量为 0，是一个真实的缺口：模型变了而另外三个分量都没变时，
    /// 缓存会拿着一张对得上的键复用一个按旧模型算出来的方案。
    ///
    /// <para>
    /// 收的是哈希本身而不是计数器，调用方没有机会忘记。折成 <c>long</c> 时不能直接强转（超过 <c>long.MaxValue</c> 会变负），
    /// 也不能折成 0（0 的语义是"还没接过模型"）——先取 63 位再加 1。63 位全 1 加 1 会溢出成 <c>long.MinValue</c>，
    /// 而"版本是负的"会让按版本排序与按版本比较的调用方各自出错，所以那一格折回 1：宁可撞上"哈希 0"，也不要发布负数版本。
    /// </para>
    /// </summary>
    public PlanStateVersions WithModelHash(ulong modelHash)
    {
        var folded = (long)(modelHash & 0x7FFF_FFFF_FFFF_FFFFUL);
        var version = folded >= long.MaxValue ? 1L : folded + 1L;
        return this with { ModelVersion = version };
    }

    /// <summary>两个版本是否可以在缓存里互相复用方案（四个分量全等）。</summary>
    public bool CanReusePlanWith(in PlanStateVersions other) => Equals(other);
}
