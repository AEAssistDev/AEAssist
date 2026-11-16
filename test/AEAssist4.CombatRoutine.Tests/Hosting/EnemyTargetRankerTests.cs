using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.TargetSelector;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 直接用发布帧的候选事实验证通用排序、准入和副本优先级。
public sealed class EnemyTargetRankerTests
{
    [Theory]
    [InlineData(TargetSelectorPriority.Nearest, 11UL)]
    [InlineData(TargetSelectorPriority.HighestMaxHp, 12UL)]
    [InlineData(TargetSelectorPriority.LowestMaxHp, 13UL)]
    [InlineData(TargetSelectorPriority.HighestCurrentHp, 14UL)]
    [InlineData(TargetSelectorPriority.LowestCurrentHp, 15UL)]
    public void SelectsByConfiguredPriority(TargetSelectorPriority priority, ulong expected)
    {
        var frame = Frame(
            [Enemy(11, 10, 35, 60) with { HitboxRadiusYalms = 6 }, Enemy(12, 8, 55, 400),
                Enemy(13, 12, 25, 30), Enemy(14, 14, 80, 100), Enemy(15, 16, 6, 70)],
            15, 13, 12, 14, 11);
        var picked = new EnemyTargetRanker([]).Pick(frame, new() { Priority = priority }, preserveCurrent: false);
        Assert.Equal(expected, picked?.ObjectId);
    }

    [Fact]
    public void UsesEnmityMembershipAndDistinguishesEmptyFromUnavailable()
    {
        var frame = Frame(
            [Enemy(11, 5, 100, 100), Enemy(12, 2, 100, 100),
                Enemy(13, 1, 100, 100) with { InCombat = false },
                Enemy(14, 1, 100, 100) with { IsTargetable = false },
                Enemy(15, 1, 100, 100) with { IsDead = true },
                Enemy(16, 1, 100, 100) with { Category = CombatEntityCategory.Friendly },
                Enemy(17, 1, 100, 100), Enemy(18, 60, 100, 100), Enemy(19, 1, 100, 100) with { PositionYalms = null }],
            11, 14, 15, 16, 17, 18, 19)
            with { BlockedTargets = new BlockedTarget[] { new(17, 1_100) } };
        var ranker = new EnemyTargetRanker([]);
        Assert.Equal(11UL, ranker.Pick(frame, new(), false)?.ObjectId);
        Assert.Equal(12UL, ranker.Pick(frame with { EnemyList = new(Availability.Unavailable, default) }, new(), false)?.ObjectId);
        Assert.Null(ranker.Pick(frame with { EnemyList = new(Availability.Available, default) }, new(), false));
        Assert.Null(ranker.Pick(frame with { CurrentTarget = new(16) }, new(), false));

        // 战斗外敌对列表为空时直接从实体快照选附近的敌人。
        var outsideCombat = frame with
        {
            Encounter = frame.Encounter with { InCombat = false },
            EnemyList = new(Availability.Available, default)
        };
        Assert.Equal(13UL, ranker.Pick(outsideCombat, new(), false)?.ObjectId);
    }

    [Fact]
    public void TiesRetainCurrentEnemyAndHaveStableFallback()
    {
        var frame = Frame([Enemy(12, 5, 50, 100), Enemy(11, 4, 50, 100), Enemy(9, 1, 1, 10) with { CurrentHp = null }], 12, 11, 9);
        var ranker = new EnemyTargetRanker([]);
        var settings = new TargetSelectorSettings { Priority = TargetSelectorPriority.LowestCurrentHp };
        Assert.Equal(11UL, ranker.Pick(frame, settings, false)?.ObjectId);
        Assert.Null(ranker.Pick(frame with { CurrentTarget = new(12) }, settings, false));
    }

    [Fact]
    public void DutyRulesCanRaisePriorityAndVetoOnlyInTheirTerritory()
    {
        var frame = Frame([Enemy(11, 3, 30, 100), Enemy(12, 7, 70, 100), Enemy(13, 9, 90, 100), Enemy(14, 1, 100, 100)], 11, 12, 13);
        var territory = frame.Header.TerritoryId;
        var ranker = new EnemyTargetRanker(
            [new Rule(territory, 12, 1), new Rule(territory, 13, 4), new Rule(territory, 13, null), new Rule(territory, 14, 8)]);
        Assert.Equal(12UL, ranker.Pick(frame, new(), false)?.ObjectId);
        Assert.Equal(11UL, ranker.Pick(frame with { Header = frame.Header with { TerritoryId = territory + 1 } }, new(), false)?.ObjectId);
    }

    [Fact]
    public void RankingAFullEnemyListAllocatesNothingAfterWarmup()
    {
        var entities = new EntitySnapshot[256];
        var listed = new ulong[32];
        for (var i = 0; i < listed.Length; i++)
        {
            listed[i] = (ulong)i + 11;
            entities[i] = Enemy(listed[i], 10, (uint)i + 1, 100);
        }
        var frame = Frame(entities, listed);
        var settings = new TargetSelectorSettings { Priority = TargetSelectorPriority.HighestCurrentHp };
        var ranker = new EnemyTargetRanker([]);
        for (var i = 0; i < 512; i++)
            _ = ranker.Pick(frame, settings, false);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1_024; i++)
            _ = ranker.Pick(frame, settings, false);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Equal(listed[^1], ranker.Pick(frame, settings, false)?.ObjectId);
    }

    [Fact]
    public void DutyRulesCannotReintroduceAnExcludedDummyAndUnknownDummyStateIsNotInvented()
    {
        var frame = Frame([
            Enemy(11, 1) with { IsDummy = true },
            Enemy(12, 2) with { IsDummy = null },
            Enemy(13, 3) with { IsDummy = false }
        ], 11, 12, 13);
        var ranker = new EnemyTargetRanker([new Rule(frame.Header.TerritoryId, 11, 10)]);
        var settings = new TargetSelectorSettings { ExcludeTrainingDummies = true };

        Assert.Equal(12UL, ranker.Pick(frame, settings, false)?.ObjectId);
        Assert.Null(ranker.Pick(frame with { Entities = frame.Entities[..1] }, settings, false));
        settings.ExcludeTrainingDummies = false;
        Assert.Equal(11UL, ranker.Pick(frame, settings, false)?.ObjectId);
    }

    private static CombatFrame Frame(EntitySnapshot[] entities, params ulong[] listed) => new()
    {
        Header = new CombatFrameHeader(1_000, 70, 1),
        Player = default(PlayerSnapshot) with { ObjectId = 1, PositionYalms = Vector3.Zero, HitboxRadiusYalms = 0 },
        Entities = entities,
        Encounter = default(EncounterSnapshot) with { InCombat = true },
        EnemyList = new(Availability.Available, listed.Select(id => new EnemyListEntry(id, 0)).ToArray())
    };

    internal static EntitySnapshot Enemy(ulong id, float distance, uint hp = 100, uint maxHp = 100) => new()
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
        CurrentHp = hp,
        MaxHp = maxHp
    };

    // 测试规则按敌人种类给出相对优先级。
    private sealed record Rule(uint TerritoryId, uint DataId, int? Result) : IDutyTargetRule
    {
        public int? GetPriority(in CombatFrame frame, in EntitySnapshot candidate) => candidate.DataId == DataId ? Result : 0;
    }
}
