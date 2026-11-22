namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡恢复矩阵的**轴定义**：默认矩阵（T8 回归基线）与 `--matrix=extended`（T6 扩展矩阵）。
///
/// <para>
/// 默认轴一格都不许动：`death-recovery` 的 48 planned / 46 run / 2 skipped / 0 failed 与
/// `report.md` 的旧列都钉在它上面。扩展轴只是**另一组轴**，`planned`/`run`/`skipped` 三条账
/// 各自独立对账，两套矩阵不混跑。
/// </para>
///
/// <para>
/// 扩展轴怎么选的（T6 的取舍，写在这里而不是报告里，因为轴变了报告就不可比）：
/// <list type="bullet">
/// <item><description>死亡时刻 9 档 = <c>design.md §9</c> 的 6/15/25/47/55/95/115/125/135 秒：
/// 前四档覆盖"开窗前后 / 窗口中间"，后五档覆盖"第二窗首尾 + 第三窗之前"，与默认轴的
/// 0/30/60/100/120/130/180/300 秒互补（默认轴只有 8 个点、且每点一个死亡时长）；</description></item>
/// <item><description>死亡时长 3 档（8/15/25 秒）：8 秒是默认值，15 秒是"半分钟里的一半"，
/// 25 秒是常见的长躺地（复活后 30 秒观察窗仍在本窗内）；</description></item>
/// <item><description>战斗长度 4 档（120/175/300/390 秒）：120/175/300 取自 <c>design.md §9</c>，
/// 390 秒是 <c>lindwurm</c> 轴的**声明总长**（也是硬门 <c>trace --schedule=free</c> 的轴长）——
/// 它落在 m1s（515.9 秒）与 m2s（573.3 秒）的轴内，没有一处是凭空造的时长。</description></item>
/// <item><description>boss 轴仍是 lindwurm / m1s / m2s 三条声明轴：每个 boss 只有一个声明窗族
/// （`acr/test/AEAssist4.Simulation/Schedules/responses/*.json` 的 `burstWindows`），
/// "用声明窗最完整的那个轴"在这里就是"每个 boss 用它唯一的那条声明轴"，不再另派生。</description></item>
/// </list>
/// 于是扩展矩阵的 planned = 3 boss × 9 时刻 × 3 时长 × 4 长度 × 2 目标 = 648 格。
/// </para>
///
/// <para>
/// 跳过规则沿用默认矩阵那一条（**只**因装不下而跳过）：一格的恢复预算必须整段落在战斗长度里，
/// 即 <c>min(长度, boss 总长) ≥ 死亡时刻 + 死亡窗 + 120 秒</c>。按这条，120 秒档全部装不下
///（最短也要 128 秒），175 秒档只剩 6/15/25 秒三个死亡时刻——这不是笔误，是"恢复预算 120 秒"
/// 与"120 秒战斗"本身不相容，报告里如实记成 skipped。
/// </para>
/// </summary>
internal static class DeathRecoveryAxes
{
    /// <summary>`--matrix` 的默认值。</summary>
    internal const string DefaultMatrix = "default";

    /// <summary>`--matrix=extended` 的名字。</summary>
    internal const string ExtendedMatrix = "extended";

    /// <summary>默认矩阵的死亡时刻（毫秒；T8 的 46/48 格就是这 8 个点）。</summary>
    internal static IReadOnlyList<long> DefaultDeathTimesMs { get; } =
        [0, 30_000, 60_000, 100_000, 120_000, 130_000, 180_000, 300_000];

    /// <summary>扩展矩阵的死亡时刻（毫秒；`design.md §9` 的 9 个点）。</summary>
    internal static IReadOnlyList<long> ExtendedDeathTimesMs { get; } =
        [6_000, 15_000, 25_000, 47_000, 55_000, 95_000, 115_000, 125_000, 135_000];

    /// <summary>扩展矩阵的死亡时长（毫秒）：8 秒默认值 / 15 秒 / 25 秒长躺地。</summary>
    internal static IReadOnlyList<int> ExtendedDeathWindowMs { get; } = [8_000, 15_000, 25_000];

    /// <summary>扩展矩阵的战斗长度（毫秒）：120 / 175 / 300 / 390（lindwurm 的声明总长）。</summary>
    internal static IReadOnlyList<int> ExtendedLengthsMs { get; } = [120_000, 175_000, 300_000, 390_000];

    /// <summary>`--matrix` 的值是否扩展矩阵（大小写不敏感；其余值都按默认矩阵跑）。</summary>
    /// <param name="matrix">`--matrix` 的原始值；null = 没给。</param>
    internal static bool IsExtended(string? matrix) =>
        string.Equals(matrix, ExtendedMatrix, StringComparison.OrdinalIgnoreCase);

    /// <summary>`--matrix` 的值是否合法（只有 default / extended 两个；拼错当场抛，不静默退默认）。</summary>
    /// <param name="matrix">`--matrix` 的原始值。</param>
    internal static bool IsKnown(string? matrix) =>
        string.Equals(matrix, DefaultMatrix, StringComparison.OrdinalIgnoreCase) || IsExtended(matrix);
}
