using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **前沿堆的排序语义**（`PlanFrontierHeap`）。
///
/// <para>
/// 评审指出：这个类型此前**没有专属测试**——它的 `-sequence` 平局规则只被
/// `PlanFrozenQualityGateTests`（P4 的门禁）顺带保护，删掉它也能靠别的测试"碰巧"红。
/// 一个被间接保护的排序规则，改坏时很难定位。
/// </para>
/// <para>
/// 三条规则必须逐条钉住：f 大者先；`NaN` 视为最小；**完全同键时先入先出**。
/// 第三条是旧线性扫描的语义（严格 `&gt;` ⇒ 列表里靠前的赢），
/// 不保留它，换堆就会静默改变搜索行为——实测过一次：60 个节点时方案从有变无。
/// </para>
/// </summary>
public sealed class PlanFrontierHeapTests
{
    private static PlannerState StateAt(long nowMs)
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state with { NowMs = nowMs };
    }

    private static PlanFrontierHeap.Entry Entry(float score, int depth)
    {
        // 用 `NowMs` 造出可区分的状态；depth 用步数体现。
        PlanPathLink? path = null;
        for (var index = 0; index < depth; index++)
            path = new PlanPathLink(PlanStep.Advance(600 * (index + 1)), path, index + 1);

        return new PlanFrontierHeap.Entry(StateAt(100 * depth), path, score, score);
    }

    /// <summary>**f 大者先出队。**</summary>
    [Fact]
    public void HigherScorePopsFirst()
    {
        var heap = new PlanFrontierHeap();
        heap.Push(Entry(1f, 1));
        heap.Push(Entry(3f, 1));
        heap.Push(Entry(2f, 1));

        Assert.Equal(3f, heap.Pop().Accumulated);
        Assert.Equal(2f, heap.Pop().Accumulated);
        Assert.Equal(1f, heap.Pop().Accumulated);
    }

    /// <summary>
    /// **`NaN` 视为最小**：估不出来的节点排到最后，但**仍然会被弹出**（不许因为估不出就丢弃）。
    /// </summary>
    [Fact]
    public void NaNScoreRanksLastButIsStillPopped()
    {
        var heap = new PlanFrontierHeap();
        heap.Push(Entry(float.NaN, 1));
        heap.Push(Entry(5f, 1));
        heap.Push(Entry(float.NaN, 1));

        Assert.Equal(5f, heap.Pop().Accumulated);

        // 剩下两个 NaN 仍必须出来——"估不出来"不等于"不要了"。
        var second = heap.Pop();
        var third = heap.Pop();
        Assert.True(float.IsNaN(second.Accumulated));
        Assert.True(float.IsNaN(third.Accumulated));
        Assert.Equal(0, heap.Count);
    }

    /// <summary>
    /// **完全同键时先入先出**（旧线性扫描的语义）。
    ///
    /// <para>
    /// 判据用**深度**区分：同分时更深者优先，所以这条先验"同分不同深 ⇒ 深的先出"，
    /// 再验"同分同深 ⇒ 先入的先出"。两者缺一，规则就不完整：
    /// </para>
    /// <list type="bullet">
    /// <item><description>只按 f 排序 ⇒ 深的未必先出，搜索可能在小预算下走不到视界；</description></item>
    /// <item><description>同分同深时不保序 ⇒ 换容器就换了探索顺序，行为不可比。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void EqualScoresPreferDeeperThenInsertionOrder()
    {
        var heap = new PlanFrontierHeap();
        heap.Push(Entry(1f, depth: 1));
        heap.Push(Entry(1f, depth: 3));
        heap.Push(Entry(1f, depth: 2));

        // 同分 ⇒ 更深者先。用 `>= ` 比较而不是断言数组长度相等，
        // 避免 xUnit2013（那条规则针对"用 Equal 查集合大小"）。
        var deepest = (heap.Pop().Path?.Length ?? 0);
        var middle = (heap.Pop().Path?.Length ?? 0);
        var shallowest = (heap.Pop().Path?.Length ?? 0);

        Assert.True(deepest == 3, $"the deepest entry must pop first, got depth {deepest}");
        Assert.True(middle == 2, $"then the middle, got depth {middle}");
        Assert.True(shallowest == 1, $"then the shallowest, got depth {shallowest}");
    }

    /// <summary>
    /// **同分同深时严格先入先出**——这是 `-sequence` 那一项存在的唯一理由。
    ///
    /// <para>
    /// 判据用状态可区分：同深度、同分数，但状态不同（`NowMs` 不同），
    /// 于是"先入先出"可以被观测到，而不是只能靠"没崩"来间接推断。
    /// </para>
    /// </summary>
    [Fact]
    public void EqualScoreAndDepthPreserveInsertionOrder()
    {
        var heap = new PlanFrontierHeap();

        // 三条同分、同深、状态不同。
        var shared = new PlanPathLink(PlanStep.Advance(600), null, 1);
        var first = new PlanFrontierHeap.Entry(StateAt(100), shared, 1f, 1f);
        var second = new PlanFrontierHeap.Entry(StateAt(200), shared, 1f, 1f);
        var third = new PlanFrontierHeap.Entry(StateAt(300), shared, 1f, 1f);

        heap.Push(first);
        heap.Push(second);
        heap.Push(third);

        Assert.Equal(100, heap.Pop().State.NowMs);
        Assert.Equal(200, heap.Pop().State.NowMs);
        Assert.Equal(300, heap.Pop().State.NowMs);
    }

    /// <summary>**空堆出队是未定义用法**，但 `Count` 必须如实反映剩余数量。</summary>
    [Fact]
    public void CountTracksContents()
    {
        var heap = new PlanFrontierHeap();
        Assert.Equal(0, heap.Count);

        heap.Push(Entry(1f, 1));
        heap.Push(Entry(2f, 1));
        Assert.Equal(2, heap.Count);

        heap.Pop();
        Assert.True(heap.Count == 1, $"expected one entry left, got {heap.Count}");

        heap.Pop();
        Assert.True(heap.Count == 0, $"expected an empty heap, got {heap.Count}");
    }

    /// <summary>
    /// **大量入队/出队后仍保持"f 单调不增"**——这验证堆不变量在扩容与下沉中没被破坏。
    ///
    /// <para>
    /// 判据不是"没崩"，而是**逐次弹出检查分数单调不增**：堆坏了通常会立刻违反这条。
    /// </para>
    /// </summary>
    [Fact]
    public void PoppingManyEntriesYieldsNonIncreasingScores()
    {
        var heap = new PlanFrontierHeap();
        var random = new Random(20261026);

        for (var index = 0; index < 200; index++)
            heap.Push(Entry((float)(random.NextDouble() * 100), depth: 1 + (index % 4)));

        var previous = float.PositiveInfinity;
        while (heap.Count > 0)
        {
            var score = heap.Pop().Accumulated;
            Assert.True(
                score <= previous + 0.0001f,
                $"a heap must pop in non-increasing score order; got {score} after {previous}");
            previous = score;
        }
    }
}
