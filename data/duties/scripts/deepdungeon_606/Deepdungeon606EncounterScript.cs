using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon606;

/// <summary>
/// Generated from BossModReborn CFC 217 for duty 'deepdungeon_606' (Territory 606).
/// </summary>
public sealed class Deepdungeon606EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_606";
    public const uint MapTerritoryId = 606u;

    private static readonly ArenaBoundsSpec DefaultArena = ArenaBoundsSpec.CustomMultiDiff(
        new Vector2(-300f, -300f),
        24.256f,
        0f,
        [ArenaCutout.Rect(new Vector2(-300f, -325.134f), 20f, 1.55f)]);

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon606EncounterScript()
        : base(DefaultArena)
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Heavensward/DeepDungeon/DD190TheGodfather.cs
        // TODO(BMR-CUSTOM): Flashthoom: PriorityForbidden on LavaBomb (0x18F2) when boss is inside its 7.2y radius is unrepresentable in IMechanicSink/PriorityTargetKind (only FocusAdd/Interrupt/Dispel/BaitTarget exist).
        ActivatePersistentComponent(new CleaveComponent(this, 7168u, HazardShape.Cone, 11.75f, 1.0471976f, activeOnlyDuringCast: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7169u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 7170u, HazardShape.Circle, 7.2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new AddsPriorityComponent(this, [0x18F2u, 0x18F1u], priority: 10));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7103u, StatusId = 0u, Severity = 5, HintCode = "massive_burst_enrage" },
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7171u, StatusId = 0u, Severity = 5, HintCode = "remedy_bomb_enrage" },
        ]));
        ActivatePersistentComponent(new HypothermalMinionComponent(this));
    }

    private sealed class HypothermalMinionComponent(EncounterModule module) : EncounterComponent(module)
    {
        private const uint GiddyBombDataId = 0x18F3u;
        private const uint MinionCastActionId = 7172u;
        private const int MaxBombs = 16;
        private const float RadiusYalms = 6.6f;

        private struct BombAoe
        {
            public uint HazardId;
            public Vector2 OriginXZ;
            public float StartSec;
            public float EndSec;
        }

        private readonly BombAoe[] _aoes = new BombAoe[MaxBombs];
        private int _count;
        private uint _nextSeq = 1u;

        public override void Reset()
        {
            Array.Clear(_aoes, 0, _count);
            _count = 0;
            _nextSeq = 1u;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(MinionCastActionId);
        }

        public override void OnActorCreated(in EncounterActor actor, float nowSec)
        {
            if (actor.DataId != GiddyBombDataId || _count >= MaxBombs)
                return;
            _aoes[_count++] = new BombAoe
            {
                HazardId = MinionCastActionId ^ (_nextSeq++ * 2654435761u),
                OriginXZ = actor.PosXZ,
                StartSec = nowSec,
                EndSec = nowSec + 10f
            };
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == MinionCastActionId)
            {
                Array.Clear(_aoes, 0, _count);
                _count = 0;
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            for (var i = 0; i < _count; i++)
            {
                ref readonly var a = ref _aoes[i];
                sink.SubmitHazard(HazardSpec.Circle(a.OriginXZ, RadiusYalms, a.StartSec, a.EndSec, id: a.HazardId, dangerWeight: 1.5f));
            }
        }
    }
}
