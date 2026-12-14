using System.Buffers;

namespace AEAssist4.CombatRoutine;

// 包装宿主可复用数组的只读内存管理器：GetSpan 零分配读取，TryGetArray 恒返回 false 以阻止外部解包篡改底层数组。
internal sealed class ReadOnlyArrayMemoryManager<T>(T[] array) : MemoryManager<T>
{
    public ReadOnlyMemory<T> Slice(int length) => length <= 0 ? ReadOnlyMemory<T>.Empty : Memory.Slice(0, length);

    public override Span<T> GetSpan() => array;

    public override MemoryHandle Pin(int elementIndex = 0) =>
        throw new NotSupportedException("Pinning reusable host frame buffers is not supported.");

    public override void Unpin() { }

    protected override bool TryGetArray(out ArraySegment<T> segment)
    {
        segment = default;
        return false;
    }

    protected override void Dispose(bool disposing) { }
}
