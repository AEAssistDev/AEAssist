
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Machinist;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>生成事实表与手写世界表逐字段对账；生成物有字段但没被读时会在这里红。</summary>
public sealed class FactsReconciliationTests
{
    [Fact]
    public void GeneratedActionsMatchEveryFieldOfTheHandwrittenTable()
    {
        var expected = BardActionTable.BardDefaults;
        var actual = GeneratedFacts.Actions;
        Assert.Equal(expected.Count, actual.Length);

        for (var index = 0; index < expected.Count; index++)
        {
            var left = expected[index];
            var right = actual[index];
            var where = $"action[{index}] id={left.ActionId}";
            Assert.Equal(left.ActionId, right.Id);
            Assert.Equal(left.CanonicalId, right.CanonicalId);
            Assert.Equal(Kind(left.Kind), right.Kind);
            Assert.Equal(left.Potency, right.Potency);
            Assert.Equal(left.RecastMs, right.RecastMs);
            Assert.Equal(left.Charges, right.Charges);
            Assert.Equal(left.RangeYalms, right.RangeYalms);
            Assert.Equal(left.ResourceCost, right.ResourceCost);
            Assert.Equal(left.ReplacementInto, right.ReplacementInto);
            Assert.Equal(left.ReplacementMinLevel, right.ReplacementMinLevel);
            Assert.Equal(left.CastMs, right.CastMs);
            Assert.Equal(left.AnimationLockMs, right.AnimationLockMs);
            Assert.Equal(left.RecastGroup ?? -1, right.RecastGroup);
            Assert.Equal(left.Level, right.Level);
            Assert.True(BardActionTable.TryGetBardActionKey(right.Id, out var expectedKey), $"{where}: key {right.Key}");
            Assert.Equal(expectedKey, right.Key);
            Assert.True(BardActionTable.TryGetBardActionId(right.Key, out var keyedId), $"{where}: key {right.Key}");
            Assert.Equal(right.Id, keyedId);

            Assert.Equal(left.Preconditions?.Count ?? 0, right.Preconditions.Length);
            for (var condition = 0; condition < right.Preconditions.Length; condition++)
                AssertCondition(left.Preconditions![condition], right.Preconditions[condition], $"{where} precondition[{condition}]");

            Assert.Equal(left.AppliedStatuses?.Count ?? 0, right.AppliedStatuses.Length);
            for (var status = 0; status < right.AppliedStatuses.Length; status++)
                AssertAppliedStatus(left.AppliedStatuses![status], right.AppliedStatuses[status], $"{where} status[{status}]");

            Assert.Equal(left.GaugeEffects?.Count ?? 0, right.GaugeEffects.Length);
            for (var effect = 0; effect < right.GaugeEffects.Length; effect++)
                AssertGaugeEffect(left.GaugeEffects![effect], right.GaugeEffects[effect], $"{where} effect[{effect}]");

            Assert.Equal(left.ConsumedStatuses ?? [], right.ConsumedStatuses);
            Assert.Equal(left.ConsumeOnlyFirstAvailableStatus, right.ConsumeOnlyFirstAvailableStatus);
        }
    }

    [Fact]
    public void GeneratedStatusesMatchTheAppliedStatusFacts()
    {
        var expected = BardActionTable.BardDefaults
            .SelectMany(spec => spec.AppliedStatuses ?? [])
            .GroupBy(status => status.StatusId)
            .Select(group => group.First())
            .OrderBy(status => status.StatusId)
            .ToArray();
        Assert.Equal(expected.Length, GeneratedFacts.Statuses.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].StatusId, GeneratedFacts.Statuses[index].Id);
            Assert.Equal(expected[index].DurationMs, GeneratedFacts.Statuses[index].DurationMs);
            Assert.Equal(expected[index].Potency, GeneratedFacts.Statuses[index].PotencyPerTick);
            Assert.Equal(expected[index].TickIntervalMs, GeneratedFacts.Statuses[index].TickIntervalMs);
        }
    }

    [Fact]
    public void JobFactsConstantsComeFromTheGeneratedFacts()
    {
        Assert.Equal(GeneratedFacts.GcdSlotMs, BardJobFacts.GcdSlotMs);
        Assert.Equal(GeneratedFacts.SongDurationMs, BardJobFacts.SongDurationMs);
        Assert.Equal(GeneratedFacts.SongCycleMs, BardJobFacts.SongCycleMs);
        Assert.Equal(GeneratedFacts.DotTickMs, BardJobFacts.DotTickMs);
        Assert.Equal(GeneratedFacts.DotDurationMs, BardJobFacts.DotDurationMs);
        Assert.Equal(GeneratedFacts.DotFullTicks, BardJobFacts.DotFullTicks);
        Assert.Equal(GeneratedFacts.CausticTickPotency, BardJobFacts.CausticTickPotency);
        Assert.Equal(GeneratedFacts.StormTickPotency, BardJobFacts.StormTickPotency);
        Assert.Equal(GeneratedFacts.IronJawsBasePotency, BardJobFacts.IronJawsBasePotency);
        Assert.Equal(GeneratedFacts.CausticBiteBasePotency, BardJobFacts.CausticBiteBasePotency);
        Assert.Equal(GeneratedFacts.StormbiteBasePotency, BardJobFacts.StormbiteBasePotency);
        Assert.Equal(GeneratedFacts.FactsHash, BardJobPack.FactsHashValue);
        Assert.Equal(BardJobFacts.SongDurationMs, GeneratedFacts.Gauge.SongDurationMs);
        Assert.Equal(BardJobFacts.DotDurationMs, GeneratedFacts.Gauge.DotDurationMs);
    }

    /// <summary>
    /// 两个包对宿主暴露的 <c>FactsHash</c> 必须非空，且等于各自事实内容算出来的那个值。
    ///
    /// <para>
    /// 诗人是生成物：包的常量直接读 <see cref="GeneratedFacts.FactsHash"/>。
    /// 机工没有生成物，事实是手写的 <see cref="MachinistJobFacts"/>：hash 由那份字面量自己算，
    /// 常量与算法若分叉（比如改了数值忘了更新常量）这条就红。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryJobPackExposesAFactsHashMatchingItsOwnFacts()
    {
        var bard = new BardJobPack();
        Assert.Equal(GeneratedFacts.FactsHash, bard.FactsHash);
        Assert.Equal(BardJobPack.FactsHashValue, bard.FactsHash);

        var machinist = new MachinistJobPack();
        Assert.False(string.IsNullOrWhiteSpace(machinist.FactsHash));
        Assert.Equal(MachinistJobFacts.FactsHash, machinist.FactsHash);
        Assert.Equal(MachinistJobFacts.ComputeFactsHash(), machinist.FactsHash);
    }

    /// <summary>
    /// gauge 的每一个数都必须等于量谱模型用的那个数。
    ///
    /// <para>
    /// 这条钉住的是一个真实缺口：`facts.json` 的 gauge 块是一串字面量写在导出器里的，
    /// 量谱模型里另有一串，两边各改各的。于是"发布出去的事实"与"世界真正按它演化的数"
    /// 可以完全无关，而两边各自的测试都绿——它们测的是各自那一份。
    /// </para>
    /// <para>
    /// 牙在这里：任何一边单独改一个数（上限、时长、节拍、复唱减少量、速度曲线）都会红。
    /// 网格那条还钉住"0.8 是由 4/5 算出来的"：改 `procSuccessesPerCycle` 而不改另外两个，
    /// 长期频率就对不上。
    /// </para>
    /// </summary>
    [Fact]
    public void GeneratedGaugeMatchesTheGaugeModel()
    {
        var gauge = GeneratedFacts.Gauge;

        Assert.Equal(BardGaugeFacts.MaxSoulVoice, gauge.SoulVoiceMax);
        Assert.Equal(BardGaugeFacts.MaxRepertoireFor(BardSong.MagesBallad), gauge.RepertoireMaxMagesBallad);
        Assert.Equal(BardGaugeFacts.MaxRepertoireFor(BardSong.ArmysPaeon), gauge.RepertoireMaxArmysPaeon);
        Assert.Equal(BardGaugeFacts.MaxRepertoireFor(BardSong.WanderersMinuet), gauge.RepertoireMaxWanderersMinuet);

        Assert.Equal(BardGaugeFacts.SongDurationMs, gauge.SongDurationMs);
        Assert.Equal(BardGaugeFacts.SongCycleMs, gauge.SongCycleMs);
        Assert.Equal(BardGaugeFacts.DotTickMs, gauge.DotTickMs);
        Assert.Equal(BardGaugeFacts.DotDurationMs, gauge.DotDurationMs);

        Assert.Equal(BardGaugeFacts.SongProcIntervalMs, gauge.SongProcIntervalMs);
        Assert.Equal(BardGaugeFacts.ProcCycleLength, gauge.ProcCycleLength);
        Assert.Equal(BardGaugeFacts.ProcSuccessesPerCycle, gauge.ProcSuccessesPerCycle);
        Assert.Equal(BardGaugeFacts.SoulVoicePerRepertoire, gauge.SoulVoicePerRepertoire);

        Assert.Equal(BardGaugeFacts.MuseDurationMs, gauge.MuseDurationMs);
        Assert.Equal(BardGaugeFacts.MuseMaxStacks, gauge.MuseMaxStacks);
        Assert.Equal(BardGaugeFacts.EthosDurationMs, gauge.EthosDurationMs);

        Assert.Equal(BardGaugeFacts.HeartbreakRecastGroup, gauge.BalladRecastGroup);
        Assert.Equal(BardGaugeFacts.BalladRecastReductionMs, gauge.BalladRecastReductionMs);

        // 速度曲线：发布的是整数百分数，逐档对。
        Assert.Equal(
            BardGaugeFacts.MuseSpeedPercentByStack.ToArray(),
            gauge.MuseSpeedPercentByStack);
        for (var stacks = 1; stacks <= BardGaugeFacts.MuseMaxStacks; stacks++)
        {
            Assert.Equal(BardGaugeFacts.MuseSpeedPercentFor(stacks) / 100f, BardGaugeFacts.MuseSpeedFor(stacks), 6);
            Assert.NotEqual(0, BardGaugeFacts.MuseSpeedPercentFor(stacks));
        }

        // 长期频率就是成功率本身（R1.2 起世界按独立伯努利裁决，4/5 网格已不再是来源）。
        // 仍从 `ProcPermille` 折回比例：两个数必须同源，不许各写一遍 0.8。
        Assert.Equal(
            BardGaugeFacts.ProcPermille / 1_000d,
            gauge.SongProcPerTick,
            9);
    }

    private static void AssertCondition(SimulatedSkillCondition left, GeneratedFactCondition right, string where)
    {
        Assert.Equal(Condition(left.Kind), right.Kind);
        Assert.Equal(left.StatusId, right.StatusId);
        Assert.Equal(Field(left.Field.Id), right.Field);
        Assert.Equal(left.Value, right.Value);
        Assert.NotEmpty(where);
    }

    private static void AssertAppliedStatus(SimulatedAppliedStatus left, GeneratedFactAppliedStatus right, string where)
    {
        Assert.Equal(left.StatusId, right.StatusId);
        Assert.Equal(left.DurationMs, right.DurationMs);
        Assert.Equal(left.Stacks, right.Stacks);
        Assert.Equal(left.CanDispel, right.CanDispel);
        Assert.Equal(left.Potency, right.PotencyPerTick);
        Assert.Equal(left.TickIntervalMs, right.TickIntervalMs);
        Assert.Equal(left.ProcPermille, right.ProcPermille);
        Assert.Equal(Side(left.Side), right.Side);
        Assert.Equal(Field(left.StacksFromGauge.Id), right.StacksFromGauge);
        Assert.Equal(left.RefreshOnly, right.RefreshOnly);
        Assert.Equal(Proc(left.Proc), right.Proc);
        if (left.Condition is { } condition)
        {
            Assert.NotNull(right.Condition);
            AssertCondition(condition, right.Condition, where);
        }
        else
        {
            Assert.Null(right.Condition);
        }
    }

    private static void AssertGaugeEffect(SimulatedGaugeEffect left, GeneratedFactGaugeEffect right, string where)
    {
        Assert.Equal(Effect(left.Kind), right.Kind);
        Assert.Equal(Field(left.Field.Id), right.Field);
        Assert.Equal(left.Value, right.Value);
        Assert.Equal(left.Delta, right.Delta);
        Assert.Equal(left.DurationMs, right.DurationMs);
        if (left.Condition is { } condition)
        {
            Assert.NotNull(right.Condition);
            AssertCondition(condition, right.Condition, where);
        }
        else
        {
            Assert.Null(right.Condition);
        }
    }

    private static string Kind(SimulatedActionKind kind) => kind switch
    {
        SimulatedActionKind.Gcd => "gcd",
        SimulatedActionKind.Ogcd => "ogcd",
        SimulatedActionKind.Item => "item",
        SimulatedActionKind.Potion => "potion",
        _ => "gcd",
    };

    private static string Condition(SimulatedConditionKind kind) => kind switch
    {
        SimulatedConditionKind.OwnsStatus => "owns-status",
        SimulatedConditionKind.OwnsAnyStatus => "owns-any-status",
        SimulatedConditionKind.OwnsStatusWithStacks => "owns-status-with-stacks",
        SimulatedConditionKind.GaugeAtLeast => "gauge-at-least",
        SimulatedConditionKind.GaugeEquals => "gauge-equals",
        SimulatedConditionKind.GaugeNotEquals => "gauge-not-equals",
        _ => "owns-status",
    };

    private static string Field(SimulatedGaugeFieldId field) => field switch
    {
        SimulatedGaugeFieldId.ActiveSong => "active-song",
        SimulatedGaugeFieldId.SoulVoice => "soul-voice",
        SimulatedGaugeFieldId.Repertoire => "repertoire",
        SimulatedGaugeFieldId.SongRemainingMs => "song-remaining-ms",
        SimulatedGaugeFieldId.CodaCount => "coda-count",
        _ => "none",
    };

    private static string Side(SimulatedStatusSide side) => side == SimulatedStatusSide.Self ? "self" : "target";

    private static string Proc(SimulatedProcKind proc) => proc switch
    {
        SimulatedProcKind.HawksEye => "hawks-eye",
        _ => "none",
    };

    private static string Effect(SimulatedGaugeEffectKind kind) => kind switch
    {
        SimulatedGaugeEffectKind.Add => "add",
        SimulatedGaugeEffectKind.ClearCodas => "clear-codas",
        _ => "set",
    };

    // ── 包目录 ↔ 生成事实表 ───────────────────────────────────────────────────
    //
    // 包（`src/AEAssist.ACR.BardAI`）的动作表以全限定名引入（`AEAssist.ACR.BardAI.Valuation.BardActions.Defs`，
    // 见下面的测试），与 `Simulation` 的生成事实表逐字段对账。

    /// <summary>
    /// 包的每个动作都必须与生成事实表逐字段一致。
    ///
    /// <para>
    /// 这条钉住的是一个真实存在的分叉：包内 `BardActions.Defs` 自己写了一份复唱，
    /// 世界从 `facts.json` 导出的表读另一份，两边各改各的。已经分叉了三个——
    /// `natures-minne` / `second-wind` / `arms-length` 包里写 90 s / 60 s / 60 s，
    /// 事实表是 120 s（Job Guide 7.5：三者都是 120 s，事实侧是对的）。
    /// </para>
    /// <para>
    /// 分叉的后果不是"差一点"：包以为减伤还有 30 s 就好了，世界说还有 120 s，
    /// 搜索出来的方案在真机上交不出去，而两边的测试都各自绿着。
    /// </para>
    /// <para>
    /// 牙在这里：把包内任何一个被事实化的动作改回手写错值，这条就红；
    /// 反过来把事实表改错也一样红（两条链共用同一张表）。
    /// </para>
    /// </summary>
    [Fact]
    public void PackageCatalogMatchesTheGeneratedFacts()
    {
        var defs = AEAssist.ACR.BardAI.Valuation.BardActions.Defs;
        Assert.NotEmpty(defs);

        foreach (var def in defs)
        {
            var action = FindGeneratedAction(def.CanonicalId);
            var where = $"BardAction.{def.Id} id={def.CanonicalId} key={def.Key}";

            Assert.True(action is not null, $"{where}: no generated fact for this action id");
            var fact = action!;

            Assert.Equal(def.Key.Value, fact.Key);
            Assert.Equal(def.CanonicalId, fact.Id);
            Assert.Equal(def.MaxCharges, fact.Charges);
            Assert.Equal(def.RecastMs, fact.RecastMs, 3);
            Assert.Equal(def.BasePotency, fact.Potency, 3);
            Assert.Equal(def.Kind == AEAssist4.CombatRoutine.Contracts.ActionKind.Gcd ? "gcd" : "ogcd", fact.Kind);
        }
    }

    // 生成表里按 id 找；找不到返回 null（测试里据此报"表里没有"）。
    private static GeneratedFactAction? FindGeneratedAction(uint id)
    {
        foreach (var action in GeneratedFacts.Actions)
        {
            if (action.Id == id)
                return action;
        }

        return null;
    }
}

