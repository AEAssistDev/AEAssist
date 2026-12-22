using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 副本独立多攻略方案流式注册器接口（供 <see cref="EncounterModule.DeclareStrategies"/> 使用）。
/// </summary>
public interface IEncounterStrategyBuilder
{
    /// <summary>注册一个细粒度机制选项定义（如 <c>nael_lightning</c>、<c>p3_trio</c>）。</summary>
    IEncounterStrategyBuilder AddOption(
        string optionKey,
        string displayKey,
        ReadOnlySpan<string> allowedValues,
        string? defaultValue = null);

    /// <summary>注册一个细粒度机制选项定义（数组重载，方便剧本调用）。</summary>
    IEncounterStrategyBuilder AddOption(
        string optionKey,
        string displayKey,
        string[] allowedValues,
        string? defaultValue = null);

    /// <summary>注册一个攻略预设（绑定 8 人优先级顺序、顺逆时针偏好与选项默认值）。</summary>
    IEncounterStrategyBuilder AddPreset(
        string presetId,
        string displayCode,
        ReadOnlySpan<PartyPosition> rolePriorityOrder = default,
        bool preferClockwise = true,
        IReadOnlyDictionary<string, string>? optionValues = null);

    /// <summary>直接注册已构造的 <see cref="EncounterStrategyPreset"/>。</summary>
    IEncounterStrategyBuilder AddPreset(EncounterStrategyPreset preset);
}

/// <summary>
/// 单个副本声明的不可变多攻略方案目录（管理预设列表、机制选项定义并烘焙 <see cref="EncounterStrategyRuntime"/>）。
/// </summary>
public sealed class EncounterStrategyCatalog
{
    /// <summary>空攻略目录单例（供未声明攻略的普通副本零开销复用）。</summary>
    public static EncounterStrategyCatalog Empty { get; } = new([], []);

    private readonly EncounterStrategyOptionDef[] _options;
    private readonly EncounterStrategyPreset[] _presets;
    private readonly Dictionary<string, EncounterStrategyOptionDef> _optionByKey;
    private readonly Dictionary<string, EncounterStrategyPreset> _presetById;

    internal EncounterStrategyCatalog(
        EncounterStrategyOptionDef[] options,
        EncounterStrategyPreset[] presets)
    {
        _options = options;
        _presets = presets;

        _optionByKey = new Dictionary<string, EncounterStrategyOptionDef>(options.Length, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < options.Length; i++)
            _optionByKey[options[i].OptionKey] = options[i];

        _presetById = new Dictionary<string, EncounterStrategyPreset>(presets.Length, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < presets.Length; i++)
            _presetById[presets[i].PresetId] = presets[i];
    }

    /// <summary>当前副本是否声明了至少一个攻略预设或机制选项。</summary>
    public bool HasStrategies => _presets.Length > 0 || _options.Length > 0;

    /// <summary>全部声明的细粒度机制选项定义。</summary>
    public IReadOnlyList<EncounterStrategyOptionDef> Options => _options;

    /// <summary>全部声明的攻略预设列表。</summary>
    public IReadOnlyList<EncounterStrategyPreset> Presets => _presets;

    /// <summary>默认攻略预设（列表首个预设；未声明预设时返回 null）。</summary>
    public EncounterStrategyPreset? DefaultPreset => _presets.Length > 0 ? _presets[0] : null;

    /// <summary>按预设 ID 查找攻略预设（不区分大小写，零堆分配）。</summary>
    public bool TryGetPreset(string? presetId, out EncounterStrategyPreset preset)
    {
        if (!string.IsNullOrWhiteSpace(presetId) && _presetById.TryGetValue(presetId.Trim(), out var found))
        {
            preset = found;
            return true;
        }

        preset = null!;
        return false;
    }

    /// <summary>按选项键查找机制选项定义（不区分大小写，零堆分配）。</summary>
    public bool TryGetOption(string? optionKey, out EncounterStrategyOptionDef option)
    {
        if (!string.IsNullOrWhiteSpace(optionKey) && _optionByKey.TryGetValue(optionKey.Trim(), out var found))
        {
            option = found;
            return true;
        }

        option = null!;
        return false;
    }

    /// <summary>将用户攻略选择与目录预设/选项合并烘焙为 O(1) 零分配 <see cref="EncounterStrategyRuntime"/>。</summary>
    public EncounterStrategyRuntime CreateRuntime(EncounterStrategySelection? selection = null)
    {
        if (!HasStrategies)
            return EncounterStrategyRuntime.Default;

        EncounterStrategyPreset? activePreset = null;
        if (selection is not null && !string.IsNullOrWhiteSpace(selection.PresetId))
            TryGetPreset(selection.PresetId, out activePreset);

        activePreset ??= DefaultPreset;

        var activePresetId = activePreset?.PresetId ?? "default";
        var activeDisplayCode = activePreset?.DisplayCode ?? "Default";
        var roleOrder = activePreset is not null
            ? activePreset.RolePriorityOrderSpan.ToArray()
            : EncounterStrategyPreset.CreateDefaultRoleOrderCopy();
        var preferClockwise = activePreset?.PreferClockwise ?? true;

        var effectiveOptions = new Dictionary<string, string>(_options.Length, StringComparer.OrdinalIgnoreCase);

        // 1. 填入声明选项的默认值。
        for (var i = 0; i < _options.Length; i++)
            effectiveOptions[_options[i].OptionKey] = _options[i].DefaultValue;

        // 2. 叠加激活预设的选项值（受声明选项 AllowedValues 约束规范化）。
        if (activePreset is not null)
        {
            foreach (var kv in activePreset.OptionValues)
            {
                if (_optionByKey.TryGetValue(kv.Key, out var def))
                {
                    if (def.TryResolveCanonicalValue(kv.Value, out var canonical))
                        effectiveOptions[def.OptionKey] = canonical;
                }
                else
                {
                    effectiveOptions[kv.Key] = kv.Value;
                }
            }
        }

        // 3. 叠加用户显式选项覆写（最高优先级，仍受 AllowedValues 合法性校验）。
        if (selection?.OptionOverrides is not null)
        {
            foreach (var kv in selection.OptionOverrides)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                    continue;

                var key = kv.Key.Trim();
                if (_optionByKey.TryGetValue(key, out var def))
                {
                    if (def.TryResolveCanonicalValue(kv.Value, out var canonical))
                        effectiveOptions[def.OptionKey] = canonical;
                }
                else
                {
                    effectiveOptions[key] = kv.Value.Trim();
                }
            }
        }

        return new EncounterStrategyRuntime(
            activePresetId,
            activeDisplayCode,
            roleOrder,
            preferClockwise,
            effectiveOptions);
    }
}

/// <summary>
/// <see cref="IEncounterStrategyBuilder"/> 的默认内部构建实现（未注册任何项时零分配返回空目录）。
/// </summary>
internal sealed class EncounterStrategyBuilder : IEncounterStrategyBuilder
{
    private List<EncounterStrategyOptionDef>? _options;
    private List<EncounterStrategyPreset>? _presets;

    public IEncounterStrategyBuilder AddOption(
        string optionKey,
        string displayKey,
        ReadOnlySpan<string> allowedValues,
        string? defaultValue = null)
    {
        var def = new EncounterStrategyOptionDef(optionKey, displayKey, allowedValues, defaultValue);
        _options ??= [];

        for (var i = 0; i < _options.Count; i++)
        {
            if (string.Equals(_options[i].OptionKey, def.OptionKey, StringComparison.OrdinalIgnoreCase))
            {
                _options[i] = def;
                return this;
            }
        }

        _options.Add(def);
        return this;
    }

    public IEncounterStrategyBuilder AddOption(
        string optionKey,
        string displayKey,
        string[] allowedValues,
        string? defaultValue = null) =>
        AddOption(optionKey, displayKey, allowedValues.AsSpan(), defaultValue);

    public IEncounterStrategyBuilder AddPreset(
        string presetId,
        string displayCode,
        ReadOnlySpan<PartyPosition> rolePriorityOrder = default,
        bool preferClockwise = true,
        IReadOnlyDictionary<string, string>? optionValues = null) =>
        AddPreset(new EncounterStrategyPreset(presetId, displayCode, rolePriorityOrder, preferClockwise, optionValues));

    public IEncounterStrategyBuilder AddPreset(EncounterStrategyPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        _presets ??= [];

        for (var i = 0; i < _presets.Count; i++)
        {
            if (string.Equals(_presets[i].PresetId, preset.PresetId, StringComparison.OrdinalIgnoreCase))
            {
                _presets[i] = preset;
                return this;
            }
        }

        _presets.Add(preset);
        return this;
    }

    public EncounterStrategyCatalog Build()
    {
        if ((_options is null || _options.Count == 0) && (_presets is null || _presets.Count == 0))
            return EncounterStrategyCatalog.Empty;

        return new EncounterStrategyCatalog(
            _options is { Count: > 0 } ? _options.ToArray() : [],
            _presets is { Count: > 0 } ? _presets.ToArray() : []);
    }
}
