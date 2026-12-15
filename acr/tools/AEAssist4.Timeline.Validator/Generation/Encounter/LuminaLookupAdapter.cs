using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>Lumina 技能元数据条目。</summary>
public sealed record LuminaActionInfo(
    string? Name,
    long? CastMs,
    TimelineDamageType DamageType,
    bool IsKnockback = false,
    bool IsBleed = false);

/// <summary>Lumina BattleNpc 元数据条目。</summary>
public sealed record LuminaBnpcInfo(uint DataId, uint? BnpcNameId, string? Name = null);

/// <summary>
/// 可选的 Lumina 静态字典适配器：支持读取轻量导出的 JSON 字典（或包含 <c>actions.json</c>/<c>bnpcs.json</c> 的目录）
/// 来补全技能名称、读条时长、伤害属性及实体 <c>DataId</c>/<c>BNpcNameId</c>；缺失时诚实返回未命中而非猜测。
/// </summary>
public sealed class LuminaLookupAdapter
{
    /// <summary>空字典实例（无本地 Lumina 数据时使用）。</summary>
    public static readonly LuminaLookupAdapter Empty = new(
        new Dictionary<uint, LuminaActionInfo>(),
        new Dictionary<string, LuminaBnpcInfo>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<long, LuminaBnpcInfo>());

    private readonly Dictionary<uint, LuminaActionInfo> _actions;
    private readonly Dictionary<string, LuminaBnpcInfo> _bnpcsByName;
    private readonly Dictionary<long, LuminaBnpcInfo> _bnpcsByGameId;

    private LuminaLookupAdapter(
        Dictionary<uint, LuminaActionInfo> actions,
        Dictionary<string, LuminaBnpcInfo> bnpcsByName,
        Dictionary<long, LuminaBnpcInfo> bnpcsByGameId)
    {
        _actions = actions;
        _bnpcsByName = bnpcsByName;
        _bnpcsByGameId = bnpcsByGameId;
    }

    /// <summary>从单个 JSON 文件加载字典（含 <c>actions</c> 与 <c>bnpcs</c> 对象）。</summary>
    public static LuminaLookupAdapter LoadFromJsonFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Lumina lookup file not found: {path}", path);

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var actions = new Dictionary<uint, LuminaActionInfo>();
        var bnpcsByName = new Dictionary<string, LuminaBnpcInfo>(StringComparer.OrdinalIgnoreCase);
        var bnpcsByGameId = new Dictionary<long, LuminaBnpcInfo>();

        ReadRootInto(doc.RootElement, actions, bnpcsByName, bnpcsByGameId);
        return new LuminaLookupAdapter(actions, bnpcsByName, bnpcsByGameId);
    }

    /// <summary>从目录加载（读取 <c>lumina.json</c> 或成对的 <c>actions.json</c>/<c>bnpcs.json</c>）。</summary>
    public static LuminaLookupAdapter LoadFromDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
            return Empty;

        var actions = new Dictionary<uint, LuminaActionInfo>();
        var bnpcsByName = new Dictionary<string, LuminaBnpcInfo>(StringComparer.OrdinalIgnoreCase);
        var bnpcsByGameId = new Dictionary<long, LuminaBnpcInfo>();

        var combined = Path.Combine(directory, "lumina.json");
        if (File.Exists(combined))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(combined));
            ReadRootInto(doc.RootElement, actions, bnpcsByName, bnpcsByGameId);
        }

        var actionsFile = Path.Combine(directory, "actions.json");
        if (File.Exists(actionsFile))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(actionsFile));
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                ReadActions(doc.RootElement.TryGetProperty("actions", out var nested) ? nested : doc.RootElement, actions);
        }

        var bnpcsFile = Path.Combine(directory, "bnpcs.json");
        if (File.Exists(bnpcsFile))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(bnpcsFile));
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                ReadBnpcs(doc.RootElement.TryGetProperty("bnpcs", out var nested) ? nested : doc.RootElement, bnpcsByName, bnpcsByGameId);
        }

        return actions.Count == 0 && bnpcsByName.Count == 0 && bnpcsByGameId.Count == 0
            ? Empty
            : new LuminaLookupAdapter(actions, bnpcsByName, bnpcsByGameId);
    }

    /// <summary>按技能 ID 查询元数据。</summary>
    public bool TryGetAction(uint actionId, out LuminaActionInfo info)
    {
        if (actionId == 0)
        {
            info = default!;
            return false;
        }

        return _actions.TryGetValue(actionId, out info!);
    }

    /// <summary>按 BNpc 名称或 FFLogs <c>gameID</c> 查询实体 <c>DataId</c> 与 <c>BNpcNameId</c>。</summary>
    public bool TryGetBnpc(long gameId, string? name, out LuminaBnpcInfo info)
    {
        if (gameId > 0 && _bnpcsByGameId.TryGetValue(gameId, out info!))
            return true;

        if (!string.IsNullOrWhiteSpace(name) && _bnpcsByName.TryGetValue(name.Trim(), out info!))
            return true;

        info = default!;
        return false;
    }

    private static void ReadRootInto(
        JsonElement root,
        Dictionary<uint, LuminaActionInfo> actions,
        Dictionary<string, LuminaBnpcInfo> bnpcsByName,
        Dictionary<long, LuminaBnpcInfo> bnpcsByGameId)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return;

        if (root.TryGetProperty("actions", out var actionsEl))
            ReadActions(actionsEl, actions);

        if (root.TryGetProperty("bnpcs", out var bnpcsEl))
            ReadBnpcs(bnpcsEl, bnpcsByName, bnpcsByGameId);
    }

    private static void ReadActions(JsonElement actionsEl, Dictionary<uint, LuminaActionInfo> actions)
    {
        if (actionsEl.ValueKind != JsonValueKind.Object)
            return;

        foreach (var prop in actionsEl.EnumerateObject())
        {
            if (!uint.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var actionId) || actionId == 0)
                continue;
            if (prop.Value.ValueKind != JsonValueKind.Object)
                continue;

            var name = prop.Value.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()
                : null;
            long? castMs = prop.Value.TryGetProperty("castMs", out var castEl) && castEl.TryGetInt64(out var parsedCast)
                ? parsedCast
                : null;
            var damageType = TimelineDamageType.Unknown;
            if (prop.Value.TryGetProperty("damageType", out var dtEl) && dtEl.ValueKind == JsonValueKind.String)
                damageType = ParseDamageType(dtEl.GetString());
            var isKb = prop.Value.TryGetProperty("isKnockback", out var kbEl) && kbEl.ValueKind == JsonValueKind.True;
            var isBleed = prop.Value.TryGetProperty("isBleed", out var bleedEl) && bleedEl.ValueKind == JsonValueKind.True;

            actions[actionId] = new LuminaActionInfo(name, castMs, damageType, isKb, isBleed);
        }
    }

    private static void ReadBnpcs(
        JsonElement bnpcsEl,
        Dictionary<string, LuminaBnpcInfo> byName,
        Dictionary<long, LuminaBnpcInfo> byGameId)
    {
        if (bnpcsEl.ValueKind != JsonValueKind.Object)
            return;

        foreach (var prop in bnpcsEl.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object)
                continue;
            if (!prop.Value.TryGetProperty("dataId", out var dataIdEl) || !dataIdEl.TryGetUInt32(out var dataId) || dataId == 0)
                continue;

            uint? bnpcNameId = prop.Value.TryGetProperty("bnpcNameId", out var nameIdEl) && nameIdEl.TryGetUInt32(out var parsedNameId) && parsedNameId > 0
                ? parsedNameId
                : null;
            var name = prop.Value.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()
                : null;

            var info = new LuminaBnpcInfo(dataId, bnpcNameId, name);
            if (long.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gameId) && gameId > 0)
                byGameId[gameId] = info;
            else if (!string.IsNullOrWhiteSpace(prop.Name))
                byName[prop.Name.Trim()] = info;

            if (!string.IsNullOrWhiteSpace(name))
                byName[name.Trim()] = info;
        }
    }

    private static TimelineDamageType ParseDamageType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return TimelineDamageType.Unknown;

        return value.Trim().ToLowerInvariant() switch
        {
            "physical" or "物理" or "斬" or "斩" or "打" or "突" or "射" => TimelineDamageType.Physical,
            "magical" or "魔法" or "ブレス" or "吐息" => TimelineDamageType.Magical,
            "darkness" or "特殊" => TimelineDamageType.Darkness,
            _ => TimelineDamageType.Unknown,
        };
    }
}
