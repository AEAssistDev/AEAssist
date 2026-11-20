using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把效果账投影成「无 buff、无状态」的静态表：不读战斗读数、不读训练数据，只做算术。
///
/// <para>
/// 投影是 <see cref="ActionEffectModel"/> 的一个切片，不是另一套口径：DoT 的 tick 只在
/// facts 声明了 `PotencyPerTick` 时才有值，`refreshOnly` 单列，0 威力动作不参与排序比较。
/// </para>
/// </summary>
internal static class PriorityFactsTable
{
    /// <summary>按复唱折算率降序（同率按 key 排序）生成全表。</summary>
    public static IReadOnlyList<PriorityFactsRow> Build() => Build(ActionEffectModel.Build());

    /// <summary>用给定效果账生成静态表。</summary>
    internal static IReadOnlyList<PriorityFactsRow> Build(ActionEffectModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Actions
            .Select(Project)
            .OrderByDescending(row => row.RecastRate)
            .ThenBy(row => row.Key, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>投影一行；投影不改变任何声明，只做算术。</summary>
    internal static PriorityFactsRow Project(ActionEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);

        var dotNew = 0d;
        var dotRefresh = 0d;
        foreach (var grant in effect.Grants)
        {
            var ticks = TickPotency(grant);
            if (grant.RefreshOnly)
                dotRefresh += ticks;
            else
                dotNew += ticks;
        }

        var rate = effect.RecastMs > 0 ? effect.BasePotency * 1000d / effect.RecastMs : 0d;
        return new PriorityFactsRow(
            effect.Key,
            effect.Category,
            effect.BasePotency,
            effect.RecastMs,
            effect.Charges,
            rate,
            effect.ResourceGated ? "resource-gated" : "recast-bound",
            dotNew,
            dotRefresh,
            effect.BasePotency + dotNew,
            effect.Resource,
            effect.Requirement,
            TiersText(effect),
            effect.Note);
    }

    // 一次完整应用买到/刷新的 tick 总量。
    private static double TickPotency(StatusGrant grant)
    {
        if (grant.TickPotency <= 0 || grant.TickIntervalMs <= 0)
            return 0d;
        return grant.TickPotency * Math.Max(0L, grant.DurationMs) / grant.TickIntervalMs;
    }

    private static string TiersText(ActionEffect effect)
    {
        if (effect.Tiers.Count == 0)
            return "flat";
        return string.Join(
            ", ",
            effect.Tiers.Select(tier => tier.Condition.StartsWith("linear ", StringComparison.Ordinal)
                ? tier.Condition
                : string.Create(CultureInfo.InvariantCulture, $"{tier.Condition} = {tier.Potency:0.#}")));
    }
}
