namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>已通过通用与副本过滤的主目标，附带用户选择的通用优先级分数。</summary>
public readonly record struct AoeTargetCandidate(EntitySnapshot Entity, double PriorityScore);

/// <summary>AoE评估的借用数据；仅在当前回调内有效，不得保存任何集合。</summary>
public readonly record struct AoeTargetingContext(
    ReadOnlyMemory<AoeTargetCandidate> Candidates,
    ReadOnlyMemory<EntitySnapshot> Enemies,
    ReadOnlyMemory<EntitySnapshot> ExcludedEnemies,
    ulong? CurrentTargetObjectId);

/// <summary>一发动作的预期威力与目标；默认值表示不建议按AoE收益切换。</summary>
public readonly record struct AoeTargetingDecision(
    ulong ObjectId,
    ActionCatalogKey ActionKey,
    double EstimatedPotency,
    int HitCount)
{
    /// <summary>没有AoE建议。</summary>
    public static AoeTargetingDecision None => default;
    /// <summary>建议是否具有可比较的AoE收益。</summary>
    public bool IsValid => ObjectId != 0 && HitCount >= 2 && EstimatedPotency > 0 && double.IsFinite(EstimatedPotency);
}

/// <summary>AoE威力模型；持续伤害按相对现有效果增加的持续时间估算。</summary>
public readonly record struct AoeTargetDamage(
    double PrimaryPotency,
    double SecondaryPotency,
    uint DotStatusId = 0,
    long DotDurationMs = 0,
    long DotTickMs = 0,
    double DotPotency = 0);

/// <summary>只读AoE评估回调；不得提交动作、修改循环状态或保存借用数据。</summary>
public delegate AoeTargetingDecision AoeTargetingCallback(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets);
