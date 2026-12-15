using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WhiteMageAI.WhiteMagePolicy;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>连续分摊的全大赦窗口。仅保存队员 ID 和血量，不保留跨帧快照。</summary>
internal sealed class WhiteMageStackPlenary
{
    private readonly (ulong Id, int Hp)[] _peaks = new (ulong, int)[8];
    private int _count;
    private long? _impactMs;
    private long _sinceMs;
    private long _lastHealSequence;
    private long _remainingMs;
    private int _injured;

    public bool Active => _remainingMs > 0;

    public void Reset()
    {
        _impactMs = null;
        _remainingMs = 0;
        _injured = 0;
        _count = 0;
        _lastHealSequence = 0;
    }

    public void Begin(ICombatFrame frame, long impactMs)
    {
        if (_impactMs == impactMs)
            return;

        Reset();
        _impactMs = impactMs;
        _sinceMs = frame.Header.SampledAtMs;
        SampleParty(frame);
    }

    public void Observe(ICombatFrame frame)
    {
        if (_impactMs is not { } impact)
            return;

        var now = frame.Header.SampledAtMs;
        var remaining = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, ConfessionStatus);
        if (!frame.AutoMitigationEnabled || frame.Player.IsDead == true || now < _sinceMs
            || now > impact + 10_000 || (remaining is not > 0 && (Active || now > impact + 1_000)))
        {
            Reset();
            return;
        }

        // 只在本人全大赦实际生效后提高群疗优先级。确认治疗后，以当前血量重新等下一段。
        _remainingMs = remaining ?? 0;
        if (!Active)
            return;

        foreach (ref readonly var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.Sequence <= _lastHealSequence || entry.OccurredAtMs < _sinceMs
                || entry.ActorObjectId != frame.Player.ObjectId || entry.State != ExecutionHistoryState.Confirmed)
                continue;
            if (entry.ActionKey == Rapture.Key || entry.ActionKey == CureIII.Key
                || entry.ActionKey == MedicaII.Key || entry.ActionKey == Medica.Key)
            {
                _lastHealSequence = entry.Sequence;
                _count = 0;
            }
        }
        SampleParty(frame);
    }

    private void SampleParty(ICombatFrame frame)
    {
        _injured = 0;
        if (HealerPartySnapshot.ReadSelf(frame) is { } self)
            Sample(frame, in self);
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId != frame.Player.ObjectId
                && HealerPartySnapshot.TryRead(frame, member, out var ally, HealRange))
            {
                Sample(frame, in ally);
            }
        }
    }

    private void Sample(ICombatFrame frame, in HealerAlly ally)
    {
        for (var i = 0; i < _count; i++)
        {
            ref var peak = ref _peaks[i];
            if (peak.Id != ally.Id)
                continue;
            peak.Hp = Math.Max(peak.Hp, ally.Hp);
            if (ally.Hp < peak.Hp && HealerPartySnapshot.Covered(in ally, frame.Player.PositionYalms,
                    frame.Player.ObjectId, GroupHealRadius, 99))
                _injured++;
            return;
        }
        if (_count < _peaks.Length)
            _peaks[_count++] = (ally.Id, ally.Hp);
    }

    public ResolverResult? GroupHeal(ICombatFrame frame, HealerPartySnapshot party)
    {
        if (!Active || _injured < WhiteMageHealing.GroupSize)
            return null;

        if (frame.JobGauge?.WhiteMage is { Lily: > 0 } && Fits(frame, Rapture))
            return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
        if (Fits(frame, CureIII) && party.BestCenter(CureIIIRadius, 99, WhiteMageHealing.GroupSize) is { } center)
            return IntentBuild.Gcd(CureIII.Key, center.Target(frame));

        var self = frame.Player.ObjectId;
        if (Fits(frame, MedicaII) && !HasStatus(frame, self, MedicaIIStatus, 2_500)
            && !HasStatus(frame, self, MedicaIIIStatus, 2_500))
            return IntentBuild.Gcd(MedicaII.Key, ActionTarget.Self);
        if (Fits(frame, Medica))
            return IntentBuild.Gcd(Medica.Key, ActionTarget.Self);
        return null;
    }

    private bool Fits(ICombatFrame frame, ActionCatalogEntry spell)
    {
        if (!CanCast(frame, spell))
            return false;

        // 排队不等于立刻施放。复唱和动画锁并行倒数，瞬发也必须等两者结束。
        var window = frame.ExecutionWindow;
        var waitMs = Math.Max(window.GcdRemainingMs ?? 0, window.AnimationLockRemainingMs ?? 0);
        var startMs = waitMs + Math.Max(0, window.SafetyMarginMs ?? 100);
        if (startMs > _remainingMs)
            return false;
        if (spell.Key == Rapture.Key || HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus, startMs))
            return true;

        // 即刻咏唱若在排队期间失效，不能再按瞬发处理（客户端当前读条时间可能为 0）。
        var castMs = FrameQuery.Action(frame, spell.Key)?.CastTimeMs;
        return !FrameQuery.CannotHardcast(frame) && (castMs is > 0 ? castMs.Value : 2_000) <= _remainingMs - startMs;
    }
}
