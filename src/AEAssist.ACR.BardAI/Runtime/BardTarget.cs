using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 策略眼里的一个目标：时间轴身份、运行期 object id、角色、存活/可选中、预计剩余寿命，
/// 以及**这个目标身上**由玩家施加的两条 DoT。
/// 它是按帧重建的**值**，不是世界状态的第二份真值：`ObjectId`/`DataId` 来自帧上的实体表，
/// DoT 剩余来自帧上的 `StatusSnapshot`，`EstimatedRemainingLifeMs` 由
/// <see cref="TargetLifeEstimator"/> 从时间轴 `DespawnMs` 与 HP 观测折出。
/// `default(BardTarget)` 的 `ObjectId == 0`，表示“没有这个目标”；消费方必须先用
/// <see cref="IsValid"/> 判断。
/// </summary>
public readonly record struct BardTarget(
    string? Id,
    ulong ObjectId,
    uint DataId,
    TimelineTargetRole Role,
    long SpawnMs,
    long? DespawnMs,
    int? HpPercent,
    bool IsPresent,
    bool IsTargetable,
    bool IsDotBlacklisted,
    long? EstimatedRemainingLifeMs,
    long? TargetableRemainingMs,
    long CausticRemainingMs,
    long StormRemainingMs,
    float CausticSnapshotMultiplier,
    float StormSnapshotMultiplier)
{
    /// <summary>玩家到目标的 hitbox-aware 距离（雅尔姆）；null = 位置读不到。</summary>
    public float? DistanceYalms { get; init; }

    /// <summary>这个槽位真有一个可攻击目标。</summary>
    public bool IsValid => ObjectId != 0 && IsPresent;

    /// <summary>这个目标此刻能不能作为敌对动作的目标。</summary>
    public bool IsAttackable => IsValid && IsTargetable;

    public bool HasCaustic => CausticRemainingMs > 0;

    public bool HasStorm => StormRemainingMs > 0;
}

