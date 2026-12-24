using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.C010trash;

/// <summary>
/// Generated from BossModReborn CFC 879 for duty 'c010trash' (Territory 1076).
/// </summary>
public sealed class C010trashEncounterScript : MultiBossEncounterScript
{
    public const string Key = "c010trash";
    public const uint MapTerritoryId = 1076u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public C010trashEncounterScript()
    {
        RegisterBoss(new C010STrash1Module(), [0x3ADCu]);
        RegisterBoss(new C011SSilkieModule(), [0x39F5u]);
        RegisterBoss(new C010STrash2Module(), [0x3AE0u]);
        RegisterBoss(new C012SGladiatorModule(), [0x3A10u]);
        RegisterBoss(new C013SShadowcasterModule(), [0x39E1u]);
    }

    private sealed class C010STrash1Module : EncounterModule
    {
        public C010STrash1Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Criterion/C01ASS/C010Trash/C010Trash1.cs
            // TODO(BMR-CUSTOM): C010STrash1: non-trivial state machine 'C010STrash1States'
        }
    }

    private sealed class C011SSilkieModule : EncounterModule
    {
        public C011SSilkieModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Criterion/C01ASS/C011Silkie/C011Silkie.cs
            // TODO(BMR-CUSTOM): C011SSilkie: non-trivial state machine 'C011SSilkieStates'
        }
    }

    private sealed class C010STrash2Module : EncounterModule
    {
        public C010STrash2Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Criterion/C01ASS/C010Trash/C010Trash2.cs
            // TODO(BMR-CUSTOM): C010STrash2: non-trivial state machine 'C010STrash2States'
        }
    }

    private sealed class C012SGladiatorModule : EncounterModule
    {
        public C012SGladiatorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Criterion/C01ASS/C012Gladiator/C012Gladiator.cs
            // TODO(BMR-CUSTOM): C012SGladiator: non-trivial state machine 'C012SGladiatorStates'
        }
    }

    private sealed class C013SShadowcasterModule : EncounterModule
    {
        public C013SShadowcasterModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Criterion/C01ASS/C013Shadowcaster/C013Shadowcaster.cs
            // TODO(BMR-CUSTOM): C013SShadowcaster: non-trivial state machine 'C013SShadowcasterStates'
        }
    }
}
