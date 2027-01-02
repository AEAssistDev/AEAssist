using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.TargetSelector;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.TargetSelector;

/// <summary>
/// Behavior tests for Whorleater (Hard T281/C72 &amp; Extreme T359/C73) role-based reflect shield targeting rules.
/// </summary>
public sealed class WhorleaterTargetRuleTests
{
    private const uint TerritoryHard = 281u;
    private const uint ContentHard = 72u;
    private const uint TerritoryExtreme = 359u;
    private const uint ContentExtreme = 73u;
    private const ulong PlayerId = 268_706_314UL;
    private const ulong HeadId = 1_073_742_653UL;
    private const ulong TailId = 1_073_742_654UL;
    private const ulong AddId = 1_073_742_693UL;
    private const uint StatusMantleReflectMagic = 477u;
    private const uint StatusVeilReflectRanged = 478u;

    [Theory]
    [InlineData(TerritoryHard, ContentHard, JobId.Astrologian)]
    [InlineData(TerritoryHard, ContentHard, JobId.BlackMage)]
    [InlineData(TerritoryHard, ContentHard, JobId.WhiteMage)]
    [InlineData(TerritoryExtreme, ContentExtreme, JobId.Summoner)]
    [InlineData(TerritoryExtreme, ContentExtreme, JobId.Scholar)]
    public void CastersAndHealers_ExcludeTailWithMantleAndSelectHead(uint territoryId, uint contentId, JobId jobId)
    {
        var head = Hostile(HeadId, 2663u, new Vector3(-14f, 0f, -13f));
        var tail = Hostile(TailId, 2694u, new Vector3(14f, 0f, -13f));
        var add = Hostile(AddId, 2693u, new Vector3(-8f, 0f, -13f));
        StatusSnapshot[] statuses =
        [
            new(HeadId, StatusVeilReflectRanged, null, 0, null) { IsPermanent = true },
            new(TailId, StatusMantleReflectMagic, null, 0, null) { IsPermanent = true },
        ];
        var rule = BuiltInDutyTargetRuleCatalog.CreateWhorleater();
        var frame = BuildFrame(territoryId, contentId, jobId, TailId, [head, tail, add], statuses);

        Assert.Null(rule.GetPriority(in frame, in tail));
        Assert.Equal(0, rule.GetPriority(in frame, in head));
        Assert.Equal(0, rule.GetPriority(in frame, in add));
        Assert.True(rule.CanReplaceLockedTarget(in frame));

        var selected = new List<ulong>();
        var selector = new TargetSelectorService(CreateConfig(keepCurrent: true), RecordingTargets(selected), [rule]);
        Assert.True(selector.TrySelectTarget(in frame, out var pickedId));
        Assert.NotEqual(TailId, pickedId);
        Assert.Contains(pickedId, new[] { HeadId, AddId });
    }

    [Theory]
    [InlineData(TerritoryHard, ContentHard, JobId.Bard)]
    [InlineData(TerritoryHard, ContentHard, JobId.Machinist)]
    [InlineData(TerritoryExtreme, ContentExtreme, JobId.Dancer)]
    public void PhysicalRanged_ExcludeHeadWithVeilAndSelectTail(uint territoryId, uint contentId, JobId jobId)
    {
        var head = Hostile(HeadId, 2663u, new Vector3(-14f, 0f, -13f));
        var tail = Hostile(TailId, 2694u, new Vector3(14f, 0f, -13f));
        StatusSnapshot[] statuses =
        [
            new(HeadId, StatusVeilReflectRanged, null, 0, null) { IsPermanent = true },
            new(TailId, StatusMantleReflectMagic, null, 0, null) { IsPermanent = true },
        ];
        var rule = BuiltInDutyTargetRuleCatalog.CreateWhorleater();
        var frame = BuildFrame(territoryId, contentId, jobId, HeadId, [head, tail], statuses);

        Assert.Null(rule.GetPriority(in frame, in head));
        Assert.Equal(0, rule.GetPriority(in frame, in tail));
        Assert.True(rule.CanReplaceLockedTarget(in frame));

        var selected = new List<ulong>();
        var selector = new TargetSelectorService(CreateConfig(keepCurrent: true), RecordingTargets(selected), [rule]);
        Assert.True(selector.TrySelectTarget(in frame, out var pickedId));
        Assert.Equal(TailId, pickedId);
    }

    [Theory]
    [InlineData(JobId.Paladin)]
    [InlineData(JobId.Dragoon)]
    public void TanksAndMelee_CanTargetBothHeadAndTail(JobId jobId)
    {
        var head = Hostile(HeadId, 2663u, new Vector3(-14f, 0f, -13f));
        var tail = Hostile(TailId, 2694u, new Vector3(14f, 0f, -13f));
        StatusSnapshot[] statuses =
        [
            new(HeadId, StatusVeilReflectRanged, null, 0, null) { IsPermanent = true },
            new(TailId, StatusMantleReflectMagic, null, 0, null) { IsPermanent = true },
        ];
        var rule = BuiltInDutyTargetRuleCatalog.CreateWhorleater();
        var frame = BuildFrame(TerritoryHard, ContentHard, jobId, TailId, [head, tail], statuses);

        Assert.Equal(0, rule.GetPriority(in frame, in head));
        Assert.Equal(0, rule.GetPriority(in frame, in tail));
        Assert.False(rule.CanReplaceLockedTarget(in frame));
    }

    [Fact]
    public void AoeCandidates_ExcludeMantleTailForCasters()
    {
        var head = Hostile(HeadId, 2663u, new Vector3(-14f, 0f, -13f));
        var tail = Hostile(TailId, 2694u, new Vector3(14f, 0f, -13f));
        var add = Hostile(AddId, 2693u, new Vector3(-8f, 0f, -13f));
        StatusSnapshot[] statuses =
        [
            new(HeadId, StatusVeilReflectRanged, null, 0, null) { IsPermanent = true },
            new(TailId, StatusMantleReflectMagic, null, 0, null) { IsPermanent = true },
        ];
        var frame = BuildFrame(TerritoryHard, ContentHard, JobId.Astrologian, HeadId, [head, tail, add], statuses);
        var ranker = new EnemyTargetRanker([BuiltInDutyTargetRuleCatalog.CreateWhorleater()]);

        var capturedExcluded = new List<ulong>();
        var capturedEnemies = new List<ulong>();
        var provider = new CaptureAoeProvider((in CombatFrame _, AoeTargetingContext ctx, long _) =>
        {
            foreach (ref readonly var e in ctx.Enemies.Span)
                capturedEnemies.Add(e.ObjectId);
            foreach (ref readonly var ex in ctx.ExcludedEnemies.Span)
                capturedExcluded.Add(ex.ObjectId);
            return default;
        });

        ranker.Pick(new TargetRankRequest(in frame, CreateConfig(keepCurrent: false).TargetSelector, false) { AoeProvider = provider, Epoch = 1 }, out _, out _);
        Assert.DoesNotContain(TailId, capturedEnemies);
        Assert.Contains(TailId, capturedExcluded);
        Assert.Contains(HeadId, capturedEnemies);
        Assert.Contains(AddId, capturedEnemies);
    }

    [Fact]
    public void OutsideWhorleater_DoesNotExcludeEitherStatus()
    {
        var head = Hostile(HeadId, 2663u, new Vector3(-14f, 0f, -13f));
        var tail = Hostile(TailId, 2694u, new Vector3(14f, 0f, -13f));
        StatusSnapshot[] statuses =
        [
            new(HeadId, StatusVeilReflectRanged, null, 0, null) { IsPermanent = true },
            new(TailId, StatusMantleReflectMagic, null, 0, null) { IsPermanent = true },
        ];
        var rule = BuiltInDutyTargetRuleCatalog.CreateWhorleater();
        var frame = BuildFrame(293u, 60u, JobId.Astrologian, TailId, [head, tail], statuses);

        Assert.Equal(0, rule.GetPriority(in frame, in tail));
        Assert.Equal(0, rule.GetPriority(in frame, in head));
        Assert.False(rule.CanReplaceLockedTarget(in frame));
    }

    private static Configuration CreateConfig(bool keepCurrent) => new()
    {
        TargetSelector = new TargetSelectorSettings
        {
            Enabled = true,
            KeepCurrentTarget = keepCurrent,
            Priority = TargetSelectorPriority.Nearest
        }
    };

    private static EntitySnapshot Hostile(ulong objectId, uint dataId, Vector3 pos) => new(
        objectId, dataId, CombatEntityCategory.Hostile, pos, 4f, 0f, false, false, null, null,
        true, true, false, true, 100_000, 100_000, 0, 0, null)
    {
        ObjectKind = EntityObjectKind.BattleNpc,
        BattleNpcNameId = dataId
    };

    private static CombatFrame BuildFrame(
        uint territoryId,
        uint contentId,
        JobId jobId,
        ulong currentTargetId,
        EntitySnapshot[] entities,
        StatusSnapshot[] statuses) => new()
    {
        Header = new CombatFrameHeader(10_000L, territoryId, 1UL),
        Encounter = new EncounterSnapshot
        {
            TerritoryId = territoryId,
            ContentId = contentId,
            InCombat = true,
            IsDutyStarted = true,
            DutyState = DutyState.InProgress,
            InBossBattle = true,
            IsDungeon = false,
            IsPvp = false
        },
        Player = new PlayerSnapshot(PlayerId, jobId, 50, Vector3.Zero, 0f, 5_900, 5_900, 10_000, 10_000, false, false, null, null, false, true, currentTargetId),
        CurrentTarget = new CurrentTargetSnapshot(currentTargetId == 0UL ? null : currentTargetId),
        Entities = entities,
        Statuses = statuses,
        EnemyList = new EnemyListSnapshot(
            Availability.Available,
            entities.Select(e => new EnemyListEntry(e.ObjectId, 100)).ToArray())
    };

    private static IMemApiTarget RecordingTargets(List<ulong> selected) =>
        DispatchProxyStub.Create<IMemApiTarget>((method, args) => method.Name switch
        {
            nameof(IMemApiTarget.TrySetHostileTarget) or nameof(IMemApiTarget.TrySetMechanicTarget) =>
                Record(selected, args?[0] is ulong id ? id : 0UL),
            nameof(IMemApiTarget.TryClearTarget) => true,
            nameof(IMemApiTarget.CanAttackUnflaggedBattleNpc) => false,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });

    private static bool Record(List<ulong> selected, ulong objectId)
    {
        selected.Add(objectId);
        return true;
    }

    private delegate AoeTargetingDecision CaptureDelegate(in CombatFrame frame, AoeTargetingContext targets, long epoch);

    private sealed class CaptureAoeProvider(CaptureDelegate handler) : IAoeTargetingProvider
    {
        public AoeTargetingDecision SelectAoeTarget(in CombatFrame frame, AoeTargetingContext targets, long epoch) =>
            handler(in frame, targets, epoch);
    }
}
