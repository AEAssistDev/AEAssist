using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.TargetSelector;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴独立选敌规则：条件目录、权重叠加、排除、阶段/时间窗与硬门槛。
public sealed class TargetRuleEvaluationTests
{
    [Fact]
    public void RankerAddsIndependentRuleWeightsAndAppliesExclusion()
    {
        var frame = Frame(
            [
                Enemy(11, 1) with { DataId = 100, CurrentHp = 40, MaxHp = 100 },
                Enemy(12, 5) with { DataId = 101, CurrentHp = 90, MaxHp = 100 },
            ],
            [11, 12]);
        var settings = new TargetSelectorSettings { Priority = TargetSelectorPriority.Nearest };
        var ranker = new EnemyTargetRanker([]);

        TimelineTargetRule[] rules =
        [
            new("prefer-b", 10, when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }),
            new("high-hp", 50, when: new TargetRuleCondition(TargetRuleConditionKind.HpPercent) { Gte = 80 }),
            new("demote-near", -20, when: new TargetRuleCondition(TargetRuleConditionKind.Distance) { Lte = 2 }),
        ];
        Assert.Equal(12UL, ranker.Pick(frame, settings, false, out _, targetRules: rules)?.ObjectId);

        TimelineTargetRule[] exclusion =
        [
            new("exclude-b", 0, exclude: true, when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }),
        ];
        Assert.Equal(11UL, ranker.Pick(frame, settings, false, out _, targetRules: exclusion)?.ObjectId);
    }

    [Fact]
    public void RuleWeightCannotOverrideTargetableAndRangeHardGates()
    {
        var frame = Frame(
            [
                Enemy(11, 5) with { DataId = 100 },
                Enemy(12, 10) with { DataId = 101, IsTargetable = false },
                Enemy(13, 40) with { DataId = 102 },
            ],
            [11, 12, 13]);
        TimelineTargetRule[] rules =
        [
            new("huge-untargetable", 10000, when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }),
            new("huge-out-of-range", 10000, when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [102] }),
        ];
        var picked = new EnemyTargetRanker([]).Pick(
            frame, new TargetSelectorSettings { Priority = TargetSelectorPriority.Nearest }, false, out _, targetRules: rules);
        Assert.Equal(11UL, picked?.ObjectId);
    }

    [Fact]
    public void RulesRequireMatchingPhaseAndWindow()
    {
        var frame = Frame(
            [
                Enemy(11, 1) with { DataId = 100 },
                Enemy(12, 6) with { DataId = 101 },
            ],
            [11, 12],
            combatElapsedMs: 5_000);
        var settings = new TargetSelectorSettings { Priority = TargetSelectorPriority.Nearest };
        var ranker = new EnemyTargetRanker([]);
        TimelineTargetRule[] rules =
        [
            new(
                "prefer-b",
                50,
                phases: ["p2"],
                windowStartMs: 1_000,
                windowEndMs: 9_000,
                when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }),
        ];

        Assert.Equal(11UL, ranker.Pick(frame, settings, false, out _, targetRules: rules, phaseId: "p1")?.ObjectId);
        Assert.Equal(12UL, ranker.Pick(frame, settings, false, out _, targetRules: rules, phaseId: "p2")?.ObjectId);

        var outsideWindow = frame with { Encounter = frame.Encounter with { CombatElapsedMs = 9_500 } };
        Assert.Equal(11UL, ranker.Pick(outsideWindow, settings, false, out _, targetRules: rules, phaseId: "p2")?.ObjectId);

        TimelineTargetRule[] drifting =
        [
            new(
                "prefer-b-with-drift",
                50,
                phases: ["p2"],
                windowStartMs: 1_000,
                windowEndMs: 9_000,
                driftMs: 1_000,
                when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }),
        ];
        Assert.Equal(12UL, ranker.Pick(outsideWindow, settings, false, out _, targetRules: drifting, phaseId: "p2")?.ObjectId);
    }

    [Fact]
    public void ConditionCatalogMatchesFrameAndEntityFacts()
    {
        var entity = Enemy(11, 3) with
        {
            DataId = 100,
            BattleNpcNameId = 200,
            IsBoss = true,
            IsDummy = false,
            IsHostile = true,
            InCombat = true,
            CurrentHp = 25,
            MaxHp = 100,
            CurrentTargetObjectId = 1,
            FateId = 77,
            IsCasting = true,
            CastActionId = 555,
            CastRemainingMs = 1_500,
            IsCastInterruptible = true,
            AttackMarkerNumber = 3,
            HasIgnoreMarker = true,
        };
        var frame = Frame(
            [entity, Enemy(12, 9)],
            [11, 12],
            statuses:
            [
                new StatusSnapshot(11, 777, null, 2_000, 2),
                new StatusSnapshot(1, 888, null, 1_200, null),
            ]);

        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [100] }));
        Assert.False(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.BnpcNameId) { Ids = [200] }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.InEnemyList)));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.IsBoss)));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.IsHostile)));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.InCombat)));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.HpPercent) { Lte = 25 }));
        Assert.False(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.HpPercent) { Gte = 30 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.CurrentHp) { Lte = 25 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.MaxHp) { Gte = 100 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Distance) { Lte = 3 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Status)
        {
            Value = 777,
            MinStacks = 2,
            MaxStacks = 2,
            MinRemainingMs = 1_000,
        }));
        Assert.False(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Status) { Value = 777, MinStacks = 3 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Status)
        {
            Value = 888,
            StatusScope = TargetRuleStatusScope.Player,
        }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Marker) { AttackMarker = 3 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Marker) { Flag = true }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Casting)
        {
            Value = 555,
            Flag = true,
            MinRemainingMs = 1_000,
        }));
        Assert.False(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Casting) { Flag = false }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.TargetingParty)));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.FateId) { Value = 77 }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.All)
        {
            Children =
            [
                new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [100] },
                new TargetRuleCondition(TargetRuleConditionKind.HpPercent) { Lte = 25 },
            ],
        }));
        Assert.False(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Any)
        {
            Children =
            [
                new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] },
                new TargetRuleCondition(TargetRuleConditionKind.IsDummy),
            ],
        }));
        Assert.True(Matches(frame, entity, new TargetRuleCondition(TargetRuleConditionKind.Not)
        {
            Children = [new TargetRuleCondition(TargetRuleConditionKind.IsDummy)],
        }));
    }

    [Fact]
    public void TargetSelectorConsumesScheduleRulesAndReevaluatesImmediatelyOnPhaseChange()
    {
        var config = new Configuration();
        config.TargetSelector.Enabled = true;
        config.TargetSelector.Priority = TargetSelectorPriority.Nearest;
        var memTarget = DispatchProxyStub.Create<IMemApiTarget>((method, _) => method.Name switch
        {
            nameof(IMemApiTarget.TrySetHostileTarget) => true,
            nameof(IMemApiTarget.CanAttackUnflaggedBattleNpc) => false,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var timeline = new CombatTimelineService();
        var selector = new TargetSelectorService(config, memTarget, [], null, timeline);
        var phaseGraph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase("p1", null, null, [], [], [], []),
            new TimelinePhase("p2", null, null, [], [], [], []),
        ]);
        var schedule = new TimelineSchedule(60_000, [], [], [], [], [], phaseGraph,
        [
            new TimelineTargetRule(
                "prefer-b",
                50,
                phases: ["p2"],
                when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [20] }),
        ]);
        timeline.Set(schedule);
        timeline.SetPhaseState(new TimelinePhaseState("p1", 0, 0));

        var entities = new[]
        {
            Enemy(10, 5) with { DataId = 10 },
            Enemy(20, 10) with { DataId = 20 },
        };
        Assert.True(selector.TrySelectTarget(Frame(entities, [10, 20], atMs: 1_000), out var picked));
        Assert.Equal(10UL, picked);

        timeline.SetPhaseState(new TimelinePhaseState("p2", 16, 1));
        Assert.True(selector.TrySelectTarget(Frame(entities, [10, 20], atMs: 1_016), out picked));
        Assert.Equal(20UL, picked);
    }

    [Fact]
    public void ActiveTimelineRulesAreZeroAllocOnRankerHotPath()
    {
        var frame = Frame(
            [
                Enemy(11, 1) with { DataId = 100 },
                Enemy(12, 5) with { DataId = 101 },
            ],
            [11, 12],
            combatElapsedMs: 5_000);
        var settings = new TargetSelectorSettings { Priority = TargetSelectorPriority.Nearest };
        var ranker = new EnemyTargetRanker([]);
        TimelineTargetRule[] rules =
        [
            new(
                "prefer-b",
                50,
                phases: ["p2"],
                windowStartMs: 1_000,
                windowEndMs: 9_000,
                when: new TargetRuleCondition(TargetRuleConditionKind.DataId) { Ids = [101] }),
        ];

        for (var index = 0; index < 256; index++)
            _ = ranker.Pick(frame, settings, false, out _, targetRules: rules, phaseId: "p2");

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 1_024; index++)
            _ = ranker.Pick(frame, settings, false, out _, targetRules: rules, phaseId: "p2");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void CustomRulesApplyIndependentWeightsAndExclusionToAutoTargetSelection()
    {
        var frame = Frame(
            [
                Enemy(11, 1) with { DataId = 100, CurrentHp = 40, MaxHp = 100 },
                Enemy(12, 5) with { DataId = 101, CurrentHp = 90, MaxHp = 100 },
            ],
            [11, 12]);
        var settings = new TargetSelectorSettings { Priority = TargetSelectorPriority.Nearest };
        var ranker = new EnemyTargetRanker([]);
        List<TargetSelectorRule> rules =
        [
            new() { Condition = TargetSelectorRuleCondition.DataId, Ids = [101], Weight = 60 },
            new() { Condition = TargetSelectorRuleCondition.HpPercent, MinPercent = 80, MaxPercent = 100, Weight = 20 },
            new() { Condition = TargetSelectorRuleCondition.DataId, Ids = [101], Exclude = true, Enabled = false },
        ];
        Assert.Equal(12UL, ranker.Pick(frame, settings, false, out _, customRules: rules)?.ObjectId);

        rules =
        [
            new() { Condition = TargetSelectorRuleCondition.DataId, Ids = [101], Exclude = true },
        ];
        Assert.Equal(11UL, ranker.Pick(frame, settings, false, out _, customRules: rules)?.ObjectId);

        var untargetableFrame = Frame(
            [
                Enemy(11, 5) with { DataId = 100 },
                Enemy(12, 10) with { DataId = 101, IsTargetable = false },
            ],
            [11, 12]);
        rules =
        [
            new() { Condition = TargetSelectorRuleCondition.DataId, Ids = [101], Weight = TargetSelectorRule.MaxWeight },
        ];
        Assert.Equal(11UL, ranker.Pick(untargetableFrame, settings, false, out _, customRules: rules)?.ObjectId);
    }

    [Fact]
    public void CustomRuleConditionCatalogMatchesFrameFacts()
    {
        var entity = Enemy(11, 3) with
        {
            DataId = 100,
            BattleNpcNameId = 200,
            IsBoss = true,
            IsDummy = false,
            IsHostile = true,
            InCombat = true,
            CurrentHp = 25,
            MaxHp = 100,
            CurrentTargetObjectId = 1,
            FateId = 77,
            AttackMarkerNumber = 3,
            HasIgnoreMarker = true,
        };
        var frame = Frame(
            [entity, Enemy(12, 9)],
            [11, 12],
            statuses:
            [
                new StatusSnapshot(11, 777, null, 2_000, 2),
                new StatusSnapshot(1, 888, null, 1_200, null),
            ]);

        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.DataId, Ids = [100] }));
        Assert.False(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.DataId, Ids = [101] }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.BnpcNameId, Ids = [200] }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.InEnemyList }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.IsBoss }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.IsHostile }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.InCombat }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.TargetingParty }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.HpPercent, MinPercent = 20, MaxPercent = 30 }));
        Assert.False(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.HpPercent, MinPercent = 30, MaxPercent = 100 }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.Distance, MinDistance = 2, MaxDistance = 4 }));
        Assert.True(MatchesCustom(frame, entity, new()
        {
            Condition = TargetSelectorRuleCondition.Status,
            Value = 777,
            MinStacks = 2,
            MaxStacks = 2,
            MinRemainingMs = 1_000,
        }));
        Assert.False(MatchesCustom(frame, entity, new()
        {
            Condition = TargetSelectorRuleCondition.Status,
            Value = 777,
            MinStacks = 3,
        }));
        Assert.True(MatchesCustom(frame, entity, new()
        {
            Condition = TargetSelectorRuleCondition.Status,
            Value = 888,
            OnPlayer = true,
        }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.Marker, AttackMarker = 3 }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.Marker, MarkerIgnore = true }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.FateId, Value = 77 }));
        Assert.True(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.IsDummy, Invert = true }));
        Assert.False(MatchesCustom(frame, entity, new() { Condition = TargetSelectorRuleCondition.IsDummy, Enabled = false }));
    }

    [Fact]
    public void TargetSelectorConsumesCustomRulesFromSettings()
    {
        var config = new Configuration();
        config.TargetSelector.Enabled = true;
        config.TargetSelector.Priority = TargetSelectorPriority.Nearest;
        config.TargetSelector.CustomRules =
        [
            new()
            {
                Condition = TargetSelectorRuleCondition.DataId,
                Ids = [20],
                Weight = 50,
            },
        ];
        var memTarget = DispatchProxyStub.Create<IMemApiTarget>((method, _) => method.Name switch
        {
            nameof(IMemApiTarget.TrySetHostileTarget) => true,
            nameof(IMemApiTarget.CanAttackUnflaggedBattleNpc) => false,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var selector = new TargetSelectorService(config, memTarget, []);
        var entities = new[]
        {
            Enemy(10, 5) with { DataId = 10 },
            Enemy(20, 10) with { DataId = 20 },
        };
        Assert.True(selector.TrySelectTarget(Frame(entities, [10, 20]), out var picked));
        Assert.Equal(20UL, picked);
    }

    [Fact]
    public void CustomRuleConfigurationNormalizesInvalidValues()
    {
        var rule = new TargetSelectorRule
        {
            Condition = (TargetSelectorRuleCondition)99,
            Weight = 20_000,
            MinPercent = 101,
            MaxPercent = -5,
            MinDistance = 80f,
            MaxDistance = 10f,
            MinStacks = -1,
            MaxStacks = 300,
            MinRemainingMs = -100,
            AttackMarker = 12,
            Ids = null!,
        };

        rule.Normalize();

        Assert.Equal(TargetSelectorRuleCondition.InEnemyList, rule.Condition);
        Assert.Equal(TargetSelectorRule.MaxWeight, rule.Weight);
        Assert.Equal(0, rule.MinPercent);
        Assert.Equal(100, rule.MaxPercent);
        Assert.Equal(10f, rule.MinDistance);
        Assert.Equal(80f, rule.MaxDistance);
        Assert.Equal(0, rule.MinStacks);
        Assert.Equal(255, rule.MaxStacks);
        Assert.Equal(0, rule.MinRemainingMs);
        Assert.Equal(8, rule.AttackMarker);
        Assert.NotNull(rule.Ids);
    }

    private static bool MatchesCustom(in CombatFrame frame, in EntitySnapshot entity, TargetSelectorRule rule)
    {
        rule.Weight = rule.Exclude ? 0 : 1;
        return CustomTargetRuleEvaluator.Evaluate(frame, [rule], entity).Weight == 1;
    }

    private static bool Matches(in CombatFrame frame, in EntitySnapshot entity, TargetRuleCondition condition)
    {
        var rule = new TimelineTargetRule("test", 1, when: condition);
        return TargetRuleEvaluator.Evaluate(frame, [rule], null, entity).Weight == 1;
    }

    private static CombatFrame Frame(
        EntitySnapshot[] entities,
        ulong[] listed,
        long atMs = 1_000,
        long combatElapsedMs = 0,
        StatusSnapshot[]? statuses = null) => new(
        new CombatFrameHeader(atMs, 70, 1),
        new PlayerSnapshot(1, JobId.Bard, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000, IsDead: false, InCombat: true)
        {
            Role = JobRole.RangedDps,
        },
        new CurrentTargetSnapshot(null),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        entities,
        statuses ?? ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        default(EncounterSnapshot) with
        {
            InCombat = true,
            IsPvp = false,
            DutyState = DutyState.InProgress,
            IsDutyStarted = true,
            CombatElapsedMs = combatElapsedMs,
        },
        default,
        new CombatEventBatch(atMs, atMs, new EventLoss(EventLossKind.Complete, null), ReadOnlyMemory<CombatEvent>.Empty),
        default,
        default,
        default)
    {
        EnemyList = new EnemyListSnapshot(Availability.Available, listed.Select(id => new EnemyListEntry(id, 0)).ToArray()),
    };

    private static EntitySnapshot Enemy(ulong id, float distance) => new()
    {
        ObjectId = id,
        DataId = (uint)id,
        Category = CombatEntityCategory.Hostile,
        PositionYalms = new Vector3(distance, 0, 0),
        HitboxRadiusYalms = 0,
        IsHostile = true,
        IsDead = false,
        IsTargetable = true,
        InCombat = true,
        CurrentHp = 100,
        MaxHp = 100,
    };
}
