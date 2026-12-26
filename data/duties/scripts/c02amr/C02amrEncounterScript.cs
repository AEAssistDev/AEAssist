using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.C02amr;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 946 for duty 'c02amr' (Territory 1155).
/// </summary>
public sealed class C02amrEncounterScript : MultiBossEncounterScript
{
    public const string Key = "c02amr";
    public const uint MapTerritoryId = 1155u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public C02amrEncounterScript()
    {
        RegisterBoss(new C020NTrash1Module(), [0x3FA0u]);
        RegisterBoss(new C021NShishioModule(), [0x3F48u]);
        RegisterBoss(new C020NTrash2Module(), [0x3F99u]);
        RegisterBoss(new C022NGoraiModule(), [0x3F61u]);
        RegisterBoss(new C023NMokoModule(), [0x3F89u]);
    }

    private sealed class C020NTrash1Module : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C020NTrash1Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C02AMR/C020Trash/C020Trash1.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x3FA0u, 10, isBoss: true);
        }
    }

    private sealed class C021NShishioModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C021NShishioModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C02AMR/C021Shishio/C021Shishio.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x3F48u, 10, isBoss: true);
        }
    }

    private sealed class C020NTrash2Module : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C020NTrash2Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C02AMR/C020Trash/C020Trash2.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x3F99u, 10, isBoss: true);
        }
    }

    private sealed class C022NGoraiModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C022NGoraiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C02AMR/C022Gorai/C022Gorai.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x3F61u, 10, isBoss: true);
        }
    }

    private sealed class C023NMokoModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C023NMokoModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C02AMR/C023Moko/C023Moko.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x3F89u, 10, isBoss: true);
        }
    }
}
