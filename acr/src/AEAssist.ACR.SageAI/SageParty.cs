using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>按距离、视线与可选中状态查询并单帧缓存当前帧存活队员与心关目标（零堆分配）。</summary>
internal sealed class SageParty
{
    private const long NeverMs = long.MinValue;
    private Ally[] _allies = new Ally[8];
    private int _count;
    private ulong _playerObjectId;
    private Vector3? _playerPosition;
    private long _cachedSampledAtMs = NeverMs;
    private ulong _cachedRuntimeSessionId;
    private long _cachedSamplerGeneration;
    private ulong? _cachedTargetObjectId;
    private uint? _cachedPlayerHp;
    private uint? _cachedPlayerMaxHp;
    private bool? _cachedPlayerDead;
    private JobRole? _cachedPlayerRole;
    private ReadOnlyMemory<PartyMemberSnapshot> _cachedParty;
    private ReadOnlyMemory<StatusSnapshot> _cachedStatuses;
    private ReadOnlyMemory<BlockedTarget> _cachedBlockedTargets;

    public Ally? Lowest { get; private set; }
    public Ally? LowestTank { get; private set; }
    public Ally? WalkingDeadTarget { get; private set; }
    public Ally? KardiaTarget { get; private set; }

    public void Invalidate()
    {
        _cachedSampledAtMs = NeverMs;
        _cachedTargetObjectId = null;
        _cachedParty = default;
        _cachedStatuses = default;
        _cachedBlockedTargets = default;
    }

    public void Refresh(ICombatFrame frame)
    {
        if (IsCachedFor(frame))
            return;

        _count = 0;
        _playerObjectId = frame.Player.ObjectId;
        _playerPosition = frame.Player.PositionYalms;
        var self = ReadSelf(frame);
        if (self is { } s0All)
            AddAlly(in s0All);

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

            AddAlly(in ally);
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

        _cachedSampledAtMs = frame.Header.SampledAtMs;
        _cachedRuntimeSessionId = frame.Header.RuntimeSessionId;
        _cachedSamplerGeneration = frame.Header.SamplerGeneration;
        _cachedTargetObjectId = frame.CurrentTarget.ObjectId;
        _cachedPlayerHp = frame.Player.CurrentHp;
        _cachedPlayerMaxHp = frame.Player.MaxHp;
        _cachedPlayerDead = frame.Player.IsDead;
        _cachedPlayerRole = frame.Player.Role;
        _cachedParty = frame.Party;
        _cachedStatuses = frame.Statuses;
        _cachedBlockedTargets = frame.BlockedTargets;
    }

    private bool IsCachedFor(ICombatFrame frame) =>
        _cachedSampledAtMs == frame.Header.SampledAtMs
        && _cachedRuntimeSessionId == frame.Header.RuntimeSessionId
        && _cachedSamplerGeneration == frame.Header.SamplerGeneration
        && _cachedTargetObjectId == frame.CurrentTarget.ObjectId
        && _playerObjectId == frame.Player.ObjectId
        && _playerPosition == frame.Player.PositionYalms
        && _cachedPlayerHp == frame.Player.CurrentHp
        && _cachedPlayerMaxHp == frame.Player.MaxHp
        && _cachedPlayerDead == frame.Player.IsDead
        && _cachedPlayerRole == frame.Player.Role
        && _cachedParty.Equals(frame.Party)
        && _cachedStatuses.Equals(frame.Statuses)
        && _cachedBlockedTargets.Equals(frame.BlockedTargets);

    private void AddAlly(in Ally ally)
    {
        if (_count == _allies.Length)
            Array.Resize(ref _allies, _allies.Length * 2);
        _allies[_count++] = ally;
    }

    public int HurtNearPlayer(float radius, int hp) =>
        HurtAround(_playerPosition, radius, hp, _playerObjectId);

    public int HurtAround(Vector3? position, float radius, int hp, ulong centerObjectId)
    {
        var count = 0;
        for (var i = 0; i < _count; i++)
        {
            if (Covered(_allies[i], position, centerObjectId, radius, hp))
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
