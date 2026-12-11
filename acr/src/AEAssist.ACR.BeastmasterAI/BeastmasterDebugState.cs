using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Beastmaster;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师轻量调试遥测状态：缓存 TP、魔兽 TP、活跃兽笛、兽心属性、协作连击与近期决策轨迹。</summary>
internal sealed class BeastmasterDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte TpGauge { get; private set; }
    public byte PetTpGauge { get; private set; }
    public byte ActiveBattlehorn { get; private set; }
    public BeastmasterAffinity CurrentAffinity { get; private set; }
    public byte ChainCount { get; private set; }
    public byte NaturalInstinct { get; private set; }
    public byte MasteredInstinct { get; private set; }
    public bool HasKinship { get; private set; }

    public void Reset()
    {
        TpGauge = 0;
        PetTpGauge = 0;
        ActiveBattlehorn = 0;
        CurrentAffinity = BeastmasterAffinity.None;
        ChainCount = 0;
        NaturalInstinct = 0;
        MasteredInstinct = 0;
        HasKinship = false;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        if (frame.JobGauge?.Beastmaster is { } gauge)
        {
            TpGauge = gauge.TpGauge;
            PetTpGauge = gauge.PetTpGauge;
            ActiveBattlehorn = gauge.ActiveBattlehorn;
            CurrentAffinity = gauge.CurrentAffinity;
            ChainCount = gauge.ChainCount;
            NaturalInstinct = gauge.NaturalInstinct;
            MasteredInstinct = gauge.MasteredInstinct;
        }
        else
        {
            TpGauge = 0;
            PetTpGauge = 0;
            ActiveBattlehorn = 0;
            CurrentAffinity = BeastmasterAffinity.None;
            ChainCount = 0;
            NaturalInstinct = 0;
            MasteredInstinct = 0;
        }

        HasKinship = FrameQuery.Status(frame, frame.Player.ObjectId, BeastmasterJobFacts.KinshipStatus) is { RemainingMs: null or > 0 };
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
