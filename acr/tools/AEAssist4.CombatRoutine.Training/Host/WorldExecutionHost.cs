using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 训练器侧的执行宿主：把调度器的 <c>Freeze / ValidateLive / Request</c> 接到战斗世界上。
/// 只接线、不重写语义：目标解析、准入、射程、就绪判定全部复用生产那一份
/// （<see cref="ActionTargetResolver"/> / <see cref="HostileTargetAdmission"/> / <see cref="TargetSelection"/>）
/// 与世界的 <c>IMemApiAction</c> 实现。
/// </summary>
public sealed class WorldExecutionHost(SimulatedCombatWorld world, TargetRejectionMemory? rejections = null) : IActionExecutionHost
{
    /// <inheritdoc />
    public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame)
    {
        var query = FrameQuery.Action(frame, intent.ActionKey);
        var actual = query is { ResolvedId: { } resolved } ? resolved : 0u;
        if (actual == 0)
            return new FrozenSubmission(ContractErrorCode.ActionUnavailable, 0, null);

        // 与生产同一条解析路径：失败按封闭错误码返回，绝不退化成"打当前目标"。
        var declared = ActionTargetResolver.DeclaredTarget(query, intent.Target);
        var resolution = ActionTargetResolver.Resolve(frame, declared);
        if (!resolution.Succeeded)
            return new FrozenSubmission(resolution.ErrorCode, actual, null);

        // 与生产共用敌对目标和迷宫小怪的准入闸门。
        if (HostileTargetAdmission.Check(query, frame, resolution.Target, intent.DungeonTrash) != TargetAdmission.Admitted)
            return new FrozenSubmission(ContractErrorCode.TargetUnavailable, actual, null);

        return new FrozenSubmission(ContractErrorCode.None, actual, resolution.Target);
    }

    /// <inheritdoc />
    public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target)
    {
        if (!world.IsUnlocked(actualId) || !world.IsLevelEnough(actualId)
            || !(intent.DungeonTrash ? ((IMemApiAction)world).IsReadyOnTarget(actualId, target.ObjectId) : world.IsReady(actualId)))
            return ContractErrorCode.ActionUnavailable;

        if (target.Kind == ResolvedActionTargetKind.ObjectId)
        {
            var source = (ICombatFrameSnapshotSource)world;
            if (!source.TryReadLiveEntity(target.ObjectId, out var live)
                || live.IsTargetable != true || live.IsDead != false
                || intent.DungeonTrash && !TargetSelection.IsDungeonTrash(live))
                return ContractErrorCode.TargetUnavailable;
        }

        var rangeCheck = world.CheckActionRange(actualId, target);
        // 与生产同一份视线拒绝记忆：下一帧的选择会跳过它。超距不记——那是"正在靠近"的正常状态。
        if (rangeCheck == ActionRangeCheck.LineOfSightBlocked)
            rejections?.Observe(target.ObjectId, world.MonotonicTimeMs);

        return rangeCheck switch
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

    // 与生产同一口径：Item/Potion 走 MemApi 的 Item 种类，其余走 Action。写死 Action 会让药水
    // 永远"类别与声明不符"→ Skip，而训练器跑道上药水必须真的提交。
    private static MemActionKind KindOf(ActionIntent intent) =>
        intent.Kind is ContractActionKind.Item or ContractActionKind.Potion ? MemActionKind.Item : MemActionKind.Action;
}
