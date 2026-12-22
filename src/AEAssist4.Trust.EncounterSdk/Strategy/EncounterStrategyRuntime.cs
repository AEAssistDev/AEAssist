using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 预烘焙副本攻略运行态（不可变，全部热路径查询 O(1) 严格 0 B 堆分配）。
/// </summary>
public sealed class EncounterStrategyRuntime
{
    /// <summary>未声明攻略的普通副本使用的零开销默认攻略运行态。</summary>
    public static EncounterStrategyRuntime Default { get; } = new(
        activePresetId: "default",
        activePresetDisplayCode: "Default",
        rolePriorityOrder: EncounterStrategyPreset.CreateDefaultRoleOrderCopy(),
        preferClockwise: true,
        effectiveOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private readonly PartyPosition[] _rolePriorityOrder;
    private readonly int[] _rankByPosition;
    private readonly Dictionary<string, string> _effectiveOptions;

    internal EncounterStrategyRuntime(
        string activePresetId,
        string activePresetDisplayCode,
        PartyPosition[] rolePriorityOrder,
        bool preferClockwise,
        Dictionary<string, string> effectiveOptions)
    {
        ActivePresetId = activePresetId;
        ActivePresetDisplayCode = activePresetDisplayCode;
        _rolePriorityOrder = rolePriorityOrder;
        PreferClockwise = preferClockwise;
        _effectiveOptions = effectiveOptions;

        _rankByPosition = new int[9];
        Array.Fill(_rankByPosition, 4);
        for (var i = 0; i < _rolePriorityOrder.Length && i < EncounterStrategyPreset.StandardPartySize; i++)
        {
            var idx = (int)_rolePriorityOrder[i];
            if ((uint)idx < (uint)_rankByPosition.Length)
                _rankByPosition[idx] = i;
        }
    }

    /// <summary>当前激活的攻略预设 ID（未声明预设时为 <c>default</c>）。</summary>
    public string ActivePresetId { get; }

    /// <summary>当前激活的攻略预设展示代号（纯 ASCII）。</summary>
    public string ActivePresetDisplayCode { get; }

    /// <summary>预烘焙的 8 人职能优先级序列（索引 0 最高，零分配切片）。</summary>
    public ReadOnlySpan<PartyPosition> RolePriorityOrder => _rolePriorityOrder;

    /// <summary>旋转/绕场机制是否偏好顺时针。</summary>
    public bool PreferClockwise { get; }

    /// <summary>当前生效的全部机制选项键值视图（供 UI 与诊断展示）。</summary>
    public IReadOnlyDictionary<string, string> EffectiveOptions => _effectiveOptions;

    /// <summary>O(1) 零分配查询指定机制选项的当前生效值；未定义时返回 <paramref name="fallback"/>。</summary>
    public string GetOption(string key, string fallback = "")
    {
        if (string.IsNullOrEmpty(key) || _effectiveOptions.Count == 0)
            return fallback;

        return _effectiveOptions.TryGetValue(key, out var value) ? value : fallback;
    }

    /// <summary>O(1) 零分配尝试查询指定机制选项的当前生效值。</summary>
    public bool TryGetOption(string key, out string value)
    {
        if (!string.IsNullOrEmpty(key) && _effectiveOptions.Count > 0 && _effectiveOptions.TryGetValue(key, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>O(1) 零分配判断指定机制选项是否等于目标取值（不区分大小写）。</summary>
    public bool IsOption(string key, string value)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value) || _effectiveOptions.Count == 0)
            return false;

        return _effectiveOptions.TryGetValue(key, out var current)
               && string.Equals(current, value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>O(1) 零分配查询指定队内站位的优先级排名（0 = 最高优先级，7 = 最低；未指定返回 4）。</summary>
    public int GetRoleRank(PartyPosition position)
    {
        var idx = (int)position;
        return (uint)idx < (uint)_rankByPosition.Length ? _rankByPosition[idx] : 4;
    }
}
