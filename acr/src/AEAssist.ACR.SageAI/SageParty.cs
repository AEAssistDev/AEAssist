using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>按距离、视线与可选中状态查询当前帧存活队员与心关目标（零堆分配）。</summary>
internal readonly ref struct SageParty
{
    private readonly ICombatFrame _frame;

    public SageParty(ICombatFrame frame)
    {
        _frame = frame;
        var self = ReadSelf(frame);
        var selfLivingDead = self is { } s0 && HealerStatusQuery.HasLivingDead(frame, s0.Id);
        Lowest = selfLivingDead ? null : self;
        LowestTank = self is { Role: JobRole.Tank } selfTank && !selfLivingDead ? selfTank : null;
        WalkingDeadTarget = null;
        var lowestWalkingDeadRemainingMs = long.MaxValue;
        var lowestWalkingDeadHp = int.MaxValue;
        if (self is { } selfAlly
            && HealerStatusQuery.HasWalkingDead(frame, selfAlly.Id, out var selfWdRemaining))
        {
            WalkingDeadTarget = selfAlly;
            lowestWalkingDeadRemainingMs = selfWdRemaining;
            lowestWalkingDeadHp = selfAlly.Hp;
            Lowest = selfAlly;
            if (selfAlly.Role == JobRole.Tank)
                LowestTank = selfAlly;
        }
        KardiaTarget = null;
        var hasKardia = SagePolicy.HasOwnedStatus(frame, frame.Player.ObjectId, KardiaStatus)
            || SagePolicy.HasStatus(frame, frame.Player.ObjectId, KardiaStatus);
        var hasOwnedKardionOnTank = false;
        var hasOwnedKardionOnLiving = self is { } s && SagePolicy.HasOwnedStatus(frame, s.Id, KardionStatus);
        var hasOtherPartyMember = false;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId != 0 && member.ObjectId != frame.Player.ObjectId)
            {
                hasOtherPartyMember = true;
                if (member.IsDead == false && SagePolicy.HasOwnedStatus(frame, member.ObjectId, KardionStatus))
                    hasOwnedKardionOnLiving = true;
            }

            if (!TryRead(frame, member, out var ally))
                continue;

            var hasWalkingDead = HealerStatusQuery.HasWalkingDead(frame, ally.Id, out var wdRemainingMs);
            if (hasWalkingDead
                && (WalkingDeadTarget is null
                    || wdRemainingMs < lowestWalkingDeadRemainingMs
                    || (wdRemainingMs == lowestWalkingDeadRemainingMs && ally.Hp < lowestWalkingDeadHp)))
            {
                WalkingDeadTarget = ally;
                lowestWalkingDeadRemainingMs = wdRemainingMs;
                lowestWalkingDeadHp = ally.Hp;
            }

            var isLivingDead = !hasWalkingDead && HealerStatusQuery.HasLivingDead(frame, ally.Id);
            if (!isLivingDead)
            {
                if (Lowest is not { } previous || ally.Hp < previous.Hp)
                    Lowest = ally;

                if (ally.Role == JobRole.Tank && (LowestTank is not { } prevTank || ally.Hp < prevTank.Hp))
                    LowestTank = ally;
            }

            if (ally.Role == JobRole.Tank)
            {
                if (SagePolicy.HasOwnedStatus(frame, ally.Id, KardionStatus))
                    hasOwnedKardionOnTank = true;
                else if (KardiaTarget is null)
                    KardiaTarget = ally;
            }
        }

        if (!hasOtherPartyMember && hasKardia)
            hasOwnedKardionOnLiving = true;

        // 存活可达坦克已带自身关心时不重复补心关；无存活坦克且场上无存活目标持有自身关心时改挂最低血量可达目标或自身。
        if (hasOwnedKardionOnTank)
            KardiaTarget = null;
        else if (KardiaTarget is null && !hasOwnedKardionOnLiving)
            KardiaTarget = Lowest ?? self;
    }

    public Ally? Lowest { get; }
    public Ally? LowestTank { get; }
    public Ally? WalkingDeadTarget { get; }
    public Ally? KardiaTarget { get; }

    public int HurtNearPlayer(float radius, int hp) =>
        HurtAround(_frame.Player.PositionYalms, radius, hp, _frame.Player.ObjectId);

    public int HurtAround(Vector3? position, float radius, int hp, ulong centerObjectId)
    {
        var count = 0;
        if (ReadSelf(_frame) is { } self && Covered(self, position, centerObjectId, radius, hp))
            count++;
        foreach (ref readonly var member in _frame.Party.Span)
        {
            if (TryRead(_frame, member, out var ally) && Covered(ally, position, centerObjectId, radius, hp))
                count++;
        }
        return count;
    }

    public static Ally? ReadSelf(ICombatFrame frame) =>
        frame.Player is { IsDead: false, ObjectId: not 0 } player && FrameQuery.HpPercent(player) is { } hp
            ? new(player.ObjectId, hp, player.Role, player.PositionYalms)
            : null;

    public static bool TryRead(ICombatFrame frame, in PartyMemberSnapshot member, out Ally ally)
    {
        ally = default;
        if (!InReach(frame, member) || FrameQuery.HpPercent(member) is not { } hp)
            return false;

        ally = new(member.ObjectId, hp, member.Role, member.PositionYalms);
        return true;
    }

    public static bool InReach(ICombatFrame frame, in PartyMemberSnapshot member) =>
        PartyQuery.IsAllyReachable(frame, member, HealRange);

    private static bool Covered(in Ally ally, Vector3? center, ulong centerObjectId, float radius, int hp) =>
        ally.Hp <= hp && (ally.Id == centerObjectId || (center is { } origin && ally.Position is { } position
            && new AoeCircle(origin, radius).Distance(position) <= 0));

    /// <summary>单次治疗或心关目标所需的队员纯值快照。</summary>
    internal readonly record struct Ally(ulong Id, int Hp, JobRole? Role, Vector3? Position)
    {
        public ActionTarget Target(ICombatFrame frame) =>
            Id == frame.Player.ObjectId ? ActionTarget.Self : ActionTarget.ForObjectId(Id);
    }
}
