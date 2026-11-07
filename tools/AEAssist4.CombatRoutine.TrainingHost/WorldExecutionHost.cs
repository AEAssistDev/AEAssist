using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.TrainingHost;

/// <summary>
/// 训练器侧的执行宿主：把调度器的 <c>Freeze / ValidateLive / Request</c> 直接接到战斗世界上。
///
/// 只替身、不重写语义：目标解析、射程、就绪判定全部问 <see cref="SimulatedCombatWorld"/> 自己，
/// 与模拟器走的是同一份 <c>IMemApiAction</c> 实现；这里多出来的只有"契约目标 → ObjectId"这一层翻译。
/// 生产路径里这三步由 <c>CombatRoutineService</c> 做，训练器不走 DI，所以必须有一份等价的翻译。
/// </summary>
public sealed class WorldExecutionHost(SimulatedCombatWorld world) : IActionExecutionHost
{
    /// <inheritdoc />
    public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame)
    {
        var query = FrameQuery.Action(frame, intent.ActionKey);
        var actual = query is { ResolvedId: { } resolved } ? resolved : 0u;
        if (actual == 0)
            return new FrozenSubmission(ContractErrorCode.ActionUnavailable, 0, null);
        if (!TryResolveTarget(frame, intent.Target, out var target))
            return new FrozenSubmission(ContractErrorCode.TargetMissing, actual, null);
        return new FrozenSubmission(ContractErrorCode.None, actual, target);
    }

    /// <inheritdoc />
    public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target)
    {
        if (!world.IsUnlocked(actualId) || !world.IsLevelEnough(actualId) || !world.IsReady(actualId))
            return ContractErrorCode.ActionUnavailable;

        if (target.Kind == ResolvedActionTargetKind.ObjectId)
        {
            var source = (ICombatFrameSnapshotSource)world;
            if (!source.TryReadLiveEntity(target.ObjectId, out var live)
                || live.IsTargetable != true || live.IsDead != false)
                return ContractErrorCode.TargetUnavailable;
        }

        return world.CheckActionRange(actualId, target) switch
        {
            ActionRangeCheck.Ok => ContractErrorCode.None,
            ActionRangeCheck.OutOfRange => ContractErrorCode.OutOfRange,
            ActionRangeCheck.LineOfSightBlocked => ContractErrorCode.LineOfSightBlocked,
            _ => ContractErrorCode.TargetUnavailable,
        };
    }

    /// <inheritdoc />
    public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) =>
        world.TryUseAction(actualId, KindOf(intent), target).Succeeded;

    // 与生产 `CombatRoutineService.IActionExecutionHost.Request`（`CombatRoutineService.cs:726`）同一口径：
    // Item/Potion 走 MemApi 的 Item 种类，其余走 Action。世界的 `TryUseAction` 会把提交种类与声明核对
    // （药 spec 的 Kind 是 Potion），若写死 Action，药水步骤永远"类别与声明不符"→ Skip——
    // 训练器跑道上药水必须真的提交，不能被 Skip 掉。
    private static MemActionKind KindOf(ActionIntent intent) =>
        intent.Kind is ContractActionKind.Item or ContractActionKind.Potion ? MemActionKind.Item : MemActionKind.Action;

    // 契约目标 → 世界对象 id。必须支持显式 ObjectId（双焦点续 DoT 用它）；
    // 不支持的形式明确报失败，不悄悄退化成"打当前目标"。
    private static bool TryResolveTarget(CombatFrame frame, ActionTarget target, out ResolvedActionTarget resolved)
    {
        resolved = default;
        ulong objectId = target.Kind switch
        {
            ActionTargetKind.Self => frame.Player.ObjectId,
            ActionTargetKind.CurrentTarget or ActionTargetKind.LastSelectedHostile => frame.CurrentTarget.ObjectId ?? 0,
            ActionTargetKind.ObjectId => target.Value,
            _ => 0,
        };
        if (objectId == 0)
            return false;

        uint? dataId = null;
        foreach (var entity in frame.Entities.Span)
        {
            if (entity.ObjectId != objectId)
                continue;
            dataId = entity.DataId;
            break;
        }

        resolved = ResolvedActionTarget.ForObjectId(objectId) with { FrozenDataId = dataId };
        return true;
    }
}
