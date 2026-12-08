using System.Numerics;
using System.Reflection;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Machinist;
using AEAssist4.JobPack.Warrior;
using AEAssist4.JobPack.WhiteMage;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证公共查询原语 <c>AEAssist4.ACR.Common</c> 与跨包一致化修复及机工稳定性修复的行为。</summary>
public sealed class AcrCommonTests
{
    private const ulong PlayerId = 1;
    private const ulong TargetId = 10;

    [Theory]
    [InlineData(JobId.Machinist, false, false, false, 90, null, true, 90)]
    [InlineData(JobId.Machinist, null, null, false, 100, null, true, 100)]
    [InlineData(JobId.Machinist, false, false, true, 100, (byte)70, true, 70)]
    [InlineData(JobId.Bard, false, false, false, 100, null, false, 100)]
    [InlineData(JobId.Machinist, true, false, false, 100, null, false, 100)]
    [InlineData(JobId.Machinist, false, true, false, 100, null, false, 100)]
    [InlineData(JobId.Machinist, false, false, false, 0, null, false, 0)]
    public void RoutineGuardValidatesJobAlivePvpAndSyncedLevel(
        JobId job,
        bool? isDead,
        bool? isPvp,
        bool isSynced,
        byte playerLevel,
        byte? syncedLevel,
        bool expectedActive,
        byte expectedLevel)
    {
        var frame = BaseFrame() with
        {
            Player = BasePlayer(job, playerLevel, isDead),
            Encounter = BaseEncounter(isPvp, isSynced, syncedLevel),
        };

        var active = RoutineGuard.TryActiveLevel(frame, JobId.Machinist, 1, 100, out var level);

        Assert.Equal(expectedActive, active);
        Assert.Equal(expectedLevel, level);
    }

    [Fact]
    public void ActionReadyQueryEnforcesAoeDisabledReplacementAndNativeTarget()
    {
        var aoeEntry = new ActionCatalogEntry(new("aoe"), ActionKind.Gcd, 100, ActionTargetCompatibility.Hostile, RequiresReplacementResolution: false)
        {
            IsOffensiveAoe = true,
        };
        var state = new ActionStateSnapshot(
            aoeEntry.Key, Availability.Available, 100, 100, true, true, 2_500, 0, 1, 1, 0, 0, 600, 0, 25, ActionTargetCompatibility.Hostile)
        {
            NativeAcceptedTargetObjectId = TargetId,
        };

        var enabledFrame = BaseFrame() with { ActionStates = new[] { state }, AoeDisabled = false };
        var disabledFrame = enabledFrame with { AoeDisabled = true };

        Assert.True(ActionReadyQuery.IsReady(enabledFrame, aoeEntry));
        Assert.False(ActionReadyQuery.IsReady(disabledFrame, aoeEntry));
        Assert.True(ActionReadyQuery.TryReadyResolved(state, aoeEntry, aoeDisabled: false, out var resolvedId));
        Assert.Equal(100u, resolvedId);
        Assert.True(ActionReadyQuery.AcceptsNativeTarget(state, TargetId));
        Assert.False(ActionReadyQuery.AcceptsNativeTarget(state, TargetId + 1));
    }

    [Fact]
    public void TargetQueryFallsBackToNativeAcceptedFriendlyTarget()
    {
        var friendlyTarget = HostileEntity(TargetId, new(0, 0, 5)) with
        {
            Category = CombatEntityCategory.Friendly,
            IsHostile = false,
        };
        var actionKey = new ActionCatalogKey("test-attack");
        var acceptedAction = new ActionStateSnapshot(
            actionKey, Availability.Available, 1, 1, true, true, 2_500, 0, 1, 1, 0, 0, 600, 0, 25, ActionTargetCompatibility.Hostile)
        {
            NativeAcceptedTargetObjectId = TargetId,
        };

        var withoutNative = BaseFrame() with
        {
            CurrentTarget = new(TargetId),
            Entities = new[] { friendlyTarget },
            ActionStates = Array.Empty<ActionStateSnapshot>(),
        };
        Assert.False(TargetQuery.TryAttackTarget(withoutNative, out _, out _, 25f));

        var withNative = withoutNative with { ActionStates = new[] { acceptedAction } };
        Assert.True(TargetQuery.TryAttackTarget(withNative, out var resolvedTarget, out var nativeId, 25f));
        Assert.Equal(TargetId, resolvedTarget.ObjectId);
        Assert.Equal(TargetId, nativeId);
    }

    [Fact]
    public void CircleCountsEnemiesWithoutUsingDirectTargetAdmission()
    {
        var admittedEnemy = HostileEntity(20, new(0, 0, 3));
        var blockedEnemy = HostileEntity(21, new(0, 0, 4));
        var unlistedEnemy = HostileEntity(22, new(0, 0, 4));
        var farEnemy = HostileEntity(23, new(0, 0, 20));
        var circleFrame = BaseFrame() with
        {
            Header = new(1_000, 1, 1),
            CurrentTarget = new(20),
            Entities = new[] { admittedEnemy, blockedEnemy, unlistedEnemy, farEnemy,
                HostileEntity(24, Vector3.Zero) with { IsDead = true },
                HostileEntity(25, Vector3.Zero) with { IsTargetable = false } },
            EnemyList = new EnemyListSnapshot(Availability.Available, new[]
            {
                new EnemyListEntry(20, 100),
                new EnemyListEntry(21, 90),
                new EnemyListEntry(23, 80),
            }),
            BlockedTargets = new[] { new BlockedTarget(21, 5_000) },
        };

        Assert.Equal(TargetAdmission.Blocked, TargetSelection.Admit(circleFrame, blockedEnemy.ObjectId));
        Assert.Equal(TargetAdmission.NotListed, TargetSelection.Admit(circleFrame, unlistedEnemy.ObjectId));
        Assert.Equal(3, TargetQuery.CountHostileInCircle(circleFrame.Entities.Span, Vector3.Zero, 8f));
    }

    [Fact]
    public void PartyQueryRejectsBlockedAlliesUntilBlockExpires()
    {
        var ally = new PartyMemberSnapshot(2, 20, JobId.Paladin, 100, 50_000, 100_000, 10_000, 10_000, false)
        {
            Role = JobRole.Tank,
            PositionYalms = new Vector3(10, 0, 0),
            HitboxRadiusYalms = 0.5f,
            IsTargetable = true,
        };

        var blockedFrame = BaseFrame() with
        {
            Header = new(1_000, 1, 1),
            BlockedTargets = new[] { new BlockedTarget(20, 2_000) },
        };
        var expiredBlockFrame = blockedFrame with { Header = new(2_500, 1, 1) };

        Assert.False(PartyQuery.IsAllyReachable(blockedFrame, ally, 25f));
        Assert.True(PartyQuery.IsAllyReachable(expiredBlockFrame, ally, 25f));
        Assert.False(PartyQuery.IsAllyReachable(expiredBlockFrame, ally, 5f));
    }

    [Fact]
    public void RaidBuffQueryDistinguishesOwnAndTeammateBuffsAndChecksBufferJobs()
    {
        var frame = BaseFrame() with
        {
            Party = new[]
            {
                new PartyMemberSnapshot(2, 20, JobId.Dragoon, 100, 100, 100, 10_000, 10_000, false),
            },
            Statuses = new[]
            {
                new StatusSnapshot(PlayerId, 141, PlayerId, 15_000, 1),
                new StatusSnapshot(PlayerId, 786, 20, 12_000, 1),
                new StatusSnapshot(TargetId, 3849, 21, 18_000, 1),
            },
        };

        Assert.True(RaidBuffQuery.HasPartyBuffer(frame));
        Assert.Equal(18_000, RaidBuffQuery.ActiveRemainingMs(frame, TargetId, excludePlayerSource: false));
        Assert.Equal(18_000, RaidBuffQuery.ActiveRemainingMs(frame, TargetId, excludePlayerSource: true));
        Assert.Equal(12_000, RaidBuffQuery.ActiveRemainingMs(frame, null, excludePlayerSource: true));
        Assert.Equal(15_000, RaidBuffQuery.ActiveRemainingMs(frame, null, excludePlayerSource: false));

        var onlySelfBuff = frame with
        {
            Statuses = new[] { new StatusSnapshot(PlayerId, 141, PlayerId, 15_000, 1) },
        };
        Assert.Equal(0, RaidBuffQuery.ActiveRemainingMs(onlySelfBuff, TargetId, excludePlayerSource: true));
    }

    [Fact]
    public void RangedMitigationQueryRejectsExpiredImpactAndDetectsMutuallyExclusiveStatuses()
    {
        var frame = BaseFrame() with
        {
            Header = new(5_000, 1, 1),
            Statuses = new[] { new StatusSnapshot(PlayerId, RangedMitigationQuery.ShieldSambaStatus, 22, 8_000, 1) },
        };

        Assert.False(RangedMitigationQuery.TryTimeToImpactMs(frame, new MitigationRequest(TargetId, 1, 5_000), out _));
        Assert.False(RangedMitigationQuery.TryTimeToImpactMs(frame, new MitigationRequest(TargetId, 1, 4_500), out _));
        Assert.True(RangedMitigationQuery.TryTimeToImpactMs(frame, new MitigationRequest(TargetId, 1, 8_000), out var remaining));
        Assert.Equal(3_000, remaining);
        Assert.True(RangedMitigationQuery.IsCoveredByRangedPartyMitigation(frame, remaining));
        Assert.False(RangedMitigationQuery.IsCoveredByRangedPartyMitigation(frame, 9_000));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(null, true)]
    public void BardResolverBlocksPvpAndAllowsNonPvpOrUnknown(bool? isPvp, bool expectsDecision)
    {
        var resolver = new BardResolver(
            new BardObservation(),
            new BardControl(),
            new BardSessionMemory(),
            new BardRecoveryController(),
            new BardDiagnostics(),
            new PlanConstraintSet());
        var config = new BardResolverConfig
        {
            Timeline = BardTimeline.Empty,
            IronJawsSafetyMs = 0,
        };

        var harness = new HeadlessCombatHarness { NowMs = 3_000 };
        harness.Encounter = harness.Encounter with { IsPvp = isPvp };
        harness.ConfigureActions([.. BardActions.Catalog.Entries.Select(entry => new ActionSamplerEntry(
            entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution))]);
        harness.Entities.Clear();
        harness.Entities.Add(HostileEntity(TargetId, new(0, 0, 5)));
        harness.CurrentTarget = new CurrentTargetSnapshot(TargetId);

        ICombatFrame captured = null!;
        Assert.True(harness.Publish(frame =>
        {
            captured = frame with
            {
                ExecutionWindow = new ExecutionWindow(
                    GcdCycle: 1, GcdDurationMs: 2_500, GcdRemainingMs: 0, GcdQueueOpenMs: 0,
                    AnimationLockRemainingMs: 0, EstimatedLatencyMs: 0, SafetyMarginMs: 0,
                    WeaveLockBudgetMs: 600, WeavesThatFit: 2, AllowedWeaves: 2,
                    ConfirmedWeaveCount: 0, SubmittedWeaveReservations: 0, SubmittedReservations: 0,
                    RemainingWeaveCapacity: 2, CanSubmitGcd: true, OgcdQueueOpen: true,
                    CanSubmitOgcd: true, SecondHalfOpen: false, ClosedForCycle: false),
            };
        }));

        var gcd = resolver.ResolveGcd(captured, context: null, in config);
        var ogcd = resolver.ResolveOgcd(captured, context: null, in config);

        if (expectsDecision)
        {
            Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        }
        else
        {
            Assert.Equal(ResolverOutcome.NoDecision, gcd.Outcome);
            Assert.Equal(ResolverOutcome.NoDecision, ogcd.Outcome);
        }
    }

    [Fact]
    public void BardMitigationIgnoresExpiredImpactAndObservationDetectsTeammateRaidBuffOffPhase()
    {
        var troubadourKey = BardActions.Of(BardAction.Troubadour).Key;
        var expiredFrame = BaseFrame() with
        {
            Header = new(5_000, 1, 1),
            Player = BasePlayer(JobId.Bard, 100, isDead: false),
            ActionStates = new[]
            {
                new ActionStateSnapshot(
                    troubadourKey, Availability.Available, 7405, 7405, true, true, 90_000, 0, 1, 1, 0, 0, 600, 0, 0, ActionTargetCompatibility.Self),
            },
        };

        var expiredResult = BardAiCommands.SelectMitigation(expiredFrame, new ResolverContext(1, default), new MitigationRequest(TargetId, 1, 5_000));
        Assert.Null(expiredResult);

        var observation = new BardObservation { PartyWindowStartMs = 5_000 };
        var offPhaseOwnBuff = expiredFrame with
        {
            Header = new(40_000, 1, 1),
            CurrentTarget = new(TargetId),
            Statuses = new[] { new StatusSnapshot(PlayerId, 141, PlayerId, 15_000, 1) },
            Encounter = BaseEncounter(isPvp: false, isSynced: false, syncedLevel: null) with { InCombat = true },
        };
        observation.Refresh(offPhaseOwnBuff);
        Assert.False(observation.State.PartyBuffActive);

        var offPhaseTeammateBuff = offPhaseOwnBuff with
        {
            Header = new(41_000, 1, 1),
            Statuses = new[] { new StatusSnapshot(PlayerId, 786, 20, 15_000, 1) },
        };
        observation.Refresh(offPhaseTeammateBuff);
        Assert.True(observation.State.PartyBuffActive);
        Assert.Equal(0, observation.State.NextPartyBuffMs);
    }

    [Fact]
    public void MachinistInvalidRobotBatteryFallsBackToAutomaticModeWithoutThrowing()
    {
        WithLoadedPackage("MachinistAI", "ai.mch", (_, rotation) =>
        {
            var ogcdReg = Assert.Single(rotation.Resolvers, r => r.Lane == ResolverLane.Ogcd);
            var ogcd = rotation.ResolverHandlers[ogcdReg.Key];
            var robotEntry = Assert.Single(rotation.ActionCatalog.Entries, e => e.CanonicalId == MachinistJobFacts.RookAutoturret);
            var splitEntry = Assert.Single(rotation.ActionCatalog.Entries, e => e.CanonicalId == MachinistJobFacts.SplitShot);

            var baseFrame = BaseFrame() with
            {
                Header = new(2_000, 1, 1),
                Player = BasePlayer(JobId.Machinist, 100, isDead: false) with { Combo = new ComboSnapshot(0, 0) },
                CurrentTarget = new(TargetId),
                Entities = new[] { HostileEntity(TargetId, new(0, 0, 5)) },
                ExecutionWindow = OpenWindow(),
                ActionStates = new[]
                {
                    ReadyState(robotEntry, MachinistJobFacts.AutomatonQueen),
                    ReadyState(splitEntry, MachinistJobFacts.HeatedSplitShot),
                },
            };

            var badContext = new ResolverContext(1, default, new Dictionary<string, SettingValue>(StringComparer.Ordinal)
            {
                ["robot-battery"] = SettingValue.FromOptionKey("corrupted-value"),
                ["wildfire-boss-only"] = SettingValue.FromBool(false),
            });

            // 60 电能且非爆发：自动模式保留人偶，不会因非法字符串抛 FormatException。
            var holdFrame = baseFrame with
            {
                BurstDisabled = true,
                JobGauge = new(JobGaugeKind.Machinist, 1, null) { Machinist = new(0, 60, false, false, 0, 0, 0) },
            };
            var holdResult = ogcd(holdFrame, badContext);
            Assert.Equal(ResolverOutcome.NoDecision, holdResult.Outcome);

            // 100 电能：自动模式立即召唤人偶防溢出。
            var capFrame = holdFrame with
            {
                JobGauge = new(JobGaugeKind.Machinist, 1, null) { Machinist = new(0, 100, false, false, 0, 0, 0) },
            };
            var summonResult = ogcd(capFrame, badContext);
            Assert.Equal(ResolverOutcome.Execute, summonResult.Outcome);
            Assert.Equal(robotEntry.Key, summonResult.Intent.ActionKey);
        });
    }

    [Fact]
    public void MachinistPreviewFrameForwardsAllFlagsAndHandlesMoreThan256Actions()
    {
        WithLoadedPackage("MachinistAI", "ai.mch", (assembly, rotation) =>
        {
            var aoeSelector = rotation.AoeTargeting;
            Assert.NotNull(aoeSelector);

            var spreadEntry = Assert.Single(rotation.ActionCatalog.Entries, e => e.CanonicalId == MachinistJobFacts.SpreadShot);
            var splitEntry = Assert.Single(rotation.ActionCatalog.Entries, e => e.CanonicalId == MachinistJobFacts.SplitShot);

            // 构造超过旧固定上限（256）的动作状态数组，验证 PreviewFrame 按需扩容不抛异常。
            var actions = new ActionStateSnapshot[300];
            actions[0] = ReadyState(spreadEntry, MachinistJobFacts.Scattergun);
            actions[1] = ReadyState(splitEntry, MachinistJobFacts.HeatedSplitShot);
            for (var i = 2; i < actions.Length; i++)
                actions[i] = new ActionStateSnapshot(new($"extra-{i}"), Availability.Available, (uint)(90_000 + i), (uint)(90_000 + i), true, true, 0, 0, 1, 1, 0, 0, 600, 0, 25, ActionTargetCompatibility.Hostile);

            var enemies = new[]
            {
                HostileEntity(11, new(0, 0, 6)),
                HostileEntity(12, new(1, 0, 7)),
                HostileEntity(13, new(-1, 0, 7)),
            };

            var source = new SpyCombatFrame(BaseFrame() with
            {
                Header = new(3_000, 1, 1),
                Player = BasePlayer(JobId.Machinist, 100, isDead: false) with { Combo = new ComboSnapshot(0, 0) },
                CurrentTarget = new(11),
                Entities = enemies,
                ActionStates = actions,
                ExecutionWindow = OpenWindow(),
                AutoMitigationEnabled = true,
                BurstDisabled = true,
                AoeDisabled = false,
                AoeTargeting = new AoeTargetingDecision(11, splitEntry.Key, 100, 2),
            }, reachabilityResult: true);

            var targetingContext = new AoeTargetingContext(
                new[] { new AoeTargetCandidate(enemies[0], 10), new AoeTargetCandidate(enemies[1], 10) },
                enemies,
                ReadOnlyMemory<EntitySnapshot>.Empty,
                11);
            var decision = aoeSelector!(source, new ResolverContext(1, default), targetingContext);
            Assert.True(decision.IsValid);
            Assert.Equal(spreadEntry.Key, decision.ActionKey);

            // 核实 PreviewFrame 显式转发全部 ICombatFrame 默认接口成员（BurstDisabled/AutoMitigationEnabled/AoeDisabled/IsActionTargetReachable）
            // 并将 EntityIndex/AoeTargeting 显式置空以匹配替换后的敌人切片。
            var previewType = assembly.GetType("AEAssist.ACR.MachinistAI.MachinistTargeting+PreviewFrame", throwOnError: true)!;
            var preview = (ICombatFrame)Activator.CreateInstance(previewType)!;
            previewType.GetMethod("Prepare")!.Invoke(preview, [source, (ReadOnlyMemory<EntitySnapshot>)enemies]);
            previewType.GetMethod("SetTarget")!.Invoke(preview, [enemies[0]]);

            Assert.Equal(300, preview.ActionStates.Length);
            Assert.True(preview.BurstDisabled);
            Assert.True(preview.AutoMitigationEnabled);
            Assert.False(preview.AoeDisabled);
            Assert.True(preview.IsActionTargetReachable(spreadEntry.Key, 11));
            Assert.True(preview.EntityIndex.IsEmpty);
            Assert.False(preview.AoeTargeting.IsValid);
        });
    }

    [Fact]
    public void WarriorShirkCommandSkipsBlockedTankAndWhiteMageAttacksNativeAcceptedFriendlyTarget()
    {
        WithLoadedPackage("WarriorAI", "ai.war", (_, rotation) =>
        {
            var shirk = rotation.CommandHandlers["ShirkOtherTank"];
            var shirkEntry = Assert.Single(rotation.ActionCatalog.Entries, e => e.CanonicalId == WarriorActions.Shirk.CanonicalId);
            var blockedTank = new PartyMemberSnapshot(2, 20, JobId.Paladin, 100, 100, 100, 10_000, 10_000, false)
            {
                Role = JobRole.Tank,
                PositionYalms = new Vector3(10, 0, 0),
                HitboxRadiusYalms = 0.5f,
                IsTargetable = true,
            };
            var clearTank = blockedTank with { Slot = 3, ObjectId = 21 };

            var frame = BaseFrame() with
            {
                Header = new(1_000, 1, 1),
                Player = BasePlayer(JobId.Warrior, 100, isDead: false),
                Encounter = BaseEncounter(isPvp: false, isSynced: false, syncedLevel: null) with { InCombat = true },
                Party = new[] { blockedTank, clearTank },
                BlockedTargets = new[] { new BlockedTarget(20, 5_000) },
                ActionStates = new[] { ReadyState(shirkEntry, shirkEntry.CanonicalId) with { IsOffCooldown = true } },
            };

            var result = shirk(frame, new NamedCommandContext(1, default));
            Assert.Equal(NamedCommandOutcome.Execute, result.Outcome);
            Assert.Equal(ActionTarget.ForObjectId(21UL), result.Intent.Target);
        });

        WithLoadedPackage("WhiteMageAI", "ai.whm", (_, rotation) =>
        {
            var gcdReg = Assert.Single(rotation.Resolvers, r => r.Lane == ResolverLane.Gcd);
            var gcd = rotation.ResolverHandlers[gcdReg.Key];
            var fillerEntry = Assert.Single(rotation.ActionCatalog.Entries, e => e.CanonicalId == WhiteMageActions.Filler.CanonicalId);
            var friendlyMechanicTarget = HostileEntity(TargetId, new(0, 0, 8)) with
            {
                Category = CombatEntityCategory.Friendly,
                IsHostile = false,
            };

            var frame = BaseFrame() with
            {
                Header = new(1_000, 1, 1),
                Player = BasePlayer(JobId.WhiteMage, 100, isDead: false),
                CurrentTarget = new(TargetId),
                Entities = new[] { friendlyMechanicTarget },
                ExecutionWindow = OpenWindow(),
                ActionStates = new[]
                {
                    ReadyState(fillerEntry, 25859) with { NativeAcceptedTargetObjectId = TargetId },
                },
            };

            var result = gcd(frame, new ResolverContext(1, default, new Dictionary<string, SettingValue>(StringComparer.Ordinal)
            {
                ["heal"] = SettingValue.FromBool(false),
                ["esuna"] = SettingValue.FromBool(false),
            }));
            Assert.Equal(ResolverOutcome.Execute, result.Outcome);
            Assert.Equal(fillerEntry.Key, result.Intent.ActionKey);
            Assert.Equal(ActionTarget.ForObjectId(TargetId), result.Intent.Target);
        });
    }

    private static void WithLoadedPackage(string folder, string rotationId, Action<Assembly, FrozenRotation> verify)
    {
        var entryPath = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder, $"{folder}.dll");
        var alc = new PackageAssemblyLoadContext(entryPath, PackageSessionKey.Create($"common-test-{folder}"));
        try
        {
            var assembly = alc.ResolveManagedAssembly(new AssemblyName(folder))!;
            var packageType = assembly.GetTypes().Single(t => !t.IsAbstract && typeof(IRoutinePackage).IsAssignableFrom(t));
            var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
            var frozen = package.CreateRotation(new RotationId(rotationId)).Freeze();
            try
            {
                verify(assembly, frozen);
            }
            finally
            {
                frozen.ClearDelegates();
            }
        }
        finally
        {
            alc.Unload();
        }
    }

    private static CombatFrame BaseFrame() => new(
        new CombatFrameHeader(1_000, 1, 1),
        BasePlayer(JobId.Machinist, 100, isDead: false),
        new CurrentTargetSnapshot(null),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        BaseEncounter(isPvp: false, isSynced: false, syncedLevel: null),
        default,
        default,
        default,
        default,
        default);

    private static PlayerSnapshot BasePlayer(JobId job, byte level, bool? isDead) => new(
        PlayerId, job, level, Vector3.Zero, 0, 100_000, 100_000, 10_000, 10_000,
        IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
        IsDead: isDead, InCombat: true, CurrentTargetObjectId: null)
    {
        HitboxRadiusYalms = 0.5f,
    };

    private static EncounterSnapshot BaseEncounter(bool? isPvp, bool isSynced, byte? syncedLevel) => new(
        InCombat: true,
        CombatElapsedMs: 10_000,
        CountdownRemainingMs: null,
        TerritoryId: 1,
        ContentId: 1,
        DutyState.InProgress,
        WeatherId: 1,
        IsPvp: isPvp,
        IsHighEndDuty: true,
        IsLevelSynced: isSynced,
        SyncedLevel: syncedLevel);

    private static EntitySnapshot HostileEntity(ulong objectId, Vector3 position) => new(
        objectId, 1, CombatEntityCategory.Hostile, position, 1f, 0,
        null, false, null, null,
        IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
        CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: PlayerId);

    private static ExecutionWindow OpenWindow() => new(
        GcdCycle: 1, GcdDurationMs: 2_500, GcdRemainingMs: 0, GcdQueueOpenMs: 500,
        AnimationLockRemainingMs: 0, EstimatedLatencyMs: 0, SafetyMarginMs: 0,
        WeaveLockBudgetMs: 600, WeavesThatFit: 2, AllowedWeaves: 2,
        ConfirmedWeaveCount: 0, SubmittedWeaveReservations: 0, SubmittedReservations: 0,
        RemainingWeaveCapacity: 2, CanSubmitGcd: true, OgcdQueueOpen: true,
        CanSubmitOgcd: true, SecondHalfOpen: false, ClosedForCycle: false);

    private static ActionStateSnapshot ReadyState(ActionCatalogEntry entry, uint resolvedId) => new(
        entry.Key, Availability.Available, entry.CanonicalId, resolvedId, true, true,
        2_500, 0, 1, 1, 0, 0, 600, 0, 25, entry.TargetCompatibility,
        IsOffCooldown: true, IsResourceSufficient: true);

    private sealed class SpyCombatFrame(CombatFrame inner, bool? reachabilityResult) : ICombatFrame
    {
        public CombatFrameHeader Header => inner.Header;
        public PlayerSnapshot Player => inner.Player;
        public CurrentTargetSnapshot CurrentTarget => inner.CurrentTarget;
        public ReadOnlyMemory<PartyMemberSnapshot> Party => inner.Party;
        public ReadOnlyMemory<EntitySnapshot> Entities => inner.Entities;
        public ReadOnlyMemory<StatusSnapshot> Statuses => inner.Statuses;
        public JobGaugePayload? JobGauge => inner.JobGauge;
        public ReadOnlyMemory<ActionStateSnapshot> ActionStates => inner.ActionStates;
        public bool? IsActionTargetReachable(ActionCatalogKey action, ulong targetObjectId) => reachabilityResult;
        public EncounterSnapshot Encounter => inner.Encounter;
        public ExecutionWindow ExecutionWindow => inner.ExecutionWindow;
        public CombatEventBatch Events => inner.Events;
        public ExecutionHistory ExecutionHistory => inner.ExecutionHistory;
        public PriorityRequestHistory PriorityRequestHistory => inner.PriorityRequestHistory;
        public TargetMemorySnapshot TargetMemory => inner.TargetMemory;
        public ActionStateIndex ActionIndex => inner.ActionIndex;
        public StatusIndex StatusIndex => inner.StatusIndex;
        public EntityIndex EntityIndex => inner.EntityIndex;
        public EnemyListSnapshot EnemyList => inner.EnemyList;
        public ReadOnlyMemory<BlockedTarget> BlockedTargets => inner.BlockedTargets;
        public AoeTargetingDecision AoeTargeting => inner.AoeTargeting;
        public bool AutoMitigationEnabled => inner.AutoMitigationEnabled;
        public bool BurstDisabled => inner.BurstDisabled;
        public bool AoeDisabled => inner.AoeDisabled;
    }
}
