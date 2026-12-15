using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>按距离、存活状态与职能查询占星术士治疗、减伤及发卡目标（零堆分配）。</summary>
internal readonly ref struct AstrologianParty
{
    private readonly ICombatFrame _frame;

    public AstrologianParty(ICombatFrame frame)
    {
        _frame = frame;
        var self = ReadSelf(frame);
        Lowest = self;
        LowestHeal = self is { } s && !HealerStatusQuery.HasLivingDead(frame, s.Id) ? s : null;
        LowestTank = self is { Role: JobRole.Tank } selfTank ? selfTank : null;
        var walkingRemainingMs = long.MaxValue;
        WalkingDead = self is { } selfWd && HealerStatusQuery.HasWalkingDead(frame, selfWd.Id, out walkingRemainingMs)
            ? selfWd
            : null;
        if (WalkingDead is null)
            walkingRemainingMs = long.MaxValue;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!TryRead(frame, member, out var ally))
                continue;
            if (Lowest is not { } previous || ally.Hp < previous.Hp)
                Lowest = ally;
            if (ally.Role == JobRole.Tank && (LowestTank is not { } prevTank || ally.Hp < prevTank.Hp))
                LowestTank = ally;

            if (HealerStatusQuery.HasWalkingDead(frame, ally.Id, out var memberWdMs))
            {
                if (WalkingDead is not { } prevWd
                    || memberWdMs < walkingRemainingMs
                    || (memberWdMs == walkingRemainingMs && ally.Hp < prevWd.Hp))
                {
                    WalkingDead = ally;
                    walkingRemainingMs = memberWdMs;
                }
            }
            else if (!HealerStatusQuery.HasLivingDead(frame, ally.Id))
            {
                if (LowestHeal is not { } prevHeal || ally.Hp < prevHeal.Hp)
                    LowestHeal = ally;
            }
        }
    }

    public Ally? Lowest { get; }
    public Ally? LowestHeal { get; }
    public Ally? LowestTank { get; }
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

    /// <summary>
    /// 按 7.5x 规则选择太阳神之衡（近战/坦克优先）或战争神之枪（远程/法系优先）的目标；无符合队友时回退自身。
    /// </summary>
    public static ActionTarget SelectOffensiveCardTarget(ICombatFrame frame, bool preferRanged, uint buffStatusId)
    {
        ulong bestId = 0;
        var bestScore = -1;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!InReach(frame, member))
                continue;

            var roleScore = preferRanged
                ? member.Role switch
                {
                    JobRole.MagicDps => 50,
                    JobRole.RangedDps => 45,
                    JobRole.MeleeDps => 25,
                    JobRole.Tank => 20,
                    JobRole.Healer => 15,
                    _ => 10
                }
                : member.Role switch
                {
                    JobRole.MeleeDps => 50,
                    JobRole.Tank => 45,
                    JobRole.MagicDps => 25,
                    JobRole.RangedDps => 20,
                    JobRole.Healer => 15,
                    _ => 10
                };

            var alreadyBuffed = AstrologianPolicy.HasStatus(frame, member.ObjectId, buffStatusId);
            var score = roleScore + (alreadyBuffed ? 0 : 100);
            if (score > bestScore)
            {
                bestScore = score;
                bestId = member.ObjectId;
            }
        }

        return bestId != 0 ? ActionTarget.ForObjectId(bestId) : ActionTarget.Self;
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

    private static bool Covered(in Ally ally, Vector3? center, ulong centerObjectId, float radius, int hp) =>
        ally.Hp <= hp && (ally.Id == centerObjectId || (center is { } origin && ally.Position is { } position
            && new AoeCircle(origin, radius).Distance(position) <= 0));

    /// <summary>治疗、减伤及卡牌分配目标的纯值快照。</summary>
    internal readonly record struct Ally(ulong Id, int Hp, JobRole? Role, Vector3? Position)
    {
        public ActionTarget Target(ICombatFrame frame) => Id == frame.Player.ObjectId
            ? ActionTarget.Self : ActionTarget.ForObjectId(Id);
    }
}
