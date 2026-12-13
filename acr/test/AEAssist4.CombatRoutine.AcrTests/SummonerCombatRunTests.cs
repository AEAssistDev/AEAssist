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

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>通过真实包加载与宿主调度验证召唤师 7.58 从起手、亚灵神轮转、蛮神调度到减伤命令的完整行为。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class SummonerCombatRunTests
{
    private const ulong Dummy = 10;
    private const ulong Ally = 2;
    private const int FrameMs = 10;
    private const string PackageFolder = "SummonerAI";
    private const string RotationKey = "AEAssist.ACR.SummonerAI::ai.smn";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OnlySummonsCarbuncleOutOfCombatByDefault(int enemyCount)
    {
        var attempts = Run(100, enemyCount, duration: 10_000, startsOutOfCombat: true);

        var summon = Assert.Single(attempts);
        Assert.Equal(25798u, summon.ActualId);
        Assert.Equal(1ul, summon.TargetObjectId);
    }

    [Fact]
    public void ProactiveAttackPullsWithRuinAfterSummoningCarbuncle()
    {
        var attempts = Run(100, enemyCount: 1, duration: 10_000, startsOutOfCombat: true,
            enableProactiveAttack: true);

        Assert.Equal(25798u, attempts[0].ActualId);
        Assert.Equal(1ul, attempts[0].TargetObjectId);
        Assert.Equal(3579u, attempts[1].ActualId);
        Assert.Equal(Dummy, attempts[1].TargetObjectId);
    }

    [Fact]
    public void AlreadyEngagedTargetAllowsRuinWithoutProactiveAttack()
    {
        var attempts = Run(100, enemyCount: 1, duration: 5_000, startsOutOfCombat: true, prepare: world =>
        {
            world.SetGauge(ReadyCarbuncleGauge());
            var entities = world.Entities.ToArray();
            entities[1] = entities[1] with { Snapshot = entities[1].Snapshot with { InCombat = true } };
            world.SetEntities(entities);
        });

        Assert.Equal(3579u, attempts[0].ActualId);
        Assert.Equal(Dummy, attempts[0].TargetObjectId);
        Assert.InRange(attempts[0].SubmittedAtMs, 0, 600);
    }

    [Fact]
    public void CountdownSummonsCarbunclePrecastsRuinAndOpensWithSolarBahamutBurst()
    {
        var attempts = Run(100, enemyCount: 1, duration: 48_000, countdownMs: 15_000);
        var gcds = attempts.Where(x => x.ActionKind == ActionKind.Gcd).ToArray();

        Assert.Equal(25798u, gcds[0].ActualId); // 宝石兽召唤
        Assert.Equal(3579u, gcds[1].ActualId); // 毁荡预读开怪
        Assert.Equal(Dummy, gcds[1].TargetObjectId);
        Assert.True(gcds[1].SubmittedAtMs < 15_000);
        Assert.Equal(36992u, gcds[2].ActualId); // 烈日龙神召唤

        var searing = Assert.Single(attempts, x => x.ActualId == 25801);
        Assert.Contains(attempts, x => x.ActualId == 36991 && x.SubmittedAtMs >= searing.SubmittedAtMs); // 灼热之闪
        Assert.Contains(attempts, x => x.ActualId == 36998); // 烈日龙神迸发
        Assert.Contains(attempts, x => x.ActualId == 36996); // 烈日核爆
        Assert.Contains(attempts, x => x.ActualId == 16508); // 能量吸收
        Assert.Contains(attempts, x => x.ActualId == 36990); // 坏死爆发
        Assert.Contains(attempts, x => x.ActualId == 25839); // 土神召唤II
        Assert.Contains(attempts, x => x.ActualId == 25836); // 山崩
    }

    [Fact]
    public void SustainedCombatExecutesSolarBahamutBahamutSolarBahamutPhoenixCycle()
    {
        var attempts = Run(100, enemyCount: 1, duration: 205_000, prepare: world =>
        {
            world.SetGauge(ReadyCarbuncleGauge());
            world.DeclareParty(SimulatedPartySpec.Default);
        }, inspect: world =>
        {
            Assert.True(world.PartyBuffDamage > 0, "Expected Searing Light (+5% party damage) to contribute party buff damage.");
        });

        var demis = attempts
            .Where(x => x.ActualId is 36992u or 7427u or 25831u)
            .Select(x => x.ActualId)
            .ToArray();
        Assert.Equal(new uint[] { 36992, 7427, 36992, 25831 }, demis);

        var searings = attempts.Where(x => x.ActualId == 25801).ToArray();
        Assert.Equal(2, searings.Length);
        Assert.InRange(searings[1].SubmittedAtMs - searings[0].SubmittedAtMs, 118_000, 125_000);
        Assert.Contains(attempts, x => x.ActualId == 7429); // 龙神迸发
        Assert.Contains(attempts, x => x.ActualId == 3582); // 死星核爆
        Assert.Contains(attempts, x => x.ActualId == 16516); // 不死鸟迸发
        Assert.Contains(attempts, x => x.ActualId == 16514); // 灵泉之炎
        Assert.Contains(attempts, x => x.ActualId == 25830); // 苏生之炎
    }

    [Theory]
    [InlineData(1, 163u, 0u)]
    [InlineData(30, 172u, 181u)]
    [InlineData(60, 25820u, 3582u)]
    [InlineData(70, 7427u, 7429u)]
    [InlineData(80, 25831u, 16516u)]
    [InlineData(100, 36992u, 36998u)]
    public void LevelSyncUsesNativeRanksAndCapabilities(byte level, uint expectedPrimary, uint expectedSecondary)
    {
        var attempts = Run(level, enemyCount: 1, duration: 18_000, prepare: world =>
        {
            if (level >= 6)
                world.SetGauge(ReadyCarbuncleGauge(isPhoenixReady: level == 80));
        });

        Assert.Contains(attempts, x => x.ActualId == expectedPrimary);
        if (expectedSecondary != 0)
            Assert.Contains(attempts, x => x.ActualId == expectedSecondary);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThreeTargetsRespectAoeDisableSwitch(bool disableAoe)
    {
        var attempts = Run(100, enemyCount: 3, duration: 15_000, disableAoe: disableAoe, prepare: world =>
        {
            world.SetGauge(ReadyCarbuncleGauge());
        });

        if (disableAoe)
        {
            Assert.DoesNotContain(attempts, x => x.ActualId is 36995u or 3578u or 16510u or 25833u);
            Assert.Contains(attempts, x => x.ActualId == 36994u); // 灵极脉冲
            Assert.Contains(attempts, x => x.ActualId == 36990u); // 坏死爆发
        }
        else
        {
            Assert.Contains(attempts, x => x.ActualId == 36995u); // 灵极核爆
            Assert.Contains(attempts, x => x.ActualId == 3578u); // 痛苦核爆
            Assert.Contains(attempts, x => x.ActualId == 16510u); // 能量抽取
        }
    }

    [Theory]
    [InlineData(60, 2, SummonerAttunement.Titan, 25818u)]
    [InlineData(60, 3, SummonerAttunement.Titan, 25815u)]
    [InlineData(72, 3, SummonerAttunement.Garuda, 25825u)]
    [InlineData(74, 3, SummonerAttunement.Garuda, 25829u)]
    [InlineData(74, 3, SummonerAttunement.None, 25826u)]
    [InlineData(93, 3, SummonerAttunement.None, 25826u)]
    [InlineData(94, 3, SummonerAttunement.None, 3579u)]
    public void SyncedFillerUsesTheStrongerRankForThePack(byte level, int enemies, SummonerAttunement type, uint expected)
    {
        // 短尾轴排除下一轮亚灵神，直接观察对应等级的填充选择。
        var attempts = Run(level, enemies, duration: 2_400, timeline: new TimelineSchedule(2_900, [], [], [], []),
            prepare: world =>
            {
                var payload = ReadyCarbuncleGauge();
                var gauge = payload.Summoner.GetValueOrDefault();
                world.SetGauge(payload with
                {
                    Summoner = type == SummonerAttunement.None ? gauge : gauge with
                    {
                        Attunement = 1, AttunementType = type, AttunementRemainingMs = 3_000,
                        IsTitanAttuned = type == SummonerAttunement.Titan,
                        IsGarudaAttuned = type == SummonerAttunement.Garuda
                    }
                });
            });

        Assert.Equal(expected, attempts.First(x => x.ActionKind == ActionKind.Gcd).ActualId);
    }

    [Fact]
    public void DualSummonerWaitsForPartySearingLightBeforeActivatingOwn()
    {
        const ulong allySummoner = 23;
        const int expiresAt = 16_000;
        var attempts = Run(100, enemyCount: 1, duration: 28_000, prepare: world =>
        {
            world.SetGauge(ReadyCarbuncleGauge());
            world.SetParty([new(2, allySummoner, JobId.Summoner, 100, 100, 100, 10_000, 10_000, false)]);
            world.SetStatuses([new(world.Player.ObjectId, 2703, allySummoner, expiresAt, 1)]);
        });

        var searing = Assert.Single(attempts, x => x.ActualId == 25801);
        Assert.InRange(searing.SubmittedAtMs, expiresAt, expiresAt + 5_000);
    }

    [Fact]
    public void TimelineBurstWindowsHoldSearingLightUntilAllowedWindow()
    {
        var timeline = new TimelineSchedule(
            35_000,
            [],
            [],
            [],
            [new TimelineBurstWindow(12_000, 30_000, TimelineBurstMode.Allowed)]);
        var attempts = Run(100, enemyCount: 1, duration: 20_000, timeline: timeline, prepare: world =>
        {
            world.SetGauge(ReadyCarbuncleGauge());
        });

        var searing = Assert.Single(attempts, x => x.ActualId == 25801);
        Assert.InRange(searing.SubmittedAtMs, 12_000, 17_000);
    }

    [Fact]
    public void MitigationAndStandardizedCommandsResolveExpectedActions()
    {
        Run(100, 1, 0, inspectRotation: (rotation, epoch) =>
        {
            Assert.Contains(rotation.NamedCommands, c => c.Name == "mit.party.addle" && c.Spec is not null);
            Assert.Contains(rotation.NamedCommands, c => c.Name == "mit.self.radiant_aegis" && c.Spec is not null);
            Assert.Contains(rotation.NamedCommands, c => c.Name == "util.anti_kb" && c.Spec is not null);

            var frame = MitigationFrame(rotation);
            var addleCmd = rotation.InvokeNamedCommand(frame, "mit.party.addle", epoch);
            Assert.Equal(NamedCommandOutcome.Execute, addleCmd.Outcome);
            Assert.Equal("addle", addleCmd.Intent.ActionKey.Value);
            var aegisCmd = rotation.InvokeNamedCommand(frame, "mit.self.radiant_aegis", epoch);
            Assert.Equal(NamedCommandOutcome.Execute, aegisCmd.Outcome);
            Assert.Equal("radiant-aegis", aegisCmd.Intent.ActionKey.Value);
            var kbCmd = rotation.InvokeNamedCommand(frame, "util.anti_kb", epoch);
            Assert.Equal(NamedCommandOutcome.Execute, kbCmd.Outcome);
            Assert.Equal("surecast", kbCmd.Intent.ActionKey.Value);

            var request = new MitigationRequest(Dummy, 42, 2_800);
            Assert.Equal(new MitigationAction(new("addle"), ActionTarget.ForObjectId(Dummy)),
                rotation.ResolveMitigation(frame, request, epoch));

            // 已有昏乱时避让，改用守护之光自保或跳过。
            var addledFrame = frame with { Statuses = new[] { new StatusSnapshot(Dummy, 1203, Ally, 6_000, 1) } };
            Assert.Null(rotation.ResolveMitigation(addledFrame, request, epoch));

            // 超出昏乱射程时回落到守护之光。
            var farFrame = MitigationFrame(rotation, casterDistance: 40);
            Assert.Equal(new MitigationAction(new("radiant-aegis"), ActionTarget.Self),
                rotation.ResolveMitigation(farFrame, request, epoch));
        });
    }

    [Fact]
    public void JobDefinitionExposesExpectedMetadataCustomFieldsAndFactsHash()
    {
        var pack = JobCatalog.For(JobId.Summoner)!;
        Assert.Equal("summoner", pack.Id);
        Assert.Equal(JobId.Summoner, pack.Job);
        Assert.Equal(JobGaugeKind.Summoner, pack.GaugeKind);

        var factsType = pack.GetType().Assembly.GetType("AEAssist4.Jobs.Summoner.SummonerJobFacts", throwOnError: true)!;
        var compute = factsType.GetMethod("ComputeFactsHash", BindingFlags.Public | BindingFlags.Static)!;
        var computed = Assert.IsType<string>(compute.Invoke(null, null));
        Assert.Equal(computed, pack.FactsHash);

        var expectedFields = new[] { "attunement", "attunementType", "aetherflow", "summonRemainingMs", "readyMask" };
        Assert.Equal(expectedFields, pack.World.CustomGaugeFields.Select(f => f.Name));
        Assert.Equal(expectedFields, pack.Client.TimelineGaugeFields);

        var model = pack.World.CreateGaugeModel();
        Assert.True(model.TryWriteCustomField(0, 3));
        Assert.True(model.TryWriteCustomField(1, (int)SummonerAttunement.Titan));
        Assert.True(model.TryWriteCustomField(2, 2));
        Assert.True(model.TryWriteCustomField(3, 12_500));
        Assert.True(model.TryWriteCustomField(4, 0b11101));

        var payload = model.GetPayload();
        Assert.True(pack.Client.TryReadTimelineField(payload, "attunement", out var attune) && attune == 3);
        Assert.True(pack.Client.TryReadTimelineField(payload, "attunementType", out var type) && type == 2);
        Assert.True(pack.Client.TryReadTimelineField(payload, "aetherflow", out var flow) && flow == 2);
        Assert.True(pack.Client.TryReadTimelineField(payload, "summonRemainingMs", out var rem) && rem == 12_500);
        Assert.True(pack.Client.TryReadTimelineField(payload, "readyMask", out var mask) && mask == 0b11101);
        Assert.Equal(5, pack.Client.StatsDebugFields.Count);
    }

    internal static void InstallSummonerPackage(string acrRootDirectory)
    {
        var sourceRoot = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);
        Assert.True(Directory.Exists(sourceRoot), $"Built package folder not found: {sourceRoot}");
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    private static JobGaugePayload ReadyCarbuncleGauge(bool isPhoenixReady = false) =>
        new(JobGaugeKind.Summoner, 1, null)
        {
            Summoner = new SummonerGauge(
                0, 0, 0, 0, false,
                SummonerPet.Carbuncle, SummonerPetGlam.Carbuncle,
                SummonerAttunement.None,
                IsBahamutReady: !isPhoenixReady,
                IsPhoenixReady: isPhoenixReady,
                IsIfritReady: false, IsTitanReady: false, IsGarudaReady: false,
                IsIfritAttuned: false, IsTitanAttuned: false, IsGarudaAttuned: false)
        };

    private static ActionAttempt[] Run(byte level, int enemyCount, int duration, int? countdownMs = null,
        bool disableAoe = false, Action<SimulatedCombatWorld>? prepare = null,
        Action<SimulatedCombatWorld>? inspect = null,
        Action<IRotationCallbackHost, long>? inspectRotation = null,
        TimelineSchedule? timeline = null, bool startsOutOfCombat = false, bool enableProactiveAttack = false)
    {
        var pack = JobCatalog.For(JobId.Summoner)!;
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Summoner, Level = 100, Role = JobRole.MagicDps });
        world.SetSpellSpeed(850);
        var inCombat = countdownMs is null && !startsOutOfCombat;
        world.SetEncounter(world.Encounter with
        {
            InCombat = inCombat,
            CombatElapsedMs = inCombat ? 0 : null,
            CountdownRemainingMs = countdownMs,
            IsLevelSynced = level < 100,
            SyncedLevel = level < 100 ? level : null
        });
        world.DeclareRange(pack.World.ActionsForLevel(level));
        world.DeclareDamageModifiers([.. pack.World.DamageModifiers]);

        if (enemyCount > 0)
        {
            world.SetCurrentTarget(Dummy);
            world.SetUserTargetObservation(TargetObservationOrigin.User, Dummy, CombatEntityCategory.Hostile);
        }

        var hostiles = Enumerable.Range(0, enemyCount).Select(index => new SimEntity(
            new((ulong)index + Dummy, (uint)index + 1, CombatEntityCategory.Hostile,
                new Vector3(0, 0, 2.5f + index * 0.5f), 0.5f, 0, false, false, null, null,
                true, true, false, inCombat, 10_000_000, 10_000_000, 0, 0, null, IsDummy: index == 0),
            $"Enemy {index}"));
        var self = new SimEntity(new(world.Player.ObjectId, 0, CombatEntityCategory.Friendly, Vector3.Zero, 0.5f,
            0, false, false, null, null, true, false, false, inCombat, 100, 100, 10_000, 10_000, null), "Player");
        world.SetEntities([self, .. hostiles]);
        prepare?.Invoke(world);

        using var directory = new TemporaryDirectory();
        var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
            if (timeline is not null)
            {
                for (var i = overrides.Count - 1; i >= 0; i--)
                {
                    if (overrides[i].ServiceType == typeof(ICombatTimeline))
                        overrides.RemoveAt(i);
                }
                overrides.AddSingleton<ICombatTimeline>(new StaticCombatTimeline(timeline));
            }
        });

        try
        {
            var manager = App.Resolve<RotationManager>();
            InstallSummonerPackage(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var settings = App.Resolve<Configuration>().TargetSelector;
            settings.Enabled = false;
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;
            combat.IsAoeEnabled = !disableAoe;
            combat.IsBurstEnabled = true;
            if (enableProactiveAttack)
                combat.IsProactiveAttackEnabled = true;

            var confirmed = new Dictionary<AttemptId, ActionAttempt>();
            for (var elapsed = 0; elapsed < duration; elapsed += FrameMs)
            {
                world.Advance(FrameMs);
                if (timeline is not null && world.Encounter.InCombat == true)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                if (countdownMs is { } countdown && elapsed < countdown && elapsed + FrameMs >= countdown)
                    world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0, CountdownRemainingMs = null });
                if (startsOutOfCombat && world.Encounter.InCombat == false && world.TotalDamageDealt > 0)
                    world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0 });

                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
                foreach (var attempt in combat.Snapshot.Attempts)
                {
                    if (attempt.State == ActionAttemptState.Confirmed)
                        confirmed.TryAdd(attempt.Id, attempt);
                }
            }

            Assert.Equal(0u, world.LastFailureActionId);
            Assert.DoesNotContain(combat.Snapshot.Attempts,
                action => action.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
            inspect?.Invoke(world);
            if (inspectRotation is not null)
                inspectRotation(Assert.IsType<LoadedRotation>(manager.Snapshot.CurrentRotation).Rotation, combat.Snapshot.Epoch);
            return confirmed.Values.OrderBy(x => x.SubmittedAtMs).ToArray();
        }
        finally
        {
            core.Dispose();
        }
    }

    private static CombatFrame MitigationFrame(IRotationCallbackHost rotation, int casterDistance = 15) => default(CombatFrame) with
    {
        Header = new(500, 1, 1),
        Player = default(PlayerSnapshot) with
        {
            JobId = JobId.Summoner, ObjectId = 1, Level = 100, IsDead = false,
            PositionYalms = Vector3.Zero, HitboxRadiusYalms = 0.5f
        },
        CurrentTarget = new(Dummy),
        Encounter = default(EncounterSnapshot) with { IsPvp = false, InCombat = true, DutyState = DutyState.InProgress },
        ExecutionWindow = default(ExecutionWindow) with { RemainingWeaveCapacity = 2, WeaveLockBudgetMs = 600 },
        JobGauge = new JobGaugePayload(JobGaugeKind.Summoner, 1, null)
        {
            Summoner = new SummonerGauge(0, 0, 0, 0, false, SummonerPet.Carbuncle, SummonerPetGlam.Carbuncle,
                SummonerAttunement.None, true, false, false, false, false, false, false, false)
        },
        EnemyList = new(Availability.Available, new[] { new EnemyListEntry(Dummy, 0) }),
        Entities = new[]
        {
            default(EntitySnapshot) with
            {
                ObjectId = Dummy, Category = CombatEntityCategory.Hostile, IsTargetable = true, IsHostile = true,
                IsDead = false, InCombat = true, PositionYalms = new Vector3(casterDistance, 0, 0), HitboxRadiusYalms = 0.5f
            }
        },
        ActionStates = rotation.ActionCatalog.Entries.Where(entry => entry.CanonicalId is 7559 or 7560 or 25799)
            .Select(entry => default(ActionStateSnapshot) with
            {
                ActionKey = entry.Key, CanonicalId = entry.CanonicalId, ResolvedId = entry.CanonicalId,
                Availability = Availability.Available, IsUnlocked = true, IsUsable = true, IsOffCooldown = true
            }).ToArray()
    };

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }

    private sealed class StaticCombatTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }
}
