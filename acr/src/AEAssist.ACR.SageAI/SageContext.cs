using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Sage;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、小队快照、量谱、时间轴视图与开关，供 GCD/oGCD 优先级链零分配读取。</summary>
internal readonly ref struct SageContext
{
    public SageContext(
        SagePolicy policy,
        ICombatFrame frame,
        byte level,
        HealerPartySnapshot allies,
        SageGauge? gauge,
        AcrTimelineView timeline,
        long timelineNowMs,
        bool heal,
        bool autoKardia,
        bool esuna,
        bool dungeonSaveBurst)
    {
        Policy = policy;
        Frame = frame;
        Level = level;
        Allies = allies;
        Gauge = gauge;
        Timeline = timeline;
        TimelineNowMs = timelineNowMs;
        Heal = heal;
        AutoKardia = autoKardia;
        Esuna = esuna;
        DungeonSaveBurst = dungeonSaveBurst;
    }

    public SagePolicy Policy { get; }
    public ICombatFrame Frame { get; }
    public byte Level { get; }
    public HealerPartySnapshot Allies { get; }
    public SageGauge? Gauge { get; }
    public AcrTimelineView Timeline { get; }
    public long TimelineNowMs { get; }
    public bool Heal { get; }
    public bool AutoKardia { get; }
    public bool Esuna { get; }
    public bool DungeonSaveBurst { get; }

    public void SetSubRuleId(string? ruleId) => Policy.SetSubRuleId(ruleId);
}
