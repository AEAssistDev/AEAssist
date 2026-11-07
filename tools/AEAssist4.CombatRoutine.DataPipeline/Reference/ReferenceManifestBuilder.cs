using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// 从已归一化的序列算冻结清单（`data reference` 的正文）。
/// 纯函数：同一份输入两次调用逐字段相同；输入为空抛 `InvalidDataException`，不产出空清单。
/// </summary>
public static class ReferenceManifestBuilder
{
    /// <summary>算清单。`set` 是集名（只用于记录），`factsPath` 是 facts.json 的源路径（只用于记录）。</summary>
    public static ReferenceManifest Build(
        string set,
        string factsPath,
        FactsActionTable table,
        IReadOnlyList<ReferenceSequenceRow> rows)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
            throw new InvalidDataException($"{set}: no parse rows, nothing to freeze.");

        var gcd = 0;
        var ogcd = 0;
        var item = 0;
        var unknown = 0;
        var mapped = 0;
        var totalActions = 0;
        var deaths = 0;

        // guid → (name, kind, mapped, count)；name 取第一次见到的那个（文件顺序确定，故可复现）。
        var histogram = new Dictionary<long, (string Name, string Kind, bool Mapped, int Count)>();
        var perParse = new List<ReferenceManifest.ParseRow>(rows.Count);

        foreach (var row in rows)
        {
            var rowDeaths = row.Deaths?.Count ?? 0;
            deaths += rowDeaths;

            var rowUnmapped = 0;
            var rowActions = 0;
            if (row.Actions is { } actions)
            {
                foreach (var action in actions)
                {
                    rowActions++;
                    totalActions++;

                    // 序列行自称的 kind/mapped 就是事实（它由写入端用同一张表判过）；
                    // 不重判：重判会把"文件里写了什么"与"表里说什么"悄悄换掉，
                    // 而后者正是 `data ingest` 的职责。清单只统计。
                    switch (action.Kind)
                    {
                        case "gcd": gcd++; break;
                        case "ogcd": ogcd++; break;
                        case "item": item++; break;
                        default: unknown++; break;
                    }

                    if (action.Mapped)
                        mapped++;
                    else
                        rowUnmapped++;

                    if (histogram.TryGetValue(action.Id, out var existing))
                    {
                        histogram[action.Id] = existing with { Count = existing.Count + 1 };
                    }
                    else
                    {
                        histogram[action.Id] = (action.Name, action.Kind, action.Mapped, 1);
                    }
                }
            }

            perParse.Add(new ReferenceManifest.ParseRow
            {
                Rank = row.Rank,
                Player = row.Player,
                ReportId = row.ReportId,
                FightId = row.FightId,
                DurationMs = row.DurationMs,
                Actions = rowActions,
                UnmappedActions = rowUnmapped,
                Deaths = rowDeaths,
            });
        }

        var guidRows = histogram
            .Select(pair => new ReferenceManifest.GuidRow
            {
                Id = pair.Key,
                Name = pair.Value.Name,
                Kind = pair.Value.Kind,
                Mapped = pair.Value.Mapped,
                Count = pair.Value.Count,
            })
            // count 降序、同数按 id 升序：两趟稳定排序，与化石版的可读性一致。
            .OrderByDescending(static guid => guid.Count)
            .ThenBy(static guid => guid.Id)
            .ToList();

        return new ReferenceManifest
        {
            Set = set,
            FactsPath = factsPath,
            FactsHash = table.FactsHash,
            GameVersion = table.GameVersion,
            ActionTableHash = ActionTableHash(table),
            ActionsInTable = table.Count,
            Parses = rows.Count,
            Actions = totalActions,
            GcdActions = gcd,
            OgcdActions = ogcd,
            ItemActions = item,
            UnknownActions = unknown,
            MappedActions = mapped,
            Deaths = deaths,
            GuidHistogram = guidRows,
            PerParse = perParse,
        };
    }

    /// <summary>
    /// 动作表的规范哈希：对 `(id, kind)` 按 id 排序后写固定文本再取 SHA-256。
    ///
    /// <para>
    /// 它回答的是"这份清单用的是哪张表"，而且是本工具能自己复算的那种。
    /// 不要拿它跟 `MechanicsProfileHash`（`test/AEAssist4.Simulation/Profiles` 里那个）比：
    /// 那个哈希把前提、施加状态、量谱效果全串进去了，本工具只算 id 与类别。两者用途不同，
    /// 混用会让"参考集换了"与"机制描述换了"看起来是同一件事。
    /// </para>
    /// </summary>
    public static string ActionTableHash(FactsActionTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        var builder = new StringBuilder(table.Count * 24);
        builder.Append('[');
        var first = true;
        foreach (var (id, kind) in table.Entries.OrderBy(static pair => pair.Key))
        {
            if (!first)
                builder.Append(',');
            first = false;
            builder.Append('[')
                .Append(id.ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(kind)
                .Append(']');
        }

        builder.Append(']');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
