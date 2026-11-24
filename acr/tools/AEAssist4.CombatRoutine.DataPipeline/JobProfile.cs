namespace AEAssist4.CombatRoutine.DataPipeline;

/// <summary>
/// 数据管道使用的一份职业事实：事件 id、DoT 时长与统计门槛；换职业时新增 `profiles/&lt;job&gt;.json`（`AE4_JOB` 选职业，默认 `brd`）。
/// 只描述读取日志所需的字段，不复制战斗数值表。
/// </summary>
public sealed class JobProfile
{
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
    public required uint Muse { get; init; } // 军神加护

    public required uint ArmysPaeon { get; init; } // 军神歌

    public required uint MagesBallad { get; init; } // 贤者叙事谣

    public required uint RagingStrikes { get; init; } // 猛者强击

    public required uint RadiantFinale { get; init; } // 光明神

    public required uint BattleLitany { get; init; } // 战斗连祷

    public required uint Brotherhood { get; init; } // 义结金兰

    public required uint Potion { get; init; } // 强化药

    public required uint CausticBiteDot { get; init; } // 烈毒咬 DoT

    public required uint StormbiteDot { get; init; } // 狂风蚀箭 DoT
}

/// <summary>动作 guid。</summary>
public sealed class JobActionIds
{
    public required uint CausticBite { get; init; } // 烈毒咬箭

    public required uint Stormbite { get; init; } // 狂风蚀箭

    public required uint IronJaws { get; init; } // 伶牙俐齿
}

/// <summary>时间口径（毫秒）。</summary>
public sealed class JobTiming
{
    public required long DotDurationMs { get; init; } // DoT 总时长

    public required long GlobalTickMs { get; init; } // 全局 DoT 跳伤周期

    public required long GcdNominalMs { get; init; } // GCD 名义复唱
}

/// <summary>统计门槛。</summary>
public sealed class JobThresholds
{
    public required long TickToleranceMs { get; init; } // 跳伤相位容差

    public required int MinSamples { get; init; } // 每组最少样本数
}
