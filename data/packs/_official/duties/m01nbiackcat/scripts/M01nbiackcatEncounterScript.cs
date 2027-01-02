using System;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.M01nbiackcat;

/// <summary>
/// Hand-verified encounter script for AAC Light-heavyweight M1 Normal ('m01nbiackcat', T1225 / CFC 985).
/// Built from local Lumina geometry, FFLogs v2 normal kill logs (diff=100), and live T1225 combat-log-v1 replays.
/// </summary>
public sealed class M01nbiackcatEncounterScript : EcsEncounterModule
{
    public const string Key = "m01nbiackcat";
    public const uint MapTerritoryId = 1225u;
    private const float DegToRad = MathF.PI / 180f;

    // Boss & shared engine action IDs (strictly M1N normal; zero M1S IDs).
    public const uint OidBoss = 0x429Cu;                  // 17052 Black Cat (Normal)
    public const uint AidOvershadowHelper = 26708u;       // SE shared invisible line-stack/target-select helper
    public const uint AidOvershadowResolve = 37658u;      // Line stack resolve (60y x 5y)
    public const uint AidShockwaveShell = 37661u;         // Boss visual shell for Shockwave
    public const uint AidShockwaveCast = 37662u;          // Radial knockback 18y (Omen 350)
    public const uint AidClawfulStack = 37693u;           // Party stack resolve (5y)
    public const uint AidGrimalkinGaleSpread = 37695u;    // 8-player spread resolve (5y)
    public const uint AidBloodyScratch = 37696u;          // Raidwide
    public const uint AidBiscuitMaker = 37706u;           // Single-target tankbuster

    // Mouser (4x4 breakable tile grid, 10x10y each over [80..120] x [80..120]).
    public const uint AidMouserShell = 37651u;
    public const uint AidMouserTelegraphWave1 = 37653u;   // CastType=12, 10x10y, Omen 464 (0.7s cue; +10.35s resolve)
    public const uint AidMouserTelegraphWave2 = 39275u;   // CastType=12, 10x10y, Omen 464 (0.7s cue; +10.35s resolve)
    public const uint AidMouserCrackPulse = 37654u;       // Pre-impact crack pulse (do not double-count)
    public const uint AidMouserResolve = 38053u;          // Authoritative tile hit (10x10y)

    // Elevate and Eviscerate (tethered player slam + 3.65s delayed 10x10y aligned tile impact).
    public const uint AidElevateAndEviscerate = 37655u;
    public const uint AidImpactResolve = 39250u;

    // Leaping One-Two Paw (jump +10y L/R then 180-deg cleaves; 0.5s first cast requires prediction).
    public const uint AidLeapingOneTwoPawLRL = 37663u;
    public const uint AidLeapingOneTwoPawLLR = 37664u;
    public const uint AidLeapingOneTwoPawRRL = 37665u;
    public const uint AidLeapingOneTwoPawRLR = 37666u;
    public const uint AidLeapingOneTwoPawJump1 = 37667u;
    public const uint AidLeapingOneTwoPawAoeRFirst = 37668u;
    public const uint AidLeapingOneTwoPawAoeLSecond = 37669u;
    public const uint AidLeapingOneTwoPawJump2 = 37670u;
    public const uint AidLeapingOneTwoPawAoeRSecond = 37671u;
    public const uint AidLeapingOneTwoPawAoeLFirst = 37672u;

    // Predaceous Pounce (6 charge + 11y circle pairs; Omen 564/565 are early telegraphs).
    public const uint AidPredaceousPounceJumpFirst = 39634u;
    public const uint AidPredaceousPounceJumpRest = 37680u;
    public const uint AidPredaceousPounceCharge1 = 39702u;
    public const uint AidPredaceousPounceCircle1 = 39703u;
    public const uint AidPredaceousPounceCharge2 = 39268u;
    public const uint AidPredaceousPounceCircle2 = 37681u;
    public const uint AidPredaceousPounceTelegraphCharge1 = 37682u;
    public const uint AidPredaceousPounceTelegraphCircle1 = 37683u;
    public const uint AidPredaceousPounceTelegraphCharge2 = 37684u;
    public const uint AidPredaceousPounceTelegraphCircle2 = 37685u;
    public const uint AidPredaceousPounceTelegraphCharge3 = 37686u;
    public const uint AidPredaceousPounceTelegraphCircle3 = 37687u;
    public const uint AidPredaceousPounceTelegraphCharge4 = 37688u;
    public const uint AidPredaceousPounceTelegraphCircle4 = 37689u;
    public const uint AidPredaceousPounceTelegraphCharge5 = 37690u;
    public const uint AidPredaceousPounceTelegraphCircle5 = 37691u;
    public const uint AidPredaceousPounceTelegraphCharge6 = 39630u;
    public const uint AidPredaceousPounceTelegraphCircle6 = 39631u;

    // Verified headmarker IDs (from FFLogs z7Lw2TkPtg8mGqYZ#1 & Ym1RJhaCgjtM4cVG#2).
    public const uint IconClawfulStack = 93u;             // 0x005D
    public const uint IconBiscuitMakerTb = 218u;          // 0x00DA
    public const uint IconGrimalkinGaleSpread = 376u;     // 0x0178

    // Verified tether IDs (from FFLogs z7Lw2TkPtg8mGqYZ#1 & Ym1RJhaCgjtM4cVG#2).
    public const uint TetherCopycat = 12u;                // 0x000C NPC->NPC copycat clone link
    public const uint TetherElevateA = 267u;              // 0x010B Elevate and Eviscerate player tether
    public const uint TetherElevateB = 268u;              // 0x010C Elevate and Eviscerate player tether

    public static readonly Vector2 ArenaCenterXZ = new(100f, 100f);
    public const float ArenaHalfExtentYalms = 20f;
    private const int GridSize = 4;
    private const int TileCount = GridSize * GridSize;
    private const float ArenaMinXZ = 80f;
    private const float TileSize = 10f;
    private const float TileHalfSize = 5f;
    private const ushort ModIdTileCutouts = 10;
    private const short ModPrioTileCutouts = 20;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public M01nbiackcatEncounterScript()
        : base(ArenaBoundsSpec.Rect(ArenaCenterXZ, ArenaHalfExtentYalms, ArenaHalfExtentYalms))
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        b.BaseArena(ArenaBoundsSpec.Rect(ArenaCenterXZ, ArenaHalfExtentYalms, ArenaHalfExtentYalms));
        b.Oid(OidBoss, 10, isBoss: true);
        b.CombatHint(CombatHintKind.TankBuster, actionId: AidBiscuitMaker, statusId: 0u, severity: 4, hintCode: "tankbuster");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidBloodyScratch, statusId: 0u, severity: 3, hintCode: "raidwide");
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        var mouser = new MouserTileComponent(this);
        // Retain shared helper 26708u on Overshadow line stack.
        ActivatePersistentComponent(new LineStackComponent(this, 0u, AidOvershadowResolve, lengthYalms: 60f, halfWidthYalms: 2.5f, durationSec: 5.3f, castActionId: AidOvershadowHelper));
        // Grimalkin Gale: 8-player 5y spread with Headmarker 376 (0x0178).
        ActivatePersistentComponent(new SpreadFromCastComponent(this, AidGrimalkinGaleSpread, 5f, suppressHeadmarkerId: IconGrimalkinGaleSpread));
        // Clawful: party 5y stack with Headmarker 93 (0x005D).
        ActivatePersistentComponent(new StackWithCastComponent(this, AidClawfulStack, 5f, suppressHeadmarkerId: IconClawfulStack, isDonutStack: false, donutInnerRadiusYalms: 0f));
        // Biscuit Maker: single-target tankbuster with Headmarker 218 (0x00DA).
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 4f, actionId: AidBiscuitMaker, iconId: IconBiscuitMakerTb, isTankBuster: true, defaultDurationSec: 5.0f));
        // Shockwave: radial knockback 18y stopped by outer wall.
        ActivatePersistentComponent(new KnockbackComponent(this, AidShockwaveCast, 18f, isRadial: true, ignoreImmunity: false, isDrawIn: false, stopAfterWall: true));
        // Mouser: authoritative MapEffect 4x4 tile durability + +10.35s delayed hit queue.
        ActivatePersistentComponent(mouser);
        // Elevate and Eviscerate: owns tethers 267/268/12 + MapEffect 16..31 aligned Impact 39250 queue + self facing solver.
        ActivatePersistentComponent(new ElevateAndCloneTetherComponent(this, mouser));
        // Predaceous Pounce: owns all 6 telegraph pairs + real 6-jump sequence with resync.
        ActivatePersistentComponent(new PredaceousPounceComponent(this));
        // Leaping One-Two Paw: predicts jump origin and 180-deg cleaves before the 0.5s real first cast.
        ActivatePersistentComponent(new LeapingOneTwoPawComponent(this));
        // Keep normal OneTwoPaw (37641..37646) and QuadrupleCrossing (37647..37650) unowned for AutoHazardSensor.
    }

    internal static Vector2 DirectionFromFacing(float facingRad) => new(MathF.Sin(facingRad), MathF.Cos(facingRad));

    internal static float FacingFromDirection(Vector2 dir) => MathF.Atan2(dir.X, dir.Y);

    internal static int CellIndex(Vector2 pos)
    {
        var dx = pos.X - ArenaCenterXZ.X;
        var dz = pos.Y - ArenaCenterXZ.Y;
        return (CoordinateIndex(dz) << 2) | CoordinateIndex(dx);
    }

    private static int CoordinateIndex(float coord) => coord switch
    {
        < -10f => 0,
        < 0f => 1,
        < 10f => 2,
        _ => 3
    };

    internal static bool TryToTileIndex(Vector2 centerXZ, out int tileIndex)
    {
        var col = (int)MathF.Floor((centerXZ.X - ArenaMinXZ) / TileSize);
        var row = (int)MathF.Floor((centerXZ.Y - ArenaMinXZ) / TileSize);
        if (col < 0 || col >= GridSize || row < 0 || row >= GridSize)
        {
            tileIndex = -1;
            return false;
        }
        tileIndex = row * GridSize + col;
        return true;
    }

    internal static Vector2 CellCenter(int index)
    {
        var x = -15f + 10f * (index & 3);
        var z = -15f + 10f * (index >> 2);
        return new Vector2(ArenaCenterXZ.X + x, ArenaCenterXZ.Y + z);
    }

    internal static bool IsInsideDefaultArena(Vector2 pos) =>
        MathF.Abs(pos.X - ArenaCenterXZ.X) <= ArenaHalfExtentYalms
        && MathF.Abs(pos.Y - ArenaCenterXZ.Y) <= ArenaHalfExtentYalms;

    internal void SetArenaModifierSynced(ushort modifierId, short priority, ArenaModifierOp op, in ArenaBoundsSpec bounds, float requiredPlayerYBelow = float.NaN)
    {
        SetArenaModifier(modifierId, priority, op, in bounds, requiredPlayerYBelow);
        TriggerRuleSystem.UpsertArenaModifier(MechWorld, modifierId, priority, op, in bounds, requiredPlayerYBelow);
        MechWorld.FlushDestroyQueue();
        ArenaCompositionSystem.Run(MechWorld, Blueprint);
        CurrentBounds = MechWorld.EffectiveArenaBounds;
    }

    internal void ClearArenaModifierSynced(ushort modifierId)
    {
        ClearArenaModifier(modifierId);
        var idx = MechWorld.ArenaModifiers.FindByModifierId(modifierId);
        if (idx >= 0)
        {
            MechWorld.MarkDestroyBySlot(MechWorld.ArenaModifiers.DenseToSlot[idx]);
            MechWorld.FlushDestroyQueue();
        }
        ArenaCompositionSystem.Run(MechWorld, Blueprint);
        CurrentBounds = MechWorld.EffectiveArenaBounds;
    }

    /// <summary>
    /// Tracks the 4x4 breakable tile arena (10x10y per tile over [80..120] x [80..120]) via
    /// authoritative MapEffect indices 0x00..0x0F (carving ArenaBoundsSpec.CustomMultiDiff cutouts
    /// with zero duplicate rolling voidzones) and maintains a sorted queue of Mouser tile resolves
    /// scheduled +10.35s after each 0.7s telegraph cue (37653/39275).
    /// </summary>
    private sealed class MouserTileComponent : EncounterComponent
    {
        private const float SnapshotWindowSec = 0.35f;
        private const float ResolveDelayAfterCueSec = 10.35f;
        private const float ActiveWaveGapSec = 0.55f;
        private const float ActiveHorizonSec = 4.5f;
        private const int MaxFutureEmit = 6;
        private const int MaxQueuedTiles = 32;

        private const uint StateDamaged = 0x00020001u;
        private const uint StateDestroyed = 0x00200010u;
        private const uint StateRepairDestroyed = 0x01000004u;
        private const uint StateRepairDamaged = 0x00800004u;
        private const uint StateRepairShort = 0x00080004u;
        private const uint StateResetClear = 0x00040004u;

        private struct QueuedTile
        {
            public int TileIndex;
            public float EndSec;
            public uint ActionId;
        }

        private readonly QueuedTile[] _tiles = new QueuedTile[MaxQueuedTiles];
        private int _tileCount;

        public ushort DamagedMask { get; private set; }
        public ushort DestroyedMask { get; private set; }

        public MouserTileComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            Array.Clear(_tiles);
            _tileCount = 0;
            DamagedMask = 0;
            DestroyedMask = 0;
            if (Module is M01nbiackcatEncounterScript ecs)
                ecs.ClearArenaModifierSynced(ModIdTileCutouts);
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidShockwaveShell);
            sink.RegisterOwnedActionId(AidMouserShell);
            sink.RegisterOwnedActionId(AidMouserTelegraphWave1);
            sink.RegisterOwnedActionId(AidMouserTelegraphWave2);
            sink.RegisterOwnedActionId(AidMouserCrackPulse);
            sink.RegisterOwnedActionId(AidMouserResolve);
        }

        public override void OnMapEffect(in MapEffectEvent mapEffect)
        {
            if (mapEffect.Index > 0x0Fu)
                return;

            var bit = (ushort)(1u << mapEffect.Index);
            switch (mapEffect.State)
            {
                case StateDamaged:
                    DamagedMask |= bit;
                    break;
                case StateDestroyed:
                    DamagedMask &= (ushort)~bit;
                    DestroyedMask |= bit;
                    UpdateBounds();
                    break;
                case StateRepairDestroyed:
                case StateRepairDamaged:
                case StateRepairShort:
                case StateResetClear:
                    DamagedMask &= (ushort)~bit;
                    DestroyedMask &= (ushort)~bit;
                    UpdateBounds();
                    break;
            }
        }

        private void UpdateBounds()
        {
            if (Module is not M01nbiackcatEncounterScript ecs)
                return;

            if (DestroyedMask == 0 || DestroyedMask == 0xFFFF)
            {
                ecs.ClearArenaModifierSynced(ModIdTileCutouts);
                return;
            }

            Span<ArenaCutout> cutouts = stackalloc ArenaCutout[ArenaBoundsSpec.MaxCutouts];
            var count = 0;
            for (var i = 0; i < TileCount; i++)
            {
                if ((DestroyedMask & (1u << i)) != 0u)
                    cutouts[count++] = ArenaCutout.Rect(CellCenter(i), TileHalfSize, TileHalfSize);
            }

            var bounds = ArenaBoundsSpec.CustomMultiDiff(
                ArenaCenterXZ,
                ArenaHalfExtentYalms,
                ArenaHalfExtentYalms,
                cutouts[..count],
                rotationRad: 0f,
                edgeInsetYalms: ArenaBoundsSpec.DefaultEdgeInsetYalms);
            ecs.SetArenaModifierSynced(ModIdTileCutouts, ModPrioTileCutouts, ArenaModifierOp.ReplaceOuter, in bounds);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is not (AidMouserTelegraphWave1 or AidMouserTelegraphWave2))
                return;

            var rawCenter = cast.HasLocation
                ? cast.LocationXZ + DirectionFromFacing(cast.RotationRad) * TileHalfSize
                : caster.PosXZ;
            if (!TryToTileIndex(rawCenter, out var tileIdx))
                return;

            var resolveSec = nowSec + ResolveDelayAfterCueSec;
            // Deduplicate identical cue re-emissions for the same tile within 1.0s.
            for (var i = 0; i < _tileCount; i++)
            {
                if (_tiles[i].TileIndex == tileIdx && MathF.Abs(_tiles[i].EndSec - resolveSec) < 1.0f)
                {
                    _tiles[i].EndSec = resolveSec;
                    _tiles[i].ActionId = cast.ActionId;
                    return;
                }
            }

            InsertSorted(new QueuedTile
            {
                TileIndex = tileIdx,
                EndSec = resolveSec,
                ActionId = cast.ActionId
            });
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidMouserResolve)
                return;

            // ActionEffect 38053 omits CastLocation; caster.PosXZ is already the tile center.
            var rawCenter = cast.HasLocation
                ? cast.LocationXZ + DirectionFromFacing(cast.RotationRad) * TileHalfSize
                : caster.PosXZ;
            if (!TryToTileIndex(rawCenter, out var tileIdx))
                return;

            RemoveEarliestMatching(tileIdx);
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_tileCount == 0)
                return;

            var write = 0;
            for (var i = 0; i < _tileCount; i++)
            {
                if (world.NowSec <= _tiles[i].EndSec + 0.6f)
                    _tiles[write++] = _tiles[i];
            }
            for (var i = write; i < _tileCount; i++)
                _tiles[i] = default;
            _tileCount = write;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (_tileCount == 0)
                return;

            var earliestEndSec = _tiles[0].EndSec;
            var futureEmitted = 0;
            for (var i = 0; i < _tileCount; i++)
            {
                ref readonly var t = ref _tiles[i];
                var center = CellCenter(t.TileIndex);
                var startSec = MathF.Max(world.NowSec, t.EndSec - SnapshotWindowSec);
                var endSec = MathF.Max(startSec + 0.1f, t.EndSec);
                var isActiveWave = t.EndSec <= earliestEndSec + ActiveWaveGapSec
                    || t.EndSec <= world.NowSec + ActiveHorizonSec;

                if (isActiveWave)
                {
                    sink.SubmitHazard(HazardSpec.Rect(
                        originXZ: center,
                        facingRad: 0f,
                        lengthYalms: TileHalfSize,
                        halfWidthYalms: TileHalfSize,
                        startSec: startSec,
                        endSec: endSec,
                        backLengthYalms: TileHalfSize,
                        certainty: HazardCertainty.DeterministicStatic,
                        ownerEntityId: 0UL,
                        id: HazardSpec.InstanceId(AidMouserResolve, (ulong)(uint)(t.TileIndex | ((i & 0xFF) << 8))),
                        dangerWeight: 2.0f,
                        actionId: AidMouserResolve));
                }
                else if (futureEmitted < MaxFutureEmit)
                {
                    futureEmitted++;
                    sink.SubmitFutureHazard(HazardSpec.Rect(
                        originXZ: center,
                        facingRad: 0f,
                        lengthYalms: TileHalfSize,
                        halfWidthYalms: TileHalfSize,
                        startSec: startSec,
                        endSec: endSec,
                        backLengthYalms: TileHalfSize,
                        certainty: HazardCertainty.DeterministicStatic,
                        ownerEntityId: 0UL,
                        id: HazardSpec.InstanceId(AidMouserResolve, (ulong)(uint)(t.TileIndex | ((i & 0xFF) << 8))),
                        dangerWeight: 0.7f,
                        actionId: AidMouserResolve));
                }
            }
        }

        private void InsertSorted(in QueuedTile entry)
        {
            if (_tileCount >= _tiles.Length)
                return;
            var idx = _tileCount++;
            while (idx > 0 && _tiles[idx - 1].EndSec > entry.EndSec)
            {
                _tiles[idx] = _tiles[idx - 1];
                idx--;
            }
            _tiles[idx] = entry;
        }

        private void RemoveEarliestMatching(int tileIdx)
        {
            for (var i = 0; i < _tileCount; i++)
            {
                if (_tiles[i].TileIndex != tileIdx)
                    continue;
                for (var j = i + 1; j < _tileCount; j++)
                    _tiles[j - 1] = _tiles[j];
                _tiles[--_tileCount] = default;
                return;
            }
        }
    }

    /// <summary>
    /// Owns Copycat NPC tether (12) and Elevate and Eviscerate tethers (267/268).
    /// Separates the active cast preview (tracked via MapEffect 16..31) from up to 4 in-flight
    /// aligned 10x10y Impact (39250) resolves so overlapping casts never overwrite an active impact,
    /// and steers facing onto an intact tile when the local player is targeted.
    /// </summary>
    private sealed class ElevateAndCloneTetherComponent : EncounterComponent
    {
        private const float ImpactDelayAfterCastSec = 3.65f;
        private const float SnapshotWindowSec = 0.35f;
        private const float PreviewGraceSec = 0.25f;
        private const float KnockbackDistanceYalms = 10f;
        private const int MaxPendingImpacts = 4;

        private const uint StatePreviewGreen = 0x00020001u;
        private const uint StatePreviewRed = 0x00080010u;
        private const uint StatePreviewOff = 0x00200004u;
        private const uint StateResetClear = 0x00040004u;

        private struct PendingImpact
        {
            public bool Active;
            public ulong TargetEntityId;
            public int TileIndex;
            public float EndSec;
        }

        private readonly MouserTileComponent _mouser;
        private readonly PendingImpact[] _pendingImpacts = new PendingImpact[MaxPendingImpacts];

        private ulong _tetheredPlayerId;
        private bool _castActive;
        private ulong _castTargetId;
        private float _castEndSec;
        private int _previewTileIdx = -1;
        private int _lastClearedPreviewTileIdx = -1;
        private float _lastClearedPreviewSec = float.NegativeInfinity;
        private int _cachedLandingTileIdx = -1;
        private float _lastMapEffectSec;

        public ElevateAndCloneTetherComponent(EncounterModule module, MouserTileComponent mouser)
            : base(module)
        {
            _mouser = mouser;
        }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            Array.Clear(_pendingImpacts);
            _tetheredPlayerId = 0UL;
            _castActive = false;
            _castTargetId = 0UL;
            _castEndSec = 0f;
            _previewTileIdx = -1;
            _lastClearedPreviewTileIdx = -1;
            _lastClearedPreviewSec = float.NegativeInfinity;
            _cachedLandingTileIdx = -1;
            _lastMapEffectSec = 0f;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidElevateAndEviscerate);
            sink.RegisterOwnedActionId(AidImpactResolve);
            sink.RegisterOwnedTetherId(TetherCopycat);
            sink.RegisterOwnedTetherId(TetherElevateA);
            sink.RegisterOwnedTetherId(TetherElevateB);
        }

        public override void OnMapEffect(in MapEffectEvent mapEffect)
        {
            if (mapEffect.Index < 16 || mapEffect.Index > 31)
                return;

            var tileIdx = mapEffect.Index - 16;
            _lastMapEffectSec = mapEffect.ObservedAtSec;
            switch (mapEffect.State)
            {
                case StatePreviewGreen:
                case StatePreviewRed:
                    _previewTileIdx = tileIdx;
                    break;
                case StatePreviewOff:
                case StateResetClear:
                    if (_previewTileIdx == tileIdx)
                    {
                        _lastClearedPreviewTileIdx = tileIdx;
                        _lastClearedPreviewSec = mapEffect.ObservedAtSec;
                        _previewTileIdx = -1;
                    }
                    break;
            }
        }

        public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
        {
            if (tether.TetherId is not (TetherElevateA or TetherElevateB))
                return;
            _tetheredPlayerId = source.DataId == OidBoss ? tether.TargetEntityId : source.EntityId;
        }

        public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
        {
            if (tether.TetherId != 0u && tether.TetherId is not (TetherElevateA or TetherElevateB))
                return;
            var otherId = source.DataId == OidBoss ? tether.TargetEntityId : source.EntityId;
            if (otherId == _tetheredPlayerId
                || (tether.TetherId == 0u && tether.TargetEntityId == 0UL && (source.DataId == OidBoss || source.EntityId == _tetheredPlayerId)))
                _tetheredPlayerId = 0UL;
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidElevateAndEviscerate)
                return;

            var targetId = cast.TargetEntityId != 0UL && cast.TargetEntityId != caster.EntityId
                ? cast.TargetEntityId
                : _tetheredPlayerId;
            if (targetId == 0UL)
                return;

            // Preserve any MapEffect 16..31 preview that arrived just before CastStarted.
            _castActive = true;
            _castTargetId = targetId;
            _castEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 7.7f;
            _cachedLandingTileIdx = -1;
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidElevateAndEviscerate)
            {
                LockCurrentCastToPendingImpact(in caster, in cast, nowSec);
            }
            else if (cast.ActionId == AidImpactResolve)
            {
                var pos = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                if (TryToTileIndex(pos, out var tileIdx))
                    RemovePendingImpact(tileIdx);
                else
                    RemoveEarliestPendingImpact();
            }
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidElevateAndEviscerate)
                LockCurrentCastToPendingImpact(in caster, in cast, nowSec);
        }

        public override void OnCastCancelled(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidElevateAndEviscerate)
                return;
            _castActive = false;
            _castTargetId = 0UL;
            _castEndSec = 0f;
            _previewTileIdx = -1;
            _lastClearedPreviewTileIdx = -1;
            _lastClearedPreviewSec = float.NegativeInfinity;
            _cachedLandingTileIdx = -1;
        }

        private void LockCurrentCastToPendingImpact(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (!_castActive)
                return;

            var targetId = cast.TargetEntityId != 0UL && cast.TargetEntityId != caster.EntityId
                ? cast.TargetEntityId
                : (_castTargetId != 0UL ? _castTargetId : _tetheredPlayerId);

            var tileIdx = _previewTileIdx;
            if (tileIdx < 0 && _lastClearedPreviewTileIdx >= 0 && nowSec - _lastClearedPreviewSec <= PreviewGraceSec)
                tileIdx = _lastClearedPreviewTileIdx;
            if (tileIdx < 0)
                tileIdx = _cachedLandingTileIdx;

            if (tileIdx >= 0 && targetId != 0UL)
                EnqueuePendingImpact(targetId, tileIdx, nowSec + ImpactDelayAfterCastSec);

            _castActive = false;
            _castTargetId = 0UL;
            _castEndSec = 0f;
            _previewTileIdx = -1;
            _cachedLandingTileIdx = -1;
        }

        private void EnqueuePendingImpact(ulong targetId, int tileIdx, float endSec)
        {
            var freeSlot = -1;
            var oldestSlot = 0;
            var oldestEnd = float.PositiveInfinity;
            for (var i = 0; i < MaxPendingImpacts; i++)
            {
                if (!_pendingImpacts[i].Active)
                {
                    if (freeSlot < 0)
                        freeSlot = i;
                    continue;
                }
                if (_pendingImpacts[i].EndSec < oldestEnd)
                {
                    oldestEnd = _pendingImpacts[i].EndSec;
                    oldestSlot = i;
                }
            }
            var slot = freeSlot >= 0 ? freeSlot : oldestSlot;
            _pendingImpacts[slot] = new PendingImpact
            {
                Active = true,
                TargetEntityId = targetId,
                TileIndex = tileIdx,
                EndSec = endSec
            };
        }

        private void RemovePendingImpact(int tileIdx)
        {
            var bestIdx = -1;
            var bestEnd = float.PositiveInfinity;
            for (var i = 0; i < MaxPendingImpacts; i++)
            {
                if (!_pendingImpacts[i].Active || _pendingImpacts[i].TileIndex != tileIdx)
                    continue;
                if (_pendingImpacts[i].EndSec < bestEnd)
                {
                    bestEnd = _pendingImpacts[i].EndSec;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0)
                _pendingImpacts[bestIdx] = default;
            else
                RemoveEarliestPendingImpact();
        }

        private void RemoveEarliestPendingImpact()
        {
            var bestIdx = -1;
            var bestEnd = float.PositiveInfinity;
            for (var i = 0; i < MaxPendingImpacts; i++)
            {
                if (!_pendingImpacts[i].Active)
                    continue;
                if (_pendingImpacts[i].EndSec < bestEnd)
                {
                    bestEnd = _pendingImpacts[i].EndSec;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0)
                _pendingImpacts[bestIdx] = default;
        }

        public override void Update(in EncounterWorldView world)
        {
            for (var i = 0; i < MaxPendingImpacts; i++)
            {
                if (_pendingImpacts[i].Active && world.NowSec > _pendingImpacts[i].EndSec + 0.6f)
                    _pendingImpacts[i] = default;
            }

            if (_castActive && world.NowSec > _castEndSec + 1.5f)
            {
                _castActive = false;
                _castTargetId = 0UL;
                _castEndSec = 0f;
                _previewTileIdx = -1;
                _cachedLandingTileIdx = -1;
                return;
            }

            if (_castActive && _castTargetId != 0UL && world.TryFindActor(_castTargetId, out var target))
            {
                var landingPos = target.PosXZ + DirectionFromFacing(target.FacingRad) * KnockbackDistanceYalms;
                if (IsInsideDefaultArena(landingPos) && TryToTileIndex(landingPos, out var tileIdx))
                    _cachedLandingTileIdx = tileIdx;
            }

            if (!_castActive && _previewTileIdx >= 0 && world.NowSec - _lastMapEffectSec > 10f)
                _previewTileIdx = -1;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            // 1) In-flight resolved impacts stay fixed on their locked grid tiles regardless of player motion.
            for (var i = 0; i < MaxPendingImpacts; i++)
            {
                ref readonly var impact = ref _pendingImpacts[i];
                if (!impact.Active || impact.TargetEntityId == world.Player.EntityId)
                    continue;

                var startSec = MathF.Max(world.NowSec, impact.EndSec - SnapshotWindowSec);
                var endSec = MathF.Max(startSec + 0.1f, impact.EndSec);
                sink.SubmitHazard(HazardSpec.Rect(
                    originXZ: CellCenter(impact.TileIndex),
                    facingRad: 0f,
                    lengthYalms: TileHalfSize,
                    halfWidthYalms: TileHalfSize,
                    startSec: startSec,
                    endSec: endSec,
                    backLengthYalms: TileHalfSize,
                    certainty: HazardCertainty.DeterministicStatic,
                    ownerEntityId: 0UL,
                    id: HazardSpec.InstanceId(AidImpactResolve, (ulong)(uint)(impact.TileIndex | (i << 8))),
                    dangerWeight: 2.0f,
                    actionId: AidImpactResolve));
            }

            // 2) Active cast preview / self landing facing solver.
            if (!_castActive || _castTargetId == 0UL)
                return;

            if (_castTargetId == world.Player.EntityId)
            {
                EmitSelfFacingSolver(in world, sink);
                return;
            }

            var previewTile = _previewTileIdx >= 0 ? _previewTileIdx : _cachedLandingTileIdx;
            if (previewTile < 0)
                return;

            var endPreview = MathF.Max(world.NowSec + 0.1f, _castEndSec + ImpactDelayAfterCastSec);
            var startPreview = MathF.Max(world.NowSec, endPreview - SnapshotWindowSec);
            sink.SubmitHazard(HazardSpec.Rect(
                originXZ: CellCenter(previewTile),
                facingRad: 0f,
                lengthYalms: TileHalfSize,
                halfWidthYalms: TileHalfSize,
                startSec: startPreview,
                endSec: endPreview,
                backLengthYalms: TileHalfSize,
                certainty: HazardCertainty.AllyOwnedDynamic,
                ownerEntityId: _castTargetId,
                id: HazardSpec.InstanceId(AidImpactResolve, (ulong)(uint)(previewTile | (1 << 16))),
                dangerWeight: 1.5f,
                actionId: AidImpactResolve));
        }

        private void EmitSelfFacingSolver(in EncounterWorldView world, IMechanicSink sink)
        {
            var selfMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8;
            var damagedMask = _mouser.DamagedMask;
            var destroyedMask = _mouser.DestroyedMask;

            // Treat cracked tiles as forbidden landing targets for the elevated player.
            for (var i = 0; i < TileCount; i++)
            {
                if ((damagedMask & (1u << i)) == 0u)
                    continue;
                sink.SubmitHazard(HazardSpec.Rect(
                    originXZ: CellCenter(i),
                    facingRad: 0f,
                    lengthYalms: TileHalfSize,
                    halfWidthYalms: TileHalfSize,
                    startSec: world.NowSec,
                    endSec: MathF.Max(world.NowSec + 0.5f, _castEndSec + ImpactDelayAfterCastSec),
                    backLengthYalms: TileHalfSize,
                    certainty: HazardCertainty.DeterministicStatic,
                    ownerEntityId: 0UL,
                    id: HazardSpec.InstanceId(AidImpactResolve, (ulong)(uint)(i | (2 << 16))),
                    dangerWeight: 3.0f,
                    actionId: AidImpactResolve));
            }

            var solvedFacing = SolveIntactTileLandingFacing(
                world.Player.PosXZ,
                world.Player.FacingRad,
                damagedMask,
                destroyedMask,
                out var launchPos,
                out var canLandFromCurrent);

            if (!canLandFromCurrent)
            {
                sink.SubmitGoal(new GoalHintSpec
                {
                    Kind = GoalHintKind.PointAnchor,
                    TargetXZ = launchPos,
                    RadiusYalms = 2.5f,
                    TargetPartyMask = selfMask,
                    Weight = 5.0f,
                    StartSec = world.NowSec,
                    EndSec = _castEndSec,
                    IsMandatory = true
                });
            }

            sink.SubmitKinematicsOverride(new KinematicsSpec
            {
                Kind = KinematicsKind.ForcedMarch,
                ActionId = AidElevateAndEviscerate,
                OriginXZ = world.Player.PosXZ,
                DirectionRad = solvedFacing,
                MarchDirectionOffsetRad = 0f,
                SolveOptimalFacing = false,
                DistanceYalms = KnockbackDistanceYalms,
                StartSec = world.NowSec,
                EndSec = _castEndSec,
                TargetPartyMask = selfMask
            });

            sink.SubmitKinematicsOverride(new KinematicsSpec
            {
                Kind = KinematicsKind.Knockback,
                ActionId = AidElevateAndEviscerate,
                OriginXZ = world.Player.PosXZ,
                DirectionRad = solvedFacing,
                DistanceYalms = KnockbackDistanceYalms,
                StartSec = world.NowSec,
                EndSec = _castEndSec,
                IsRadial = false,
                ImmuneCanNegate = false,
                TargetPartyMask = selfMask
            });
        }

        private static bool IsSafeLandingPoint(Vector2 pos, ushort unsafeMask)
        {
            if (MathF.Abs(pos.X - ArenaCenterXZ.X) > ArenaHalfExtentYalms - 1.2f
                || MathF.Abs(pos.Y - ArenaCenterXZ.Y) > ArenaHalfExtentYalms - 1.2f)
            {
                return false;
            }
            var cell = CellIndex(pos);
            return (unsafeMask & (1u << cell)) == 0u;
        }

        private static float ScoreLandingPoint(Vector2 landing, float candFacing, float currentFacing, ushort unsafeMask)
        {
            if (!IsSafeLandingPoint(landing, unsafeMask))
                return float.NegativeInfinity;
            var cellCenter = CellCenter(CellIndex(landing));
            var edgeClearance = TileHalfSize - MathF.Max(MathF.Abs(landing.X - cellCenter.X), MathF.Abs(landing.Y - cellCenter.Y));
            var turnDelta = MathF.Abs(MechanicsMath.NormalizeSignedAngle(candFacing - currentFacing));
            return edgeClearance * 2.0f - turnDelta * 0.35f;
        }

        private static float SolveIntactTileLandingFacing(
            Vector2 playerPos,
            float currentFacing,
            ushort damagedMask,
            ushort destroyedMask,
            out Vector2 bestLaunchPos,
            out bool canLandFromCurrent)
        {
            var unsafeMask = (ushort)(damagedMask | destroyedMask);
            var normCurrent = float.IsFinite(currentFacing) ? MechanicsMath.NormalizeSignedAngle(currentFacing) : 0f;
            var bestFacing = MechanicsMath.FacingBetween(playerPos, ArenaCenterXZ);
            var bestScore = float.NegativeInfinity;
            const int Samples = 36;

            for (var s = 0; s < Samples; s++)
            {
                var ang = MechanicsMath.NormalizeSignedAngle(s * (MechanicsMath.TwoPi / Samples));
                var landing = playerPos + DirectionFromFacing(ang) * KnockbackDistanceYalms;
                var score = ScoreLandingPoint(landing, ang, normCurrent, unsafeMask);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestFacing = ang;
                }
            }

            if (bestScore > float.NegativeInfinity)
            {
                canLandFromCurrent = true;
                bestLaunchPos = playerPos;
                return bestFacing;
            }

            canLandFromCurrent = false;
            bestLaunchPos = ArenaCenterXZ;
            var bestLaunchDistSq = float.MaxValue;
            for (var i = 0; i < TileCount; i++)
            {
                if ((destroyedMask & (1u << i)) != 0u)
                    continue;
                var candLaunch = CellCenter(i);
                var candBestScore = float.NegativeInfinity;
                var candBestFacing = bestFacing;
                for (var s = 0; s < 16; s++)
                {
                    var ang = MechanicsMath.NormalizeSignedAngle(s * (MechanicsMath.TwoPi / 16f));
                    var landing = candLaunch + DirectionFromFacing(ang) * KnockbackDistanceYalms;
                    var score = ScoreLandingPoint(landing, ang, normCurrent, unsafeMask);
                    if (score > candBestScore)
                    {
                        candBestScore = score;
                        candBestFacing = ang;
                    }
                }
                if (candBestScore <= float.NegativeInfinity)
                    continue;

                var distSq = Vector2.DistanceSquared(playerPos, candLaunch);
                if (distSq < bestLaunchDistSq)
                {
                    bestLaunchDistSq = distSq;
                    bestLaunchPos = candLaunch;
                    bestFacing = candBestFacing;
                }
            }

            return bestFacing;
        }
    }

    /// <summary>
    /// Tracks Predaceous Pounce 6-pair charge/circle sequence. Owns all early telegraph casts
    /// (Omen 564/565) so AutoHazardSensor never dodges 12s-early cues, schedules true hit timings
    /// (base + 13.45s + pair * 1.15s charge, +0.50s circle), and resyncs/pops on real casts.
    /// </summary>
    private sealed class PredaceousPounceComponent : EncounterComponent
    {
        private const float SnapshotWindowSec = 0.35f;
        private const float FirstChargeOffsetSec = 13.45f;
        private const float FirstCircleOffsetSec = 13.95f;
        private const float PairIntervalSec = 1.15f;
        private const float ChargeHalfWidth = 3f;
        private const float CircleRadius = 11f;

        private struct PounceEntry
        {
            public bool IsRect;
            public Vector2 OriginXZ;
            public float FacingRad;
            public float LengthOrRadius;
            public float HalfWidth;
            public float EndSec;
            public uint ActionId;
        }

        private readonly PounceEntry[] _entries = new PounceEntry[12];
        private int _count;

        public PredaceousPounceComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            _count = 0;
            Array.Clear(_entries);
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidPredaceousPounceJumpFirst);
            sink.RegisterOwnedActionId(AidPredaceousPounceJumpRest);
            sink.RegisterOwnedActionId(AidPredaceousPounceCharge1);
            sink.RegisterOwnedActionId(AidPredaceousPounceCircle1);
            sink.RegisterOwnedActionId(AidPredaceousPounceCharge2);
            sink.RegisterOwnedActionId(AidPredaceousPounceCircle2);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCharge1);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCircle1);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCharge2);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCircle2);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCharge3);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCircle3);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCharge4);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCircle4);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCharge5);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCircle5);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCharge6);
            sink.RegisterOwnedActionId(AidPredaceousPounceTelegraphCircle6);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (TryGetTelegraphPair(cast.ActionId, out var pairIdx, out var isRect))
            {
                var endSec = nowSec + (isRect ? FirstChargeOffsetSec : FirstCircleOffsetSec) + pairIdx * PairIntervalSec;
                InsertSorted(BuildEntry(in caster, in cast, isRect, endSec));
                return;
            }

            if (cast.ActionId is AidPredaceousPounceCharge1 or AidPredaceousPounceCharge2)
            {
                ResyncOrInsert(isRect: true, BuildEntry(in caster, in cast, isRect: true, cast.EndSec > nowSec ? cast.EndSec : nowSec + 0.7f));
            }
            else if (cast.ActionId is AidPredaceousPounceCircle1 or AidPredaceousPounceCircle2)
            {
                ResyncOrInsert(isRect: false, BuildEntry(in caster, in cast, isRect: false, cast.EndSec > nowSec ? cast.EndSec : nowSec + 1.2f));
            }
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is AidPredaceousPounceCharge1 or AidPredaceousPounceCharge2)
                RemoveEarliestByShape(isRect: true);
            else if (cast.ActionId is AidPredaceousPounceCircle1 or AidPredaceousPounceCircle2)
                RemoveEarliestByShape(isRect: false);
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_count == 0)
                return;
            var write = 0;
            for (var i = 0; i < _count; i++)
            {
                if (world.NowSec <= _entries[i].EndSec + 0.5f)
                    _entries[write++] = _entries[i];
            }
            for (var i = write; i < _count; i++)
                _entries[i] = default;
            _count = write;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            var limit = Math.Min(_count, 6);
            for (var i = 0; i < limit; i++)
            {
                ref readonly var e = ref _entries[i];
                var startSec = MathF.Max(world.NowSec, e.EndSec - SnapshotWindowSec);
                var endSec = MathF.Max(startSec + 0.1f, e.EndSec);
                var spec = e.IsRect
                    ? HazardSpec.Rect(
                        e.OriginXZ,
                        e.FacingRad,
                        e.LengthOrRadius,
                        e.HalfWidth,
                        startSec,
                        endSec,
                        backLengthYalms: 0f,
                        certainty: HazardCertainty.DeterministicStatic,
                        ownerEntityId: 0UL,
                        id: HazardSpec.InstanceId(e.ActionId, (ulong)i),
                        dangerWeight: i < 2 ? 1.5f : 0.6f,
                        actionId: e.ActionId)
                    : HazardSpec.Circle(
                        e.OriginXZ,
                        e.LengthOrRadius,
                        startSec,
                        endSec,
                        HazardCertainty.DeterministicStatic,
                        0UL,
                        HazardSpec.InstanceId(e.ActionId, (ulong)i),
                        dangerWeight: i < 2 ? 1.5f : 0.6f,
                        actionId: e.ActionId);
                if (i < 2)
                    sink.SubmitHazard(in spec);
                else
                    sink.SubmitFutureHazard(in spec);
            }
        }

        private static PounceEntry BuildEntry(in EncounterActor caster, in ActorCastInfo cast, bool isRect, float endSec)
        {
            if (isRect)
            {
                var target = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                var delta = target - caster.PosXZ;
                var len = delta.Length();
                var facing = delta.LengthSquared() > 1e-4f ? FacingFromDirection(delta) : cast.RotationRad;
                return new PounceEntry
                {
                    IsRect = true,
                    OriginXZ = caster.PosXZ,
                    FacingRad = facing,
                    LengthOrRadius = len,
                    HalfWidth = ChargeHalfWidth,
                    EndSec = endSec,
                    ActionId = cast.ActionId
                };
            }

            return new PounceEntry
            {
                IsRect = false,
                OriginXZ = cast.HasLocation ? cast.LocationXZ : caster.PosXZ,
                FacingRad = 0f,
                LengthOrRadius = CircleRadius,
                HalfWidth = 0f,
                EndSec = endSec,
                ActionId = cast.ActionId
            };
        }

        private static bool TryGetTelegraphPair(uint actionId, out int pairIdx, out bool isRect)
        {
            switch (actionId)
            {
                case AidPredaceousPounceTelegraphCharge1: pairIdx = 0; isRect = true; return true;
                case AidPredaceousPounceTelegraphCircle1: pairIdx = 0; isRect = false; return true;
                case AidPredaceousPounceTelegraphCharge2: pairIdx = 1; isRect = true; return true;
                case AidPredaceousPounceTelegraphCircle2: pairIdx = 1; isRect = false; return true;
                case AidPredaceousPounceTelegraphCharge3: pairIdx = 2; isRect = true; return true;
                case AidPredaceousPounceTelegraphCircle3: pairIdx = 2; isRect = false; return true;
                case AidPredaceousPounceTelegraphCharge4: pairIdx = 3; isRect = true; return true;
                case AidPredaceousPounceTelegraphCircle4: pairIdx = 3; isRect = false; return true;
                case AidPredaceousPounceTelegraphCharge5: pairIdx = 4; isRect = true; return true;
                case AidPredaceousPounceTelegraphCircle5: pairIdx = 4; isRect = false; return true;
                case AidPredaceousPounceTelegraphCharge6: pairIdx = 5; isRect = true; return true;
                case AidPredaceousPounceTelegraphCircle6: pairIdx = 5; isRect = false; return true;
                default: pairIdx = -1; isRect = false; return false;
            }
        }

        private void ResyncOrInsert(bool isRect, in PounceEntry updated)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_entries[i].IsRect != isRect)
                    continue;
                _entries[i] = updated;
                SortEntries();
                return;
            }
            InsertSorted(in updated);
        }

        private void RemoveEarliestByShape(bool isRect)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_entries[i].IsRect != isRect)
                    continue;
                for (var j = i + 1; j < _count; j++)
                    _entries[j - 1] = _entries[j];
                _entries[--_count] = default;
                return;
            }
        }

        private void InsertSorted(in PounceEntry entry)
        {
            if (_count >= _entries.Length)
                return;
            var idx = _count++;
            while (idx > 0 && _entries[idx - 1].EndSec > entry.EndSec)
            {
                _entries[idx] = _entries[idx - 1];
                idx--;
            }
            _entries[idx] = entry;
        }

        private void SortEntries()
        {
            for (var i = 1; i < _count; i++)
            {
                var cur = _entries[i];
                var j = i - 1;
                while (j >= 0 && _entries[j].EndSec > cur.EndSec)
                {
                    _entries[j + 1] = _entries[j];
                    j--;
                }
                _entries[j + 1] = cur;
            }
        }
    }

    /// <summary>
    /// Predicts Leaping One-Two Paw (37663..37666) jump origin (+10y L/R) and both 180-deg cleaves
    /// ahead of the 0.5s real first cleave cast (37668/37672), then resyncs and clears on real casts.
    /// Mapping verified via Lumina AnimationStart/AnimationEnd/VFX and live T1225 log (37664).
    /// </summary>
    private sealed class LeapingOneTwoPawComponent : EncounterComponent
    {
        private const float CleaveRadius = 60f;
        private const float CleaveHalfAngle = 90f * DegToRad;
        private const float JumpDistanceYalms = 10f;
        private const float FirstCleaveOffsetSec = 1.75f;
        private const float SecondCleaveOffsetSec = 3.75f;
        private const float SnapshotWindowSec = 0.35f;

        private struct CleaveEntry
        {
            public Vector2 OriginXZ;
            public float FacingRad;
            public float EndSec;
            public uint ActionId;
        }

        private readonly CleaveEntry[] _cleaves = new CleaveEntry[4];
        private int _count;

        public LeapingOneTwoPawComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            _count = 0;
            Array.Clear(_cleaves);
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawLRL);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawLLR);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawRRL);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawRLR);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawJump1);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawJump2);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawAoeRFirst);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawAoeLSecond);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawAoeRSecond);
            sink.RegisterOwnedActionId(AidLeapingOneTwoPawAoeLFirst);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            switch (cast.ActionId)
            {
                case AidLeapingOneTwoPawLRL:
                    QueuePair(caster.PosXZ, cast.RotationRad, +MathF.PI * 0.5f, -MathF.PI * 0.5f, cast.EndSec, nowSec, AidLeapingOneTwoPawAoeRFirst, AidLeapingOneTwoPawAoeLSecond);
                    break;
                case AidLeapingOneTwoPawLLR:
                    QueuePair(caster.PosXZ, cast.RotationRad, +MathF.PI * 0.5f, +MathF.PI * 0.5f, cast.EndSec, nowSec, AidLeapingOneTwoPawAoeLFirst, AidLeapingOneTwoPawAoeRSecond);
                    break;
                case AidLeapingOneTwoPawRRL:
                    QueuePair(caster.PosXZ, cast.RotationRad, -MathF.PI * 0.5f, -MathF.PI * 0.5f, cast.EndSec, nowSec, AidLeapingOneTwoPawAoeRFirst, AidLeapingOneTwoPawAoeLSecond);
                    break;
                case AidLeapingOneTwoPawRLR:
                    QueuePair(caster.PosXZ, cast.RotationRad, -MathF.PI * 0.5f, +MathF.PI * 0.5f, cast.EndSec, nowSec, AidLeapingOneTwoPawAoeLFirst, AidLeapingOneTwoPawAoeRSecond);
                    break;
                case AidLeapingOneTwoPawAoeRFirst:
                case AidLeapingOneTwoPawAoeLSecond:
                case AidLeapingOneTwoPawAoeRSecond:
                case AidLeapingOneTwoPawAoeLFirst:
                    UpsertCleave(new CleaveEntry
                    {
                        OriginXZ = cast.HasLocation ? cast.LocationXZ : caster.PosXZ,
                        FacingRad = cast.RotationRad,
                        EndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 0.5f,
                        ActionId = cast.ActionId
                    });
                    break;
            }
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is AidLeapingOneTwoPawAoeRFirst or AidLeapingOneTwoPawAoeLSecond or AidLeapingOneTwoPawAoeRSecond or AidLeapingOneTwoPawAoeLFirst)
                RemoveByActionId(cast.ActionId);
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is AidLeapingOneTwoPawAoeRFirst or AidLeapingOneTwoPawAoeLSecond or AidLeapingOneTwoPawAoeRSecond or AidLeapingOneTwoPawAoeLFirst)
                RemoveByActionId(cast.ActionId);
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_count == 0)
                return;
            var write = 0;
            for (var i = 0; i < _count; i++)
            {
                if (world.NowSec <= _cleaves[i].EndSec + 0.5f)
                    _cleaves[write++] = _cleaves[i];
            }
            for (var i = write; i < _count; i++)
                _cleaves[i] = default;
            _count = write;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (_count == 0)
                return;

            var max = Math.Min(_count, 2);
            for (var i = 0; i < max; i++)
            {
                ref readonly var c = ref _cleaves[i];
                var startSec = MathF.Max(world.NowSec, c.EndSec - SnapshotWindowSec);
                var endSec = MathF.Max(startSec + 0.1f, c.EndSec);
                var spec = HazardSpec.Cone(
                    c.OriginXZ,
                    c.FacingRad,
                    CleaveRadius,
                    CleaveHalfAngle,
                    startSec,
                    endSec,
                    HazardCertainty.DeterministicStatic,
                    0UL,
                    HazardSpec.InstanceId(c.ActionId, (ulong)i),
                    dangerWeight: i == 0 ? 1.5f : 0.7f,
                    actionId: c.ActionId);
                if (i == 0)
                    sink.SubmitHazard(in spec);
                else
                    sink.SubmitFutureHazard(in spec);
            }
        }

        private void QueuePair(Vector2 bossPos, float bossRot, float jumpDirRad, float firstCleaveDirRad, float castEndSec, float nowSec, uint firstAid, uint secondAid)
        {
            _count = 0;
            Array.Clear(_cleaves);
            var jumpOrigin = bossPos + DirectionFromFacing(bossRot + jumpDirRad) * JumpDistanceYalms;
            var baseEnd = castEndSec > nowSec ? castEndSec : nowSec + 6.7f;
            UpsertCleave(new CleaveEntry
            {
                OriginXZ = jumpOrigin,
                FacingRad = MechanicsMath.NormalizeSignedAngle(bossRot + firstCleaveDirRad),
                EndSec = baseEnd + FirstCleaveOffsetSec,
                ActionId = firstAid
            });
            UpsertCleave(new CleaveEntry
            {
                OriginXZ = jumpOrigin,
                FacingRad = MechanicsMath.NormalizeSignedAngle(bossRot - firstCleaveDirRad),
                EndSec = baseEnd + SecondCleaveOffsetSec,
                ActionId = secondAid
            });
        }

        private void UpsertCleave(in CleaveEntry entry)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_cleaves[i].ActionId == entry.ActionId)
                {
                    _cleaves[i] = entry;
                    SortCleaves();
                    return;
                }
            }
            if (_count >= _cleaves.Length)
                return;
            _cleaves[_count++] = entry;
            SortCleaves();
        }

        private void RemoveByActionId(uint actionId)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_cleaves[i].ActionId != actionId)
                    continue;
                for (var j = i + 1; j < _count; j++)
                    _cleaves[j - 1] = _cleaves[j];
                _cleaves[--_count] = default;
                return;
            }
        }

        private void SortCleaves()
        {
            for (var i = 1; i < _count; i++)
            {
                var cur = _cleaves[i];
                var j = i - 1;
                while (j >= 0 && _cleaves[j].EndSec > cur.EndSec)
                {
                    _cleaves[j + 1] = _cleaves[j];
                    j--;
                }
                _cleaves[j + 1] = cur;
            }
        }
    }
}
