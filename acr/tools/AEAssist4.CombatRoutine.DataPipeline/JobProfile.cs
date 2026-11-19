namespace AEAssist4.CombatRoutine.DataPipeline;

/// <summary>
/// 数据管道使用的一份职业事实：事件 id、DoT 时长与统计门槛。
/// 只描述管道读取日志所需的字段，不复制战斗数值表；换职业时新增 `profiles/&lt;job&gt;.json`。
/// </summary>
public sealed class JobProfile
{
    /// <summary>职业短名，与文件名一致（如 `brd`）。</summary>
    public required string Id { get; init; }

    /// <summary>游戏职业 id（诗人 23）。</summary>
    public required uint JobId { get; init; }

    /// <summary>日志中的状态 guid（`1_000_000 + 状态 id`）。</summary>
    public required JobStatusIds Statuses { get; init; }

    /// <summary>日志中的动作 guid（等于动作 id）。</summary>
    public required JobActionIds Actions { get; init; }

    /// <summary>时间口径。</summary>
    public required JobTiming Timing { get; init; }

    /// <summary>统计门槛。</summary>
    public required JobThresholds Thresholds { get; init; }

    private static JobProfile? _current;

    /// <summary>当前进程使用的职业；默认 `brd`，可由 `AE4_JOB` 覆盖。</summary>
    public static JobProfile Current => _current ??= Load(
        Environment.GetEnvironmentVariable("AE4_JOB") is { Length: > 0 } job ? job : "brd");

    /// <summary>从输出目录的 `profiles/&lt;id&gt;.json` 读取。</summary>
    public static JobProfile Load(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", $"{id}.json");
        if (!File.Exists(path))
            throw new FileNotFoundException($"job profile not found: {path}", path);
        var profile = System.Text.Json.JsonSerializer.Deserialize<JobProfile>(
            File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (profile is null)
            throw new InvalidDataException($"job profile is empty: {path}");
        if (!string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"job profile id mismatch: expected '{id}', got '{profile.Id}'");
        if (profile.Statuses is null || profile.Actions is null || profile.Timing is null || profile.Thresholds is null)
            throw new InvalidDataException($"job profile is missing a section: {path}");
        return profile;
    }
}

/// <summary>状态 guid。</summary>
public sealed class JobStatusIds
{
    /// <summary>军神加护。</summary>
    public required uint Muse { get; init; }

    /// <summary>军神歌。</summary>
    public required uint ArmysPaeon { get; init; }

    /// <summary>贤者叙事谣。</summary>
    public required uint MagesBallad { get; init; }

    /// <summary>猛者强击。</summary>
    public required uint RagingStrikes { get; init; }

    /// <summary>光明神。</summary>
    public required uint RadiantFinale { get; init; }

    /// <summary>战斗连祷。</summary>
    public required uint BattleLitany { get; init; }

    /// <summary>义结金兰。</summary>
    public required uint Brotherhood { get; init; }

    /// <summary>强化药。</summary>
    public required uint Potion { get; init; }

    /// <summary>烈毒咬 DoT。</summary>
    public required uint CausticBiteDot { get; init; }

    /// <summary>狂风蚀箭 DoT。</summary>
    public required uint StormbiteDot { get; init; }
}

/// <summary>动作 guid。</summary>
public sealed class JobActionIds
{
    /// <summary>烈毒咬箭。</summary>
    public required uint CausticBite { get; init; }

    /// <summary>狂风蚀箭。</summary>
    public required uint Stormbite { get; init; }

    /// <summary>伶牙俐齿。</summary>
    public required uint IronJaws { get; init; }
}

/// <summary>时间口径。</summary>
public sealed class JobTiming
{
    /// <summary>DoT 总时长。</summary>
    public required long DotDurationMs { get; init; }

    /// <summary>全局 DoT 跳伤周期。</summary>
    public required long GlobalTickMs { get; init; }

    /// <summary>GCD 名义复唱。</summary>
    public required long GcdNominalMs { get; init; }
}

/// <summary>统计门槛。</summary>
public sealed class JobThresholds
{
    /// <summary>跳伤相位容差。</summary>
    public required long TickToleranceMs { get; init; }

    /// <summary>每组最少样本数。</summary>
    public required int MinSamples { get; init; }
}
