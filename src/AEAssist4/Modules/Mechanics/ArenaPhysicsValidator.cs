using System.Numerics;
using AEAssist4.Framework.Log;

namespace AEAssist4.Mechanics;

/// <summary>
/// 脚本声明场地边界与实时物理地面交叉验证器（单线程、热路径零堆分配）：
/// 在首领战且首轮物理扫描完成后持续比对三类不一致，超持续阈值且过 15s 冷却后写入 <c>trust.arena_mismatch</c> 告警。
/// </summary>
public sealed class ArenaPhysicsValidator
{
    /// <summary>脚本判界外但物理地面实心的事件类型名。</summary>
    public const string KindScriptOutsideFloorSolid = "script_outside_but_floor_solid";

    /// <summary>脚本判可行走但物理地面缺失的事件类型名。</summary>
    public const string KindScriptWalkableFloorMissing = "script_walkable_but_floor_missing";

    /// <summary>脚本判挖洞但物理地面实心的事件类型名。</summary>
    public const string KindScriptCutoutFloorSolid = "script_cutout_but_floor_solid";

    /// <summary>脚本判界外但物理地面实心的持续触发阈值（秒）。</summary>
    public const float OutsideFloorSolidThresholdSec = 1.5f;

    /// <summary>脚本判可行走但物理地面缺失的持续触发阈值（秒）。</summary>
    public const float WalkableFloorMissingThresholdSec = 1.5f;

    /// <summary>脚本判挖洞但物理地面实心的持续触发阈值（秒）。</summary>
    public const float CutoutFloorSolidThresholdSec = 2.0f;

    /// <summary>同类不匹配告警最小冷却间隔（秒）。</summary>
    public const float CooldownSec = 15.0f;

    private const float OutsideMarginYalms = 0.5f;
    private const float InsideBlockedMarginYalms = 1.5f;
    private const float PlayerOnMissingFloorMarginYalms = 1.0f;
    private const int MinInsideBlockedCellsForMismatch = 3;
    private const float CutoutSolidMarginYalms = 0.5f;

    private MismatchTracker _outsideSolid;
    private MismatchTracker _walkableMissing;
    private MismatchTracker _cutoutSolid;

    /// <summary>累计上报的场地不一致告警次数。</summary>
    public int MismatchCount { get; private set; }

    /// <summary>最近一次上报的不一致类型名称（无告警时为空串）。</summary>
    public string LastMismatchKind { get; private set; } = string.Empty;

    /// <summary>清空三类不一致计时器、冷却状态与累计诊断读数。</summary>
    public void Reset()
    {
        _outsideSolid = default;
        _walkableMissing = default;
        _cutoutSolid = default;
        MismatchCount = 0;
        LastMismatchKind = string.Empty;
    }

    /// <summary>单帧观测脚本场地边界与实时物理地面一致性，并在满足持续时间与冷却时输出结构化告警。</summary>
    public void Observe(
        in ArenaBounds arena,
        DynamicFloorGrid floorGrid,
        Vector2 playerXZ,
        float nowSec,
        bool inCombat,
        bool bossEngaged,
        string? dutyKey,
        string? stageId)
    {
        if (!inCombat || !bossEngaged || arena.IsUnbounded || floorGrid is not { HasData: true, HasCompletedInitialScan: true })
        {
            ClearTimersOnly();
            return;
        }

        if (!float.IsFinite(playerXZ.X) || !float.IsFinite(playerXZ.Y) || !float.IsFinite(nowSec))
            return;

        var cellState = floorGrid.GetCellState(playerXZ);
        var signedInside = arena.SignedDistanceInside(playerXZ, applyPlayerInset: false);
        var arenaKind = arena.Kind.ToString();

        // 1. 脚本判界外，但玩家脚下物理地面为实心 Walkable。
        var isOutsideButSolid = signedInside < -OutsideMarginYalms && cellState == DynamicFloorCellState.Walkable;
        EvaluateTracker(
            ref _outsideSolid,
            isOutsideButSolid,
            nowSec,
            OutsideFloorSolidThresholdSec,
            KindScriptOutsideFloorSolid,
            dutyKey,
            stageId,
            playerXZ,
            signedInside,
            insideBlockedCells: 0,
            arenaKind);

        // 2. 脚本判可行走，但脚下或场地内部大面积物理地面缺失（Blocked）。
        var insideBlockedCells = CountInsideBlockedCells(in arena, floorGrid);
        var isWalkableButMissing =
            insideBlockedCells >= MinInsideBlockedCellsForMismatch
            || (signedInside > PlayerOnMissingFloorMarginYalms && cellState == DynamicFloorCellState.Blocked);
        EvaluateTracker(
            ref _walkableMissing,
            isWalkableButMissing,
            nowSec,
            WalkableFloorMissingThresholdSec,
            KindScriptWalkableFloorMissing,
            dutyKey,
            stageId,
            playerXZ,
            signedInside,
            insideBlockedCells,
            arenaKind);

        // 3. 脚本 Composite 场地声明挖洞，但玩家正站在洞内实心物理地面上。
        var isCutoutButSolid = false;
        if (arena.Kind == ArenaBoundsKind.Composite && cellState == DynamicFloorCellState.Walkable)
        {
            var holes = arena.Holes;
            for (var i = 1; i < holes.Length; i++)
            {
                if (holes[i].SignedDistanceInside(playerXZ, applyPlayerInset: false) > CutoutSolidMarginYalms)
                {
                    isCutoutButSolid = true;
                    break;
                }
            }
        }
        EvaluateTracker(
            ref _cutoutSolid,
            isCutoutButSolid,
            nowSec,
            CutoutFloorSolidThresholdSec,
            KindScriptCutoutFloorSolid,
            dutyKey,
            stageId,
            playerXZ,
            signedInside,
            insideBlockedCells,
            arenaKind);
    }

    private void EvaluateTracker(
        ref MismatchTracker tracker,
        bool active,
        float nowSec,
        float thresholdSec,
        string kind,
        string? dutyKey,
        string? stageId,
        Vector2 playerXZ,
        float signedInside,
        int insideBlockedCells,
        string arenaKind)
    {
        if (!active)
        {
            tracker.IsActive = false;
            tracker.StartSec = 0f;
            return;
        }

        if (!tracker.IsActive)
        {
            tracker.IsActive = true;
            tracker.StartSec = nowSec;
            return;
        }

        var durationSec = nowSec - tracker.StartSec;
        if (durationSec < thresholdSec)
            return;

        if (tracker.HasLogged && (nowSec - tracker.LastLogSec) < CooldownSec)
            return;

        tracker.HasLogged = true;
        tracker.LastLogSec = nowSec;
        MismatchCount++;
        LastMismatchKind = kind;

        CombatLog.TrustArenaMismatch(
            kind,
            dutyKey,
            stageId,
            durationSec,
            playerXZ.X,
            playerXZ.Y,
            signedInside,
            insideBlockedCells,
            arenaKind,
            src: nameof(ArenaPhysicsValidator));
    }

    private static int CountInsideBlockedCells(in ArenaBounds arena, DynamicFloorGrid floorGrid)
    {
        if (floorGrid.BlockedCellCount == 0)
            return 0;

        var raw = floorGrid.RawCells;
        var count = 0;
        for (var gz = 0; gz < DynamicFloorGrid.GridSide; gz++)
        {
            var row = gz * DynamicFloorGrid.GridSide;
            for (var gx = 0; gx < DynamicFloorGrid.GridSide; gx++)
            {
                if (raw[row + gx] != DynamicFloorCellState.Blocked)
                    continue;

                var center = floorGrid.GetCellCenter(gx, gz);
                if (arena.SignedDistanceInside(center, applyPlayerInset: false) > InsideBlockedMarginYalms)
                    count++;
            }
        }
        return count;
    }

    private void ClearTimersOnly()
    {
        _outsideSolid.IsActive = false;
        _outsideSolid.StartSec = 0f;
        _walkableMissing.IsActive = false;
        _walkableMissing.StartSec = 0f;
        _cutoutSolid.IsActive = false;
        _cutoutSolid.StartSec = 0f;
    }

    private struct MismatchTracker
    {
        public bool IsActive;
        public float StartSec;
        public bool HasLogged;
        public float LastLogSec;
    }
}
