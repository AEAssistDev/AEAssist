using System.Globalization;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;

// JobPack 与 ACR 两侧各有一张同名的 BardActionTable；这里要的是内核侧那张（带 RecastGroup 的事实形状）。
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze opportunity` 的数据装配：动作表来自 <see cref="BardActions.Defs"/> 的 <c>Ogcd(...)</c> 调用，
/// 周期常量来自 <see cref="BardObservation"/>，默认分母来自 selection 场景的实测周期威力。
/// 本类型不做算术（算术在 <see cref="OpportunityMath"/>），只负责取数、按充能池聚合、排序与对账。
/// </summary>
internal static class OpportunityAnalyzer
{
    /// <summary>报告里的 <c>generatedBy</c>：固定字符串，保证产物可复现。</summary>
    public const string GeneratedBy = "analyze opportunity";

    /// <summary>池来自事实表声明的复唱组（<c>BardActionTable</c> 的 <c>RecastGroup</c>）。</summary>
    public const string PoolBasisDeclared = "declared-recast-group";

    /// <summary>池是按 <c>(recastMs, charges)</c> 相同 + 恰好一个 <c>Aoe</c> 推断的，不是声明的。</summary>
    public const string PoolBasisInferred = "inferred-recast-charges-aoe-pair";

    /// <summary>
    /// 实测标定集：`eval scenario --suite=selection` 三场的 <c>policyPer120s</c>（120 秒口径的总威力）。
    /// 默认分母取其中位数——见 <see cref="DefaultCycleEstimate"/> 里对纯表推导的否证。
    /// </summary>
    public static readonly IReadOnlyList<decimal> MeasuredPolicyPer120s = [25_735.82m, 26_903.34m, 25_560.91m];

    /// <summary>
    /// 构造报告。行集合 = 按充能池聚合后的 oGCD 行（本表 17 条 oGCD → 16 个池，碎心箭与死亡箭雨并成一行），
    /// 每行都留着，包括 Δ=0 的——读者需要看到「这些是零」。
    /// </summary>
    public static OpportunityReport Build(decimal? cyclePotencyOverride)
    {
        var cycleMs = BardObservation.PartyBuffCycleMs;
        var windowMs = BardObservation.PartyBuffDurationMs;
        var pools = BuildPools(out var poolBasis);
        var cyclePotency = cyclePotencyOverride ?? DefaultCycleEstimate(cycleMs).Potency;

        List<OpportunityRow> rows = new(pools.Count);
        foreach (var pool in pools)
        {
            rows.Add(OpportunityMath.Evaluate(new OpportunityInput(
                pool.Resource,
                ActionKind.Ogcd.ToString(),
                pool.RecastMs,
                pool.Charges,
                pool.Potency,
                cycleMs,
                windowMs,
                cyclePotency,
                pool.ProcGated,
                pool.Members)));
        }

        // 主序按结构上界降序；同值按 Δ 降序、再按资源名序数排序——输出必须与输入顺序无关。
        rows.Sort(static (left, right) =>
        {
            var byGross = right.GrossPotencyPerCycle.CompareTo(left.GrossPotencyPerCycle);
            if (byGross != 0)
                return byGross;

            var byDelta = right.DeltaPerCycle.CompareTo(left.DeltaPerCycle);
            return byDelta != 0 ? byDelta : string.CompareOrdinal(left.Resource, right.Resource);
        });

        return new OpportunityReport(
            GeneratedBy,
            cycleMs,
            windowMs,
            cyclePotency,
            OpportunityMath.MeasurementFloorPermille,
            poolBasis,
            rows);
    }

    /// <summary>被报告的 oGCD 决策条数（对账的分母：17 条压成 16 个池）。</summary>
    public static int OgcdActionCount
    {
        get
        {
            var count = 0;
            foreach (var def in BardActions.Defs)
            {
                if (def.Kind == ActionKind.Ogcd)
                    count++;
            }

            return count;
        }
    }

    /// <summary>
    /// 把 oGCD 动作按充能池聚合。池的第一判据是事实表声明的复唱组（<c>RecastGroup &gt;= 0</c>，
    /// 例如 9 = 失血箭族：失血箭 / 死亡箭雨 / 碎心箭共享三层充能）；事实表没声明组的动作退回
    /// <c>(recastMs, charges)</c> 桶。桶内只有同时满足「<c>(recastMs, charges)</c> 全同」且
    /// 「恰好一个成员带 <see cref="BardActionTag.Aoe"/>」时才合成一行——这条硬判据保证 9 条
    /// <c>120000 / 1</c> 的 buff 各自成行，不会因为复唱相同被压成一条。
    /// </summary>
    public static IReadOnlyList<OpportunityPool> BuildPools() => BuildPools(out _);

    private static IReadOnlyList<OpportunityPool> BuildPools(out string basis)
    {
        List<PoolEntry> entries = [];
        foreach (var def in BardActions.Defs)
        {
            if (def.Kind != ActionKind.Ogcd)
                continue;

            var fact = BardActionTable.Find((int)def.CanonicalId);
            entries.Add(new PoolEntry(
                def,
                fact is { Preconditions.Length: > 0 },
                fact?.RecastGroup ?? -1));
        }

        // 归桶：声明的复唱组优先；独占动作按 (recast, charges) 归桶，推断规则因此仍然可用。
        List<PoolBucket> buckets = [];
        Dictionary<string, PoolBucket> index = new(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var declared = entry.RecastGroup >= 0;
            var key = declared
                ? "group:" + entry.RecastGroup.ToString(CultureInfo.InvariantCulture)
                : "pair:" + ((long)entry.Def.RecastMs).ToString(CultureInfo.InvariantCulture)
                    + ":" + entry.Def.MaxCharges.ToString(CultureInfo.InvariantCulture);
            if (!index.TryGetValue(key, out var bucket))
            {
                bucket = new PoolBucket(declared);
                index.Add(key, bucket);
                buckets.Add(bucket);
            }

            bucket.Entries.Add(entry);
        }

        List<OpportunityPool> pools = [];
        var mergedInferred = false;
        foreach (var bucket in buckets)
        {
            if (!CanMerge(bucket.Entries))
            {
                foreach (var entry in bucket.Entries)
                {
                    pools.Add(new OpportunityPool(
                        entry.Def.Key.Value,
                        [entry.Def.Key.Value],
                        (long)entry.Def.RecastMs,
                        entry.Def.MaxCharges,
                        (decimal)entry.Def.BasePotency,
                        bucket.Declared,
                        entry.ProcGated));
                }

                continue;
            }

            var members = bucket.Entries
                .Select(static entry => entry.Def.Key.Value)
                .OrderBy(static key => key, StringComparer.Ordinal)
                .ToArray();
            pools.Add(new OpportunityPool(
                string.Join('|', members),
                members,
                (long)bucket.Entries[0].Def.RecastMs,
                bucket.Entries[0].Def.MaxCharges,
                bucket.Entries.Max(static entry => (decimal)entry.Def.BasePotency),
                bucket.Declared,
                bucket.Entries.Any(static entry => entry.ProcGated)));
            if (!bucket.Declared)
                mergedInferred = true;
        }

        basis = mergedInferred ? PoolBasisInferred : PoolBasisDeclared;
        return pools;
    }

    /// <summary>
    /// 合并判据（写死）：至少两个成员、<c>(recastMs, charges)</c> 全同、且恰好一个成员带
    /// <see cref="BardActionTag.Aoe"/>。少了最后一条，9 条同复唱的 buff 会被并成一行。
    /// </summary>
    private static bool CanMerge(IReadOnlyList<PoolEntry> entries)
    {
        if (entries.Count < 2)
            return false;

        var recastMs = (long)entries[0].Def.RecastMs;
        var charges = entries[0].Def.MaxCharges;
        var aoe = 0;
        foreach (var entry in entries)
        {
            if ((long)entry.Def.RecastMs != recastMs || entry.Def.MaxCharges != charges)
                return false;
            if ((entry.Def.Tags & BardActionTag.Aoe) != 0)
                aoe++;
        }

        return aoe == 1;
    }

    /// <summary>
    /// 默认分母。纯表推导在这里是错的：把满级 GCD 形态的威力**求和**再乘 GCD 槽数（3370 × 48 = 161760）
    /// 高估 6.3 倍，因为它假设每个 GCD 槽都打出全部形态威力之和；只取平均（306 × 48 = 14705）又低 1.75 倍。
    /// 表里没有轮转配比，任何一条都落不进实测的 24000–27000。
    /// <para>
    /// 所以默认取三场 selection 实测 <c>policyPer120s</c> 的中位数（25735.82），与
    /// <see cref="OpportunityMath.MeasurementFloorPermille"/> 的同一份聚合读数同源。纯表推导的上界
    /// 仍然一并返回并打印，读者能看见它为什么被否掉。
    /// </para>
    /// </summary>
    public static OpportunityCycleEstimate DefaultCycleEstimate(long cycleMs)
    {
        if (cycleMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleMs), "CycleMs must be positive.");

        var gcdSlotMs = BardJobFacts.GcdSlotMs;
        var slots = cycleMs / gcdSlotMs;

        // 只数满级形态：事实表同时记着低级形态与升级形态，被取代的那些不算（否则 17 条会全加起来）。
        var forms = 0;
        var potencySum = 0m;
        foreach (var spec in BardActionTable.Actions)
        {
            if (spec.Kind != PlanActionKind.Gcd || spec.Level > 100 || BardActionTable.IsSuperseded(spec.ActionId))
                continue;

            forms++;
            potencySum += (decimal)spec.Potency;
        }

        var samples = MeasuredPolicyPer120s;
        var sorted = samples.OrderBy(static value => value).ToArray();
        var measured = sorted[sorted.Length / 2];

        return new OpportunityCycleEstimate(
            Potency: measured,
            Basis: "measured-median",
            Samples: samples,
            GcdForms: forms,
            GcdPotencySum: potencySum,
            GcdPotencyAverage: forms == 0 ? 0m : decimal.Round(potencySum / forms, 4),
            GcdSlots: slots,
            GcdSlotMs: gcdSlotMs,
            TableUpperPotency: potencySum * slots);
    }

    /// <summary>
    /// 把决策表的 17 条 oGCD 与事实表逐条对账（复唱/充能/威力）。返回空列表表示全部一致；
    /// 有差异时返回可直接打印的英文句子，而不是静默采用其中一边。
    /// </summary>
    public static IReadOnlyList<string> CrossCheckFacts()
    {
        List<string> notes = [];
        foreach (var def in BardActions.Defs)
        {
            if (def.Kind != ActionKind.Ogcd)
                continue;

            var fact = BardActionTable.Find((int)def.CanonicalId);
            if (fact is null)
            {
                notes.Add($"{def.Key.Value}: no fact row with action id {def.CanonicalId}.");
                continue;
            }

            if (fact.RecastMs != (long)def.RecastMs)
                notes.Add($"{def.Key.Value}: recast {def.RecastMs} in BardActions vs {fact.RecastMs} in facts.");
            if (fact.Charges != def.MaxCharges)
                notes.Add($"{def.Key.Value}: charges {def.MaxCharges} in BardActions vs {fact.Charges} in facts.");
            if ((decimal)fact.Potency != (decimal)def.BasePotency)
                notes.Add($"{def.Key.Value}: potency {def.BasePotency} in BardActions vs {fact.Potency} in facts.");
        }

        return notes;
    }

    /// <summary>
    /// 事实表里有、但不在决策表 <see cref="BardActions.Defs"/> 里的 oGCD 键（被排除的保命/位移技，
    /// 以及被新形态取代的旧 id）。它们不参与本报告的行集，列出来是为了让读者知道边界在哪。
    /// </summary>
    public static IReadOnlyList<string> FactTableOnlyOgcdKeys()
    {
        HashSet<int> declared = [];
        foreach (var def in BardActions.Defs)
        {
            if (def.Kind == ActionKind.Ogcd)
                declared.Add((int)def.CanonicalId);
        }

        List<string> keys = [];
        foreach (var spec in BardActionTable.Actions)
        {
            if (spec.Kind == PlanActionKind.Ogcd && !declared.Contains(spec.ActionId))
                keys.Add(spec.Key);
        }

        keys.Sort(StringComparer.Ordinal);
        return keys;
    }

    /// <summary>池归桶的中间态：桶是否来自声明的复唱组，以及桶内成员（含 proc 门控事实）。</summary>
    private sealed class PoolBucket(bool declared)
    {
        public bool Declared { get; } = declared;

        public List<PoolEntry> Entries { get; } = [];
    }

    /// <summary>
    /// 一个 oGCD 决策条目与它的事实：<paramref name="RecastGroup"/> 来自事实表（负数 = 独占），
    /// <paramref name="ProcGated"/> 来自可用性前提。
    /// </summary>
    private readonly record struct PoolEntry(BardActionDef Def, bool ProcGated, int RecastGroup);
}
