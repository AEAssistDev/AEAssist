using System.Runtime.CompilerServices;

namespace AEAssist4.Framework.MemApi;

/// <summary>新月岛的五个辅助技能槽，空槽或来源不可用时为 0。</summary>
[InlineArray(Count)]
public struct PhantomActionSlots
{
    public const int Count = 5;
    private uint _first;
}
