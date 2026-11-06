using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 爆发开关的**时间表**：四个爆发开关按"**这一发开启的窗内增量**"计价（见
/// <see cref="BardDamageModel.ExpectedDamage"/>），而"窗内"有两个量必须从**同一处**取：
/// 窗内还能塞几个 GCD（<see cref="GcdSlotsInWindow"/>）、每 GCD 值多少威力（<see cref="PotencyPerGcd"/>）。
/// 这两个数由本类型的默认值给（20 秒窗、2 500 ms GCD、220 威力的爆发射击）；换成前瞻的实际候选集合时，
/// **换的就是这个结构体的构造点**，而不是四个 switch 分支各改一遍。
/// <see cref="MNext"/> / <see cref="NextWindowInMs"/> 是给前瞻留的接口：`M_next` = 下一个爆发窗的倍率，
/// `NextWindowInMs` = 离它还有多久。**当前不消费它们**：`FromState` 把 `MNext` 填成当前倍率（保守），
/// `NextWindowInMs` 填帧上唯一已知的未来窗口（队友支援窗口）。
/// </summary>
public readonly record struct BardWindowSchedule(
    long WindowMs,
    int GcdSlotsInWindow,
    float PotencyPerGcd,
    float MNext,
    long NextWindowInMs)
{
    /// <summary>
    /// 爆发窗的默认长度：20 000 ms。猛者强击的状态 125 是 20 秒（`SimulatedActionSpec.cs:396`），
    /// 战斗之声的状态 141 是 20 秒（`:437`），光明神的 2964 也是 20 秒（`:479`）。
    /// </summary>
    public const long DefaultWindowMs = 20_000;

    /// <summary>
    /// GCD 的默认基准：2 500 ms。**只有这一档**——世界不给歌改 GCD 长度（诗心的 4%/层加速
    /// `BardGaugeModel.cs:384` 是 P2b 的账，见 <see cref="BardSongCoverage"/> 的注释），
    /// 所以这里的 2 500 与 catalog 的 `BardActions.Defs` 是同一个数。
    /// </summary>
    public const long DefaultGcdMs = BardJobFacts.GcdSlotMs;

    /// <summary>
    /// 窗内每个 GCD 的默认威力：爆发射击 220（`SimulatedActionSpec.cs:312`）。
    /// 这是"窗内只有爆发射击"这条排程臂的基线，不是"窗内真实会打什么"。
    /// </summary>
    public const float DefaultPotencyPerGcd = 220f;

    public float WindowPotency => GcdSlotsInWindow * PotencyPerGcd;

    /// <summary>
    /// 按本帧事实构造默认时间表。**只读 `BardState` 里真有的东西**：GCD 剩余、当前倍率、队友支援窗口相位。
    /// 爆发 buff 自己的复唱在 `BardActionView` 里，所以前瞻必须从策略侧另构造一份——这正是本类型要暴露成参数的原因。
    /// </summary>
    public static BardWindowSchedule FromState(in BardState state) =>
        new(DefaultWindowMs,
            GcdSlots(DefaultWindowMs, DefaultGcdMs, state.GcdRemainingMs),
            DefaultPotencyPerGcd,
            BardDamageModel.CurrentMultiplier(in state),
            state.NextPartyBuffMs);

    /// <summary>
    /// 一个长度 <paramref name="windowMs"/> 的窗口里能提交几个 GCD：第一个落在 <paramref name="gcdRemainingMs"/>
    /// 之后，此后每 <paramref name="gcdMs"/> 一个，最后一个必须 **严格早于** 窗口结束（`elapsed &lt; T`）。
    /// 形状与一致性测试的探针**逐位同构**（探针就是"GCD 好了就打、跑到 T 毫秒为止"，于是世界真实提交的
    /// GCD 数 = 这个函数）；P2b 的调度器把"歌覆盖期能打几个 GCD"落在同一张网格上时也必须调它。
    /// </summary>
    /// <param name="windowMs">窗口长度（毫秒）。</param>
    /// <param name="gcdMs">GCD 时长（毫秒）。</param>
    /// <param name="gcdRemainingMs">窗口起点离下一个 GCD 还有多久（0 = 就绪）。</param>
    public static int GcdSlots(long windowMs, long gcdMs, long gcdRemainingMs)
    {
        if (windowMs <= 0 || gcdMs <= 0)
            return 0;
        var remaining = Math.Max(0, gcdRemainingMs);
        if (remaining >= windowMs)
            return 0;
        // 向上取整的整数除法：第一个在 remaining，最后一个在 remaining + (n−1)·gcd < windowMs。
        return (int)((windowMs - remaining + gcdMs - 1) / gcdMs);
    }
}

