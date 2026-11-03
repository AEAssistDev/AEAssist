using System.Runtime.CompilerServices;
using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 状态纯度与"复制不分配"（计划 §9.1、§12 P0）：状态必须能在热路径上被反复复制而不产生堆分配。
///
/// <para>
/// 这条要求不是性能偏好，而是设计约束：一旦复制要分配，搜索就必须借用/池化/引用计数，
/// 于是"复制后两份互不影响"从语言保证退化成人工约定，回溯正确性开始依赖人记得写深拷贝。
/// 所以这里直接度量分配量：<b>0 字节</b>是判据。
/// </para>
/// <para>
/// 度量用 <see cref="GC.GetAllocatedBytesForCurrentThread"/>：它统计的是本线程累计分配字节，
/// 对"复制是否分配"这种问题足够精确，且不需要引入 benchmark 依赖。
/// </para>
/// </summary>
public sealed class PlannerStatePurityTests
{
    /// <summary>
    /// 状态结构本身的字节数必须在预算内：它决定了每帧复制的成本上界。
    /// 超预算是设计退化的信号（有人往状态里塞了大表），不是"反正还能跑"。
    /// </summary>
    [Fact]
    public void StateStaysWithinByteBudget()
    {
        var size = Unsafe.SizeOf<PlannerState>();
        Assert.True(
            size <= PlanCapacity.StateByteBudget,
            $"PlannerState is {size} bytes, over the {PlanCapacity.StateByteBudget}-byte budget.");

        // 往上留的余量也要有下限：贴着上限说明下一次加字段必然撞墙，
        // 那时就会有人在压力下去调大 StateByteBudget，而不是先问"这张表真的需要这么大吗"。
        //
        // **这条线 2026-11-04 从 95% 收到 90%**（路线图 Phase 2）。原因不是"想留更多余量"，
        // 而是 95% 那条线在实测里等于没有线：当时 7760/8192 = 94.73%，离 95% 只剩 22 字节，
        // 于是"下一次加字段"的答案是**必然**去调大预算，这条断言在场却什么也没拦住。
        // 90%（7372 字节）意味着至少要留出小半张状态表的空间，加表的人必须先做取舍。
        Assert.True(
            size <= PlanCapacity.StateByteBudget * 90 / 100,
            $"PlannerState is {size} bytes: inside {PlanCapacity.StateByteBudget} but using "
            + $"{size * 100 / PlanCapacity.StateByteBudget}% of the budget, above the 90% line "
            + $"({PlanCapacity.StateByteBudget * 90 / 100} bytes), so the next field would hit the wall.");
    }

    /// <summary>
    /// 复制 1000 次不分配：这是"按值返回状态"能在搜索里成立的前提。
    /// 若这里失败，说明有人把某个字段改成了引用类型或堆数组。
    /// </summary>
    [Fact]
    public void CloningDoesNotAllocate()
    {
        var state = MakeState();

        // 预热：JIT 与静态初始化不计入度量。
        for (var index = 0; index < 16; index++)
            Sink(state.Clone());

        // 分 10 批、每批 100 次，取**最小**的一批作为结果。
        //
        // 为什么不一次量 1000 次：分层编译的 OSR 重新编译会在某一刻落进这段循环中间，
        // 把一次性的分配记进同一个线程计数器。2026-11-02 十步门禁里这条用例报
        // `Expected: 0 / Actual: 4872`，同一个二进制单独跑三次都是 797/0；4872 也不是
        // 一次整块状态复制（7552 字节）的量级，形状就是"某一批被污染"。
        //
        // 取最小批没有削弱判据：真有字段变成引用类型或堆数组，每一批都会非零，
        // 最小批同样非零——判据仍然是"稳态复制 0 字节"，只是不再把一次性噪声算进去。
        var best = long.MaxValue;
        for (var batch = 0; batch < 10; batch++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < 100; index++)
                Sink(state.Clone());
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < best)
                best = allocated;
        }

        Assert.Equal(0, best);
    }

    /// <summary>改副本不污染原件：复制真的是深拷贝（含内联数组）。</summary>
    [Fact]
    public void CloneIsDeepForInlineTables()
    {
        var original = MakeState();
        var copy = original.Clone();

        copy.RecastGroups[0].NextChargeAtMs = 999;
        copy.Enemies[0].IsTargetable = false;
        copy.SelfStatuses[0].Stacks = 9;

        Assert.NotEqual(999, original.RecastGroups[0].NextChargeAtMs);
        Assert.True(original.Enemies[0].IsTargetable);
        Assert.NotEqual(9, original.SelfStatuses[0].Stacks);
    }

    /// <summary>
    /// 内联数组类型的默认 <c>Equals</c>/<c>GetHashCode</c> 会抛 <see cref="NotSupportedException"/>：
    /// 这条把"不许对含内联表的类型调默认相等"从注释变成可执行的事实，避免别人踩。
    /// </summary>
    [Fact]
    public void InlineArrayDefaultEqualityIsUnsupported()
    {
        var table = default(PlanRecastSlotTable);
        Assert.Throws<NotSupportedException>(() => table.Equals(default(PlanRecastSlotTable)));
        Assert.Throws<NotSupportedException>(() => table.GetHashCode());
    }

    /// <summary>
    /// 容量常量必须与被它约束的**表长**一致：用 <see cref="Unsafe.SizeOf{T}"/> 除以元素大小来判断，
    /// 而不是数声明——声明数不出错，容量常量与表长脱节才是会出的事。
    /// </summary>
    [Fact]
    public void CapacityConstantsMatchTableLengths()
    {
        Assert.Equal(PlanCapacity.RecastGroups, LengthOf<PlanRecastSlotTable, PlanRecastSlot>());
        Assert.Equal(PlanCapacity.SelfStatuses, LengthOf<PlanStatusSlotTable, PlanStatusSlot>());
        Assert.Equal(PlanCapacity.EnemyStatusesPerEnemy, LengthOf<PlanEnemyStatusTable, PlanStatusSlot>());
        Assert.Equal(PlanCapacity.Enemies, LengthOf<PlanEnemyTable, PlanEnemySlot>());
        Assert.Equal(PlanCapacity.InFlight, LengthOf<PlanInFlightTable, PlanInFlightEntry>());
        Assert.Equal(PlanCapacity.TimelineEvents, LengthOf<PlanTimelineEventTable, PlanTimelineEvent>());
    }

    // 内联表的条数 = 表字节数 / 元素字节数。[InlineArray] 保证表里只有 N 个元素、无额外填充到别的东西。
    private static int LengthOf<TTable, TElement>()
        where TTable : struct
        where TElement : struct =>
        Unsafe.SizeOf<TTable>() / Unsafe.SizeOf<TElement>();

    // 阻止 JIT 把复制优化掉。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Sink(PlannerState state) => _ = state.NowMs;

    private static PlannerState MakeState()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 2_500;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.SelfStatuses[0] = new PlanStatusSlot
        {
            StatusId = 120,
            ExpiresAtMs = 30_000,
            Stacks = 1,
            Stamp = PlanFactStamp.Applied
        };
        state.SelfStatusCount = 1;
        state.RecastGroups[0] = new PlanRecastSlot
        {
            GroupKey = 7,
            Charges = 1,
            MaxCharges = 1,
            PerChargeMs = 6_000,
            NextChargeAtMs = 6_000,
            Stamp = PlanFactStamp.Observed
        };
        state.RecastGroupCount = 1;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400u, 1),
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            Stamp = PlanFactStamp.Observed
        };
        state.EnemyCount = 1;
        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.Damage,
            AtMs = 20_000,
            Stamp = PlanFactStamp.Observed
        };
        state.TimelineEventCount = 1;
        state.CombatEndMs = 120_000;
        return state;
    }
}
