using AEAssist4.CombatRoutine.Contracts;
using Xunit;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 锁定目标同一性：actor 槽位回收后，同一个 ObjectId 不许落到另一个敌人身上。
//
// 这一层比 `CombatRoutineServiceTargetTests` 低一级：那边钉"未解析的 ActionTarget 怎么锁定成 ObjectId"，
// 这边钉"锁定之后到提交之前，那个 ObjectId 还是不是当初那个单位"。
//
// 出发点是 `ValidateLive` 拿同一个整数重扫对象表，建立的是"存在一个 id 相同且可选中、没死的对象"，
// 从来不是"它就是当初那个对象"——actor 槽位回收就能让 GCD 落到另一个敌人身上。缝在同一帧里就存在：
// `Freeze` 用的是已经发布出去的那一帧快照，而 `TryReadLiveEntity` 读的是实时对象表
// （默认实现走 `TryCopyEntities`，`MemApiCombatFrameSnapshotSource` 没有覆盖它）——两者是两个时刻的观测。
//
// 夹具在 `CombatRoutineServiceFixture.cs`（真服务 + 可编程适配器替身），本文件只放断言。
public sealed class RecycledTargetIdentityTests
{
    // 锁定目标只有 ObjectId 时，槽位回收到同一个 id 的另一个敌人就会让动作落到它身上。
    // 这条测试模拟回收：冻结时实体 A（DataId = 100），提交前该 ObjectId 变成实体 B（DataId = 200）。
    // 正确行为是拒绝并报 TargetUnavailable——绝不重新解析、绝不落到 B。
    [Fact]
    public void ARecycledObjectIdIsRejectedInsteadOfExecutedAgainstANewEnemy()
    {
        // 冻结那一帧：对象表里 Slot 是 A（DataId = 100）。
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

    // 上面那条决定的是"拒绝"，这条决定的是"动作真的没有落到 B 身上"：
    // 走一遍真实的 `CombatScheduler.Submit`（Freeze → ValidateLive → Request），断言 Request 一次都没发生。
    // 只断言 `ValidateLive` 的错误码会漏掉"调用方把错误码吃掉、照常提交"这条路。
    //
    // 回收必须发生在采样与提交之间：这一帧的实体分区从对象表拷进缓冲的那一刻（`AfterSampled`），
    // 槽位已经换成了 B，而这一帧交出去的那份快照里还是 A。这就是生产里的形状——
    // 帧采样与 `TryReadLiveEntity` 是两个时刻的观测，中间的窗口正是槽位回收的落点。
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
