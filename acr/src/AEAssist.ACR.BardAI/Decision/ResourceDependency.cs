using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的「资源存续依赖」偏序：换歌由 <c>SingSong</c> 清零 <c>Repertoire</c>，而完美音调是诗心的唯一出口，
/// 两者之间是「消费者必须排在销毁者之前」的数据依赖。
/// </summary>
/// <para>这不是「PP 威力低却该有高档位」，而是同格顺序错误：换歌抢到本格第一发织入槽之后诗心已被清空，第二槽的完美音调不再合法。</para>
/// <para>销毁者按「选择规则会选中的那一发是不是换歌」判，不是「域里有没有换歌」：换歌与其他候选同样由收益定价、同一套规则排序，胜出之后才把诗心出口提到它前面。</para>
/// <para>本类只回答依赖（谁销毁谁、这一格容不容得下两发），选择仍由 <see cref="GreedyPolicy"/> 的唯一规则给出；「切歌清诗心值多少威力」只在 <c>BardSongValue.SwitchStockDelta</c> 一处算。</para>
public static class ResourceDependency
{
    // 本格至少要容得下「完美音调 + 换歌」两发；读数含本帧这一发，所以下限是 2（选完这一发还剩 ≥1 发）。
    // 只剩 1 发时先打 PP 会把歌挤到下一个 GCD（净亏），不介入。
    private const int MinWeaveSlotsForDependency = 2;

    /// <summary>这条依赖在不在这一格生效：换歌与完美音调都是能力技，GCD 车道没有它。</summary>
    public static bool Applies(PlanActionKind lane, in WeaveCapacityFact weave) =>
        lane is PlanActionKind.Ogcd && weave.RemainingOgcds >= MinWeaveSlotsForDependency;

    /// <summary>销毁者：三首歌之一（L1 动作目录里的枚举，与 <see cref="GreedyCandidate.Ordinal"/> 同源，不写死动作 id）。</summary>
    public static bool IsDestroyer(in GreedyCandidate candidate) => candidate.Catalog
        is BardAction.WanderersMinuet
        or BardAction.MagesBallad
        or BardAction.ArmysPaeon;

    /// <summary>被销毁的输入：诗心的唯一出口 = 完美音调（事实表里对 repertoire 有负向 add 的那一条能力技）。</summary>
    public static bool IsDestroyedInput(in GreedyCandidate candidate) =>
        candidate.Catalog == BardAction.PitchPerfect;
}
