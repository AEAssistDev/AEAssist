using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 定长表的骨架：`SimulatedCombatWorld` 的这一部分。
//
// 世界里的每张表都是"预分配定长数组 + 一个计数"，容量满了当场抛（不新建会溢出的集合，也不静默丢）。
// 查找 / 插入位 / 删除压缩这三件事在十张表上一共出现过二十多次、写法逐字雷同；这里各留一份实现，
// 免得"同一条规则有二十个可能各自变得不一致的版本"。
//
// 三条约束决定了这里的形状，改之前先读：
//   1. 零分配、零间接调用：辅助方法只收 `ReadOnlySpan<T>`，键投影用值类型泛型约束
//      `where TKeySelector : struct, IKeySelector<T, TKey>`，JIT 对每个 `T`/选择器特化并彻底内联，
//      消除每帧热路径上的委托间接调用。
//   2. 按下标走：表元素是值类型，经接口枚举（`foreach` over `IReadOnlyList<T>`）会装箱。
//   3. 语义留在调用点：这里只回答"是第几个 / 该插在哪 / 删完剩几条"，"找到之后怎么办"仍写在
//      读得见业务的地方，不藏进泛型里。
public sealed partial class SimulatedCombatWorld
{
    /// <summary>值类型键提取器契约：供定长表热路径泛型特化内联，替代引用类型委托。</summary>
    private interface IKeySelector<T, out TKey>
    {
        /// <summary>从条目中提取查找键。</summary>
        TKey Select(in T item);
    }

    /// <summary>按单键线性查找，返回下标；-1 = 没有。表都是小定长表（最大 512），线扫比哈希快且零分配。</summary>
    private static int IndexOfKey<T, TKey, TKeySelector>(ReadOnlySpan<T> table, int count, TKey key)
        where TKeySelector : struct, IKeySelector<T, TKey>
    {
        var selector = default(TKeySelector);
        for (var index = 0; index < count; index++)
        {
            var candidate = selector.Select(in table[index]);
            if (EqualityComparer<TKey>.Default.Equals(candidate, key))
                return index;
        }

        return -1;
    }

    /// <summary>按单键线性查找并把命中的条目拷出来。返回 false = 没有这一条。</summary>
    private static bool TryGetByKey<T, TKey, TKeySelector>(ReadOnlySpan<T> table, int count, TKey key, out T value)
        where TKeySelector : struct, IKeySelector<T, TKey>
    {
        var index = IndexOfKey<T, TKey, TKeySelector>(table, count, key);
        value = index >= 0 ? table[index] : default!;
        return index >= 0;
    }

    /// <summary>
    /// 按单键查找，找到就返回它的下标；没有就追加一条并返回新下标。
    /// 容量的判定只在"要追加"这一支上——命中的调用不判容量（这是既有语义：已经装了 64 个复唱组时，
    /// 更新其中一条不该因为"表满"而失败）。两条路都有人走，所以顺序不能调。
    /// </summary>
    private static int IndexOfKeyOrAppend<T, TKey, TKeySelector>(
        Span<T> table, ref int count, TKey key, T fresh, string tableName)
        where TKeySelector : struct, IKeySelector<T, TKey>
    {
        var index = IndexOfKey<T, TKey, TKeySelector>(table, count, key);
        if (index >= 0)
            return index;

        ThrowIfFull(count, table.Length, tableName);
        table[count] = fresh;
        return count++;
    }

    /// <summary>容量预检：满了当场抛，消息里带表名与容量。所有定长表的扩容点都走它，口径一致。</summary>
    private static void ThrowIfFull(int count, int capacity, string tableName)
    {
        if (count >= capacity)
            throw new InvalidOperationException($"{tableName}的容量是 {capacity}");
    }

    /// <summary>
    /// 批量覆盖：越界当场抛（不做运行期截断），否则整片拷进去并返回新的计数。
    /// `argumentName` 是给 `ArgumentOutOfRangeException.ParamName` 用的调用方形参名
    ///（`nameof(entities)` 那样）——泛型方法里写不出实参名，缺了它调用方读 `.ParamName` 就只拿到表名。
    /// </summary>
    private static int CopyInto<T>(ReadOnlySpan<T> source, Span<T> destination, string argumentName, string tableName)
    {
        if (source.Length > destination.Length)
            throw new ArgumentOutOfRangeException(argumentName, source.Length, $"{tableName}容量是 {destination.Length}");
        source.CopyTo(destination);
        return source.Length;
    }

    /// <summary>
    /// 二分找键的槽位；<paramref name="found"/> 为 false 时返回的是它该插入的位置（表按键升序）。
    /// 两张有序表（技能表按 ActionId、替换边按 From）共用这一份——两份一样的二分就是"有一天只改了一边"。
    /// </summary>
    private static int SortedSlotOf<T, TKey, TKeySelector>(ReadOnlySpan<T> table, int count, TKey key, out bool found)
        where TKeySelector : struct, IKeySelector<T, TKey>
    {
        var selector = default(TKeySelector);
        var low = 0;
        var high = count - 1;
        while (low <= high)
        {
            var mid = (low + high) >> 1;
            var order = Comparer<TKey>.Default.Compare(selector.Select(in table[mid]), key);
            if (order == 0)
            {
                found = true;
                return mid;
            }

            if (order < 0)
                low = mid + 1;
            else
                high = mid - 1;
        }

        found = false;
        return low;
    }

    /// <summary>
    /// 把 <paramref name="slot"/> 起的元素整体后移一格，给新条目让位（表尾要留得下第 count 个）。
    /// 技能表的三个并行数组必须同序，所以搬移要一起做——分两处写就是"有一天只搬了一个"的起手式。
    /// </summary>
    private static void ShiftRight<T>(Span<T> table, int count, int slot)
    {
        for (var index = count; index > slot; index--)
            table[index] = table[index - 1];
    }

    /// <summary>按下标删一条并把后面的前移（保持顺序）。返回新的计数。删除后不留"剩余为 0"的记录。</summary>
    private static int RemoveAtAndCompact<T>(Span<T> table, int count, int index)
    {
        for (var move = index; move < count - 1; move++)
            table[move] = table[move + 1];
        return count - 1;
    }
}
