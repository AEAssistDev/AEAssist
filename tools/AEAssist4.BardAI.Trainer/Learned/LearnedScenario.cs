using System.Globalization;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 一场学习训练场景（纯值）：世界真相（目标、黑名单、Forbidden 段、战斗长度）与策略可见的截断视图分开给出。
/// <see cref="ToTimelineSchedule"/> 是世界用的完整真相；<see cref="VisibleForbiddenSegments"/> 只给策略看到
/// `KnownHorizonMs` 之前开始的段（H4 的 permitUntil 随机截断）。<see cref="WindowStartOffsetMs"/> 只作用于
/// 非 fallback 的窗口起点（H4）；<see cref="FallbackBurstStartsMs"/> 固定为 k·120 s（H5），两者都由消费方（训练器）放置，生成器不改时间轴本身。
/// </summary>
/// <param name="Seed">生成它的种子。</param>
/// <param name="LengthMs">战斗总长（毫秒）。</param>
/// <param name="UsesFallbackAxis">true = 策略不拿到时间轴（无轴 fallback，H5）；世界仍按本场景的目标与窗口运行。</param>
/// <param name="WindowStartOffsetMs">窗口起点偏移（H4，±10 s）；消费方加在窗口起点上。</param>
/// <param name="KnownHorizonMs">策略已知时间轴的截止时刻（permitUntil 随机截断点）；等于 LengthMs 表示完整已知。</param>
/// <param name="Targets">目标表（主目标 DataId 1 在前，小怪 DataId 2 可选）。</param>
/// <param name="DotBlacklistDataIds">DoT 黑名单（DataId 列表）。</param>
/// <param name="ForbiddenSegments">Forbidden 段（半开区间，升序、互不重叠）。</param>
/// <param name="FallbackBurstStartsMs">fallback 场景的爆发起点列表（固定 k·120 s，不加窗口偏移）；非 fallback 为空。</param>
public sealed record LearnedScenario(
    ulong Seed,
    long LengthMs,
    bool UsesFallbackAxis,
    long WindowStartOffsetMs,
    long KnownHorizonMs,
    IReadOnlyList<LearnedScenarioTarget> Targets,
    IReadOnlyList<uint> DotBlacklistDataIds,
    IReadOnlyList<(long StartMs, long EndMs)> ForbiddenSegments,
    IReadOnlyList<long> FallbackBurstStartsMs)
{
    /// <summary>策略可见的 Forbidden 段：起点早于 <see cref="KnownHorizonMs"/> 的段（整段保留，不裁剪）。</summary>
    public IReadOnlyList<(long StartMs, long EndMs)> VisibleForbiddenSegments()
    {
        var visible = new List<(long StartMs, long EndMs)>(ForbiddenSegments.Count);
        foreach (var segment in ForbiddenSegments)
        {
            if (segment.StartMs < KnownHorizonMs)
                visible.Add(segment);
        }

        return visible;
    }

    /// <summary>世界用的完整时间轴：目标（全部 Focus）、黑名单、Forbidden 段（映射为 Forbidden 爆发时段）；无全局窗口。</summary>
    public TimelineSchedule ToTimelineSchedule()
    {
        var targets = new List<TimelineTarget>(Targets.Count);
        foreach (var target in Targets)
        {
            targets.Add(new TimelineTarget(
                target.Id,
                target.DataId,
                TimelineTargetRole.Focus,
                target.SpawnMs,
                target.DespawnMs,
                target.Targetable));
        }

        var blacklist = new List<TimelineDotBlacklistEntry>(DotBlacklistDataIds.Count);
        foreach (var dataId in DotBlacklistDataIds)
            blacklist.Add(new TimelineDotBlacklistEntry(dataId));

        var bursts = new List<TimelineBurstWindow>(ForbiddenSegments.Count);
        foreach (var segment in ForbiddenSegments)
            bursts.Add(new TimelineBurstWindow(segment.StartMs, segment.EndMs, TimelineBurstMode.Forbidden));

        return new TimelineSchedule(LengthMs, [], blacklist, targets, bursts);
    }

    /// <summary>由 <see cref="ToTimelineSchedule"/> 构建的战斗窗口/目标视图（可直接 `SimulatedCombatWorld.SetSchedule`）。</summary>
    public FightSchedule ToFightSchedule() => new(ToTimelineSchedule());

    /// <summary>去掉 seed 的形状串：用于判断"两个种子是否生成了不同场景"。</summary>
    public string ShapeString()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("len=").Append(LengthMs.ToString(inv));
        sb.Append(";fallback=").Append(UsesFallbackAxis ? '1' : '0');
        sb.Append(";offset=").Append(WindowStartOffsetMs.ToString(inv));
        sb.Append(";horizon=").Append(KnownHorizonMs.ToString(inv));

        sb.Append(";targets=");
        foreach (var target in Targets)
        {
            sb.Append('[').Append(target.Id).Append(',').Append(target.DataId.ToString(inv));
            sb.Append(',').Append(target.SpawnMs.ToString(inv));
            sb.Append(',').Append(target.DespawnMs is { } despawn ? despawn.ToString(inv) : "-");
            foreach (var interval in target.Targetable)
                sb.Append(",t").Append(interval.StartMs.ToString(inv)).Append('-').Append(interval.EndMs.ToString(inv));
            sb.Append(']');
        }

        sb.Append(";blacklist=");
        foreach (var dataId in DotBlacklistDataIds)
            sb.Append(dataId.ToString(inv)).Append(' ');

        sb.Append(";forbidden=");
        foreach (var segment in ForbiddenSegments)
            sb.Append('[').Append(segment.StartMs.ToString(inv)).Append('-').Append(segment.EndMs.ToString(inv)).Append(']');

        sb.Append(";fallbackBursts=");
        foreach (var start in FallbackBurstStartsMs)
            sb.Append(start.ToString(inv)).Append(' ');

        return sb.ToString();
    }

    /// <summary>逐位可比的规范串（含 seed）：同一 seed 两次生成必须得到完全相同的字符串。</summary>
    public string CanonicalString() => "seed=" + Seed.ToString(CultureInfo.InvariantCulture) + ";" + ShapeString();
}
