using System.Globalization;

using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// T10 的**兜底损失归因**（不是 regret）：在 T9 的死亡网格上逐格跑一遍带恢复门的 `BardPolicy`
/// 与同轴无死亡孪生，按 `(决策类别 × 相位桶 × 分支)` 汇总 `lossVsTwin`，给出 top 条目的改判清单。
///
/// <para>
/// 为什么不是真 rollout：`PriorityRolloutPolicy` 只接在 `ScenarioRunner` 的 FFLogs 参考集重放上，
/// 它的候选面是"GCD / oGCD 收益排序"，而恢复期的三个判定（爆发开关补交/留、第一首唱哪首、
/// DoT 补/不补）全部发生在 `BardRecoveryController` / `BardRecoveryBurstHold` /
/// `BardRecoverySongGrid` 的**门**上，候选域里根本没有这两个动作可选；episode 链的
/// `IPolicyProvider` 宿主（`Scenario/RoutineHost`）的约束源也明写"场景不模拟死亡"。
/// 于是同一条判据只能用"同一相位下两个分支的组均值损失"近似，命令行与报告首段都写明这一点。
/// </para>
/// <para>
/// 三类分支各自独立：一条格子在三个类别里各贡献一行，互不混算。组均值只用于**比较**两个分支，
/// 不当作某一格的期望值——同一组里各格的死亡时刻、死亡时长与轴长都不同。
/// </para>
/// </summary>
internal sealed class DeathLossExperiment
{
    /// <summary>爆发开关补交/留。</summary>
    internal const string BurstCategory = "burst-switch";

    /// <summary>第一首唱哪首。</summary>
    internal const string SongCategory = "first-song";

    /// <summary>DoT 补/不补。</summary>
    internal const string DotCategory = "dot-refresh";

    /// <summary>补交分支（复活后 10 秒内重开了爆发开关）。</summary>
    internal const string CommitBranch = "commit";

    /// <summary>留分支（10 秒内没有重开）。</summary>
    internal const string HoldBranch = "hold";

    /// <summary>补 DoT 分支。</summary>
    internal const string RefreshBranch = "refresh";

    /// <summary>不补 DoT 分支。</summary>
    internal const string SkipBranch = "skip";

    /// <summary>判定窗口：复活边起 10 秒（与 `death-recovery` 的重开窗同口径）。</summary>
    private const long DecisionWindowMs = 10_000;

    private static readonly string[] Categories = [BurstCategory, SongCategory, DotCategory];

    private readonly DeathLossOptions _options;
    private readonly Action<string> _write;
    // 起手与 `eval --suite=death` 同一口径（默认 none = 起手交给策略）：两边孪生读数才对得上。
    private readonly string? _opener;

    /// <summary>构造一次归因运行；`write` 是进度输出口（命令侧传 `Console.WriteLine`）。</summary>
    /// <param name="options">参数面。</param>
    /// <param name="write">进度输出。</param>
    internal DeathLossExperiment(DeathLossOptions options, Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(write);
        _options = options;
        _write = write;
        _opener = CliOptionParsing.ResolveOpener(options.OpenerName);
    }

    /// <summary>跑完整份归因。</summary>
    internal DeathLossResult Run()
    {
        var cells = new List<DeathLossCell>(DeathScenarioGrid.Cells.Count);
        var index = 0;
        foreach (var gridCell in DeathScenarioGrid.Cells)
        {
            index++;
            var cell = Measure(gridCell);
            _write(
                $"[{index}/{DeathScenarioGrid.Cells.Count}] {cell.Name} phase={cell.Phase} "
                + $"first={cell.FirstSong} kept={cell.KeptSong} burst={(cell.ReopenedBurst > 0 ? CommitBranch : HoldBranch)} "
                + $"dot={(cell.DotRefreshes > 0 ? RefreshBranch : SkipBranch)} "
                + $"loss={cell.Loss.ToString("0.##", CultureInfo.InvariantCulture)}");
            cells.Add(cell);
        }

        var groups = BuildGroups(cells);
        var entries = BuildEntries(cells, groups);
        return new DeathLossResult(
            _options.CommandLine,
            _options.OpenerName,
            cells,
            groups,
            entries,
            Top(entries, _options.Top));
    }

    // 一格：死亡场 + 孪生。两场都用同一个 opener、同一个长度、同一个运气脚本；孪生只去掉死亡段。
    private DeathLossCell Measure(DeathScenarioCell gridCell)
    {
        var scenario = gridCell.Scenario;
        var durationMs = scenario.DurationMs ?? gridCell.LengthMs;
        var resurrectedAtMs = gridCell.ResurrectedAtMs;
        IReadOnlyList<(long StartMs, long EndMs)> watchWindows =
            [(resurrectedAtMs, resurrectedAtMs + DeathScheduleFactory.RecoveryWindowMs)];

        var policy = BardPolicy.Create();
        var result = new BardEpisodeRunner(policy, _opener).Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: scenario.Schedule, WatchWindows: watchWindows),
            scenario);

        var twin = new BardEpisodeRunner(BardPolicy.Create(), _opener).Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: gridCell.Twin),
            scenario with { Name = scenario.Name + "-twin", Schedule = gridCell.Twin });

        var plan = policy.RecoverySongPlan;
        return new DeathLossCell(
            gridCell.Name,
            gridCell.KeyPoint,
            resurrectedAtMs,
            policy.BurstPhaseAtDeath.ToString(),
            SongLabel(plan.FirstSong),
            plan.KeptSong,
            plan.StartDelayMs,
            plan.SongHoleMs,
            plan.WmAlignErrMs,
            policy.BurstSwitchesHeld,
            CountActions(result.Trace, resurrectedAtMs, DecisionWindowMs, IsBurstSwitch),
            CountActions(result.Trace, resurrectedAtMs, DecisionWindowMs, IsDot),
            result.DotUptime,
            policy.RecoveryCompletedAtMs == long.MinValue ? -1 : policy.RecoveryCompletedAtMs - resurrectedAtMs,
            result.ObjectiveValue,
            twin.ObjectiveValue,
            twin.ObjectiveValue - result.ObjectiveValue);
    }

    // 分组：三类 × 相位 × 分支。键排序固定，重复运行逐位相同。
    private static IReadOnlyList<DeathLossGroup> BuildGroups(IReadOnlyList<DeathLossCell> cells)
    {
        var buckets = new Dictionary<(string Category, string Phase, string Branch), List<double>>();
        foreach (var category in Categories)
        {
            foreach (var cell in cells)
            {
                var key = (category, cell.Phase, BranchOf(category, cell));
                if (!buckets.TryGetValue(key, out var losses))
                {
                    losses = [];
                    buckets[key] = losses;
                }

                losses.Add(cell.Loss);
            }
        }

        return
        [
            .. buckets
                .OrderBy(pair => CategoryOrder(pair.Key.Category))
                .ThenBy(pair => pair.Key.Phase, StringComparer.Ordinal)
                .ThenBy(pair => pair.Key.Branch, StringComparer.Ordinal)
                .Select(pair => new DeathLossGroup(
                    pair.Key.Category,
                    pair.Key.Phase,
                    pair.Key.Branch,
                    pair.Value.Count,
                    pair.Value.Average(),
                    pair.Value.Max()))
        ];
    }

    // 条目：每格 × 每类一行，跟"同相位里损失最低的另一分支"比。没有对照分支就不给条目。
    private IReadOnlyList<DeathLossEntry> BuildEntries(
        IReadOnlyList<DeathLossCell> cells,
        IReadOnlyList<DeathLossGroup> groups)
    {
        var entries = new List<DeathLossEntry>(cells.Count * Categories.Length);
        foreach (var cell in cells)
        {
            foreach (var category in Categories)
            {
                var chosen = BranchOf(category, cell);
                var chosenGroup = groups.FirstOrDefault(group =>
                    group.Category == category && group.Phase == cell.Phase && group.Branch == chosen);
                if (chosenGroup is null)
                    continue;

                var alternative = groups
                    .Where(group => group.Category == category
                                    && group.Phase == cell.Phase
                                    && !string.Equals(group.Branch, chosen, StringComparison.Ordinal))
                    .OrderBy(group => group.MeanLoss)
                    .ThenBy(group => group.Branch, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (alternative is null)
                    continue;

                var delta = chosenGroup.MeanLoss - alternative.MeanLoss;
                entries.Add(new DeathLossEntry(
                    category,
                    cell.Name,
                    cell.KeyPoint,
                    cell.ResurrectedAtMs,
                    chosen,
                    alternative.Branch,
                    chosenGroup.MeanLoss,
                    alternative.MeanLoss,
                    cell.Loss,
                    delta,
                    Verdict(chosen, alternative.Branch, delta),
                    GateTarget(category)));
            }
        }

        return
        [
            .. entries
                .OrderByDescending(entry => Math.Abs(entry.Delta))
                .ThenBy(entry => CategoryOrder(entry.Category))
                .ThenBy(entry => entry.CellName, StringComparer.Ordinal)
        ];
    }

    // top：按 |delta| 取前 N，再保证 `burst-switch` 与 `first-song` 各有一条（样本里有就一定有）。
    private static IReadOnlyList<DeathLossEntry> Top(IReadOnlyList<DeathLossEntry> entries, int count)
    {
        var top = entries.Take(count).ToList();
        foreach (var required in new[] { BurstCategory, SongCategory })
        {
            if (top.Any(entry => entry.Category == required))
                continue;

            var candidate = entries.FirstOrDefault(entry => entry.Category == required);
            if (candidate is null)
                continue;

            if (top.Count >= count)
                top[^1] = candidate;
            else
                top.Add(candidate);
        }

        return top;
    }

    private string Verdict(string chosen, string alternative, double delta)
    {
        if (Math.Abs(delta) <= _options.VerdictMargin)
            return "within-noise";
        return delta > 0d ? $"switch-to-{alternative}" : $"keep-{chosen}";
    }

    // 建议只映射到既有 gate 的位置，不写任何参数值：本阶段不改默认值。
    private static string GateTarget(string category) => category switch
    {
        BurstCategory => "BardRecoveryController.CollectHeldBurstSwitches / BardRecoveryBurstHold "
                         + "(BardConstraintTag.RecoveryBurstHold)",
        SongCategory => "BardRecoverySongGrid.Solve (FirstSong / StartDelayMs) / "
                        + "BardRecoveryController.CollectRecoverySongSwitches",
        _ => "BardRecoveryController.DotGuardUntilMs + BardResolver DoT guard",
    };

    private static string BranchOf(string category, DeathLossCell cell) => category switch
    {
        BurstCategory => cell.ReopenedBurst > 0 ? CommitBranch : HoldBranch,
        SongCategory => cell.FirstSong,
        _ => cell.DotRefreshes > 0 ? RefreshBranch : SkipBranch,
    };

    private static int CategoryOrder(string category) => category switch
    {
        BurstCategory => 0,
        SongCategory => 1,
        _ => 2,
    };

    private static string SongLabel(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => "WM",
        BardSong.MagesBallad => "MB",
        BardSong.ArmysPaeon => "AP",
        _ => "none",
    };

    private static bool IsBurstSwitch(BardAction action) =>
        action is BardAction.RagingStrikes or BardAction.BattleVoice or BardAction.RadiantFinale;

    private static bool IsDot(BardAction action) =>
        action is BardAction.Stormbite or BardAction.CausticBite;

    private static int CountActions(
        IReadOnlyList<EpisodeTrace> trace,
        long fromMs,
        long durationMs,
        Func<BardAction, bool> match)
    {
        var endMs = fromMs + durationMs;
        var count = 0;
        foreach (var entry in trace)
        {
            if (entry.AtMs < fromMs || entry.AtMs >= endMs)
                continue;
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            if (match(action))
                count++;
        }

        return count;
    }
}
