using AEAssist4.CombatRoutine.Contracts;
using Xunit;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 锁定目标同一性测试：actor 槽位回收后同一 ObjectId 不得落到另一实体（`Freeze` 读帧快照 vs `TryReadLiveEntity` 读实时对象表）。
// 夹具见 `CombatRoutineServiceFixture`，本文件只放断言。
public sealed class RecycledTargetIdentityTests
{
    // 槽位回收场景：锁定目标时实体为 A（DataId = 100），提交前该 ObjectId 变为实体 B（DataId = 200），必须拒绝并报 TargetUnavailable。
    [Fact]
    public void ARecycledObjectIdIsRejectedInsteadOfExecutedAgainstANewEnemy()
    {
        // 目标锁定帧：对象表里 Slot 是 A（DataId = 100）。
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        FrozenSubmission frozen = default;
        Assert.True(fixture.Execute(frame => frozen = ((IActionExecutionHost)fixture.Service).Freeze(CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot), frame)).Published);

        Assert.Equal(ContractErrorCode.None, frozen.ErrorCode);
        Assert.Equal(CombatRoutineServiceFixture.Slot, frozen.Target!.Value.ObjectId);
        // 同一性佐证必须真的被记下来——否则下面那条比较无从谈起（`ValidateLive` 那时也没有可比的期望值）。
        Assert.Equal(CombatRoutineServiceFixture.DataIdOfA, frozen.Target!.Value.FrozenDataId);

        // 提交那一眼：ObjectId 没变，实体已经换成 B（DataId = 200）。
        fixture.Recycle(CombatRoutineServiceFixture.DataIdOfB);

        Assert.Equal(ContractErrorCode.TargetUnavailable, ((IActionExecutionHost)fixture.Service).ValidateLive(CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot), CombatRoutineServiceFixture.ActualActionId, frozen.Target!.Value));
    }

    // 端到端走真实 `CombatScheduler.Submit`（Freeze → ValidateLive → Request），在采样与提交之间替换槽位，验证 Request 一次未发。
    [Fact]
    public void TheSchedulerNeverAsksTheGameToUseTheRecycledActor()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.AfterSampled = () => fixture.Recycle(CombatRoutineServiceFixture.DataIdOfB);

        var (published, errorCode, _) = fixture.Execute(frame => fixture.Scheduler.ExecuteFrame(frame, fixture.OpenState(), fixture.Host, fixture.Rotation, enabled: true, paused: false));

        Assert.True(published);
        Assert.Equal(0, fixture.Host.Requests);
        Assert.Equal(ContractErrorCode.TargetUnavailable, errorCode);
    }

    // 对照组，走同一条 `Submit` 路径：对象表里那个单位没被换掉（ObjectId 与 DataId 都没变）时，
    // 动作必须正常提交。没有这一条，"上面那条绿了"也可能只是因为整条链根本没走到 `Request`。
    [Fact]
    public void TheSameActorStillSubmitsThroughTheSamePath()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);

        var (published, errorCode, attemptId) = fixture.Execute(frame => fixture.Scheduler.ExecuteFrame(frame, fixture.OpenState(), fixture.Host, fixture.Rotation, enabled: true, paused: false));

        Assert.True(published);
        Assert.Equal(ContractErrorCode.None, errorCode);
        Assert.NotNull(attemptId);
        Assert.Equal(1, fixture.Host.Requests);
        // 对照组也要证明"动作确实是照着这个 ObjectId 发出去的"，不是碰巧提交了别的动作。
        Assert.Equal(CombatRoutineServiceFixture.Slot, fixture.Host.LastTarget!.Value.ObjectId);
        // 锁定目标带着同一性佐证走到提交：这正是被拒绝的那条用例里对不上的那一个字段。
        Assert.Equal(CombatRoutineServiceFixture.DataIdOfA, fixture.Host.LastTarget!.Value.FrozenDataId);
    }
}
