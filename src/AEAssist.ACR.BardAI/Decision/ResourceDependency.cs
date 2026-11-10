using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的「资源存续依赖」偏序（交接方案 §4 / §5.2 第一阶段）：换歌会由 <c>SingSong</c> 清零
/// <c>Repertoire</c>，而完美音调是诗心的唯一出口，两者之间存在「消费者必须排在销毁者之前」的数据依赖。
///
/// <para>
/// 这不是「PP 威力低却该有高档位」，而是同格顺序错误：换歌抢到本格第一发织入槽之后，诗心已被清空，
/// 第二槽的完美音调不再合法。也不写成「PP 永远 &gt; 碎心」的常量档位——不切歌、诗心还能攒到 3 层时，
/// 1 层 PP 该继续等。碎心箭充能不被换歌销毁（顶多溢出），所以它没有这个约束。
/// </para>
/// <para>
/// <b>为什么按「常规胜者是不是换歌」判，而不是「域里有没有换歌 Fire」。</b>实测三场：换歌在生产里
/// 从不以 Fire 出现——L2 的歌位常灭，<c>GreedyCandidates.Collect</c> 的 <c>songExempt</c> 让它绕开 Skip
/// 进域，<c>isFire = verdict is Fire</c> 因而是 false，它作为普通候选由 <c>BardSongValue.Delta</c> 定价
/// （421–1512），靠「最大 Gain」胜出。所以销毁者是「按现状会被选中的那一发换歌」，与它是不是 Fire 无关；
/// 判据必须先看常规规则会选谁，再只对那个具体销毁者让位。域里若有别的（非歌）Fire 胜出，或其它非 Fire
/// 靠更大 Gain 胜出，本规则一律不介入——这正是方案 §4 结论 B 的「不普遍压过所有 Fire」。
/// </para>
/// <para>
/// 第一阶段只做结构性偏序，不引入连续 Urgency 分数 / <c>LossIfDeferred</c> 数值档（评审点 ② 已明确推迟）、
/// 不展开第二发（§104 已否）、不改 Fire 组内部顺序、不动 L2。「切歌会清诗心值多少威力」
/// （<c>PitchPerfectPotency(repertoire)</c>，1/2/≥3 = 100/220/360）的算术只在
/// <c>BardSongValue.SwitchStockDelta</c> / <c>BardDamageModel.PitchPerfectPotency</c> 一处，本规则不另算。
/// </para>
/// </summary>
public static class ResourceDependency
{
    // 本格至少要容得下「完美音调 + 换歌」两发；WeaveCapacityFact 的读数含本帧这一发，
    // 所以下限是 2（= 选完这一发还剩 ≥1 发，换歌落在同一 GCD 周期的第二个织入槽）。
    // 这是 §104 结论点名的那个权威读数：只剩 1 发时先打 PP 会把歌挤到下一个 GCD（净亏），不介入。
    // 阶段 2/3 若要把它变成可训阈值，改这一处常量即可。
    private const int MinWeaveSlotsForDependency = 2;

    /// <summary>
    /// 依赖约束下这一格该先打谁的下标；-1 表示约束不成立，交回 <see cref="GreedyExecutor"/> 的常规规则。
    /// 纯函数：只读候选域、车道与织入预算事实，不查状态、不改任何东西。
    /// </summary>
    public static int PreferredIndex(
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave)
    {
        // 换歌与完美音调都是能力技；GCD 车道没有这条依赖。
        if (lane is not PlanActionKind.Ogcd)
            return -1;

        if (weave.RemainingOgcds < MinWeaveSlotsForDependency)
            return -1;

        // 复刻常规规则找胜者：Fire 取 Ordinal 最小，无 Fire 则取 Gain 最大 / 并列 Ordinal 小者。
        // 只有胜者本身是换歌（销毁者）时才有依赖可言。
        var winner = NormalWinner(candidates);
        if (winner < 0 || !IsSongSwitch(candidates[winner]))
            return -1;

        // 找被这次换歌销毁输入的候选（完美音调），多目标时按 Gain 最大 / 并列 Ordinal 小者取一。
        var dependent = -1;
        for (var index = 0; index < candidates.Length; index++)
        {
            var candidate = candidates[index];
            if (candidate.IsFire || !ConsumesRepertoire(in candidate))
                continue;
            if (dependent < 0
                || candidate.Gain > candidates[dependent].Gain
                || (candidate.Gain == candidates[dependent].Gain && candidate.Ordinal < candidates[dependent].Ordinal))
                dependent = index;
        }

        return dependent;
    }

    // 常规规则下的胜者下标；空域返回 -1。与 GreedyExecutor.Select 的主干逐条同形。
    private static int NormalWinner(ReadOnlySpan<GreedyCandidate> candidates)
    {
        var fire = -1;
        for (var index = 0; index < candidates.Length; index++)
        {
            if (!candidates[index].IsFire)
                continue;
            if (fire < 0 || candidates[index].Ordinal < candidates[fire].Ordinal)
                fire = index;
        }

        if (fire >= 0)
            return fire;

        var best = -1;
        for (var index = 0; index < candidates.Length; index++)
        {
            var candidate = candidates[index];
            if (best < 0
                || candidate.Gain > candidates[best].Gain
                || (candidate.Gain == candidates[best].Gain && candidate.Ordinal < candidates[best].Ordinal))
                best = index;
        }

        return best;
    }

    // 换歌 = 三首歌之一（L1 动作目录里的枚举，与 GreedyCandidate.Ordinal 同源，不写死动作 id）。
    private static bool IsSongSwitch(in GreedyCandidate candidate) => candidate.Catalog
        is BardAction.WanderersMinuet
        or BardAction.MagesBallad
        or BardAction.ArmysPaeon;

    // 诗心的唯一出口 = 完美音调（事实表里对 repertoire 有负向 add 的那一条能力技）。
    private static bool ConsumesRepertoire(in GreedyCandidate candidate) =>
        candidate.Catalog == BardAction.PitchPerfect;
}
