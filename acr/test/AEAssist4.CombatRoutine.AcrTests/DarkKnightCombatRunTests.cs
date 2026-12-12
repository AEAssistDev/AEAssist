using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.NativeActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过宿主加载暗黑骑士包并验证循环、暗血/魔力/暗黑资源、血乱连击、减伤和目标选择。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class DarkKnightCombatRunTests
{
    private const ulong Enemy = 10;
    private const string PackageFolder = "DarkKnightAI";
    private const string RotationKey = "AEAssist.ACR.DarkKnightAI::ai.drk";

    private const uint HardSlashId = 3617;
    private const uint SyphonStrikeId = 3623;
    private const uint SouleaterId = 3632;
    private const uint UnmendId = 3624;
    private const uint UnleashId = 3621;
    private const uint StalwartSoulId = 16468;
    private const uint BloodspillerId = 7392;
    private const uint QuietusId = 7391;
    private const uint ScarletDeliriumId = 36928;
    private const uint ComeuppanceId = 36929;
    private const uint TorcleaverId = 36930;
    private const uint ImpalementId = 36931;
    private const uint DisesteemId = 36932;
    private const uint BloodWeaponId = 3625;
    private const uint DeliriumId = 7390;
    private const uint EdgeOfShadowId = 16470;
    private const uint FloodOfShadowId = 16469;
    private const uint SaltedEarthId = 3639;
    private const uint SaltAndDarknessId = 25755;
    private const uint AbyssalDrainId = 3641;
    private const uint CarveAndSpitId = 3643;
    private const uint LivingShadowId = 16472;
    private const uint ShadowbringerId = 25757;
    private const uint ShadowedVigilId = 36927;
    private const uint TheBlackestNightId = 7393;
    private const uint OblationId = 25754;
    private const uint RampartId = 7531;
    private const uint LivingDeadId = 3638;
    private const uint GritId = 3629;
    private const uint ProvokeId = 7533;
    private const uint ShirkId = 7537;

    private const uint GritStatus = 743;
    private const uint Delirium1972Status = 1972;
    private const uint Delirium3836Status = 3836;
    private const uint ScornStatus = 3837;
    private const uint DarkMindStatus = 746;
    private const uint TheBlackestNightStatus = 1178;
    private const uint RampartStatus = 1191;
    private const uint ReprisalStatus = 1193;
    private const uint OblationStatus = 2682;

    private static string BuiltDarkKnightDir =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    private static void InstallDarkKnightPackageInto(string acrRootDirectory)
    {
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(BuiltDarkKnightDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(BuiltDarkKnightDir, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    [Fact]
    public void FactsHashMatchesComputeFactsHash()
    {
        var pack = JobCatalog.For(JobId.DarkKnight)!;
        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.DarkKnight.DarkKnightJobFacts")!;
        var compute = factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!;
        var expected = Assert.IsType<string>(compute.Invoke(null, null));
        Assert.True(string.Equals(expected, pack.FactsHash, StringComparison.Ordinal),
            $"FactsHash mismatch. Expected: {expected}, Actual: {pack.FactsHash}");
    }

    [Theory]
    [InlineData(5, new[] { HardSlashId, SyphonStrikeId, HardSlashId }, null)]
    [InlineData(35, new[] { HardSlashId, SyphonStrikeId, SouleaterId }, BloodWeaponId)]
    [InlineData(68, new[] { HardSlashId, BloodspillerId, BloodspillerId, BloodspillerId }, DeliriumId)]
    [InlineData(100, new[] { HardSlashId, DisesteemId, ScarletDeliriumId, ComeuppanceId, TorcleaverId }, DeliriumId)]
    public void LevelSyncChoosesAvailableComboAndBurstActions(byte level, uint[] expected, uint? expectedBurst)
    {
        var attempts = Run(World(level), 13_000);
        var weaponSkills = attempts.Where(a => a.ActionKind == ActionKind.Gcd);
        Assert.Equal(expected, weaponSkills.Take(expected.Length).Select(a => a.ActualId));
        var burstActions = attempts.Where(a => a.ActualId is BloodWeaponId or DeliriumId).Select(a => a.ActualId);
        Assert.Equal(expectedBurst is { } burst ? new[] { burst } : Array.Empty<uint>(), burstActions);
    }

    [Theory]
    [InlineData(30, 2.5f, 16466u)]
    [InlineData(39, 8f, 16466u)]
    [InlineData(40, 2.5f, 16467u)]
    [InlineData(100, 8f, FloodOfShadowId)]
    public void DarksideUsesFloodWhenEdgeIsLockedOrOutOfReach(byte level, float distance, uint expected)
    {
        var world = World(level, distance: distance);
        var attempts = Run(world, 4_000);
        Assert.Contains(attempts, a => a.ActualId == expected && a.TargetObjectId == Enemy);
        Assert.True(DarksideMs(world) > 0);
    }

    [Theory]
    [InlineData(39, HardSlashId)]
    [InlineData(40, UnleashId)]
    [InlineData(93, UnleashId)]
    [InlineData(94, HardSlashId)]
    public void TwoTargetComboTracksStalwartSoulAndMeleeMastery(byte level, uint firstGcd)
    {
        var attempts = Run(World(level, enemies: 2), 2_000);
        Assert.Equal(firstGcd, Assert.Single(attempts, a => a.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Theory]
    [InlineData(56, AbyssalDrainId)]
    [InlineData(60, CarveAndSpitId)]
    public void SingleTargetUsesDrainUntilCarveIsLearned(byte level, uint expected)
    {
        var attempts = Run(World(level), 10_000);
        Assert.Equal(expected, Assert.Single(attempts, a => a.ActualId is AbyssalDrainId or CarveAndSpitId).ActualId);
    }

    [Fact]
    public void BurstUsesDeliriumThreeStepDisesteemShadowbringerAndSaltedEarth()
    {
        var world = World();
        var attempts = Run(world, 28_000);

        Assert.Single(attempts, a => a.ActualId == LivingShadowId);
        Assert.Single(attempts, a => a.ActualId == DeliriumId);
        Assert.Single(attempts, a => a.ActualId == SaltedEarthId);
        Assert.Single(attempts, a => a.ActualId == SaltAndDarknessId);
        Assert.Single(attempts, a => a.ActualId == CarveAndSpitId);

        var scarlet = Assert.Single(attempts, a => a.ActualId == ScarletDeliriumId && a.TargetObjectId == Enemy);
        var comeuppance = Assert.Single(attempts, a => a.ActualId == ComeuppanceId && a.TargetObjectId == Enemy);
        var torcleaver = Assert.Single(attempts, a => a.ActualId == TorcleaverId && a.TargetObjectId == Enemy);
        Assert.True(scarlet.SubmittedAtMs < comeuppance.SubmittedAtMs && comeuppance.SubmittedAtMs < torcleaver.SubmittedAtMs);

        var disesteem = Assert.Single(attempts, a => a.ActualId == DisesteemId && a.TargetObjectId == Enemy);
        var livingShadow = Assert.Single(attempts, a => a.ActualId == LivingShadowId);
        Assert.True(disesteem.SubmittedAtMs > livingShadow.SubmittedAtMs);
        Assert.Contains(attempts, a => a.ActualId == EdgeOfShadowId);
    }

    [Theory]
    [InlineData(70, SouleaterId)]
    [InlineData(90, BloodspillerId)]
    public void BloodSpenderWaitsUntilNextComboWouldOverflow(byte blood, uint thirdGcd)
    {
        var world = World();
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(blood, false, 30_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        world.PutOnRecast(DeliriumId, 0);
        world.PutOnRecast(LivingShadowId, 0);

        var gcds = Run(world, 6500).Where(a => a.ActionKind == ActionKind.Gcd);
        Assert.Equal(new[] { HardSlashId, SyphonStrikeId, thirdGcd }, gcds.Select(a => a.ActualId));
    }

    [Theory]
    [InlineData(141u, 1ul, 2)]
    [InlineData(3849u, Enemy, 2)]
    [InlineData(3849u, Enemy + 1, 1)]
    [InlineData(0u, 1ul, 1)]
    public void ShadowbringerSpendsAllChargesOnlyDuringAnApplicablePartyBuff(uint buff, ulong buffTarget, int expected)
    {
        var world = World();
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(0, false, 45_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        if (buff != 0)
            world.SetStatuses([new(buffTarget, buff, 23, 15_000, 1)]);
        world.PutOnRecast(DeliriumId, 0);
        world.PutOnRecast(LivingShadowId, 0);
        world.PutOnRecast(SaltedEarthId, 0);
        world.PutOnRecast(CarveAndSpitId, 0);

        var attempts = Run(world, 10_000);
        Assert.Equal(expected, attempts.Count(a => a.ActualId == ShadowbringerId));
    }

    [Fact]
    public void TimelineBurstWindowHoldsShadowbringerAndDumpsChargesInsideShiftedWindow()
    {
        var world = World();
        world.SetParty([new(2, 23, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)]);
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(50, false, 45_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        world.PutOnRecast(DeliriumId, 0);
        world.PutOnRecast(LivingShadowId, 0);
        world.PutOnRecast(SaltedEarthId, 0);
        world.PutOnRecast(CarveAndSpitId, 0);
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 135_000 });

        var schedule = new TimelineSchedule(
            lengthMs: 200_000,
            segments: [],
            dotBlacklist: [],
            targets: [],
            burstWindows: [new(140_000, 160_000, TimelineBurstMode.Allowed)]);

        var attempts = RunWithTimeline(world, schedule, 12_000, (scenario, elapsed) =>
            scenario.SetEncounter(scenario.Encounter with { CombatElapsedMs = 135_000 + elapsed }));

        var bloodspiller = Assert.Single(attempts, a => a.ActualId == BloodspillerId);
        Assert.True(bloodspiller.SubmittedAtMs >= 5_000);
        var shadowbringers = attempts.Where(a => a.ActualId == ShadowbringerId).ToArray();
        Assert.Equal(2, shadowbringers.Length);
        Assert.All(shadowbringers, a => Assert.True(a.SubmittedAtMs >= 5_000));
    }

    [Fact]
    public void TimelineFightEndDumpsPooledResources()
    {
        var world = World();
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(50, false, 30_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        world.SetParty([new(2, 23, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)]);
        world.PutOnRecast(DeliriumId, 0);
        world.PutOnRecast(LivingShadowId, 0);
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 200_000 });

        var schedule = new TimelineSchedule(
            lengthMs: 206_500,
            segments: [],
            dotBlacklist: [],
            targets: [],
            burstWindows: [new(240_000, 260_000, TimelineBurstMode.Allowed)]);

        var attempts = RunWithTimeline(world, schedule, 6_500, (scenario, elapsed) =>
            scenario.SetEncounter(scenario.Encounter with { CombatElapsedMs = 200_000 + elapsed }));

        Assert.Contains(attempts, a => a.ActualId == BloodspillerId);
        Assert.Equal(2, attempts.Count(a => a.ActualId == ShadowbringerId));
        Assert.Contains(attempts, a => a.ActualId == EdgeOfShadowId);
    }

    [Fact]
    public void TimelineDowntimeDumpsExpiringScornWhileHoldingBlood()
    {
        var world = World();
        var player = world.Player.ObjectId;
        world.SetParty([new(2, 23, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)]);
        world.SetStatuses([new(player, ScornStatus, player, 10_000, 1)]);
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(50, false, 30_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        world.PutOnRecast(DeliriumId, 0);
        world.PutOnRecast(LivingShadowId, 0);
        world.SetEncounter(world.Encounter with { CombatElapsedMs = 80_000 });

        var schedule = new TimelineSchedule(
            lengthMs: 200_000,
            segments: [new(84_000, 96_000, TimelineWindowFlags.Untargetable)],
            dotBlacklist: [],
            targets: [],
            burstWindows: [new(120_000, 140_000, TimelineBurstMode.Allowed)]);

        var attempts = RunWithTimeline(world, schedule, 4_000, (scenario, elapsed) =>
            scenario.SetEncounter(scenario.Encounter with { CombatElapsedMs = 80_000 + elapsed }));

        Assert.Equal(DisesteemId, attempts.First(a => a.ActionKind == ActionKind.Gcd).ActualId);
        Assert.DoesNotContain(attempts, a => a.ActualId == BloodspillerId);
    }

    [Fact]
    public void DarkArtsTriggersEdgeOfShadowAndRefundsMpInSimulation()
    {
        var world = World();
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(0, true, 30_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        world.PutOnRecast(DeliriumId, 0);
        world.PutOnRecast(LivingShadowId, 0);
        world.PutOnRecast(SaltedEarthId, 0);
        world.PutOnRecast(CarveAndSpitId, 0);
        world.PutOnRecast(ShadowbringerId, 0);

        var attempts = Run(world, 3_000);
        Assert.Contains(attempts, a => a.ActualId == EdgeOfShadowId);
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.False(Assert.IsType<DarkKnightGauge>(gauge.DarkKnight).HasDarkArts);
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
            Assert.Equal(UnmendId, pull.ActualId);
            Assert.InRange(pull.SubmittedAtMs, 3500, 3999);
        }
        else
        {
            Assert.DoesNotContain(attempts, a => a.SubmittedAtMs < 4000);
        }
    }

    [Theory]
    [InlineData(100, 12f, UnmendId)]
    [InlineData(100, 4f, UnleashId)]
    [InlineData(12, 4f, UnleashId)]
    [InlineData(5, 2f, HardSlashId)]
    public void AutoPullUsesAnAvailableWeaponSkillAtTheSelectedTrashMob(byte level, float distance, uint expected)
    {
        var world = AutoPullWorld(level, distance);

        Assert.Empty(Run(world, 1000));
        var attempt = Assert.Single(Run(world, 1000, ("auto-pull", true)));

        Assert.Equal(expected, attempt.ActualId);
        Assert.Equal(expected == UnleashId ? world.Player.ObjectId : Enemy, attempt.TargetObjectId);
    }

    [Fact]
    public void AutoPullCoversUnselectedTrashAndRestoresOnlyLostEnmity()
    {
        const ulong healer = 20;
        const ulong second = Enemy + 1;
        const ulong distant = Enemy + 2;
        var world = AutoPullWorld();
        world.SetCurrentTarget(null);
        world.SetParty([new(2, healer, JobId.WhiteMage, 100, 100, 100, 10_000, 10_000, false)]);
        world.SetEncounter(world.Encounter with { InCombat = true });
        world.SetEntities([
            Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100),
            Trash(Enemy, 2f, victim: healer),
            Trash(second, 4f, victim: healer),
            Trash(distant, 22f, victim: healer)
        ]);
        world.SetEnemyListEntries([Enmity(Enemy, 10), Enmity(second, 40)]);

        var attempts = RunWithFrames(world, 6200, (scenario, elapsed) =>
        {
            if (elapsed == 600)
                scenario.SetEnemyListEntries([Enmity(Enemy, 100), Enmity(second, 100)]);
            if (elapsed == 1800)
                scenario.SetEnemyListEntries([Enmity(Enemy, 100), Enmity(second, 100), Enmity(distant, 100)]);
            if (elapsed == 4100)
                scenario.SetEnemyListEntries([Enmity(Enemy, 100), Enmity(second, 45), Enmity(distant, 100)]);
        }, ("auto-pull", true));

        Assert.Equal(UnleashId, attempts.First(attempt => attempt.ActionKind == ActionKind.Gcd).ActualId);
        var provoke = Assert.Single(attempts, attempt => attempt.ActualId == ProvokeId);
        Assert.Equal(distant, provoke.TargetObjectId);
        Assert.Contains(attempts, attempt => attempt.ActualId is UnleashId or StalwartSoulId && attempt.SubmittedAtMs >= 4100);
    }

    [Fact]
    public void AreaBurstCountsNearbyHitsAndUsesAreaActions()
    {
        var world = World(enemies: 4);
        world.SetGauge(new(JobGaugeKind.DarkKnight, 1, null)
        {
            DarkKnight = new(50, false, 30_000, 0, DarkKnightDeliriumStep.ScarletDelirium)
        });
        var self = world.Player.ObjectId;
        var attempts = Run(world, 24_000);
        Assert.Contains(attempts, a => a.ActualId == UnleashId && a.TargetObjectId == self);
        Assert.Contains(attempts, a => a.ActualId == StalwartSoulId && a.TargetObjectId == self);
        Assert.Contains(attempts, a => a.ActualId == ImpalementId && a.TargetObjectId == self);
        Assert.Contains(attempts, a => a.ActualId == FloodOfShadowId);
        Assert.Contains(attempts, a => a.ActualId == AbyssalDrainId);
        Assert.DoesNotContain(attempts, a => a.ActualId is CarveAndSpitId or ScarletDeliriumId or BloodspillerId or EdgeOfShadowId);
    }

    [Fact]
    public void DisablingFrameworkAoeKeepsDarkKnightOnSingleTargetInAPack()
    {
        var attempts = RunWithFrames(World(enemies: 4), 24_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<ICombatRoutineService>().IsAoeEnabled = false;
        });

        Assert.DoesNotContain(attempts, a => a.ActualId is UnleashId or StalwartSoulId or QuietusId or ImpalementId or FloodOfShadowId or AbyssalDrainId or SaltedEarthId or SaltAndDarknessId or ShadowbringerId or DisesteemId);
        Assert.Contains(attempts, a => a.ActualId == SouleaterId && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == ScarletDeliriumId && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == EdgeOfShadowId && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == CarveAndSpitId && a.TargetObjectId == Enemy);
    }

    [Fact]
    public void OutsideMeleeUsesUnmendAndHoldsMeleeActions()
    {
        var world = World(distance: 12);
        var player = world.Player.ObjectId;
        world.SetStatuses([new(player, Delirium3836Status, player, 10_000, 3)]);

        var attempts = Run(world, 5000);
        Assert.Contains(attempts, a => a.ActualId == UnmendId && a.TargetObjectId == Enemy);
        Assert.DoesNotContain(attempts, a => a.ActualId is HardSlashId or ScarletDeliriumId or EdgeOfShadowId);
    }

    [Fact]
    public void HostMitigationControlsDarkKnightDefenseAndGritRemainsIndependent()
    {
        var world = World(hp: 10);
        var defaults = Run(world, 5000);
        Assert.DoesNotContain(defaults, a => a.ActualId is LivingDeadId or GritId or ShadowedVigilId or TheBlackestNightId);

        var stanceOnly = RunWithFrames(World(hp: 10), 5000, (_, _) =>
            App.Resolve<Configuration>().CombatRoutine.AutoTankStance = true);
        Assert.Single(stanceOnly, a => a.ActualId == GritId && a.TargetObjectId == world.Player.ObjectId);
        Assert.DoesNotContain(stanceOnly, a => a.ActualId is LivingDeadId or ShadowedVigilId or TheBlackestNightId);

        var enabled = RunWithFrames(World(hp: 10), 5000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<Configuration>().CombatRoutine.AutoMitigation = true;
        });
        Assert.Single(enabled, a => a.ActualId == LivingDeadId && a.TargetObjectId == world.Player.ObjectId);
        Assert.Contains(enabled, a => a.ActualId == TheBlackestNightId);
        Assert.Contains(enabled, a => a.ActualId == OblationId);
        Assert.DoesNotContain(enabled, a => a.ActualId == GritId);
    }

    [Theory]
    [InlineData(5, 0L, true)]
    [InlineData(29, 1_000L, true)]
    [InlineData(5, 4_000L, false)]
    [InlineData(32, 0L, false)]
    public void AllyTankBusterProtectsTheMarkedMemberEvenAtFullHp(float distance, long tbnMs, bool expected)
    {
        var ally = PartyAlly(2, 20, 100, distance);
        InRotation(World(), (_, loaded) =>
        {
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100,
                    PositionYalms = Vector3.Zero, HitboxRadiusYalms = 0.5f
                },
                Party = new[] { ally },
                Statuses = tbnMs > 0 ? new[] { new StatusSnapshot(ally.ObjectId, TheBlackestNightStatus, 21, tbnMs, 1) } : [],
                ActionStates = new[] { default(ActionStateSnapshot) with
                {
                    ActionKey = new("the-blackest-night"),
                    Availability = Availability.Available, IsUnlocked = true, IsUsable = false, IsOffCooldown = true,
                    ResolvedId = TheBlackestNightId
                } }
            };
            var request = new MitigationRequest(Enemy, 1000, 2_500) { TargetObjectId = ally.ObjectId };
            var action = loaded.Rotation.ResolveTankBusterMitigation(frame, request, 1);
            if (expected)
                Assert.Equal(new MitigationAction(new("the-blackest-night"), ActionTarget.ForObjectId(ally.ObjectId)), action);
            else
                Assert.Null(action);
            return true;
        });
    }

    [Theory]
    [InlineData(3, false, "reprisal")]
    [InlineData(12, false, "dark-missionary")]
    [InlineData(3, true, null)]
    public void PartyMitigationRespectsRangeAndExistingCoverage(float distance, bool covered, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7535 or 16471);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100, PositionYalms = Vector3.Zero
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
    [InlineData(true, true, 0u, 0, "the-blackest-night")]
    [InlineData(false, true, 0u, 0, "rampart")]
    [InlineData(false, false, 0u, 0, "shadow-wall")]
    [InlineData(true, true, 1191u, 3_000, null)]
    [InlineData(true, true, 1191u, 500, "the-blackest-night")]
    public void TankBusterDefensePrefersTbnAndRespectsExistingCoverage(
        bool tbnReady, bool rampartReady, uint statusId, long statusRemaining, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7393 or 7531 or 3636);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with { JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100 },
                Statuses = statusId == 0 ? Array.Empty<StatusSnapshot>() : new[] { new StatusSnapshot(1, statusId, 1, statusRemaining, 1) },
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId == 3636 ? ShadowedVigilId : entry.CanonicalId,
                    IsUnlocked = true,
                    IsUsable = entry.CanonicalId switch { 7393 => tbnReady, 7531 => rampartReady, _ => true }
                }).ToArray()
            };

            var action = rotation.ResolveTankBusterMitigation(frame, new MitigationRequest(Enemy, 1000, 2_500), 1);
            Assert.Equal(expected, action?.ActionKey.Value);
            return true;
        });
    }

    [Theory]
    [InlineData(TimelineDamageType.Unknown, "rampart", RampartStatus)]
    [InlineData(TimelineDamageType.Magical, "dark-mind", DarkMindStatus)]
    public void EarlyBossTankBusterOpensPreparationLongCooldownAndStacksTbn(
        TimelineDamageType damageType, string expectedEarlyKey, uint earlyStatusId)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7393 or 7531 or 3636 or 3634 or 25754);
            var boss = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
            {
                IsBoss = true, IsDummy = false, InCombat = true
            };
            var actionStates = entries.Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                ResolvedId = entry.CanonicalId == 3636 ? ShadowedVigilId : entry.CanonicalId,
                IsUnlocked = true, IsUsable = true, IsOffCooldown = true
            }).ToArray();

            var player = default(PlayerSnapshot) with
            {
                JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100,
                CurrentHp = 100, MaxHp = 100, PositionYalms = Vector3.Zero
            };
            var request = new MitigationRequest(Enemy, 1000, 4_500) { DamageType = damageType };

            var earlyFrame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = player,
                Entities = new[] { boss },
                ActionStates = actionStates
            };
            var earlyAction = rotation.ResolveTankBusterMitigation(earlyFrame, request, 1);
            Assert.NotNull(earlyAction);
            Assert.Equal(expectedEarlyKey, earlyAction!.Value.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, earlyAction.Value.Target);
            Assert.True(earlyAction.Value.IsPreparation);

            var followUpFrame = earlyFrame with
            {
                Header = new(2_500, 1, 1),
                Statuses = new[] { new StatusSnapshot(1, earlyStatusId, 1, 10_000, 1) }
            };
            var followUpAction = rotation.ResolveTankBusterMitigation(followUpFrame, request, 2);
            Assert.NotNull(followUpAction);
            Assert.Equal("the-blackest-night", followUpAction!.Value.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, followUpAction.Value.Target);
            Assert.False(followUpAction.Value.IsPreparation);
            return true;
        });
    }

    [Theory]
    [InlineData(true, true, true, 0u, "rampart")]
    [InlineData(false, true, true, 0u, "shadow-wall")]
    [InlineData(false, false, true, 0u, "oblation")]
    [InlineData(false, false, false, 0u, null)]
    [InlineData(true, true, true, DarkMindStatus, "rampart")]
    public void PhysicalTankBusterPrefersPhysicalMitigationOverDarkMind(
        bool rampartReady, bool shadowWallReady, bool oblationReady, uint statusId, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7393 or 7531 or 3636 or 3634 or 25754);
            var boss = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
            {
                IsBoss = true, IsDummy = false, InCombat = true
            };
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100, CurrentHp = 100, MaxHp = 100
                },
                Entities = new[] { boss },
                Statuses = statusId == 0 ? Array.Empty<StatusSnapshot>() : new[] { new StatusSnapshot(1, statusId, 1, 10_000, 1) },
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId == 3636 ? ShadowedVigilId : entry.CanonicalId,
                    IsUnlocked = true,
                    IsUsable = entry.CanonicalId switch
                    {
                        7393 => false,
                        7531 => rampartReady,
                        3636 => shadowWallReady,
                        25754 => oblationReady,
                        3634 => true,
                        _ => false
                    }
                }).ToArray()
            };

            var request = new MitigationRequest(Enemy, 1000, 2_500) { DamageType = TimelineDamageType.Physical };
            var action = rotation.ResolveTankBusterMitigation(frame, request, 1);
            Assert.Equal(expected, action?.ActionKey.Value);
            return true;
        });
    }

    [Fact]
    public void HighSeverityRaidwideStacksReprisalPreparationAndDarkMissionary()
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7535 or 16471);
            var actionStates = entries.Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                ResolvedId = entry.CanonicalId, IsUnlocked = true, IsUsable = true
            }).ToArray();

            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100, PositionYalms = Vector3.Zero
                },
                Entities = new[] { Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(3f, 0, 0), 100_000).Snapshot },
                ActionStates = actionStates
            };
            var request = new MitigationRequest(Enemy, 1000, 3_000) { Severity = TimelineEventSeverity.High };

            var first = rotation.ResolveMitigation(frame, request, 1);
            Assert.NotNull(first);
            Assert.Equal("reprisal", first!.Value.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, first.Value.Target);
            Assert.True(first.Value.IsPreparation);

            var secondFrame = frame with { Statuses = new[] { new StatusSnapshot(Enemy, ReprisalStatus, 1, 10_000, 1) } };
            var second = rotation.ResolveMitigation(secondFrame, request, 2);
            Assert.NotNull(second);
            Assert.Equal("dark-missionary", second!.Value.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, second.Value.Target);
            Assert.False(second.Value.IsPreparation);
            return true;
        });
    }

    [Fact]
    public void PersonalDoesNotBurnTbnAtSeventyPercentHpAndStillStacksCriticalMitigation()
    {
        var moderateHp = RunWithFrames(World(hp: 70), 5_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<Configuration>().CombatRoutine.AutoMitigation = true;
        });
        Assert.DoesNotContain(moderateHp,
            a => a.ActualId is TheBlackestNightId or OblationId or LivingDeadId or RampartId or ShadowedVigilId);

        var criticalHp = RunWithFrames(World(hp: 10), 5_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<Configuration>().CombatRoutine.AutoMitigation = true;
        });
        Assert.Single(criticalHp, a => a.ActualId == LivingDeadId);
        Assert.Contains(criticalHp, a => a.ActualId == TheBlackestNightId);
        Assert.Contains(criticalHp, a => a.ActualId == OblationId);
    }

    [Fact]
    public void PersonalHoldsMitigationForEarlyBossCastAtModerateHpButFiresTbnAtCriticalHp()
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var ogcdKey = rotation.ResolverRegistrations.First(r => r.Lane == ResolverLane.Ogcd).Key;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7393 or 7531 or 3636);
            var boss = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
            {
                IsBoss = true, IsDummy = false, InCombat = true,
                IsCasting = true, IsCastInterruptible = false, CastActionId = 1000,
                CastRemainingMs = 4_000, CastTargetObjectId = 1, CurrentTargetObjectId = 1
            };
            var actionStates = entries.Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                ResolvedId = entry.CanonicalId == 3636 ? ShadowedVigilId : entry.CanonicalId,
                IsUnlocked = true, IsUsable = true, IsOffCooldown = true
            }).ToArray();

            var baseFrame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                AutoMitigationEnabled = true,
                Encounter = default(EncounterSnapshot) with { InCombat = true },
                Entities = new[] { boss },
                ActionStates = actionStates
            };

            var moderateFrame = baseFrame with
            {
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.DarkKnight, IsDead = false, ObjectId = 1, Level = 100,
                    CurrentHp = 45, MaxHp = 100, CurrentMp = 10_000, MaxMp = 10_000, PositionYalms = Vector3.Zero
                }
            };
            var held = rotation.Resolve(moderateFrame, ogcdKey, 1);
            Assert.Equal(ResolverOutcome.NoDecision, held.Outcome);

            var criticalFrame = baseFrame with
            {
                Player = moderateFrame.Player with { CurrentHp = 35 }
            };
            var emergency = rotation.Resolve(criticalFrame, ogcdKey, 2);
            Assert.Equal(ResolverOutcome.Execute, emergency.Outcome);
            Assert.Equal("the-blackest-night", emergency.Intent.ActionKey.Value);
            return true;
        });
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ShirkHotkeyTargetsOnlyAnAvailableCoTankInCombat(bool hasValidTank, bool inCombat)
    {
        const ulong coTank = 30;
        var world = World();
        world.SetEncounter(world.Encounter with { InCombat = inCombat });
        var player = world.Player.ObjectId;
        PartyMemberSnapshot[] party =
        [
            Member(7, 31, JobId.Gunbreaker, JobRole.Tank, 4, targetable: hasValidTank),
            Member(1, player, JobId.DarkKnight, JobRole.Tank, 0),
            Member(2, 20, JobId.Bard, JobRole.RangedDps, 2),
            Member(3, 21, JobId.Paladin, JobRole.Tank, 3, dead: true),
            Member(4, 22, JobId.Warrior, JobRole.Tank, 40),
            Member(5, coTank, JobId.Paladin, JobRole.Tank, 6, targetable: hasValidTank),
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
            Assert.DoesNotContain(combat.Snapshot.Attempts, a => a.ActualId == ShirkId);

            input.ShirkPressed = true;
            Advance(4000);

            if (hasValidTank && inCombat)
            {
                var attempt = Assert.Single(combat.Snapshot.Attempts, a => a.ActualId == ShirkId);
                Assert.Equal(coTank, attempt.TargetObjectId);
                Assert.Equal(ActionAttemptState.Confirmed, attempt.State);
            }
            else
            {
                Assert.DoesNotContain(combat.Snapshot.Attempts, a => a.ActualId == ShirkId);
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
    public void DarkKnightOverlayPanesExposeControlsAlongsideFrameworkTogglesAndHotkeys()
    {
        var result = InRotation(World(), (_, loaded) =>
        {
            var controlsPane = Assert.Single(loaded.Ui.Panes, p => p.Kind == OverlayPaneKind.Controls);
            var hotkeysPane = Assert.Single(loaded.Ui.Panes, p => p.Kind == OverlayPaneKind.Hotkeys);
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

    [Fact]
    public void ComboAndDeliriumRespectBloodAndMpMechanics()
    {
        var pack = JobCatalog.For(JobId.DarkKnight)!;
        var world = World();
        Use(world, HardSlashId);
        Use(world, SyphonStrikeId);
        Use(world, SouleaterId);
        Assert.Equal(20, Blood(world));

        Use(world, EdgeOfShadowId);
        Assert.True(DarksideMs(world) > 0);

        Use(world, DeliriumId, self: true);
        Use(world, ScarletDeliriumId);
        Use(world, ComeuppanceId);
        Use(world, TorcleaverId);
        Assert.Equal(50, Blood(world));
        Assert.Equal(DarkKnightDeliriumStep.ScarletDelirium, DeliriumStep(world));
    }

    private static byte Blood(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        return Assert.IsType<DarkKnightGauge>(gauge.DarkKnight).Blood;
    }

    private static long DarksideMs(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        return Assert.IsType<DarkKnightGauge>(gauge.DarkKnight).DarksideRemainingMs;
    }

    private static DarkKnightDeliriumStep DeliriumStep(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        return Assert.IsType<DarkKnightGauge>(gauge.DarkKnight).DeliriumStep;
    }

    private static void Use(SimulatedCombatWorld world, uint actionId, bool self = false)
    {
        var target = ResolvedActionTarget.ForObjectId(self ? world.Player.ObjectId : Enemy);
        Assert.True(world.TryUseAction(actionId, MemActionKind.Action, target).Succeeded, world.LastFailureReason);
        world.Advance(2500);
    }

    private static PartyMemberSnapshot PartyAlly(byte slot, ulong id, uint hp, float distance) =>
        new(slot, id, JobId.WhiteMage, 100, hp, 100, 10_000, 10_000, hp == 0)
        {
            Role = JobRole.Healer, PositionYalms = new Vector3(distance, 0, 0), HitboxRadiusYalms = 0.5f, IsTargetable = true
        };

    private static SimulatedCombatWorld World(byte level = 100, int enemies = 1, float distance = 2.5f, uint hp = 100)
    {
        var pack = JobCatalog.For(JobId.DarkKnight)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.DarkKnight, Level = 100, Role = JobRole.Tank, CurrentHp = hp });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers(pack.World.DamageModifiers.ToArray());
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
        world.SetStatuses([new(world.Player.ObjectId, GritStatus, world.Player.ObjectId, 30_000, 1)]);
        return world;
    }

    private static SimEntity IdlePullTarget(float distance) => Trash(Enemy, distance);

    private static SimEntity Trash(ulong id, float distance, ulong? victim = null, bool boss = false)
    {
        var enemy = Entity(id, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 100_000);
        return enemy with
        {
            Snapshot = enemy.Snapshot with { IsBoss = boss, IsDummy = false, InCombat = victim.HasValue, CurrentTargetObjectId = victim }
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
            InstallDarkKnightPackageInto(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));
            App.Resolve<Configuration>().TargetSelector.Enabled = false;
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            // 坦克开怪用例按「打开宿主脱战动作」的场景运行；默认关闭的边界由宿主与绘灵法师用例覆盖。
            combat.IsOutOfCombatActionsEnabled = true;
            host.MockFramework.TriggerFrame();
            return run(host, Assert.IsType<LoadedRotation>(manager.Snapshot.CurrentRotation));
        }
        finally
        {
            core.Dispose();
        }
    }

    private static EnemyListEntry Enmity(ulong id, int enmity) => new(id, enmity) { HasTopEnmity = enmity == 100 };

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
