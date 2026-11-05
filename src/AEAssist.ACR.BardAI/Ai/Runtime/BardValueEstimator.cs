using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **搜索眼里的一个状态值多少**——BardPlannerBridge 里"给节点打分"的那一段。
///
/// <para>
/// 三档顺序是刻意的、且有优先级：内核的终止值（战斗结束 / 越过终点 / 死亡时是 0，其余 NaN）
/// → W4 的离线价值模型（有就信它）→ 闭式下界兜底（HorizonScore + BuffCarryValue）。
/// 三档**互斥**，不是相加：模型已经把 DoT 与增伤的贡献算进去了，再叠一次就是重复计价。
/// </para>
/// <para>
/// <b>它不认识方案、不写缓存、不判合法性。</b> 输入是一个状态与一个视界，输出一个数；
/// 搬出来之后，那个数错了不再需要在一个 2 200 行的文件里找。
/// </para>
/// </summary>
public sealed class BardValueEstimator
{
    // W4 的离线价值模型。**只影响"离视界还远的地方值多少"，不改任何合法性判据**：
    // 它替换的是 EstimateReturnToGo 里那段手写闭式兜底，不是 IsLegal、不是候选域、
    // 也不是搜索本身。
    //
    // 为 null 是**正常状态**，不是配置错误：训练器、教师、内核夹具、以及所有只跑数值的
    // 测试都不该被一个 159 KB 的产物拴住，它们用闭式兜底就能跑（那正是 W4b 之前的行为）。
    private readonly LoadedPlanModel? _valueModel;

    private readonly BardPlanningKernel _kernel;

    /// <summary>生产用的视界（一整条 DoT）。训练侧写特征用的是同一个常数，两边必须同刻度。</summary>
    private readonly long _horizonMs;

    /// <summary>构造一个估值器。</summary>
    public BardValueEstimator(BardPlanningKernel kernel, long horizonMs, LoadedPlanModel? valueModel)
    {
        _kernel = kernel;
        _horizonMs = horizonMs;
        _valueModel = valueModel;
    }

    /// <summary>生产用的视界。</summary>
    public long HorizonMs => _horizonMs;
    // 在线搜索的状态估值。
    //
    // **`EstimateReturnToGo` 对战斗中央的状态一律返回 `NaN`**：链路是
    // `BardPlanningKernel.EstimateReturnToGo` → `EstimateTerminalValue` → `BardRewardModel.TerminalValue`，
    // 只有"战斗结束 / 过 `CombatEndMs` / 死亡"三种情形返回 0，其余全是 `NaN`
    // （`BardRewardModel.cs` 的 `TerminalValue` 分支，理由写在它的 doc 里：拿不到就只说拿不到）。
    // 于是 `PlanDeadlineSearch.Run` 里每条动作边的分数都是 `NaN`，而前沿堆把 `NaN` 排在最后
    // （`PlanFrontierHeap.cs` 的 `Push`/`Pop`）⇒ **"最佳优先"退化成"深层优先"，实际交出去的
    // 是贪婪播种那一条**。
    //
    // 那个退化不是抽象的：实测（视界 45 000、节点预算 20 000、真内核、带一个敌人的起点）——
    // 冷起点交出的方案是 `3562,0,3558,0,16495,0,36975,0,...`，**一条 DoT 都没有**，
    // 因为贪婪播种只按"即时转移收益"排序，而两条 DoT 的即时收益（150 / 100）低于
    // 直线射击（220）与侧风（400）。唱了放浪神之后更糟：方案退化成一串铁颚 ×18。
    // 把估值换成 `HorizonScore` 后，同一份输入交出 `7407,3562,3558,36975,...,7406,...`
    // 并带上 **12 条 DoT**，ledger 分数从 6 655 升到 **7 480**（冷）/ 3 093 升到 **5 965**（唱过歌）。
    //
    // **所以这里做"能读就读、读不到退回可读的那部分"**：`V` 读不到时用
    // `BardRewardModel.HorizonScore`——它只算"已经挂上的 DoT 在剩余区间跳多少"，
    // 不猜还没做的决策（`HorizonScore` 的 doc 逐字写了这条界线），是唯一诚实的可读部分。
    // 它是**下界**，不是 `V`：`LastPlanScore` 因此仍是下界口径，不能与离线标签直接比。
    //
    // 不传常数（`0f`）的理由与上面同源：那会让 f 退化成"只比累计收益"，
    // 前置条件变成"谁先被打出来谁赢"，与"哪条路更值"无关。
    public float EstimateReturnToGo(PlannerState state, long horizonMs)
    {
        Calls++;

        var terminal = _kernel.EstimateReturnToGo(state, horizonMs);
        if (!float.IsNaN(terminal))
        {
            TerminalHits++;
            return terminal;
        }

        if (TryModelledValue(in state, horizonMs, out var modelled))
        {
            ModelledHits++;
            return modelled;
        }

        ClosedFormHits++;
        return ClosedFormValue(in state, horizonMs);
    }

    /// <summary>
    /// 闭式兜底：<c>HorizonScore + BuffCarryValue</c>。
    ///
    /// <para>
    /// 抽成一个方法是因为它有两个消费者：档三的返回值，以及**残差模型**的还原基数
    /// （<see cref="PlanResidualLabel.Compose"/>）。两处各写一遍就会有两套可能对不上的口径，
    /// 而残差口径对不上时的症状是"模型装上了、读数却像没装"。
    /// </para>
    /// </summary>
    private float ClosedFormValue(in PlannerState state, long horizonMs)
    {
        var passive = _kernel.HorizonScore(state, horizonMs);
        if (float.IsNaN(passive))
            passive = 0f;

        return passive + BuffCarryValue(in state, horizonMs);
    }

    /// <summary>
    /// **闭式估值**（档三那条：<c>HorizonScore + BuffCarryValue</c>），供残差标签取样。
    ///
    /// <para>
    /// 单开一个公开入口而不是让取样方自己拼：残差 = 实测 − 闭式，而"闭式"必须是生产代码
    /// 真正会加回去的那个数。取样方若自己写一份近似，训出来的残差就与生产还原时的基数不同，
    /// 症状是"模型装上了、估值却整体偏移"。
    /// </para>
    /// </summary>
    public float ClosedFormValueOf(in PlannerState state, long horizonMs) =>
        ClosedFormValue(in state, horizonMs);

    /// <summary>
    /// **三档命中的计数**（P0.1）。三档互斥，任何一次调用恰好落进一个档位。
    ///
    /// <para>
    /// 之所以必须先有这组数：改动过的估值项到底走没走进生产，此前只能靠"读数字变没变"去猜，
    /// 而读数不变既可能是"这项没用"、也可能是"这项根本没被调用"。两者在读数上无法区分。
    /// 有了计数器，`Calls` 涨而某一档一次没涨，就说明那条分支在生产上是死的。
    /// </para>
    /// <para>
    /// 判据（计划 P0.1）：<c>TerminalHits + ModelledHits + ClosedFormHits == Calls</c> 恒成立。
    /// </para>
    /// </summary>
    public long Calls { get; private set; }

    /// <summary>档一：内核终止值（战斗结束 / 越过终点 / 死亡）。</summary>
    public long TerminalHits { get; private set; }

    /// <summary>档二：W4 离线价值模型命中。</summary>
    public long ModelledHits { get; private set; }

    /// <summary>档三：闭式兜底（<c>HorizonScore + BuffCarryValue</c>）。</summary>
    public long ClosedFormHits { get; private set; }

    /// <summary>模型存在但输入越界 / 预测不可用，退回闭式兜底的次数。</summary>
    public long ModelRejectedHits { get; private set; }

    /// <summary>把计数清零（每回合开始时调，与 `BardPlannerBridge` 的其余读数同一步）。</summary>
    public void ResetCounters()
    {
        Calls = 0;
        TerminalHits = 0;
        ModelledHits = 0;
        ClosedFormHits = 0;
        ModelRejectedHits = 0;
    }


    // **W4 的离线价值模型在这里被真正消费。**
    //
    // 它替换的是上面那段"下界兜底"，不是合法性判据、不是候选域、也不是搜索——本类其余部分
    // 对"有没有模型"完全无知。
    //
    // 三条边界，任何一条不满足就退回闭式兜底（不是返回 0、不是抛）：
    //   ① **终止状态先走内核那一档**：`EstimateReturnToGo` 在战斗结束 / 越过终点 / 死亡时
    //      返回 0，那个 0 是定义的一部分，不能被模型的预测覆盖。
    //   ② **训练集没见过的输入**：`TryEvaluate` 的越界与 `Evaluate` 是同一条判据，只是返回
    //      false 而不是抛。战斗里合法出现的组合远超训练集（`InputUpperBound` 是训练行最大值），
    //      一条没见过的增益条数就足以越界——那时用闭式兜底继续打，比让 ACR 停下来诚实。
    //      这类失败**每帧都会被遇到**，所以它不是异常路径，是正常路径的一支。
    //   ③ **模型的预测口径是"到视界的累计伤害"**，与 `HorizonScore + BuffCarryValue` 同一个量纲
    //      （都是伤害点），所以两者可以互换，**但不能相加**——模型已经把 DoT 与增伤的贡献算进
    //      去了，再叠一次就是重复计价。
    //
    // 视界**恒为 `NowMs + HorizonMs`**，不看调用方传进来的那一个。
    //
    // 上一版这里写的是"取调用方给的那个（搜索里恒为 `NowMs + HorizonMs`）"，理由是
    // "模型必须对规划器真正在比较的那个跨度估值"。那句话在搜索**内部**是错的：搜索把
    // 视界固定在方案起点（`start.NowMs + h`），于是随着节点推进，`horizon − state.NowMs`
    // 一路变短——而教师侧写特征时每一个样本都写常数 `PlanFeatures.LookAheadMs`。
    //
    // 实测（`AE4_PROBE` 打印 `|z| > 4` 的特征，2026-11-02）：
    //   `now=100` → 无该列异常（正好 37500）；`now=700` → `0:36900(z=-600)`。
    // 训练集中这一列方差≈0 ⇒ 尺度=1 ⇒ 生产侧那点缩短在模型看来是 **600 个标准差**，
    // 整行被推到饱和区。修完 `Mp` 之后估值仍在 −21 万这一侧，主因就是它。
    //
    // 结论：特征表里"还剩多久"是**一个刻度常量**，不是搜索进度。要让模型感知进度就得
    // 由教师与生产**同时**改成随节点变化的口径，那是重训一次的事，不是在这里各写一套。
    private bool TryModelledValue(in PlannerState state, long horizonMs, out float value)
    {
        _ = horizonMs;
        value = 0f;
        if (_valueModel is null)
            return false;

        var horizon = state.NowMs + _horizonMs;

        // **特征行的两个字段必须在这里归零，不能指望调用方**（P3）。
        // 训练集的特征是"生产投影"的形状：`CombatEndMs` 未知、`Mp` = 0（生产每帧从
        // `BardPlanningKernel.EmptyUnknown` 投影，这两个字段本来就是这样）。而离线世界线
        // （`eval leaf-log`、`eval siblings`、planner 测试）里的状态带着内核自己的视界与
        // 真实法力值，直接写进特征行就是**训练分布之外的一行**，装载器的越界判据会
        // 一个不落地拒掉。
        //
        // 实测：在没有这一行的时候，`eval leaf-log --model=…` 的 45 154 次估值里
        // `modelled=0 / rejected=45154`，于是 DAgger 的第 1~3 轮采到的分布与第 0 轮
        // 逐字节相同（`leaf-k1/k2/k3.jsonl` 与 `leaf-k0.jsonl` 同哈希）——模型从没被问过，
        // 而"采样器升幅 min=0 max=0"是唯一能看出来的线索。
        var featureState = state;
        featureState.CombatEndMs = PlannerClock.UnknownMs;
        featureState.Mp = 0;
        PlanFeatures.Write(in featureState, horizon, _featureRow, _featureMask);
        if (!_valueModel.TryEvaluate(_featureRow, _featureScratch, out value) || !float.IsFinite(value))
        {
            // 模型在，但这一个状态被越界判据挡下来。**这是正常路径的一支**（战斗里合法出现的
            // 组合远超训练集），所以单独计数：它是"模型覆盖率"的读数，不是异常。
            ModelRejectedHits++;
            return false;
        }

        // **残差产物要加回闭式基数**（P3）。模型输出的是"闭式错在哪"，不是回报本身；
        // 不加这一行会把估值压成差额（几十到几百），搜索会把所有状态看成几乎等价，
        // 症状是"模型装上了、方案却退化成随便打"。
        //
        // 判据取产物里的 `LabelUnit` 而不是构造期开关：口径属于产物，属于哈希的一部分，
        // 于是"同一份权重按残差读"与"按回报读"不可能被同一份配置混用。
        if (string.Equals(_valueModel.Bundle.LabelUnit, PlanResidualLabel.LabelUnit, StringComparison.Ordinal))
        {
            var scale = OpenLoopScaleOf(in state, horizon);
            if (scale > 0f)
                value = PlanResidualLabel.Compose(ClosedFormValue(in state, horizon), value, scale);
            else
                value = ClosedFormValue(in state, horizon);
        }

        return true;
    }

    // 特征行与掩码是**跨调用复用**的：这条路径每帧被问上千次，每次新开
    // `float[68] + byte[9]` 会把估值变成分配热点（W3 量过：整帧 2.75 MB）。
    // `PlanFeatures.Write` 自己会清零两者，所以复用不会留下上一次的位。
    private readonly float[] _featureRow = new float[PlanFeatures.Count];
    private readonly float[] _featureScratch = new float[PlanFeatures.Count];
    private readonly byte[] _featureMask = new byte[PlanFeatures.MaskBytes];

    // **已挂自身增伤的"携带价值"**：这些 buff 还能让我多打多少伤害。
    //
    // 为什么必须有这一项：`HorizonScore` 只算"已经挂上的 DoT 在剩余区间跳多少"，
    // 而诗人的爆发开关（猛者强击 101 / 战斗之声 118 / 光明神的最终乐章 25785 / 纷乱箭 107）
    // **自身威力是 0**，它们的全部价值都体现在"接下来二十秒里每一发都乘 1.15"。
    // 于是"现在开爆发"与"现在打一发填充"在任何只看即时伤害的估值下都是 0 : 220——
    // 搜索永远不会主动先开爆发，方案里的 101 只是主循环偶然展开到的位置。
    //
    // 实测（`AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants`，1200 帧）：
    // 没有这一项时，每帧采用的方案里 101/107/118 排在第 17–20 步，而 lane 只执行第 0 步
    // ⇒ 120 秒里四个爆发开关**一发都没用**，GCD 48 发、威力 18 655（阈值 20 600）。
    //
    // **这是一项明确的下界修正，不是"未来决策"的替代量。**
    // 它只回答"已经挂着的加成在剩下的时间里值多少"，按"每个 GCD 槽塞一发填充"结算，
    // 不假设任何还没做的决策，也不猜爆发窗什么时候开。`TerminalValue` 仍然是
    // `NaN`/0 三档，没有被这里污染——这一项只进**估值兜底**，W4 的离线价值函数会把它整个替换掉。
    //
    // 只算**有已知到期时间**的槽位：没有到期时间的加成不能外推（那等于假设它永远挂着）。
    private static float BuffCarryValue(in PlannerState state, long horizonMs)
    {
        var combined = BardDamageModifiers.ProductAt(in state, state.NowMs)
            * BardRateModifiers.MultiplierAt(in state, state.NowMs);
        if (!(combined > 1f))
            return 0f;

        var earliestExpiry = long.MaxValue;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed || !slot.HasKnownExpiry)
                continue;
            if (slot.ExpiresAtMs > state.NowMs && slot.ExpiresAtMs < earliestExpiry)
                earliestExpiry = slot.ExpiresAtMs;
        }

        if (earliestExpiry == long.MaxValue)
            return 0f;

        // **开怪之前的增伤不产生任何价值。**
        //
        // 倒计时期间可以合法地提前挂自身增益（`BardPlanningKernel` 的预拉门只拦"会命中目标"的动作，
        // 自身 buff 不受限——真机上也能提前开），但那段时间里没有任何伤害在结算，
        // 所以增益不该在开怪之前记任何账。
        //
        // 读数（`--ai-run` 倒计时阶段，2026-11-03）：15 000 ms 倒计时里，规划器在还剩
        // **14 900 ms** 就交了猛者（101）、14 300 ms 交了战斗之声（118）。两者都是 25 000 ms
        // 的爆发开关，提前 14.9 秒开掉意味着整段爆发窗落在开怪之前。
        //
        // 三组隔离实验确定了"该在哪一层修"（每一组都重编后重跑）：
        //   ① 把加成价值**按开怪时刻起算**（14.9 秒浪费 ⇒ 只剩 10.1 秒，330 → 132）：
        //      读数**逐位不变**。132 仍是正数，而搜索看到的是"现在开立刻 +132"。
        //   ② 把节点预算从 250 抬到 **20 000**（80 倍）：读数**逐位不变**。
        //      ⇒ 不是搜不深，是加深也没有更好的路可找。
        //   ③ 倒计时期间直接记 **0**：两发提前出手**全部消失**。
        //
        // ①和③的差别暴露了真正的结构：`RankOf` 是 `accumulated + (V(next) − V(start))`，
        // 而 `V` 只计**已经挂上去的**效果——它不含"以后还能开一次"这个选项的价值。
        // 于是任何"加上一个效果"的动作在当前节点都表现为净增益，**开得越早显得越划算**，
        // 而"等到开怪再开"在估值里根本不会出现。这不是数值大小问题，是这条估值式看不见
        // "推迟"这件事（同一族缺陷在本文件 `TryModelledValue` 的注释里也记了一次：
        // 那时候的形态是视界随节点缩短）。
        //
        // 所以修在这里、并且是**记 0 而不是记小**：倒计时期间那 25 秒确实在被消耗，
        // 但把 132 记在"现在"会给出一个让搜索提前开火的激励，而正确的记账是——
        // 这一段没有伤害，就没有增伤的值；等真开打了（`PullAtMs <= NowMs`）才从 0 起算。
        // 这是一个**下界**，与 `BuffCarryValue` 整体的定位一致（本方法的 doc 开头就写明
        // 它只做下界修正、W4 的离线价值函数会把它整个替换掉）。
        if (state.InCountdown && PlannerClock.IsKnown(state.PullAtMs) && state.PullAtMs > state.NowMs)
            return 0f;

        var until = Math.Min(earliestExpiry, horizonMs);
        var remaining = until - state.NowMs;
        if (remaining <= 0)
            return 0f;

        var gcdSlots = remaining / BardJobFacts.GcdSlotMs;
        // 这里保留兜底常数：携带价值是一个**下界修正**，它必须总能给出一个数。
        var filler = BestLegalGcdPotency(in state);
        if (filler <= 0f)
            filler = BuffCarryFillerFallbackPotency;

        return gcdSlots * filler * (combined - 1f);
    }

    // 携带价值里那发"填充"按多少威力算。
    //
    // **曾经是常数 220（直线射击）。那个常数让爆发窗的定价失真到看不见对齐。**
    //
    // 读数（lindwurm `trace`，2026-11-04）：第 2 个爆发窗只有 9.3 秒 4 个 GCD，
    // 因为光明神在 123 600 就开了（此时猛者还没好），两者的交集被压到
    // `134 300..143 600`。若把光明神压到 129 200（与猛者同时），交集正好 20 秒、7 个 GCD。
    // 搜索不肯等，不是因为它算不出"等更值"，而是因为它把窗内每格记成 220：
    // 光明神单独 20 秒 = 8 × 220 × 0.02 ≈ **35.2**，压缩成满窗 = 8 × 220 × 0.17 ≈ **40.5**，
    // 只多 5.3，而晚开 5.6 秒在 `DelayCost` 里值 ≈ 9.9 ⇒ 永远不划算。
    // 真实价值在那几个 700 级威力的 GCD 上（4 个额外 GCD × 700 × 0.17 ≈ **476**），
    // 220 这个填充威力把它整个抹掉了。
    //
    // 现在改成读**这一刻真正打得出多高**：扫一遍技能表，跳过被取代的低级形态，
    // 满足前提的 GCD 里取最大威力。这与 `IsLegal` 用的是同一批判据（`BardMechanics.Satisfies`），
    // 不新增第二个真相。取不到任何合法 GCD 时退回 220——那一格本来也塞不进东西。
    private static float FillPotency(in PlannerState state)
    {
        var best = BestLegalGcdPotency(in state);
        return best > 0f ? best : BuffCarryFillerFallbackPotency;
    }

    // 一个**合法** GCD 的最高威力；一个都打不出时返回 0（不是 220）。
    //
    // 与 `FillPotency` 分开是必须的：携带价值那边遇到 0 要退回 220 才能给出下界，
    // 而残差的分母遇到 0 必须**判成读不到**——把 220 当分母会造出一个量纲正确、
    // 含义错误的标签（实测 1 280 条里有 71 条落进这个坑：战斗实际上已经打不动了，
    // 分母却还是"15 格 × 220"）。
    private static float BestLegalGcdPotency(in PlannerState state)
    {
        var best = 0f;
        foreach (var spec in BardActionTable.Actions)
        {
            if (!spec.IsGcd)
                continue;
            if (BardActionTable.IsSuperseded(spec.ActionId))
                continue;

            var legal = true;
            foreach (var condition in spec.Preconditions)
            {
                if (BardMechanics.Satisfies(in state, in condition))
                    continue;
                legal = false;
                break;
            }

            if (!legal)
                continue;

            var potency = BardPotencyScalings.PotencyOf(in state, spec.ActionId, spec.Potency);
            if (potency > best)
                best = potency;
        }

        return best > 0f ? best : 0f;
    }

    // 一个 GCD 都不可用时的退路：直线射击的 220。这个数只在"什么都打不出"时出现，
    // 而那正是窗内本来也没有东西可乘的情形，取值高低不影响排序。
    private const float BuffCarryFillerFallbackPotency = 220f;

    /// <summary>
    /// **开环填充尺度**：从 <paramref name="state"/> 到视界还剩几个 GCD 槽 × 当前填充威力。
    ///
    /// <para>
    /// 它是残差标签的**分母**（<see cref="PlanResidualLabel.Ratio"/>）。理由见那个类的 doc：
    /// 闭式只算已挂效果、不算还没做的决策，于是 <c>实测 − 闭式</c> 几乎就是"未来那十几发 GCD 的伤害"
    /// （实测中位数 3 179，而闭式本身 95 分位只有 1 546）。直接回归这个差额等于从零学 V；
    /// 除上这个尺度之后，标签变成"这段实际产出是开环填充的几倍"，量级 0–2，才是可学的量。
    /// </para>
    /// <para>
    /// 不乘当前增伤：乘上去会让标签随爆发窗变化（同一局面在窗内窗外的分母差 15 %），
    /// 而"开环能打出多少"是这局面的稳定标尺。乘增伤的那部分差额本身就该由模型去学。
    /// </para>
    /// <para>
    /// 战斗已结束、槽位为零、视界已知在终点之外时返回 <c>0</c>——调用方据此判 <c>NaN</c> 并丢弃，
    /// 而不是拿一个零分母去算出一个无穷大的标签。
    /// </para>
    /// </summary>
    public float OpenLoopScaleOf(in PlannerState state, long horizonMs)
    {
        var until = horizonMs;
        if (PlannerClock.IsKnown(state.CombatEndMs) && state.CombatEndMs < until)
            until = state.CombatEndMs;

        var remaining = until - state.NowMs;
        if (remaining <= 0)
            return 0f;

        var gcdSlots = remaining / BardJobFacts.GcdSlotMs;
        if (gcdSlots <= 0)
            return 0f;

        // 一个合法 GCD 都打不出时**没有可比尺度**：返回 0，让调用方把这条样本丢掉，
        // 而不是拿兜底常数 220 造一个看起来正常的分母。
        var filler = BestLegalGcdPotency(in state);
        return filler > 0f ? gcdSlots * filler : 0f;
    }

    /// <summary>
    /// **同一个估值函数对外的只读入口**：给回归用，让它能问"搜索眼里的这个状态值多少"。
    ///
    /// <para>
    /// 之所以要暴露：这个函数曾经恒返回 `NaN`（理由与读数见上面
    /// <see cref="EstimateReturnToGo"/> 的整段注释），而那时**没有任何一条测试看得见它**——
    /// 方案照样被产出、被采用、被交出，只是全部来自贪婪播种那一条轨迹。
    /// 读数上唯一的痕迹是"方案里一条 DoT 都没有"，而那件事此前被解释成"预算不够"。
    /// 把入口开在这里，回归才能直接钉住"读得出有限值"。
    /// </para>
    /// <para>
    /// 视界取生产用的 <c>HorizonMs</c>（从这里往前推一整条 DoT），与搜索内部一致。
    /// </para>
    /// </summary>
    public float EstimateValueOf(in PlannerState state) =>
        EstimateReturnToGo(state, state.NowMs + _horizonMs);
}



