using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 场次族的"尾部读数"：加权均值 + worst-case + 加权方差惩罚 + 硬下限门。
///
/// <para>
/// 存在理由：`aggregate objective=` 只是一条加权平均，它看不见尾部。一个改进如果在四场上各赚 1%、
/// 在第五场亏 4.9%，均值仍然漂亮；而选优要的恰恰是"别有一场崩掉"。所以报告里另给三条读数：
/// </para>
/// <list type="number">
/// <item><description><b>worst</b>：最低的一场（场名 + objective）。它是"最坏的那个世界"。</description></item>
/// <item><description><b>stdev</b>：按场次权重加权的总体标准差，量的是"这批场次有多不齐"。</description></item>
/// <item><description><b>floors</b>：硬下限门，只判 PASS/FAIL，<b>不进</b> <see cref="Score"/>。</description></item>
/// </list>
/// <para>
/// 为什么门不进目标（design.md §6：`硬下限只做门，权重固定，不参与搜索`）：把门折进分数会让
/// "刚好压线过"和"远高于线"看起来一样，也会把搜索推向保守——优化器会去换更多的门裕量，
/// 而不是换更多威力。门就是门：报告里给出 PASS/FAIL 与未过场次，判定链不动。
/// </para>
/// <para>
/// 本类型<b>只读数</b>：不参与任何判优、不改 `objective`、不改 `--fail-below` 的判定。
/// 目标函数唯一实现仍是 <see cref="EpisodeResult.ObjectiveValue"/>，聚合唯一实现仍是
/// <see cref="EpisodeSuite.Aggregate"/>；这里的 <see cref="WeightedMean"/> 与它同一个口径
/// （`Σ w·objective / Σ w`），是刻意的重复计算，不是第二套目标。
/// </para>
/// </summary>
public sealed class SuiteTailScore
{
    // ── 尾部公式的两个系数 ────────────────────────────────────────────────────────
    // design.md §6：`objective = 加权 objective + worst-case + λ·方差惩罚`。任务书把 λ 与
    // worst 的系数都钉成 0.5（两个旋钮只影响这一行的打印，不影响任何判优）。
    /// <summary>`--worst-weight` 的默认值：worst-case 的权重。</summary>
    public const double DefaultWorstWeight = 0.5;

    /// <summary>`--stdev-weight` 的默认值：方差惩罚（对加权总体标准差）的权重。</summary>
    public const double DefaultStdevWeight = 0.5;

    // ── 硬下限阈值 ────────────────────────────────────────────────────────────────
    // 来源：design.md §6 的「硬下限 dotUptime ≥ 阈值、songLapse == 0、noteSkipped ≤ 阈值」
    // （`acr/openspec/changes/bard-strategy-discovery/design.md:99`）与 §8 的生产验收
    // 「生产 trace `songLapse == 0`」（`:127`）。具体数字由 T3.1 任务书给定：
    // 覆盖率 99.0 %（不是 100 %：一次 45 秒 DoT 的最后 0.4 秒刷新会合法地掉出窗口）、
    // 歌断档 0 ms、weave 被否 0 次、5 秒搁置的 noteSkipped.song ≤ 2（每场允许两次重试）。
    // 判定按"每一场都过"：任一场景越线即 FAIL，报告里点名该场。
    //
    // 四条门读的都是**现行观测读数**：`DotUptime`（`EpisodeResult`）与 `Observability` 里的
    // `SongLapseMs` / `WeaveDenied` / `NoteSkippedSong`。tasks.md 里 T3.1 提到的 `ppWaste`
    // 在仓内没有实现（M0 观测层只有 `ppStacks` = 每次 PP 的诗心层数分布，它是个分布不是损失量），
    // 所以这里不为它造门，也不写"读 ppWaste"的假注释：weave 容量被否看 `weaveDenied`，
    // 5 秒搁置的重试看 `noteSkipped.song`，这就是任务书那两条的真正落点。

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

    /// <summary>
    /// 按场次权重加权的<b>总体</b>标准差：`√(Σ w·(x − mean)² / Σ w)`。
    /// 口径说明：分母是权重和而不是 `权重和 − 1`（总体，不是样本）；权重相等时它就退化成普通总体标准差。
    /// </summary>
    public double Stdev { get; }

    /// <summary>worst-case 的权重（`--worst-weight`）。</summary>
    public double WorstWeight { get; }

    /// <summary>方差惩罚的权重（`--stdev-weight`）。</summary>
    public double StdevWeight { get; }

    /// <summary>
    /// `mean + WorstWeight×(worst − mean) − StdevWeight×stdev`。
    /// 两个权重都为 0 时严格等于 <see cref="WeightedMean"/>；只留 worst 时它随最差一场下降。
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
    /// 由"这一族场景 + 逐场读数"算尾部。权重走 <see cref="EpisodeScenarios.Weight"/>——
    /// 与聚合同一份定义（场景自带 `FitnessWeight` 优先，否则按是否受限推）。
    /// </summary>
    /// <param name="scenarios">这一族的场景（顺序 = 报告顺序）。</param>
    /// <param name="results">与场景一一对应的读数。</param>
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
    /// 同一套尾部公式，分数由调用方给（死亡族的 `lossVsTwin` 口径），不带硬下限。
    ///
    /// <para>
    /// 它<b>不是</b>第二个 objective：只在报告里把同一族场景的"损失"按同一条公式
    /// （加权均值 + worst + 方差惩罚）读一遍，让损失也有一条尾部读数。
    /// 门（floors）只属于 objective 口径，这里刻意留空（`FloorsPassed` 恒真、不会被读）。
    /// </para>
    /// </summary>
    /// <param name="scenarios">这一族的场景（顺序 = 报告顺序，权重同 <see cref="EpisodeScenarios.Weight"/>）。</param>
    /// <param name="scores">与场景一一对应的分数（损失口径）。</param>
    /// <param name="worstWeight">worst-case 的权重（≥ 0）。</param>
    /// <param name="stdevWeight">方差惩罚的权重（≥ 0）。</param>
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
    // `Compute` 与 `FromScores` 都走这里，两个口径不会各算一套。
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
    /// `tail score=... mean=... worst=&lt;scene&gt;:&lt;objective&gt; stdev=... worstWeight=... stdevWeight=...`
    /// 一行（InvariantCulture，与 `aggregate objective=` 那行同一个数字口径）。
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
    /// `floors dotUptime=... songLapse=... weaveDenied=... noteSkipped=... -> PASS|FAIL(&lt;items&gt;)` 一行。
    /// 每个数值取<b>最差的一场</b>（门是"每场都要过"，所以最差那场才是判据），
    /// FAIL 时 items 是 `门名:未过场名[,未过场名]`，多个门用 `;` 分隔。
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

    // 四条门各读一项 M0 观测读数。数值一律取"最差的一场"：门要求每场都过，
    // 所以报最小值（覆盖率）或最大值（其余三项），失败场次按场景顺序点名。
    //
    // 唯一的例外是"这一场根本测不到这项"：`dotUptime` 跳过 `DotBlocked` 的场景——
    // 那些场次按场景定义就禁用 DoT，覆盖率恒为 0，把它算进门只会让门永久 FAIL、
    // 真失败被淹没。`songLapse` 不跳任何场次：时间轴的空转窗不会让歌"合法断档"，
    // 断档就是切晚了一刀（T4.1 要修的那件事），门必须看见它。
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

    /// <summary>
    /// 一条硬下限的读数：门名、报告里的取值（最差一场的那个数）、是否过、以及没过它的场次名字。
    /// 只做门：它不参与 <see cref="Score"/>，也不改任何退出码。
    /// </summary>
    /// <param name="Name">门名（报告里的键，例如 `dotUptime`）。</param>
    /// <param name="Value">最差一场的读数（已格式化，带单位）。</param>
    /// <param name="Passed">这一族是否全部过线。</param>
    /// <param name="FailedScenes">没过线的场次（按场景顺序；全过时为空）。</param>
    public readonly record struct FloorReading(
        string Name,
        string Value,
        bool Passed,
        IReadOnlyList<string> FailedScenes);
}
