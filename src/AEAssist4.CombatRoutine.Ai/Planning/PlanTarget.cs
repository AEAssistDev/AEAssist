namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 搜索动作的目标形式：至少区分 <see cref="Self"/> / <see cref="Enemy"/>（对象身份）/
/// <see cref="Ground"/>（位置）。
///
/// <para>
/// <see cref="Enemy"/> 带的是 <see cref="PlanTargetId"/> 生命周期身份而不是裸 <c>ObjectId</c>：
/// 同一 <c>ObjectId</c> 复用给重生后的敌人时，旧 DoT 快照与旧义务必须一起作废。
/// </para>
/// <para>
/// 地面动作的位置用**千分之一雅尔姆的整数**存（<see cref="GroundXMilliYalms"/>/
/// <see cref="GroundZMilliYalms"/>）：搜索状态里不放 <c>float</c>，否则"同一状态"会因为浮点表示不同
/// 而变成两个节点，缓存与去重全部失效。
/// </para>
/// </summary>
public readonly record struct PlanTarget
{
    // 目标形式。
    private readonly PlanTargetKind _kind;
    // 敌人身份（Kind=Enemy 时有效）。
    private readonly PlanTargetId _enemy;
    // 地面位置 X（千分之一雅尔姆，Kind=Ground 时有效）。
    private readonly int _groundXMilliYalms;
    // 地面位置 Z（千分之一雅尔姆，Kind=Ground 时有效）。
    private readonly int _groundZMilliYalms;

    // 私有构造：形式决定哪些字段有意义，其余一律置零而不是留"看起来像真的"的残值。
    private PlanTarget(PlanTargetKind kind, PlanTargetId enemy, int groundX, int groundZ)
    {
        _kind = kind;
        _enemy = enemy;
        _groundXMilliYalms = groundX;
        _groundZMilliYalms = groundZ;
    }

    /// <summary>目标形式。</summary>
    public PlanTargetKind Kind => _kind;

    /// <summary>敌人身份；Kind != Enemy 时是 <see cref="PlanTargetId.None"/>。</summary>
    public PlanTargetId Enemy => _kind == PlanTargetKind.Enemy ? _enemy : PlanTargetId.None;

    /// <summary>地面位置 X（千分之一雅尔姆）；Kind != Ground 时为 0。</summary>
    public int GroundXMilliYalms => _kind == PlanTargetKind.Ground ? _groundXMilliYalms : 0;

    /// <summary>地面位置 Z（千分之一雅尔姆）；Kind != Ground 时为 0。</summary>
    public int GroundZMilliYalms => _kind == PlanTargetKind.Ground ? _groundZMilliYalms : 0;

    /// <summary>对自身（或不需要目标）的动作。</summary>
    public static PlanTarget Self { get; } = new(PlanTargetKind.Self, PlanTargetId.None, 0, 0);

    /// <summary>对某个敌人身份的动作。</summary>
    public static PlanTarget EnemyOf(PlanTargetId targetId) => targetId.IsNone
        ? throw new ArgumentException("Enemy target requires a non-none identity.", nameof(targetId))
        : new(PlanTargetKind.Enemy, targetId, 0, 0);

    /// <summary>对某个敌人的动作（宿主对象 id + 生命周期序号的便捷入口）。</summary>
    public static PlanTarget EnemyOf(ulong objectId, int lifecycleOrdinal) =>
        EnemyOf(PlanTargetId.For(objectId, lifecycleOrdinal));

    /// <summary>地面目标。</summary>
    public static PlanTarget GroundAt(int xMilliYalms, int zMilliYalms) =>
        new(PlanTargetKind.Ground, PlanTargetId.None, xMilliYalms, zMilliYalms);

    /// <summary>地面目标的敌人形式校验：地面位置必须有限（这里是整数，天然有限），只检查范围。</summary>
    public bool IsSameAs(in PlanTarget other) => Equals(other);

    /// <summary>这个目标是否指向某个具体敌人。</summary>
    public bool IsEnemy => _kind == PlanTargetKind.Enemy;

    /// <summary>这个目标是否有位置（地面动作才有）。</summary>
    public bool HasPosition => _kind == PlanTargetKind.Ground;
}
