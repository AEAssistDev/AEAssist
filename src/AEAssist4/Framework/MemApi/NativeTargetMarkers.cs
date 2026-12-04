using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AEAssist4.Framework.MemApi;

// 只在框架线程借用目标标记表。攻击 6～8 的槽位排在其他目标标记之后。
internal static unsafe class NativeTargetMarkers
{
    private static ReadOnlySpan<byte> AttackSlots => [0, 1, 2, 3, 4, 14, 15, 16];
    private static ReadOnlySpan<byte> IgnoreSlots => [8, 9];

    public static ReadOnlySpan<GameObjectId> Read(bool attack, bool ignore)
    {
        if (!attack && !ignore)
            return default;

        var controller = MarkingController.StaticAddressPointers.pInstance;
        if (controller == null)
            return default;

        var markers = controller->Markers;
        return (attack && HasAssignedMarker(markers, AttackSlots)) || (ignore && HasAssignedMarker(markers, IgnoreSlots))
            ? markers : default;
    }

    public static byte? AttackNumberOf(ReadOnlySpan<GameObjectId> markers, ulong gameObjectId)
    {
        if (!IsAssigned(gameObjectId))
            return null;

        var attackSlots = AttackSlots;
        for (var index = 0; index < attackSlots.Length; index++)
            if (TargetAt(markers, attackSlots[index]) == gameObjectId)
                return (byte)(index + 1);
        return null;
    }

    public static bool HasIgnoreMarker(ReadOnlySpan<GameObjectId> markers, ulong gameObjectId)
    {
        if (!IsAssigned(gameObjectId))
            return false;

        foreach (var slot in IgnoreSlots)
            if (TargetAt(markers, slot) == gameObjectId)
                return true;
        return false;
    }

    private static bool HasAssignedMarker(ReadOnlySpan<GameObjectId> markers, ReadOnlySpan<byte> slots)
    {
        foreach (var slot in slots)
            if (IsAssigned(TargetAt(markers, slot)))
                return true;
        return false;
    }

    private static ulong TargetAt(ReadOnlySpan<GameObjectId> markers, byte slot) =>
        slot < markers.Length ? markers[slot].Id : 0;

    private static bool IsAssigned(ulong gameObjectId) => gameObjectId is not (0 or 0xE0000000);
}
