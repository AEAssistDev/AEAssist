using AEAssist.ACR.BardAI;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlueMage;
using AEAssist4.Jobs.Summoner;
using Xunit;
using ActionRangeCheck = AEAssist4.Framework.MemApi.ActionRangeCheck;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 真正把战歌判死的那条生产接缝：Freeze 读真动作表，Self 声明把目标锁到玩家，ValidateLive 对那个
// 锁定的目标跑 CheckActionRange。射程 0 的自身技能指着敌人就是 OutOfRange（游戏里那个 566）;
// 把声明改回 Hostile 会保留敌人目标、复现同一次拒绝，所以这条测试在回归时会红。
public sealed class RealCatalogRangeGateTests
{
    private static readonly (string Key, uint Id)[] Songs =
    [
        ("wanderers-minuet", 3559u),
        ("mages-ballad", 114u),
        ("armys-paeon", 116u)
    ];

    private static CombatRoutineServiceFixture Fixture(ActionCatalog catalog)
    {
        var fixture = new CombatRoutineServiceFixture(
            CombatRoutineServiceFixture.DataIdOfA,
            catalog,
            CombatRoutineServiceStubs.ActionByTarget((id, target) =>
                Songs.Any(song => song.Id == id) && target.ObjectId != CombatRoutineServiceFixture.ActorId
                    ? ActionRangeCheck.OutOfRange
                    : ActionRangeCheck.Ok));
        fixture.SetEntities(
            CombatRoutineServiceFixture.Friendly(CombatRoutineServiceFixture.ActorId, CombatRoutineServiceFixture.DataIdOfA),
            CombatRoutineServiceFixture.Enemy(CombatRoutineServiceFixture.Slot, CombatRoutineServiceFixture.DataIdOfA));
        return fixture;
    }

    private static ActionCatalog HostileSongs() => new(BardActions.Entries.Select(entry =>
        Songs.Any(song => song.Id == entry.CanonicalId)
            ? entry with { TargetCompatibility = ActionTargetCompatibility.Hostile }
            : entry));

    private static ActionIntent SongAt(string key) => new(
        new(key),
        ContractActionKind.Ogcd,
        ActionLane.Ogcd,
        ActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot),
        Source: "test");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SelfDeclaredSongsPassTheProductionRangeGate(int index)
    {
        var (key, id) = Songs[index];
        var fixture = Fixture(BardActions.Catalog);
        var intent = SongAt(key);

        FrozenSubmission frozen = default;
        Assert.True(fixture.Execute(frame => frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, frame)).Published);

        Assert.Equal(ContractErrorCode.None, frozen.ErrorCode);
        Assert.True(frozen.Target.HasValue);
        Assert.Equal(CombatRoutineServiceFixture.ActorId, frozen.Target!.Value.ObjectId);
        Assert.Equal(ContractErrorCode.None,
            ((IActionExecutionHost)fixture.Service).ValidateLive(intent, id, frozen.Target.Value));
    }

    [Fact]
    public void HostileDeclaredSongsAreRejectedByTheProductionRangeGate()
    {
        var (key, id) = Songs[0];
        var fixture = Fixture(HostileSongs());
        var intent = SongAt(key);

        FrozenSubmission frozen = default;
        Assert.True(fixture.Execute(frame => frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, frame)).Published);

        Assert.Equal(ContractErrorCode.None, frozen.ErrorCode);
        Assert.True(frozen.Target.HasValue);
        Assert.Equal(CombatRoutineServiceFixture.Slot, frozen.Target!.Value.ObjectId);
        Assert.Equal(ContractErrorCode.OutOfRange,
            ((IActionExecutionHost)fixture.Service).ValidateLive(intent, id, frozen.Target.Value));
    }

    [Theory]
    [InlineData("resurrection", true)]
    [InlineData("angel-whisper", false)]
    public void RaiseActionsDeclareDeadPartyMemberAndFreezeOnlyDeadAllies(string actionKey, bool isSummoner)
    {
        var entry = isSummoner ? SummonerActions.Resurrection : BlueMageActions.AngelWhisper;
        var catalog = isSummoner ? SummonerActions.Catalog : BlueMageActions.Catalog;
        Assert.Equal(ActionTargetCompatibility.DeadPartyMember, entry.TargetCompatibility);
        Assert.Equal(actionKey, entry.Key.Value);

        var intent = new ActionIntent(
            entry.Key,
            ContractActionKind.Gcd,
            ActionLane.Gcd,
            ActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot),
            Source: "test");

        // Dead party member (PartyMember, IsDead = true, IsTargetable = true) freezes cleanly.
        {
            var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA, catalog);
            fixture.SetEntities(
                CombatRoutineServiceFixture.Friendly(CombatRoutineServiceFixture.ActorId, CombatRoutineServiceFixture.DataIdOfA),
                CombatRoutineServiceFixture.Member(CombatRoutineServiceFixture.Slot, CombatRoutineServiceFixture.DataIdOfA) with { IsDead = true });

            FrozenSubmission frozen = default;
            Assert.True(fixture.Execute(frame =>
            {
                var partyFrame = frame with
                {
                    Party = new[]
                    {
                        new PartyMemberSnapshot(2, CombatRoutineServiceFixture.Slot, JobId.Warrior, 100, 0, 100_000, 10_000, 10_000, IsDead: true)
                    }
                };
                frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, partyFrame);
            }).Published);

            Assert.Equal(ContractErrorCode.None, frozen.ErrorCode);
            Assert.True(frozen.Target.HasValue);
            Assert.Equal(CombatRoutineServiceFixture.Slot, frozen.Target!.Value.ObjectId);
        }

        // Living party member (IsDead = false) is rejected with TargetUnavailable.
        {
            var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA, catalog);
            fixture.SetEntities(
                CombatRoutineServiceFixture.Friendly(CombatRoutineServiceFixture.ActorId, CombatRoutineServiceFixture.DataIdOfA),
                CombatRoutineServiceFixture.Member(CombatRoutineServiceFixture.Slot, CombatRoutineServiceFixture.DataIdOfA));

            FrozenSubmission frozen = default;
            Assert.True(fixture.Execute(frame =>
            {
                var partyFrame = frame with
                {
                    Party = new[]
                    {
                        new PartyMemberSnapshot(2, CombatRoutineServiceFixture.Slot, JobId.Warrior, 100, 100_000, 100_000, 10_000, 10_000, IsDead: false)
                    }
                };
                frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, partyFrame);
            }).Published);

            Assert.Equal(ContractErrorCode.TargetUnavailable, frozen.ErrorCode);
        }
    }
}
