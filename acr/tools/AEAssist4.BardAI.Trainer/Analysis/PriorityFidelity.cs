using System.Globalization;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 保真门：把模型的逐事件账与世界的伤害账按 <c>(时刻, 来源, 是否 DoT)</c> 三键配对，再按来源汇总。
///
/// <para>
/// 配对是严格的三键相等：账里的时刻与来源 id 就是从世界那份事件里抄过来的，配不上就说明模型在
/// 别处多记或少记了一发。配对失败的行不丢，留在逐来源的计数差里——那正是最该看的地方。
/// </para>
/// </summary>
internal static class PriorityFidelity
{
    /// <summary>比一次。</summary>
    /// <param name="model">模型跑同一条 时间轴 的结果。</param>
    /// <param name="world">这次真实回放的伤害账（<c>world.DamageLog</c>）。</param>
    /// <param name="worldWeighted">世界的 <c>TotalWeightedPotency</c>（账上没有逐行加权威力，只能整场取）。</param>
    internal static PriorityFidelityComparison Compare(
        PriorityModelResult model,
        IReadOnlyList<DiagnosticDamageEvent> world,
        double worldWeighted)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(world);

        // 世界账按三键分桶：同一键可能有多行（AoE溅射），所以桶里存下标而不是计数。
        var buckets = new Dictionary<(long AtMs, uint SourceId, bool IsDot), List<int>>(world.Count);
        for (var index = 0; index < world.Count; index++)
        {
            var key = (world[index].AtMs, world[index].SourceId, world[index].IsDot);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }

            list.Add(index);
        }

        var matched = new bool[world.Count];
        var paired = 0;
        var modelRows = model.Ledger;
        foreach (var entry in modelRows)
        {
            if (!buckets.TryGetValue((entry.AtMs, entry.SourceId, entry.IsDot), out var list))
                continue;

            for (var index = 0; index < list.Count; index++)
            {
                if (matched[list[index]])
                    continue;
                matched[list[index]] = true;
                paired++;
                break;
            }
        }

        var totals = new Dictionary<string, (int ModelCount, int WorldCount, double ModelPotency, double WorldPotency, double ModelExpected)>(StringComparer.Ordinal);
        foreach (var entry in modelRows)
        {
            var source = SourceOf(entry.SourceId, entry.IsDot);
            var row = totals.GetValueOrDefault(source);
            totals[source] = (
                row.ModelCount + 1,
                row.WorldCount,
                row.ModelPotency + entry.Potency,
                row.WorldPotency,
                row.ModelExpected + entry.Expected);
        }

        for (var index = 0; index < world.Count; index++)
        {
            var row = world[index];
            var source = SourceOf(row.SourceId, row.IsDot);
            var aggregate = totals.GetValueOrDefault(source);
            totals[source] = (
                aggregate.ModelCount,
                aggregate.WorldCount + 1,
                aggregate.ModelPotency,
                aggregate.WorldPotency + row.Potency,
                aggregate.ModelExpected);
        }

        var rows = new List<PriorityFidelityRow>(totals.Count);
        foreach (var pair in totals)
            rows.Add(new PriorityFidelityRow(pair.Key, pair.Value.ModelCount, pair.Value.WorldCount, pair.Value.ModelPotency, pair.Value.WorldPotency, pair.Value.ModelExpected));

        // 差得最大的先列：报告要让人第一眼看到是哪一项在拉偏差。
        rows.Sort(static (left, right) => right.ModelExpected.CompareTo(left.ModelExpected));
        // 判据逐位对加权威力：模型账的 Σ(Potency × Multiplier) 对世界的 TotalWeightedPotency。
        // 期望伤害（暴击/直击口径）只作逐来源诊断，不参与这条门。
        var relative = worldWeighted > 0 ? (model.WeightedPotency - worldWeighted) / worldWeighted : double.NaN;
        return new PriorityFidelityComparison(
            model.WeightedPotency,
            worldWeighted,
            relative,
            modelRows.Count,
            world.Count,
            paired,
            rows);
    }

    // 来源的名字：动作 key 优先，状态 id 走 `status:` 前缀（DoT 伤害的世界来源就是状态 id）。
    private static string SourceOf(uint sourceId, bool isDot)
    {
        if (!isDot && BardActionTable.TryGetBardActionKey(sourceId, out var key))
            return key;
        return string.Create(CultureInfo.InvariantCulture, $"status:{sourceId}");
    }
}
