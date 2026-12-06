using System.Globalization;

using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一次"同一份装配、两份轴"的配对读数：逐副本的 Δ威力与 ΔRatio，外加两侧决策哈希不同的副本数。
/// 判据落在我方威力上：pair 的两侧参考侧威力可以不同（队伍增伤窗挪了位置），所以不做"参考侧逐位相同"的守卫。
/// </summary>
/// <param name="PotencyDelta">逐副本 ΔPolicyPotency 的摘要（这是目标函数）。</param>
/// <param name="RatioDelta">逐副本 ΔRatio 的摘要（报告用，参考侧也变了）。</param>
internal sealed record AxisEval(
    string Set,
    int Copies,
    PairedDelta PotencyDelta,
    PairedDelta RatioDelta,
    int DecisionChanges);

/// <summary>
/// 轴对轴评估：同一批副本、同一份装配，分别在两份轴文件上跑一遍，逐副本相减。
///
/// 与 <see cref="PairedEvaluator"/> 的分工：那个换的是装配、世界不变；这个换的是世界（爆发窗落在哪）、装配不变。
/// 与它相同的守卫：每轮重新加载 parse、两侧共用一个装配对象、尺子走同一套解析。
/// 与它不同的两条：参考侧威力不要求相等，且两侧都用生产口径的装配（求应对轴时不改策略数据）。
/// </summary>
internal static class AxisEvaluator
{
    /// <summary>在两份轴上分别跑同一份装配，返回逐副本 Δ。</summary>
    /// <param name="dataRoot">参考序列数据根（绝对路径）。</param>
    /// <param name="set">集名。</param>
    /// <param name="copies">每集取前几个副本。</param>
    /// <param name="baselineAxis">基准轴文件路径。</param>
    /// <param name="candidateAxis">候选轴文件路径。</param>
    /// <param name="assembly">两侧共用的装配。</param>
    /// <param name="profile">约束档。</param>
    /// <param name="threads">并行度（副本之间）。</param>
    /// <param name="windowMs">窗口；null = 整场。</param>
    /// <param name="stepMs">步长；null = 生产口径。</param>
    /// <param name="candidateAssembly">
    /// 候选侧独有的装配；null = 与基准侧同一份。`solve response` 的最后一次复核要同时换轴与换装配。
    /// </param>
    /// <param name="partyFollowsAxis">两侧各自按自己那条轴铺队友支援窗；两侧口径必须对称。</param>
    /// <param name="offset">从第几个副本开始取（升序），给"同一份轴拆成 fit / select 两半"用。</param>
    public static AxisEval Evaluate(
        string dataRoot,
        string set,
        int copies,
        string baselineAxis,
        string candidateAxis,
        PolicyAssembly assembly,
        BardConstraintProfile profile,
        int threads,
        long? windowMs = null,
        int? stepMs = null,
        PolicyAssembly? candidateAssembly = null,
        bool partyFollowsAxis = false,
        int offset = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(set);
        ArgumentException.ThrowIfNullOrWhiteSpace(baselineAxis);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateAxis);
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        var parses = ScenarioEvalCommand.LoadParses(dataRoot, set);
        if (parses.Count == 0)
            throw new InvalidDataException($"no parses for set '{set}' under {RepositoryPath.Display(dataRoot)}.");

        var taken = parses.Skip(offset).Take(copies).ToList();
        if (taken.Count == 0)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"set '{set}' has {parses.Count} parses, so offset {offset} leaves nothing to replay."));
        }

        var baseline = LandscapeSource.FromFile(baselineAxis);
        var candidate = LandscapeSource.FromFile(candidateAxis);
        var baselineSchedule = baseline.Schedule
            ?? throw new ArgumentException($"axis '{baselineAxis}' declares no schedule body.");
        var candidateSchedule = candidate.Schedule
            ?? throw new ArgumentException($"axis '{candidateAxis}' declares no schedule body.");

        // `party-follow`：两侧各自按自己那条轴的爆发时段铺支援窗（队友跟着我们爆发）。
        // 只给候选侧换会让 Δ 里混进"队友相位变了"这一项。
        var baselineParty = partyFollowsAxis ? PartyOf(baselineSchedule.Timeline) : (SimulatedPartySpec?)null;
        var candidateParty = partyFollowsAxis ? PartyOf(candidateSchedule.Timeline) : (SimulatedPartySpec?)null;

        var rows = ReplicaReplay.Run(taken.Count, threads, index =>
        {
            var parse = taken[index];
            // 同一条 parse 只 Bind 一次日志事实；候选轴通过 WithSchedule 复用相位/多目标/回填投影。
            var baselineScale = ScenarioLandscape.Bind(
                parse, baseline.Name, baselineSchedule, baseline.AxisFile, baseline.Hash, baseline.ResponsePlan);
            var candidateScale = baselineScale.WithSchedule(
                candidate.Name, candidateSchedule, candidate.AxisFile, candidate.Hash, candidate.ResponsePlan);
            var left = PairedScenarioCommand.RunOne(
                parse, set, baselineScale,
                assembly, profile, windowMs, stepMs, baselineParty);
            var right = PairedScenarioCommand.RunOne(
                parse, set, candidateScale,
                candidateAssembly ?? assembly, profile, windowMs, stepMs, candidateParty);

            if (left.Reading.Error is not null || right.Reading.Error is not null)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: a side failed (baseline={left.Reading.Error ?? "ok"} candidate={right.Reading.Error ?? "ok"})."));
            }

            return new DeltaRow(
                right.Reading.PolicyPotency - left.Reading.PolicyPotency,
                right.Reading.Ratio - left.Reading.Ratio,
                string.Equals(
                    left.Reading.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                    right.Reading.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                    StringComparison.Ordinal));
        });

        return new AxisEval(
            set,
            rows.Length,
            PairedDelta.Of(rows.Select(row => row.DeltaPotency).ToList()),
            PairedDelta.Of(rows.Select(row => row.DeltaRatio).ToList()),
            rows.Count(row => !row.SameDecision));
    }

    /// <summary>一个副本的配对差；`SameDecision` 为真表示两侧决策哈希逐位相同。</summary>
    private readonly record struct DeltaRow(double DeltaPotency, double DeltaRatio, bool SameDecision);

    /// <summary>
    /// 按一条轴铺"队友跟着我们爆发"的支援窗：窗位取轴里的爆发时段，其余字段沿用出厂剖面。
    /// 轴里没有爆发时段时退回出厂剖面——空表会让支援窗永不成立，那是"没有队友"而不是"跟着爆发"。
    /// </summary>
    private static SimulatedPartySpec PartyOf(TimelineSchedule schedule)
    {
        var windows = schedule.BurstWindows;
        if (windows.Count == 0)
            return SimulatedPartySpec.Default;

        var table = new SimulatedSupportWindow[windows.Count];
        for (var index = 0; index < windows.Count; index++)
            table[index] = new SimulatedSupportWindow(windows[index].StartMs, windows[index].EndMs);

        return SimulatedPartySpec.Default with { SupportWindows = table };
    }
}
