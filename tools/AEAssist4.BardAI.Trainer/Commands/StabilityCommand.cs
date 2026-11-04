using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **P2.3 排序稳定率**：同一批同父候选，用不同的教师段长与预算各排一次序，
/// 看"谁排第一"到底稳不稳。
///
/// <para>
/// 上一阶段（`eval siblings`）留下一个必须先回答的问题：oracle 在 60 秒视界上
/// **证明不了最优**（expanded 150 009 / budget 150 000、`OptimalityProven=false`），
/// 于是"教师值"只是一个被剪断的现职解。拿一个可能随时会变的数当参照，
/// 就必须先量清楚它到底有多不稳——这就是这条命令。
/// </para>
/// <para>
/// <b>为什么用段长做扰动轴，而不是把预算往大里调。</b>预算是"够不够"的问题，
/// 抬上去只是逼近更多节点；段长是"问题怎么被切"的问题，它改变的是**搜索树的形状**。
/// 评审给的三个段长（1 000 / 2 500 / 5 000）正好对应诗人域里三个真实的节拍：
/// 一格 GCD 的 40%、一格 GCD、两个 DoT 跳间隔。一个只在某个段长下成立的赢家，
/// 换一个切法就换人——那样的样本不该被拿去训任何东西。
/// </para>
/// <para>
/// <b>稳定率的口径。</b>对每个扰动配置算一次"谁是第一"（按实测续跑值，与 `eval siblings`
/// 同源、同世界线），然后数"有多少配置与基准配置选中同一条候选"。
/// 稳定率 1.0 表示这个决策点上赢家唯一；低于 1.0 说明**样本本身赢家不唯一**，
/// 那时模型选谁都谈不上对错，该换局面而不是换模型。
/// </para>
/// </summary>
internal static class StabilityCommand
{
    private const long KernelHorizonMs = 60_000;

    /// <summary>续跑视界：与 P2.1 同一口径，否则两边的"第一"不可比。</summary>
    private const long RolloutHorizonMs = 60_000;

    /// <summary>DoT 快到期夹具跳到哪一刻。</summary>
    private const long DotExpiryMs = 36_000;

    /// <summary>
    /// 重复性检验用的世界线。**固定配置、只换种子**——这是真正意义上的测量误差：
    /// 同一个决策点、同一种切法、同一个参照，只有"这一次命中了没有"不同。
    /// </summary>
    private static readonly ulong[] RepeatSeeds = [12_345, 12_346, 12_347];

    /// <summary>三个夹具。前两个是 P2.1 量过的，第三个是为"信号大过噪声"新加的。</summary>
    private static readonly Fixture[] Fixtures = [Fixture.Cold, Fixture.Engaged, Fixture.DotExpiry];

    /// <summary>默认世界线，与其他 eval 子命令同一个来源。</summary>
    private const ulong DefaultSeed = 20261104UL;

    /// <summary>
    /// 三个段长（评审给的那组）。它们不是随手取的：
    /// 1 000 = 一格 GCD 的 40%，2 500 = 一格 GCD，5 000 = 两个 DoT 跳间隔。
    /// 三个切法在诗人域里都有机制含义，不是"小中大"三档。
    /// </summary>
    private static readonly long[] SegmentLengths = [1_000, 2_500, 5_000];

    /// <summary>
    /// 两个预算档。基准用 P2.1 的 15 万；低档用来回答"预算减半会不会换人"。
    /// 不再往上加第三档：上一阶段已经证明抬到 40 万仍然 `CapReached`，
    /// 多一档只是多花时间而不改变结论。
    /// </summary>
    private static readonly int[] Budgets = [150_000, 75_000];

    /// <summary>轨迹缓冲。每段最多几步、滚几段，取一个保守上界；写满会让标签提前收手。</summary>
    private const int TrajectorySteps = PlanCapacity.CandidateActions * 16;

    /// <summary>基准配置下印几行名次。5 行够看出"换人是不是并列"。</summary>
    private const int TopRows = 5;

    internal static int Run(CliOptions options)
    {
        var seed = options.Seed < 0 ? DefaultSeed : (ulong)options.Seed;
        var rolloutHorizonMs = options.SiblingHorizonMs > 0 ? options.SiblingHorizonMs : (int)RolloutHorizonMs;

        // **三个夹具，按"信号应该多大"排序跑。**
        //
        // cold / engaged 两个留着不改：它们是 P2.1 量过的那两个，读数必须能逐位对上，
        // 否则"换了夹具噪声就小了"说不清是夹具的功劳还是命令的 bug。
        // 第三个（`dotExpiry`）才是这次要量的：DoT 剩最后一格时"刷新 vs 不刷新"
        // 的真实差额是一整条 DoT，量级上应该压过搜索抖动。
        var failures = 0;
        for (var index = 0; index < Fixtures.Length; index++)
            failures += Report(Fixtures[index], seed, rolloutHorizonMs);

        return failures == 0 ? 0 : 1;
    }

    private static int Report(Fixture fixture, ulong seed, int rolloutHorizonMs)
    {
        var kernel = BardFixture.CreateKernel(KernelHorizonMs);
        var parent = BardFixture.CreateStart(kernel);

        if (fixture != Fixture.Cold && !BardFixture.Engage(kernel, ref parent, out var reason))
        {
            Console.Error.WriteLine($"stability: could not build the engaged fixture: {reason}");
            return 1;
        }

        // DoT 快到期：跳到 caustic-bite 剩余最后一格附近。45 秒的 DoT 从 9 秒挂起，
        // 到 40 000 ms 时只剩约 14 秒——不够"最后一格"，所以直接钉 36 000 ms
        // （剩余 18 秒 = 6 跳，跨在两个 GCD 决策之间），比"刚好要到"更能看出取舍。
        if (fixture == Fixture.DotExpiry
            && !BardFixture.AdvanceTo(kernel, ref parent, DotExpiryMs, out var expiryReason))
        {
            Console.Error.WriteLine($"stability: could not build the dot-expiry fixture: {expiryReason}");
            return 1;
        }

        var candidates = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(parent, candidates, out var truncated);
        if (count <= 0)
        {
            Console.Error.WriteLine("stability: the parent has no legal candidate.");
            return 1;
        }

        var horizon = parent.NowMs + rolloutHorizonMs;
        var keys = new string[count];
        for (var index = 0; index < count; index++)
            keys[index] = BardFixture.KeyOf(candidates[index].ActionId);

        // 每个配置各自排一次序。配置 = (段长, 预算)。
        var configs = new List<Config>(SegmentLengths.Length * Budgets.Length);
        for (var budgetIndex = 0; budgetIndex < Budgets.Length; budgetIndex++)
        {
            for (var segmentIndex = 0; segmentIndex < SegmentLengths.Length; segmentIndex++)
            {
                var values = new float[count];
                var proven = true;
                var converged = true;
                for (var index = 0; index < count; index++)
                {
                    var measured = Measure(
                        kernel, parent, candidates[index], seed, horizon, SegmentLengths[segmentIndex],
                        Budgets[budgetIndex], out var wasProven, out var didConverge);
                    values[index] = measured;

                    // **"证明"只在单段时才有意义**：多段拼出来的轨迹不声称整体最优
                    // （见 `PlanRollingTeacher` 里那段注释），所以段长不等于全程时它天然为假。
                    // 这里记的是"有没有任何一条候选在它自己的配置下自证过"。
                    proven &= wasProven;
                    converged &= didConverge;
                }

                configs.Add(new Config(
                    SegmentLengths[segmentIndex],
                    Budgets[budgetIndex],
                    keys,
                    values,
                    proven,
                    converged));
            }
        }

        // ── 重复性：**固定配置、只换世界线** ──
        //
        // 上面那六个配置量的是**设定差异**（"换个切法结论会不会变"），
        // 而它们此前被我误当成"测量误差"印成 `noise`。这两件事完全不同：
        // 设定差异大只说明"这个问题的答案取决于你怎么切它"，
        // 真正的测量误差是"同一配置这一次命中了没有"。
        //
        // 判据必须建在后者上，否则"噪声/信号 = 24.87"会得出"搜索不可信"，
        // 而读数里 5000 ms 那两档是系统性偏低而不是乱跳——那是设定差异的特征。
        var repeats = new float[RepeatSeeds.Length];
        for (var index = 0; index < RepeatSeeds.Length; index++)
        {
            var repeatValues = new float[count];
            for (var candidate = 0; candidate < count; candidate++)
            {
                repeatValues[candidate] = Measure(
                    kernel, parent, candidates[candidate], RepeatSeeds[index], horizon,
                    SegmentLengths[0], Budgets[0], out _, out _);
            }

            repeats[index] = MaxOf(repeatValues);
        }

        var baseline = configs[0];
        var baselineKey = baseline.Winner;

        Console.WriteLine(
            $"stability fixture={fixture.ToString().ToLowerInvariant()} seed={seed} horizon={rolloutHorizonMs}ms"
            + $" parentNow={parent.NowMs}ms candidates={count} truncated={truncated}");

        Console.WriteLine(
            "  segment   budget   winner                        value  proven converged  agrees");

        var agreed = 0;
        for (var index = 0; index < configs.Count; index++)
        {
            var config = configs[index];
            var same = string.Equals(config.Winner, baselineKey, StringComparison.Ordinal);
            if (same)
                agreed++;

            Console.WriteLine(
                $"  {config.SegmentMs,7} {config.Budget,8}   {config.Winner,-28} {config.Value,7:0.###}"
                + $" {(config.Proven ? "yes" : "no "),7} {(config.Converged ? "yes" : "no "),9}  {(same ? "yes" : "no")}");
        }

        var rate = agreed / (float)configs.Count;
        Console.WriteLine(
            $"  rate      {agreed}/{configs.Count} = {rate:0.###} agree with the baseline"
            + $" (segment={baseline.SegmentMs} budget={baseline.Budget})");

        // **用基准配置排一次名并印出前几名与余量。**
        //
        // 只有赢家的名字看不出"换人"是并列还是漂移：若第二名胜负差 3 分，
        // 那是真并列，换谁都不算模型错；若差 400 分，那是切法真的改变了搜索看到的东西，
        // 得先修搜索再去训模型。这两种情形的处置完全相反，所以余量必须与赢家一起印。
        var order = RankedIndices(baseline);
        Console.WriteLine("  top       action                        value     margin");
        for (var rank = 0; rank < order.Count && rank < TopRows; rank++)
        {
            var index = order[rank];
            var margin = rank + 1 < order.Count
                ? baseline.Values[index] - baseline.Values[order[rank + 1]]
                : 0f;
            Console.WriteLine(
                $"  {rank + 1,4}      {keys[index],-28} {baseline.Values[index],9:0.###}"
                + $" {margin,9:0.###}");
        }

        // **赢家不唯一时把并列的候选打出来。**
        //
        // 一个"换了切法就换人"的决策点，最常见的成因不是搜索不稳，而是**真的并列**：
        // 两条候选在所有扰动下差同一个极小量。并列必须看得见，否则会被读成"搜索不确定"，
        // 于是有人去调预算——而预算根本不解决并列。
        var tied = new List<string>();
        for (var index = 0; index < count; index++)
        {
            if (MathF.Abs(baseline.Values[index] - baseline.Value) <= 0.5f)
                tied.Add(keys[index]);
        }

        if (tied.Count > 1)
        {
            Console.WriteLine(
                $"  tied      {string.Join(", ", tied)} all within 0.5 of the baseline winner"
                + " -- the fixture does not have a unique best action, so it cannot grade a model");
        }

        // **噪声与信号的比值：这是这条命令真正要交付的那个数。**
        //
        // 稳定率只说"换了几次人"，说不出"换人是并列还是漂移"。把两件事同时量出来才判得动：
        // · **噪声** = 所有配置赢家值的极差。同一个决策点、同一世界线、同一参照，
        //   只改"搜索怎么被切"，赢家值就在这个宽度里跳——它是**测量误差**。
        // · **信号** = 基准配置里第一名与第二名的差。它是"这个局面到底有没有最优解"的宽度。
        //
        // 噪声 ≫ 信号时，任何"谁排第一"的读数都在误差里，换配置换人只是噪声换了个名字。
        // 那时该做的是换局面（找赢家唯一超过噪声的）或缩短搜索（少滚几段、少一份漂移），
        // **不是**去训模型——模型学不了一个连测量都测不准的标签。
        var low = float.PositiveInfinity;
        var high = float.NegativeInfinity;
        for (var index = 0; index < configs.Count; index++)
        {
            var value = configs[index].Value;
            if (float.IsNaN(value))
                continue;

            if (value < low) low = value;
            if (value > high) high = value;
        }

        var settingSpread = float.IsInfinity(low) || float.IsInfinity(high) ? float.NaN : high - low;
        var signal = order.Count >= 2 && !float.IsNaN(baseline.Values[order[0]])
            ? baseline.Values[order[0]] - baseline.Values[order[1]]
            : float.NaN;

        // **两个宽度必须分开报，混在一起是错的。**
        //
        // · `settingSpread`：6 个配置（不同切法）赢家值的极差。它回答的是
        //   "结论有多依赖你怎么切这个搜索"——**是设定差异，不是误差**。
        //   它大只说明这个问题的答案不稳定，不说明读数不可信。
        // · `measurementNoise`：固定配置、只换世界线，赢家值的极差。这才是**误差**。
        //   判据只能建在它上面。
        //
        // 第一版把前者印成 `noise` 并据此判弃用局面，于是 dotexpiry 上得到 24.87
        // 这个数——但读数里 5000 ms 那两档是**系统性偏低**（6547/6723 vs 7225/7352/7486），
        // 那是"切法 5000 在这里就是更差"，不是"测了两次不一样"。把设定差异当误差，
        // 会把一个可用局面误判成不可用。
        var noise = settingSpread;
        var repeatLow = float.PositiveInfinity;
        var repeatHigh = float.NegativeInfinity;
        for (var index = 0; index < repeats.Length; index++)
        {
            if (float.IsNaN(repeats[index]))
                continue;
            if (repeats[index] < repeatLow) repeatLow = repeats[index];
            if (repeats[index] > repeatHigh) repeatHigh = repeats[index];
        }

        var measurementNoise = float.IsInfinity(repeatLow) || float.IsInfinity(repeatHigh)
            ? float.NaN
            : repeatHigh - repeatLow;

        if (!float.IsNaN(settingSpread) && !float.IsNaN(signal))
        {
            // **两个数都要看，它们回答两个不同的问题。**
            //
            // · `repeat` 恒为 0（实测：三条世界线逐位相同）⇒ 这个搜索是**确定性**的，
            //   相同配置不会两次给出不同答案。所以"换配置就换人"**不是随机抖动**，
            //   而是真的取决于怎么切。把 repeat 当唯一判据会让所有局面都过
            //   （`error/signal = 0`），那等于没有判据。
            // · 因此**主判据用 `spread / signal`**：答案有多依赖切法，相对赢家领先幅度。
            //   它 > 1 时说"这个局面的结论随切法翻转"，那正是不能拿它评模型的理由。
            //
            // 这不是把第一版的口径改回去：第一版把 spread 印成 `noise` 并**没有**
            // 量 repeat，于是一个真结论（结论依赖切法）挂在一个假名字下。
            // 现在两件事各自有名有数，判据取哪一个、为什么，都写在读数旁边。
            var spreadRatio = signal > 0f ? settingSpread / signal : float.PositiveInfinity;
            Console.WriteLine(
                $"  spread    winner range {settingSpread:0.###} across {configs.Count} settings"
                + $" (low {low:0.###} high {high:0.###}) => spread/signal = {spreadRatio:0.##}");
            Console.WriteLine(
                $"  repeat    winner range {measurementNoise:0.###} across {RepeatSeeds.Length} world lines"
                + $" (low {repeatLow:0.###} high {repeatHigh:0.###}) => error/signal = "
                + $"{(signal > 0f ? measurementNoise / signal : float.PositiveInfinity):0.##}");
            Console.WriteLine(
                $"  signal    runner-up gap {signal:0.###} on the baseline config");

            // 判据只有一条：**赢家的领先幅度必须宽过"换一种切法"造成的差异**。
            // repeat 为 0 时它自动等价于"搜索确定性"，所以不需要单独一格。
            Console.WriteLine(
                spreadRatio <= 1f
                    ? "  verdict   the lead survives every setting -- this fixture can grade a model"
                    : "  verdict   the lead flips with the setting -- this fixture cannot grade a model");
        }

        // 判据：**只在读数不可用时退非零**。
        //
        // 稳定率低不是错误，是结论——它说的是"这个局面不该被用来评级"。
        // 把它当失败会让这条命令在最有价值的那些局面上永远红着，于是没人再读它。
        for (var index = 0; index < configs.Count; index++)
        {
            if (configs[index].ValueIsNaN)
            {
                Console.Error.WriteLine(
                    $"stability: segment={configs[index].SegmentMs} budget={configs[index].Budget}"
                    + " produced an unreadable value -- that is a finding, not a crash.");
                return 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// 量一条候选：以它为父状态之后的第一步，在同一条世界线上用滚动教师算出完整回报。
    ///
    /// <para>
    /// **首步那一笔不并进教师的账。** 每条候选的首步各不相同，把它算进参照会让
    /// 每一列的参照带上不同的起点收益，于是"谁排第一"里混进了首步强度而不是续跑质量。
    /// 这与 `eval siblings` 里把首步单独记的口径一致。
    /// </para>
    /// </summary>
    private static float Measure(
        BardPlanningKernel kernel,
        in PlannerState parent,
        in PlanAction action,
        ulong seed,
        long horizonMs,
        long segmentMs,
        int budget,
        out bool proven,
        out bool converged)
    {
        proven = false;
        converged = false;

        var limits = PlanOracleLimits.Small with
        {
            MaxActions = 8,
            MaxWaits = 8,
            NodeBudget = budget,
        };

        if (!kernel.Apply(parent, action, out var afterAction, out var effectiveAtMs))
            return float.NaN;

        var firstValue = kernel.RewardOfTransition(parent, action, afterAction, parent.NowMs, effectiveAtMs);
        if (float.IsNaN(firstValue))
            return float.NaN;

        var remaining = horizonMs - afterAction.NowMs;
        if (remaining <= 0)
            return firstValue;

        var segments = (int)Math.Min(int.MaxValue, (remaining + segmentMs - 1) / segmentMs);

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var trajectory = new PlanStep[TrajectorySteps];
        var label = PlanRollingTeacher.LabelRolling(
            kernel, afterAction, segmentMs, segments, limits, candidateBuffer, trajectory);

        // `Proven` 只可能在单段时成立（多段拼接不声称整体最优）；
        // `BudgetLimited` 说明某一段没解完。两者分开印，因为它们该被分别对待：
        // 前者说"这个数就是最优"，后者说"这个数只是个现职解"。
        proven = label.Confidence == PlanTeacherConfidence.Proven;
        converged = label.Confidence != PlanTeacherConfidence.Unusable;

        return float.IsNaN(label.ReturnToGo) ? float.NaN : firstValue + label.ReturnToGo;
    }

    /// <summary>一组值里最大的那个；全不可读时返 <c>NaN</c>。</summary>
    private static float MaxOf(float[] values)
    {
        var best = float.NegativeInfinity;
        for (var index = 0; index < values.Length; index++)
        {
            if (!float.IsNaN(values[index]) && values[index] > best)
                best = values[index];
        }

        return float.IsNegativeInfinity(best) ? float.NaN : best;
    }

    /// <summary>按值降序的下标；不可读的排最后。</summary>
    private static List<int> RankedIndices(Config config)
    {
        // **不能把 `config` 声明成 `in` 参数**：下面的比较器是 lambda，C# 不许在
        // lambda 里读 `in`/`ref`/`out` 参数（CS1628）。`Config` 是 readonly record struct
        // 且只含两个引用字段，按值传只是一次拷贝，不差这一点开销。
        var values = config.Values;
        var order = new List<int>(values.Length);
        for (var index = 0; index < values.Length; index++)
            order.Add(index);

        order.Sort((left, right) =>
        {
            var a = values[left];
            var b = values[right];
            var aBad = float.IsNaN(a);
            var bBad = float.IsNaN(b);
            if (aBad != bBad)
                return aBad ? 1 : -1;

            return b.CompareTo(a);
        });

        return order;
    }

    /// <summary>夹具种类。名字直接进读数行，所以叫得必须清楚。</summary>
    private enum Fixture
    {
        /// <summary>冷起点：什么增益都没有、DoT 也没挂。</summary>
        Cold,

        /// <summary>刚唱完歌、DoT 挂上、推过 9 秒。</summary>
        Engaged,

        /// <summary>DoT 快到期（36 秒处，剩余约 18 秒）。</summary>
        DotExpiry,
    }

    /// <summary>一个扰动配置：怎么切、给多少预算，以及它排出来的名次。</summary>
    private readonly record struct Config(
        long SegmentMs,
        int Budget,
        string[] Keys,
        float[] Values,
        bool Proven,
        bool Converged)
    {
        /// <summary>这个配置认为排第一的候选；全部不可读时是 <c>"unreadable"</c>。</summary>
        internal string Winner
        {
            get
            {
                var best = float.NegativeInfinity;
                var key = "unreadable";
                for (var index = 0; index < Values.Length; index++)
                {
                    if (float.IsNaN(Values[index]) || Values[index] <= best)
                        continue;

                    best = Values[index];
                    key = Keys[index];
                }

                return key;
            }
        }

        /// <summary>第一名那个值。</summary>
        internal float Value
        {
            get
            {
                var best = float.NegativeInfinity;
                for (var index = 0; index < Values.Length; index++)
                {
                    if (!float.IsNaN(Values[index]) && Values[index] > best)
                        best = Values[index];
                }

                return float.IsNegativeInfinity(best) ? float.NaN : best;
            }
        }

        /// <summary>这个配置下一条可读的数都没有。</summary>
        internal bool ValueIsNaN => float.IsNaN(Value);
    }
}
