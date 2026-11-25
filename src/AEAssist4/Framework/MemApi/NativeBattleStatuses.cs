using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AEAssist4.Framework.MemApi;

// 只在框架线程采样。某些战斗角色没有原生状态管理器。
internal static unsafe class NativeBattleStatuses
{
    public static bool TryRead(nint address, out StatusManager snapshot)
    {
        snapshot = default;
        if (address == 0)
            return false;

        var character = (Character*)address;
        if (character->VirtualTable == null || character->VirtualTable->GetStatusManager == null)
            return false;

        return NativeCaptureMemory.TryCopy(character->GetStatusManager(), MemoryMarshal.CreateSpan(ref snapshot, 1));
    }
}
