namespace AEAssist4.Simulation;

/// <summary>
/// 一个阶段的**起点由什么触发**。
///
/// <para>
/// 现有 <see cref="FightSegment"/> 只能表达"绝对第几毫秒打不了"。那对内测通过的回合制时间轴够用，
/// 但对**阶段由血量推进**的副本根本不够：同一个"阶段 2 的 8 000 ms 不可选中"，在打得快的队伍里
/// 落在第 180 秒，在打得慢的队伍里落在第 260 秒。写死绝对时刻等于把一场战斗钉死在一个 DPS 上。
/// </para>
/// <para>
/// 五种类别按"离证据多近"排：<see cref="Time"/> 最硬（日志里能直接读到），
/// <see cref="HpBelow"/> 次之（需要血量曲线），后三种需要事件对齐（读条 / 刷怪 / 台词），
/// **最容易被日志漏掉**——所以它们都必须能在解析时被显式标成"待人工校正"，
/// 而不是悄悄退化成 <see cref="Time"/>。
/// </para>
/// </summary>
public enum FightPhaseTriggerKind : byte
{
    /// <summary>绝对时刻：<c>atMs</c> 毫秒进入本阶段。日志里的剧本轴几乎都是这一类。</summary>
    Time = 0,

    /// <summary>目标血量跌破某个百分比时进入本阶段（血量轴的核心）。</summary>
    HpBelow = 1,

    /// <summary>某个技能开始读条时进入本阶段。</summary>
    AbilityCast = 2,

    /// <summary>某个 nameId 的实体创建时进入本阶段（刷小怪）。</summary>
    ActorSpawn = 3,

    /// <summary>某句台词出现时进入本阶段（演出字幕；国服文本随版本变，最不稳）。</summary>
    VoiceLine = 4,
}

/// <summary>
/// 阶段起点的一个触发条件。**只有一类字段对一种 <see cref="Kind"/> 有意义**，其余保持默认值；
/// 用工厂方法构造可以避免"填错字段但看起来像填了"。
/// </summary>
public readonly record struct FightPhaseTrigger
{
    /// <summary>是哪一类触发。</summary>
    public FightPhaseTriggerKind Kind { get; private init; }

    /// <summary><see cref="FightPhaseTriggerKind.Time"/> 用的绝对毫秒。</summary>
    public long AtMs { get; private init; }

    /// <summary><see cref="FightPhaseTriggerKind.HpBelow"/> 用的血量百分比（0~100）。</summary>
    public float HpPercent { get; private init; }

    /// <summary><see cref="FightPhaseTriggerKind.AbilityCast"/> 用的技能 id。</summary>
    public uint ActionId { get; private init; }

    /// <summary><see cref="FightPhaseTriggerKind.ActorSpawn"/> 用的实体 nameId。</summary>
    public uint NameId { get; private init; }

    /// <summary><see cref="FightPhaseTriggerKind.VoiceLine"/> 用的台词片段。</summary>
    public string? Text { get; private init; }

    /// <summary>绝对时刻触发。</summary>
    /// <param name="atMs">进入本阶段的毫秒（模拟时间轴）。</param>
    public static FightPhaseTrigger Time(long atMs) => new() { Kind = FightPhaseTriggerKind.Time, AtMs = atMs };

    /// <summary>血量跌破触发。</summary>
    /// <param name="hpPercent">血量百分比（0~100，不含 0）。</param>
    public static FightPhaseTrigger HpBelow(float hpPercent)
    {
        if (!(hpPercent > 0f && hpPercent <= 100f))
            throw new ArgumentOutOfRangeException(nameof(hpPercent), hpPercent, "血量百分比必须在 (0, 100] 之间。");
        return new FightPhaseTrigger { Kind = FightPhaseTriggerKind.HpBelow, HpPercent = hpPercent };
    }

    /// <summary>读条触发。</summary>
    /// <param name="actionId">开始读条的那个技能 id。</param>
    public static FightPhaseTrigger AbilityCast(uint actionId) =>
        new() { Kind = FightPhaseTriggerKind.AbilityCast, ActionId = actionId };

    /// <summary>刷怪触发。</summary>
    /// <param name="nameId">被创建的实体 nameId。</param>
    public static FightPhaseTrigger ActorSpawn(uint nameId) =>
        new() { Kind = FightPhaseTriggerKind.ActorSpawn, NameId = nameId };

    /// <summary>台词触发。</summary>
    /// <param name="text">台词片段（大小写不敏感的子串匹配由调用方做）。</param>
    public static FightPhaseTrigger VoiceLine(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new FightPhaseTrigger { Kind = FightPhaseTriggerKind.VoiceLine, Text = text };
    }

    /// <summary>
    /// 这一类触发**能不能只靠剧本时间轴解析**。
    ///
    /// <para>
    /// 只有 <see cref="FightPhaseTriggerKind.Time"/> 是"打了日志就能读出来"的。
    /// 其余四类必须带一份外部解析结果（血量曲线 / 事件对齐），
    /// 否则 <see cref="FightPhaseExpansion"/> 会拒绝对这张图求值——**它不猜**。
    /// </para>
    /// </summary>
    public bool IsSelfResolving => Kind == FightPhaseTriggerKind.Time;

    /// <summary>一行摘要（日志与报告共用）。</summary>
    public string Describe() => Kind switch
    {
        FightPhaseTriggerKind.Time => $"time {AtMs}ms",
        FightPhaseTriggerKind.HpBelow => $"hp<{HpPercent:0.##}%",
        FightPhaseTriggerKind.AbilityCast => $"cast {ActionId}",
        FightPhaseTriggerKind.ActorSpawn => $"spawn {NameId}",
        FightPhaseTriggerKind.VoiceLine => $"line \"{Text}\"",
        _ => $"unknown({(byte)Kind})",
    };
}

/// <summary>
/// 一个阶段里的一条脚本：**相对该阶段起点**的偏移与时长。
///
/// <para>
/// 用户原话："这种血量轴的不可选中/刷新小怪等的时间是一个相对某阶段开始的时间偏移"。
/// 所以这里存的是偏移，不是绝对时刻——同一个阶段图能同时服务打得快与打得慢的两份日志，
/// 因为"阶段开始"这个锚点本身就随 DPS 移动。
/// </para>
/// </summary>
/// <param name="OffsetMs">相对阶段起点的偏移（&gt;= 0）。</param>
/// <param name="DurationMs">持续时长（&gt; 0）。</param>
/// <param name="Window">这段时间里"打不了"的种类。</param>
/// <param name="TargetId">作用于哪个目标（时间轴里 focus 目标的 id）；null = 全局。</param>
public readonly record struct FightPhaseScript(
    long OffsetMs,
    long DurationMs,
    FightWindow Window,
    string? TargetId = null)
{
    /// <summary>展开成绝对段所需的校验：偏移非负、时长为正、窗口非空。</summary>
    public void Validate(string phaseName)
    {
        if (OffsetMs < 0)
            throw new InvalidOperationException($"阶段 '{phaseName}' 的脚本偏移是 {OffsetMs}ms，必须 >= 0。");
        if (DurationMs <= 0)
            throw new InvalidOperationException($"阶段 '{phaseName}' 的脚本时长是 {DurationMs}ms，必须 > 0。");
        if (Window == FightWindow.None)
            throw new InvalidOperationException($"阶段 '{phaseName}' 的脚本没有声明任何打不了的类型。");
    }
}

/// <summary>
/// 阶段图里的一个阶段：一个触发条件 + 若干条**相对**脚本。
/// </summary>
/// <param name="Name">阶段名（阶段图内唯一；解析表按它给绝对起点）。</param>
/// <param name="Trigger">起点触发条件。</param>
/// <param name="Scripts">相对脚本。</param>
public sealed class FightPhase(string name, FightPhaseTrigger trigger, IReadOnlyList<FightPhaseScript> scripts)
{
    /// <summary>阶段名（阶段图内唯一）。</summary>
    public string Name { get; } = !string.IsNullOrWhiteSpace(name)
        ? name
        : throw new ArgumentException("阶段名不能为空。", nameof(name));

    /// <summary>起点触发条件。</summary>
    public FightPhaseTrigger Trigger { get; } = trigger;

    /// <summary>相对脚本（构造时复制，调用方之后改自己的列表不影响这里）。</summary>
    public IReadOnlyList<FightPhaseScript> Scripts { get; } = scripts is null
        ? throw new ArgumentNullException(nameof(scripts))
        : [.. scripts];

    /// <summary>一行摘要（日志与报告共用）。</summary>
    public string Describe() => $"{Name} @ {Trigger.Describe()} ({Scripts.Count} script(s))";
}

/// <summary>
/// **阶段图**：一串按起点排序的阶段，每个阶段带一组相对脚本。
///
/// <para>
/// 它存在的唯一理由是让"血量轴"这种形态**第一次可以被写下来**。在此之前，
/// <see cref="FightSchedule"/> 只有绝对 <c>StartMs/EndMs</c>，而用户指出的那种副本
/// （阶段由血量推进、阶段内机制是相对偏移）在仓里**没有任何语言可以表达**——
/// 这不是"判定它不是血量轴"，是"从没表达过"。
/// </para>
/// <para>
/// 注意它与 <see cref="FightSchedule"/> 的分工：阶段图是**输入**，展开后的
/// <see cref="FightSegment"/> 才是世界与策略共用的那份时间轴。两者不合并——
/// 世界只认绝对段，而阶段图只对"写轴的人"有意义。
/// </para>
/// </summary>
public sealed class FightPhaseGraph
{
    private readonly FightPhase[] _phases;

    /// <summary>按声明顺序保存阶段（展开时按解析出的绝对起点重新排序）。</summary>
    /// <param name="phases">阶段列表。</param>
    public FightPhaseGraph(IReadOnlyList<FightPhase> phases)
    {
        ArgumentNullException.ThrowIfNull(phases);
        _phases = [.. phases];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var phase in _phases)
        {
            if (!seen.Add(phase.Name))
                throw new ArgumentException($"阶段名 '{phase.Name}' 重复。", nameof(phases));
            foreach (var script in phase.Scripts)
                script.Validate(phase.Name);
        }
    }

    /// <summary>阶段表（声明顺序）。</summary>
    public IReadOnlyList<FightPhase> Phases => _phases;

    /// <summary>
    /// 有没有**不能只靠剧本时间轴解析**的触发（血量 / 读条 / 刷怪 / 台词）。
    ///
    /// <para>
    /// 它是"这份图必须配一份外部解析结果才能求值"的**可查询事实**，不是异常：
    /// 数据管道用它决定要不要输出"待人工校正"清单。
    /// </para>
    /// </summary>
    public bool NeedsResolution
    {
        get
        {
            foreach (var phase in _phases)
            {
                if (!phase.Trigger.IsSelfResolving)
                    return true;
            }

            return false;
        }
    }

    /// <summary>一行摘要（日志与报告共用）。</summary>
    public string Describe()
    {
        if (_phases.Length == 0)
            return "no phases";
        var parts = new string[_phases.Length];
        for (var index = 0; index < _phases.Length; index++)
            parts[index] = _phases[index].Describe();
        return string.Join("; ", parts);
    }
}
