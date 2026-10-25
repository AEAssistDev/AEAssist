using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

// 一个职业的**全部量谱知识**：它的槽位怎么读写、它的效果怎么施加、它的计时怎么走、它的字段怎么读、
// 它的初值是什么。
//
// 这是"加一个新职业"的唯一接缝。世界那一侧（判定、施加、演化）只认这个抽象：
//   `Apply` / `AdvanceTime` / `ReadField` / `SetPayload` / `GetPayload`，
// 于是世界里**不出现任何职业的枚举与数值上界**——诗人那 100／4 两个钳位、`BardSong` 的成员名、
// "歌到期就结束歌"这条规则，全部在 `BardGaugeModel` 里。
//
// 两条设计约束，改之前先读：
//   1. **是类不是 struct**：`GetPayload()` 要按 `Kind` 把槽位包回一个 `JobGaugePayload`（440 字节的
//      readonly record struct）。做成 struct 就必然经接口边界来回拷贝，还可能被装箱。类实例在注册表里
//      长期存活，`Apply`/`AdvanceTime` 只在**提交与推进**路径被调（不在每帧回填路径上），所以不分配。
//   2. **世界不认识职业**：这里不许出现"如果是诗人就……"之外的职业判断；反过来，世界也不许出现
//      `JobGaugeKind.Bard`、`BardSong`、`SoulVoice` 这些词（`SimulatedCombatWorld.Gauge.cs` 里那三个
//      标量读数是**转发**给模型的，不是自己读槽位）。
internal abstract class JobGaugeModel
{
    /// <summary>这个模型管哪个职业的量谱。</summary>
    public abstract JobGaugeKind Kind { get; }

    /// <summary>
    /// 这个职业的计时怎么走。
    /// `None` = 量谱的内容不随时间变（今天除诗人外的职业都是这样）；
    /// `Timers` = 有会到期的字段（诗人那首歌），`AdvanceTime` 会被调用。
    /// </summary>
    public virtual GaugeTimeScope TimeScope => GaugeTimeScope.None;

    /// <summary>
    /// 这个职业当前的**动作速度倍率**（GCD 复唱与读条时间都乘它）；1 = 无修正。
    /// 诗人 Repertoire 是它的第一个消费者：每层 4%，最多 4 层；世界不解释这条内容，只乘模型给出的数。
    /// </summary>
    public virtual float ActionSpeedMultiplier => 1f;

    /// <summary>
    /// 死亡/复活把量谱打回**空**：歌、灵魂之声、诗心、尾声全部归零。默认无操作（没有初始资源的职业
    /// 本来就没有可清的东西）；有初始资源或歌的职业在自己的模型里覆写。
    /// </summary>
    public virtual void ResetToEmpty()
    {
    }

    /// <summary>从一份载荷里剥出本职业的槽位。槽位为空 = 这个职业现在没有量谱。</summary>
    public abstract void SetPayload(in JobGaugePayload payload);

    /// <summary>把本职业的量谱包回一份"恰好一个槽位非空"的载荷（契约要求，发布器有断言）。</summary>
    public abstract JobGaugePayload GetPayload();

    /// <summary>照着一条效果改量谱。无槽位时**静默跳过**——效果是内容，量谱结构不在就没有那一项可改。</summary>
    public abstract void Apply(in SimulatedGaugeEffect effect);

    /// <summary>让会到期的字段递减。<see cref="TimeScope"/> 为 <see cref="GaugeTimeScope.None"/> 时不会被调。</summary>
    public virtual void AdvanceTime(long deltaMs)
    {
    }

    /// <summary>
    /// 目标身上的全局 DoT 3 秒节拍跳了一次。模型可以借此推进"每 3 秒判定一次"的资源
    /// （诗人 Repertoire 是第一个消费者）。默认什么都不做。
    /// **这是全局节拍，不随某条 DoT 的施加时刻或换歌重置**；模型自己决定要不要按当前状态给资源。
    /// <paramref name="procScript"/> 是这一场声明的运气脚本（null = 没声明，按内置节拍）：
    /// 世界不解释"诗心这一跳给不给"，只把显式输入交给模型。
    /// </summary>
    public virtual void OnDotTick(SimulatedProcScript? procScript)
    {
    }

    /// <summary>
    /// 取走一条"这次演化要推进某个复唱组"的请求（advance = 把复唱组的已过去量往前推多少毫秒）。
    /// 量谱模型只声明"该减了"，复唱表在世界手里，所以由世界在 `AdvanceGauge` 之后取走并施加；
    /// 世界不认识是哪个职业、也不认识 7500 这个数。没有待处理请求时返回 false。
    /// </summary>
    public virtual bool TryTakeRecastAdvance(out ushort recastGroup, out long advanceMs)
    {
        recastGroup = 0;
        advanceMs = 0;
        return false;
    }

    /// <summary>
    /// 读一个字段的数值。读不到（字段不属于本职业、或量谱不在）返回 <paramref name="available"/> = false——
    /// 条件判定据此判"不满足"，**不是**判"等于 0"。
    /// </summary>
    public abstract bool TryReadField(SimulatedGaugeFieldId field, out int value);

    /// <summary>
    /// 复制一份模型状态。给 `SimulatedCombatWorld.Fork()` 用：量谱的计时器与节拍计数是各模型的私有字段，
    /// 世界的浅拷贝抄不到它们，只能由模型自己给。
    /// </summary>
    internal abstract JobGaugeModel Clone();
}

/// <summary>一个职业的量谱随时间演化的范围。</summary>
internal enum GaugeTimeScope : byte
{
    /// <summary>内容不随时间变（没有会到期的字段）。</summary>
    None,
    /// <summary>有会到期的字段，`AdvanceTime` 会在每次 `Advance` 里被调。</summary>
    Timers
}
