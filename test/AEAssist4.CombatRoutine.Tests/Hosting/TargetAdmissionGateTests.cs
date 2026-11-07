using AEAssist4.CombatRoutine.Contracts;
using Xunit;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ActionRangeCheck = AEAssist4.Framework.MemApi.ActionRangeCheck;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 目标准入在提交路径上的落点：`Freeze` 只否掉同一个 ObjectId，绝不重选替代目标；
// 只拦敌对意图，治伤/上盾/地面动作照旧。判定本体在 `TargetSelectionTests`，这里钉接线。
public sealed class TargetAdmissionGateTests
{
    // 倒计时期间，不是玩家当前选中的敌对目标一律冻结失败（用户报的那个问题的本体）。
    [Fact]
    public void CountdownRejectsHostileIntentsThatAreNotTheCurrentTarget()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.CurrentTargetObjectId = 99;
        fixture.CountdownMs = 4_000;

        Assert.Equal(ContractErrorCode.TargetUnavailable, Freeze(fixture, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    // 倒计时里当前目标可能还没被标成敌对（训练假人）：这一条必须放行。
    [Fact]
    public void CountdownAdmitsANonHostileCurrentTarget()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.SetEntities(CombatRoutineServiceFixture.Friendly(CombatRoutineServiceFixture.Slot, CombatRoutineServiceFixture.DataIdOfA));
        fixture.CountdownMs = 4_000;

        Assert.Equal(ContractErrorCode.None, Freeze(fixture, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    // 队友永远不是合法攻击目标，即使倒计时里正指着他。
    [Fact]
    public void CountdownRejectsAPartyMemberCurrentTarget()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.SetEntities(CombatRoutineServiceFixture.Member(CombatRoutineServiceFixture.Slot, CombatRoutineServiceFixture.DataIdOfA));
        fixture.CountdownMs = 4_000;

        Assert.Equal(ContractErrorCode.TargetUnavailable, Freeze(fixture, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    // 默认阶段：敌对列表可用时，列表外、非当前目标的敌对意图被拒。
    [Fact]
    public void DefaultRejectsHostileTargetsOutsideTheEnemyList()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.EnemyListSupported = true;
        fixture.CurrentTargetObjectId = 99;
        fixture.EnemyList.Add(new EnemyListEntry(99, 10));

        Assert.Equal(ContractErrorCode.TargetUnavailable, Freeze(fixture, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    // 默认阶段：列表成员放行；当前目标即使不在列表里也放行。
    [Fact]
    public void DefaultAdmitsEnemyListMembersAndTheCurrentTarget()
    {
        var listed = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        listed.EnemyListSupported = true;
        listed.CurrentTargetObjectId = 99;
        listed.EnemyList.Add(new EnemyListEntry(CombatRoutineServiceFixture.Slot, 10));
        Assert.Equal(ContractErrorCode.None, Freeze(listed, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));

        var current = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        current.EnemyListSupported = true;
        current.EnemyList.Add(new EnemyListEntry(99, 10));
        current.CurrentTargetObjectId = CombatRoutineServiceFixture.Slot;
        Assert.Equal(ContractErrorCode.None, Freeze(current, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    // 非敌对意图不过闸门：目录声明 Friendly 的动作打一个不在列表里的目标照常冻结。
    [Fact]
    public void NonHostileIntentsBypassTheGate()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.EnemyListSupported = true;
        fixture.CurrentTargetObjectId = 99;
        fixture.EnemyList.Add(new EnemyListEntry(99, 10));

        Assert.Equal(ContractErrorCode.None, Freeze(fixture, CombatRoutineServiceFixture.FriendlyOgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    // 视线被挡一次之后，同一目标在 TTL 内不再被准入，过期后恢复（是一段短暂记忆，不是永久黑名单）。
    [Fact]
    public void LineOfSightRejectionBlocksTheTargetOnlyForTheShortTtl()
    {
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        fixture.EnemyListSupported = true;
        fixture.EnemyList.Add(new EnemyListEntry(CombatRoutineServiceFixture.Slot, 10));
        fixture.CurrentTargetObjectId = 99;

        // 让 `CheckActionRange` 报 562，走一遍 ValidateLive 把记忆写进去。
        fixture.RangeCheck = ActionRangeCheck.LineOfSightBlocked;
        Assert.Equal(ContractErrorCode.LineOfSightBlocked,
            ((IActionExecutionHost)fixture.Service).ValidateLive(
                CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot),
                CombatRoutineServiceFixture.ActualActionId,
                AEAssist4.Framework.MemApi.ResolvedActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot)));

        // 记忆的过期时刻 = 服务记住的帧时间 + TTL；这个夹具的服务自己没跑过帧，所以基准是 0。
        fixture.RangeCheck = ActionRangeCheck.Ok;
        fixture.NowMs = TargetRejectionMemory.TtlMs - 100;
        Assert.Equal(ContractErrorCode.TargetUnavailable, Freeze(fixture, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));

        fixture.NowMs = TargetRejectionMemory.TtlMs + 200;
        Assert.Equal(ContractErrorCode.None, Freeze(fixture, CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot)));
    }

    private static ContractErrorCode Freeze(CombatRoutineServiceFixture fixture, ActionIntent intent)
    {
        FrozenSubmission frozen = default;
        Assert.True(fixture.Execute(frame => frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, frame)).Published);
        return frozen.ErrorCode;
    }
}
