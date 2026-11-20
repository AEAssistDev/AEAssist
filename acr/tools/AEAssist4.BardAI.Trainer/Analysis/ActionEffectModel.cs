using System.Globalization;

using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>依赖图的一条边：`From` 授予的东西是 `To` 的 `Condition`。</summary>
internal sealed record EffectDependency(string From, string To, string Condition);

/// <summary>
/// 动作效果账与依赖图：从 `GeneratedFacts` + `BardActions` + `BardActionTable` 的声明建，
/// 不读战斗读数、不把 buff 折算成威力（facts 没有那个字段）。
///
/// <para>
/// 边际价值模型（供 S2 单副本模型求解消费；当前没有消费者）：
/// <c>v(action, s) = immediate(s) + grants(s) + gauge(s) + dot(s)</c>——
/// 即时威力（按当前状态取档）、授予 buff 的声明价值、量谱变化对后续可用性的影响、DoT 覆盖价值。
/// 静态表只是它在「无 buff、无状态」时的投影。
/// </para>
/// </summary>
internal sealed record ActionEffectModel(
    // 全部动作的效果账（按 key 排序）。
    IReadOnlyList<ActionEffect> Actions,
    // 依赖图的边。
    IReadOnlyList<EffectDependency> Dependencies,
    // facts 里没有字段、因而无法量化的关系。
    IReadOnlyList<string> Gaps)
{
    /// <summary>按 key 找一行；找不到返回 null。</summary>
    public ActionEffect? Find(string key)
    {
        foreach (var action in Actions)
        {
            if (string.Equals(action.Key, key, StringComparison.Ordinal))
                return action;
        }

        return null;
    }

    /// <summary>边际价值公式的可读形式（不填数，因为 buff 的价值没有声明字段）。</summary>
    public static string MarginalFormula(ActionEffect action) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"v({action.Key}, s) = immediate(s) + grants({action.Grants.Count}) + gauge({action.Gauge.Count}) + dot(s)");

    /// <summary>建整张账：动作 → 授予状态 → 使能动作 → 条件加成。</summary>
    public static ActionEffectModel Build() => Build(BardActions.Defs);

    /// <summary>按给定动作表建整张账；测试用它注入缺 facts 的假动作。</summary>
    internal static ActionEffectModel Build(IReadOnlyList<BardActionDef> defs)
    {
        var built = new List<(BardActionDef Def, GeneratedFactAction Fact, ActionEffect Effect)>();
        foreach (var def in defs)
        {
            var fact = FindFact(def.CanonicalId)
                ?? throw new InvalidDataException(
                    $"facts has no action row for '{def.Key.Value}' ({def.CanonicalId}); "
                    + "the effect ledger would silently lose it.");
            built.Add((def, fact, BuildEffect(def, fact)));
        }

        var dependencies = BuildDependencies(built);
        var actions = built
            .Select(entry => entry.Effect with
            {
                EnabledBy = dependencies.Where(edge => edge.To == entry.Effect.Key).Select(edge => edge.From).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
                Enables = dependencies.Where(edge => edge.From == entry.Effect.Key).Select(edge => edge.To).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            })
            .Append(PotionEffect())
            .OrderBy(action => action.Key, StringComparer.Ordinal)
            .ToArray();

        return new ActionEffectModel(actions, dependencies, GapsList());
    }

    /// <summary>按 facts 的 `Id` 找一行；找不到返回 null。</summary>
    internal static GeneratedFactAction? FindFact(uint actionId)
    {
        foreach (var fact in GeneratedFacts.Actions)
        {
            if (fact.Id == actionId)
                return fact;
        }

        return null;
    }

    // 一行动作的账：授予、量谱、消耗、条件档。效果文本只抄声明，读不到就写 no declared effect。
    private static ActionEffect BuildEffect(BardActionDef def, GeneratedFactAction fact)
    {
        var grants = new List<StatusGrant>(fact.AppliedStatuses.Length);
        foreach (var applied in fact.AppliedStatuses)
        {
            grants.Add(new StatusGrant(
                applied.StatusId,
                applied.DurationMs,
                applied.RefreshOnly,
                applied.Side,
                applied.ProcPermille,
                applied.Proc,
                applied.StacksFromGauge,
                ConditionText(applied.Condition),
                applied.PotencyPerTick,
                applied.TickIntervalMs,
                EffectText(applied)));
        }

        var gauge = new List<GaugeChange>(fact.GaugeEffects.Length);
        foreach (var effect in fact.GaugeEffects)
        {
            gauge.Add(new GaugeChange(
                effect.Field,
                effect.Delta,
                effect.Value,
                effect.DurationMs,
                effect.Kind,
                ConditionText(effect.Condition)));
        }

        var consumes = new List<string>();
        foreach (var status in fact.ConsumedStatuses)
            consumes.Add(string.Create(CultureInfo.InvariantCulture, $"status:{status}"));
        foreach (var effect in fact.GaugeEffects)
        {
            if (effect.Delta < 0)
                consumes.Add(string.Create(CultureInfo.InvariantCulture, $"{effect.Field} {effect.Delta}"));
        }

        var refreshOnly = grants.Any(grant => grant.RefreshOnly);
        return new ActionEffect(
            def.Key.Value,
            Category(def.Tags),
            def.CanonicalId,
            fact.Potency,
            fact.RecastMs,
            fact.Charges,
            fact.Preconditions.Length > 0,
            grants,
            gauge,
            consumes,
            RequirementText(fact),
            ResourceText(gauge),
            Tiers(def.CanonicalId),
            [],
            [],
            refreshOnly ? "refresh-only: extends DoT duration; no new ticks" : "none");
    }

    // 条件档：线性缩放给满值那一档，分档按声明顺序全部列出（不折叠，便于看条件）。
    private static IReadOnlyList<ConditionalTier> Tiers(uint actionId)
    {
        var tiers = new List<ConditionalTier>();
        foreach (var linear in BardActionTable.BardLinearPotencyScalings)
        {
            if (linear.ActionId != actionId)
                continue;
            var max = GaugeMax(linear.Field);
            var atMax = max is null
                ? linear.PotencyAtBase
                : linear.PotencyAtBase + (linear.PotencyPerPoint * (max.Value - linear.FieldBase));
            var tail = max is null ? string.Empty : $", {max.Value}→{atMax:0.#}";
            tiers.Add(new ConditionalTier(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"linear {linear.Field.Name}: {linear.FieldBase}→{linear.PotencyAtBase:0.#}, +{linear.PotencyPerPoint:0.#}/pt{tail}"),
                atMax));
        }

        foreach (var banded in BardActionTable.BardPotencyScalings)
        {
            if (banded.ActionId != actionId)
                continue;
            foreach (var tier in banded.Tiers)
                tiers.Add(new ConditionalTier(ConditionText(tier.Condition), tier.Potency));
        }

        return tiers;
    }

    // 依赖图：前提里的状态/量谱由谁授予。只连 facts 声明得出的边；连不出的写进缺口清单。
    private static List<EffectDependency> BuildDependencies(
        IReadOnlyList<(BardActionDef Def, GeneratedFactAction Fact, ActionEffect Effect)> built)
    {
        var edges = new List<EffectDependency>();
        foreach (var (_, fact, effect) in built)
        {
            foreach (var condition in fact.Preconditions)
            {
                var conditionText = ConditionText(condition);
                foreach (var candidate in built)
                {
                    if (candidate.Effect.Key == effect.Key)
                        continue;

                    if (condition.Kind is "owns-status" or "owns-any-status" or "owns-status-with-stacks"
                        && candidate.Effect.Grants.Any(grant => grant.StatusId == condition.StatusId
                            || (condition.Kind == "owns-any-status" && grant.StatusId == condition.Value)))
                    {
                        // `owns-any-status` 的第二个 id 在 `Value` 里（例如 3861 或 128）。
                        edges.Add(new EffectDependency(candidate.Effect.Key, effect.Key, conditionText));
                    }
                    else if (condition.Kind is "gauge-at-least" or "gauge-equals"
                        && candidate.Effect.Gauge.Any(change => Produces(change, condition)))
                    {
                        edges.Add(new EffectDependency(candidate.Effect.Key, effect.Key, conditionText));
                    }
                }

                // 灵魂之声没有动作级产出：它跟着诗心走（+SoulVoicePerRepertoire/层）。
                if (condition.Kind == "gauge-at-least" && condition.Field == "soul-voice")
                {
                    foreach (var candidate in built)
                    {
                        if (candidate.Effect.Key == effect.Key)
                            continue;
                        if (!candidate.Effect.Gauge.Any(change => change.Field == "repertoire" && change.Delta > 0))
                            continue;
                        edges.Add(new EffectDependency(
                            candidate.Effect.Key,
                            effect.Key,
                            string.Create(
                                CultureInfo.InvariantCulture,
                                $"{conditionText} (via repertoire, +{GeneratedFacts.Gauge.SoulVoicePerRepertoire} soul-voice per stack)")));
                    }
                }
            }
        }

        return edges;
    }

    // 产出侧：`add` 的正增量，或 `set` 到满足门槛的值（歌把 active-song 设成 1/2/3）。
    private static bool Produces(GaugeChange change, GeneratedFactCondition condition)
    {
        if (change.Field != condition.Field)
            return false;
        if (change.Delta > 0)
            return true;
        if (change.Kind != "set")
            return false;
        // `gauge-equals` 要精确相等；`gauge-at-least` 接受更高的档。
        return condition.Kind == "gauge-equals"
            ? change.Value == condition.Value
            : change.Value >= condition.Value;
    }

    // 药水不在 `BardActions` 的决策空间里（道具，宿主解析 id），但效果账要把它摆出来。
    private static ActionEffect PotionEffect()
    {
        var grant = new StatusGrant(
            BardActionTable.BardPotionStatusId,
            BardActionTable.BardPotionStatusDurationMs,
            RefreshOnly: false,
            Side: "self",
            ProcPermille: 0,
            Proc: "none",
            StacksFromGauge: "none",
            Condition: "none",
            TickPotency: 0f,
            TickIntervalMs: 0L,
            Effect: EffectTextForStatus(BardActionTable.BardPotionStatusId));
        return new ActionEffect(
            "grade-4-dexterity-potion",
            "potion",
            BardActionTable.BardPotionItemId,
            0d,
            BardActionTable.BardPotionRecastMs,
            1,
            ResourceGated: false,
            [grant],
            [],
            [],
            "none",
            "none",
            [],
            [],
            [],
            "not in BardActions; the host resolves the item id");
    }

    // 效果文本：DoT tick、伤害倍率、暴击/直击发动率、proc 触发率，全部抄声明。
    private static string EffectText(GeneratedFactAppliedStatus applied) =>
        BuildEffectText(applied.StatusId, applied.PotencyPerTick, applied.TickIntervalMs, applied.ProcPermille, applied.Proc);

    private static string EffectTextForStatus(uint statusId) =>
        BuildEffectText(statusId, 0, 0, 0, "none");

    private static string BuildEffectText(uint statusId, float tickPotency, long tickIntervalMs, int procPermille, string proc)
    {
        var parts = new List<string>();
        if (tickPotency > 0 && tickIntervalMs > 0)
        {
            parts.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"dot {tickPotency:0.#}/{tickIntervalMs / 1000.0:0.#}s"));
        }

        parts.AddRange(DamageText(statusId));
        if (procPermille > 0)
        {
            parts.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"proc {proc} {procPermille / 10.0:0.#}%"));
        }

        return parts.Count == 0 ? "no declared effect" : string.Join(", ", parts);
    }

    private static IEnumerable<string> DamageText(uint statusId)
    {
        foreach (var modifier in BardActionTable.BardDamageModifiers)
        {
            if (modifier.StatusId != statusId)
                continue;
            var text = string.Create(CultureInfo.InvariantCulture, $"damage x{modifier.Multiplier:0.00}");
            if (modifier.PerStackBonus > 0)
                text += string.Create(CultureInfo.InvariantCulture, $" +{modifier.PerStackBonus * 100:0.#}%/stack");
            if (modifier.PartyWide)
                text += " (party)";
            yield return text;
        }

        foreach (var rate in BardActionTable.BardRateModifiers)
        {
            if (rate.Condition.Kind != SimulatedConditionKind.OwnsStatus || rate.Condition.StatusId != statusId)
                continue;
            if (rate.CriticalHitRateBonus > 0)
                yield return string.Create(CultureInfo.InvariantCulture, $"crit +{rate.CriticalHitRateBonus * 100:0.#}%");
            if (rate.DirectHitRateBonus > 0)
                yield return string.Create(CultureInfo.InvariantCulture, $"direct-hit +{rate.DirectHitRateBonus * 100:0.#}%");
            if (rate.PartyWide)
                yield return "(party)";
        }
    }

    private static string Category(BardActionTag tags)
    {
        if (tags.HasFlag(BardActionTag.Song))
            return "song";
        if (tags.HasFlag(BardActionTag.Defensive))
            return "defensive";
        if (tags.HasFlag(BardActionTag.BurstBuff) || tags.HasFlag(BardActionTag.BurstCooldown))
            return "burst";
        if (tags.HasFlag(BardActionTag.Gcd))
            return tags.HasFlag(BardActionTag.Dot) || tags.HasFlag(BardActionTag.DotRefresh) ? "gcd-dot" : "gcd";
        return "ogcd";
    }

    private static string ConditionText(GeneratedFactCondition? condition)
    {
        if (condition is null)
            return "none";
        return condition.Kind switch
        {
            "gauge-at-least" => $"{condition.Field}>={condition.Value}",
            "gauge-equals" => $"{condition.Field}={condition.Value}",
            "gauge-not-equals" => $"{condition.Field}!={condition.Value}",
            "owns-status" => $"status:{condition.StatusId}",
            "owns-status-with-stacks" => $"status:{condition.StatusId}>={condition.Value}",
            "owns-any-status" => $"status:{condition.StatusId}/{condition.Value}",
            _ => string.Create(CultureInfo.InvariantCulture, $"{condition.Kind}:{condition.Field}={condition.Value}"),
        };
    }

    private static string ConditionText(SimulatedSkillCondition condition) => condition.Kind switch
    {
        SimulatedConditionKind.GaugeAtLeast => $"{condition.Field.Name}>={condition.Value}",
        SimulatedConditionKind.GaugeEquals => $"{condition.Field.Name}={condition.Value}",
        SimulatedConditionKind.GaugeNotEquals => $"{condition.Field.Name}!={condition.Value}",
        SimulatedConditionKind.OwnsStatus => $"status:{condition.StatusId}",
        SimulatedConditionKind.OwnsStatusWithStacks => $"status:{condition.StatusId}>={condition.Value}",
        SimulatedConditionKind.OwnsAnyStatus => $"status:{condition.StatusId}/{condition.Value}",
        SimulatedConditionKind.LacksStatus => $"!status:{condition.StatusId}",
        _ => condition.Kind.ToString(),
    };

    private static string RequirementText(GeneratedFactAction fact)
    {
        if (fact.Preconditions.Length == 0)
            return "none";
        return string.Join(" && ", fact.Preconditions.Select(ConditionText));
    }

    private static string ResourceText(IReadOnlyList<GaugeChange> gauge)
    {
        if (gauge.Count == 0)
            return "none";

        var parts = new List<string>(gauge.Count);
        foreach (var change in gauge)
        {
            parts.Add(change.Kind switch
            {
                "add" => change.Field == "repertoire" && change.Delta <= -4
                    ? string.Create(CultureInfo.InvariantCulture, $"{change.Field} {change.Delta:+0;-0;0} (all stacks, max 4)")
                    : string.Create(CultureInfo.InvariantCulture, $"{change.Field} {change.Delta:+0;-0;0}"),
                "set" => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{change.Field}={change.Value} for {change.DurationMs / 1000.0:0.#}s"),
                "clear-codas" => "codas=0",
                _ => $"{change.Kind}:{change.Field}",
            });
        }

        return string.Join("; ", parts);
    }

    private static int? GaugeMax(SimulatedGaugeField field)
    {
        if (field.Id == SimulatedGaugeFieldId.SoulVoice)
            return GeneratedFacts.Gauge.SoulVoiceMax;
        if (field.Id == SimulatedGaugeFieldId.Repertoire)
        {
            return Math.Max(
                GeneratedFacts.Gauge.RepertoireMaxMagesBallad,
                Math.Max(GeneratedFacts.Gauge.RepertoireMaxArmysPaeon, GeneratedFacts.Gauge.RepertoireMaxWanderersMinuet));
        }

        return null;
    }

    // facts 缺口清单：S2 建模时必须显式补的输入；不许在这些位置猜数。
    private static IReadOnlyList<string> GapsList() =>
    [
        "soul-voice has no per-action producer: +" + GeneratedFacts.Gauge.SoulVoicePerRepertoire
            + "/repertoire lives in GeneratedGauge, not in an action's GaugeEffects",
        "coda accumulation (SetSong adds a coda) is not in GaugeEffects; only BardGaugeModel.Apply knows it, "
            + "so radiant-finale's coda-count requirement has no producer edge",
        "DoT snapshot semantics (crit/direct-hit/damage taken at apply time) has no readable field",
        "trait/passive damage increases (level traits) are not in facts",
        "buff value in potency is not declared: only multipliers, rates, DoT ticks and proc permille are",
        "the potion's x1.10 damage is a modelled value, not a client reading",
        "song procs are a global 3s timer (GeneratedGauge), not a per-action trigger rate",
        "set-type gauge production (songs set active-song) has no dedicated field: the edge is inferred from the "
            + "declared value, and the mode's duration is not modelled as a resource",
    ];
}
