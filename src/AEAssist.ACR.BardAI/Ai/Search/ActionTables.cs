using System.Runtime.CompilerServices;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 按 <see cref="BardAction"/> 下标索引的**固定尺寸**浮点表（容量 <see cref="BardActions.SlotCapacity"/>）。
/// `[InlineArray]` 把缓冲区直接放进结构体里，所以 <see cref="BardRollout"/> 的复制（<see cref="BardRollout.Clone"/>）
/// 是一次纯值拷贝、不再分配堆数组；代价是每个 rollout 多占 28 × 4 字节。默认值全 0，与 `new float[Count]` 同义。
///
/// **不要对含这些表的结构体调用默认的 `Equals` / `GetHashCode`**：`[InlineArray]` 的编译器生成实现会抛
/// `NotSupportedException`（"Calling built-in Equals() or GetHashCode() on type marked as InlineArray is invalid"）。
/// 今天没有调用点；将来要比较 `BardRollout`（或含它的 record，例如 `GcdCandidateSnapshot`）必须自己写逐字段比较。
/// </summary>
[InlineArray(BardActions.SlotCapacity)]
public struct ActionFloatTable
{
    private float _element0;
}

/// <summary>
/// 按 <see cref="BardAction"/> 下标索引的**固定尺寸**字节表（容量 <see cref="BardActions.SlotCapacity"/>）。
/// 与 <see cref="ActionFloatTable"/> 同一条口径：内联在结构体里，复制不分配；默认值全 0，
/// 与 `new byte[Count]` 同义。
/// </summary>
[InlineArray(BardActions.SlotCapacity)]
public struct ActionByteTable
{
    private byte _element0;
}
