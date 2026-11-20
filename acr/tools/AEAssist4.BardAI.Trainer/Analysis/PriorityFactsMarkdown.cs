using System.Globalization;
using System.Text;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>效果账的 markdown 渲染（确定性：同一份账逐字相同）。</summary>
internal static class PriorityFactsMarkdown
{
    /// <summary>写到 <paramref name="path"/>，返回实际写入的路径。</summary>
    public static string Write(ActionEffectModel model, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Render(model), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>渲染成 markdown 文本。</summary>
    public static string Render(ActionEffectModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var text = new StringBuilder();
        text.Append("# 纯事实动作效果账\n\n");
        text.Append("全部来自 `GeneratedFacts` + `BardActions` + `BardActionTable` 的声明（`analyze priority-facts`），");
        text.Append("不读 FFLogs、三轴或任何战斗读数；没有声明的事实写 `no declared effect` / `none`，不猜。\n\n");
        text.Append("边际价值模型（供 S2 单副本模型求解消费；当前没有消费者）：\n\n");
        text.Append("`v(action, s) = immediate(s) + grants(s) + gauge(s) + dot(s)`\n\n");
        text.Append("即时威力按当前状态取档；授予 buff 的价值只到「声明」这一层（倍率/发动率/DoT tick/触发率），");
        text.Append("facts 没有「一个 buff 值多少威力」的字段，所以不折算。下面的静态表是它在「无 buff、无状态」时的投影。\n\n");

        AppendEffects(text, model);
        AppendRates(text, model);
        AppendProjection(text, model);
        AppendDependencies(text, model);
        AppendGaps(text, model);

        text.Append(string.Create(CultureInfo.InvariantCulture, $"\nfactsHash: `{GeneratedFacts.FactsHash}`\n"));
        return text.ToString();
    }

    private static void AppendEffects(StringBuilder text, ActionEffectModel model)
    {
        text.Append("## 一、动作效果账（授予 buff / 量谱 / 依赖）\n\n");
        text.Append("| 动作 | 类别 | 基础威力 | 授予状态 | 量谱 | 消耗 | 前提 | 条件档 | 备注 |\n");
        text.Append("|---|---|---:|---|---|---|---|---|---|\n");
        foreach (var action in model.Actions)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| `{action.Key}` | {action.Category} | {action.BasePotency:0.#} | {GrantsText(action)} "
                + $"| {action.Resource} | {ListText(action.Consumes)} | {action.Requirement} | {TiersText(action)} | {action.Note} |\n"));
        }

        text.Append('\n');
    }

    private static void AppendRates(StringBuilder text, ActionEffectModel model)
    {
        text.Append("## 二、复唱折算率（不是可达速率）\n\n");
        text.Append("`复唱折算率 = 基础威力 × 1000 / 复唱`。它只回答「这个动作自身的复唱值多少威力/秒」，");
        text.Append("不回答「一局里能打几次」：资源门控的动作（`resource-gated`）受 buff/量谱限制，");
        text.Append("0 威力动作（歌/爆发/防御）没有这一列的意义。**它不是优先级。**\n\n");
        text.Append("| 动作 | 类别 | 复唱(ms) | 折算率 | 口径 |\n");
        text.Append("|---|---|---:|---:|---|\n");
        foreach (var row in PriorityFactsTable.Build(model))
        {
            if (row.BasePotency <= 0)
                continue;
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| `{row.Key}` | {row.Category} | {row.RecastMs:0} | {row.RecastRate:0.##} | {row.RateBasis} |\n"));
        }

        text.Append('\n');
    }

    private static void AppendProjection(StringBuilder text, ActionEffectModel model)
    {
        text.Append("## 三、静态投影（无 buff、无状态）\n\n");
        text.Append("`应用总量 = 基础威力 + 新买到的 DoT`；`refreshOnly` 的 DoT 单列，因为它只延长剩余时长，");
        text.Append("不新买到 tick。0 威力动作另起一段（它们买的是 buff/歌/量谱，不是即时威力）。\n\n");
        text.Append("| 动作 | 类别 | 即时威力 | 新 DoT | 只刷新 DoT | 应用总量 | 备注 |\n");
        text.Append("|---|---|---:|---:|---:|---:|---|\n");
        foreach (var row in PriorityFactsTable.Build(model))
        {
            if (row.BasePotency <= 0)
                continue;
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"| `{row.Key}` | {row.Category} | {row.BasePotency:0.#} | {row.DotNewPotency:0.#} "
                + $"| {row.DotRefreshOnlyPotency:0.#} | {row.ApplicationPotency:0.#} | {row.Note} |\n"));
        }

        text.Append("\n0 威力动作（买 buff / 歌 / 量谱，不买即时威力）：\n\n");
        foreach (var row in PriorityFactsTable.Build(model))
        {
            if (row.BasePotency > 0)
                continue;
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"- `{row.Key}`（{row.Category}）：{row.Note}；授予/量谱见效果账。\n"));
        }

        text.Append('\n');
    }

    private static void AppendDependencies(StringBuilder text, ActionEffectModel model)
    {
        text.Append("## 四、依赖图（谁使能谁）\n\n");
        if (model.Dependencies.Count == 0)
        {
            text.Append("（没有可连的边）\n\n");
            return;
        }

        foreach (var edge in model.Dependencies.OrderBy(edge => edge.From, StringComparer.Ordinal)
                     .ThenBy(edge => edge.To, StringComparer.Ordinal)
                     .ThenBy(edge => edge.Condition, StringComparer.Ordinal))
        {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"- `{edge.From}` → `{edge.To}`（{edge.Condition}）\n"));
        }

        text.Append('\n');
    }

    private static void AppendGaps(StringBuilder text, ActionEffectModel model)
    {
        text.Append("## 五、facts 缺口清单（S2 建模必须显式补）\n\n");
        foreach (var gap in model.Gaps)
            text.Append(string.Create(CultureInfo.InvariantCulture, $"- {gap}\n"));
        text.Append('\n');
    }

    private static string GrantsText(ActionEffect action)
    {
        if (action.Grants.Count == 0)
            return "none";
        return string.Join(
            "; ",
            action.Grants.Select(grant =>
            {
                var flags = (grant.RefreshOnly ? " refresh-only" : string.Empty)
                    + $" {grant.Side}"
                    + (string.IsNullOrEmpty(grant.StacksFromGauge) || grant.StacksFromGauge == "none"
                        ? string.Empty
                        : $" stacks-from={grant.StacksFromGauge}")
                    + (grant.Condition == "none" ? string.Empty : $" when {grant.Condition}");
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"status:{grant.StatusId} {grant.DurationMs / 1000.0:0.#}s{flags} = {grant.Effect}");
            }));
    }

    private static string TiersText(ActionEffect action)
    {
        if (action.Tiers.Count == 0)
            return "flat";
        return string.Join(
            ", ",
            action.Tiers.Select(tier => tier.Condition.StartsWith("linear ", StringComparison.Ordinal)
                ? tier.Condition
                : string.Create(CultureInfo.InvariantCulture, $"{tier.Condition} = {tier.Potency:0.#}")));
    }

    private static string ListText(IReadOnlyList<string> values) =>
        values.Count == 0 ? "none" : string.Join("; ", values);
}
