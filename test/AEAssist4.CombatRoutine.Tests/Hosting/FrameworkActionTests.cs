using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 通过正式调度入口验证框架能在没有 ACR 时使用共通技能。
public sealed class FrameworkActionTests
{
    private const uint SecondWind = 7541;
    private const uint LucidDreaming = 7562;
    private const uint Peloton = 7557;
    private const uint PelotonStatus = 1199;
    private const uint HeadGraze = 7551;
    private const uint Interject = 7538;

    [Theory]
    [InlineData(JobId.Paladin, 28u, 79u, false)]
    [InlineData(JobId.Paladin, 28u, 79u, true)]
    [InlineData(JobId.Warrior, 48u, 91u, false)]
    [InlineData(JobId.Warrior, 48u, 91u, true)]
    [InlineData(JobId.DarkKnight, 3629u, 743u, false)]
    [InlineData(JobId.DarkKnight, 3629u, 743u, true)]
    [InlineData(JobId.Gunbreaker, 16142u, 1833u, false)]
    [InlineData(JobId.Gunbreaker, 16142u, 1833u, true)]
    [InlineData(JobId.Gladiator, 28u, 79u, false)]
    [InlineData(JobId.Marauder, 48u, 91u, false)]
    public void EnablesTankStanceInAndOutOfCombatWithoutARotation(JobId job, uint actionId, uint statusId, bool inCombat)
    {
        var world = TankStanceWorld(job, actionId, statusId, inCombat);
        var attempt = Assert.Single(Run(world, new() { IsEnabled = true, AutoTankStance = true }, frameCount: 45));

        Assert.Equal(actionId, attempt.ActualId);
        Assert.Equal(world.Player.ObjectId, attempt.TargetObjectId);
        Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        Assert.True(world.TryGetStatus(statusId, (uint)world.Player.ObjectId, out _));
    }

    [Fact]
    public void EnablesTankStanceDuringCountdownOnlyAfterCombatSchedulingIsEnabled()
    {
        var world = TankStanceWorld(JobId.Warrior, 48, 91, inCombat: false);
        world.SetEncounter(world.Encounter with { CountdownRemainingMs = 5000 });
        var settings = new CombatRoutineSettings { IsEnabled = false, AutoTankStance = true };

        var attempts = Run(world, settings, beforeFrame: (routine, index) =>
        {
            if (index == 2)
            {
                Assert.Equal(0, world.ActionRequests);
                routine.IsEnabled = true;
            }
        });

        Assert.Equal(48u, Assert.Single(attempts).ActualId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkipsTankStanceWhenStatusIsPresentOrButtonResolvesToCancellation(bool buttonIsCancellation)
    {
        var world = TankStanceWorld(JobId.Warrior, 48, 91, inCombat: true);
        if (buttonIsCancellation)
            world.Declare(SimulatedActionSpec.Ogcd(32066, canonicalId: 48, recastMs: 1000, rangeYalms: 0));

        Assert.Empty(Run(world, new() { IsEnabled = true, AutoTankStance = true }, beforeFrame: (_, _) =>
        {
            if (!buttonIsCancellation)
                world.SetStatuses([new(world.Player.ObjectId, 91, world.Player.ObjectId, 0, 0)]);
        }));
        Assert.Equal(0, world.ActionRequests);
    }

    [Theory]
    [InlineData(false, true, false, false, false, 100)]
    [InlineData(true, false, false, false, false, 100)]
    [InlineData(true, true, true, false, false, 100)]
    [InlineData(true, true, false, true, false, 100)]
    [InlineData(true, true, false, false, true, 100)]
    [InlineData(true, true, false, false, false, 9)]
    public void TankStanceRespectsTheTogglesAndActionSafetyGates(bool autoTankStance, bool schedulerEnabled, bool paused,
        bool stopped, bool pvp, byte level)
    {
        var world = TankStanceWorld(JobId.Warrior, 48, 91, inCombat: true);
        world.SetEncounter(world.Encounter with { IsPvp = pvp, IsLevelSynced = true, SyncedLevel = level });
        var attempts = Run(world, new() { IsEnabled = schedulerEnabled, AutoTankStance = autoTankStance },
            paused, beforeFrame: (routine, _) => routine.IsStopped = stopped);

        Assert.Empty(attempts);
        Assert.Equal(0, world.ActionRequests);
    }

    [Theory]
    [InlineData(JobRole.MeleeDps, 300u, 30, true, false, 100, true, false, false, true)]
    [InlineData(JobRole.RangedDps, 300u, null, true, false, 100, true, false, false, true)]
    [InlineData(JobRole.RangedDps, 301u, 30, true, false, 100, true, false, false, false)]
    [InlineData(JobRole.RangedDps, 100u, 0, true, false, 100, true, false, false, false)]
    [InlineData(JobRole.Tank, 100u, 30, true, false, 100, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, false, false, 100, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, true, 100, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 7, true, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 100, false, false, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 100, true, true, false, false)]
    [InlineData(JobRole.MeleeDps, 100u, 30, true, false, 100, true, false, true, false)]
    public void SchedulesSecondWindFromTheFrameworkWithoutARotation(
        JobRole role, uint hp, int? threshold, bool inCombat, bool pvp, byte syncedLevel,
        bool enabled, bool paused, bool cooldown, bool expected)
    {
        var world = new SimulatedCombatWorld();
        var job = role switch { JobRole.MeleeDps => JobId.Monk, JobRole.Tank => JobId.Warrior, _ => JobId.Bard };
        world.SetPlayer(world.Player with { Job = job, Role = role, Level = 100, CurrentHp = hp, MaxHp = 1_000 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player")]);
        world.SetCurrentTarget(null);
        world.SetEncounter(world.Encounter with { InCombat = inCombat, IsPvp = pvp, IsLevelSynced = true, SyncedLevel = syncedLevel });
        world.DeclareRange([SimulatedActionSpec.Ogcd(SecondWind, recastMs: 120_000, rangeYalms: 0) with { Level = 8 }]);
        if (cooldown)
            world.PutOnRecast(SecondWind, 0);

        var attempts = Run(world, new() { IsEnabled = enabled, SecondWindHpThresholdPercent = threshold }, paused);
        Assert.Equal(expected ? 1 : 0, world.ActionRequests);
        if (expected)
        {
            var attempt = Assert.Single(attempts);
            Assert.Equal(SecondWind, attempt.ActualId);
            Assert.Equal(world.Player.ObjectId, attempt.TargetObjectId);
            Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        }
    }

    [Theory]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 8000u, null, true, false, 100, true, false, false, false, true)]
    [InlineData(JobId.RedMage, JobRole.MagicDps, 4000u, 40, true, false, 100, true, false, false, false, true)]
    [InlineData(JobId.Sage, JobRole.Healer, 0u, 80, true, false, 100, true, false, false, false, true)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 8001u, 80, true, false, 100, true, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 10_000u, 100, true, false, 100, true, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 0, true, false, 100, true, false, false, false, false)]
    [InlineData(JobId.Paladin, JobRole.Tank, 1000u, 80, true, false, 100, true, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, false, false, 100, true, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, true, true, 100, true, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, true, false, 13, true, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, true, false, 100, false, false, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, true, false, 100, true, true, false, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, true, false, 100, true, false, true, false, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 1000u, 80, true, false, 100, true, false, false, true, false)]
    public void SchedulesLucidDreamingFromTheFrameworkWithoutARotation(JobId job, JobRole role, uint mp, int? threshold,
        bool inCombat, bool pvp, byte syncedLevel, bool enabled, bool paused, bool cooldown, bool statusActive, bool expected)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { Job = job, Role = role, Level = 100, CurrentMp = mp, MaxMp = 10_000 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player")]);
        world.SetCurrentTarget(null);
        world.SetEncounter(world.Encounter with { InCombat = inCombat, IsPvp = pvp, IsLevelSynced = true, SyncedLevel = syncedLevel });
        world.Declare(SimulatedActionSpec.Ogcd(LucidDreaming, recastMs: 60_000, rangeYalms: 0) with { Level = 14 });
        if (cooldown)
            world.PutOnRecast(LucidDreaming, 0);
        if (statusActive)
            world.SetStatuses([new(world.Player.ObjectId, 1204, world.Player.ObjectId, 8000, 1)]);

        var attempts = Run(world, new() { IsEnabled = enabled, LucidDreamingMpThresholdPercent = threshold }, paused);
        Assert.Equal(expected ? 1 : 0, world.ActionRequests);
        if (expected)
        {
            var attempt = Assert.Single(attempts);
            Assert.Equal(LucidDreaming, attempt.ActualId);
            Assert.Equal("host.action.lucid-dreaming", attempt.ActionKey.Value);
            Assert.Equal(world.Player.ObjectId, attempt.TargetObjectId);
            Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        }
    }

    [Theory]
    [InlineData(true, true, false, false, 20, JobRole.RangedDps, false, null, false, true)]
    [InlineData(false, true, false, false, 20, JobRole.RangedDps, false, null, false, false)]
    [InlineData(true, false, false, false, 20, JobRole.RangedDps, false, null, false, false)]
    [InlineData(true, true, true, false, 20, JobRole.RangedDps, false, null, false, false)]
    [InlineData(true, true, null, false, 20, JobRole.RangedDps, false, null, false, false)]
    [InlineData(true, true, false, true, 20, JobRole.RangedDps, false, null, false, false)]
    [InlineData(true, true, false, false, 19, JobRole.RangedDps, false, null, false, false)]
    [InlineData(true, true, false, false, 20, JobRole.Tank, false, null, false, false)]
    [InlineData(true, true, false, false, 20, JobRole.RangedDps, true, null, false, false)]
    [InlineData(true, true, false, false, 20, JobRole.RangedDps, false, 0L, false, false)]
    [InlineData(true, true, false, false, 20, JobRole.RangedDps, false, null, true, false)]
    public void UsesPelotonWhileMovingOutsideCombatWithoutARotation(bool autoPeloton, bool moving, bool? inCombat,
        bool pvp, byte syncedLevel, JobRole role, bool statusActive, long? countdown, bool paused, bool expected)
    {
        var world = new SimulatedCombatWorld();
        var job = role == JobRole.RangedDps ? JobId.Bard : JobId.Warrior;
        world.SetPlayer(world.Player with { Job = job, Role = role, IsMoving = moving, Level = 100 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player")]);
        world.SetCurrentTarget(null);
        world.SetEncounter(world.Encounter with
        {
            InCombat = inCombat, IsPvp = pvp, IsLevelSynced = true,
            SyncedLevel = syncedLevel, CountdownRemainingMs = countdown
        });
        world.Declare(SimulatedActionSpec.Ogcd(Peloton, recastMs: 5_000, rangeYalms: 0) with
        {
            Level = 20,
            AppliedStatuses = [new(PelotonStatus, 30_000, Side: SimulatedStatusSide.Self)]
        });
        if (statusActive)
            world.SetStatuses([new(world.Player.ObjectId, PelotonStatus, 21, 30_000, 1)]);

        var attempts = Run(world, new() { IsEnabled = true, AutoPeloton = autoPeloton }, paused, frameCount: 70);

        Assert.Equal(expected ? 1 : 0, world.ActionRequests);
        if (expected)
        {
            var attempt = Assert.Single(attempts);
            Assert.Equal(Peloton, attempt.ActualId);
            Assert.Equal("host.action.peloton", attempt.ActionKey.Value);
            Assert.Equal(world.Player.ObjectId, attempt.TargetObjectId);
            Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        }
        else
            Assert.Empty(attempts);
    }

    [Theory]
    [InlineData(JobId.Machinist, JobRole.RangedDps, 24, true, false, HeadGraze, "host.action.head-graze")]
    [InlineData(JobId.Warrior, JobRole.Tank, 18, false, true, Interject, "host.action.interject")]
    public void UsesTheRoleInterruptOnTheCurrentTargetWithoutARotation(JobId job, JobRole role, byte syncedLevel,
        bool autoHeadGraze, bool autoInterject, uint expectedAction, string expectedKey)
    {
        var world = InterruptWorld(CastingEnemy(20, 1_200));
        world.SetPlayer(world.Player with { Job = job, Role = role });
        world.SetEncounter(world.Encounter with { SyncedLevel = syncedLevel });
        world.SetCurrentTarget(20);

        var attempt = Assert.Single(Run(world, new()
        {
            IsEnabled = true, AutoHeadGraze = autoHeadGraze, AutoInterject = autoInterject
        }));

        Assert.Equal(expectedAction, attempt.ActualId);
        Assert.Equal(expectedKey, attempt.ActionKey.Value);
        Assert.Equal(20UL, attempt.TargetObjectId);
        Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        Assert.Equal(1, world.ActionRequests);
    }

    [Theory]
    [InlineData(false, true, false, 24, true, false, true, true, 1_200L)]
    [InlineData(true, false, false, 24, true, false, true, true, 1_200L)]
    [InlineData(true, true, true, 24, true, false, true, true, 1_200L)]
    [InlineData(true, true, false, 23, true, false, true, true, 1_200L)]
    [InlineData(true, true, false, 24, false, false, true, true, 1_200L)]
    [InlineData(true, true, false, 24, true, true, true, true, 1_200L)]
    [InlineData(true, true, false, 24, true, false, false, true, 1_200L)]
    [InlineData(true, true, false, 24, true, false, true, false, 1_200L)]
    [InlineData(true, true, false, 24, true, false, true, null, 1_200L)]
    [InlineData(true, true, false, 24, true, false, true, true, 0L)]
    public void SkipsInterruptWhenTheActionOrCastIsIneligible(bool autoHeadGraze, bool enabled, bool paused,
        byte syncedLevel, bool inCombat, bool pvp, bool ready, bool? interruptible, long remainingMs)
    {
        var enemy = CastingEnemy(20, remainingMs);
        var world = InterruptWorld(enemy with { Snapshot = enemy.Snapshot with { IsCastInterruptible = interruptible } });
        world.SetCurrentTarget(20);
        world.SetEncounter(world.Encounter with { InCombat = inCombat, IsPvp = pvp, SyncedLevel = syncedLevel });
        if (!ready)
            world.PutOnRecast(HeadGraze, 0);

        Assert.Empty(Run(world, new() { IsEnabled = enabled, AutoHeadGraze = autoHeadGraze, AutoInterject = true }, paused));
        Assert.Equal(0, world.ActionRequests);
    }

    [Fact]
    public void InterruptsTheEarliestReachableEngagedEnemyWithoutSwitchingTargets()
    {
        var world = InterruptWorld(CastingEnemy(20, 400, distance: 30), CastingEnemy(21, 600),
            CastingEnemy(22, 800), CastingEnemy(23, 1_200), CastingEnemy(24, 2_000));
        world.SetCurrentTarget(20);
        world.SetEnemyList([21, 23, 24]);
        world.DeclareLineOfSightBlocked(21, true);

        var attempt = Assert.Single(Run(world, new() { IsEnabled = true, AutoHeadGraze = true }));

        Assert.Equal(HeadGraze, attempt.ActualId);
        Assert.Equal(23UL, attempt.TargetObjectId);
        Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        Assert.Equal(20UL, world.CurrentTargetObjectId);
    }

    [Theory]
    [InlineData(JobId.Conjurer, 125u, 167u)]
    [InlineData(JobId.WhiteMage, 125u, 167u)]
    [InlineData(JobId.Arcanist, 173u, 167u)]
    [InlineData(JobId.Scholar, 173u, 167u)]
    [InlineData(JobId.Summoner, 173u, 167u)]
    [InlineData(JobId.Astrologian, 3603u, 167u)]
    [InlineData(JobId.Sage, 24287u, 167u)]
    [InlineData(JobId.RedMage, 7523u, 1249u)]
    public void RaisesOutOfCombatWithoutARotationOrEnemyTarget(JobId job, uint raise, uint instantStatus)
    {
        var world = RaiseWorld(job, raise, instantStatus);
        world.SetEncounter(world.Encounter with { InCombat = false });
        var player = world.Player.ObjectId;
        world.SetStatuses([new(player, instantStatus, player, 10_000, 1)]);

        var attempt = Assert.Single(Run(world, new() { IsEnabled = true }));
        Assert.Equal(raise, attempt.ActualId);
        Assert.Equal(21UL, attempt.TargetObjectId);
        Assert.Equal(ActionLane.Gcd, attempt.Lane);
        Assert.Equal("host.action.raise", attempt.ActionKey.Value);
        Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
        Assert.Null(world.CurrentTargetObjectId);
    }

    [Theory]
    [InlineData(false, true, false, false, true, 100u, false)]
    [InlineData(true, false, false, false, true, 100u, true)]
    [InlineData(true, true, true, false, true, 100u, false)]
    [InlineData(true, true, false, true, true, 100u, false)]
    [InlineData(true, true, false, false, false, 100u, false)]
    [InlineData(true, true, false, false, true, 50u, false)]
    [InlineData(true, true, false, false, true, 100u, true)]
    public void HardcastRequiresPermissionAndStableHp(
        bool enabled, bool inCombat, bool pvp, bool paused, bool hardcast, uint hp, bool expected)
    {
        var world = RaiseWorld(JobId.Scholar, 173, 167);
        world.SetPlayer(world.Player with { CurrentHp = hp });
        world.SetEncounter(world.Encounter with { InCombat = inCombat, IsPvp = pvp });
        var attempts = Run(world, new() { IsEnabled = true, AutoRaise = enabled, AllowHardcastRaise = hardcast }, paused);
        if (expected)
        {
            var attempt = Assert.Single(attempts);
            Assert.Equal(173u, attempt.ActualId);
            Assert.True(attempt.DeadlineMs - attempt.SubmittedAtMs > 8000);
        }
        else
        {
            Assert.Empty(attempts);
            Assert.Equal(0, world.ActionRequests);
        }
    }

    [Fact]
    public void SkipsUnreachableAndAlreadyRaisedPartyMembers()
    {
        var world = RaiseWorld(JobId.Sage, 24287, 167);
        var player = world.Player.ObjectId;
        world.SetStatuses([new(player, 167, player, 10_000, 1), new(21, 148, 22, 10_000, 1)]);
        world.DeclareLineOfSightBlocked(20, true);

        Assert.Equal(22UL, Assert.Single(Run(world, new() { IsEnabled = true })).TargetObjectId);
    }

    [Theory]
    [InlineData(RaiseTargetScope.PartyOnly, JobRole.Healer, 20UL)]
    [InlineData(RaiseTargetScope.PartyAndAlliance, JobRole.Healer, 31UL)]
    [InlineData(RaiseTargetScope.AllPlayers, JobRole.Healer, 31UL)]
    [InlineData(RaiseTargetScope.PartyAndAlliance, JobRole.Tank, 20UL)]
    [InlineData(RaiseTargetScope.AllPlayers, JobRole.Tank, 30UL)]
    [InlineData((RaiseTargetScope)100, JobRole.Healer, 20UL)]
    public void SelectsTheConfiguredScopeAndPreservesRolePriority(
        RaiseTargetScope scope, JobRole allianceRole, ulong expectedTarget)
    {
        var world = RaiseWorld(JobId.Sage, 24287, 167,
            OtherPlayer(30, JobRole.Healer),
            OtherPlayer(31, allianceRole, alliance: true));
        var player = world.Player.ObjectId;
        world.SetStatuses([new(player, 167, player, 10_000, 1), new(21, 148, 22, 10_000, 1)]);

        var attempt = Assert.Single(Run(world, new() { IsEnabled = true, RaiseScope = scope }));
        Assert.Equal(expectedTarget, attempt.TargetObjectId);
        Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
    }

    [Theory]
    [InlineData(RaiseTargetScope.PartyOnly, false)]
    [InlineData(RaiseTargetScope.PartyAndAlliance, false)]
    [InlineData(RaiseTargetScope.AllPlayers, true)]
    public void AllPlayersCanRaiseAnUngroupedPlayerButSkipsNpcAndHostileTargets(RaiseTargetScope scope, bool expected)
    {
        var world = RaiseWorld(JobId.Sage, 24287, 167);
        var player = world.Player.ObjectId;
        Assert.True(world.TryReadLiveEntity(player, out var self));
        var outsider = OtherPlayer(30, JobRole.MagicDps);
        var npc = OtherPlayer(29, JobRole.Healer);
        var hostile = OtherPlayer(28, JobRole.Healer);
        world.SetParty([]);
        world.SetEntities([new(self, "Player"), npc with { Snapshot = npc.Snapshot with { IsPlayerCharacter = false } },
            hostile with { Snapshot = hostile.Snapshot with { IsHostile = true } }, outsider]);
        world.SetStatuses([new(player, 167, player, 10_000, 1)]);

        var attempts = Run(world, new() { IsEnabled = true, RaiseScope = scope });
        if (expected)
            Assert.Equal(30UL, Assert.Single(attempts).TargetObjectId);
        else
            Assert.Empty(attempts);
    }

    private static SimEntity CastingEnemy(ulong id, long remainingMs, float distance = 2) =>
        new(new(id, (uint)id, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 0.5f, 0,
            null, true, 100, remainingMs, true, true, false, true, 100, 100, null, null, null)
        {
            IsCastInterruptible = true
        }, "Casting enemy");

    private static SimulatedCombatWorld InterruptWorld(params SimEntity[] enemies)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { Job = JobId.Machinist, Role = JobRole.RangedDps, Level = 100 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player"), .. enemies]);
        world.SetEncounter(world.Encounter with { InCombat = true, IsPvp = false, IsLevelSynced = true, SyncedLevel = 100 });
        world.DeclareRange([
            SimulatedActionSpec.Ogcd(HeadGraze, recastMs: 30_000, rangeYalms: 25) with { Level = 24 },
            SimulatedActionSpec.Ogcd(Interject, recastMs: 30_000, rangeYalms: 3) with { Level = 18 }
        ]);
        return world;
    }

    private static SimEntity OtherPlayer(ulong id, JobRole role, bool alliance = false) =>
        new(new(id, (uint)id, CombatEntityCategory.Friendly, new Vector3(5, 0, 0), 0.5f, 0,
            null, false, null, null, true, false, true, true, 0, 100, 0, 10_000, null)
        {
            IsPlayerCharacter = true, IsAllianceMember = alliance, Role = role
        }, "Other player");

    private static SimulatedCombatWorld RaiseWorld(JobId job, uint raise, uint instantStatus, params SimEntity[] extraPlayers)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { Job = job, Level = 100, CurrentHp = 100, MaxHp = 100 });
        world.SetCurrentTarget(null);
        var tank = DeadMember(20, 2, JobRole.Tank);
        var healer = DeadMember(21, 3, JobRole.Healer);
        var damage = DeadMember(22, 4, JobRole.MagicDps);
        world.SetParty([tank, healer, damage]);
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        Assert.True(world.TryReadLiveEntity(tank.ObjectId, out var tankEntity));
        Assert.True(world.TryReadLiveEntity(healer.ObjectId, out var healerEntity));
        Assert.True(world.TryReadLiveEntity(damage.ObjectId, out var dpsEntity));
        world.SetEntities([new(player, "Player"), new(tankEntity, "Tank"), new(healerEntity, "Healer"), new(dpsEntity, "Dps"), .. extraPlayers]);
        world.DeclareRange([SimulatedActionSpec.Gcd(raise, rangeYalms: 30, castMs: 8000) with
        {
            Level = 12, ResourceCost = 2400, RequiresDeadPlayer = true, InstantCastStatus = instantStatus,
            AppliedStatuses = [new(148, 10_000)]
        }]);
        return world;

        static PartyMemberSnapshot DeadMember(ulong id, byte slot, JobRole role) =>
            new(slot, id, null, 100, 0, 100, 0, 10_000, true)
            {
                Role = role, PositionYalms = new Vector3(slot, 0, 0), HitboxRadiusYalms = 0.5f, IsTargetable = true
            };
    }

    private static SimulatedCombatWorld TankStanceWorld(JobId job, uint actionId, uint statusId, bool inCombat)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { Job = job, Role = JobRole.Tank, Level = 100 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player")]);
        world.SetCurrentTarget(null);
        world.SetEncounter(world.Encounter with { InCombat = inCombat, IsPvp = false });
        world.Declare(SimulatedActionSpec.Ogcd(actionId, recastMs: 2000, rangeYalms: 0) with
        {
            Level = 10,
            AppliedStatuses = [new(statusId, 60_000, Side: SimulatedStatusSide.Self)]
        });
        return world;
    }

    private static ActionAttempt[] Run(SimulatedCombatWorld world, CombatRoutineSettings settings, bool paused = false,
        int frameCount = 10, Action<CombatRoutineService, int>? beforeFrame = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(world));
        ServiceRegistrar.Register(services);
        SimulatorEnvironment.Apply(services, world);
        services.AddSingleton(new Configuration
        {
            Probe = new ProbeSettings { Enabled = false },
            CombatRoutine = settings,
        });
        using var provider = services.BuildServiceProvider();
        var routine = provider.GetRequiredService<CombatRoutineService>();
        routine.IsPaused = paused;
        var hotkeys = provider.GetRequiredService<CombatRoutineHotkeys>();
        var timeline = provider.GetRequiredService<TimelineInterpreter>();
        var dispatcher = provider.GetRequiredService<IBindingDispatcher>();
        for (var frame = 0; frame < frameCount; frame++)
        {
            world.Advance(100);
            beforeFrame?.Invoke(routine, frame);
            routine.ProcessFrame(hotkeys, timeline, dispatcher);
        }

        Assert.Null(routine.Snapshot.CurrentRotationKey);
        return routine.Snapshot.Attempts.ToArray();
    }
}
