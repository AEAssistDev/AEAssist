using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Dragoon;
using AEAssist4.Simulation;
using AEAssist4.Simulation.Melee;
using AEAssist4.Simulator.Mocks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>近战六职业通用精准自动真北原语与端到端身位模拟回归测试。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class MeleeAutoTrueNorthTests
{
    private const ulong PlayerId = 1;
    private const ulong EnemyId = 10;
    private const int StepMs = 100;
    private const float BossHitboxRadius = 2.0f;
    private const float PlayerHitboxRadius = 0.5f;

    private static readonly ActionCatalogEntry TrueNorthEntry = DragoonActions.TrueNorth;

    [Fact]
    public void EvaluatePlayerSectorAndNeedsTrueNorthMatchFf14QuadrantGeometry()
    {
        var target = BuildEnemy(new Vector3(0f, 0f, 10f), facingRadians: 0f, isOmnidirectional: false);

        var frontPlayer = BuildPlayer(new Vector3(0f, 0f, 13f));
        var rearPlayer = BuildPlayer(new Vector3(0f, 0f, 7f));
        var rightFlankPlayer = BuildPlayer(new Vector3(3f, 0f, 10f));
        var leftFlankPlayer = BuildPlayer(new Vector3(-3f, 0f, 10f));
        var coincidentPlayer = BuildPlayer(new Vector3(0f, 0f, 10f));

        Assert.Equal(JobActionPositional.Front, MeleePositionalQuery.EvaluatePlayerSector(in frontPlayer, in target));
        Assert.Equal(JobActionPositional.Rear, MeleePositionalQuery.EvaluatePlayerSector(in rearPlayer, in target));
        Assert.Equal(JobActionPositional.Flank, MeleePositionalQuery.EvaluatePlayerSector(in rightFlankPlayer, in target));
        Assert.Equal(JobActionPositional.Flank, MeleePositionalQuery.EvaluatePlayerSector(in leftFlankPlayer, in target));
        Assert.Equal(JobActionPositional.None, MeleePositionalQuery.EvaluatePlayerSector(in coincidentPlayer, in target));

        // 站对身位时不需要真北；站错身位（含正面）时需要真北。
        Assert.False(MeleePositionalQuery.NeedsTrueNorth(in rearPlayer, in target, JobActionPositional.Rear));
        Assert.True(MeleePositionalQuery.NeedsTrueNorth(in rearPlayer, in target, JobActionPositional.Flank));
        Assert.False(MeleePositionalQuery.NeedsTrueNorth(in rightFlankPlayer, in target, JobActionPositional.Flank));
        Assert.True(MeleePositionalQuery.NeedsTrueNorth(in rightFlankPlayer, in target, JobActionPositional.Rear));
        Assert.True(MeleePositionalQuery.NeedsTrueNorth(in frontPlayer, in target, JobActionPositional.Rear));
        Assert.True(MeleePositionalQuery.NeedsTrueNorth(in frontPlayer, in target, JobActionPositional.Flank));

        // 坐标重合、缺失面向、无身位要求或全向目标均保守返回 false。
        Assert.False(MeleePositionalQuery.NeedsTrueNorth(in coincidentPlayer, in target, JobActionPositional.Rear));
        Assert.False(MeleePositionalQuery.NeedsTrueNorth(in frontPlayer, in target, JobActionPositional.None));

        var omniTarget = target with { IsOmnidirectional = true };
        Assert.False(MeleePositionalQuery.NeedsTrueNorth(in frontPlayer, in omniTarget, JobActionPositional.Rear));

        var noFacingTarget = target with { FacingRadians = null };
        Assert.Equal(JobActionPositional.None, MeleePositionalQuery.EvaluatePlayerSector(in frontPlayer, in noFacingTarget));
        Assert.False(MeleePositionalQuery.NeedsTrueNorth(in frontPlayer, in noFacingTarget, JobActionPositional.Rear));

        // 目标旋转至朝向 -Z（π）后，+Z 侧变为背面。
        var rotatedTarget = BuildEnemy(new Vector3(0f, 0f, 10f), facingRadians: MathF.PI, isOmnidirectional: false);
        Assert.Equal(JobActionPositional.Rear, MeleePositionalQuery.EvaluatePlayerSector(in frontPlayer, in rotatedTarget));
        Assert.Equal(JobActionPositional.Front, MeleePositionalQuery.EvaluatePlayerSector(in rearPlayer, in rotatedTarget));
    }

    [Fact]
    public void ShouldUseTrueNorthEnforcesLateWeaveDowntimeDebounceAndCapacityGuards()
    {
        var target = BuildEnemy(new Vector3(0f, 0f, 10f), facingRadians: 0f, isOmnidirectional: false);
        var frontPlayer = BuildPlayer(new Vector3(0f, 0f, 13f));
        var rearPlayer = BuildPlayer(new Vector3(0f, 0f, 7f));

        var lateWrongFrame = BuildPrimitiveFrame(frontPlayer, target, gcdRemainingMs: 800, remainingWeaveCapacity: 1);
        Assert.True(MeleePositionalQuery.ShouldUseTrueNorth(lateWrongFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        // 1. GCD 前半段（> 950ms）保持等待，给玩家走位时间。
        var earlyWrongFrame = BuildPrimitiveFrame(frontPlayer, target, gcdRemainingMs: 1_500, remainingWeaveCapacity: 2);
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(earlyWrongFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        // 2. 已站在正确背面扇区时不开启。
        var lateRightFrame = BuildPrimitiveFrame(rearPlayer, target, gcdRemainingMs: 800, remainingWeaveCapacity: 1);
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(lateRightFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        // 3. 剩余插槽容量不足时不开启。
        var noWeaveFrame = BuildPrimitiveFrame(frontPlayer, target, gcdRemainingMs: 800, remainingWeaveCapacity: 0);
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(noWeaveFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        // 4. 时间轴或世界提示临近停手（< 1500ms）或已在停手窗（0ms）时不开启。
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(lateWrongFrame, TrueNorthEntry, in target, JobActionPositional.Rear, downtimeInMs: 1_000));
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(lateWrongFrame, TrueNorthEntry, in target, JobActionPositional.Rear, downtimeInMs: 0));
        var worldDowntimeFrame = lateWrongFrame with
        {
            WorldHints = lateWrongFrame.WorldHints with { IsAvailable = true, NextDowntimeInMs = 900 }
        };
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(worldDowntimeFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        // 5. 已持有真北状态时不开启。
        var activeTrueNorthFrame = BuildPrimitiveFrame(
            frontPlayer,
            target,
            gcdRemainingMs: 800,
            remainingWeaveCapacity: 1,
            statuses: [new StatusSnapshot(PlayerId, JobActionPositional.TrueNorthStatusId, PlayerId, 8_000, 1)]);
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(activeTrueNorthFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        // 6. 高延迟防抖窗内（600ms 前已提交，服务端状态尚未落地）不连按第二层；超过 1500ms 才允许重试。
        var debouncedFrame = lateWrongFrame with
        {
            ExecutionHistory = new ExecutionHistory(new[]
            {
                new ExecutionHistoryEntry(1, new AttemptId(1, 1), null, TrueNorthEntry.Key, JobActionPositional.TrueNorthActionId,
                    PlayerId, null, null, 9_400, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted)
            })
        };
        Assert.False(MeleePositionalQuery.ShouldUseTrueNorth(debouncedFrame, TrueNorthEntry, in target, JobActionPositional.Rear));

        var expiredDebounceFrame = lateWrongFrame with
        {
            ExecutionHistory = new ExecutionHistory(new[]
            {
                new ExecutionHistoryEntry(1, new AttemptId(1, 1), null, TrueNorthEntry.Key, JobActionPositional.TrueNorthActionId,
                    PlayerId, null, null, 8_000, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted)
            })
        };
        Assert.True(MeleePositionalQuery.ShouldUseTrueNorth(expiredDebounceFrame, TrueNorthEntry, in target, JobActionPositional.Rear));
    }

    [Theory]
    [InlineData("MonkAI", "AEAssist.ACR.MonkAI", "ai.mnk", JobId.Monk)]
    [InlineData("DragoonAI", "AEAssist.ACR.DragoonAI", "ai.drg", JobId.Dragoon)]
    [InlineData("NinjaAI", "AEAssist.ACR.NinjaAI", "ai.nin", JobId.Ninja)]
    [InlineData("SamuraiAI", "AEAssist.ACR.SamuraiAI", "ai.sam", JobId.Samurai)]
    [InlineData("ReaperAI", "AEAssist.ACR.ReaperAI", "ai.rpr", JobId.Reaper)]
    [InlineData("ViperAI", "AEAssist.ACR.ViperAI", "ai.vpr", JobId.Viper)]
    public void AllSixMeleeAcrsSaveForcedWrongSectorPositionalsWithZeroWaste(
        string folder,
        string packageId,
        string rotationId,
        JobId job)
    {
        var rotationKey = $"{packageId}::{rotationId}";
        const int durationMs = 45_000;
        var forcedFrontScenario = new MeleeEncounterScenario("forced-front-positional-window")
        {
            ChaseBoss = true,
            FollowDesiredPositional = true,
            ForcedSectors =
            [
                new ForcedSectorWindow(0, durationMs, JobActionPositional.Front)
            ],
            Imperfection = MovementImperfectionProfile.Ideal,
            MovementSeed = 42,
        };

        var withAuto = RunMeleePositionalSimulation(folder, rotationKey, job, forcedFrontScenario, durationMs, autoTrueNorth: true);
        var withoutAuto = RunMeleePositionalSimulation(folder, rotationKey, job, forcedFrontScenario, durationMs, autoTrueNorth: false);

        Assert.True(withAuto.PositionalAttempts >= 2, $"Expected >= 2 positional attempts for {folder}, got {withAuto.PositionalAttempts}.");
        Assert.True(withAuto.TrueNorthCasts >= 1, $"Expected >= 1 Auto True North cast for {folder} when pinned in Front sector.");
        Assert.True(withAuto.PositionalTrueNorthSaves >= 1, $"Expected >= 1 True North positional save for {folder}.");
        Assert.Equal(0, withAuto.TrueNorthWastedCasts);
        Assert.True(
            withAuto.PositionalHitRate > withoutAuto.PositionalHitRate,
            $"Expected {folder} Auto True North hit rate ({withAuto.PositionalHitRate:P1}) to beat disabled ({withoutAuto.PositionalHitRate:P1}).");

        Assert.Equal(0, withoutAuto.TrueNorthCasts);
    }

    [Theory]
    [InlineData("MonkAI", "AEAssist.ACR.MonkAI", "ai.mnk", JobId.Monk)]
    [InlineData("DragoonAI", "AEAssist.ACR.DragoonAI", "ai.drg", JobId.Dragoon)]
    [InlineData("NinjaAI", "AEAssist.ACR.NinjaAI", "ai.nin", JobId.Ninja)]
    [InlineData("SamuraiAI", "AEAssist.ACR.SamuraiAI", "ai.sam", JobId.Samurai)]
    [InlineData("ReaperAI", "AEAssist.ACR.ReaperAI", "ai.rpr", JobId.Reaper)]
    [InlineData("ViperAI", "AEAssist.ACR.ViperAI", "ai.vpr", JobId.Viper)]
    public void AllSixMeleeAcrsDoNotWasteTrueNorthWhenPlayerHitsPositionalsNaturally(
        string folder,
        string packageId,
        string rotationId,
        JobId job)
    {
        var rotationKey = $"{packageId}::{rotationId}";
        const int durationMs = 45_000;
        var idealWalkingScenario = new MeleeEncounterScenario("ideal-positional-walking")
        {
            ChaseBoss = true,
            FollowDesiredPositional = true,
            HugPositionalCorner = true,
            Imperfection = MovementImperfectionProfile.Ideal,
            MovementSeed = 7,
        };

        var report = RunMeleePositionalSimulation(folder, rotationKey, job, idealWalkingScenario, durationMs, autoTrueNorth: true);

        Assert.True(report.PositionalAttempts >= 2, $"Expected >= 2 positional attempts for {folder}, got {report.PositionalAttempts}.");
        Assert.Equal(0, report.TrueNorthWastedCasts);
        Assert.True(
            report.PositionalTrueNorthSaves >= report.TrueNorthCasts,
            $"Expected every True North cast for {folder} to save a genuine positional miss (casts={report.TrueNorthCasts}, saves={report.PositionalTrueNorthSaves}).");
        Assert.True(
            report.TrueNorthCasts <= 1,
            $"Expected at most 1 True North cast for {folder} under ideal walking (e.g. post-cast weave), got {report.TrueNorthCasts}.");
        Assert.Equal(1.0, report.PositionalHitRate, precision: 6);
    }

    [Theory]
    [InlineData("MonkAI", "AEAssist.ACR.MonkAI", "ai.mnk", JobId.Monk)]
    [InlineData("DragoonAI", "AEAssist.ACR.DragoonAI", "ai.drg", JobId.Dragoon)]
    [InlineData("NinjaAI", "AEAssist.ACR.NinjaAI", "ai.nin", JobId.Ninja)]
    [InlineData("SamuraiAI", "AEAssist.ACR.SamuraiAI", "ai.sam", JobId.Samurai)]
    [InlineData("ReaperAI", "AEAssist.ACR.ReaperAI", "ai.rpr", JobId.Reaper)]
    [InlineData("ViperAI", "AEAssist.ACR.ViperAI", "ai.vpr", JobId.Viper)]
    public void AllSixMeleeAcrsDebounceAutoTrueNorthUnder650msServerDelay(
        string folder,
        string packageId,
        string rotationId,
        JobId job)
    {
        var rotationKey = $"{packageId}::{rotationId}";
        const int durationMs = 45_000;
        var forcedFrontScenario = new MeleeEncounterScenario("forced-front-high-latency")
        {
            ChaseBoss = true,
            FollowDesiredPositional = true,
            ForcedSectors =
            [
                new ForcedSectorWindow(0, durationMs, JobActionPositional.Front)
            ],
            Imperfection = MovementImperfectionProfile.Ideal,
            MovementSeed = 99,
        };

        var report = RunMeleePositionalSimulation(
            folder,
            rotationKey,
            job,
            forcedFrontScenario,
            durationMs,
            autoTrueNorth: true,
            effectLandDelayMs: 650);

        Assert.True(report.TrueNorthCasts >= 1, $"Expected >= 1 True North cast for {folder} under 650ms delay.");
        Assert.True(report.PositionalTrueNorthSaves >= 1, $"Expected >= 1 True North save for {folder} under 650ms delay.");
        Assert.Equal(0, report.TrueNorthWastedCasts);
    }

    private static MeleeEncounterReport RunMeleePositionalSimulation(
        string folder,
        string rotationKey,
        JobId job,
        MeleeEncounterScenario scenario,
        int durationMs,
        bool autoTrueNorth,
        long effectLandDelayMs = 150)
    {
        var jobDefinition = JobCatalog.For(job)
            ?? throw new InvalidOperationException($"Missing job definition for {job}.");

        var world = new SimulatedCombatWorld
        {
            EnforcePositionals = true,
            EffectLandDelayMs = effectLandDelayMs,
        };
        world.DeclareProcSeed(1);
        world.SetPlayer(SimulatedPlayer.Default with
        {
            Job = job,
            Level = 100,
            Role = JobRole.MeleeDps,
            HitboxRadiusYalms = PlayerHitboxRadius,
        });
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobDefinition.World.ActionsForLevel(100));
        world.DeclareGaugeRules([.. jobDefinition.World.GaugeRules]);
        world.DeclareDamageModifiers([.. jobDefinition.World.DamageModifiers]);
        world.DeclareRateModifiers([.. jobDefinition.World.RateModifiers]);
        world.DeclarePotencyScalings([.. jobDefinition.World.PotencyScalings]);
        world.DeclareLinearPotencyScalings([.. jobDefinition.World.LinearPotencyScalings]);
        world.DeclareHitScalings([.. jobDefinition.World.HitScalings]);
        world.SetGauge(jobDefinition.World.CreateGaugeModel().GetPayload());
        world.SetEncounter(world.Encounter with
        {
            InCombat = true,
            CombatElapsedMs = 0,
            DutyState = DutyState.InProgress,
            IsDutyStarted = true,
            IsHighEndDuty = true,
        });

        var boss = new SimEntity(
            new EntitySnapshot(
                EnemyId,
                (uint)EnemyId,
                CombatEntityCategory.Hostile,
                new Vector3(0f, 0f, 5f),
                BossHitboxRadius,
                0f,
                false,
                false,
                null,
                null,
                true,
                true,
                false,
                true,
                10_000_000,
                10_000_000,
                0,
                0,
                PlayerId,
                IsDummy: false)
            {
                IsBoss = true,
                IsOmnidirectional = false,
            },
            "Boss");
        var self = new SimEntity(
            new EntitySnapshot(
                world.Player.ObjectId,
                0,
                CombatEntityCategory.Friendly,
                Vector3.Zero,
                PlayerHitboxRadius,
                0f,
                false,
                false,
                null,
                null,
                true,
                false,
                false,
                true,
                world.Player.CurrentHp,
                world.Player.MaxHp,
                world.Player.CurrentMp,
                world.Player.MaxMp,
                null)
            {
                Role = JobRole.MeleeDps,
                IsPlayerCharacter = true,
            },
            "Player");
        world.SetEntities([self, boss]);
        world.SetEnemyList([EnemyId]);
        world.SetCurrentTarget(EnemyId);
        world.SetUserTargetObservation(TargetObservationOrigin.User, EnemyId, CombatEntityCategory.Hostile);

        using var directory = new TemporaryDirectory();
        using var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessInput());
        });

        var manager = App.Resolve<RotationManager>();
        var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder);
        manager.SetAcrRootDirectory(Path.GetDirectoryName(packageDir)!);
        manager.ReloadAll([packageDir]);
        Assert.True(manager.SelectRotationByKey(rotationKey), $"Failed to select rotation '{rotationKey}'.");

        var loaded = Assert.IsType<LoadedRotation>(manager.Snapshot.CurrentRotation);
        var updated = loaded.Ui.SetControl("auto-true-north", SettingValue.FromBool(autoTrueNorth))
            || loaded.Ui.SetSetting("auto-true-north", SettingValue.FromBool(autoTrueNorth));
        Assert.True(updated, $"Expected '{folder}' to expose 'auto-true-north' control or setting.");
        loaded.Ui.PublishFrame();

        var config = App.Resolve<AEAssist4.Config.Configuration>();
        config.Probe.Enabled = false;
        config.TargetSelector.Enabled = false;

        var combat = Assert.IsType<CombatRoutineService>(App.Resolve<ICombatRoutineService>());
        combat.IsEnabled = false;
        host.MockFramework.TriggerFrame();
        combat.IsBurstEnabled = true;
        combat.IsAoeEnabled = true;
        combat.IsEnabled = true;

        var driver = new MeleeEncounterDriver(world, scenario);

        for (var elapsed = 0; elapsed < durationMs; elapsed += StepMs)
        {
            world.Advance(StepMs);
            world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
            driver.StepWithService(combat, StepMs);
            host.MockFramework.TriggerFrame();
            Assert.Equal(0u, world.LastFailureActionId);
        }

        return driver.BuildReport();
    }

    private static PlayerSnapshot BuildPlayer(Vector3 position) =>
        new(
            ObjectId: PlayerId,
            JobId: JobId.Dragoon,
            Level: 100,
            PositionYalms: position,
            FacingRadians: 0f,
            CurrentHp: 100_000,
            MaxHp: 100_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsDead: false,
            InCombat: true,
            CurrentTargetObjectId: EnemyId)
        {
            HitboxRadiusYalms = PlayerHitboxRadius,
            Role = JobRole.MeleeDps
        };

    private static EntitySnapshot BuildEnemy(Vector3 position, float facingRadians, bool isOmnidirectional) =>
        new(
            ObjectId: EnemyId,
            DataId: 101,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: position,
            HitboxRadiusYalms: BossHitboxRadius,
            FacingRadians: facingRadians,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 1_000_000,
            MaxHp: 1_000_000,
            CurrentMp: 0,
            MaxMp: 0,
            CurrentTargetObjectId: PlayerId)
        {
            IsBoss = true,
            IsOmnidirectional = isOmnidirectional
        };

    private static CombatFrame BuildPrimitiveFrame(
        PlayerSnapshot player,
        EntitySnapshot target,
        long gcdRemainingMs,
        int remainingWeaveCapacity,
        StatusSnapshot[]? statuses = null)
    {
        var harness = new HeadlessCombatHarness { NowMs = 10_000 };
        harness.Player = player;
        harness.CurrentTarget = new CurrentTargetSnapshot(target.ObjectId);
        harness.Encounter = new EncounterSnapshot(true, 10_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.Entities.Clear();
        harness.Entities.Add(target);
        harness.Statuses.Clear();
        if (statuses is not null)
            harness.Statuses.AddRange(statuses);
        harness.ConfigureActions([
            new ActionSamplerEntry(
                TrueNorthEntry.Key,
                TrueNorthEntry.CanonicalId,
                (byte)TrueNorthEntry.Kind,
                (byte)TrueNorthEntry.TargetCompatibility,
                TrueNorthEntry.RequiresReplacementResolution)
        ]);

        CombatFrame captured = default;
        Assert.True(harness.Publish(f => captured = f));

        return captured with
        {
            ExecutionWindow = captured.ExecutionWindow with
            {
                GcdDurationMs = 2_500,
                GcdRemainingMs = gcdRemainingMs,
                RemainingWeaveCapacity = remainingWeaveCapacity,
                CanSubmitGcd = gcdRemainingMs == 0,
                OgcdQueueOpen = remainingWeaveCapacity > 0,
                CanSubmitOgcd = remainingWeaveCapacity > 0
            }
        };
    }

    private sealed class HeadlessInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }
}
