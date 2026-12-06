namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个已知的环境事件（伤害、击退、可攻击区间边界、阶段切换），承载契约"环境"一组里"有时间点的那部分"
/// （团队模板相位在 <see cref="PlanPartyProfile"/> 里）。<see cref="Source"/> 是外部时机的来源，
/// 进约束的 <c>Source</c> 字段，也是"这个事件凭什么被知道"的答案，故用 <see cref="PlanFactStamp"/>。
/// </summary>
public struct PlanTimelineEvent
{
    /// <summary>事件种类。</summary>
    public PlanTimelineEventKind Kind;

    /// <summary>发生时刻（战斗毫秒）。</summary>
    public long AtMs;

    /// <summary>作用的对象身份；<see cref="PlanTargetId.None"/> 表示对整个环境生效。</summary>
    public PlanTargetId Subject;

    /// <summary>可攻击区间终点（Kind = TargetableWindow 时有意义）。</summary>
    public long EndMs;

    /// <summary>这个事件读数的来源与置信度。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实事件。</summary>
    public readonly bool IsUsed => Kind != PlanTimelineEventKind.None;
}
