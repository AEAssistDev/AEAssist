namespace AEAssist4.ReleaseTool.Core;

// 可选内容包目录定义：与 Loader 的 optionalModules / module id 一一对应。
public sealed record ReleaseModuleDefinition(
    string Id,
    string DisplayKey,
    bool DefaultSelected,
    string BundlePrefix,
    string DefaultRelativeSourcePath);

// 内置可选内容包目录与参数解析辅助。
public static class ReleaseModuleCatalog
{
    public const string TimelinesId = "timelines";
    public const string DutiesId = "duties";
    public const string TimelineSkillsId = "timeline-skills";

    private static readonly ReleaseModuleDefinition[] KnownModules =
    [
        new(
            TimelinesId,
            "updater.optional.timelines",
            DefaultSelected: true,
            BundlePrefix: "Timelines/_baseline/",
            DefaultRelativeSourcePath: "acr/config/timelines/_baseline"),
        new(
            DutiesId,
            "updater.optional.duties",
            DefaultSelected: true,
            BundlePrefix: "Duties/",
            DefaultRelativeSourcePath: "data/duties"),
        new(
            TimelineSkillsId,
            "updater.optional.timelineSkills",
            DefaultSelected: false,
            BundlePrefix: "TimelineSkills/",
            DefaultRelativeSourcePath: "Output/Release/TimelineSkills"),
    ];

    public static IReadOnlyList<ReleaseModuleDefinition> All => KnownModules;

    public static bool TryGet(string? moduleId, out ReleaseModuleDefinition? definition)
    {
        if (!string.IsNullOrWhiteSpace(moduleId))
        {
            var trimmed = moduleId.Trim();
            foreach (var item in KnownModules)
            {
                if (string.Equals(item.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    definition = item;
                    return true;
                }
            }
        }

        definition = null;
        return false;
    }

    public static ReleaseModuleDefinition GetRequired(string moduleId)
        => TryGet(moduleId, out var definition) && definition is not null
            ? definition
            : throw new InvalidDataException($"Unknown optional module '{moduleId}'. Expected one of: {string.Join(", ", KnownModules.Select(static m => m.Id))}.");

    public static bool IsValidModuleId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32)
            return false;

        if (string.Equals(value, "core", StringComparison.Ordinal)
            || string.Equals(value, "resources", StringComparison.Ordinal)
            || string.Equals(value, "acr", StringComparison.Ordinal)
            || string.Equals(value, "loader", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
                return false;
        }

        return true;
    }

    public static IReadOnlyList<string> ParseSelection(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidDataException("Module selection cannot be empty. Use 'all' or module ids (timelines, duties, timeline-skills).");

        var tokens = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            throw new InvalidDataException("Module selection cannot be empty.");

        if (tokens.Any(static token => string.Equals(token, "all", StringComparison.OrdinalIgnoreCase)))
            return KnownModules.Select(static m => m.Id).ToArray();

        var selected = new List<string>(tokens.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens)
        {
            var definition = GetRequired(token);
            if (seen.Add(definition.Id))
                selected.Add(definition.Id);
        }

        return selected;
    }
}

// 独立模块发布时的版本解析结果。
public sealed record ReleaseModuleVersionDecision(
    ReleaseSemanticVersion Version,
    bool IsNoOp,
    string? PreviousVersion);

// 按远端 versions.json 的 modules 通道推导独立模块下一发布版本（无需额外 git 版本文件）。
public static class ReleaseModuleVersioning
{
    public static ReleaseModuleVersionDecision ResolveNextVersion(
        ReleaseVersionIndex index,
        string moduleId,
        string localReleaseId,
        string? explicitVersion = null,
        bool force = false,
        string? preferredInitialVersion = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(localReleaseId);

        var hasExisting = index.TryGetModule(moduleId, out var existing) && existing is not null;

        if (!string.IsNullOrWhiteSpace(explicitVersion))
        {
            var parsed = ReleaseSemanticVersion.Parse(explicitVersion);
            var isNoOp = !force
                && hasExisting
                && string.Equals(existing!.Version, parsed.ToString(), StringComparison.Ordinal)
                && string.Equals(existing.ReleaseId, localReleaseId, StringComparison.OrdinalIgnoreCase);
            return new ReleaseModuleVersionDecision(parsed, isNoOp, existing?.Version);
        }

        if (hasExisting)
        {
            var currentVersion = ReleaseSemanticVersion.Parse(existing!.Version);
            if (!force && string.Equals(existing.ReleaseId, localReleaseId, StringComparison.OrdinalIgnoreCase))
                return new ReleaseModuleVersionDecision(currentVersion, IsNoOp: true, existing.Version);

            return new ReleaseModuleVersionDecision(currentVersion.NextPatch(), IsNoOp: false, existing.Version);
        }

        if (!string.IsNullOrWhiteSpace(preferredInitialVersion))
        {
            var initial = ReleaseSemanticVersion.Parse(preferredInitialVersion);
            return new ReleaseModuleVersionDecision(initial, IsNoOp: false, PreviousVersion: null);
        }

        if (!string.IsNullOrWhiteSpace(index.Latest) && ReleaseSemanticVersion.TryParse(index.Latest, out var latestCore))
        {
            return new ReleaseModuleVersionDecision(latestCore.NextPatch(), IsNoOp: false, PreviousVersion: null);
        }

        return new ReleaseModuleVersionDecision(new ReleaseSemanticVersion(1, 0, 0), IsNoOp: false, PreviousVersion: null);
    }
}
