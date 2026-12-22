using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 副本独立攻略中的单个细粒度机制选项定义（不可变值描述）。
/// </summary>
public sealed class EncounterStrategyOptionDef
{
    private readonly string[] _allowedValues;

    /// <summary>构造细粒度机制选项定义。</summary>
    public EncounterStrategyOptionDef(
        string optionKey,
        string displayKey,
        ReadOnlySpan<string> allowedValues,
        string? defaultValue = null)
    {
        if (string.IsNullOrWhiteSpace(optionKey))
            throw new ArgumentException("OptionKey must not be empty.", nameof(optionKey));

        OptionKey = optionKey.Trim();
        DisplayKey = string.IsNullOrWhiteSpace(displayKey) ? OptionKey : displayKey.Trim();

        var cleaned = new List<string>(allowedValues.Length);
        for (var i = 0; i < allowedValues.Length; i++)
        {
            var raw = allowedValues[i];
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var trimmed = raw.Trim();
            var exists = false;
            for (var j = 0; j < cleaned.Count; j++)
            {
                if (string.Equals(cleaned[j], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }

            if (!exists)
                cleaned.Add(trimmed);
        }

        if (cleaned.Count == 0)
            cleaned.Add(string.IsNullOrWhiteSpace(defaultValue) ? "default" : defaultValue.Trim());

        _allowedValues = cleaned.ToArray();

        if (!string.IsNullOrWhiteSpace(defaultValue) && TryResolveCanonicalValue(defaultValue, out var canonical))
            DefaultValue = canonical;
        else
            DefaultValue = _allowedValues[0];
    }

    /// <summary>机制选项稳定 ASCII 键名（如 <c>nael_lightning</c>、<c>p3_trio</c>）。</summary>
    public string OptionKey { get; }

    /// <summary>界面本地化键名或纯 ASCII 展示标签。</summary>
    public string DisplayKey { get; }

    /// <summary>该机制选项允许取值的只读列表。</summary>
    public IReadOnlyList<string> AllowedValues => _allowedValues;

    /// <summary>该机制选项允许取值的零分配只读切片。</summary>
    public ReadOnlySpan<string> AllowedValuesSpan => _allowedValues;

    /// <summary>该机制选项的默认取值。</summary>
    public string DefaultValue { get; }

    /// <summary>判断给定值是否属于合法取值集合（不区分大小写，零堆分配）。</summary>
    public bool IsAllowedValue(string? value) => TryResolveCanonicalValue(value, out _);

    /// <summary>不区分大小写解析并返回规范取值字符串（零堆分配）。</summary>
    public bool TryResolveCanonicalValue(string? value, out string canonical)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var span = value.AsSpan().Trim();
            for (var i = 0; i < _allowedValues.Length; i++)
            {
                if (span.Equals(_allowedValues[i].AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    canonical = _allowedValues[i];
                    return true;
                }
            }
        }

        canonical = DefaultValue;
        return false;
    }
}

/// <summary>
/// 副本独立攻略预设定义（绑定 8 人优先级顺序、旋转方向偏好与各机制选项预设值）。
/// </summary>
public sealed class EncounterStrategyPreset
{
    /// <summary>标准 8 人小队职能总数。</summary>
    public const int StandardPartySize = 8;

    private static readonly PartyPosition[] DefaultRoleOrder =
    [
        PartyPosition.H1,
        PartyPosition.MT,
        PartyPosition.ST,
        PartyPosition.D1,
        PartyPosition.D2,
        PartyPosition.D3,
        PartyPosition.D4,
        PartyPosition.H2
    ];

    private readonly PartyPosition[] _rolePriorityOrder;
    private readonly Dictionary<string, string> _optionValues;

    /// <summary>构造副本攻略预设。</summary>
    public EncounterStrategyPreset(
        string presetId,
        string displayCode,
        ReadOnlySpan<PartyPosition> rolePriorityOrder = default,
        bool preferClockwise = true,
        IReadOnlyDictionary<string, string>? optionValues = null)
    {
        if (string.IsNullOrWhiteSpace(presetId))
            throw new ArgumentException("PresetId must not be empty.", nameof(presetId));

        PresetId = presetId.Trim();
        DisplayCode = string.IsNullOrWhiteSpace(displayCode) ? PresetId : displayCode.Trim();
        PreferClockwise = preferClockwise;
        _rolePriorityOrder = NormalizeRoleOrder(rolePriorityOrder);

        _optionValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (optionValues is not null)
        {
            foreach (var kv in optionValues)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                    continue;
                _optionValues[kv.Key.Trim()] = kv.Value.Trim();
            }
        }
    }

    /// <summary>预设稳定 ASCII 标识（如 <c>game8</c>、<c>moogle</c>、<c>wild-unified</c>）。</summary>
    public string PresetId { get; }

    /// <summary>预设展示代号（纯 ASCII，如 <c>Game8</c>、<c>Moogle</c>）。</summary>
    public string DisplayCode { get; }

    /// <summary>8 人职能优先级序列（索引 0 为最高优先级，精确覆盖 MT..D4）。</summary>
    public IReadOnlyList<PartyPosition> RolePriorityOrder => _rolePriorityOrder;

    /// <summary>8 人职能优先级序列的零分配只读切片。</summary>
    public ReadOnlySpan<PartyPosition> RolePriorityOrderSpan => _rolePriorityOrder;

    /// <summary>旋转/绕场机制是否偏好顺时针（true = 顺时针，false = 逆时针）。</summary>
    public bool PreferClockwise { get; }

    /// <summary>预设绑定的机制选项键值对（不区分大小写）。</summary>
    public IReadOnlyDictionary<string, string> OptionValues => _optionValues;

    internal static PartyPosition[] CreateDefaultRoleOrderCopy()
    {
        var copy = new PartyPosition[StandardPartySize];
        Array.Copy(DefaultRoleOrder, copy, StandardPartySize);
        return copy;
    }

    private static PartyPosition[] NormalizeRoleOrder(ReadOnlySpan<PartyPosition> input)
    {
        var result = new PartyPosition[StandardPartySize];
        var usedMask = 0;
        var write = 0;

        for (var i = 0; i < input.Length && write < StandardPartySize; i++)
        {
            var pos = input[i];
            if (pos is < PartyPosition.MT or > PartyPosition.D4)
                continue;

            var bit = 1 << ((int)pos - 1);
            if ((usedMask & bit) != 0)
                continue;

            usedMask |= bit;
            result[write++] = pos;
        }

        for (var i = 0; i < DefaultRoleOrder.Length && write < StandardPartySize; i++)
        {
            var pos = DefaultRoleOrder[i];
            var bit = 1 << ((int)pos - 1);
            if ((usedMask & bit) != 0)
                continue;

            usedMask |= bit;
            result[write++] = pos;
        }

        return result;
    }
}

/// <summary>
/// 单个副本的持久化攻略选择（可序列化：记录选中的预设 ID 与细粒度机制选项覆写表）。
/// </summary>
[Serializable]
public sealed class EncounterStrategySelection
{
    /// <summary>选中的攻略预设 ID（空串表示使用副本默认预设）。</summary>
    public string PresetId { get; set; } = string.Empty;

    /// <summary>按机制选项键名覆写的自定义取值（优先级高于预设默认值）。</summary>
    public Dictionary<string, string> OptionOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>规范化字段并确保选项覆写表不区分键大小写。</summary>
    public EncounterStrategySelection Normalize()
    {
        PresetId = string.IsNullOrWhiteSpace(PresetId) ? string.Empty : PresetId.Trim();

        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (OptionOverrides is not null)
        {
            foreach (var kv in OptionOverrides)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                    continue;
                normalized[kv.Key.Trim()] = kv.Value.Trim();
            }
        }

        OptionOverrides = normalized;
        return this;
    }

    /// <summary>深拷贝当前攻略选择。</summary>
    public EncounterStrategySelection Clone()
    {
        var copy = new EncounterStrategySelection
        {
            PresetId = PresetId,
            OptionOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };

        if (OptionOverrides is not null)
        {
            foreach (var kv in OptionOverrides)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    copy.OptionOverrides[kv.Key.Trim()] = kv.Value.Trim();
            }
        }

        return copy.Normalize();
    }
}
