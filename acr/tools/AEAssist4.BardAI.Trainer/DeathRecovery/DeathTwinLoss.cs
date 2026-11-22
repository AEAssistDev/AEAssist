using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡族的**孪生损失口径**（T9）：死亡场不能用绝对威力比（不同轴长度不可比、死亡掉的秒数也不是
/// 策略能选的东西），所以每格同时跑一遍同轴无死亡孪生，报 `twin.objective − cell.objective`。
///
/// <para>
/// 这一块只<b>追加</b>读数：`aggregate objective=` 那行、`tail score=` 那行、逐场行与硬下限门一个字
/// 都不改。损失口径按同一套尾部公式（加权均值 + worst + 方差惩罚）另起一行，并明写
/// "loss scale"——它不是第二个 objective，也不参与 `--fail-below` / `--fail-on-floors` 的退出码。
/// </para>
/// <para>
/// 只覆盖 <see cref="DeathScenarioGrid"/> 的格：三条既有死亡轴没有同轴孪生（它们的时间轴本身就是
/// 死亡轴），所以不计入 loss mean/worst；报告里把覆盖数写成 `cells=n`，不冒充全场覆盖。
/// </para>
/// </summary>
internal sealed class DeathTwinLoss
{
    private readonly IReadOnlyList<Row> _rows;
    private readonly SuiteTailScore _tail;

    private DeathTwinLoss(IReadOnlyList<Row> rows, SuiteTailScore tail)
    {
        _rows = rows;
        _tail = tail;
    }

    /// <summary>覆盖的格（有孪生的那些）；0 = 这一族里没有网格格。</summary>
    internal int Count => _rows.Count;

    /// <summary>
    /// 给死亡族测孪生损失；没有可测的格（或没有读数）返回 null，调用方就不打印这一块。
    /// </summary>
    /// <param name="episode">这一族的推演参数（与主读数同一份）。</param>
    /// <param name="scenarios">这一族的场景（顺序 = 主读数顺序）。</param>
    /// <param name="results">与场景一一对应的主读数。</param>
    /// <param name="workers">并行度数（与主读数同一条 `--threads` 口径）。</param>
    /// <param name="worstWeight">尾部公式的 worst 权重。</param>
    /// <param name="stdevWeight">尾部公式的方差权重。</param>
    internal static DeathTwinLoss? Measure(
        EpisodeOptions episode,
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<EpisodeResult> results,
        int workers,
        double worstWeight,
        double stdevWeight)
    {
        var cells = new List<DeathScenarioCell>(scenarios.Count);
        var twins = new List<EpisodeScenario>(scenarios.Count);
        var cellsScenarios = new List<EpisodeScenario>(scenarios.Count);
        for (var index = 0; index < scenarios.Count; index++)
        {
            if (DeathScenarioGrid.TwinOf(scenarios[index]) is not { } twin)
                continue;
            var cell = FindCell(scenarios[index].Name);
            if (cell is null)
                continue;
            cells.Add(cell);
            cellsScenarios.Add(scenarios[index]);
            twins.Add(twin);
        }

        if (cells.Count == 0)
            return null;

        var twinResults = EpisodeEvaluation.EvaluateIndependent(episode, twins, workers);
        var rows = new Row[cells.Count];
        var losses = new double[cells.Count];
        for (var index = 0; index < cells.Count; index++)
        {
            var loss = twinResults[index].ObjectiveValue - results[ScenarioIndex(scenarios, cells[index].Name)].ObjectiveValue;
            losses[index] = loss;
            rows[index] = new Row(cells[index].Name, results[ScenarioIndex(scenarios, cells[index].Name)].ObjectiveValue,
                twinResults[index].ObjectiveValue, loss);
        }

        var tail = SuiteTailScore.FromScores(cellsScenarios, losses, worstWeight, stdevWeight);
        return new DeathTwinLoss(rows, tail);
    }

    /// <summary>打印每格损失与损失口径的尾部读数（不改任何既有行）。</summary>
    internal void Print()
    {
        foreach (var row in _rows)
        {
            Console.WriteLine(
                "  lossVsTwin " + row.Name
                + " cell=" + row.CellObjective.ToString("0.##", CultureInfo.InvariantCulture)
                + " twin=" + row.TwinObjective.ToString("0.##", CultureInfo.InvariantCulture)
                + " loss=" + row.Loss.ToString("0.##", CultureInfo.InvariantCulture));
        }

        var mean = _tail.WeightedMean.ToString("0.00", CultureInfo.InvariantCulture);
        var worst = _tail.WorstObjective.ToString("0.00", CultureInfo.InvariantCulture);
        Console.WriteLine(
            "lossVsTwin cells=" + _rows.Count.ToString(CultureInfo.InvariantCulture)
            + " mean=" + mean
            + " worst=" + _tail.WorstScene + ":" + worst
            + " (loss scale = twin objective - death objective; not the objective scale)");
        Console.WriteLine("loss " + _tail.DescribeScoreLine());
    }

    private static DeathScenarioCell? FindCell(string name)
    {
        foreach (var cell in DeathScenarioGrid.Cells)
        {
            if (string.Equals(cell.Name, name, StringComparison.Ordinal))
                return cell;
        }

        return null;
    }

    private static int ScenarioIndex(IReadOnlyList<EpisodeScenario> scenarios, string name)
    {
        for (var index = 0; index < scenarios.Count; index++)
        {
            if (string.Equals(scenarios[index].Name, name, StringComparison.Ordinal))
                return index;
        }

        throw new InvalidOperationException("scenario '" + name + "' is not in the suite.");
    }

    private readonly record struct Row(string Name, double CellObjective, double TwinObjective, double Loss);
}
