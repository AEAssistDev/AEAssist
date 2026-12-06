using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline;

/// <summary>
/// 数据管道使用的一份职业事实：事件 id、DoT 时长与统计门槛；换职业时新增 `profiles/&lt;job&gt;.json`（`AE4_JOB` 选职业，默认 `brd`）。
/// 只描述读取日志所需的字段，不复制战斗数值表。
/// </summary>
public sealed class JobProfile
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public required string Id { get; init; } // 职业短名，与文件名一致（如 brd）

    public required uint JobId { get; init; } // 游戏职业 id（诗人 23）

    public required JobStatusIds Statuses { get; init; } // 日志中的状态 guid（1_000_000 + 状态 id）

    public required JobActionIds Actions { get; init; } // 日志中的动作 guid（等于动作 id）

    public required JobTiming Timing { get; init; } // 时间口径

    public required JobThresholds Thresholds { get; init; } // 统计门槛

    private static JobProfile? _current;

    /// <summary>当前进程使用的职业；默认 `brd`，可由 `AE4_JOB` 覆盖。</summary>
    public static JobProfile Current => _current ??= Load(
        Environment.GetEnvironmentVariable("AE4_JOB") is { Length: > 0 } job ? job : "brd");

    /// <summary>从输出目录的 `profiles/&lt;id&gt;.json` 读取；缺文件、id 不符或缺节一律抛，不套默认值。</summary>
    public static JobProfile Load(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", $"{id}.json");
        return LoadFromFile(path, id);
    }

    /// <summary>从指定文件路径读取职业档案；若给出 <paramref name="expectedId"/> 则校验 id 一致。</summary>
    public static JobProfile LoadFromFile(string path, string? expectedId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"job profile not found: {path}", path);
        return LoadFromJson(File.ReadAllText(path), expectedId, path);
    }

    /// <summary>从 JSON 文本反序列化职业档案；缺少核心节或 id 不符时抛出 <see cref="InvalidDataException"/>。</summary>
    public static JobProfile LoadFromJson(string json, string? expectedId = null, string? sourceName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var label = sourceName ?? "<json>";
        var profile = JsonSerializer.Deserialize<JobProfile>(json, JsonOptions);
        if (profile is null)
            throw new InvalidDataException($"job profile is empty: {label}");
        if (string.IsNullOrWhiteSpace(profile.Id))
            throw new InvalidDataException($"job profile is missing id: {label}");
        if (!string.IsNullOrWhiteSpace(expectedId)
            && !string.Equals(profile.Id, expectedId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"job profile id mismatch: expected '{expectedId}', got '{profile.Id}'");
        if (profile.Statuses is null || profile.Actions is null || profile.Timing is null || profile.Thresholds is null)
            throw new InvalidDataException($"job profile is missing a section: {label}");
        return profile;
    }
}

/// <summary>状态 guid；支持角色/能力驱动的通用集合与诗人旧具名字段自动派生兼容。</summary>
public sealed class JobStatusIds
{
    private IReadOnlyList<uint>? _dotStatuses;
    private IReadOnlyList<uint>? _selfBuffStatuses;
    private IReadOnlyList<uint>? _partyBuffStatuses;
    private IReadOnlyList<uint>? _diagnosticOnlyStatuses;

    /// <summary>DoT 状态 guid 列表；JSON 未显式提供时从旧具名字段自动派生。</summary>
    public IReadOnlyList<uint> DotStatuses
    {
        get => _dotStatuses ??= CollectNonZero(CausticBiteDot, StormbiteDot);
        init => _dotStatuses = value;
    }

    /// <summary>自身增益状态 guid 列表；JSON 未显式提供时从旧具名字段自动派生。</summary>
    public IReadOnlyList<uint> SelfBuffStatuses
    {
        get => _selfBuffStatuses ??= CollectNonZero(Muse, ArmysPaeon, MagesBallad, RagingStrikes, Potion);
        init => _selfBuffStatuses = value;
    }

    /// <summary>团队增益状态 guid 列表；JSON 未显式提供时从旧具名字段自动派生。</summary>
    public IReadOnlyList<uint> PartyBuffStatuses
    {
        get => _partyBuffStatuses ??= CollectNonZero(RadiantFinale, BattleLitany, Brotherhood);
        init => _partyBuffStatuses = value;
    }

    /// <summary>仅作诊断分类的状态 guid 列表（例如诗人歌曲状态）；JSON 未显式提供时从旧具名字段自动派生。</summary>
    public IReadOnlyList<uint> DiagnosticOnlyStatuses
    {
        get => _diagnosticOnlyStatuses ??= CollectNonZero(ArmysPaeon, MagesBallad);
        init => _diagnosticOnlyStatuses = value;
    }

    public uint Muse { get; init; } // 军神加护（诗人旧具名字段，新职业可省略）

    public uint ArmysPaeon { get; init; } // 军神歌（诗人旧具名字段，新职业可省略）

    public uint MagesBallad { get; init; } // 贤者叙事谣（诗人旧具名字段，新职业可省略）

    public uint RagingStrikes { get; init; } // 猛者强击（诗人旧具名字段，新职业可省略）

    public uint RadiantFinale { get; init; } // 光明神（诗人旧具名字段，新职业可省略）

    public uint BattleLitany { get; init; } // 战斗连祷（诗人旧具名字段，新职业可省略）

    public uint Brotherhood { get; init; } // 义结金兰（诗人旧具名字段，新职业可省略）

    public uint Potion { get; init; } // 强化药（旧具名字段，新职业可省略）

    public uint CausticBiteDot { get; init; } // 烈毒咬 DoT（诗人旧具名字段，新职业可省略）

    public uint StormbiteDot { get; init; } // 狂风蚀箭 DoT（诗人旧具名字段，新职业可省略）

    /// <summary>判断给定日志状态 guid 是否属于本职业的 DoT 状态。</summary>
    public bool IsDot(uint statusGuid) => DotStatuses.Contains(statusGuid);

    private static uint[] CollectNonZero(params uint[] ids)
    {
        var list = new List<uint>(ids.Length);
        foreach (var id in ids)
        {
            if (id != 0 && !list.Contains(id))
                list.Add(id);
        }

        return [.. list];
    }
}

/// <summary>动作 guid；支持通用能力集合与诗人旧具名字段自动派生兼容。</summary>
public sealed class JobActionIds
{
    private IReadOnlyList<uint>? _dotApplyActions;
    private IReadOnlyList<uint>? _dotRefreshActions;
    private IReadOnlyList<uint>? _burstActions;

    /// <summary>施加 DoT 的动作 guid 列表；JSON 未显式提供时从旧具名字段自动派生。</summary>
    public IReadOnlyList<uint> DotApplyActions
    {
        get => _dotApplyActions ??= CollectNonZero(CausticBite, Stormbite);
        init => _dotApplyActions = value;
    }

    /// <summary>刷新 DoT 的动作 guid 列表；JSON 未显式提供时从旧具名字段自动派生。</summary>
    public IReadOnlyList<uint> DotRefreshActions
    {
        get => _dotRefreshActions ??= CollectNonZero(IronJaws);
        init => _dotRefreshActions = value;
    }

    /// <summary>爆发/核心增益动作 guid 列表；未配置时为空列表。</summary>
    public IReadOnlyList<uint> BurstActions
    {
        get => _burstActions ??= [];
        init => _burstActions = value;
    }

    public uint CausticBite { get; init; } // 烈毒咬箭（诗人旧具名字段，新职业可省略）

    public uint Stormbite { get; init; } // 狂风蚀箭（诗人旧具名字段，新职业可省略）

    public uint IronJaws { get; init; } // 伶牙俐齿（诗人旧具名字段，新职业可省略）

    private static uint[] CollectNonZero(params uint[] ids)
    {
        var list = new List<uint>(ids.Length);
        foreach (var id in ids)
        {
            if (id != 0 && !list.Contains(id))
                list.Add(id);
        }

        return [.. list];
    }
}

/// <summary>时间口径（毫秒）。</summary>
public sealed class JobTiming
{
    public long DotDurationMs { get; init; } // DoT 总时长（无 DoT 职业可省略为 0）

    public required long GlobalTickMs { get; init; } // 全局 DoT 跳伤周期

    public required long GcdNominalMs { get; init; } // GCD 名义复唱
}

/// <summary>统计门槛。</summary>
public sealed class JobThresholds
{
    public required long TickToleranceMs { get; init; } // 跳伤相位容差

    public required int MinSamples { get; init; } // 每组最少样本数
}
