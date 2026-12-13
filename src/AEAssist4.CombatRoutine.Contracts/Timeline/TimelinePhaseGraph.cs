using System.Globalization;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>阶段触发器种类：覆盖时间、血量、读条、效果、生成、可选中切换、台词、变量与逻辑组合。</summary>
public enum TimelinePhaseTriggerKind : byte
{
    /// <summary>相对当前阶段已流逝时间（或绝对时刻）触发。</summary>
    Time = 0,

    /// <summary>实体血量低于指定百分比时触发。</summary>
    HpBelow = 1,

    /// <summary>技能开始读条时触发。</summary>
    AbilityCast = 2,

    /// <summary>技能产生效果判定时触发。</summary>
    ActionEffect = 3,

    /// <summary>指定实体生成时触发。</summary>
    ActorSpawn = 4,

    /// <summary>实体可选中状态发生边沿切换时触发。</summary>
    TargetableChanged = 5,

    /// <summary>台词文本出现时触发。</summary>
    VoiceLine = 6,

    /// <summary>时间轴变量匹配指定值时触发。</summary>
    Variable = 7,

    /// <summary>任一子触发器成立即触发。</summary>
    Any = 8,

    /// <summary>所有子触发器同时成立才触发。</summary>
    All = 9,
}

/// <summary>
/// 不可变的阶段触发器值树：支持单一原子触发条件以及 <see cref="TimelinePhaseTriggerKind.Any"/> / <see cref="TimelinePhaseTriggerKind.All"/> 组合。
/// </summary>
public sealed record TimelinePhaseTrigger
{
    private TimelinePhaseTrigger() { }

    /// <summary>触发器种类。</summary>
    public TimelinePhaseTriggerKind Kind { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.Time"/> 使用的时间偏移（毫秒）。</summary>
    public long AtMs { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.HpBelow"/> 使用的血量阈值百分比（(0, 100]）。</summary>
    public float HpPercent { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.AbilityCast"/> / <see cref="TimelinePhaseTriggerKind.ActionEffect"/> 使用的技能 ID。</summary>
    public uint ActionId { get; private init; }

    /// <summary>
    /// 读条/效果触发器要求第几次出现（从进入当前阶段起计数，1 表示任意一次）。仅
    /// <see cref="TimelinePhaseTriggerKind.AbilityCast"/> 与 <see cref="TimelinePhaseTriggerKind.ActionEffect"/> 使用。
    /// </summary>
    public int Occurrence { get; private init; } = 1;

    /// <summary><see cref="TimelinePhaseTriggerKind.ActorSpawn"/> 使用的实体名称 ID。</summary>
    public uint NameId { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.VoiceLine"/> 使用的台词片段。</summary>
    public string? Text { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.Variable"/> 使用的变量名。</summary>
    public string? VariableName { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.Variable"/> 使用的目标值文本。</summary>
    public string? VariableValue { get; private init; }

    /// <summary>可选过滤：实体 DataId。</summary>
    public uint? EntityDataId { get; private init; }

    /// <summary>可选过滤：实体 BNpcNameId。</summary>
    public uint? BnpcNameId { get; private init; }

    /// <summary><see cref="TimelinePhaseTriggerKind.TargetableChanged"/> 目标可选中期望状态。</summary>
    public bool Targetable { get; private init; }

    /// <summary>组合触发器的子条件列表；叶子触发器为空。</summary>
    public IReadOnlyList<TimelinePhaseTrigger> Children { get; private init; } = [];

    /// <summary>是否只依赖纯时间即可在离线展开中自解析。</summary>
    public bool IsSelfResolving => Kind == TimelinePhaseTriggerKind.Time;

    /// <summary>构造时间触发器。</summary>
    public static TimelinePhaseTrigger Time(long atMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(atMs);
        return new() { Kind = TimelinePhaseTriggerKind.Time, AtMs = atMs };
    }

    /// <summary>构造血量跌破触发器。</summary>
    public static TimelinePhaseTrigger HpBelow(float hpPercent, uint? entityDataId = null, uint? bnpcNameId = null)
    {
        if (!(hpPercent > 0f && hpPercent <= 100f))
            throw new ArgumentOutOfRangeException(nameof(hpPercent), hpPercent, "HpPercent must be in (0, 100].");
        return new()
        {
            Kind = TimelinePhaseTriggerKind.HpBelow,
            HpPercent = hpPercent,
            EntityDataId = entityDataId,
            BnpcNameId = bnpcNameId,
        };
    }

    /// <summary>构造读条触发器。</summary>
    /// <param name="actionId">技能 ID。</param>
    /// <param name="entityDataId">可选：施法者的 DataId。</param>
    /// <param name="bnpcNameId">可选：施法者的 BNpcNameId。</param>
    /// <param name="occurrence">要求第几次读条出现（进入阶段起计数，1 表示任意一次）。</param>
    public static TimelinePhaseTrigger AbilityCast(uint actionId, uint? entityDataId = null, uint? bnpcNameId = null, int occurrence = 1)
    {
        if (actionId == 0)
            throw new ArgumentOutOfRangeException(nameof(actionId), actionId, "ActionId must be non-zero.");
        return new()
        {
            Kind = TimelinePhaseTriggerKind.AbilityCast,
            ActionId = actionId,
            EntityDataId = entityDataId,
            BnpcNameId = bnpcNameId,
            Occurrence = ValidateOccurrence(occurrence),
        };
    }

    /// <summary>构造效果判定触发器。</summary>
    /// <param name="actionId">技能 ID。</param>
    /// <param name="entityDataId">可选：施法者的 DataId。</param>
    /// <param name="bnpcNameId">可选：施法者的 BNpcNameId。</param>
    /// <param name="occurrence">要求第几次效果判定出现（进入阶段起计数，1 表示任意一次）。</param>
    public static TimelinePhaseTrigger ActionEffect(uint actionId, uint? entityDataId = null, uint? bnpcNameId = null, int occurrence = 1)
    {
        if (actionId == 0)
            throw new ArgumentOutOfRangeException(nameof(actionId), actionId, "ActionId must be non-zero.");
        return new()
        {
            Kind = TimelinePhaseTriggerKind.ActionEffect,
            ActionId = actionId,
            EntityDataId = entityDataId,
            BnpcNameId = bnpcNameId,
            Occurrence = ValidateOccurrence(occurrence),
        };
    }

    /// <summary>触发器的 occurrence 上限：超过该值的“第 N 次”多半是规格写错。</summary>
    public const int MaxOccurrence = 64;

    private static int ValidateOccurrence(int occurrence)
    {
        if (occurrence is < 1 or > MaxOccurrence)
            throw new ArgumentOutOfRangeException(nameof(occurrence), occurrence, "Occurrence must be in [1, 64].");
        return occurrence;
    }

    /// <summary>构造实体生成触发器。</summary>
    public static TimelinePhaseTrigger ActorSpawn(uint nameId, uint? entityDataId = null)
    {
        if (nameId == 0 && entityDataId is null or 0)
            throw new ArgumentException("ActorSpawn requires nameId or entityDataId.");
        return new()
        {
            Kind = TimelinePhaseTriggerKind.ActorSpawn,
            NameId = nameId,
            EntityDataId = entityDataId,
        };
    }

    /// <summary>构造可选中状态变化触发器。</summary>
    public static TimelinePhaseTrigger TargetableChanged(bool targetable, uint? entityDataId = null, uint? bnpcNameId = null) =>
        new()
        {
            Kind = TimelinePhaseTriggerKind.TargetableChanged,
            Targetable = targetable,
            EntityDataId = entityDataId,
            BnpcNameId = bnpcNameId,
        };

    /// <summary>构造台词触发器。</summary>
    public static TimelinePhaseTrigger VoiceLine(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new() { Kind = TimelinePhaseTriggerKind.VoiceLine, Text = text };
    }

    /// <summary>构造变量匹配触发器。</summary>
    public static TimelinePhaseTrigger Variable(string variableName, string? variableValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variableName);
        return new()
        {
            Kind = TimelinePhaseTriggerKind.Variable,
            VariableName = variableName,
            VariableValue = variableValue,
        };
    }

    /// <summary>构造任一成立即触发的组合触发器。</summary>
    public static TimelinePhaseTrigger Any(IReadOnlyList<TimelinePhaseTrigger> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        if (children.Count == 0)
            throw new ArgumentException("Any trigger requires at least one child.", nameof(children));
        return new() { Kind = TimelinePhaseTriggerKind.Any, Children = children.ToArray() };
    }

    /// <summary>构造全部成立才触发的组合触发器。</summary>
    public static TimelinePhaseTrigger All(IReadOnlyList<TimelinePhaseTrigger> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        if (children.Count == 0)
            throw new ArgumentException("All trigger requires at least one child.", nameof(children));
        return new() { Kind = TimelinePhaseTriggerKind.All, Children = children.ToArray() };
    }

    /// <summary>生成确定性的摘要文本（用于日志与哈希规范化）。</summary>
    public string Describe() => Kind switch
    {
        TimelinePhaseTriggerKind.Time => string.Create(CultureInfo.InvariantCulture, $"time {AtMs}ms"),
        TimelinePhaseTriggerKind.HpBelow => string.Create(CultureInfo.InvariantCulture, $"hp<{HpPercent:0.##}%"),
        TimelinePhaseTriggerKind.AbilityCast => string.Create(CultureInfo.InvariantCulture, $"cast {ActionId}x{Occurrence}"),
        TimelinePhaseTriggerKind.ActionEffect => string.Create(CultureInfo.InvariantCulture, $"effect {ActionId}x{Occurrence}"),
        TimelinePhaseTriggerKind.ActorSpawn => string.Create(CultureInfo.InvariantCulture, $"spawn {NameId}/{EntityDataId ?? 0}"),
        TimelinePhaseTriggerKind.TargetableChanged => string.Create(CultureInfo.InvariantCulture, $"targetable={Targetable}"),
        TimelinePhaseTriggerKind.VoiceLine => $"line \"{Text}\"",
        TimelinePhaseTriggerKind.Variable => $"var {VariableName}={VariableValue}",
        TimelinePhaseTriggerKind.Any => $"any({string.Join(",", Children.Select(c => c.Describe()))})",
        TimelinePhaseTriggerKind.All => $"all({string.Join(",", Children.Select(c => c.Describe()))})",
        _ => string.Create(CultureInfo.InvariantCulture, $"unknown({(byte)Kind})"),
    };
}

/// <summary>阶段转移边：当 <see cref="Trigger"/> 成立时跳转到 <see cref="TargetPhaseId"/>；按优先级降序竞争。</summary>
public sealed record TimelinePhaseTransition(
    string TargetPhaseId,
    TimelinePhaseTrigger Trigger,
    int Priority = 0)
{
    /// <summary>备用锚点恢复时，目标阶段已经流逝的毫秒数。</summary>
    public long EntryOffsetMs { get; init; }
}

/// <summary>阶段内时钟校准点：在期望偏移窗口内匹配触发器后，把阶段流逝时钟校准到 <see cref="ExpectedOffsetMs"/>。</summary>
public sealed record TimelinePhaseSyncPoint(
    long ExpectedOffsetMs,
    long WindowBeforeMs,
    long WindowAfterMs,
    TimelinePhaseTrigger Trigger);

/// <summary>阶段内相对时间偏移窗口脚本。</summary>
public readonly record struct TimelinePhaseScript(
    long OffsetMs,
    long DurationMs,
    TimelineWindowFlags Window,
    string? TargetId = null)
{
    /// <summary>校验单条窗口脚本的偏移、时长与标志有效性。</summary>
    public void Validate(string phaseId)
    {
        if (OffsetMs < 0)
            throw new InvalidOperationException($"Phase '{phaseId}' script offset {OffsetMs}ms must be >= 0.");
        if (DurationMs <= 0)
            throw new InvalidOperationException($"Phase '{phaseId}' script duration {DurationMs}ms must be > 0.");
        if (Window == TimelineWindowFlags.None)
            throw new InvalidOperationException($"Phase '{phaseId}' script must specify at least one window flag.");
    }
}

/// <summary>阶段图中的单个阶段节点：包含入口触发、相对窗口、机制事件、转移边与时钟校准点。</summary>
public sealed record TimelinePhase
{
    /// <summary>构造一个阶段节点；所有集合都会被复制为不可变副本。</summary>
    public TimelinePhase(
        string id,
        string? name,
        TimelinePhaseTrigger? entryTrigger,
        IReadOnlyList<TimelinePhaseScript> windows,
        IReadOnlyList<TimelineEncounterEvent> events,
        IReadOnlyList<TimelinePhaseTransition> transitions,
        IReadOnlyList<TimelinePhaseSyncPoint> syncPoints,
        bool reentrant = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(syncPoints);

        Id = id;
        Name = name;
        EntryTrigger = entryTrigger;
        Windows = windows.ToArray();
        Events = events.ToArray();
        Transitions = transitions.ToArray();
        SyncPoints = syncPoints.ToArray();
        Reentrant = reentrant;

        for (var index = 0; index < Windows.Count; index++)
            Windows[index].Validate(id);
    }

    /// <summary>阶段唯一 ID。</summary>
    public string Id { get; }

    /// <summary>可选显示名。</summary>
    public string? Name { get; }

    /// <summary>可选入口触发器（离线展开或默认起算点）。</summary>
    public TimelinePhaseTrigger? EntryTrigger { get; }

    /// <summary>阶段内相对窗口列表。</summary>
    public IReadOnlyList<TimelinePhaseScript> Windows { get; }

    /// <summary>阶段内机制事件列表。</summary>
    public IReadOnlyList<TimelineEncounterEvent> Events { get; }

    /// <summary>从本阶段出发的转移边列表。</summary>
    public IReadOnlyList<TimelinePhaseTransition> Transitions { get; }

    /// <summary>本阶段内的时钟同步校准点列表。</summary>
    public IReadOnlyList<TimelinePhaseSyncPoint> SyncPoints { get; }

    /// <summary>是否允许从同一阶段或已访问阶段再次进入。</summary>
    public bool Reentrant { get; }
}

/// <summary>
/// 副本阶段图：声明初始阶段与阶段集合，并确保初始阶段和所有转移目标都存在且阶段 ID 唯一。
/// </summary>
public sealed record TimelinePhaseGraph
{
    /// <summary>构造并校验阶段图。</summary>
    public TimelinePhaseGraph(string initialPhaseId, IReadOnlyList<TimelinePhase> phases)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(initialPhaseId);
        ArgumentNullException.ThrowIfNull(phases);

        var copy = phases.ToArray();
        var knownIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < copy.Length; index++)
        {
            var phase = copy[index] ?? throw new ArgumentNullException(nameof(phases));
            if (!knownIds.Add(phase.Id))
                throw new ArgumentException($"Duplicate phase id '{phase.Id}'.", nameof(phases));
        }

        if (!knownIds.Contains(initialPhaseId))
            throw new ArgumentException($"InitialPhaseId '{initialPhaseId}' does not exist in phases.", nameof(initialPhaseId));

        for (var index = 0; index < copy.Length; index++)
        {
            var phase = copy[index];
            for (var t = 0; t < phase.Transitions.Count; t++)
            {
                var transition = phase.Transitions[t];
                if (!knownIds.Contains(transition.TargetPhaseId))
                {
                    throw new ArgumentException(
                        $"Phase '{phase.Id}' transition target '{transition.TargetPhaseId}' does not exist.",
                        nameof(phases));
                }
            }
        }

        InitialPhaseId = initialPhaseId;
        Phases = copy;
    }

    /// <summary>开场初始阶段 ID。</summary>
    public string InitialPhaseId { get; }

    /// <summary>阶段集合（按声明顺序）。</summary>
    public IReadOnlyList<TimelinePhase> Phases { get; }

    /// <summary>是否包含不能仅靠绝对时间自解析的非时间触发或动态转移。</summary>
    public bool NeedsResolution
    {
        get
        {
            for (var index = 0; index < Phases.Count; index++)
            {
                var phase = Phases[index];
                if (phase.EntryTrigger is { IsSelfResolving: false })
                    return true;
                for (var t = 0; t < phase.Transitions.Count; t++)
                {
                    if (!phase.Transitions[t].Trigger.IsSelfResolving)
                        return true;
                }
            }

            return false;
        }
    }
}
