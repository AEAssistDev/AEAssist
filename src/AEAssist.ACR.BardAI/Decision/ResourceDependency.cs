using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的「资源存续依赖」偏序：换歌会由 <c>SingSong</c> 清零
/// <c>Repertoire</c>，而完美音调是诗心的唯一出口，两者之间存在「消费者必须排在销毁者之前」的数据依赖。
///
/// <para>
/// 这不是「PP 威力低却该有高档位」，而是同格顺序错误：换歌抢到本格第一发织入槽之后，诗心已被清空，
/// 第二槽的完美音调不再合法。也不写成「PP 永远 &gt; 碎心」的常量档位——不切歌、诗心还能攒到 3 层时，
/// 1 层 PP 该继续等。碎心箭充能不被换歌销毁（顶多溢出），所以它没有这个约束。
/// </para>
/// <para>
/// <b>为什么按「选择规则会选中的那一发是不是换歌」判，而不是「域里有没有换歌」。</b>换歌不以任何特权身份
/// 出现——它和别的候选一样由收益算术定价、按同一套规则排序，胜出之后才轮到本依赖把诗心出口提到它前面。
/// 所以销毁者是「按现状会被选中的那一发换歌」，判据必须先看选择规则选谁，再只对那个具体销毁者让位；
/// 域里若有别的动作靠更大 Gain 胜出，本规则一律不介入——即「不普遍压过所有动作」。
/// </para>
/// <para>
/// 本类型只回答依赖关系本身（谁是销毁者、谁被销毁、这一格容不容得下两发），**不做任何选择**：
/// 常规胜者与被提前的那一发都由 <see cref="GreedyPolicy"/> 的唯一选择规则算，
/// 依赖因此不会另立一份 argmax、也不会在软约束序上给出与策略不同的「常规胜者」。
/// </para>
/// <para>
/// 只做结构性偏序，不引入连续 Urgency 分数 / <c>LossIfDeferred</c> 数值档、不展开第二发、
/// 不改组内顺序。「切歌会清诗心值多少威力」
/// （<c>PitchPerfectPotency(repertoire)</c>，1/2/≥3 = 100/220/360）的算术只在
/// <c>BardSongValue.SwitchStockDelta</c> / <c>BardDamageModel.PitchPerfectPotency</c> 一处，本规则不另算。
/// </para>
/// </summary>
public static class ResourceDependency
{
    // 本格至少要容得下「完美音调 + 换歌」两发；WeaveCapacityFact 的读数含本帧这一发，
    // 所以下限是 2（= 选完这一发还剩 ≥1 发，换歌落在同一 GCD 周期的第二个织入槽）。
    // 这是权威读数：只剩 1 发时先打 PP 会把歌挤到下一个 GCD（净亏），不介入。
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
