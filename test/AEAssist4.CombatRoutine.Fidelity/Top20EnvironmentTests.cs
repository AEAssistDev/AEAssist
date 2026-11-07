using AEAssist4.CombatRoutine.DataPipeline.Top20;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// R1.3 的逐 parse 环境：把事件证据折成不可变 `EnvironmentSpec` 的语义。
/// 这里只用合成证据，逐条钉住"什么算外生、什么算决策输出、缺证据时怎么写"——
/// 真语料的读数在 `Top20AuditTests` 与清单里，本文件不读缓存。
/// </summary>
public sealed class Top20EnvironmentTests
{
    private static readonly long BardActor = JobIds.Current.Actor("top20", "bard");
    private static readonly long BossActor = JobIds.Current.Actor("top20", "boss");
    private static readonly long Teammate = JobIds.Current.Actor("top20", "teammate");
    private const long StartTimeMs = 1_000;
    private const long DurationMs = 60_000;

    [Fact]
    public void OnlyTeammateBuffsBoundForTheBardCountAsExogenousInput()
    {
        // 同一条 ability、同一时刻：一条来自队友打在诗人身上，一条诗人自己给自己上。
        // 只收前者——后者是决策输出，既注入又让 AI 重复施加就是双重计数（§3.4 第⑥条）。
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [],
            Geometry: [],
            PartyBuffs:
            [
                new Top20BuffChange("apply", 5_000, Teammate, 1001297, BardActor, 15_000),
            ],
            ItemUses: [],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        var window = Assert.Single(environment.WorldFacts.PartyBuffs);
        Assert.Equal(5_000, window.FromMs);
        Assert.Equal(20_000, window.ToMs);
        Assert.Equal(Teammate, window.SourceId);
        Assert.Equal(1001297u, window.AbilityId);
    }

    [Fact]
    public void ShortLivedBuffsSurviveIntoTheWindowTable()
    {
        // 短命 buff 是 R1.3 的必测项之一：1 秒的窗也得留着，不能被"只记长窗"的过滤器吃掉。
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [],
            Geometry: [],
            PartyBuffs:
            [
                new Top20BuffChange("apply", 1_000, Teammate, 1000786, BardActor, 1_000),
                new Top20BuffChange("remove", 2_000, Teammate, 1000786, BardActor, null),
                new Top20BuffChange("apply", 30_000, Teammate, 1001297, BardActor, 15_000),
            ],
            ItemUses: [],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        Assert.Equal(2, environment.WorldFacts.PartyBuffs.Count);
        var shortWindow = environment.WorldFacts.PartyBuffs[0];
        Assert.Equal(1_000, shortWindow.FromMs);
        Assert.Equal(2_000, shortWindow.ToMs);
        Assert.Equal(1_000, shortWindow.ToMs - shortWindow.FromMs);
    }

    [Fact]
    public void RepeatedApplicationsOfTheSameBuffCollapseIntoOneWindowPerSource()
    {
        // 同一个队友的同一个 buff 反复刷新：是"一直在"，不是三条重叠的窗。
        // 不同队友的同一个 buff 要各算一条——它们能同时存在。
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [],
            Geometry: [],
            PartyBuffs:
            [
                new Top20BuffChange("apply", 1_000, Teammate, 1001297, BardActor, 10_000),
                new Top20BuffChange("refresh", 6_000, Teammate, 1001297, BardActor, 10_000),
                new Top20BuffChange("remove", 20_000, Teammate, 1001297, BardActor, null),
                new Top20BuffChange("apply", 1_000, 4, 1001297, BardActor, 10_000),
                new Top20BuffChange("remove", 11_000, 4, 1001297, BardActor, null),
            ],
            ItemUses: [],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        Assert.Equal(2, environment.WorldFacts.PartyBuffs.Count);
        Assert.All(environment.WorldFacts.PartyBuffs, window => Assert.Equal(1001297u, window.AbilityId));
        var first = environment.WorldFacts.PartyBuffs.Single(window => window.SourceId == Teammate);
        Assert.Equal(1_000, first.FromMs);
        Assert.Equal(20_000, first.ToMs);
    }

    [Fact]
    public void BuffsWithoutARemovalAreCappedByTheirOwnDuration()
    {
        // 没有 remove 的事件不是"永不结束"：日志给了 duration 就按它封口。
        // 连 duration 都没有才封到战斗结束——这个降级必须发生，但不能把有 duration 的也一起放开。
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [],
            Geometry: [],
            PartyBuffs:
            [
                new Top20BuffChange("apply", 1_000, Teammate, 1001297, BardActor, 15_000),
                new Top20BuffChange("apply", 40_000, Teammate, 1001839, BardActor, null),
            ],
            ItemUses: [],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        var timed = environment.WorldFacts.PartyBuffs.Single(window => window.AbilityId == 1001297);
        Assert.Equal(16_000, timed.ToMs);
        var opened = environment.WorldFacts.PartyBuffs.Single(window => window.AbilityId == 1001839);
        Assert.Equal(DurationMs, opened.ToMs);
    }

    [Fact]
    public void ItemUsesAreRecordedWithTheirGuidSoGradesStayDistinguishable()
    {
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [],
            Geometry: [],
            PartyBuffs: [],
            ItemUses:
            [
                new Top20ItemUse(-3_000, 34603667),
                new Top20ItemUse(120_000, 34603667),
            ],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        Assert.Equal(2, environment.WorldFacts.ItemUses.Count);
        Assert.All(environment.WorldFacts.ItemUses, use => Assert.Equal(34603667u, use.ItemId));
        // 负时刻就是开打前——预拉药必须能表达，不能被钳到 0。
        Assert.Equal(-3_000, environment.WorldFacts.ItemUses[0].AtMs);
    }

    [Fact]
    public void TargetabilityWindowsStartWithAnExplicitAssumption()
    {
        // 语料里多数 parse 一条 targetabilityupdate 都没有。第一条翻转之前按"可选中"记，
        // 但 basis 必须写明这是假设而不是证据——否则读的人会把默认值当成日志结论。
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [],
            Geometry: [],
            PartyBuffs: [],
            ItemUses: [],
            Deaths: [])
        {
            Targetability =
            [
                new Top20TargetableChange(10_000, BossActor, false),
                new Top20TargetableChange(20_000, BossActor, true),
            ],
        };

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        Assert.Equal(3, environment.WorldFacts.Targetability.Count);
        Assert.Equal(0, environment.WorldFacts.Targetability[0].FromMs);
        Assert.True(environment.WorldFacts.Targetability[0].Targetable);
        Assert.StartsWith("assumed-targetable", environment.WorldFacts.Targetability[0].Basis, StringComparison.Ordinal);
        Assert.False(environment.WorldFacts.Targetability[1].Targetable);
        Assert.True(environment.WorldFacts.Targetability[2].Targetable);
    }

    [Fact]
    public void ATargetThatNeverComesBackKeepsItsStateToTheEndOfTheFight()
    {
        var evidence = new Top20EnvironmentEvidence(
            Targetability:
            [
                new Top20TargetableChange(10_000, BossActor, false),
            ],
            Geometry: [],
            PartyBuffs: [],
            ItemUses: [],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        var last = environment.WorldFacts.Targetability[^1];
        Assert.Equal(DurationMs, last.FromMs);
        Assert.False(last.Targetable);
        Assert.Contains("holds to the end", last.Basis, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingDimensionsAreNamedInsteadOfFilledWithZeroes()
    {
        // 空证据不是"一切正常"：没有几何、没有队友增益、没有可选中翻转，都得点名。
        var environment = Top20EnvironmentBuilder.Build(
            Top20EnvironmentEvidence.Empty,
            StartTimeMs,
            DurationMs,
            BardActor,
            BossActor);

        Assert.Equal(Top20Knownness.Partial, environment.Completeness);
        Assert.Contains("target-lifecycles", environment.Missing);
        Assert.Contains("target-geometry", environment.Missing);
        Assert.Contains("party-buff-windows", environment.Missing);
        // 药品级能分，但库存与初始 CD v2 缓存永远没有，所以这一项恒缺。
        Assert.Contains("potion-conditions", environment.Missing);
        Assert.Empty(environment.WorldFacts.Geometry);
        Assert.Empty(environment.WorldFacts.PartyBuffs);
        Assert.Empty(environment.WorldFacts.Targetability);
    }

    [Fact]
    public void ACompleteEnvironmentIsAllowedToSayKnown()
    {
        // 只有四个维度都真有证据时才允许 known。这条门反向钉住"缺维度就必须 partial"。
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [new Top20TargetableChange(10_000, BossActor, false)],
            Geometry: [new Top20GeometryAggregate(BossActor, 42, 100, 110, 200, 210, -180, -170, 0, 50_000)],
            PartyBuffs: [new Top20BuffChange("apply", 5_000, Teammate, 1001297, BardActor, 15_000)],
            ItemUses: [new Top20ItemUse(-3_000, 34603667)],
            Deaths: []);

        var environment = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        // potion-conditions 仍然缺：品级有了，库存与初始 CD 没有。
        Assert.Contains("potion-conditions", environment.Missing);
        Assert.DoesNotContain("target-lifecycles", environment.Missing);
        Assert.DoesNotContain("target-geometry", environment.Missing);
        Assert.DoesNotContain("party-buff-windows", environment.Missing);
        Assert.Equal(Top20Knownness.Partial, environment.Completeness);
    }

    [Fact]
    public void WorldFactsAndPolicyForecastStayInSeparateColumns()
    {
        // 分栏是 §3.4 的硬要求：世界知道整场轨迹，规划器在线时只该拿到已揭示的那一份。
        var environment = Top20EnvironmentBuilder.Build(
            Top20EnvironmentEvidence.Empty,
            StartTimeMs,
            DurationMs,
            BardActor,
            BossActor);

        Assert.Contains("future targetability windows", environment.PolicyForecast.Withheld);
        Assert.Contains("future party buff windows", environment.PolicyForecast.Withheld);
        Assert.Contains("exact boss death time", environment.PolicyForecast.Withheld);
        Assert.Contains("future proc outcomes", environment.PolicyForecast.Withheld);
        Assert.Empty(environment.PolicyForecast.Revealed.Intersect(environment.PolicyForecast.Withheld));
    }

    [Fact]
    public void TheSameEvidenceAlwaysHashesTheSame()
    {
        var evidence = new Top20EnvironmentEvidence(
            Targetability: [new Top20TargetableChange(10_000, BossActor, false)],
            Geometry: [new Top20GeometryAggregate(BossActor, 42, 100, 110, 200, 210, -180, -170, 0, 50_000)],
            PartyBuffs: [new Top20BuffChange("apply", 5_000, Teammate, 1001297, BardActor, 15_000)],
            ItemUses: [new Top20ItemUse(-3_000, 34603667)],
            Deaths: []);

        var first = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);
        var second = Top20EnvironmentBuilder.Build(evidence, StartTimeMs, DurationMs, BardActor, BossActor);

        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(64, first.Hash.Length);
    }

    [Fact]
    public void AnyChangeInTheEvidenceChangesTheHash()
    {
        // 哈希是"这条世界线有没有变"的唯一判据，所以每一维都得能推动它。
        var baseline = new Top20EnvironmentEvidence(
            Targetability: [new Top20TargetableChange(10_000, BossActor, false)],
            Geometry: [new Top20GeometryAggregate(BossActor, 42, 100, 110, 200, 210, -180, -170, 0, 50_000)],
            PartyBuffs: [new Top20BuffChange("apply", 5_000, Teammate, 1001297, BardActor, 15_000)],
            ItemUses: [new Top20ItemUse(-3_000, 34603667)],
            Deaths: []);

        var hash = Top20EnvironmentBuilder.Build(baseline, StartTimeMs, DurationMs, BardActor, BossActor).Hash;
        var variants = new[]
        {
            baseline with { Targetability = [new Top20TargetableChange(10_001, BossActor, false)] },
            baseline with { Geometry = [new Top20GeometryAggregate(BossActor, 43, 100, 110, 200, 210, -180, -170, 0, 50_000)] },
            baseline with { PartyBuffs = [new Top20BuffChange("apply", 5_001, Teammate, 1001297, BardActor, 15_000)] },
            baseline with { ItemUses = [new Top20ItemUse(-3_001, 34603667)] },
            baseline with { Deaths = [new Top20DeathEvent(30_000, BossActor)] },
        };

        foreach (var variant in variants)
        {
            var other = Top20EnvironmentBuilder.Build(variant, StartTimeMs, DurationMs, BardActor, BossActor).Hash;
            Assert.NotEqual(hash, other);
        }
    }

    [Fact]
    public void AnUnidentifiableBossStaysUnknownInsteadOfBecomingActorZero()
    {
        var environment = Top20EnvironmentBuilder.Build(
            Top20EnvironmentEvidence.Empty,
            StartTimeMs,
            DurationMs,
            BardActor,
            bossActorId: null);

        Assert.Equal(Top20Knownness.Unknown, environment.WorldFacts.BossActorId.Knownness);
        Assert.Null(environment.WorldFacts.BossActorId.Value);
        Assert.False(string.IsNullOrEmpty(environment.WorldFacts.BossActorId.Reason));
    }

    [Fact]
    public void PrePullStateCanOnlyComeFromTheCombatantInfoAuraList()
    {
        // 语料里没有任何 timestamp < startTime 的事件（91 份实测 0 条），
        // 所以起手前状态只能由 combatantinfo.auras 表达。这条把那个来源钉死。
        var environment = Top20EnvironmentBuilder.Build(
            Top20EnvironmentEvidence.Empty,
            StartTimeMs,
            DurationMs,
            BardActor,
            BossActor);

        Assert.Equal("combatantinfo.auras", environment.WorldFacts.PrePullSource.Value);
        Assert.Contains("no event earlier than", environment.WorldFacts.PrePullSource.Reason, StringComparison.Ordinal);
    }
}
