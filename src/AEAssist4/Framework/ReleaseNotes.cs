using System.Text.Json;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework;

// 由构建脚本随 Core 嵌入；展示顺序按数字版本而非字符串排序。
internal sealed record ReleaseNotes(Version Version, ReleaseNote[] Items)
{
    internal static Version? Parse(string? value) =>
        Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision == -1 ? version : null;

    internal static ReleaseNotes[] Load(Version current)
    {
        try
        {
            using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream("AEAssist4.ReleaseNotes.json");
            return stream == null ? [] : Read(stream, current);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            CoreLogger.Warning($"Could not load release notes: {ex.Message}");
            return [];
        }
    }

    internal static ReleaseNotes[] Read(Stream stream, Version current)
    {
        var entries = JsonSerializer.Deserialize<Dictionary<string, ReleaseNote[]>>(stream, JsonSerializerOptions.Web);
        if (entries == null) return [];
        var history = new List<ReleaseNotes>();
        foreach (var (key, items) in entries)
        {
            if (Parse(key) is { } version && version <= current && items != null)
                history.Add(new(version, items.Where(item => item != null && !string.IsNullOrWhiteSpace(item.Zh)
                    && !string.IsNullOrWhiteSpace(item.En)).ToArray()));
        }
        return history.OrderByDescending(entry => entry.Version).ToArray();
    }

    // 老版本没有已读标记。Loader 确认 Core 启动后会清除 pendingApply，必须在构造主窗口时读取。
    internal static Version? PreviousInstallation(string directory, Version current)
    {
        try
        {
            var path = Path.Combine(directory, "runtime-state.json");
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var state = JsonSerializer.Deserialize<LoaderState>(stream, JsonSerializerOptions.Web);
            return state?.PendingApply is { HasPreviousSnapshot: true } pending && Parse(state.ReleaseVersion) == current
                ? Parse(pending.PreviousReleaseVersion) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CoreLogger.Warning($"Could not read previous release: {ex.Message}");
            return null;
        }
    }

    private sealed record LoaderState(string? ReleaseVersion, PreviousSnapshot? PendingApply);
    private sealed record PreviousSnapshot(bool HasPreviousSnapshot, string? PreviousReleaseVersion);
}

// 单条发布说明；生成器缺少翻译时保留原文。
internal sealed record ReleaseNote(string Zh, string En, string? Category = null);
