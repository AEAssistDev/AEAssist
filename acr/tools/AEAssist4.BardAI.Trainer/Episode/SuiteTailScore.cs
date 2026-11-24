using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 场次族的尾部读数：加权均值、worst-case、加权方差惩罚，外加四条硬下限门（只判 PASS/FAIL，不进 <see cref="Score"/>）。
/// 门折进分数会让"刚好压线"和"远高于线"看起来一样，并把搜索推向换更多门裕量而不是换更多威力，所以门就是门。
/// 本类型只读数：不改 `objective`、不改 `--fail-below`；目标函数唯一实现仍是 <see cref="EpisodeResult.ObjectiveValue"/>。
/// </summary>
public sealed class SuiteTailScore
{
    /// <summary>`--worst-weight` 的默认值：worst-case 的权重（只影响这一行的打印，不影响判优）。</summary>
    public const double DefaultWorstWeight = 0.5;

    /// <summary>`--stdev-weight` 的默认值：方差惩罚（对加权总体标准差）的权重。</summary>
    public const double DefaultStdevWeight = 0.5;

    // 四条门都取最差一场、每场都要过才算 PASS：dotUptime ≥ 99.0 %（一次 45 秒 DoT 的最后 0.4 秒
    // 刷新会合法掉出窗口，所以不是 100 %）、songLapse == 0、weaveDenied == 0、noteSkipped.song ≤ 2。

    /// <summary>DoT 覆盖率下限（0..1 比例，= 99.0 %）。</summary>
    public const double DotUptimeFloor = 0.99;

    /// <summary>歌断档上限（毫秒）：必须恰好 0。</summary>
    public const long SongLapseFloorMs = 0;

    /// <summary>weave 预算拒绝上限（次数）：必须恰好 0。</summary>
    public const int WeaveDeniedFloor = 0;

    /// <summary>5 秒搁置的 `noteSkipped.song` 上限（每场次数）。</summary>
    public const int NoteSkippedSongFloor = 2;

    private readonly FloorReading[] _floors;

    private SuiteTailScore(
        double weightedMean,
        string worstScene,
        double worstObjective,
        double stdev,
        double worstWeight,
        double stdevWeight,
        FloorReading[] floors)
    {
        WeightedMean = weightedMean;
        WorstScene = worstScene;
        WorstObjective = worstObjective;
        Stdev = stdev;
        WorstWeight = worstWeight;
        StdevWeight = stdevWeight;
        _floors = floors;
        Score = weightedMean + (worstWeight * (worstObjective - weightedMean)) - (stdevWeight * stdev);
    }

    /// <summary>加权均值：`Σ weight × objective / Σ weight`（与 <see cref="EpisodeSuite.Aggregate"/> 同口径）。</summary>
    public double WeightedMean { get; }

    /// <summary>最低一场的场名（并列时取场景顺序里的第一场，保证可复现）。</summary>
    public string WorstScene { get; }

    /// <summary>最低一场的 objective。</summary>
    public double WorstObjective { get; }

    /// <summary>按场次权重加权的总体标准差 `√(Σ w·(x − mean)² / Σ w)`：分母是权重和而不是 `权重和 − 1`。</summary>
    public double Stdev { get; }

    /// <summary>worst-case 的权重（`--worst-weight`）。</summary>
    public double WorstWeight { get; }

    /// <summary>方差惩罚的权重（`--stdev-weight`）。</summary>
    public double StdevWeight { get; }

    /// <summary>
    /// `mean + WorstWeight×(worst − mean) − StdevWeight×stdev`；两个权重都为 0 时严格等于 <see cref="WeightedMean"/>。
    /// </summary>
    public double Score { get; }

    /// <summary>四条硬下限的逐条判定（顺序 = 报告里的打印顺序）。</summary>
    public IReadOnlyList<FloorReading> Floors => _floors;

    /// <summary>四条门是否全过（只读；不进 <see cref="Score"/>，也不参与退出码）。</summary>
    public bool FloorsPassed
    {
        get
        {
            foreach (var floor in _floors)
            {
                if (!floor.Passed)
                    return false;
            }

            return true;
        }
    }

    /// <summary>
    /// 由这一族场景与逐场读数算尾部；权重走 <see cref="EpisodeScenarios.Weight"/>（与聚合同一份定义）。
    /// </summary>
    /// <param name="scenarios">这一族的场景（顺序 = 报告顺序）。</param>
    /// <param name="worstWeight">worst-case 的权重（≥ 0）。</param>
    /// <param name="stdevWeight">方差惩罚的权重（≥ 0）。</param>
    public static SuiteTailScore Compute(
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<EpisodeResult> results,
        double worstWeight = DefaultWorstWeight,
        double stdevWeight = DefaultStdevWeight)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        ArgumentNullException.ThrowIfNull(results);
        if (scenarios.Count != results.Count)
            throw new ArgumentException("scenarios and results must have the same length.", nameof(results));

        var scores = new double[results.Count];
        for (var index = 0; index < results.Count; index++)
            scores[index] = results[index].ObjectiveValue;

        var (weightedMean, worstIndex, stdev) = WeightedStats(scenarios, scores, worstWeight, stdevWeight);
        return new SuiteTailScore(
            weightedMean,
            scenarios[worstIndex].Name,
            scores[worstIndex],
            stdev,
            worstWeight,
            stdevWeight,
            BuildFloors(scenarios, results));
    }

    /// <summary>
    /// 同一套尾部公式，分数由调用方给（死亡族的 `lossVsTwin` 口径），不带硬下限——它不是第二个 objective。
    /// </summary>
    /// <param name="scores">与场景一一对应的分数（损失口径）。</param>
    public static SuiteTailScore FromScores(
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<double> scores,
        double worstWeight = DefaultWorstWeight,
        double stdevWeight = DefaultStdevWeight)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        ArgumentNullException.ThrowIfNull(scores);
        if (scenarios.Count != scores.Count)
            throw new ArgumentException("scenarios and scores must have the same length.", nameof(scores));

        var (weightedMean, worstIndex, stdev) = WeightedStats(scenarios, scores, worstWeight, stdevWeight);
        return new SuiteTailScore(
            weightedMean,
            scenarios[worstIndex].Name,
            scores[worstIndex],
            stdev,
            worstWeight,
            stdevWeight,
            []);
    }

    // 尾部公式的唯一实现：加权均值、最差一场、加权总体标准差。
    private static (double Mean, int WorstIndex, double Stdev) WeightedStats(
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<double> scores,
        double worstWeight,
        double stdevWeight)
    {
        if (scenarios.Count == 0)
            throw new ArgumentException("a tail score needs at least one scenario.", nameof(scenarios));
        if (!double.IsFinite(worstWeight) || worstWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(worstWeight), worstWeight, "worst weight must be finite and non-negative.");
        if (!double.IsFinite(stdevWeight) || stdevWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(stdevWeight), stdevWeight, "stdev weight must be finite and non-negative.");

        var totalWeight = 0d;
        var weighted = 0d;
        var worstIndex = 0;
        for (var index = 0; index < scenarios.Count; index++)
        {
            var weight = EpisodeScenarios.Weight(scenarios[index]);
            totalWeight += weight;
            weighted += weight * scores[index];
            if (scores[index] < scores[worstIndex])
                worstIndex = index;
        }

        if (totalWeight <= 0)
            throw new ArgumentException("scenario weights must sum to a positive value.", nameof(scenarios));

        var weightedMean = weighted / totalWeight;
        var variance = 0d;
        for (var index = 0; index < scenarios.Count; index++)
        {
            var delta = scores[index] - weightedMean;
            variance += EpisodeScenarios.Weight(scenarios[index]) * delta * delta;
        }

        return (weightedMean, worstIndex, Math.Sqrt(variance / totalWeight));
    }

    /// <summary>
    /// `tail score=... mean=... worst=&lt;scene&gt;:&lt;objective&gt; stdev=... worstWeight=... stdevWeight=...` 一行
    /// （InvariantCulture，与 `aggregate objective=` 同一个数字口径）。
    /// </summary>
    public string DescribeScoreLine() =>
        "tail "
        + "score=" + Score.ToString("0.00", CultureInfo.InvariantCulture)
        + " mean=" + WeightedMean.ToString("0.00", CultureInfo.InvariantCulture)
        + " worst=" + WorstScene + ":" + WorstObjective.ToString("0.00", CultureInfo.InvariantCulture)
        + " stdev=" + Stdev.ToString("0.00", CultureInfo.InvariantCulture)
        + " worstWeight=" + WorstWeight.ToString("0.00", CultureInfo.InvariantCulture)
        + " stdevWeight=" + StdevWeight.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// `floors dotUptime=... songLapse=... weaveDenied=... noteSkipped=... -> PASS|FAIL(&lt;items&gt;)` 一行；
    /// 数值取最差一场，FAIL 时 items 是 `门名:未过场名[,未过场名]`，多个门用 `;` 分隔。
    /// </summary>
    public string DescribeFloorsLine()
    {
        var line = "floors";
        foreach (var floor in _floors)
            line += " " + floor.Name + "=" + floor.Value;

        line += FloorsPassed ? " -> PASS" : " -> FAIL(" + DescribeFailedFloors() + ")";
        return line;
    }

    // 未过场的点名串：只列没过的门；一场都没过时不会走到这里（FloorsPassed 为 true）。
    private string DescribeFailedFloors()
    {
        var parts = new List<string>(_floors.Length);
        foreach (var floor in _floors)
        {
            if (!floor.Passed)
                parts.Add(floor.Name + ":" + string.Join(",", floor.FailedScenes));
        }

        return string.Join(";", parts);
    }

    // 四条门各读一项观测读数，数值取最差一场，失败场次按场景顺序点名。
    // 例外：`dotUptime` 跳过 `DotBlocked` 的场景（按定义禁用 DoT，覆盖率恒 0，算进门只会让门永久 FAIL）。
    private static FloorReading[] BuildFloors(
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<EpisodeResult> results)
    {
        var measured = 0;
        var worstUptime = 1d;
        for (var index = 0; index < scenarios.Count; index++)
        {
            if (scenarios[index].DotBlocked)
                continue;
            measured++;
            worstUptime = Math.Min(worstUptime, results[index].DotUptime);
        }

        if (measured == 0)
            worstUptime = 1d;

        // 覆盖率的分母是"有效的场次"，不是"全部场次"：报告里把这两个数一起写出来，
        // 免得 `99.89%` 被误读成"每一场都测了"。
        var skipped = scenarios.Count - measured;
        var uptimeValue = (worstUptime * 100d).ToString("0.00", CultureInfo.InvariantCulture)
                          + "% ("
                          + measured.ToString(CultureInfo.InvariantCulture) + "/"
                          + scenarios.Count.ToString(CultureInfo.InvariantCulture) + " scenes"
                          + (skipped > 0 ? ", DotBlocked skipped" : string.Empty)
                          + ")";

        var maxLapse = results[0].Observability.SongLapseMs;
        var maxDenied = results[0].Observability.WeaveDenied;
        var maxSkipped = results[0].Observability.NoteSkippedSong;
        for (var index = 1; index < scenarios.Count; index++)
        {
            var result = results[index];
            maxLapse = Math.Max(maxLapse, result.Observability.SongLapseMs);
            maxDenied = Math.Max(maxDenied, result.Observability.WeaveDenied);
            maxSkipped = Math.Max(maxSkipped, result.Observability.NoteSkippedSong);
        }

        return
        [
            new FloorReading(
                "dotUptime",
                uptimeValue,
                Has(scenarios, results, scenario => !scenario.DotBlocked, result => result.DotUptime >= DotUptimeFloor),
                NameWhere(scenarios, results, (scenario, result) => !scenario.DotBlocked && result.DotUptime < DotUptimeFloor)),
            new FloorReading(
                "songLapse",
                maxLapse.ToString(CultureInfo.InvariantCulture) + "ms",
                Has(scenarios, results, _ => true, result => result.Observability.SongLapseMs <= SongLapseFloorMs),
                NameWhere(scenarios, results, (_, result) => result.Observability.SongLapseMs > SongLapseFloorMs)),
            new FloorReading(
                "weaveDenied",
                maxDenied.ToString(CultureInfo.InvariantCulture),
                Has(scenarios, results, _ => true, result => result.Observability.WeaveDenied <= WeaveDeniedFloor),
                NameWhere(scenarios, results, (_, result) => result.Observability.WeaveDenied > WeaveDeniedFloor)),
            new FloorReading(
                "noteSkipped",
                maxSkipped.ToString(CultureInfo.InvariantCulture),
                Has(scenarios, results, _ => true, result => result.Observability.NoteSkippedSong <= NoteSkippedSongFloor),
                NameWhere(scenarios, results, (_, result) => result.Observability.NoteSkippedSong > NoteSkippedSongFloor)),
        ];
    }

    // 全部被测场次都过线才算 PASS；被跳过的场次（`applies` 为 false）不参与判定。
    private static bool Has(
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<EpisodeResult> results,
        Func<EpisodeScenario, bool> applies,
        Func<EpisodeResult, bool> predicate)
    {
        for (var index = 0; index < results.Count; index++)
        {
            if (applies(scenarios[index]) && !predicate(results[index]))
                return false;
        }

        return true;
    }

    private static string[] NameWhere(
        IReadOnlyList<EpisodeScenario> scenarios,
        IReadOnlyList<EpisodeResult> results,
        Func<EpisodeScenario, EpisodeResult, bool> violated)
    {
        var names = new List<string>(2);
        for (var index = 0; index < scenarios.Count; index++)
        {
            if (violated(scenarios[index], results[index]))
                names.Add(scenarios[index].Name);
        }

        return [.. names];
    }

    /// <summary>一条硬下限的读数：门名、报告取值（最差一场）、是否过、未过场次名字；只做门，不改退出码。</summary>
    /// <param name="Name">门名（报告里的键，例如 `dotUptime`）。</param>
    /// <param name="Value">最差一场的读数（已格式化，带单位）。</param>
    public readonly record struct FloorReading(
        string Name,
        string Value,
        bool Passed,
        IReadOnlyList<string> FailedScenes);
}
