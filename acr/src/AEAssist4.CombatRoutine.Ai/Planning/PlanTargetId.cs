namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 目标的生命周期身份。**不是裸 <c>ObjectId</c>**：游戏会把同一个 <c>ObjectId</c> 复用给重生后的敌人，
/// 那时旧 DoT 快照与旧义务必须一起作废（<c>docs/contracts/planner-v1.md</c> "动作与等待"）。
///
/// <para>
/// 做法是给每个目标一个由规划器自己发的**生命周期序号**：同一个 <c>ObjectId</c> 再次出现时序号不同，
/// 于是"旧快照"与"新身体"天然是两个不同的键，不需要任何"猜测它是不是同一个"的逻辑。
/// </para>
/// <para>
/// <see cref="None"/> 表示"没有目标"（等待、自身施法、地面动作）。它的序号是 0，与任何真实目标都不相等。
/// </para>
/// </summary>
public readonly record struct PlanTargetId(
    // 规划器发的生命周期序号；0 = 无目标。
    int LifecycleOrdinal,
    // 宿主的对象 id；0 表示不绑定到具体对象（自身/地面）。
    ulong ObjectId)
{
    /// <summary>无目标（等待、自身、地面动作都用它）。</summary>
    public static PlanTargetId None { get; } = new(0, 0);

    /// <summary>是否绑定到一个真实目标身份。</summary>
    public bool IsNone => LifecycleOrdinal == 0 && ObjectId == 0;

    /// <summary>为某个对象开一个新的生命周期身份（同一对象重生时必须换序号）。</summary>
    public static PlanTargetId For(ulong objectId, int lifecycleOrdinal)
    {
        if (objectId == 0)
            throw new ArgumentOutOfRangeException(nameof(objectId), objectId, "A target identity needs a non-zero object id.");
        if (lifecycleOrdinal <= 0)
            throw new ArgumentOutOfRangeException(nameof(lifecycleOrdinal), lifecycleOrdinal, "A target lifecycle ordinal starts at 1.");
        return new(lifecycleOrdinal, objectId);
    }

    /// <summary>同一个对象的新生命周期（重生）：序号 +1，身份因此与旧快照彻底分开。</summary>
    public PlanTargetId NextLifecycle() => IsNone
        ? throw new InvalidOperationException("The none target has no lifecycle to advance.")
        : new(checked(LifecycleOrdinal + 1), ObjectId);
}
