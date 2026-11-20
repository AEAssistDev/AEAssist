using System.Reflection;
using System.Runtime.CompilerServices;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 前瞻模型的三条门禁：合成战斗上手算的期望伤害要对上（保真口径不许自己漂）、beam 必须确定性、
/// 期望伤害读数必须只读且不进位置参数表（不能偷偷改评分口径）。
///
/// <para>
/// 合成战斗刻意不带队伍窗（`SupportFactor = 1`）：这样期望伤害是一串可以直接写在断言里的数，
/// 读者不用先跑一遍世界才知道对不对。真实的 1% 保真门在 `analyze priority-model` 里跑，
/// 那条要吃一整条参考序列，不适合放进单元测试。
/// </para>
/// </summary>
public sealed class PriorityModelTests
{
    private static readonly SimulatedPartySpec NoPartyWindow =
        SimulatedPartySpec.Default with { SupportFactor = 1f };

    [Fact]
    public void CausticBiteOnASyntheticFightMatchesTheHandComputedExpectation()
    {
        // 100 级基准：暴击 5%／倍率 1.4，直击 0%／倍率 1.25，信念 1.0，DoT 速度 1.0。
        // 剧毒咬 150 威力 → 150 × (1 + 0.05 × 0.4) = 153；DoT 20 威力 × 15 跳（3 s 网格，0→45 000 ms）= 306。
        var profile = PriorityModelProfile.FromStats(
            fightEndMs: 45_000,
            dotPhaseMs: 0,
            SimulatedCombatStats.Level100Base,
            NoPartyWindow);

        var result = new PriorityModel(profile).Run([new PriorityModelStep(0, 7_406)]);

        Assert.Equal(459d, result.TotalExpectedDamage, 6);
        Assert.Equal(306d, result.DotExpectedDamage, 6);
        Assert.Equal(153d, result.DirectExpectedDamage, 6);
        // 期末存量量的是"最后一条决策那一刻还挂着多少 DoT 跳伤"，它是总额的子集（43.5 秒后不再有跳伤，
        // 但那段跳伤已经被推进到战斗结束时结进总额），不能再加一次。
        Assert.Equal(306d, result.RemainingDotExpectedDamage, 6);
        Assert.Equal(459d, result.Objective, 6);
    }

    [Fact]
    public void IronJawsDoesNotCreateTheDotsItOnlyRefreshes()
    {
        var profile = PriorityModelProfile.FromStats(90_000, 0, SimulatedCombatStats.Level100Base, NoPartyWindow);

        // 只有铁颚、没有先上毒：refresh-only 的 DoT 不该凭空出现，结算里只剩它自己的 100 威力直伤。
        var result = new PriorityModel(profile).Run([new PriorityModelStep(0, 3_560)]);

        Assert.Equal(102d, result.TotalExpectedDamage, 6);
        Assert.Equal(0d, result.DotExpectedDamage, 6);
    }

    [Fact]
    public void TheBeamIsDeterministic()
    {
        var profile = PriorityModelProfile.FromStats(30_000, 0, SimulatedCombatStats.Level100Base, NoPartyWindow);

        var first = new PriorityBeam(profile, epochMs: 2_500, width: 4).Solve();
        var second = new PriorityBeam(profile, epochMs: 2_500, width: 4).Solve();

        Assert.Equal(first.Epochs, second.Epochs);
        Assert.Equal(first.Branches, second.Branches);
        Assert.Equal(first.Decisions.Count, second.Decisions.Count);
        Assert.Equal(first.PredictedTotal, second.PredictedTotal, 9);
        for (var index = 0; index < first.Decisions.Count; index++)
        {
            Assert.Equal(first.Decisions[index].AtMs, second.Decisions[index].AtMs);
            Assert.Equal(first.Decisions[index].ActionId, second.Decisions[index].ActionId);
            Assert.Equal(first.Decisions[index].Epoch, second.Decisions[index].Epoch);
        }
    }

    [Fact]
    public void TheStateTableIsDeterministicAndIndexedByObservableBuckets()
    {
        var profile = PriorityModelProfile.FromStats(30_000, 0, SimulatedCombatStats.Level100Base, NoPartyWindow);

        var first = new PriorityBeam(profile, epochMs: 2_500, width: 4).Solve().Table;
        var second = new PriorityBeam(profile, epochMs: 2_500, width: 4).Solve().Table;

        Assert.Equal(first.BucketCount, second.BucketCount);
        Assert.Equal(first.EntryCount, second.EntryCount);
        Assert.True(first.BucketCount > 0);

        var left = first.Entries();
        var right = second.Entries();
        Assert.Equal(left.Count, right.Count);
        for (var index = 0; index < left.Count; index++)
        {
            Assert.Equal(left[index].Bucket, right[index].Bucket);
            Assert.Equal(left[index].IsGcd, right[index].IsGcd);
            Assert.Equal(left[index].ActionId, right[index].ActionId);
        }

        // 桶键要能从可观测的四类事实算出来：同一组事实 -> 同一个键，改一项就换键。
        var bucket = PriorityStateBucket.From(BardSong.WanderersMinuet, 80, 2, proc: true, dotTier: 1);
        Assert.Equal("s3-v2-r1-p1-d1", bucket.Key);
        Assert.NotEqual(bucket.Key, PriorityStateBucket.From(BardSong.WanderersMinuet, 79, 2, proc: true, dotTier: 1).Key);
        Assert.NotEqual(bucket.Key, PriorityStateBucket.From(BardSong.WanderersMinuet, 80, 2, proc: true, dotTier: 0).Key);

        // 表里每一行都能按 (桶, 车道) 反查回来，且行非空——回放侧就是靠这条索引取动作的。
        foreach (var entry in left)
        {
            Assert.True(first.TryGet(entry.Bucket, entry.IsGcd, out var row));
            Assert.NotEmpty(row);
        }
    }

    [Fact]
    public void RestoreSeedsTheObservableStateAndRollsForwardFromIt()
    {
        var profile = PriorityModelProfile.FromStats(60_000, 0, SimulatedCombatStats.Level100Base, NoPartyWindow);
        var model = new PriorityModel(profile);

        // 当帧读数：一分钟的战斗、诗心 1、灵魂之声 45、正在唱军神、两条 DoT 各剩 30 秒 / 20 秒。
        model.Restore(new PriorityModelSeed(
            0,
            45,
            1,
            BardSong.ArmysPaeon,
            SongRemainingMs: 30_000,
            CodaCount: 1,
            Statuses:
            [
                new PriorityModelSeedStatus(1200, 30_000, 1, 20d),
                new PriorityModelSeedStatus(1201, 20_000, 1, 25d)
            ],
            Uses: [],
            WeaponUses: 12));

        var gauge = model.GaugeState;
        Assert.Equal(45, gauge.SoulVoice);
        Assert.Equal(1, gauge.Repertoire);
        Assert.Equal((int)BardSong.ArmysPaeon, gauge.ActiveSong);
        Assert.Equal(1, gauge.CodaCount);
        Assert.Equal(30_000, model.StatusRemainingAt(1200));
        Assert.Equal(20_000, model.StatusRemainingAt(1201));

        // 从这份读数往下打一发：跳伤按 3 秒网格继续结算，直伤照旧。
        var before = model.TotalAccumulated;
        model.Step(new PriorityModelStep(2_500, 16_495));
        Assert.True(model.TotalAccumulated > before);
        Assert.Equal(17_500, model.StatusRemainingAt(1201));
    }

    [Fact]
    public void RefreshingBothDotsAtFullDurationAddsNoDotTicks()
    {
        // 场景：t=0 上满两条 DoT（各 45 秒），立刻用铁颚箭续一次。
        // 续期没有多出任何一跳——边际期望伤害只能是铁颚箭自己的 100 威力直伤，
        // 若这里算出几千，说明 `total` 与期末存量把同一批跳记了两次。
        var profile = PriorityModelProfile.FromStats(90_000, 0, SimulatedCombatStats.Level100Base, NoPartyWindow);

        var dotsOnly = new PriorityModel(profile).Run(
        [
            new PriorityModelStep(0, 7_406),
            new PriorityModelStep(0, 7_407)
        ]);

        var refreshed = new PriorityModel(profile).Run(
        [
            new PriorityModelStep(0, 7_406),
            new PriorityModelStep(0, 7_407),
            new PriorityModelStep(1_000, 3_560)
        ]);

        // 100 威力 × (1 + 0.05 × 0.4) = 102，一格都不能多。
        Assert.Equal(102d, refreshed.TotalExpectedDamage - dotsOnly.TotalExpectedDamage, 6);
        // 续期后的到期时刻没变，期末存量也不该变。
        Assert.Equal(dotsOnly.RemainingDotExpectedDamage, refreshed.RemainingDotExpectedDamage, 6);
        // 45000 ms 上满两条：跳数不因为续期而变化。
        Assert.Equal(dotsOnly.DotExpectedDamage, refreshed.DotExpectedDamage, 6);
    }

    [Fact]
    public void HorizonTruncatedStockDoesNotCountTicksBeyondTheHorizon()
    {
        // rollout 的评分只看 8 个 GCD：存量必须截在 horizon 末端，
        // 否则续毒会把 horizon 之外的跳伤白算进分数（同一批跳被 total 与存量各记一次）。
        var profile = PriorityModelProfile.FromStats(90_000, 0, SimulatedCombatStats.Level100Base, NoPartyWindow);
        var model = new PriorityModel(profile);
        model.Restore(new PriorityModelSeed(
            0,
            0,
            0,
            BardSong.None,
            0,
            0,
            Statuses:
            [
                new PriorityModelSeedStatus(1200, 30_000, 1, 20d),
                new PriorityModelSeedStatus(1201, 30_000, 1, 25d)
            ],
            Uses: [],
            WeaponUses: 0));

        // 两条 DoT 各 30 秒：每跳 20×1.02 = 20.4 与 25×1.02 = 25.5。
        // 到 20 秒为止 6 跳（3 s 网格 3000..18000）→ 6 × 45.9 = 275.4；到 30 秒为止 10 跳 → 459。
        var full = model.DotStockAtCurrent(0);
        var clipped = model.DotStockUntil(20_000);
        Assert.Equal(459d, full, 6);
        Assert.Equal(275.4d, clipped, 6);
        Assert.Equal(459d, model.DotStockUntil(30_000), 6);
        Assert.True(full > clipped);
    }

    [Fact]
    public void TheExpectedDamageReadingIsInitOnlyAndOutsideThePositionalContract()
    {
        var property = typeof(ScenarioReplicaReading).GetProperty(
            nameof(ScenarioReplicaReading.PolicyExpectedDamage),
            BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(property);
        Assert.Equal(typeof(double), property.PropertyType);
        Assert.NotNull(property.SetMethod);

        // init 访问器：编译期带 `IsExternalInit` 修饰，位置构造器与评分口径都碰不到它。
        var modifiers = property.SetMethod.ReturnParameter.GetRequiredCustomModifiers();
        Assert.Contains(typeof(IsExternalInit), modifiers);

        // 它不是位置参数：加这一项没有改变 `ScenarioReplicaReading` 的构造契约（既有调用点零改动）。
        var positional = typeof(ScenarioReplicaReading)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(parameter => parameter.Name);
        Assert.DoesNotContain(nameof(ScenarioReplicaReading.PolicyExpectedDamage), positional);
    }
}
