using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 诗人的技能表：把生成事实（<see cref="GeneratedFacts.Actions"/>）翻成内核认得的形状。
///
/// <para>
/// <b>为什么不另抄一份数值</b>：事实表是世界与导出器共用的唯一源。内核若自己写一份复唱与威力，
/// 两边就有两个真相，而"规划器的结论与模拟世界对不上"会是最难查的一类错——
/// 因为两边单独看都对。这里只做**形状转换**（字符串 kind → 枚举、条件对象 → 可判定结构），
/// 一个数值都不重新声明。
/// </para>
/// <para>
/// <b>复唱组的编码</b>：事实里的 <c>RecastGroup</c> 是 <c>-1 / 9 / 57</c> 三种。负数表示
/// "这个动作独占一组"，由本表在加载时分配一个不冲突的正数键（见 <see cref="GroupKeyOf"/>）；
/// <c>9</c> 是失血箭那一族（失血箭 / 死亡箭雨 / 碎心箭共享三层充能），<c>57</c> 是全局 GCD 档。
/// 内核从不看负组号，所以"独占"必须在**进入内核之前**就变成具体键，
/// 否则所有 <c>-1</c> 的动作会被并成同一个组——那正好是"碎心箭与死亡箭雨共享复唱"的反面错误。
/// </para>
/// </summary>
public static class BardActionTable
{
    /// <summary>全局 GCD 复唱组：事实表里所有 GCD 都声明成 57。</summary>
    public const int GcdRecastGroup = 57;

    /// <summary>失血箭那一族的复唱组：失血箭 / 死亡箭雨 / 碎心箭共享三层充能。</summary>
    public const int BloodletterRecastGroup = 9;

    /// <summary>
    /// **这一发在满级是不是已经被别的形态取代了。**
    ///
    /// <para>
    /// 事实表同时记着"同一槽位的低级形态"与"升级形态"，并用 <c>ReplacementMinLevel</c>
    /// 指明从哪一级起后者取代前者（<c>16495 burst-shot</c> 在 76 级取代 <c>97 heavy-shot</c>，
    /// 如此七对）。内核没有等级概念，它只知道 100 级这一档——于是**低级形态根本不该进候选域**。
    /// </para>
    /// <para>
    /// 放它们进去的后果不是"多一个选择"，而是**方案签得出来、一发也交不出去**：
    /// 搜索会挑 97（160 威力，和 16495 一样能占一个 GCD 格），而包的动作目录里只有 16495
    /// （<c>BardActions.TryFindByCanonicalId</c> 反向查的是 <c>CanonicalId</c>）。
    /// 桥因此以 `unknown-action` 拒绝签 token，`PlansAdopted` 照涨、`SubmissionHandedOut` 恒 0。
    /// </para>
    /// </summary>
    public static bool IsSuperseded(int actionId)
    {
        // 静态不可变事实，问一次就够了：`CandidateActions` 每节点按每条动作调一次，
        // 而每次调用都要扫一遍 40 条事实表。缓存成 `HashSet` 后是常数时间。
        return SupersededIds.Contains(actionId);
    }

    /// <summary>被更高级形态取代的动作 id 集合（`IsSuperseded` 的热路径缓存）。</summary>
    private static readonly HashSet<int> SupersededIds = BuildSupersededIds();

    private static HashSet<int> BuildSupersededIds()
    {
        var set = new HashSet<int>();
        foreach (var action in GeneratedFacts.Actions)
        {
            if (action.ReplacementMinLevel > 0)
                set.Add((int)action.CanonicalId);
        }

        return set;
    }

    // 独占组的键从 100 起分配，避开事实表里出现过的组号（9 / 57）。
    private const int ExclusiveGroupBase = 100;

    private static readonly BardActionSpec[] Table = Build();

    /// <summary>全部动作规格（按事实表顺序；下标不是动作 id，查表请用 <see cref="Find"/>）。</summary>
    public static ReadOnlySpan<BardActionSpec> Actions => Table;

    /// <summary>按机制侧动作 id 查规格；找不到返回 <c>null</c>。</summary>
    public static BardActionSpec? Find(int actionId)
    {
        // 走 id → 下标表而不是线性扫。`Find` 在 `IsLegal` 里是热路径：
        // 每个搜索节点要按 26 条候选各查一次，线性扫 40 条 × 26 × 每帧数百节点
        // 是实测里 `IsLegal` 那 7.27 µs/节点的主要来源之一。表是静态不可变的，
        // 所以在静态构造里建一次即可。
        return ByActionId.TryGetValue(actionId, out var index) ? Table[index] : null;
    }

    /// <summary>动作 id → <see cref="Table"/> 下标的反查表（`Find` 的热路径索引）。</summary>
    private static readonly Dictionary<int, int> ByActionId = BuildByActionId();

    private static Dictionary<int, int> BuildByActionId()
    {
        var map = new Dictionary<int, int>(Table.Length);
        for (var index = 0; index < Table.Length; index++)
            map[Table[index].ActionId] = index;
        return map;
    }

    /// <summary>
    /// 把一个动作归到它的复唱组键。**独占动作按动作 id 派生一个稳定键**——
    /// 稳定是因为跨进程/跨次运行必须得到同一个键，否则搜索的缓存会因运行而异。
    /// </summary>
    public static int GroupKeyOf(in BardActionSpec spec) => spec.RecastGroup >= 0
        ? spec.RecastGroup
        : ExclusiveGroupBase + spec.ActionId;

    /// <summary>
    /// 这个动作是否**必须指定一个敌对目标**：它声明了至少一条挂在目标身上的状态（DoT 与 debuff）。
    ///
    /// <para>
    /// 判据取"声明里有没有 <c>side=target</c> 的状态"，而不是按动作 id 写一张表：
    /// 事实表已经说清"这一发把东西挂到谁身上"，第二份名单只会与它跑开。
    /// </para>
    /// <para>
    /// 少了这条判据的后果是**静默的**：候选域把每一发都做成"对自己"，
    /// 于是所有 DoT 动作要么挂不上（被当成失败分支丢掉）、要么被挂到没有目标的
    /// <see cref="PlanTargetId.None"/> 上——两种都不会让任何断言变红，只是搜索域少掉一半。
    /// </para>
    /// </summary>
    public static bool RequiresHostileTarget(in BardActionSpec spec)
    {
        foreach (var status in spec.AppliedStatuses)
        {
            if (string.Equals(status.Side, "target", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 这个动作是否**发起**一条挂在目标身上、会周期性跳伤害的 DoT。
    ///
    /// <para>
    /// 判据取"声明里有一条 <c>side=target</c> 且到期时长达到 <see cref="GeneratedFacts.DotDurationMs"/>
    /// 一档的状态"——即那条东西真的会跳满 45 秒，而不是一个短 debuff。用它的是
    /// <see cref="BardPlanningKernel.IsLegal"/> 的寿命门：只有这类动作的收益会被目标的剩余寿命
    /// 截断，短 debuff 与纯伤害技能不受影响。
    /// </para>
    /// <para>
    /// 不按动作 id 写名单：事实表已经说清"这一发挂什么、挂多久"，第二份名单只会与它跑开。
    /// </para>
    /// </summary>
    public static bool IsDotAction(in BardActionSpec spec)
    {
        foreach (var status in spec.AppliedStatuses)
        {
            if (!string.Equals(status.Side, "target", StringComparison.Ordinal))
                continue;
            if (status.DurationMs >= GeneratedFacts.DotDurationMs)
                return true;
        }

        return false;
    }

    private static BardActionSpec[] Build()
    {
        var actions = GeneratedFacts.Actions;
        var result = new BardActionSpec[actions.Length];
        for (var index = 0; index < actions.Length; index++)
        {
            var fact = actions[index];
            result[index] = new BardActionSpec
            {
                ActionId = (int)fact.Id,
                CanonicalId = (int)fact.CanonicalId,
                Key = fact.Key,
                Kind = KindOf(fact.Kind),
                Potency = fact.Potency,
                RecastMs = (long)fact.RecastMs,
                Charges = fact.Charges,
                RangeYalms = fact.RangeYalms,
                ResourceCost = fact.ResourceCost,
                CastMs = fact.CastMs,
                AnimationLockMs = (long)fact.AnimationLockMs,
                RecastGroup = fact.RecastGroup,
                Level = fact.Level,
                Preconditions = fact.Preconditions,
                GaugeEffects = fact.GaugeEffects,
                AppliedStatuses = fact.AppliedStatuses,
                ConsumedStatuses = fact.ConsumedStatuses,
                ConsumeOnlyFirstAvailableStatus = fact.ConsumeOnlyFirstAvailableStatus
            };
        }

        return result;
    }

    // 事实表用字符串声明种类；这里做唯一一次转换，认不出的种类**抛**而不是猜一个默认值。
    private static PlanActionKind KindOf(string kind) => kind switch
    {
        "gcd" => PlanActionKind.Gcd,
        "ogcd" => PlanActionKind.Ogcd,
        "item" => PlanActionKind.Item,
        "potion" => PlanActionKind.Potion,
        _ => throw new InvalidOperationException($"The facts table declares an unknown action kind '{kind}'.")
    };
}

/// <summary>
/// 一个诗人动作的内核侧规格。字段全部来自 <see cref="GeneratedFacts"/>，本类型只负责形状。
/// </summary>
public sealed class BardActionSpec
{
    /// <summary>机制侧动作 id（事实表的键）。</summary>
    public int ActionId { get; init; }

    /// <summary>规范动作 id；0 表示与 <see cref="ActionId"/> 相同。</summary>
    public int CanonicalId { get; init; }

    /// <summary>catalog 键（诊断与对账用；内核热路径不比字符串）。</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>动作种类。</summary>
    public PlanActionKind Kind { get; init; }

    /// <summary>威力（100 级口径）；0 = 不造成伤害。</summary>
    public float Potency { get; init; }

    /// <summary>单层复唱时长毫秒。</summary>
    public long RecastMs { get; init; }

    /// <summary>满充能层数。</summary>
    public int Charges { get; init; }

    /// <summary>射程（雅尔姆）。</summary>
    public float RangeYalms { get; init; }

    /// <summary>资源消耗。</summary>
    public uint ResourceCost { get; init; }

    /// <summary>咏唱时长毫秒；瞬发为 0。</summary>
    public long CastMs { get; init; }

    /// <summary>动画锁毫秒。</summary>
    public long AnimationLockMs { get; init; }

    /// <summary>事实表里的复唱组号；负数表示独占（见 <see cref="BardActionTable.GroupKeyOf"/>）。</summary>
    public int RecastGroup { get; init; }

    /// <summary>学会该动作所需等级。</summary>
    public int Level { get; init; }

    /// <summary>可用性前提：全部满足才可用。</summary>
    public GeneratedFactCondition[] Preconditions { get; init; } = [];

    /// <summary>提交成功时对量谱做的变更。</summary>
    public GeneratedFactGaugeEffect[] GaugeEffects { get; init; } = [];

    /// <summary>提交成功时挂到目标/自己身上的状态。</summary>
    public GeneratedFactAppliedStatus[] AppliedStatuses { get; init; } = [];

    /// <summary>提交成功时从自己身上移除的状态。</summary>
    public uint[] ConsumedStatuses { get; init; } = [];

    /// <summary>按优先级只消耗首个存在的状态，其余保留。</summary>
    public bool ConsumeOnlyFirstAvailableStatus { get; init; }

    /// <summary>这个动作是否是 GCD（决定它吃不吃 GCD 槽）。</summary>
    public bool IsGcd => Kind == PlanActionKind.Gcd;
}
