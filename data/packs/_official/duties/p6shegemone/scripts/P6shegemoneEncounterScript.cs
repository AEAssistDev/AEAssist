using System;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.P6shegemone;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 881 for duty 'p6shegemone' (Territory 1084).
/// </summary>
public sealed class P6shegemoneEncounterScript : EcsEncounterModule
{
    public const string Key = "p6shegemone";
    public const uint MapTerritoryId = 1084u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public P6shegemoneEncounterScript()
        : base(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f))
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        // Source: Endwalker/Savage/P6SHegemone/P6S.cs
        b.BaseArena(ArenaBoundsSpec.Rect(new Vector2(100f, 100f), 20f, 20f));
        b.Oid(0x3A37u, 10, isBoss: true);
        b.SimpleAoe(30860u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        var lpStack = new StackWithCastComponent(this, 30866u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f, minSize: 4, maxSize: 4, groupingMode: PartyGroupingMode.LightParty);
        var pairOrLpStack = new StackWithCastComponent(this, 30847u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f, minSize: 2, maxSize: 4, groupingMode: PartyGroupingMode.Auto);
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 30862u, 6f));
        ActivatePersistentComponent(lpStack);
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 30864u, 10f));
        ActivatePersistentComponent(pairOrLpStack);
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 30848u, 10f));
        ActivatePersistentComponent(new SpreadStackExclusionComponent(this, lpStack, pairOrLpStack));
    }

    private sealed class SpreadStackExclusionComponent : EncounterComponent
    {
        private struct SpreadEntry
        {
            public ulong CasterId;
            public ulong TargetId;
            public float EndSec;
        }

        private readonly StackWithCastComponent _stackA;
        private readonly StackWithCastComponent _stackB;
        private readonly SpreadEntry[] _spreads = new SpreadEntry[8];
        private int _spreadCount;

        public SpreadStackExclusionComponent(EncounterModule module, StackWithCastComponent stackA, StackWithCastComponent stackB)
            : base(module)
        {
            _stackA = stackA;
            _stackB = stackB;
        }

        public override void Reset()
        {
            Array.Clear(_spreads, 0, _spreadCount);
            _spreadCount = 0;
            _stackA.ClearDynamicForbiddenPlayers();
            _stackB.ClearDynamicForbiddenPlayers();
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is not (30862u or 30864u or 30848u))
                return;
            var targetId = cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.CastTargetId;
            if (targetId == 0UL)
                return;
            var end = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5.5f;
            for (var i = 0; i < _spreadCount; i++)
            {
                if ((caster.EntityId != 0UL && _spreads[i].CasterId == caster.EntityId) || _spreads[i].TargetId == targetId)
                {
                    _spreads[i].CasterId = caster.EntityId;
                    _spreads[i].TargetId = targetId;
                    _spreads[i].EndSec = end;
                    return;
                }
            }
            if (_spreadCount < _spreads.Length)
            {
                _spreads[_spreadCount++] = new SpreadEntry
                {
                    CasterId = caster.EntityId,
                    TargetId = targetId,
                    EndSec = end
                };
            }
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is 30862u or 30864u or 30848u)
                RemoveSpread(caster.EntityId, cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.CastTargetId);
        }

        public override void OnCastCancelled(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is 30862u or 30864u or 30848u)
                RemoveSpread(caster.EntityId, cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.CastTargetId);
        }

        public override void Update(in EncounterWorldView world)
        {
            for (var i = _spreadCount - 1; i >= 0; i--)
            {
                if (world.NowSec > _spreads[i].EndSec + 0.3f)
                    RemoveAt(i);
            }

            if (_spreadCount == 0)
            {
                _stackA.ClearDynamicForbiddenPlayers();
                _stackB.ClearDynamicForbiddenPlayers();
                return;
            }

            var mask = PartyBitMask.Empty;
            for (var i = 0; i < _spreadCount; i++)
            {
                if (world.TryFindPartySlot(_spreads[i].TargetId, out var slot) && (uint)slot < 8u)
                    mask = mask.With(slot);
            }
            if (mask.Bits != 0UL)
            {
                _stackA.SetForbiddenPlayers(mask);
                _stackB.SetForbiddenPlayers(mask);
            }
            else
            {
                _stackA.ClearDynamicForbiddenPlayers();
                _stackB.ClearDynamicForbiddenPlayers();
            }
        }

        private void RemoveSpread(ulong casterId, ulong targetId)
        {
            var removed = false;
            for (var i = _spreadCount - 1; i >= 0; i--)
            {
                var matchCaster = casterId != 0UL && _spreads[i].CasterId == casterId;
                var matchTarget = targetId != 0UL && _spreads[i].TargetId == targetId;
                if (matchCaster || matchTarget)
                {
                    RemoveAt(i);
                    removed = true;
                    break;
                }
            }
            if (!removed && casterId == 0UL && targetId == 0UL && _spreadCount > 0)
                RemoveAt(0);
            if (_spreadCount == 0)
            {
                _stackA.ClearDynamicForbiddenPlayers();
                _stackB.ClearDynamicForbiddenPlayers();
            }
        }

        private void RemoveAt(int index)
        {
            var remaining = _spreadCount - index - 1;
            if (remaining > 0)
                Array.Copy(_spreads, index + 1, _spreads, index, remaining);
            _spreads[--_spreadCount] = default;
        }
    }
}
