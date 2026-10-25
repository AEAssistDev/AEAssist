using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 对象层支撑：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // 提交前的 live 校验用：从世界的三处记录（玩家 / 实体表 / 队伍表）里现查，不缓存字段副本。
    //
    // **本地玩家那一支不能少**：`ActionTargetResolver` 把 `ActionTarget.Self` 解析成
    // `frame.Player.ObjectId`，而世界的玩家记录是独立的一份——场景没把玩家放进实体表时，
    // "给自己上 buff"会被判成"目标已死亡或不可选中"。以前这里只看实体表与队伍表，而
    // `WorldObjectReader.TryRead` 早就有玩家支：同一个问题两条路两个答案，补上这一支才对上。
    public bool TryReadLiveEntity(ulong objectId, out EntitySnapshot entity)
    {
        if (!_sourceLost)
        {
            if (objectId == _player.ObjectId)
            {
                // 分类照真实采样器的口径（`MemApiCombatFrameSnapshotSource.cs:417-425`）：
                // 在队伍里就是 PartyMember，否则 Friendly——本地玩家不会是敌对。
                //
                // `DataId` 与对象层同源：`WorldObjectReader` 的玩家支报 `(uint)player.Job`（那里读的是玩家
                // 记录，不是实体记录）。这里曾经写死 0，于是"提交前实时读到的玩家"与"帧的实体分区里
                // 那条玩家记录"是两个 DataId——弱判据（只比 ObjectId）看不见这个分歧，而锁定了同一性佐证
                // 之后它会把**正常**的给自己上 buff 判成 `TargetUnavailable`（2026-10-16 实测：`--combat-run`
                // 从 GCD 48 发 / oGCD 28 发掉到 4 发 / 2 发）。
                entity = new EntitySnapshot(
                    _player.ObjectId,
                    DataId: (uint)_player.Job,
                    IsPartyMember(objectId) ? CombatEntityCategory.PartyMember : CombatEntityCategory.Friendly,
                    _player.PositionYalms,
                    // 与对象层给玩家的碰撞箱一致（`WorldObjectReader` 的玩家支报 0.5f）。
                    HitboxRadiusYalms: 0.5f,
                    _player.FacingRadians,
                    IsMoving: null,
                    IsCasting: CastingActionId != 0,
                    CastActionId: CastingActionId == 0 ? null : CastingActionId,
                    CastRemainingMs: CastRemainingMs,
                    IsTargetable: !_player.IsDead,
                    IsHostile: false,
                    IsDead: _player.IsDead,
                    InCombat: null,
                    CurrentHp: _player.CurrentHp,
                    MaxHp: _player.MaxHp,
                    CurrentMp: _player.CurrentMp,
                    MaxMp: _player.MaxMp,
                    CurrentTargetObjectId: _currentTarget.ObjectId);
                return true;
            }

            for (var index = 0; index < _entityCount; index++)
            {
                if (_entities[index].Snapshot.ObjectId == objectId)
                {
                    entity = _entities[index].Snapshot;
                    return true;
                }
            }

            for (var index = 0; index < _partyCount; index++)
            {
                if (_party[index].ObjectId != objectId)
                    continue;
                var member = _party[index];
                entity = new EntitySnapshot(member.ObjectId, 0, CombatEntityCategory.PartyMember, member.PositionYalms, member.HitboxRadiusYalms, member.FacingRadians, null, member.IsCasting, member.CastActionId, member.CastRemainingMs, member.IsTargetable, false, member.IsDead, null, member.CurrentHp, member.MaxHp, member.CurrentMp, member.MaxMp, null);
                return true;
            }
        }

        entity = default;
        return false;
    }

    private bool IsPartyMember(ulong objectId)
    {
        for (var index = 0; index < _partyCount; index++)
        {
            if (_party[index].ObjectId == objectId)
                return true;
        }

        return false;
    }
}

