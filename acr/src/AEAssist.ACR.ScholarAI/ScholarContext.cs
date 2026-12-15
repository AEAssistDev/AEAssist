using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Scholar;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、小队快照、量谱、时间轴视图与开关，供 GCD/oGCD 优先级链零分配读取。</summary>
internal readonly ref struct ScholarContext
{
    public ScholarContext(
        ScholarPolicy policy,
        ICombatFrame frame,
        byte level,
        HealerPartySnapshot allies,
        ScholarGauge? gauge,
        AcrTimelineView timeline,
        long timelineNowMs,
        MotionStateTracker? motion,
        bool heal,
        bool esuna,
        bool autoFairy,
        bool dungeonSaveBurst)
    {
        Policy = policy;
        Frame = frame;
        Level = level;
        Allies = allies;
        Gauge = gauge;
        Timeline = timeline;
        TimelineNowMs = timelineNowMs;
        Motion = motion;
        Heal = heal;
        Esuna = esuna;
        AutoFairy = autoFairy;
        DungeonSaveBurst = dungeonSaveBurst;
    }

    public ScholarPolicy Policy { get; }
    public ICombatFrame Frame { get; }
    public byte Level { get; }
    public HealerPartySnapshot Allies { get; }
    public ScholarGauge? Gauge { get; }
    public AcrTimelineView Timeline { get; }
    public long TimelineNowMs { get; }
    public MotionStateTracker? Motion { get; }
    public bool Heal { get; }
    public bool Esuna { get; }
    public bool AutoFairy { get; }
    public bool DungeonSaveBurst { get; }

    public void SetSubRuleId(string? ruleId) => Policy.SetSubRuleId(ruleId);
}
