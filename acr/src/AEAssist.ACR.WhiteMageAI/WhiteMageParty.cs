using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>按距离和可选中状态查询当前帧的存活队员。</summary>
internal readonly ref struct WhiteMageParty
{
    private readonly ICombatFrame _frame;

    public WhiteMageParty(ICombatFrame frame)
    {
        _frame = frame;
        Lowest = null;
        LowestWithoutLivingDead = null;
        WalkingDead = null;
        var bestWalkingDeadRemain = long.MaxValue;

        if (ReadSelf(frame) is { } self)
        {
            Lowest = self;
            if (HealerStatusQuery.HasWalkingDead(frame, self.Id, out var selfWdRemain))
            {
                WalkingDead = self;
                bestWalkingDeadRemain = selfWdRemain;
            }
            else if (!HealerStatusQuery.HasLivingDead(frame, self.Id))
            {
                LowestWithoutLivingDead = self;
            }
        }

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!TryRead(frame, member, out var ally))
                continue;

            if (Lowest is not { } previous || ally.Hp < previous.Hp)
                Lowest = ally;

            if (HealerStatusQuery.HasWalkingDead(frame, ally.Id, out var wdRemain))
            {
                if (WalkingDead is not { } prevWd
                    || wdRemain < bestWalkingDeadRemain
                    || (wdRemain == bestWalkingDeadRemain && ally.Hp < prevWd.Hp))
                {
                    WalkingDead = ally;
                    bestWalkingDeadRemain = wdRemain;
                }
            }
            else if (!HealerStatusQuery.HasLivingDead(frame, ally.Id)
                && (LowestWithoutLivingDead is not { } prevNormal || ally.Hp < prevNormal.Hp))
            {
                LowestWithoutLivingDead = ally;
            }
        }
    }

    public Ally? Lowest { get; }
    public Ally? LowestWithoutLivingDead { get; }
    public Ally? WalkingDead { get; }

    public int HurtNearPlayer(float radius, int hp) => HurtAround(_frame.Player.PositionYalms, radius, hp, _frame.Player.ObjectId);

    public int HurtAround(Vector3? position, float radius, int hp, ulong centerObjectId)
    {
        var count = 0;
        if (ReadSelf(_frame) is { } self && Covered(self, position, centerObjectId, radius, hp))
            count++;
        foreach (ref readonly var member in _frame.Party.Span)
            if (TryRead(_frame, member, out var ally) && Covered(ally, position, centerObjectId, radius, hp))
                count++;
        return count;
    }

    public Ally? BestCenter(float radius, int hp, int minimumHits)
    {
        Ally? best = null;
        var hits = minimumHits - 1;
        if (ReadSelf(_frame) is { Position: { } origin } self)
        {
            var count = HurtAround(origin, radius, hp, self.Id);
            if (count > hits)
            {
                hits = count;
                best = self;
            }
        }
        foreach (ref readonly var member in _frame.Party.Span)
        {
            if (!TryRead(_frame, member, out var ally) || ally.Position is not { } position || !Geometry.IsFinite(position))
                continue;
            var count = HurtAround(position, radius, hp, ally.Id);
            if (count > hits)
            {
                hits = count;
                best = ally;
            }
        }
        return best;
    }

    public static Ally? ReadSelf(ICombatFrame frame) =>
        frame.Player is { IsDead: false, ObjectId: not 0 } player && FrameQuery.HpPercent(player) is { } hp
            ? new(player.ObjectId, hp, player.Role, player.PositionYalms) : null;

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

    internal static bool Covered(in Ally ally, Vector3? center, ulong centerObjectId, float radius, int hp) =>
        ally.Hp <= hp && (ally.Id == centerObjectId || (center is { } origin && ally.Position is { } position
            && new AoeCircle(origin, radius).Distance(position) <= 0));

    /// <summary>一次性治疗目标和覆盖计算所需的纯值。</summary>
    internal readonly record struct Ally(ulong Id, int Hp, JobRole? Role, Vector3? Position)
    {
        public ActionTarget Target(ICombatFrame frame) => Id == frame.Player.ObjectId
            ? ActionTarget.Self : ActionTarget.ForObjectId(Id);
    }
}
