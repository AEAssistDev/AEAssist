namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 搜索动作的目标形式：<see cref="Self"/> / <see cref="Enemy"/>（对象身份）/ <see cref="Ground"/>（位置）。
/// <see cref="Enemy"/> 带的是 <see cref="PlanTargetId"/> 生命周期身份而不是裸 <c>ObjectId</c>：
/// 同一 <c>ObjectId</c> 复用给重生后的敌人时，旧 DoT 快照与旧义务必须一起作废。
/// </summary>
public readonly record struct PlanTarget
{
    // 目标形式。
    private readonly PlanTargetKind _kind;
    // 敌人身份（Kind=Enemy 时有效）。
    private readonly PlanTargetId _enemy;

    // 私有构造：形式决定哪些字段有意义，其余一律置零而不是留"看起来像真的"的残值。
    private PlanTarget(PlanTargetKind kind, PlanTargetId enemy)
    {
        _kind = kind;
        _enemy = enemy;
    }

    /// <summary>目标形式。</summary>
    public PlanTargetKind Kind => _kind;

    /// <summary>敌人身份；Kind != Enemy 时是 <see cref="PlanTargetId.None"/>。</summary>
    public PlanTargetId Enemy => _kind == PlanTargetKind.Enemy ? _enemy : PlanTargetId.None;

    /// <summary>对自身（或不需要目标）的动作。</summary>
    public static PlanTarget Self { get; } = new(PlanTargetKind.Self, PlanTargetId.None);

    /// <summary>对某个敌人身份的动作。</summary>
    public static PlanTarget EnemyOf(PlanTargetId targetId) => targetId.IsNone
        ? throw new ArgumentException("Enemy target requires a non-none identity.", nameof(targetId))
        : new(PlanTargetKind.Enemy, targetId);

    /// <summary>对某个敌人的动作（宿主对象 id + 生命周期序号的便捷入口）。</summary>
    public static PlanTarget EnemyOf(ulong objectId, int lifecycleOrdinal) =>
        EnemyOf(PlanTargetId.For(objectId, lifecycleOrdinal));

    /// <summary>这个目标是否指向某个具体敌人。</summary>
    public bool IsEnemy => _kind == PlanTargetKind.Enemy;
}
