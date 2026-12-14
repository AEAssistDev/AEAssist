using System.Runtime.CompilerServices;

namespace AEAssist4.Framework.MemApi;

/// <summary>新月岛的五个辅助技能槽，空槽或来源不可用时为 0。</summary>
[InlineArray(Count)]
public struct PhantomActionSlots : IEquatable<PhantomActionSlots>
{
    public const int Count = 5;
    private uint _first;

    // InlineArray 不支持默认的值相等与哈希，按固定槽位比较。
    public readonly bool Equals(PhantomActionSlots other)
    {
        for (var i = 0; i < Count; i++)
            if (this[i] != other[i]) return false;
        return true;
    }

    public override readonly bool Equals(object? obj) => obj is PhantomActionSlots other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(this[0], this[1], this[2], this[3], this[4]);
    public static bool operator ==(PhantomActionSlots left, PhantomActionSlots right) => left.Equals(right);
    public static bool operator !=(PhantomActionSlots left, PhantomActionSlots right) => !left.Equals(right);
}
