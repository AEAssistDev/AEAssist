using System.Text.Json;

namespace AEAssist4.TrustReplay.Waymarks;

/// <summary>
/// 分副本与攻略策略的场地标点分层解析库：
/// 解析优先级：<c>显式 JSON/文件 &gt; 用户覆写 Config/Trust/Waymarks/{encounter}/{strategy}.json &gt; 仓库内置 config/waymarks/{encounter}/{strategy}.json &gt; default.json &gt; Empty</c>。
/// 无标点时始终返回 <see cref="WaymarkResolutionResult.None"/>，绝不阻断运行。
/// </summary>
public sealed class WaymarkLibrary
{
    private static readonly JsonSerializerOptions IndexOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string? _builtInRoot;
    private readonly string? _userOverrideRoot;
    private readonly WaymarkIndexFile _index;

    /// <summary>构造标点库。</summary>
    public WaymarkLibrary(string? builtInRoot = null, string? userOverrideRoot = null)
    {
        _builtInRoot = ResolveBuiltInRoot(builtInRoot);
        _userOverrideRoot = userOverrideRoot;
        _index = LoadIndex(_builtInRoot);
    }

    /// <summary>内置标点根目录（可能不存在）。</summary>
    public string? BuiltInRoot => _builtInRoot;

    /// <summary>用户覆写标点根目录（可能不存在）。</summary>
    public string? UserOverrideRoot => _userOverrideRoot;

    /// <summary>已加载的索引元数据。</summary>
    public WaymarkIndexFile Index => _index;

    /// <summary>按优先级解析指定副本与攻略策略的标点预设；无匹配时安全返回 <see cref="WaymarkResolutionResult.None"/>。</summary>
    public WaymarkResolutionResult Resolve(
        string? encounterKey,
        string? strategyId = null,
        uint mapId = 0,
        string? explicitJsonOrPath = null,
        bool disableWaymarks = false)
    {
        if (disableWaymarks)
            return WaymarkResolutionResult.None;

        if (!string.IsNullOrWhiteSpace(explicitJsonOrPath))
        {
            var trimmed = explicitJsonOrPath.Trim();
            if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            {
                var parsed = WaymarkPresetCodec.ParseSingle(trimmed);
                return parsed.HasAnyActive
                    ? new WaymarkResolutionResult(parsed, "explicit-json")
                    : WaymarkResolutionResult.None;
            }

            if (File.Exists(trimmed))
            {
                var parsed = WaymarkPresetCodec.ParseSingle(File.ReadAllText(trimmed));
                return parsed.HasAnyActive
                    ? new WaymarkResolutionResult(parsed, "explicit-file", Path.GetFullPath(trimmed))
                    : WaymarkResolutionResult.None;
            }

            return WaymarkResolutionResult.None;
        }

        var canonicalKey = CanonicalizeEncounterKey(encounterKey, mapId);
        if (string.IsNullOrWhiteSpace(canonicalKey))
            return WaymarkResolutionResult.None;

        var stratSlug = NormalizeSlug(strategyId);

        if (!string.IsNullOrWhiteSpace(_userOverrideRoot))
        {
            if (TryLoadFromDirectory(_userOverrideRoot, canonicalKey, stratSlug, "user-override", out var userHit))
                return userHit;
            if (stratSlug != "default" && TryLoadFromDirectory(_userOverrideRoot, canonicalKey, "default", "user-override-default", out var userDefault))
                return userDefault;
        }

        if (!string.IsNullOrWhiteSpace(_builtInRoot))
        {
            if (TryLoadFromDirectory(_builtInRoot, canonicalKey, stratSlug, "built-in", out var builtInHit))
                return builtInHit;
            if (stratSlug != "default" && TryLoadFromDirectory(_builtInRoot, canonicalKey, "default", "built-in-default", out var builtInDefault))
                return builtInDefault;
        }

        return WaymarkResolutionResult.None;
    }

    /// <summary>列出指定副本（经别名与 MapID 归一化后）可用的全部标点策略名。</summary>
    public IReadOnlyList<string> ListStrategies(string? encounterKey, uint mapId = 0)
    {
        var canonicalKey = CanonicalizeEncounterKey(encounterKey, mapId);
        if (string.IsNullOrWhiteSpace(canonicalKey))
            return [];

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectStrategyNames(_builtInRoot, canonicalKey, set);
        CollectStrategyNames(_userOverrideRoot, canonicalKey, set);
        var list = set.ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>将副本别名或 MapID 归一化为目录短键。</summary>
    public string? CanonicalizeEncounterKey(string? encounterKey, uint mapId = 0)
    {
        if (!string.IsNullOrWhiteSpace(encounterKey))
        {
            var normalized = NormalizeSlug(encounterKey);
            foreach (var entry in _index.Encounters)
            {
                if (string.Equals(entry.EncounterKey, normalized, StringComparison.OrdinalIgnoreCase))
                    return entry.EncounterKey;
                for (var i = 0; i < entry.Aliases.Count; i++)
                {
                    if (string.Equals(entry.Aliases[i], normalized, StringComparison.OrdinalIgnoreCase))
                        return entry.EncounterKey;
                }
            }

            return normalized;
        }

        if (mapId != 0)
        {
            foreach (var entry in _index.Encounters)
            {
                if (entry.MapId == mapId)
                    return entry.EncounterKey;
            }
        }

        return null;
    }

    /// <summary>尝试将标点 JSON 校验后写入用户覆写目录。</summary>
    public string SaveUserOverride(string encounterKey, string strategyId, WaymarkPresetDocument preset)
    {
        if (string.IsNullOrWhiteSpace(_userOverrideRoot))
            throw new InvalidOperationException("User override root is not configured.");

        var enc = CanonicalizeEncounterKey(encounterKey, preset.MapId);
        if (string.IsNullOrWhiteSpace(enc) || !IsSafeSlug(enc))
            throw new ArgumentException($"Invalid encounter key '{encounterKey}'.", nameof(encounterKey));

        var strat = NormalizeSlug(strategyId);
        if (!IsSafeSlug(strat))
            throw new ArgumentException($"Invalid strategy id '{strategyId}'.", nameof(strategyId));

        var targetDir = Path.Combine(_userOverrideRoot, enc);
        Directory.CreateDirectory(targetDir);
        var fullPath = Path.Combine(targetDir, $"{strat}.json");
        var tempPath = fullPath + ".tmp";
        File.WriteAllText(tempPath, WaymarkPresetCodec.Serialize(preset));
        File.Move(tempPath, fullPath, overwrite: true);
        return fullPath;
    }

    /// <summary>尝试清除用户覆写目录下的标点文件（不存在时返回 false）。</summary>
    public bool DeleteUserOverride(string encounterKey, string strategyId)
    {
        if (string.IsNullOrWhiteSpace(_userOverrideRoot))
            return false;

        var enc = CanonicalizeEncounterKey(encounterKey);
        var strat = NormalizeSlug(strategyId);
        if (string.IsNullOrWhiteSpace(enc) || !IsSafeSlug(enc) || !IsSafeSlug(strat))
            return false;

        var fullPath = Path.Combine(_userOverrideRoot, enc, $"{strat}.json");
        if (!File.Exists(fullPath))
            return false;

        File.Delete(fullPath);
        return true;
    }

    /// <summary>探测仓库根下的默认 <c>config/waymarks</c> 目录。</summary>
    public static string? ResolveBuiltInRoot(string? explicitRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
            return Path.GetFullPath(explicitRoot);

        string[] startDirs = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (var start in startDirs)
        {
            var cursor = new DirectoryInfo(start);
            for (var depth = 0; depth < 8 && cursor is not null; depth++, cursor = cursor.Parent)
            {
                var candidate = Path.Combine(cursor.FullName, "config", "waymarks");
                if (Directory.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    private static WaymarkIndexFile LoadIndex(string? builtInRoot)
    {
        if (string.IsNullOrWhiteSpace(builtInRoot))
            return new WaymarkIndexFile();

        var indexPath = Path.Combine(builtInRoot, "index.json");
        if (!File.Exists(indexPath))
            return new WaymarkIndexFile();

        try
        {
            var json = File.ReadAllText(indexPath);
            return JsonSerializer.Deserialize<WaymarkIndexFile>(json, IndexOptions) ?? new WaymarkIndexFile();
        }
        catch
        {
            return new WaymarkIndexFile();
        }
    }

    private static bool TryLoadFromDirectory(
        string root,
        string encounterKey,
        string strategySlug,
        string sourceLabel,
        out WaymarkResolutionResult result)
    {
        result = WaymarkResolutionResult.None;
        if (!IsSafeSlug(encounterKey) || !IsSafeSlug(strategySlug))
            return false;

        var path = Path.Combine(root, encounterKey, $"{strategySlug}.json");
        if (!File.Exists(path))
            return false;

        try
        {
            var preset = WaymarkPresetCodec.ParseSingle(File.ReadAllText(path));
            if (!preset.HasAnyActive)
                return false;

            result = new WaymarkResolutionResult(preset, sourceLabel, Path.GetFullPath(path));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CollectStrategyNames(string? root, string encounterKey, HashSet<string> target)
    {
        if (string.IsNullOrWhiteSpace(root) || !IsSafeSlug(encounterKey))
            return;

        var dir = Path.Combine(root, encounterKey);
        if (!Directory.Exists(dir))
            return;

        foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!string.IsNullOrWhiteSpace(name))
                target.Add(name);
        }
    }

    private static string NormalizeSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "default";

        var chars = new char[value.Length];
        var len = 0;
        foreach (var c in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
                chars[len++] = c;
            else if (c is ' ' or '/' or '.')
                chars[len++] = '-';
        }

        return len == 0 ? "default" : new string(chars, 0, len);
    }

    private static bool IsSafeSlug(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Contains("..", StringComparison.Ordinal))
            return false;

        for (var i = 0; i < slug.Length; i++)
        {
            var c = slug[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
                return false;
        }

        return true;
    }
}
