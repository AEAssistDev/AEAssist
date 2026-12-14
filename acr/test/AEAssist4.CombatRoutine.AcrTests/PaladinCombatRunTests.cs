using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Paladin;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.NativeActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过宿主加载骑士包并验证循环、忠义、安魂爆发、减伤与目标选择。</summary>
[Collection("CoreLogger Dalamud sink")]
public sealed class PaladinCombatRunTests
{
    private const ulong Enemy = 10;

    [Fact]
    public void MovingProactiveAttackUsesShieldLobInsteadOfHolySpirit()
    {
        var world = World(distance: 8f);
        world.SetPlayer(world.Player with { IsMoving = true });
        world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null });
        var entities = world.Entities.ToArray();
        for (var index = 0; index < entities.Length; index++)
            if (entities[index].Snapshot.Category == CombatEntityCategory.Hostile)
                entities[index] = entities[index] with { Snapshot = entities[index].Snapshot with { InCombat = false } };
        world.SetEntities(entities);

        var attempts = InRotation(world, (host, _) =>
        {
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsProactiveAttackEnabled = true;
            combat.IsEnabled = true;
            for (var elapsed = 0; elapsed < 4_000; elapsed += 100)
            {
                world.Advance(100);
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
            }
            return combat.Snapshot.Attempts
                .Where(a => a.State is ActionAttemptState.Confirmed or ActionAttemptState.Submitted)
                .ToArray();
        });

        Assert.Contains(attempts, a => a.ActualId == 24u && a.TargetObjectId == Enemy); // 投盾
        Assert.DoesNotContain(attempts, a => a.ActualId == 7384u); // 圣灵
    }

    [Theory]
    [InlineData(5, new uint[] { 9, 15, 9 }, new uint[] { 20 })]
    [InlineData(26, new uint[] { 9, 15, 21 }, new uint[] { 20 })]
    [InlineData(60, new uint[] { 9, 15, 3539 }, new uint[] { 20 })]
    [InlineData(100, new uint[] { 9, 15, 3539 }, new uint[] { 20, 36921 })]
    public void LevelSyncChoosesAvailableComboAndBurstActions(byte level, uint[] expectedCombo, uint[] expectedBursts)
    {
        var comboAttempts = RunWithFrames(World(level), 10_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<ICombatRoutineService>().IsBurstEnabled = false;
        });
        var comboSkills = comboAttempts.Where(a => a.ActualId is 9 or 15 or 21 or 3539);
        Assert.Equal(expectedCombo, comboSkills.Take(expectedCombo.Length).Select(a => a.ActualId));

        var burstAttempts = Run(World(level), 10_000);
        var burstActions = burstAttempts.Where(a => a.ActualId is 20 or 7383 or 36921).Select(a => a.ActualId).Distinct();
        Assert.Equal(expectedBursts, burstActions);
    }

    [Fact]
    public void BurstUsesFightOrFlightBeforeImperatorConfiteorBladesHonorAndGoringBlade()
    {
        var world = World();
        var attempts = Run(world, 25_000);
        var fof = Assert.Single(attempts, a => a.ActualId == 20);
        var imperator = Assert.Single(attempts, a => a.ActualId == 36921);
        Assert.True(fof.SubmittedAtMs <= imperator.SubmittedAtMs);

        var confiteor = Assert.Single(attempts, a => a.ActualId == 16459);
        var faith = Assert.Single(attempts, a => a.ActualId == 25748);
        var truth = Assert.Single(attempts, a => a.ActualId == 25749);
        var valor = Assert.Single(attempts, a => a.ActualId == 25750);
        var honor = Assert.Single(attempts, a => a.ActualId == 36922);
        var goring = Assert.Single(attempts, a => a.ActualId == 3538);

        Assert.True(imperator.SubmittedAtMs < confiteor.SubmittedAtMs);
        Assert.True(confiteor.SubmittedAtMs < faith.SubmittedAtMs);
        Assert.True(faith.SubmittedAtMs < truth.SubmittedAtMs);
        Assert.True(truth.SubmittedAtMs < valor.SubmittedAtMs);
        Assert.True(valor.SubmittedAtMs < honor.SubmittedAtMs);
        Assert.True(fof.SubmittedAtMs < goring.SubmittedAtMs);
    }

    [Fact]
    public void RoyalAuthorityGrantsDivineMightAndAtonementChainAndPreventsOverwrite()
    {
        var world = World();
        world.PutOnRecast(20, 0);
        world.PutOnRecast(PaladinActions.ImperatorId, 0);

        var attempts = Run(world, 20_000);
        var royal = Assert.Single(attempts, a => a.ActualId == 3539 && a.SubmittedAtMs < 8_000);
        var afterRoyal = attempts.Where(a => a.SubmittedAtMs > royal.SubmittedAtMs && a.ActionKind == ActionKind.Gcd).ToArray();

        Assert.Contains(afterRoyal, a => a.ActualId == 7384);
        var atonement = Assert.Single(afterRoyal, a => a.ActualId == 16460);
        var supplication = Assert.Single(afterRoyal, a => a.ActualId == 36918);
        var sepulchre = Assert.Single(afterRoyal, a => a.ActualId == 36919);
        Assert.True(atonement.SubmittedAtMs < supplication.SubmittedAtMs);
        Assert.True(supplication.SubmittedAtMs < sepulchre.SubmittedAtMs);
    }

    [Theory]
    [InlineData(94, 4_500, 20_000, 36918u, 36919u)]
    [InlineData(93, 4_500, 20_000, 7384u, 36918u)]
    [InlineData(100, 2_000, 20_000, 7384u, 36918u)]
    [InlineData(100, 4_500, 4_000, 7384u, 36918u)]
    public void BurstFitsSepulchreBeforeHolySpiritOnlyWhenStrongerAndSafe(
        byte level, int burstMs, int divineMightMs, uint first, uint second)
    {
        var world = World(level);
        var player = world.Player.ObjectId;
        world.SetStatuses([
            new(player, PaladinJobFacts.FightOrFlightStatus, player, burstMs, 1),
            new(player, PaladinJobFacts.DivineMightStatus, player, divineMightMs, 1),
            new(player, PaladinJobFacts.SupplicationReadyStatus, player, 20_000, 1)
        ]);
        var attempts = RunWithFrames(world, 4_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<ICombatRoutineService>().IsBurstEnabled = false;
        });
        Assert.Equal(new[] { first, second }, attempts.Where(a => a.ActionKind == ActionKind.Gcd).Select(a => a.ActualId));
    }

    [Fact]
    public void DivineMightTakesPriorityOverRequiescatStacksInSimulation()
    {
        var world = World(level: 78);
        var player = world.Player.ObjectId;
        world.SetStatuses([
            new(player, PaladinJobFacts.DivineMightStatus, player, 25_000, 1),
            new(player, PaladinJobFacts.RequiescatStatus, player, 25_000, 4)
        ]);

        Use(world, 7384);
        Assert.False(world.TryGetStatus(PaladinJobFacts.DivineMightStatus, (uint)player, out _));
        Assert.True(world.TryGetStatus(PaladinJobFacts.RequiescatStatus, (uint)player, out _));
        Assert.Equal(4, StatusStacks(world, PaladinJobFacts.RequiescatStatus, player));

        Use(world, 7384);
        Assert.Equal(3, StatusStacks(world, PaladinJobFacts.RequiescatStatus, player));
    }

    [Fact]
    public void OathAccumulatesFromAutoAttacksAndSheltronConsumesFiftyOath()
    {
        var world = World();
        world.SetEncounter(world.Encounter with { InCombat = true });
        world.Advance(PaladinJobFacts.AutoAttackIntervalMs * 10);
        Assert.Equal(50, Oath(world));

        Assert.True(world.TryUseAction(PaladinActions.HolySheltronId, MemActionKind.Action,
            ResolvedActionTarget.ForObjectId(world.Player.ObjectId)).Succeeded, world.LastFailureReason);
        world.Advance(700);
        Assert.Equal(0, Oath(world));
        Assert.True(world.TryGetStatus(PaladinJobFacts.HolySheltronStatus, (uint)world.Player.ObjectId, out _));
    }

    [Theory]
    [InlineData(141u, 1ul, 2)]
    [InlineData(0u, 1ul, 0)]
    public void InterveneSpendsChargesOnlyDuringBurstOrNearCap(uint buff, ulong buffTarget, int expected)
    {
        var world = World();
        if (buff != 0)
            world.SetStatuses([new(buffTarget, buff, 23, 15_000, 1)]);
        else
            world.PutOnRecast(16461, 20_000);
        world.PutOnRecast(20, 0);
        world.PutOnRecast(PaladinActions.ImperatorId, 0);
        world.PutOnRecast(PaladinActions.ExpiacionId, 0);
        world.PutOnRecast(23, 0);

        var attempts = Run(world, 6_000);
        Assert.Equal(expected, attempts.Count(a => a.ActualId == 16461));
    }

    [Fact]
    public void TimelineFightEndDumpsGoringBladeAndIntervene()
    {
        var world = World();
        var player = world.Player.ObjectId;
        world.SetParty([new(2, 23, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)]);
        world.SetStatuses([new(player, PaladinJobFacts.GoringBladeReadyStatus, player, 20_000, 1)]);
        world.PutOnRecast(20, 0);
        world.PutOnRecast(PaladinActions.ImperatorId, 0);
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 200_000 });

        var schedule = new TimelineSchedule(
            lengthMs: 205_000,
            segments: [],
            dotBlacklist: [],
            targets: [],
            burstWindows: [new(240_000, 260_000, TimelineBurstMode.Allowed)]);

        var attempts = RunWithTimeline(world, schedule, 5_000, (scenario, elapsed) =>
            scenario.SetEncounter(scenario.Encounter with { CombatElapsedMs = 200_000 + elapsed }));

        Assert.Contains(attempts, a => a.ActualId == 3538);
        Assert.Equal(2, attempts.Count(a => a.ActualId == 16461));
    }

    [Fact]
    public void TimelineDowntimeDumpsExpiringProcsBeforeUntargetableWindow()
    {
        var world = World();
        var player = world.Player.ObjectId;
        world.SetParty([new(2, 23, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)]);
        world.SetStatuses([new(player, PaladinJobFacts.GoringBladeReadyStatus, player, 10_000, 1)]);
        world.PutOnRecast(20, 0);
        world.PutOnRecast(PaladinActions.ImperatorId, 0);
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 80_000 });

        var schedule = new TimelineSchedule(
            lengthMs: 200_000,
            segments: [new(84_000, 96_000, TimelineWindowFlags.Untargetable)],
            dotBlacklist: [],
            targets: [],
            burstWindows: [new(120_000, 140_000, TimelineBurstMode.Allowed)]);

        var attempts = RunWithTimeline(world, schedule, 4_000, (scenario, elapsed) =>
            scenario.SetEncounter(scenario.Encounter with { CombatElapsedMs = 80_000 + elapsed }));

        Assert.Equal(3538u, attempts.First(a => a.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CountdownPullIsOptInAndHonorsCancellation(bool enabled, bool cancelled)
    {
        var world = World();
        world.SetEncounter(world.Encounter with { CountdownRemainingMs = 4000, InCombat = false, CombatElapsedMs = null });
        var idleEnemy = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000);
        world.SetEntities([
            Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100),
            idleEnemy with { Snapshot = idleEnemy.Snapshot with { InCombat = false } }
        ]);
        var attempts = RunWithFrames(world, 4800, (scenario, elapsed) =>
        {
            if (cancelled && elapsed == 2000)
                scenario.SetEncounter(scenario.Encounter with { CountdownRemainingMs = null });
        }, ("countdown-pull", enabled));

        if (enabled && !cancelled)
        {
            var pull = Assert.Single(attempts, a => a.SubmittedAtMs < 4000);
            Assert.Equal(7384u, pull.ActualId);
            Assert.InRange(pull.SubmittedAtMs, 2500, 3999);
        }
        else
            Assert.DoesNotContain(attempts, a => a.SubmittedAtMs < 4000);
    }

    [Theory]
    [InlineData(100, 12f, 24u)]
    [InlineData(100, 4f, 7381u)]
    [InlineData(12, 4f, 7381u)]
    [InlineData(5, 2f, 9u)]
    public void AutoPullUsesAnAvailableWeaponSkillAtTheSelectedTrashMob(byte level, float distance, uint expected)
    {
        var world = AutoPullWorld(level, distance);

        Assert.Empty(Run(world, 1000));
        var attempt = Assert.Single(Run(world, 1000, ("auto-pull", true)));

        Assert.Equal(expected, attempt.ActualId);
        Assert.Equal(expected == 7381 ? world.Player.ObjectId : Enemy, attempt.TargetObjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoPullTagsNearbyPackAndLeavesIronWillToTheHost(bool autoTankStance)
    {
        var world = AutoPullWorld(distance: 4f);
        world.SetCurrentTarget(null);
        world.SetStatuses([]);

        var attempts = RunWithFrames(world, 1000, (_, _) =>
            App.Resolve<Configuration>().CombatRoutine.AutoTankStance = autoTankStance,
            ("auto-pull", true));

        Assert.Equal(7381u, attempts.First(attempt => attempt.ActionKind == ActionKind.Gcd).ActualId);
        if (autoTankStance)
        {
            Assert.Equal(28u, attempts[0].ActualId);
            Assert.Equal("host.action", Assert.Single(attempts, attempt => attempt.ActualId == 28).Source);
        }
        else
            Assert.DoesNotContain(attempts, attempt => attempt.ActualId == 28);
    }

    [Theory]
    [InlineData(true, true, 360_000, true)]
    [InlineData(true, true, 300_000, false)]
    [InlineData(false, true, 0, false)]
    [InlineData(true, false, 0, false)]
    public void PotionRequiresAnOptInConfiguredItemAndEvenMinuteBurst(bool enabled, bool configured, long elapsed, bool expected)
    {
        const uint itemId = 42_021;
        var world = World();
        world.SetEncounter(world.Encounter with { CombatElapsedMs = elapsed });
        if (configured)
        {
            world.SetPotionItemId(itemId);
            world.Declare(SimulatedActionSpec.Item(itemId, recastMs: 270_000, animationLockMs: 1100));
        }

        var attempts = Run(world, 6500, ("potion", enabled));
        if (expected)
        {
            var potion = Assert.Single(attempts, a => a.ActionKind == ActionKind.Potion);
            var fof = Assert.Single(attempts, a => a.ActualId == 20);
            Assert.Equal(itemId, potion.ActualId);
            Assert.True(potion.SubmittedAtMs > fof.SubmittedAtMs);
        }
        else
            Assert.DoesNotContain(attempts, a => a.ActionKind == ActionKind.Potion);
    }

    [Fact]
    public void DisablingFrameworkAoeKeepsPaladinOnSingleTargetInAPack()
    {
        var attempts = RunWithFrames(World(enemies: 4), 24_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<ICombatRoutineService>().IsAoeEnabled = false;
        });

        Assert.DoesNotContain(attempts, a => a.ActualId is 7381 or 16457 or 16458 or 23 or 25747 or 36921 or 16459 or 25748 or 25749 or 25750 or 36922);
        Assert.Contains(attempts, a => a.ActualId == 3539 && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == 3538 && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == 16460 && a.TargetObjectId == Enemy);
    }

    [Fact]
    public void OutsideMeleeUsesShieldLobAndHoldsIntervene()
    {
        var world = World(distance: 12);
        var attempts = Run(world, 5000);
        Assert.Contains(attempts, a => a.ActualId is 24 or 7384 && a.TargetObjectId == Enemy);
        Assert.DoesNotContain(attempts, a => a.ActualId is 9 or 16461);
    }

    [Fact]
    public void HostMitigationControlsPaladinSelfDefenseAndIronWillRemainsIndependent()
    {
        var world = World(hp: 10);
        world.SetGauge(new(JobGaugeKind.Paladin, 1, null) { Paladin = new(100) });
        var defaults = Run(world, 5000);
        Assert.DoesNotContain(defaults, a => a.ActualId is 30 or 28 or 25746 or 36920);

        var stanceWorld = World(hp: 10);
        var stanceOnly = RunWithFrames(stanceWorld, 5000, (_, _) =>
            App.Resolve<Configuration>().CombatRoutine.AutoTankStance = true);
        Assert.Single(stanceOnly, a => a.ActualId == 28 && a.TargetObjectId == stanceWorld.Player.ObjectId);
        Assert.DoesNotContain(stanceOnly, a => a.ActualId is 30 or 25746);

        var enabledWorld = World(hp: 10);
        enabledWorld.SetGauge(new(JobGaugeKind.Paladin, 1, null) { Paladin = new(100) });
        var enabled = RunWithFrames(enabledWorld, 5000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<Configuration>().CombatRoutine.AutoMitigation = true;
        });
        Assert.Single(enabled, a => a.ActualId == 30 && a.TargetObjectId == enabledWorld.Player.ObjectId);
        Assert.DoesNotContain(enabled, a => a.ActualId == 28);

        var midHpWorld = World(hp: 55);
        midHpWorld.SetGauge(new(JobGaugeKind.Paladin, 1, null) { Paladin = new(100) });
        var midHp = RunWithFrames(midHpWorld, 5000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<Configuration>().CombatRoutine.AutoMitigation = true;
        });
        Assert.Contains(midHp, a => a.ActualId == 25746);
    }

    [Theory]
    [InlineData(3, false, "reprisal")]
    [InlineData(12, false, "divine-veil")]
    [InlineData(3, true, null)]
    public void PartyMitigationRespectsRangeAndExistingCoverage(float distance, bool covered, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7535 or 3540);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.Paladin, IsDead = false, ObjectId = 1, Level = 100, PositionYalms = Vector3.Zero
                },
                Entities = new[] { Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 100_000).Snapshot },
                Statuses = covered ? new[] { new StatusSnapshot(Enemy, 1193, 11, 5000, 1) } : Array.Empty<StatusSnapshot>(),
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId, IsUnlocked = true, IsUsable = true
                }).ToArray()
            };
            var action = rotation.ResolveMitigation(frame, new MitigationRequest(Enemy, 1000, 2500), 1);
            Assert.Equal(expected, action?.ActionKey.Value);
            if (action is { } selected)
                Assert.Equal(ActionTarget.Self, selected.Target);
            return true;
        });
    }

    [Theory]
    [InlineData(true, true, 0u, 0, "sheltron")]
    [InlineData(false, true, 0u, 0, "rampart")]
    [InlineData(false, false, 0u, 0, "sentinel")]
    [InlineData(true, true, 1191u, 3_000, null)]
    [InlineData(true, true, 1191u, 500, "sheltron")]
    public void TankBusterDefensePrefersSheltronAndRespectsExistingCoverage(
        bool sheltronReady, bool rampartReady, uint statusId, long statusRemaining, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 3542 or 7531 or 17);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with { JobId = JobId.Paladin, IsDead = false, ObjectId = 1, Level = 100 },
                Statuses = statusId == 0 ? Array.Empty<StatusSnapshot>() : new[] { new StatusSnapshot(1, statusId, 1, statusRemaining, 1) },
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId switch { 3542 => 25746u, 17 => 36920u, _ => entry.CanonicalId },
                    IsUnlocked = true,
                    IsUsable = entry.CanonicalId switch { 3542 => sheltronReady, 7531 => rampartReady, _ => true }
                }).ToArray()
            };

            var action = rotation.ResolveTankBusterMitigation(frame, new MitigationRequest(Enemy, 1000, 2_500), 1);
            Assert.Equal(expected, action?.ActionKey.Value);
            if (action is { } selected)
                Assert.Equal(ActionTarget.Self, selected.Target);
            return true;
        });
    }

    [Fact]
    public void EarlyBossTankBusterOpensLongCooldownWithPreparationThenStacksSheltron()
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 3542 or 7531 or 17 or 22 or 30);
            var boss = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
            {
                IsBoss = true,
                IsDummy = false,
                InCombat = true
            };

            ActionStateSnapshot[] States(bool rampartReady) => entries.Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key,
                Availability = Availability.Available,
                CanonicalId = entry.CanonicalId,
                ResolvedId = entry.CanonicalId switch { 3542 => 25746u, 17 => 36920u, _ => entry.CanonicalId },
                IsUnlocked = true,
                IsUsable = entry.CanonicalId != 7531 || rampartReady
            }).ToArray();

            var baseFrame = default(CombatFrame) with
            {
                Player = default(PlayerSnapshot) with { JobId = JobId.Paladin, IsDead = false, ObjectId = 1, Level = 100 },
                Entities = new[] { boss },
                ActionStates = States(rampartReady: true)
            };

            var request = new MitigationRequest(Enemy, 1000, 4_500);

            var earlyRampart = rotation.ResolveTankBusterMitigation(baseFrame with { Header = new(500, 1, 1) }, request, 1);
            Assert.Equal("rampart", earlyRampart?.ActionKey.Value);
            Assert.True(earlyRampart?.IsPreparation);

            var earlySentinel = rotation.ResolveTankBusterMitigation(
                baseFrame with { Header = new(500, 1, 1), ActionStates = States(rampartReady: false) }, request, 1);
            Assert.Equal("sentinel", earlySentinel?.ActionKey.Value);
            Assert.True(earlySentinel?.IsPreparation);

            var waitWhileOutsideShortWindow = rotation.ResolveTankBusterMitigation(
                baseFrame with
                {
                    Header = new(1_500, 1, 1),
                    Statuses = new[] { new StatusSnapshot(1, PaladinJobFacts.RampartStatus, 1, 19_000, 1) }
                },
                request,
                1);
            Assert.Null(waitWhileOutsideShortWindow);

            var lateSheltron = rotation.ResolveTankBusterMitigation(
                baseFrame with
                {
                    Header = new(2_500, 1, 1),
                    Statuses = new[] { new StatusSnapshot(1, PaladinJobFacts.RampartStatus, 1, 18_000, 1) }
                },
                request,
                1);
            Assert.Equal("sheltron", lateSheltron?.ActionKey.Value);
            Assert.False(lateSheltron?.IsPreparation);
            return true;
        });
    }

    [Theory]
    [InlineData(100, 100, 4_000, false)]
    [InlineData(50, 60, 4_000, false)]
    [InlineData(100, 100, 2_000, true)]
    [InlineData(50, 35, 4_000, true)]
    public void PersonalDefenseHoldsSheltronForEarlyIncomingBossTankBuster(
        byte oath, uint hp, long castRemainingMs, bool expectSheltron)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var sheltron = Assert.Single(rotation.ActionCatalog.Entries, a => a.CanonicalId == 3542);
            var boss = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
            {
                IsBoss = true,
                IsDummy = false,
                InCombat = true,
                IsCasting = true,
                IsCastInterruptible = false,
                CastActionId = 1000,
                CastRemainingMs = castRemainingMs,
                CastTargetObjectId = 1
            };
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                AutoMitigationEnabled = true,
                Encounter = default(EncounterSnapshot) with { InCombat = true },
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.Paladin,
                    IsDead = false,
                    ObjectId = 1,
                    Level = 100,
                    CurrentHp = hp,
                    MaxHp = 100,
                    PositionYalms = Vector3.Zero
                },
                JobGauge = new JobGaugePayload(JobGaugeKind.Paladin, 1, null) { Paladin = new(oath) },
                Entities = new[] { boss },
                ActionStates = new[]
                {
                    default(ActionStateSnapshot) with
                    {
                        ActionKey = sheltron.Key,
                        Availability = Availability.Available,
                        CanonicalId = sheltron.CanonicalId,
                        ResolvedId = 25746u,
                        IsUnlocked = true,
                        IsUsable = true
                    }
                }
            };

            var ogcdKey = rotation.ResolverRegistrations.First(r => r.Lane == ResolverLane.Ogcd).Key;
            var result = rotation.Resolve(frame, ogcdKey, 1);
            if (expectSheltron)
            {
                Assert.Equal(ResolverOutcome.Execute, result.Outcome);
                Assert.Equal("sheltron", result.Intent.ActionKey.Value);
            }
            else
            {
                Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
            }
            return true;
        });
    }

    [Fact]
    public void HighSeverityRaidwideStacksReprisalWithPreparationAndDivineVeil()
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7535 or 3540);
            var baseFrame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.Paladin, IsDead = false, ObjectId = 1, Level = 100, PositionYalms = Vector3.Zero
                },
                Entities = new[] { Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(3f, 0, 0), 100_000).Snapshot },
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId, IsUnlocked = true, IsUsable = true
                }).ToArray()
            };
            var request = new MitigationRequest(Enemy, 1000, 2_500) { Severity = TimelineEventSeverity.High };

            var first = rotation.ResolveMitigation(baseFrame, request, 1);
            Assert.Equal("reprisal", first?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, first?.Target);
            Assert.True(first?.IsPreparation);

            var second = rotation.ResolveMitigation(
                baseFrame with { Statuses = new[] { new StatusSnapshot(Enemy, PaladinJobFacts.ReprisalStatus, 1, 5_000, 1) } },
                request,
                1);
            Assert.Equal("divine-veil", second?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, second?.Target);
            Assert.False(second?.IsPreparation);

            var covered = rotation.ResolveMitigation(
                baseFrame with
                {
                    Statuses = new[]
                    {
                        new StatusSnapshot(Enemy, PaladinJobFacts.ReprisalStatus, 1, 5_000, 1),
                        new StatusSnapshot(1, PaladinJobFacts.DivineVeilStatus, 1, 5_000, 1)
                    }
                },
                request,
                1);
            Assert.Null(covered);
            return true;
        });
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ShirkHotkeyTargetsOnlyAnAvailableCoTankInCombat(bool hasValidTank, bool inCombat)
    {
        const uint shirk = 7537;
        const ulong coTank = 30;
        var world = World();
        world.SetEncounter(world.Encounter with { InCombat = inCombat });
        var player = world.Player.ObjectId;
        PartyMemberSnapshot[] party =
        [
            Member(7, 31, JobId.Gunbreaker, JobRole.Tank, 4, targetable: hasValidTank),
            Member(1, player, JobId.Paladin, JobRole.Tank, 0),
            Member(2, 20, JobId.Bard, JobRole.RangedDps, 2),
            Member(3, 21, JobId.Warrior, JobRole.Tank, 3, dead: true),
            Member(4, 22, JobId.DarkKnight, JobRole.Tank, 40),
            Member(5, coTank, JobId.Warrior, JobRole.Tank, 6, targetable: hasValidTank),
        ];
        world.SetParty(party);
        world.SetEntities([
            Entity(player, CombatEntityCategory.PartyMember, Vector3.Zero, 100),
            Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000),
            .. party.Where(m => m.ObjectId != player).Select(m =>
            {
                var entity = Entity(m.ObjectId, CombatEntityCategory.PartyMember, m.PositionYalms!.Value, m.CurrentHp!.Value);
                return entity with { Snapshot = entity.Snapshot with { IsDead = m.IsDead, IsTargetable = m.IsTargetable } };
            }),
        ]);
        var input = new HeadlessHotkeyInput();

        InRotation(world, (host, _) =>
        {
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = true;
            Advance(1500);
            Assert.DoesNotContain(combat.Snapshot.Attempts, a => a.ActualId == shirk);

            input.ShirkPressed = true;
            Advance(4000);

            if (hasValidTank && inCombat)
            {
                var attempt = Assert.Single(combat.Snapshot.Attempts, a => a.ActualId == shirk);
                Assert.Equal(coTank, attempt.TargetObjectId);
                Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
            }
            else
            {
                Assert.DoesNotContain(combat.Snapshot.Attempts, a => a.ActualId == shirk);
            }
            Assert.Equal(Enemy, world.CurrentTargetObjectId);
            return true;

            void Advance(int duration)
            {
                for (var elapsed = 0; elapsed < duration; elapsed += 100)
                {
                    world.Advance(100);
                    host.MockFramework.TriggerFrame();
                    host.MockFramework.TriggerFrame();
                }
            }
        }, input);

        static PartyMemberSnapshot Member(byte slot, ulong id, JobId job, JobRole role, float distance,
            bool dead = false, bool targetable = true) =>
            new(slot, id, job, 100, dead ? 0u : 100u, 100, 10_000, 10_000, dead)
            {
                Role = role, PositionYalms = new Vector3(distance, 0, 0), HitboxRadiusYalms = 0.5f, IsTargetable = targetable,
            };
    }

    [Fact]
    public void PaladinOverlayPanesAndStandardCommandsAreDeclaredWithSpecs()
    {
        string[] expectedCommands =
        [
            "ShirkOtherTank",
            "mit.party.reprisal",
            "mit.party.divine_veil",
            "mit.party.passage_of_arms",
            "mit.self.rampart",
            "mit.self.sentinel",
            "mit.self.sheltron",
            "mit.self.bulwark",
            "mit.self.hallowed_ground",
            "mit.ally.intervention",
            "mit.ally.cover",
            "util.anti_kb"
        ];

        var result = InRotation(World(), (_, loaded) =>
        {
            var controlsPane = Assert.Single(loaded.Ui.Panes, p => p.Kind == OverlayPaneKind.Controls);
            var hotkeysPane = Assert.Single(loaded.Ui.Panes, p => p.Kind == OverlayPaneKind.Hotkeys);
            foreach (var cmd in expectedCommands)
            {
                var registered = Assert.Single(loaded.Rotation.NamedCommands, c => c.Name == cmd);
                Assert.NotNull(registered.Spec);
                Assert.False(string.IsNullOrWhiteSpace(registered.Spec!.Summary));
            }
            Assert.Contains("oath", JobCatalog.For(JobId.Paladin)!.Client.TimelineGaugeFields);
            return (controlsPane.ItemKeys.ToArray(), hotkeysPane.ItemKeys.ToArray());
        });

        Assert.Contains("auto-pull", result.Item1);
        Assert.Contains("countdown-pull", result.Item1);
        Assert.Contains("potion", result.Item1);
        Assert.Contains("host.combat.auto-mitigation", result.Item1);
        Assert.Contains("host.combat.burst", result.Item1);
        Assert.Contains("host.combat.aoe", result.Item1);
        Assert.Single(result.Item2);
    }

    private static byte StatusStacks(SimulatedCombatWorld world, uint statusId, ulong targetObjectId)
    {
        var buffer = new StatusSnapshot[64];
        Assert.True(world.TryCopyStatuses(buffer, out var count));
        for (var i = 0; i < count; i++)
        {
            if (buffer[i].StatusId == statusId && buffer[i].TargetObjectId == targetObjectId)
                return buffer[i].Stacks ?? 0;
        }
        return 0;
    }

    private static byte Oath(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        return Assert.IsType<PaladinGauge>(gauge.Paladin).Oath;
    }

    private static void Use(SimulatedCombatWorld world, uint actionId, bool self = false)
    {
        var target = ResolvedActionTarget.ForObjectId(self ? world.Player.ObjectId : Enemy);
        Assert.True(world.TryUseAction(actionId, MemActionKind.Action, target).Succeeded, world.LastFailureReason);
        world.Advance(2500);
    }

    private static SimulatedCombatWorld World(byte level = 100, int enemies = 1, float distance = 2.5f, uint hp = 100)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Paladin, Level = 100, Role = JobRole.Tank, CurrentHp = hp });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        var jobWorld = JobCatalog.For(JobId.Paladin)!.World;
        world.DeclareRange(jobWorld.ActionsForLevel(level));
        world.DeclareDamageModifiers(jobWorld.DamageModifiers.ToArray());
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        var hostiles = Enumerable.Range(0, enemies).Select(index =>
            Entity(Enemy + (ulong)index, CombatEntityCategory.Hostile, new Vector3(distance, 0, index - 1), 100_000));
        world.SetEntities([Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, hp), .. hostiles]);
        return world;
    }

    private static SimEntity Entity(ulong id, CombatEntityCategory category, Vector3 position, uint hp) =>
        new(new(id, (uint)id, category, position, 0.5f, 0, null, false, null, null, true,
            category == CombatEntityCategory.Hostile, false, true, hp, Math.Max(100, hp),
            10_000, 10_000, null, IsDummy: id == Enemy), $"Actor {id}");

    private static SimulatedCombatWorld AutoPullWorld(byte level = 100, float distance = 12f)
    {
        var world = World(level);
        world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null, IsDutyStarted = true, IsDungeon = true });
        world.SetEntities([
            Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100),
            IdlePullTarget(distance)
        ]);
        world.SetEnemyList([]);
        world.SetStatuses([new(world.Player.ObjectId, PaladinJobFacts.IronWillStatus, world.Player.ObjectId, 30_000, 1)]);
        return world;
    }

    private static SimEntity IdlePullTarget(float distance) => Trash(Enemy, distance);

    private static SimEntity Trash(ulong id, float distance, ulong? victim = null, bool boss = false)
    {
        var enemy = Entity(id, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 100_000);
        return enemy with
        {
            Snapshot = enemy.Snapshot with
            {
                IsBoss = boss,
                IsDummy = false,
                InCombat = victim.HasValue,
                CurrentTargetObjectId = victim
            }
        };
    }

    private static ActionAttempt[] Run(SimulatedCombatWorld world, int duration, params (string Key, bool Enabled)[] toggles) =>
        RunWithFrames(world, duration, null, toggles);

    private static ActionAttempt[] RunWithFrames(SimulatedCombatWorld world, int duration,
        Action<SimulatedCombatWorld, int>? beforeFrame, params (string Key, bool Enabled)[] toggles) =>
        RunWithTimeline(world, null, duration, beforeFrame, toggles);

    private static ActionAttempt[] RunWithTimeline(SimulatedCombatWorld world, TimelineSchedule? timeline, int duration,
        Action<SimulatedCombatWorld, int>? beforeFrame, params (string Key, bool Enabled)[] toggles) =>
        InRotation(world, (host, loaded) =>
        {
            var ui = loaded.Ui;
            foreach (var (key, enabled) in toggles)
                Assert.True(ui.SetControl(key, SettingValue.FromBool(enabled)));
            ui.PublishFrame();
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = true;

            for (var elapsed = 0; elapsed < duration; elapsed += 100)
            {
                world.Advance(100);
                beforeFrame?.Invoke(world, elapsed + 100);
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
            }
            Assert.Equal(0u, world.LastFailureActionId);
            Assert.DoesNotContain(combat.Snapshot.Attempts,
                attempt => attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            return combat.Snapshot.Attempts.Where(a => a.State is ActionAttemptState.Confirmed or ActionAttemptState.Submitted).ToArray();
        }, timeline: timeline);

    private static T InRotation<T>(SimulatedCombatWorld world, Func<MockDalamudHost, LoadedRotation, T> run,
        ICombatHotkeyInput? hotkeyInput = null, TimelineSchedule? timeline = null)
    {
        using var directory = new TemporaryDirectory();
        var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(hotkeyInput ?? new HeadlessHotkeyInput());
            if (timeline is not null)
            {
                for (var i = overrides.Count - 1; i >= 0; i--)
                {
                    if (overrides[i].ServiceType == typeof(ICombatTimeline))
                        overrides.RemoveAt(i);
                }

                overrides.AddSingleton<ICombatTimeline>(new StaticTimeline(timeline));
            }
        });
        try
        {
            var manager = App.Resolve<RotationManager>();
            InstallPaladinPackage(manager.AcrRootDirectory, "PaladinAI");
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey("AEAssist.ACR.PaladinAI::ai.pld"));
            App.Resolve<Configuration>().TargetSelector.Enabled = false;
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            host.MockFramework.TriggerFrame();
            return run(host, Assert.IsType<LoadedRotation>(manager.Snapshot.CurrentRotation));
        }
        finally
        {
            core.Dispose();
        }
    }

    private static void InstallPaladinPackage(string acrRootDirectory, string folder)
    {
        var sourceRoot = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", "PaladinAI");
        var entryPath = Path.Combine(sourceRoot, "PaladinAI.dll");
        if (!File.Exists(entryPath))
            throw new FileNotFoundException("Built PaladinAI package not found.", entryPath);

        var destination = Path.Combine(acrRootDirectory, folder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    /// <summary>测试用静态时间轴替身。</summary>
    private sealed class StaticTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }

    /// <summary>离线环境仅接收测试给出的按键。</summary>
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        private static readonly HashSet<int> ShirkKeys = [VirtualKeys.VK_T];

        public bool ShirkPressed { get; set; }

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, ShirkPressed ? ShirkKeys : NoKeys,
                Control: ShirkPressed, Shift: false, Alt: ShirkPressed);
    }
}
