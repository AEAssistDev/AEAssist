using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.C03aai;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 979 for duty 'c03aai' (Territory 1179).
/// </summary>
public sealed class C03aaiEncounterScript : MultiBossEncounterScript
{
    public const string Key = "c03aai";
    public const uint MapTerritoryId = 1179u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public C03aaiEncounterScript()
    {
        RegisterBoss(new C030NKiwakinModule(), [0x40C8u]);
        RegisterBoss(new C030NSnipperModule(), [0x40C9u]);
        RegisterBoss(new C030NRayModule(), [0x40CCu]);
        RegisterBoss(new C030NMonkModule(), [0x40CBu]);
        RegisterBoss(new C031NKetudukeModule(), [0x409Cu]);
        RegisterBoss(new C030NWoodGolemModule(), [0x40D0u]);
        RegisterBoss(new C030NIslekeeperModule(), [0x40D1u]);
        RegisterBoss(new C032NLalaModule(), [0x403Eu]);
        RegisterBoss(new C033NStaticeModule(), [0x405Du]);
    }

    private sealed class C030NKiwakinModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C030NKiwakinModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C030Trash/C030Kiwakin.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x40C8u, 10, isBoss: true);
        }
    }

    private sealed class C030NSnipperModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C030NSnipperModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C030Trash/C030Snipper.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x40C9u, 10, isBoss: true);
        }
    }

    private sealed class C030NRayModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C030NRayModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C030Trash/C030Ray.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x40CCu, 10, isBoss: true);
        }
    }

    private sealed class C030NMonkModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C030NMonkModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C030Trash/C030Monk.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x40CBu, 10, isBoss: true);
        }
    }

    private sealed class C031NKetudukeModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C031NKetudukeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C031Ketuduke/C031Ketuduke.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x409Cu, 10, isBoss: true);
        }
    }

    private sealed class C030NWoodGolemModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C030NWoodGolemModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C030Trash/C030WoodGolem.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x40D0u, 10, isBoss: true);
        }
    }

    private sealed class C030NIslekeeperModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C030NIslekeeperModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C030Trash/C030Islekeeper.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x40D1u, 10, isBoss: true);
        }
    }

    private sealed class C032NLalaModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C032NLalaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C032Lala/C032Lala.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x403Eu, 10, isBoss: true);
        }
    }

    private sealed class C033NStaticeModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public C033NStaticeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/Criterion/C03AAI/C033Statice/C033Statice.cs
            b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f));
            b.Oid(0x405Du, 10, isBoss: true);
        }
    }
}
