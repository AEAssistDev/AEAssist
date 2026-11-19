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
/// 训练器侧的执行宿主：把调度器的 <c>Freeze / ValidateLive / Request</c> 直接接到战斗世界上。
///
/// 只替身、不重写语义：目标解析、目标准入、射程、就绪判定全部复用生产那一份
/// （<see cref="ActionTargetResolver"/> / <see cref="HostileTargetAdmission"/> / <see cref="TargetSelection"/>）
/// 与世界的 <c>IMemApiAction</c> 实现。生产路径里这几步由 <c>CombatRoutineService</c> 做，
/// 训练器不走 DI，所以这里只保留接线，不再自带第二套解析。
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

        // 与生产同一条解析路径：目录声明优先，解析只读这一帧，失败按封闭错误码返回，绝不退化成"打当前目标"。
        var declared = ActionTargetResolver.DeclaredTarget(query, intent.Target);
        var resolution = ActionTargetResolver.Resolve(frame, declared);
        if (!resolution.Succeeded)
            return new FrozenSubmission(resolution.ErrorCode, actual, null);

        // 与生产同一道准入闸门：倒计时只许当前选中目标，其余时间只许敌对列表成员或当前目标。
        if (HostileTargetAdmission.Check(query, frame, resolution.Target) != TargetAdmission.Admitted)
            return new FrozenSubmission(ContractErrorCode.TargetUnavailable, actual, null);

        return new FrozenSubmission(ContractErrorCode.None, actual, resolution.Target);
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

    // 与生产 `CombatRoutineService.IActionExecutionHost.Request` 同一口径：Item/Potion 走 MemApi 的 Item 种类，
    // 其余走 Action。世界的 `TryUseAction` 会把提交种类与声明核对（药 spec 的 Kind 是 Potion），
    // 若写死 Action，药水步骤永远"类别与声明不符"→ Skip——训练器跑道上药水必须真的提交，不能被 Skip 掉。
    private static MemActionKind KindOf(ActionIntent intent) =>
        intent.Kind is ContractActionKind.Item or ContractActionKind.Potion ? MemActionKind.Item : MemActionKind.Action;
}
