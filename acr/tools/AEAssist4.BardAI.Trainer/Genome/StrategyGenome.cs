using System.Text;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 基因组：六项策略数据一维一条地摊平，分成「可搜索 / 未接线」两份清单。
///
/// <para>
/// <see cref="Default"/> 的每个可搜索维都从 <see cref="PolicyAssembly.Default"/> 里读回来
/// （<see cref="SearchPoint.TryRead"/>），所以「基因组的今天」不可能与生产装配对不上——生产值改了，
/// 这里跟着改，不需要第二份手抄常量。
/// </para>
/// <para>
/// 这是一张**训练器侧的数据面**：基因不参与生产决策，只用来描述「哪些排班项取值可以被搜、被搜的那一项
/// 到底写到哪里」。搜索器只认 <see cref="SearchableDimensions"/>；<see cref="PendingDimensions"/> 只进报告，
/// 理由写在各自的 <see cref="StrategyGeneDimension.Pending"/> 上。
/// </para>
/// </summary>
internal sealed class StrategyGenome
{
    private static readonly long[] CutLeadFirstValues = [1600, 1800, 2000, 2200, 2400];
    private static readonly long[] CutLeadThirdValues = [9000, 10000, 11000, 12000, 13000];
    private static readonly long[] WeaveLeadValues = [700, 800, 900, 1000];
    private static readonly long[] SkipGraceValues = [3000, 4000, 5000, 6000];
    private static readonly long[] ApexRemainingValues = [8000, 12000, 16000, 20000];
    // 织入格：一个 GCD 只有两格（BardResolver.MaxWeavesPerCycle = 2），所以只有 0/1 两个档。
    // 声明成**整数区间维**（与窗头偏移同形）：区间 [0,1] 让 CMA-ES 能采样它；
    // 离散穷举则靠 space 文件把它写成显式取值表（`acr/config/search-space-burst-head.json` 的 weave-slot-*）。
    private static readonly long[] ApexCooldownValues = [8000, 10000, 12000, 16000];

    private StrategyGenome(IReadOnlyList<StrategyGene> genes)
    {
        Genes = genes;
    }

    /// <summary>今天的基因组：六项基因、可搜索维取生产值、未接线维取生产行为。</summary>
    public static StrategyGenome Default { get; } = Build(PolicyAssembly.Default);

    /// <summary>六项基因，顺序同 <see cref="StrategyGeneKind"/>。</summary>
    public IReadOnlyList<StrategyGene> Genes { get; }

    /// <summary>全部维度（声明口径：31 维）。</summary>
    public IReadOnlyList<StrategyGeneDimension> Dimensions =>
        Genes.SelectMany(g => g.Dimensions).ToArray();

    /// <summary>今天有消费者、真能被搜的维度（15 维，与 <see cref="SearchKnobs.All"/> 一一对应）。</summary>
    public IReadOnlyList<StrategyGeneDimension> SearchableDimensions =>
        Genes.SelectMany(g => g.SearchableDimensions).ToArray();

    /// <summary>声明了但今天没有消费者的维度（16 维，只进报告）。</summary>
    public IReadOnlyList<StrategyGeneDimension> PendingDimensions =>
        Genes.SelectMany(g => g.PendingDimensions).ToArray();

    /// <summary>可搜索旋钮，按 <see cref="SearchKnobs.All"/> 的声明序（= 应用顺序）。</summary>
    public IReadOnlyList<SearchKnob> Knobs =>
        SearchKnobs.All.Where(k => SearchableDimensions.Any(d => d.Knob == k)).ToArray();

    /// <summary>
    /// 维度账目：声明 / 可搜 / 未接线 / 离散与整数区间各几维 / 离散组合总数 / 联合空间大小。
    ///
    /// <para>
    /// <c>discretePoints</c> 只乘有显式取值表的维；整数区间维（爆发窗头偏移，[0,3]）按每维 4 档再乘进
    /// <c>searchablePoints</c>。两个数都给出来，是为了没人把 32000 当成「搜索空间只有 3 万多点」。
    /// </para>
    /// </summary>
    public StrategyGenomeCounts Counts()
    {
        var searchable = SearchableDimensions;
        var discrete = searchable.Where(d => !d.Continuous).ToArray();
        var lattice = searchable.Where(d => d.Continuous).ToArray();
        var points = 1L;
        foreach (var dim in discrete)
        {
            points *= dim.Values!.Count;
        }

        var latticePoints = 1L;
        foreach (var dim in lattice)
        {
            var (min, max) = dim.Range;
            latticePoints *= Math.Max(1, max - min + 1);
        }

        return new StrategyGenomeCounts(
            Genes.Count,
            Dimensions.Count,
            searchable.Count,
            PendingDimensions.Count,
            discrete.Length,
            lattice.Length,
            lattice.Length,
            points,
            points * latticePoints,
            PendingDimensions.Select(d => d.Name).ToArray());
    }

    /// <summary>两列表：左列是基因名与维度名，右列是账目、今天取值、离散域/区间或 pending 理由。</summary>
    public string Describe()
    {
        var rows = new List<(string Label, string Value)>();
        foreach (var gene in Genes)
        {
            rows.Add((gene.Name, $"{gene.Summary()} | {gene.Declared}"));
            foreach (var dim in gene.Dimensions)
            {
                rows.Add(("  " + dim.Name, dim.Describe()));
            }
        }

        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Label.Length);
        var builder = new StringBuilder();
        builder.Append("label".PadRight(width)).Append(" | ").AppendLine("domain");
        builder.Append(new string('-', width)).Append(" | ").AppendLine(new string('-', 6));
        foreach (var (label, value) in rows)
        {
            builder.Append(label.PadRight(width)).Append(" | ").AppendLine(value);
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>按给定装配现造一份基因组：可搜索维的「今天值」从装配读，未接线维与装配无关。</summary>
    /// <param name="assembly">读值的策略装配（生产默认或回放出来的 champion）。</param>
    public static StrategyGenome Build(PolicyAssembly assembly)
    {
        var songAxis = new StrategyGene(
            StrategyGeneKind.SongAxis,
            "song-axis",
            "three cut points + weave tolerance searchable; permutation, weave slot and not-ready policy pending",
            [
                StrategyGeneDimension.ForKnob(SearchKnob.SongCutLeadFirst, Current(assembly, SearchKnob.SongCutLeadFirst), CutLeadFirstValues),
                StrategyGeneDimension.ForKnob(SearchKnob.SongCutLeadSecond, Current(assembly, SearchKnob.SongCutLeadSecond), CutLeadFirstValues),
                StrategyGeneDimension.ForKnob(SearchKnob.SongCutLeadThird, Current(assembly, SearchKnob.SongCutLeadThird), CutLeadThirdValues),
                StrategyGeneDimension.ForKnob(SearchKnob.SongCutWeaveLeadMs, Current(assembly, SearchKnob.SongCutWeaveLeadMs), WeaveLeadValues),
                StrategyGeneDimension.ForPending(
                    "song-axis.permutation",
                    "walking-minstrel,battle-voice,mages-ballad",
                    "no consumer: SchedulePlan carries no song permutation field; lands with M4 T4.1"),
                StrategyGeneDimension.ForPending(
                    "song-axis.weave-slot",
                    "first free slot",
                    "no consumer: the song cut has no weave slot field (burst-head weaves are BurstHeadStep.WeaveSlot); lands with M4 T4.3"),
                StrategyGeneDimension.ForPending(
                    "song-axis.not-ready",
                    "wait",
                    "no consumer: no recast-not-ready field; lands with M4 T4.1"),
            ]);

        var burstAxis = new StrategyGene(
            StrategyGeneKind.BurstAxis,
            "burst-axis",
            "four head offsets + four weave slots + two ApexHold thresholds + skip grace searchable; permutation and unweavable head offsets pending",
            [
                StrategyGeneDimension.ForKnob(SearchKnob.BurstHeadOffsetRaging, Current(assembly, SearchKnob.BurstHeadOffsetRaging), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.BurstHeadOffsetBattleVoice, Current(assembly, SearchKnob.BurstHeadOffsetBattleVoice), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.BurstHeadOffsetRadiantFinale, Current(assembly, SearchKnob.BurstHeadOffsetRadiantFinale), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.BurstHeadOffsetBarrage, Current(assembly, SearchKnob.BurstHeadOffsetBarrage), values: null),
                // 织入格：同一 GCD 里的第 0 / 第 1 格。默认全 0 = 今天的行为；用户先验「猛者放第二格」
                // 由搜索自己判，不写死在排班表里。声明成整数区间（与偏移同形）所以 CMA-ES 也能搜它。
                StrategyGeneDimension.ForKnob(SearchKnob.WeaveSlotRaging, Current(assembly, SearchKnob.WeaveSlotRaging), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.WeaveSlotBattleVoice, Current(assembly, SearchKnob.WeaveSlotBattleVoice), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.WeaveSlotRadiantFinale, Current(assembly, SearchKnob.WeaveSlotRadiantFinale), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.WeaveSlotBarrage, Current(assembly, SearchKnob.WeaveSlotBarrage), values: null),
                StrategyGeneDimension.ForKnob(SearchKnob.ApexRagingRemainingMs, Current(assembly, SearchKnob.ApexRagingRemainingMs), ApexRemainingValues),
                StrategyGeneDimension.ForKnob(SearchKnob.ApexRagingCooldownMs, Current(assembly, SearchKnob.ApexRagingCooldownMs), ApexCooldownValues),
                // 排班项搁置时长：爆发轴那条"这一件等不到窗口就搁置多久"的容差，跟本族一起走。
                StrategyGeneDimension.ForKnob(SearchKnob.BurstStepSkipGraceMs, Current(assembly, SearchKnob.BurstStepSkipGraceMs), SkipGraceValues),
                StrategyGeneDimension.ForPending(
                    "burst-axis.permutation",
                    "raging-strikes,battle-voice,radiant-finale,barrage",
                    "no consumer: burst order is the schedule item order, not a field; lands with M4 T4.3"),
                StrategyGeneDimension.ForPending(
                    "burst-axis.raging-unweavable-offset",
                    "0",
                    "no consumer: SearchKnob has no unweavable-offset knob; lands with M4 T4.3"),
                StrategyGeneDimension.ForPending(
                    "burst-axis.radiant-finale-unweavable-offset",
                    "0",
                    "no consumer: SearchKnob has no unweavable-offset knob; lands with M4 T4.3"),
            ]);

        var dotPolicy = new StrategyGene(
            StrategyGeneKind.DotPolicy,
            "dot-policy",
            "window anchor + lead time + min remaining",
            [
                StrategyGeneDimension.ForPending("dot-policy.anchor", "any gcd", "consumer landed in T4.4 (SchedulePlan.WindowTailDot anchors the tail refresh); default null = off, deliberately outside the search space, see negative-results.md"),
                StrategyGeneDimension.ForPending("dot-policy.lead-ms", "0", "consumer landed in T4.4 (WindowTailDot.TailLeadMs); default off, deliberately outside the search space, see negative-results.md"),
                StrategyGeneDimension.ForPending("dot-policy.min-remaining-ms", "0", "consumer landed in T4.4 (WindowTailDot.RefreshWithinMs); default off, deliberately outside the search space, see negative-results.md"),
            ]);

        var ppPolicy = new StrategyGene(
            StrategyGeneKind.PpPolicy,
            "pp-policy",
            "default-on hold-below-cap mechanism + heart source + overflow margin",
            [
                StrategyGeneDimension.ForPending("pp-policy.hold-stacks", "hold below cap (default-on)", "no writable knob and none wanted: PP hold is a default-on mechanism in Decision/PitchPerfectHoldRule, not tunable strategy data; BardPolicyParameters.PpMinStacksToHold / PpProcGuardMs were deleted after T4.4 + S4, deliberately outside the search space, see negative-results.md"),
                StrategyGeneDimension.ForPending("pp-policy.heart-source", "natural", "no consumer: no heart-source selection field; lands with M4 T4.3"),
                StrategyGeneDimension.ForPending("pp-policy.overflow-margin", "0", "no consumer: no overflow margin field; lands with M4 T4.3"),
            ]);

        var weavePolicy = new StrategyGene(
            StrategyGeneKind.WeavePolicy,
            "weave-policy",
            "per-gcd cap + slot preference + song-cut yield",
            [
                StrategyGeneDimension.ForPending("weave-policy.per-gcd-cap", "2", "no consumer: cap is a runtime fact, no writable field; lands with M4 T4.3"),
                StrategyGeneDimension.ForPending("weave-policy.slot-preference", "first free", "no consumer: no slot preference field; lands with M4 T4.3"),
                StrategyGeneDimension.ForPending("weave-policy.song-cut-yield", "yield", "no consumer: no song-cut yield field; lands with M4 T4.3"),
            ]);

        var openerPolicy = new StrategyGene(
            StrategyGeneKind.OpenerPolicy,
            "opener-policy",
            "first 8-10 gcd sequence",
            [
                StrategyGeneDimension.ForPending(
                    "opener-policy.sequence",
                    "plan key",
                    "no consumer: opener is a plan key (BardOpenerExpectation), not a schedule item; lands with M4 T4.4"),
            ]);

        return new StrategyGenome([songAxis, burstAxis, dotPolicy, ppPolicy, weavePolicy, openerPolicy]);
    }

    private static long Current(PolicyAssembly assembly, SearchKnob knob) =>
        SearchPoint.TryRead(assembly, knob, out var value)
            ? value
            : throw new InvalidOperationException(
                $"knob '{SearchKnobs.Name(knob)}' is not readable from assembly '{assembly.Label}'");
}
