using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using static AEAssist4.JobPack.Pictomancer.PictomancerJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证绘灵减伤回调提交给宿主的动作、目标及前置步骤。</summary>
public sealed partial class PictomancerCombatRunTests
{
    private const ulong MitigationSelf = 1;
    private const ulong MitigationAlly = 2;
    private const ulong RaidwideCaster = 12;

    [Fact]
    public void AddleTargetsTheRaidwideCasterAndRespectsExistingCoverage()
    {
        Run(100, 1, 0, inspectRotation: (rotation, epoch) =>
        {
            var frame = MitigationFrame(rotation);
            var request = new MitigationRequest(RaidwideCaster, 42, 2_800);
            var action = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(frame, request, epoch));
            Assert.Equal(new MitigationAction(new("addle"), ActionTarget.ForObjectId(RaidwideCaster)), action);

            frame = frame with { Statuses = new[] { new StatusSnapshot(RaidwideCaster, AddleStatus, MitigationAlly, 6_000, 1) } };
            Assert.Null(rotation.ResolveMitigation(frame, request, epoch));
        });
    }

    [Theory]
    [InlineData(88, 2_800, 5, true)]
    [InlineData(87, 2_800, 5, false)]
    [InlineData(88, 1_500, 5, false)]
    [InlineData(88, 2_800, 40, false)]
    public void MarkerPreparesPartyShieldOnlyWithTheLevelTimeAndNearbyAlly(byte level, long impact, int allyDistance, bool prepares)
    {
        Run(100, 1, 0, inspectRotation: (rotation, epoch) =>
        {
            var frame = MitigationFrame(rotation, allyDistance: allyDistance);
            if (level < 100)
                frame = frame with { Encounter = frame.Encounter with { IsLevelSynced = true, SyncedLevel = level } };
            var request = new MitigationRequest(0, 0, impact) { MarkerKind = DamageMarkerKind.Stack, MarkerTargetObjectId = MitigationAlly };
            var coat = Assert.IsType<MitigationAction>(rotation.ResolveMitigation(frame, request, epoch));
            Assert.Equal(new MitigationAction(new("tempera-coat"), ActionTarget.Self) { IsPreparation = prepares }, coat);

            if (prepares)
            {
                frame = MitigationFrame(rotation, coatActive: true);
                Assert.Equal(new MitigationAction(new("tempera-grassa"), ActionTarget.Self),
                    rotation.ResolveMitigation(frame, request, epoch));
                frame = frame with { Statuses = new[] { new StatusSnapshot(MitigationSelf, TemperaGrassaStatus, MitigationSelf, 9_000, 1) } };
                Assert.Null(rotation.ResolveMitigation(frame, request, epoch));
            }
        });
    }

    [Fact]
    public void OutOfRangeCasterFallsBackToCoat()
    {
        Run(100, 1, 0, inspectRotation: (rotation, epoch) =>
        {
            var frame = MitigationFrame(rotation, casterDistance: 40);
            var request = new MitigationRequest(RaidwideCaster, 42, 2_800);
            Assert.Equal(new MitigationAction(new("tempera-coat"), ActionTarget.Self) { IsPreparation = true },
                rotation.ResolveMitigation(frame, request, epoch));
        });
    }

    private static CombatFrame MitigationFrame(IRotationCallbackHost rotation, bool coatActive = false,
        int casterDistance = 15, int allyDistance = 5) => default(CombatFrame) with
    {
        Header = new(500, 1, 1),
        Player = default(PlayerSnapshot) with
        {
            JobId = JobId.Pictomancer, ObjectId = MitigationSelf, Level = 100, IsDead = false,
            PositionYalms = Vector3.Zero, HitboxRadiusYalms = 0.5f
        },
        CurrentTarget = new(Dummy),
        Encounter = default(EncounterSnapshot) with { IsPvp = false, InCombat = true, DutyState = DutyState.InProgress },
        ExecutionWindow = default(ExecutionWindow) with { RemainingWeaveCapacity = 2, WeaveLockBudgetMs = 600 },
        EnemyList = new(Availability.Available, new[] { new EnemyListEntry(RaidwideCaster, 0) }),
        Entities = new[]
        {
            default(EntitySnapshot) with
            {
                ObjectId = RaidwideCaster, Category = CombatEntityCategory.Hostile, IsTargetable = true, IsHostile = true,
                IsDead = false, InCombat = true, PositionYalms = new Vector3(casterDistance, 0, 0), HitboxRadiusYalms = 0.5f
            }
        },
        Party = new[]
        {
            default(PartyMemberSnapshot) with
            {
                ObjectId = MitigationAlly, IsDead = false, PositionYalms = new Vector3(allyDistance, 0, 0), HitboxRadiusYalms = 0.5f
            }
        },
        Statuses = coatActive ? new[] { new StatusSnapshot(MitigationSelf, TemperaCoatStatus, MitigationSelf, 9_000, 1) } : default,
        ActionStates = rotation.ActionCatalog.Entries.Where(entry => entry.CanonicalId is 7560 or 34685 or 34686)
            .Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key, CanonicalId = entry.CanonicalId, ResolvedId = entry.CanonicalId,
                Availability = Availability.Available, IsUnlocked = true,
                IsUsable = entry.CanonicalId == 34686 ? coatActive : entry.CanonicalId != 34685 || !coatActive
            }).ToArray()
    };
}
