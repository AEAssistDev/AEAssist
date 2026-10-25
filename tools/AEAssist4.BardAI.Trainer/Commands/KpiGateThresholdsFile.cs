using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi --thresholds` / `--fail-on-regression` 的阈值来源（文件读取与路径发现放在命令层，
/// <see cref="BardKpiGate"/> 保持纯函数）。
///
/// 给了 `--thresholds=<path>` 就读那一份；没给就发现仓库 `config/thresholds-*.json`——
/// **恰好一份才用**，零份或多份当场抛（CI 只读 config，不猜）。坏 JSON / 坏 schema / 公式面
/// 与当前计算器不符都抛 <see cref="InvalidDataException"/>（Program 映射为退出码 2）。
/// </summary>
internal static class KpiGateThresholdsFile
{
    /// <summary>没给 `--thresholds` 时的发现目录（相对仓库根）。</summary>
    public const string DefaultDirectory = "config";

    /// <summary>发现用的文件名模式。</summary>
    public const string FilePattern = "thresholds-*.json";

    /// <summary>按显式路径或仓库 `config/` 发现加载阈值。</summary>
    public static BardThresholds Load(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return LoadFile(RepositoryPath.Resolve(explicitPath));
        return LoadFromDirectory(RepositoryPath.Resolve(DefaultDirectory));
    }

    /// <summary>在给定目录里发现并加载**唯一**一份门槛；0 份 / 多份抛。</summary>
    public static BardThresholds LoadFromDirectory(string directory)
    {
        var candidates = Discover(directory);
        if (candidates.Count != 1)
        {
            throw new InvalidDataException(
                $"expected exactly one {DefaultDirectory}/{FilePattern} when --thresholds is omitted, "
                + $"found {candidates.Count}; pass --thresholds=<path>.");
        }

        return LoadFile(candidates[0]);
    }

    /// <summary>按文件名模式发现候选（ordinal 排序，便于报错可复现）。</summary>
    public static IReadOnlyList<string> Discover(string directory)
    {
        if (!Directory.Exists(directory))
            return [];
        var files = Directory.GetFiles(directory, FilePattern, SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }

    /// <summary>读一份门槛；schema / 版本 / 公式面不符都不当读数用。</summary>
    public static BardThresholds LoadFile(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"thresholds file not found: {RepositoryPath.Display(path)}.");
        var text = File.ReadAllText(path);
        BardThresholds thresholds;
        try
        {
            thresholds = BardThresholds.FromJson(text);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"thresholds file is not a valid JSON document: {RepositoryPath.Display(path)}.", exception);
        }

        if (!string.Equals(thresholds.Schema, BardThresholds.SchemaName, StringComparison.Ordinal)
            || thresholds.Version != BardThresholds.SchemaVersion)
        {
            throw new InvalidDataException(
                $"thresholds file is not {BardThresholds.SchemaName} version {BardThresholds.SchemaVersion}: "
                + $"{RepositoryPath.Display(path)}.");
        }

        // shape：`fights: null` / `fights: []` / 行里 metrics/perAction 为 null 都不能静默绿过，
        // 否则 A7 只打 no-reference 却看起来"通过"。
        if (thresholds.Fights is not { Count: > 0 })
        {
            throw new InvalidDataException(
                $"thresholds file has no fights: {RepositoryPath.Display(path)}.");
        }

        for (var index = 0; index < thresholds.Fights.Count; index++)
        {
            var fight = thresholds.Fights[index];
            if (fight is null)
            {
                throw new InvalidDataException(
                    $"thresholds file has a null fight at index {index}: {RepositoryPath.Display(path)}.");
            }

            if (fight.Metrics is null || fight.PerAction is null)
            {
                throw new InvalidDataException(
                    $"thresholds file fight '{fight.Fight}' has null metrics or perAction: "
                    + $"{RepositoryPath.Display(path)}.");
            }
        }

        var currentHash = BardKpiCalculator.FormulaSurfaceHash();
        if (!string.Equals(thresholds.FormulaHash, currentHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"thresholds file formulaHash '{thresholds.FormulaHash}' does not match the current "
                + $"BardKpiCalculator ({currentHash}): {RepositoryPath.Display(path)}.");
        }

        return thresholds;
    }
}
