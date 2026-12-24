using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D01sastasha;

/// <summary>
/// Generated from BossModReborn CFC 4 for duty 'd01sastasha' (Territory 1036).
/// </summary>
public sealed class D01sastashaEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d01sastasha";
    public const uint MapTerritoryId = 1036u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D01sastashaEncounterScript()
    {
        RegisterBoss(new D011ChopperModule(), [0x19Bu]);
        RegisterBoss(new D013DennTheOrcatoothedModule(), [0x1A1u]);
        RegisterBoss(new D012CaptainMadisonModule(), [0x19Du]);
        RegisterBoss(new D012CaptainMadisonSecondModule(), [0x1A0u]);
    }

    private sealed class D011ChopperModule : EncounterModule
    {
        public D011ChopperModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D01Sastasha/D011Chopper.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 351u, HazardShape.Circle, 6.15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D013DennTheOrcatoothedModule : EncounterModule
    {
        public D013DennTheOrcatoothedModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D01Sastasha/D013DennTheOrcatoothed.cs
            // TODO(BMR-CUSTOM): D013DennTheOrcatoothed: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): TrashSpawning: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 556u, HazardShape.Cone, 8f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D012CaptainMadisonModule : EncounterModule
    {
        public D012CaptainMadisonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D01Sastasha/D012CaptainMadison.cs
            // TODO(BMR-CUSTOM): D012CaptainMadison: custom Raw.Update in 'D012CaptainMadisonStates'
            // TODO(BMR-CUSTOM): MadisonAdds: custom AddAIHints()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x3EEu, 0x19Eu, 0x19Fu], priority: 10));
        }
    }

    private sealed class D012CaptainMadisonSecondModule : EncounterModule
    {
        public D012CaptainMadisonSecondModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D01Sastasha/D012CaptainMadison.cs
            // TODO(BMR-CUSTOM): D012CaptainMadisonSecond: custom Raw.Update in 'D012CaptainMadisonStates'
            // TODO(BMR-CUSTOM): MadisonAdds: custom AddAIHints()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x3EEu, 0x19Eu, 0x19Fu], priority: 10));
        }
    }
}
