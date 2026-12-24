using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Mechanics;

/// <summary>Compact diagnostic record for an unplanned local player hit.</summary>
public readonly record struct UnplannedHitRecord(
    long SampledAtMs,
    uint ActionId,
    ulong SourceEntityId,
    long Damage,
    float PlayerX,
    float PlayerZ,
    string Hint);

/// <summary>
/// Tracks unplanned local player damage events on edge, retains a fixed-size ring buffer
/// for the debug UI / RPC endpoint, and records structured <c>trust.hit.unplanned</c> entries
/// into <see cref="CombatLog"/> for post-pull review.
/// </summary>
public sealed class MechanicsUnplannedHitTracker
{
    /// <summary>Maximum recent records stored in memory.</summary>
    public const int RingCapacity = 16;

    private const int MaxSourceTracks = 8;
    private const int RecentCastCapacity = 32;

    private struct SourceSeqEntry
    {
        public ushort Ordinal;
        public ulong LastSeq;
        public bool Used;
    }

    private struct RecentCastEntry
    {
        public ulong SourceEntityId;
        public uint ActionId;
    }

    private readonly IMemApiData? _data;
    private readonly UnplannedHitRecord[] _recent = new UnplannedHitRecord[RingCapacity];
    private readonly SourceSeqEntry[] _sourceSeqs = new SourceSeqEntry[MaxSourceTracks];
    private readonly RecentCastEntry[] _recentCasts = new RecentCastEntry[RecentCastCapacity];
    private int _recentCastWriteIndex;
    private int _recentCastCount;
    private int _writeIndex;
    private int _count;
    private int _totalCount;

    /// <summary>构造意外受击追踪器（可选注入 <see cref="IMemApiData"/> 用于识别非咏唱普通攻击）。</summary>
    public MechanicsUnplannedHitTracker(IMemApiData? data = null)
    {
        _data = data;
    }

    /// <summary>Total unplanned hits observed since startup or last history clear.</summary>
    public int TotalHitCount => _totalCount;

    /// <summary>Number of entries currently held in the ring buffer.</summary>
    public int RecentCount => _count;

    /// <summary>Resets per-source event sequence cursors and cast cache on zone change or wipe (keeps recent ring history for post-pull review).</summary>
    public void Reset()
    {
        Array.Clear(_sourceSeqs);
        Array.Clear(_recentCasts);
        _recentCastWriteIndex = 0;
        _recentCastCount = 0;
    }

    /// <summary>Clears the in-memory ring buffer and total counter (e.g. from the debug UI button).</summary>
    public void ClearHistory()
    {
        Array.Clear(_recent);
        _writeIndex = 0;
        _count = 0;
        _totalCount = 0;
    }

    /// <summary>Copies recent unplanned hits newest-first into <paramref name="destination"/> (zero allocation).</summary>
    public int CopyRecent(Span<UnplannedHitRecord> destination)
    {
        var n = Math.Min(_count, destination.Length);
        for (var i = 0; i < n; i++)
        {
            var idx = (_writeIndex - 1 - i + RingCapacity) % RingCapacity;
            destination[i] = _recent[idx];
        }

        return n;
    }

    /// <summary>
    /// Inspects frame events for unexpected player hits (including <c>Unavoidable</c> tier and status-only mechanic failures),
    /// while ignoring non-cast basic auto-attacks.
    /// </summary>
    public void ObserveFrame(in CombatFrame frame, bool playerThoughtSafe, string? mechanicHint = null, bool isUnavoidable = false)
    {
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var e = ref entities[i];
            if (e.IsCasting == true && e.CastActionId is > 0u and var castAid)
                RecordObservedCast(e.ObjectId, castAid);
        }

        var recordHits = playerThoughtSafe || isUnavoidable;
        var playerId = frame.Player.ObjectId;
        var hint = string.IsNullOrEmpty(mechanicHint) ? "solver_reported_safe" : mechanicHint;
        var events = frame.Events.Events.Span;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (!TryAdvanceSourceSeq(ev.SourceOrdinal, ev.SourceSequence))
                continue;

            if (ev.Kind == CombatEventKind.CastStarted && ev.ActionId != 0u)
            {
                RecordObservedCast(ev.ActorObjectId, ev.ActionId);
                continue;
            }

            if (!recordHits)
                continue;

            var hitsLocalPlayer = ev.TargetObjectId == playerId || ev.TargetsLocalPlayer;
            if (!hitsLocalPlayer)
                continue;

            if (ev.Kind == CombatEventKind.ActionEffect)
            {
                var hasCastTelegraph = HasObservedCast(ev.ActorObjectId, ev.ActionId);
                if (ev.AuxiliaryValue == 0u)
                {
                    // 仅记录有咏唱预告的零数值机制命中（如石化等纯状态机制）；忽略普通零值事件。
                    if (!hasCastTelegraph)
                        continue;
                }
                else if (!hasCastTelegraph && IsBasicAutoAttack(ev.ActionId))
                {
                    continue;
                }

                RecordHit(
                    in frame,
                    ev.ActionId,
                    ev.ActorObjectId,
                    ev.AuxiliaryValue,
                    ev.AuxiliaryValue == 0u ? $"{hint},status_only" : hint);
            }
            else if (ev.Kind == CombatEventKind.StatusApplied)
            {
                if (ev.ActionId == 0u || ev.ActorObjectId == 0UL || ev.ActorObjectId == playerId || IsPartyEntity(ev.ActorObjectId, in frame))
                    continue;

                RecordHit(
                    in frame,
                    ev.ActionId,
                    ev.ActorObjectId,
                    damage: 0L,
                    $"{hint},status_applied");
            }
        }
    }

    private void RecordHit(in CombatFrame frame, uint actionId, ulong sourceEntityId, long damage, string hint)
    {
        var pos = frame.Player.PositionYalms ?? default;
        _recent[_writeIndex] = new UnplannedHitRecord(
            frame.Header.SampledAtMs,
            actionId,
            sourceEntityId,
            damage,
            pos.X,
            pos.Z,
            hint);
        _writeIndex = (_writeIndex + 1) % RingCapacity;
        if (_count < RingCapacity)
            _count++;
        _totalCount++;

        CombatLog.TrustHitUnplanned(
            actionId,
            actionName: null,
            sourceEntityId,
            sourceDataId: 0u,
            damage,
            mechanicHint: hint,
            pos.X,
            pos.Z,
            src: nameof(MechanicsUnplannedHitTracker));
    }

    private void RecordObservedCast(ulong sourceEntityId, uint actionId)
    {
        for (var i = 0; i < _recentCastCount; i++)
        {
            if (_recentCasts[i].SourceEntityId == sourceEntityId && _recentCasts[i].ActionId == actionId)
                return;
        }

        _recentCasts[_recentCastWriteIndex] = new RecentCastEntry
        {
            SourceEntityId = sourceEntityId,
            ActionId = actionId
        };
        _recentCastWriteIndex = (_recentCastWriteIndex + 1) % RecentCastCapacity;
        if (_recentCastCount < RecentCastCapacity)
            _recentCastCount++;
    }

    private bool HasObservedCast(ulong sourceEntityId, uint actionId)
    {
        if (actionId == 0u)
            return false;

        for (var i = 0; i < _recentCastCount; i++)
        {
            if (_recentCasts[i].ActionId == actionId
                && (_recentCasts[i].SourceEntityId == sourceEntityId || sourceEntityId == 0UL))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsBasicAutoAttack(uint actionId)
    {
        // FFXIV 通用物理/魔法自动攻击 ID（与具体首领无关）。
        if (actionId is 7u or 8u or 870u or 871u or 872u or 873u)
            return true;

        if (_data is not null && actionId != 0u && _data.TryGetActionGeometry(actionId, out var geom))
            return geom.CastType == 1 && !geom.TargetArea && geom.OmenId == 0 && geom.EffectRange <= 3;

        return false;
    }

    private static bool IsPartyEntity(ulong objectId, in CombatFrame frame)
    {
        var party = frame.Party.Span;
        for (var i = 0; i < party.Length; i++)
        {
            if (party[i].ObjectId == objectId)
                return true;
        }
        return false;
    }

    private bool TryAdvanceSourceSeq(ushort ordinal, ulong sequence)
    {
        var freeIndex = -1;
        for (var i = 0; i < _sourceSeqs.Length; i++)
        {
            if (_sourceSeqs[i].Used)
            {
                if (_sourceSeqs[i].Ordinal == ordinal)
                {
                    if (sequence != 0 && sequence <= _sourceSeqs[i].LastSeq)
                        return false;
                    if (sequence > _sourceSeqs[i].LastSeq)
                        _sourceSeqs[i].LastSeq = sequence;
                    return true;
                }
            }
            else if (freeIndex < 0)
            {
                freeIndex = i;
            }
        }

        if (freeIndex >= 0)
        {
            _sourceSeqs[freeIndex] = new SourceSeqEntry
            {
                Ordinal = ordinal,
                LastSeq = sequence,
                Used = true
            };
        }

        return true;
    }
}
