using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Gunbreaker;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士轻量调试遥测状态：缓存晶壤、无情、血壤、烈牙/倍攻冷却、心有灵狮与近期决策轨迹。</summary>
internal sealed class GunbreakerDebugState
{
    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Ammo { get; private set; }
    public int AmmoLimit { get; private set; } = GunbreakerJobFacts.AmmoCap;
    public byte AmmoComboStep { get; private set; }
    public long NoMercyRemainingMs { get; private set; }
    public long NoMercyCooldownMs { get; private set; }
    public long BloodfestCooldownMs { get; private set; }
    public uint GnashingFangCharges { get; private set; }
    public long DoubleDownCooldownMs { get; private set; }
    public long ReadyToReignRemainingMs { get; private set; }
    public bool HasRoyalGuard { get; private set; }

    public void Reset()
    {
        Ammo = 0;
        AmmoLimit = GunbreakerJobFacts.AmmoCap;
        AmmoComboStep = 0;
        NoMercyRemainingMs = 0;
        NoMercyCooldownMs = 0;
        BloodfestCooldownMs = 0;
        GnashingFangCharges = 0;
        DoubleDownCooldownMs = 0;
        ReadyToReignRemainingMs = 0;
        HasRoyalGuard = false;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Gunbreaker;
        Ammo = gauge?.Ammo ?? 0;
        AmmoLimit = GunbreakerPolicy.TryLevel(frame, out var level) ? GunbreakerJobFacts.MaxAmmo(level) : 0;
        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GunbreakerJobFacts.BloodfestCapStatus) > 0)
            AmmoLimit *= 2;
        AmmoComboStep = gauge?.AmmoComboStep ?? 0;
        NoMercyRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GunbreakerJobFacts.NoMercyStatus) ?? 0);
        NoMercyCooldownMs = Math.Max(0, FrameQuery.Action(frame, GunbreakerActions.NoMercy.Key)?.CooldownRemainingMs ?? 0);
        BloodfestCooldownMs = Math.Max(0, FrameQuery.Action(frame, GunbreakerActions.Bloodfest.Key)?.CooldownRemainingMs ?? 0);
        GnashingFangCharges = FrameQuery.Action(frame, GunbreakerActions.GnashingFang.Key)?.CurrentCharges ?? 0;
        DoubleDownCooldownMs = Math.Max(0, FrameQuery.Action(frame, GunbreakerActions.DoubleDown.Key)?.CooldownRemainingMs ?? 0);
        ReadyToReignRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GunbreakerJobFacts.ReadyToReignStatus) ?? 0);
        HasRoyalGuard = FrameQuery.Status(frame, frame.Player.ObjectId, GunbreakerJobFacts.RoyalGuardStatus) is not null;
    }

    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
