using AEAssist.ACR.Shared;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 本包声明的起手 plan：序列本身来自 `src/AEAssist.ACR.Shared/BardOpeners.cs`（链接进本包 DLL），
/// 这里只把它翻译成 `PlanDefinition`（目录换成本包的 `<see cref="BardActions"/>`）。
/// 为什么训练出来的包也要有固定起手：策略是**每帧独立 argmax**，表达不了"这一发之后立刻接那一发"。
/// 实测（设计文档 §31）近最优计划愿意拿 2.4% 自己的伤害换 9.7% 的队友伤害去把爆发压进团辅窗口，
/// 而每帧打分够不到这个顺序——它由 `ExpectedPotency` 的常量与每格两个 oGCD 插槽定住。
/// 所以起手交给数据（固定序列），起手之后才交回策略。
/// </summary>
internal static class BardAiPlans
{
    /// <summary>起手整段的截止时间：与手写包同一口径（一段起手最长 45 秒）。</summary>
    private const long OpenerDeadlineMs = 45_000;

    /// <summary>
    /// 「只预铺一发狂风蚀箭，之后全交给策略」的 plan key。**这是本包自己的第七套起手**，
    /// 不进 `BardOpeners`（那是固定起手表，不是"把起手交给模型"）：
    /// 它存在的意义是当**对照组**——量"固定 3G 序列"与"只钉住预铺 DoT、其余由权重自己排"差多少。
    /// 训练器 `--opener=prepull` 与设置页里那一项都用这个 key。
    /// </summary>
    public const string PrepullKey = "opener.prepull";

    /// <summary>构建全部内置起手（每套一个 plan，键与手写包相同；末尾追加本包自己的预铺版）。</summary>
    /// <summary>
    /// 构建全部内置起手，**不带每步复检**。只用于"列 plan 清单"这类与执行无关的场合——
    /// 生产装配走 <see cref="Build(BardControl?)"/>。
    ///
    /// <para>
    /// 显式写成零参重载（而不是靠可选参数）是因为有地方按名字反射取 `Build`：
    /// 可选参数在**反射**里不算零参，`Type.EmptyTypes` 会取不到方法，
    /// 而那在读数上表现为"plan 构建失败"。
    /// </para>
    /// </summary>
    public static IReadOnlyList<PlanDefinition> Build() => Build(control: null);

    /// <summary>构建全部内置起手，并把 <paramref name="control"/> 作为每一步的复检判据。</summary>
    public static IReadOnlyList<PlanDefinition> Build(BardControl? control)
    {
        var plans = new List<PlanDefinition>(BardOpeners.All.Count + 1);
        foreach (var openerKey in BardOpeners.All)
        {
            if (BardOpeners.Sequence(openerKey) is { } sequence)
            {
                plans.Add(PlanSequence.BuildOpener(
                    openerKey, OpenerDeadlineMs, sequence, BardActions.Entries, GuardFor(control)));
            }
        }

        plans.Add(PlanSequence.BuildOpener(
            PrepullKey, OpenerDeadlineMs, PrepullSequence(), BardActions.Entries, GuardFor(control)));
        return plans;
    }

    /// <summary>
    /// <summary>
    /// **每一步提交前的复检判据**（P2 旁路关闭点）。
    ///
    /// <para>
    /// 以前 `<see cref="AllowedBy"/>` 只在**请求 plan 之前**问一遍，于是"起手跑到第 3 步时
    /// 按下热键关爆发"不会挡住第 4 步——一次请求通过之后整段序列不再问任何问题。
    /// 把这个委托交给 `PlanSequence` 的**每一步**，才叫"每一步都被复检"。
    /// </para>
    /// <para>
    /// <paramref name="control"/> 为 null 时返回"一律放行"的守卫：构建 plan 与执行 plan 是两件事，
    /// 而判据要的是"此刻的控制状态"，那只有执行期才有。生产装配
    /// （`BardAiRotationEntry.Create(control, host)`）传入真实 control，于是每步都真的被问一次。
    /// </para>
    /// <para>
    /// 药水/道具由宿主解析（`CanonicalId = 0`），不在 `BardAction` 决策空间里，所以这一层
    /// **没有**关于它们的判据——放行是如实的"我不知道"，而不是"跳过复检"。
    /// 守卫位置仍在药水短路**之前**，将来有判据只需改这里。
    /// </para>
    /// </summary>
    private static Func<ActionCatalogKey, bool> GuardFor(BardControl? control)
    {
        if (control is null)
            return static _ => true;

        return key =>
            key.Value == "potion"
            || !BardActions.TryParseKey(key.Value, out var actionId)
            || !control.IsBlocked(actionId);
    }
    // 一步：倒计时 1.5 秒预铺狂风蚀箭（真机上 DoT 先落地，开打那一刻它已经在跳）。
    // 歌、第二条 DoT、四件爆发、以及之后每一拍的全部 oGCD 都由策略按权重排——这正是"AI 自己规划起手"。
    private static SequenceStep[] PrepullSequence() => SequenceStep.Number(
        SequenceStep.Gcd(new ActionCatalogKey("stormbite"), countdown: 1_500));

    /// <summary>
    /// 玩家手动控制是否允许这一套起手整段跑完：序列里**每一步**的动作都不在禁用名单/类别开关里。
    /// 一条被关掉的技能出现在固定序列里，mask 是拦不住的（plan 不走策略的候选集），
    /// 所以"关爆发/关 DoT/禁用某技能"必须在这里挡在**请求 plan 之前**——
    /// 否则玩家关掉爆发，起手照样把猛者/战斗之声/光明神/纷乱箭按出去（实测：受限场景出现 5 次违规提交）。
    /// 药水不在 <see cref="BardAction"/> 决策空间里（`CanonicalId = 0`，由宿主解析），不参与这条判据。
    /// </summary>
    public static bool AllowedBy(string openerKey, BardControl control)
    {
        if (SequenceOf(openerKey) is not { } sequence)
            return false;
        foreach (var step in sequence)
        {
            if (step.Action is not { } actionKey)
                continue;
            var key = actionKey.Value;
            if (key == "potion")
                continue;
            if (BardActions.TryParseKey(key, out var actionId) && control.IsBlocked(actionId))
                return false;
        }

        return true;
    }

    private static SequenceStep[]? SequenceOf(string openerKey) =>
        openerKey == PrepullKey ? PrepullSequence() : BardOpeners.Sequence(openerKey);
}
