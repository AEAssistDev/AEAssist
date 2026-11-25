using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AEAssist4.Framework.MemApi;

// 只在框架线程读取当前战斗角色。角色可以存在而没有原生读条结构。
internal static unsafe class NativeBattleCast
{
    public static CastInfo? Read(nint address)
    {
        if (address == 0)
            return null;

        var character = (Character*)address;
        if (character->VirtualTable == null || character->VirtualTable->GetCastInfo == null)
            return null;

        var cast = default(CastInfo);
        return NativeCaptureMemory.TryCopy(character->GetCastInfo(), MemoryMarshal.CreateSpan(ref cast, 1)) ? cast : null;
    }
}
