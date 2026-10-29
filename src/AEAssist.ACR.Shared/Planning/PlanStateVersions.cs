namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 状态版本四元组：**缓存键的四个分量**（状态 / 约束 / 环境 / 模型）。
/// 契约（<c>docs/contracts/planner-v1.md</c> "状态"）要求这四者分开记：
/// 缓存键必须含全部四个，任何一个变了都不能复用旧方案（计划 §9.1）。
///
/// <para>
/// 四个分量的语义各不相同，合并成一个数字会让"约束变了但状态没变"和"状态变了"看起来一样，
/// 于是缓存会拿着一张对得上的键去复用一个不该复用的方案。
/// </para>
/// <para>
/// <b>约束分量必须由约束集派生，不能靠调用方记得递增。</b>
/// <see cref="WithConstraints(PlanConstraintSet)"/> 是唯一被推荐的写法，它从
/// <see cref="PlanConstraintSet.ConstraintVersion"/> 直接导出（后者把 <c>Epoch</c> 与 <c>Version</c>
/// 都编进去了）。"忘了递增"是静默失效，而契约明确要求这个联结是**代码**而不是约定。
/// </para>
/// </summary>
public readonly record struct PlanStateVersions(
    // 状态版本：状态内容每变一次递增。
    long StateVersion,
    // 约束版本：约束内容每变一次递增。
    long ConstraintVersion,
    // 环境版本：时间轴/敌人事实每变一次递增。
    long EnvironmentVersion,
    // 模型版本：机制/价值模型的编码版本（P0 固定为 0，P1 起由 model hash 派生）。
    long ModelVersion)
{
    /// <summary>全零版本：还没接过任何事实。</summary>
    public static PlanStateVersions Initial { get; } = new(0, 0, 0, 0);

    /// <summary>状态变了：只递增状态分量。</summary>
    public PlanStateVersions WithNextState() => this with { StateVersion = StateVersion + 1 };

    /// <summary>约束变了：只递增约束分量。</summary>
    public PlanStateVersions WithNextConstraints() => this with { ConstraintVersion = ConstraintVersion + 1 };

    /// <summary>
    /// 从约束集**派生**约束分量：把集合的 <c>Epoch</c> 与 <c>Version</c> 直接编进来。
    ///
    /// <para>
    /// 这是契约"约束集的版本要能直接导出状态里的约束版本分量"的落点。加、整批替换、紧急覆盖三条路径
    /// 都会改变 <see cref="PlanConstraintSet.ConstraintVersion"/>，于是它们自动让缓存失效，
    /// 不需要每个调用点各自记得动一下状态版本。
    /// </para>
    /// </summary>
    public PlanStateVersions WithConstraints(PlanConstraintSet constraints)
    {
        ArgumentNullException.ThrowIfNull(constraints);
        return this with { ConstraintVersion = constraints.ConstraintVersion };
    }

    /// <summary>环境变了：只递增环境分量。</summary>
    public PlanStateVersions WithNextEnvironment() => this with { EnvironmentVersion = EnvironmentVersion + 1 };

    /// <summary>
    /// 从机制模型的哈希**派生**模型分量。
    ///
    /// <para>
    /// P0 时这个分量固定为 0，理由是"还没有机制模型"。那是一个真实的缺口：
    /// 模型变了（Muse 曲线、判定节拍、结算顺序）而状态、约束、环境三个分量都没变时，
    /// 缓存会拿着一张对得上的键复用一个按旧模型算出来的方案。
    /// </para>
    /// <para>
    /// 契约要求这个联结是**代码**而不是"调用方记得递增"，所以这里收的是哈希本身而不是一个计数器：
    /// 调用方没有机会忘记。哈希折成 <c>long</c> 时**不能**直接强转（超过 <c>long.MaxValue</c> 会变负），
    /// 也不能折成 0（0 的语义是"还没接过模型"）——先取 63 位再加 1。
    /// </para>
    /// <para>
    /// 63 位全 1 的那一个哈希（<c>0x7FFF_FFFF_FFFF_FFFF</c>）加 1 会溢出成 <c>long.MinValue</c>，
    /// 于是"取 63 位再加 1"在最边角的一格上会造出一个负数版本。那是 <c>long</c> 折叠的固有损失，
    /// 但"版本是负的"会让按版本排序与按版本比较的调用方各自出错，所以这一格折回 1：
    /// 宁可让它与"哈希 0"撞在一起，也不要发布一个负数版本。
    /// </para>
    /// </summary>
    public PlanStateVersions WithModelHash(ulong modelHash)
    {
        var folded = (long)(modelHash & 0x7FFF_FFFF_FFFF_FFFFUL);
        var version = folded >= long.MaxValue ? 1L : folded + 1L;
        return this with { ModelVersion = version };
    }

    /// <summary>
    /// 从环境的标识哈希**派生**环境分量。与 <see cref="WithModelHash"/> 同一个折叠口径。
    ///
    /// <para>
    /// 为什么收哈希而不是"调用方记得递增"：本文件对模型分量已写过这条理由，环境分量完全同构。
    /// </para>
    /// </summary>
    public PlanStateVersions WithEnvironmentHash(ulong environmentHash)
    {
        var folded = (long)(environmentHash & 0x7FFF_FFFF_FFFF_FFFFUL);
        var version = folded >= long.MaxValue ? 1L : folded + 1L;
        return this with { EnvironmentVersion = version };
    }


    /// <summary>两个版本是否可以在缓存里互相复用方案（四个分量全等）。</summary>
    public bool CanReusePlanWith(in PlanStateVersions other) => Equals(other);
}
