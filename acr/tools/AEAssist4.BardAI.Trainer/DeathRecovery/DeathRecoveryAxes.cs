namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡恢复矩阵的轴定义：默认矩阵与 `--matrix=extended` 扩展矩阵。
///
/// 默认轴一格都不许动：`death-recovery` 的 planned / run / skipped 三条计数与 `report.md` 的列都按它算。
/// 扩展轴是另一组轴，两套矩阵不混跑、计数各自独立对账。
/// 跳过规则：一格的恢复预算必须整段落在战斗长度里，即
/// <c>min(长度, boss 总长) ≥ 死亡时刻 + 死亡窗 + 120 秒</c>；装不下就记 skipped（报告里如实列出）。
/// </summary>
internal static class DeathRecoveryAxes
{
    /// <summary>`--matrix` 的默认值。</summary>
    internal const string DefaultMatrix = "default";

    /// <summary>`--matrix=extended` 的名字。</summary>
    internal const string ExtendedMatrix = "extended";

    /// <summary>默认矩阵的死亡时刻（毫秒）。</summary>
    internal static IReadOnlyList<long> DefaultDeathTimesMs { get; } =
        [0, 30_000, 60_000, 100_000, 120_000, 130_000, 180_000, 300_000];

    /// <summary>扩展矩阵的死亡时刻（毫秒）。</summary>
    internal static IReadOnlyList<long> ExtendedDeathTimesMs { get; } =
        [6_000, 15_000, 25_000, 47_000, 55_000, 95_000, 115_000, 125_000, 135_000];

    /// <summary>扩展矩阵的死亡时长（毫秒）。</summary>
    internal static IReadOnlyList<int> ExtendedDeathWindowMs { get; } = [8_000, 15_000, 25_000];

    /// <summary>扩展矩阵的战斗长度（毫秒）；390 秒是 `lindwurm` 的声明总长。</summary>
    internal static IReadOnlyList<int> ExtendedLengthsMs { get; } = [120_000, 175_000, 300_000, 390_000];

    /// <summary>`--matrix` 的值是否扩展矩阵（大小写不敏感；其余值都按默认矩阵跑）。</summary>
    /// <param name="matrix">`--matrix` 的原始值；null = 没给。</param>
    internal static bool IsExtended(string? matrix) =>
        string.Equals(matrix, ExtendedMatrix, StringComparison.OrdinalIgnoreCase);

    /// <summary>`--matrix` 的值是否合法（只有 default / extended；拼错当场抛，不静默退默认）。</summary>
    /// <param name="matrix">`--matrix` 的原始值。</param>
    internal static bool IsKnown(string? matrix) =>
        string.Equals(matrix, DefaultMatrix, StringComparison.OrdinalIgnoreCase) || IsExtended(matrix);
}
