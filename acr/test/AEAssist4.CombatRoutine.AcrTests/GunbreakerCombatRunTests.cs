using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.NativeActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过宿主加载绝枪战士职业定义与 ACR，验证循环、续剑优先级、资源防溢出、减伤、命令与拉怪行为。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class GunbreakerCombatRunTests
{
    private const ulong Enemy = 10;
    private const string PackageFolder = "GunbreakerAI";
    private const string RotationKey = "AEAssist.ACR.GunbreakerAI::ai.gnb";

    private const uint KeenEdgeId = 16137;
    private const uint NoMercyId = 16138;
    private const uint BrutalShellId = 16139;
    private const uint DemonSliceId = 16141;
    private const uint RoyalGuardId = 16142;
    private const uint LightningShotId = 16143;
    private const uint DangerZoneId = 16144;
    private const uint SolidBarrelId = 16145;
    private const uint GnashingFangId = 16146;
    private const uint SavageClawId = 16147;
    private const uint DemonSlaughterId = 16149;
    private const uint WickedTalonId = 16150;
    private const uint AuroraId = 16151;
    private const uint SuperbolideId = 16152;
    private const uint SonicBreakId = 16153;
    private const uint JugularRipId = 16156;
    private const uint AbdomenTearId = 16157;
    private const uint EyeGougeId = 16158;
    private const uint BowShockId = 16159;
    private const uint HeartOfLightId = 16160;
    private const uint HeartOfStoneId = 16161;
    private const uint BurstStrikeId = 16162;
    private const uint FatedCircleId = 16163;
    private const uint BloodfestId = 16164;
    private const uint BlastingZoneId = 16165;
    private const uint HeartOfCorundumId = 25758;
    private const uint HypervelocityId = 25759;
    private const uint DoubleDownId = 25760;
    private const uint FatedBrandId = 36936;
    private const uint ReignOfBeastsId = 36937;
    private const uint NobleBloodId = 36938;
    private const uint LionHeartId = 36939;
    private const uint ProvokeId = 7533;
    private const uint ReprisalId = 7535;
    private const uint ShirkId = 7537;

    private const uint NoMercyStatus = 1831;
    private const uint RoyalGuardStatus = 1833;
    private const uint ReadyToRipStatus = 1842;
    private const uint ReadyToTearStatus = 1843;
    private const uint ReadyToGougeStatus = 1844;
    private const uint HeartOfCorundumStatus = 2683;
    private const uint ClarityOfCorundumStatus = 2684;
    private const uint ReadyToBlastStatus = 2686;
    private const uint ReadyToRazeStatus = 3839;
    private const uint ReadyToReignStatus = 3840;
    private const uint ReprisalStatus = 1193;

    [Fact]
    public void FactsHashMatchesComputedFacts()
    {
        var pack = JobCatalog.For(JobId.Gunbreaker)!;
        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.Gunbreaker.GunbreakerJobFacts", throwOnError: true)!;
        var compute = factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!;
        var computed = Assert.IsType<string>(compute.Invoke(null, null));
        Assert.True(string.Equals(computed, pack.FactsHash, StringComparison.Ordinal),
            $"FactsHash mismatch. Expected '{computed}', actual '{pack.FactsHash}'.");
    }

    [Fact]
    public void GaugeModelExposesAmmoAndComboStepCustomFieldsAndClampsPayload()
    {
        var pack = JobCatalog.For(JobId.Gunbreaker)!;
        Assert.Equal("gunbreaker", pack.Id);
        Assert.Equal(JobId.Gunbreaker, pack.Job);
        Assert.Equal(JobGaugeKind.Gunbreaker, pack.GaugeKind);
        Assert.Equal((RoyalGuardId, RoyalGuardStatus), pack.Client.TankStance);
        Assert.Equal(["ammo", "ammoComboStep"], pack.Client.TimelineGaugeFields);

        var model = pack.World.CreateGaugeModel();
        Assert.Equal(2, model.CustomGaugeFields.Count);
        Assert.Equal(("ammo", (byte)0, 0, 6), (model.CustomGaugeFields[0].Name, model.CustomGaugeFields[0].Slot, model.CustomGaugeFields[0].MinValue, model.CustomGaugeFields[0].MaxValue));
        Assert.Equal(("ammoComboStep", (byte)1, 0, 5), (model.CustomGaugeFields[1].Name, model.CustomGaugeFields[1].Slot, model.CustomGaugeFields[1].MinValue, model.CustomGaugeFields[1].MaxValue));

        Assert.True(model.TryWriteCustomField(0, 3));
        Assert.True(model.TryWriteCustomField(1, 4));
        Assert.False(model.TryWriteCustomField(0, 7));
        Assert.False(model.TryWriteCustomField(1, 6));

        var clone = model.Clone();
        Assert.True(clone.TryWriteCustomField(0, 1));
        Assert.True(model.TryReadCustomField(0, out var origAmmo));
        Assert.Equal(3, origAmmo);

        model.SetPayload(new JobGaugePayload(JobGaugeKind.Gunbreaker, 1, null) { Gunbreaker = new GunbreakerGauge(9, 9) });
        Assert.True(model.TryReadCustomField(0, out var clampedAmmo));
        Assert.True(model.TryReadCustomField(1, out var clampedStep));
        Assert.Equal(6, clampedAmmo);
        Assert.Equal(5, clampedStep);
    }

    [Theory]
    [InlineData(5, new uint[] { KeenEdgeId, BrutalShellId, KeenEdgeId })]
    [InlineData(30, new uint[] { KeenEdgeId, BrutalShellId, SolidBarrelId })]
    [InlineData(60, new uint[] { KeenEdgeId, BrutalShellId, SolidBarrelId })]
    [InlineData(100, new uint[] { KeenEdgeId, BrutalShellId, SolidBarrelId })]
    public void LevelSyncChoosesAvailableComboAndNoMercyActions(byte level, uint[] expectedCombo)
    {
        var attempts = Run(World(level), level >= 100 ? 32_000 : 12_000);
        var baseGcds = attempts.Where(a => a.ActualId is KeenEdgeId or BrutalShellId or SolidBarrelId);
        Assert.Equal(expectedCombo, baseGcds.Take(expectedCombo.Length).Select(a => a.ActualId));
        Assert.Contains(attempts, a => a.ActualId == NoMercyId);
        if (level >= 80)
            Assert.Contains(attempts, a => a.ActualId == BlastingZoneId);
        else if (level >= 18)
            Assert.Contains(attempts, a => a.ActualId == DangerZoneId);
    }

    [Fact]
    public void BloodfestAddsTemporaryCapacityAtFullAmmo()
    {
        foreach (var level in new byte[] { 87, 88 })
        {
            var world = World(level);
            byte cap = level < 88 ? (byte)2 : (byte)3;
            world.SetGauge(new(JobGaugeKind.Gunbreaker, 1, null) { Gunbreaker = new(cap, 0) });
            var player = world.Player.ObjectId;
            world.SetStatuses([new(player, NoMercyStatus, player, 20_000, 1), new(player, 3886, player, 20_000, 1)]);
            world.PutOnRecast(GnashingFangId, 0);
            world.PutOnRecast(GnashingFangId, 0);
            world.PutOnRecast(NoMercyId, 0);
            var attempts = Run(world, 2200);
            Assert.Contains(attempts, a => a.ActualId == BloodfestId);
            Assert.True(world.TryReadCustomGaugeField(0, out var ammo));
            Assert.Equal(2 * cap, ammo);
            world.Advance(31_000);
            Assert.True(world.TryReadCustomGaugeField(0, out var expired));
            Assert.Equal(cap, expired);
        }
    }

    [Fact]
    public void BurstUsesNoMercyBloodfestDoubleDownGnashingFangSonicBreakAndReignWithAllContinuations()
    {
        var world = World();
        var attempts = Run(world, 28_000);
        var noMercy = Assert.Single(attempts, a => a.ActualId == NoMercyId);
        var afterBurst = attempts.Where(a => a.SubmittedAtMs >= noMercy.SubmittedAtMs).ToArray();

        Assert.Contains(afterBurst, a => a.ActualId == BloodfestId);
        Assert.Contains(afterBurst, a => a.ActualId == DoubleDownId);
        Assert.Contains(afterBurst, a => a.ActualId == SonicBreakId);
        Assert.Contains(afterBurst, a => a.ActualId == BowShockId);
        Assert.Contains(afterBurst, a => a.ActualId == BlastingZoneId);

        Assert.Contains(afterBurst, a => a.ActualId == GnashingFangId);
        Assert.Contains(afterBurst, a => a.ActualId == SavageClawId);
        Assert.Contains(afterBurst, a => a.ActualId == WickedTalonId);
        Assert.Contains(afterBurst, a => a.ActualId == JugularRipId);
        Assert.Contains(afterBurst, a => a.ActualId == AbdomenTearId);
        Assert.Contains(afterBurst, a => a.ActualId == EyeGougeId);

        Assert.Contains(afterBurst, a => a.ActualId == ReignOfBeastsId);
        Assert.Contains(afterBurst, a => a.ActualId == NobleBloodId);
        Assert.Contains(afterBurst, a => a.ActualId == LionHeartId);
    }

    [Fact]
    public void CartridgeSpenderWaitsUntilSolidBarrelWouldOvercap()
    {
        var world = World();
        world.SetGauge(new(JobGaugeKind.Gunbreaker, 1, null) { Gunbreaker = new(3, 0) });
        world.PutOnRecast(NoMercyId, 0);
        world.PutOnRecast(BloodfestId, 0);
        world.PutOnRecast(DoubleDownId, 0);
        world.PutOnRecast(GnashingFangId, 0);
        world.PutOnRecast(GnashingFangId, 0);

        var gcds = Run(world, 6500).Where(a => a.ActionKind == ActionKind.Gcd).ToArray();
        Assert.Equal(new[] { KeenEdgeId, BrutalShellId, BurstStrikeId }, gcds.Take(3).Select(a => a.ActualId));
    }

    [Theory]
    [InlineData(25, DemonSliceId)]
    [InlineData(26, KeenEdgeId)]
    [InlineData(40, DemonSliceId)]
    [InlineData(93, DemonSliceId)]
    [InlineData(94, KeenEdgeId)]
    public void TwoTargetComboUsesSyncedLevelThresholds(byte level, uint firstGcd)
    {
        var attempts = Run(World(level, enemies: 2), 2_000);
        Assert.Equal(firstGcd, Assert.Single(attempts, a => a.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Theory]
    [InlineData(69, 4, DemonSliceId)]
    [InlineData(70, 4, GnashingFangId)]
    [InlineData(72, 4, FatedCircleId)]
    [InlineData(93, 3, GnashingFangId)]
    [InlineData(94, 3, FatedCircleId)]
    [InlineData(100, 2, GnashingFangId)]
    [InlineData(100, 3, FatedCircleId)]
    public void NoMercyChoosesCartridgeActionByLevelAndPackSize(byte level, int enemies, uint expected)
    {
        var world = World(level, enemies);
        var player = world.Player.ObjectId;
        world.SetGauge(new(JobGaugeKind.Gunbreaker, 1, null) { Gunbreaker = new(1, 0) });
        world.SetStatuses([new(player, NoMercyStatus, player, 15_000, 1)]);
        if (level >= 76)
            world.PutOnRecast(BloodfestId, 0);
        var attempts = Run(world, 2_000);
        Assert.Equal(expected, Assert.Single(attempts, a => a.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Fact]
    public void LargePackSkipsSonicBreakAndStillUsesAreaBurst()
    {
        var attempts = Run(World(enemies: 6), 23_000);
        Assert.Contains(attempts, a => a.ActualId == DoubleDownId);
        Assert.Contains(attempts, a => a.ActualId == LionHeartId);
        Assert.DoesNotContain(attempts, a => a.ActualId is SonicBreakId or GnashingFangId or BurstStrikeId);
    }

    [Fact]
    public void AreaRotationUsesDemonSliceSlaughterFatedCircleAndFatedBrand()
    {
        var world = World(enemies: 4);
        world.SetGauge(new(JobGaugeKind.Gunbreaker, 1, null) { Gunbreaker = new(3, 0) });
        world.PutOnRecast(NoMercyId, 0);
        world.PutOnRecast(BloodfestId, 0);
        world.PutOnRecast(DoubleDownId, 0);
        world.PutOnRecast(GnashingFangId, 0);
        world.PutOnRecast(GnashingFangId, 0);

        var self = world.Player.ObjectId;
        var attempts = Run(world, 9_000);
        Assert.Contains(attempts, a => a.ActualId == DemonSliceId && a.TargetObjectId == self);
        Assert.Contains(attempts, a => a.ActualId == DemonSlaughterId && a.TargetObjectId == self);
        Assert.Contains(attempts, a => a.ActualId == FatedCircleId && a.TargetObjectId == self);
        Assert.Contains(attempts, a => a.ActualId == FatedBrandId && a.TargetObjectId == self);
        Assert.DoesNotContain(attempts, a => a.ActualId is KeenEdgeId or BrutalShellId or SolidBarrelId or BurstStrikeId or HypervelocityId);
    }

    [Fact]
    public void DisablingFrameworkAoeKeepsGunbreakerOnSingleTargetInAPack()
    {
        var attempts = RunWithFrames(World(enemies: 4), 32_000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<ICombatRoutineService>().IsAoeEnabled = false;
        });

        Assert.DoesNotContain(attempts, a => a.ActualId is DemonSliceId or DemonSlaughterId or FatedCircleId or FatedBrandId or DoubleDownId or BowShockId or ReignOfBeastsId or NobleBloodId or LionHeartId);
        Assert.Contains(attempts, a => a.ActualId == SolidBarrelId && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == GnashingFangId && a.TargetObjectId == Enemy);
        Assert.Contains(attempts, a => a.ActualId == BlastingZoneId && a.TargetObjectId == Enemy);
    }

    [Fact]
    public void ContinuationOgcdsFireImmediatelyInNextWeaveSlot()
    {
        var world = World();
        var player = world.Player.ObjectId;
        world.SetStatuses([new(player, ReadyToBlastStatus, player, 10_000, 1)]);
        world.PutOnRecast(NoMercyId, 0);
        world.PutOnRecast(BloodfestId, 0);

        var attempts = Run(world, 3_500);
        var hyper = Assert.Single(attempts, a => a.ActualId == HypervelocityId);
        Assert.Equal(Enemy, hyper.TargetObjectId);
    }

    [Fact]
    public void StandardizedCommandsAndSpecsAreRegisteredAndExecutable()
    {
        var expectedCommands = new[]
        {
            "ShirkOtherTank",
            "mit.party.reprisal",
            "mit.party.heart_of_light",
            "mit.self.rampart",
            "mit.self.nebula",
            "mit.self.camouflage",
            "mit.self.heart_of_corundum",
            "mit.self.aurora",
            "mit.self.superbolide",
            "mit.ally.heart_of_corundum",
            "mit.ally.aurora",
            "util.anti_kb"
        };

        var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        var assemblyPath = Path.Combine(packageDir, "GunbreakerAI.dll");
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes()
            .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var rotation = package.CreateRotation(info.RotationId);
        var pack = JobCatalog.For(JobId.Gunbreaker)!;
        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, pack);
        var frozen = rotation.Freeze();

        foreach (var cmd in expectedCommands)
        {
            Assert.Contains(cmd, manifest.CommandNames);
            Assert.True(frozen.CommandHandlers.ContainsKey(cmd), $"Missing command handler for '{cmd}'.");
        }

        var frame = BuildCommandFrame(frozen.ActionCatalog);
        var ctx = new NamedCommandContext(0, default);

        Assert.Equal("reprisal", frozen.CommandHandlers["mit.party.reprisal"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("heart-of-light", frozen.CommandHandlers["mit.party.heart_of_light"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("rampart", frozen.CommandHandlers["mit.self.rampart"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("nebula", frozen.CommandHandlers["mit.self.nebula"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("camouflage", frozen.CommandHandlers["mit.self.camouflage"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("heart-of-stone", frozen.CommandHandlers["mit.self.heart_of_corundum"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("aurora", frozen.CommandHandlers["mit.self.aurora"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("superbolide", frozen.CommandHandlers["mit.self.superbolide"](frame, ctx).Intent.ActionKey.Value);
        Assert.Equal("arms-length", frozen.CommandHandlers["util.anti_kb"](frame, ctx).Intent.ActionKey.Value);

        var allyCorundum = frozen.CommandHandlers["mit.ally.heart_of_corundum"](frame, ctx);
        Assert.Equal(NamedCommandOutcome.Execute, allyCorundum.Outcome);
        Assert.Equal("heart-of-stone", allyCorundum.Intent.ActionKey.Value);
        Assert.Equal(2ul, allyCorundum.Intent.Target.Value);

        var allyAurora = frozen.CommandHandlers["mit.ally.aurora"](frame, ctx);
        Assert.Equal(NamedCommandOutcome.Execute, allyAurora.Outcome);
        Assert.Equal("aurora", allyAurora.Intent.ActionKey.Value);
        Assert.Equal(2ul, allyAurora.Intent.Target.Value);
    }

    [Theory]
    [InlineData(3, false, "reprisal")]
    [InlineData(12, false, "heart-of-light")]
    [InlineData(3, true, null)]
    public void PartyMitigationRespectsRangeAndExistingCoverage(float distance, bool covered, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 7535 or 16160);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.Gunbreaker, IsDead = false, ObjectId = 1, Level = 100, PositionYalms = Vector3.Zero
                },
                Entities = new[] { Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 100_000).Snapshot },
                Statuses = covered ? new[] { new StatusSnapshot(Enemy, ReprisalStatus, 11, 5000, 1) } : Array.Empty<StatusSnapshot>(),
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
    [InlineData(true, true, 0u, 0, "heart-of-stone")]
    [InlineData(false, true, 0u, 0, "rampart")]
    [InlineData(false, false, 0u, 0, "nebula")]
    [InlineData(true, true, 1191u, 3_000, null)]
    [InlineData(true, true, 1191u, 500, "heart-of-stone")]
    public void TankBusterDefensePrefersShortCooldownAndRespectsExistingCoverage(
        bool corundumReady, bool rampartReady, uint statusId, long statusRemaining, string? expected)
    {
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 16161 or 7531 or 16148);
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with { JobId = JobId.Gunbreaker, IsDead = false, ObjectId = 1, Level = 100 },
                Statuses = statusId == 0 ? Array.Empty<StatusSnapshot>() : new[] { new StatusSnapshot(1, statusId, 1, statusRemaining, 1) },
                ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key, Availability = Availability.Available, CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId switch { 16161 => HeartOfCorundumId, 16148 => 36935u, _ => entry.CanonicalId },
                    IsUnlocked = true,
                    IsUsable = entry.CanonicalId switch { 16161 => corundumReady, 7531 => rampartReady, _ => true }
                }).ToArray()
            };

            var action = rotation.ResolveTankBusterMitigation(frame, new MitigationRequest(Enemy, 1000, 2_500), 1);
            Assert.Equal(expected, action?.ActionKey.Value);
            if (action is { } selected)
                Assert.Equal(ActionTarget.Self, selected.Target);
            return true;
        });
    }

    [Theory]
    [InlineData(5, 0L, true)]
    [InlineData(29, 1_000L, true)]
    [InlineData(5, 4_000L, false)]
    [InlineData(32, 0L, false)]
    public void AllyTankBusterProtectsMarkedMemberWithHeartOfCorundum(float distance, long clarityMs, bool expected)
    {
        var ally = PartyAlly(2, 20, 100, distance);
        InRotation(World(), (_, loaded) =>
        {
            var frame = default(CombatFrame) with
            {
                Header = new(500, 1, 1),
                Player = default(PlayerSnapshot) with
                {
                    JobId = JobId.Gunbreaker, IsDead = false, ObjectId = 1, Level = 100,
                    PositionYalms = Vector3.Zero, HitboxRadiusYalms = 0.5f
                },
                Party = new[] { ally },
                Statuses = clarityMs > 0 ? new[] { new StatusSnapshot(ally.ObjectId, ClarityOfCorundumStatus, 21, clarityMs, 1) } : [],
                ActionStates = new[]
                {
                    default(ActionStateSnapshot) with
                    {
                        ActionKey = new("heart-of-stone"),
                        Availability = Availability.Available,
                        IsUnlocked = true,
                        IsUsable = false,
                        IsOffCooldown = true,
                        ResolvedId = HeartOfCorundumId
                    }
                }
            };
            var request = new MitigationRequest(Enemy, 1000, 2_500) { TargetObjectId = ally.ObjectId };
            var action = loaded.Rotation.ResolveTankBusterMitigation(frame, request, 1);
            if (expected)
                Assert.Equal(new MitigationAction(new("heart-of-stone"), ActionTarget.ForObjectId(ally.ObjectId)), action);
            else
                Assert.Null(action);
            return true;
        });
    }

    [Fact]
    public void EarlyBossTankBusterPreparesLongCooldownThenStacksHeartOfCorundum()
    {
        const uint rampartStatus = 1191;
        const uint greatNebulaId = 36935;
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is 16161 or 7531 or 16148).ToArray();
            var boss = Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
            {
                IsBoss = true,
                IsDummy = false
            };

            ActionStateSnapshot[] BuildStates(bool rampartReady, bool corundumReady) =>
                entries.Select(entry => default(ActionStateSnapshot) with
                {
                    ActionKey = entry.Key,
                    Availability = Availability.Available,
                    CanonicalId = entry.CanonicalId,
                    ResolvedId = entry.CanonicalId switch { 16161 => HeartOfCorundumId, 16148 => greatNebulaId, _ => entry.CanonicalId },
                    IsUnlocked = true,
                    IsUsable = entry.CanonicalId switch { 7531 => rampartReady, 16161 => corundumReady, _ => true }
                }).ToArray();

            CombatFrame BuildFrame(long sampledAtMs, bool rampartReady, bool corundumReady, StatusSnapshot[] statuses) =>
                default(CombatFrame) with
                {
                    Header = new(sampledAtMs, 1, 1),
                    Player = default(PlayerSnapshot) with
                    {
                        JobId = JobId.Gunbreaker, IsDead = false, ObjectId = 1, Level = 100, CurrentHp = 100_000, MaxHp = 100_000
                    },
                    Entities = new[] { boss },
                    Statuses = statuses,
                    ActionStates = BuildStates(rampartReady, corundumReady)
                };

            var request = new MitigationRequest(Enemy, 1000, 4_500);

            // remaining = 4_000ms > 2_400ms：先开启铁壁并标记 IsPreparation；若铁壁不可用则顺延大星云。
            var openRampart = rotation.ResolveTankBusterMitigation(BuildFrame(500, rampartReady: true, corundumReady: true, []), request, 1);
            Assert.Equal("rampart", openRampart?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, openRampart?.Target);
            Assert.True(openRampart?.IsPreparation);

            var openNebula = rotation.ResolveTankBusterMitigation(BuildFrame(500, rampartReady: false, corundumReady: true, []), request, 1);
            Assert.Equal("nebula", openNebula?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, openNebula?.Target);
            Assert.True(openNebula?.IsPreparation);

            // remaining = 3_000ms > 2_400ms 且已有铁壁覆盖：暂不提前交短减。
            var wait = rotation.ResolveTankBusterMitigation(
                BuildFrame(1_500, rampartReady: false, corundumReady: true, [new StatusSnapshot(1, rampartStatus, 1, 15_000, 1)]),
                request, 1);
            Assert.Null(wait);

            // remaining = 2_000ms <= 2_400ms：在长减覆盖下叠加刚玉之心。
            var stackShort = rotation.ResolveTankBusterMitigation(
                BuildFrame(2_500, rampartReady: false, corundumReady: true, [new StatusSnapshot(1, rampartStatus, 1, 14_000, 1)]),
                request, 1);
            Assert.Equal("heart-of-stone", stackShort?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, stackShort?.Target);
            Assert.False(stackShort?.IsPreparation);
            return true;
        });
    }

    [Fact]
    public void PersonalMitigationHoldsCorundumForIncomingBossCastYetPreservesEmergencyThresholds()
    {
        const uint camouflageId = 16140;
        const uint rampartId = 7531;
        const uint nebulaId = 16148;
        const uint greatNebulaId = 36935;
        const uint auroraStatus = 1835;
        const uint superbolideStatus = 1836;

        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a =>
                a.CanonicalId is SuperbolideId or AuroraId or HeartOfStoneId or camouflageId or rampartId or nebulaId).ToArray();

            CombatFrame BuildFrame(uint hpPercent, long castRemainingMs, bool auroraReady, StatusSnapshot[] statuses) =>
                default(CombatFrame) with
                {
                    Header = new(500, 1, 1),
                    AutoMitigationEnabled = true,
                    Encounter = default(EncounterSnapshot) with { InCombat = true },
                    Player = default(PlayerSnapshot) with
                    {
                        JobId = JobId.Gunbreaker,
                        IsDead = false,
                        ObjectId = 1,
                        Level = 100,
                        CurrentHp = hpPercent * 1_000,
                        MaxHp = 100_000
                    },
                    Entities = new[]
                    {
                        Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(2.5f, 0, 0), 100_000).Snapshot with
                        {
                            IsBoss = true,
                            IsDummy = false,
                            InCombat = true,
                            IsCasting = true,
                            IsCastInterruptible = false,
                            CastActionId = 9999,
                            CastRemainingMs = castRemainingMs,
                            CastTargetObjectId = 1
                        }
                    },
                    Statuses = statuses,
                    ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                    {
                        ActionKey = entry.Key,
                        Availability = Availability.Available,
                        CanonicalId = entry.CanonicalId,
                        ResolvedId = entry.CanonicalId switch
                        {
                            HeartOfStoneId => HeartOfCorundumId,
                            nebulaId => greatNebulaId,
                            _ => entry.CanonicalId
                        },
                        IsUnlocked = true,
                        IsUsable = entry.CanonicalId != AuroraId || auroraReady
                    }).ToArray()
                };

            var ogcdKey = rotation.ResolverRegistrations.First(r => r.Lane == ResolverLane.Ogcd).Key;
            // hp = 60% 且 Boss 4_000ms 定向死刑读条中：暂留刚玉之心与长减。
            var held = rotation.Resolve(BuildFrame(60, 4_000, auroraReady: false, []), ogcdKey, 1);
            Assert.Equal(ResolverOutcome.NoDecision, held.Outcome);

            // hp = 10% 极危血量：即使存在 4_000ms Boss 死刑读条，仍依次触发超火流星、极光、刚玉之心。
            var superbolide = rotation.Resolve(BuildFrame(10, 4_000, auroraReady: true, []), ogcdKey, 1);
            Assert.Equal(ResolverOutcome.Execute, superbolide.Outcome);
            Assert.Equal("superbolide", superbolide.Intent.ActionKey.Value);

            var aurora = rotation.Resolve(
                BuildFrame(10, 4_000, auroraReady: true, [new StatusSnapshot(1, superbolideStatus, 1, 8_000, 1)]),
                ogcdKey, 1);
            Assert.Equal(ResolverOutcome.Execute, aurora.Outcome);
            Assert.Equal("aurora", aurora.Intent.ActionKey.Value);

            var corundum = rotation.Resolve(
                BuildFrame(10, 4_000, auroraReady: true,
                    [new StatusSnapshot(1, superbolideStatus, 1, 8_000, 1), new StatusSnapshot(1, auroraStatus, 1, 15_000, 1)]),
                ogcdKey, 1);
            Assert.Equal(ResolverOutcome.Execute, corundum.Outcome);
            Assert.Equal("heart-of-stone", corundum.Intent.ActionKey.Value);
            return true;
        });
    }

    [Fact]
    public void HighSeverityRaidwideStacksReprisalAndHeartOfLight()
    {
        const uint heartOfLightStatus = 1839;
        InRotation(World(), (_, loaded) =>
        {
            var rotation = loaded.Rotation;
            var entries = rotation.ActionCatalog.Entries.Where(a => a.CanonicalId is ReprisalId or HeartOfLightId).ToArray();

            CombatFrame BuildFrame(bool reprisalReady, StatusSnapshot[] statuses) =>
                default(CombatFrame) with
                {
                    Header = new(500, 1, 1),
                    Player = default(PlayerSnapshot) with
                    {
                        JobId = JobId.Gunbreaker, IsDead = false, ObjectId = 1, Level = 100, PositionYalms = Vector3.Zero
                    },
                    Entities = new[] { Entity(Enemy, CombatEntityCategory.Hostile, new Vector3(3, 0, 0), 100_000).Snapshot },
                    Statuses = statuses,
                    ActionStates = entries.Select(entry => default(ActionStateSnapshot) with
                    {
                        ActionKey = entry.Key,
                        Availability = Availability.Available,
                        CanonicalId = entry.CanonicalId,
                        ResolvedId = entry.CanonicalId,
                        IsUnlocked = true,
                        IsUsable = entry.CanonicalId != ReprisalId || reprisalReady
                    }).ToArray()
                };

            var request = new MitigationRequest(Enemy, 1000, 2_500) { Severity = TimelineEventSeverity.High };

            var reprisal = rotation.ResolveMitigation(BuildFrame(reprisalReady: true, []), request, 1);
            Assert.Equal("reprisal", reprisal?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, reprisal?.Target);
            Assert.True(reprisal?.IsPreparation);

            var heartOfLight = rotation.ResolveMitigation(
                BuildFrame(reprisalReady: false, [new StatusSnapshot(Enemy, ReprisalStatus, 1, 10_000, 1)]),
                request, 1);
            Assert.Equal("heart-of-light", heartOfLight?.ActionKey.Value);
            Assert.Equal(ActionTarget.Self, heartOfLight?.Target);
            Assert.False(heartOfLight?.IsPreparation);

            var bothCovered = rotation.ResolveMitigation(
                BuildFrame(reprisalReady: false,
                    [new StatusSnapshot(Enemy, ReprisalStatus, 1, 10_000, 1), new StatusSnapshot(1, heartOfLightStatus, 1, 10_000, 1)]),
                request, 1);
            Assert.Null(bothCovered);
            return true;
        });
    }

    [Fact]
    public void HostMitigationControlsSelfDefenseAndRoyalGuardRemainsIndependent()
    {
        var world = World(hp: 10);
        var defaults = Run(world, 5000);
        Assert.DoesNotContain(defaults, a => a.ActualId is SuperbolideId or RoyalGuardId or AuroraId or HeartOfCorundumId);

        var stanceOnly = RunWithFrames(World(hp: 10), 5000, (_, _) =>
            App.Resolve<Configuration>().CombatRoutine.AutoTankStance = true);
        Assert.Single(stanceOnly, a => a.ActualId == RoyalGuardId && a.TargetObjectId == world.Player.ObjectId);
        Assert.DoesNotContain(stanceOnly, a => a.ActualId is SuperbolideId or AuroraId or HeartOfCorundumId);

        var enabled = RunWithFrames(World(hp: 10), 5000, (_, elapsed) =>
        {
            if (elapsed == 100)
                App.Resolve<Configuration>().CombatRoutine.AutoMitigation = true;
        });
        Assert.Single(enabled, a => a.ActualId == SuperbolideId && a.TargetObjectId == world.Player.ObjectId);
        Assert.Contains(enabled, a => a.ActualId == AuroraId);
        Assert.Contains(enabled, a => a.ActualId == HeartOfCorundumId);
        Assert.DoesNotContain(enabled, a => a.ActualId == RoyalGuardId);
    }

    [Theory]
    [InlineData(100, 12f, LightningShotId)]
    [InlineData(100, 4f, DemonSliceId)]
    [InlineData(5, 2f, KeenEdgeId)]
    public void AutoPullUsesAvailableWeaponSkillAtSelectedTrashMob(byte level, float distance, uint expected)
    {
        var world = AutoPullWorld(level, distance);
        Assert.Empty(Run(world, 1000));
        var attempt = Assert.Single(Run(world, 1000, ("auto-pull", true)));
        Assert.Equal(expected, attempt.ActualId);
        Assert.Equal(expected == DemonSliceId ? world.Player.ObjectId : Enemy, attempt.TargetObjectId);
    }

    [Fact]
    public void GunbreakerOverlayPanesExposeControlsAlongsideFrameworkTogglesAndHotkeys()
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

    private static PartyMemberSnapshot PartyAlly(byte slot, ulong id, uint hp, float distance) =>
        new(slot, id, JobId.WhiteMage, 100, hp, 100, 10_000, 10_000, hp == 0)
        {
            Role = JobRole.Healer, PositionYalms = new Vector3(distance, 0, 0), HitboxRadiusYalms = 0.5f, IsTargetable = true
        };

    private static CombatFrame BuildCommandFrame(ActionCatalog catalog)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = new PlayerSnapshot(
            1, JobId.Gunbreaker, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 7);
        harness.Encounter = new EncounterSnapshot(true, 5_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.Party.Clear();
        harness.Party.Add(new PartyMemberSnapshot(1, 1, JobId.Gunbreaker, 100, 100_000, 100_000, 10_000, 10_000, false)
        {
            PositionYalms = Vector3.Zero, IsTargetable = true
        });
        harness.Party.Add(new PartyMemberSnapshot(2, 2, JobId.Warrior, 100, 70_000, 100_000, 10_000, 10_000, false)
        {
            Role = JobRole.Tank, PositionYalms = new Vector3(2, 0, 0), IsTargetable = true
        });
        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));
        return captured;
    }

    private static SimulatedCombatWorld World(byte level = 100, int enemies = 1, float distance = 2.5f, uint hp = 100)
    {
        var pack = JobCatalog.For(JobId.Gunbreaker)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Gunbreaker, Level = 100, Role = JobRole.Tank, CurrentHp = hp });
        world.SetEncounter(world.Encounter with { IsLevelSynced = level < 100, SyncedLevel = level < 100 ? level : null });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers([.. pack.World.DamageModifiers]);
        world.SetCurrentTarget(Enemy);
        world.SetUserTargetObservation(TargetObservationOrigin.User, Enemy, CombatEntityCategory.Hostile);
        var hostiles = Enumerable.Range(0, enemies).Select(index =>
            Entity(Enemy + (ulong)index, CombatEntityCategory.Hostile, new Vector3(distance, 0, index - 1), 100_000));
        world.SetEntities([Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, hp), .. hostiles]);
        return world;
    }

    private static SimulatedCombatWorld AutoPullWorld(byte level = 100, float distance = 12f)
    {
        var world = World(level);
        world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null, IsDutyStarted = true, IsDungeon = true });
        world.SetEntities([
            Entity(world.Player.ObjectId, CombatEntityCategory.Friendly, Vector3.Zero, 100),
            Trash(Enemy, distance)
        ]);
        world.SetEnemyList([]);
        world.SetStatuses([new(world.Player.ObjectId, RoyalGuardStatus, world.Player.ObjectId, 30_000, 1)]);
        return world;
    }

    private static SimEntity Trash(ulong id, float distance, ulong? victim = null, bool boss = false)
    {
        var enemy = Entity(id, CombatEntityCategory.Hostile, new Vector3(distance, 0, 0), 100_000);
        return enemy with
        {
            Snapshot = enemy.Snapshot with { IsBoss = boss, IsDummy = false, InCombat = victim.HasValue, CurrentTargetObjectId = victim }
        };
    }

    private static SimEntity Entity(ulong id, CombatEntityCategory category, Vector3 position, uint hp) =>
        new(new(id, (uint)id, category, position, 0.5f, 0, null, false, null, null, true,
            category == CombatEntityCategory.Hostile, false, true, hp, Math.Max(100, hp),
            10_000, 10_000, null, IsDummy: id == Enemy), $"Actor {id}");

    private static ActionAttempt[] Run(SimulatedCombatWorld world, int duration, params (string Key, bool Enabled)[] toggles) =>
        RunWithFrames(world, duration, null, toggles);

    private static ActionAttempt[] RunWithFrames(SimulatedCombatWorld world, int duration,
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
        });

    private static T InRotation<T>(SimulatedCombatWorld world, Func<MockDalamudHost, LoadedRotation, T> run)
    {
        var pack = JobCatalog.For(JobId.Gunbreaker)!;
        using var directory = new TemporaryDirectory();
        var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        try
        {
            var manager = App.Resolve<RotationManager>();
            InstallBuiltPackage(manager.AcrRootDirectory, PackageFolder);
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

    internal static void InstallBuiltPackage(string acrRootDirectory, string folder)
    {
        var sourceRoot = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder);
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

    /// <summary>离线环境热键空输入。</summary>
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, Control: false, Shift: false, Alt: false);
    }
}
