using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>按距离、视线与可选中状态查询当前帧存活队员与心关目标（零堆分配）。</summary>
internal readonly ref struct SageParty
{
    private readonly ICombatFrame _frame;

    public SageParty(ICombatFrame frame)
    {
        _frame = frame;
        Lowest = ReadSelf(frame);
        LowestTank = Lowest is { Role: JobRole.Tank } selfTank ? selfTank : null;
        KardiaTarget = null;
        var hasKardia = SagePolicy.HasStatus(frame, frame.Player.ObjectId, KardiaStatus);
        var hasKardionOnTank = false;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!TryRead(frame, member, out var ally))
                continue;

            if (Lowest is not { } previous || ally.Hp < previous.Hp)
                Lowest = ally;

            if (ally.Role == JobRole.Tank)
            {
                if (LowestTank is not { } prevTank || ally.Hp < prevTank.Hp)
                    LowestTank = ally;

                if (SagePolicy.HasStatus(frame, ally.Id, KardionStatus))
                    hasKardionOnTank = true;
                else if (KardiaTarget is null)
                    KardiaTarget = ally;
            }
        }

        // 坦克已带关心或当前小队已有有效心关目标时，不重复补心关；无坦克单人场景则挂给自己。
        if (hasKardionOnTank)
            KardiaTarget = null;
        else if (KardiaTarget is null && !hasKardia && Lowest is { } fallbackSelf && fallbackSelf.Id == frame.Player.ObjectId)
            KardiaTarget = fallbackSelf;
    }

    public Ally? Lowest { get; }
    public Ally? LowestTank { get; }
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
