using System.Numerics;
using System.Text.RegularExpressions;
using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace AEAssist4.Framework.MemApi;

// 目标信息 MemApi 适配器。
[Service(typeof(IMemApiTarget))]
internal sealed class MemApiTarget : IMemApiTarget
{
    private readonly ITargetManager _targetManager;
    private readonly IObjectTable _objectTable;
    private readonly ITargetFacts _facts;

    public MemApiTarget(ITargetManager targetManager, IObjectTable objectTable, ITargetFacts facts)
    {
        _targetManager = targetManager;
        _objectTable = objectTable;
        _facts = facts;
    }

    public void SetTarget(IGameObject? target) =>
        _targetManager.Target = target;

    public void ClearTarget() =>
        _targetManager.Target = null;

    public Vector3 FrontPosition(IBattleChara? target)
    {
        if (target == null) return Vector3.Zero;
        var r = target.Rotation;
        var dis = 3f + target.HitboxRadius;
        return new Vector3(
            target.Position.X - dis * MathF.Sin(r + MathF.PI),
            target.Position.Y,
            target.Position.Z - dis * MathF.Cos(r + MathF.PI));
    }

    public Vector3 BehindPosition(IBattleChara? target)
    {
        if (target == null) return Vector3.Zero;
        var r = target.Rotation;
        var dis = 3f + target.HitboxRadius;
        return new Vector3(
            target.Position.X - dis * MathF.Sin(r),
            target.Position.Y,
            target.Position.Z - dis * MathF.Cos(r));
    }

    public Vector3 SidePosition(IBattleChara? target)
    {
        if (target == null) return Vector3.Zero;
        var r = target.Rotation;
        var dis = 3f + target.HitboxRadius;
        return new Vector3(
            target.Position.X - dis * MathF.Sin(r + MathF.PI / 2),
            target.Position.Y,
            target.Position.Z - dis * MathF.Cos(r + MathF.PI / 2));
    }

    public Vector3 ClosestAttackPosition(IBattleChara? target)
    {
        var me = _objectTable.LocalPlayer;
        if (target == null || me == null) return Vector3.Zero;
        var self = me.Position;
        var tar = target.Position;
        var dis = 3f + target.HitboxRadius;
        var dx = self.X - tar.X;
        var dz = self.Z - tar.Z;
        var dist = MathF.Sqrt(dx * dx + dz * dz);
        if (dist < 0.001f) return tar;

        return new Vector3(
            tar.X + dx / dist * dis,
            tar.Y,
            tar.Z + dz / dist * dis);
    }

    public Vector3 FlankPosition(IBattleChara? target)
    {
        var me = _objectTable.LocalPlayer;
        if (target == null || me == null) return Vector3.Zero;
        var self = me.Position;
        var tar = target.Position;
        var r = target.Rotation;
        var d = (self - tar).Length();
        var ce1 = new Vector3(tar.X - d * MathF.Sin(r - MathF.PI / 4 - 0.05f), tar.Y, tar.Z - d * MathF.Cos(r - MathF.PI / 4 - 0.05f));
        var ce2 = new Vector3(tar.X - d * MathF.Sin(r + MathF.PI / 4 + 0.05f), tar.Y, tar.Z - d * MathF.Cos(r + MathF.PI / 4 + 0.05f));
        return (self - ce1).Length() < (self - ce2).Length() ? ce1 : ce2;
    }

    public List<IGameObject> FindByDataId(uint dataId)
    {
        var list = new List<IGameObject>();
        foreach (var obj in _objectTable)
        {
            if (obj != null && obj.BaseId == dataId)
                list.Add(obj);
        }
        return list;
    }

    public bool TryFindByName(string name, float range, out IGameObject? result)
    {
        result = null;
        var me = _objectTable.LocalPlayer;
        if (string.IsNullOrEmpty(name) || me == null) return false;

        var pos = me.Position;
        var minD = float.MaxValue;
        foreach (var obj in _objectTable)
        {
            if (obj is not { EntityId: > 0 }) continue;
            if (obj.ObjectKind == ObjectKind.BattleNpc) continue;
            if (!Regex.IsMatch(obj.Name.TextValue, name)) continue;
            if (!obj.IsTargetable) continue;

            var d = Vector3.Distance(pos, obj.Position);
            if (d > range || d >= minD) continue;

            minD = d;
            result = obj;
        }
        return result != null;
    }

    public bool InStoryline(IBattleChara? target)
    {
        if (target == null || target.ObjectKind == ObjectKind.None) return false;
        return target.OnlineStatus.RowId == 15;
    }

    // 下面三个各自只剩"判定"，读取本身搬到了 `ITargetFacts`（见那个接口的说明）：
    // 撞内存与撞数据表的部分由环境回答，判定留在这里跑真实代码。
    public bool CanUseActionOn(IGameObject? target, uint actionId) =>
        _facts.CanUseActionOn(target, actionId);

    public bool HasPositional(IBattleChara? target) =>
        target != null && !_facts.IsOmnidirectional(target.BaseId);

    public uint ShieldPercent(IGameObject? obj) => _facts.ShieldPercent(obj);

    public float DistanceTo(IGameObject? source, IGameObject? target)
    {
        if (source == null || target == null) return float.MaxValue;
        return Vector3.Distance(source.Position, target.Position);
    }

    public float DistanceToPlayer(IGameObject? obj)
    {
        if (obj == null) return float.MaxValue;
        var player = _objectTable.LocalPlayer;
        return player == null ? float.MaxValue : Vector3.Distance(obj.Position, player.Position);
    }

    public bool InRange(IGameObject? obj, float rangeYalms) =>
        DistanceToPlayer(obj) <= rangeYalms;

    public bool IsPlayer(IGameObject? obj) =>
        obj?.ObjectKind == ObjectKind.Pc;
}
