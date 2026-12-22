using System.Numerics;
using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using NativeGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AEAssist4.Framework.MemApi;

/// <summary>脱战安全枚举周边非战斗交互体并执行合法游戏交互的 MemApi 适配器。</summary>
[Service(typeof(IMemApiWorldInteraction))]
internal sealed unsafe class MemApiWorldInteraction(
    IObjectTable objectTable,
    ICondition condition) : IMemApiWorldInteraction
{
    public int CopyInteractables(Span<WorldInteractableSnapshot> destination, float maxDistanceYalms = 60f)
    {
        if (destination.IsEmpty || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51])
            return 0;

        var player = objectTable.LocalPlayer;
        if (player is null)
            return 0;

        var playerPos = player.Position;
        var maxDistSq = float.IsFinite(maxDistanceYalms) && maxDistanceYalms > 0f
            ? maxDistanceYalms * maxDistanceYalms
            : float.PositiveInfinity;

        var written = 0;
        foreach (var obj in objectTable)
        {
            if (obj is null || written >= destination.Length)
                continue;

            var kind = MapObjectKind(obj.ObjectKind);
            if (kind == WorldInteractableKind.Unknown)
                continue;

            var distSq = Vector3.DistanceSquared(playerPos, obj.Position);
            if (distSq > maxDistSq)
                continue;

            destination[written++] = BuildSnapshot(obj, kind);
        }

        return written;
    }

    public bool TryGetInteractable(ulong entityId, out WorldInteractableSnapshot interactable)
    {
        if (entityId is > 0 and <= uint.MaxValue
            && objectTable.SearchByEntityId((uint)entityId) is { } obj)
        {
            var kind = MapObjectKind(obj.ObjectKind);
            if (kind != WorldInteractableKind.Unknown)
            {
                interactable = BuildSnapshot(obj, kind);
                return true;
            }
        }

        interactable = default;
        return false;
    }

    public bool TryInteract(ulong entityId, bool checkLineOfSight = true)
    {
        if (entityId is 0 or > uint.MaxValue)
            return false;
        if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51])
            return false;

        var obj = objectTable.SearchByEntityId((uint)entityId);
        if (obj is null || obj.Address == 0)
            return false;

        try
        {
            if (TargetSystem.StaticAddressPointers.pInstance == null
                || TargetSystem.MemberFunctionPointers.InteractWithObject == null)
            {
                return false;
            }

            var targetSystem = TargetSystem.Instance();
            if (targetSystem == null)
                return false;

            targetSystem->InteractWithObject((NativeGameObject*)obj.Address, checkLineOfSight);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static WorldInteractableKind MapObjectKind(ObjectKind kind) => kind switch
    {
        ObjectKind.Treasure => WorldInteractableKind.Treasure,
        ObjectKind.EventObj => WorldInteractableKind.EventObject,
        ObjectKind.EventNpc => WorldInteractableKind.EventNpc,
        ObjectKind.Aetheryte => WorldInteractableKind.Aetheryte,
        ObjectKind.AreaObject => WorldInteractableKind.AreaExit,
        _ => WorldInteractableKind.Unknown
    };

    private static WorldInteractableSnapshot BuildSnapshot(IGameObject obj, WorldInteractableKind kind)
    {
        uint eventId = 0;
        var isTargetable = obj.IsTargetable;
        var isInteractable = isTargetable;

        if (obj.Address != 0)
        {
            var native = (NativeGameObject*)obj.Address;
            eventId = native->EventId.Id;
            isTargetable = native->GetIsTargetable();
            isInteractable = isTargetable && native->RenderFlags == 0;
        }

        return new WorldInteractableSnapshot(
            EntityId: obj.EntityId,
            DataId: obj.BaseId,
            Kind: kind,
            PositionYalms: obj.Position,
            HitboxRadiusYalms: obj.HitboxRadius,
            IsTargetable: isTargetable,
            IsInteractable: isInteractable,
            Name: obj.Name.TextValue ?? string.Empty,
            EventId: eventId);
    }
}
