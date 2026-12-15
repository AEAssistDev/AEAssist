using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Scholar.ScholarJobFacts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>按距离和可选中状态零分配查询并单帧缓存当前帧的存活小队成员（自动排除行尸走肉待触发期）。</summary>
internal sealed class ScholarParty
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
    private ReadOnlyMemory<PartyMemberSnapshot> _cachedParty;
    private ReadOnlyMemory<StatusSnapshot> _cachedStatuses;
    private ReadOnlyMemory<BlockedTarget> _cachedBlockedTargets;

    public Ally? Lowest { get; private set; }
    public Ally? LowestWithoutLivingDead { get; private set; }
    public Ally? LowestTank { get; private set; }
    public Ally? WalkingDead { get; private set; }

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
        Lowest = null;
        LowestWithoutLivingDead = null;
        LowestTank = null;
        WalkingDead = null;
        var bestWalkingDeadRemain = long.MaxValue;

        if (ReadSelf(frame) is { } self)
        {
            AddAlly(in self);
            Lowest = self;
            var selfLivingDead = false;
            if (HealerStatusQuery.HasWalkingDead(frame, self.Id, out var selfWdRemain))
            {
                WalkingDead = self;
                bestWalkingDeadRemain = selfWdRemain;
            }
            else if (HealerStatusQuery.HasLivingDead(frame, self.Id))
            {
                selfLivingDead = true;
            }
            else
            {
                LowestWithoutLivingDead = self;
            }

            if (self.Role == JobRole.Tank && !selfLivingDead)
                LowestTank = self;
        }

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!TryRead(frame, member, out var ally))
                continue;

            AddAlly(in ally);
            if (Lowest is not { } previous || ally.Hp < previous.Hp)
                Lowest = ally;

            var isLivingDead = false;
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
            else if (HealerStatusQuery.HasLivingDead(frame, ally.Id))
            {
                isLivingDead = true;
            }
            else if (LowestWithoutLivingDead is not { } prevNormal || ally.Hp < prevNormal.Hp)
            {
                LowestWithoutLivingDead = ally;
            }

            if (ally.Role == JobRole.Tank && !isLivingDead && (LowestTank is not { } prevTank || ally.Hp < prevTank.Hp))
                LowestTank = ally;
        }

        _cachedSampledAtMs = frame.Header.SampledAtMs;
        _cachedRuntimeSessionId = frame.Header.RuntimeSessionId;
        _cachedSamplerGeneration = frame.Header.SamplerGeneration;
        _cachedTargetObjectId = frame.CurrentTarget.ObjectId;
        _cachedPlayerHp = frame.Player.CurrentHp;
        _cachedPlayerMaxHp = frame.Player.MaxHp;
        _cachedPlayerDead = frame.Player.IsDead;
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

    public Ally? BestCenter(float radius, int hp, int minimumHits)
    {
        Ally? best = null;
        var hits = minimumHits - 1;
        for (var i = 0; i < _count; i++)
        {
            ref readonly var ally = ref _allies[i];
            if (ally.Position is not { } position || !Geometry.IsFinite(position))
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

    /// <summary>单次治疗目标与覆盖半径计算所需的纯值。</summary>
    internal readonly record struct Ally(ulong Id, int Hp, JobRole? Role, Vector3? Position)
    {
        public ActionTarget Target(ICombatFrame frame) => Id == frame.Player.ObjectId
            ? ActionTarget.Self
            : ActionTarget.ForObjectId(Id);
    }
}
