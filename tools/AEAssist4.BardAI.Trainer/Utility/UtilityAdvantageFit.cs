using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一档拟合质量的读数（训练 / 留出各一份；伤害单位）。</summary>
internal readonly record struct UtilityAdvantageScore(
    int Rows,
    int States,
    double R2,
    double Rmse,
    double ContrastR2,
    double ContrastRmse,
    double TargetMean,
    double AbsTargetMean);

/// <summary>
/// D4 第二轮的**动作条件 Q 拟合**（`brd-utility-v1`，`model = "advantage"`）。
///
/// 目标：`Q(s, a)` 的 Monte-Carlo 续跑值——采样器在决策状态上对**每个候选 GCD** 各跑一场
/// ceiling 式续跑（`UtilityMonteCarloRow`，`Q = 收场 ExpectedDamage + PartyBuffDamage`）。
/// 第一轮把这些行折成 `max_a Q` 当 `V_0`，只学 44 个状态特征；这一轮**逐动作**当回归目标，
/// 特征 = 44 个状态特征 + 21 个动作特征（<see cref="BardUtilityActionFeatures"/>）。
///
/// 为什么这就是 `A = Q − V` 而不是重学 V 的水平：设计矩阵里有状态主项，动作特征只在**同一状态内部**
/// 有变异，所以动作系数由"同一时刻不同动作的对照"识别，不吃时间趋势。同一帧上
/// `argmax_a Q(s, a) = argmax_a (Q(s, a) − V(s))`，策略比较的是动作。
///
/// 拟合仍是**分区岭回归**（与第一轮同一条：先投影掉 `bias` / `elapsedOf600s` /
/// `fightRemainingOf600s` / `fightEndKnown` 四个纯时间列，再对剩余列做岭回归、最后还原），
/// 无外部求解器、无随机数。留出按**状态**等距取（同一个状态的全部动作行进同一侧），
/// 否则同一状态的动作对照会跨训练/留出泄漏。
/// </summary>
internal static class UtilityAdvantageFit
{
    internal const int Columns = BardUtility.AdvantageFeatureCount;

    /// <summary>跑一次岭回归。样本不足时抛（不写 0 冒充"没有价值"）。</summary>
    internal static UtilityAdvantageFitResult Run(
        IReadOnlyList<UtilityStateSample> states,
        IReadOnlyList<UtilityMonteCarloRow> monteCarlo,
        double lambda,
        int holdoutEvery = 5)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(monteCarlo);
        if (!(lambda >= 0d) || !double.IsFinite(lambda))
            throw new ArgumentOutOfRangeException(nameof(lambda), lambda, "lambda must be finite and >= 0.");
        if (states.Count == 0)
            throw new ArgumentException("Action-conditioned ridge needs at least one sampled state.", nameof(states));
        if (monteCarlo.Count == 0)
        {
            throw new ArgumentException(
                "Action-conditioned ridge needs Monte-Carlo Q rows; "
                + "run with --utility-mc-states > 0 (the sampler produces the per-action targets).",
                nameof(monteCarlo));
        }

        UtilityFit.MarkHoldout(states, holdoutEvery);
        var byState = new Dictionary<(string Scenario, long AtMs), UtilityStateSample>(states.Count);
        foreach (var state in states)
            byState.TryAdd((state.Scenario, state.AtMs), state);

        var rows = new List<UtilityAdvantageRow>(monteCarlo.Count);
        var unknownActions = 0;
        Span<float> stateFeatures = stackalloc float[BardUtility.FeatureCount];
        Span<float> actionFeatures = stackalloc float[BardUtility.ActionFeatureCount];
        foreach (var row in monteCarlo)
        {
            if (!byState.TryGetValue((row.Scenario, row.AtMs), out var state))
                continue;
            if (!BardActions.TryParseKey(row.Action, out var action))
            {
                unknownActions++;
                continue;
            }

            var design = new double[Columns];
            for (var index = 0; index < BardUtility.FeatureCount; index++)
            {
                design[index] = state.Features[index];
                stateFeatures[index] = (float)state.Features[index];
            }

            BardUtilityActionFeatures.Fill(action, stateFeatures, actionFeatures);
            for (var index = 0; index < BardUtility.ActionFeatureCount; index++)
                design[BardUtility.FeatureCount + index] = actionFeatures[index];
            rows.Add(new UtilityAdvantageRow(state, action, row.Q, design));
        }

        if (rows.Count == 0)
            throw new ArgumentException("No Monte-Carlo Q row matched a sampled state/action.", nameof(monteCarlo));

        var train = rows.Where(static row => !row.State.Holdout).ToArray();
        var holdout = rows.Where(static row => row.State.Holdout).ToArray();
        if (train.Length == 0)
            throw new ArgumentException("All action-conditioned rows landed in the holdout set.", nameof(monteCarlo));

        var coefficients = UtilityFit.PartitionedRidge(
            train.Select(static row => row.Design).ToArray(),
            train.Select(static row => row.Target).ToArray(),
            Columns,
            lambda);
        var trainScore = Score(train, coefficients);
        var holdoutScore = holdout.Length == 0 ? trainScore : Score(holdout, coefficients);
        return new UtilityAdvantageFitResult(
            coefficients,
            trainScore,
            holdoutScore,
            rows.Count,
            rows.Select(static row => row.State).Distinct().Count(),
            holdout.Length,
            holdout.Select(static row => row.State).Distinct().Count(),
            unknownActions);
    }

    /// <summary>
    /// 报告用的动作系数行（名字 + 值 + 单位）。顺序 = `BardUtilityActionFeatures.Names`。
    /// </summary>
    internal static IReadOnlyList<(string Name, double Value)> ActionCoefficients(double[] coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        if (coefficients.Length != Columns)
            throw new ArgumentException($"Expected {Columns} coefficients, got {coefficients.Length}.", nameof(coefficients));
        var names = BardUtilityActionFeatures.Names;
        var result = new (string Name, double Value)[names.Length];
        for (var index = 0; index < names.Length; index++)
            result[index] = (names[index], coefficients[BardUtility.FeatureCount + index]);
        return result;
    }

    /// <summary>
    /// 两个质量读数：整体（状态水平 + 动作对照一起）与 **contrast**（先减掉每个状态自己的均值，
    /// 只剩动作之间的差）。后者才是"动作条件学没学到"的读数——整体 r² 会被状态水平撑高。
    /// </summary>
    private static UtilityAdvantageScore Score(UtilityAdvantageRow[] rows, double[] coefficients)
    {
        var predictions = new double[rows.Length];
        var targetMean = 0d;
        var absTarget = 0d;
        var groups = new Dictionary<UtilityStateSample, (double Pred, double Target, int Count)>();
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            var prediction = UtilityFit.Dot(row.Design, coefficients);
            predictions[index] = prediction;
            targetMean += row.Target;
            absTarget += Math.Abs(row.Target);
            groups.TryGetValue(row.State, out var group);
            groups[row.State] = (group.Pred + prediction, group.Target + row.Target, group.Count + 1);
        }

        targetMean /= rows.Length;
        var total = 0d;
        var residual = 0d;
        for (var index = 0; index < rows.Length; index++)
        {
            var error = predictions[index] - rows[index].Target;
            residual += error * error;
            var deviation = rows[index].Target - targetMean;
            total += deviation * deviation;
        }

        // 动作对照：每个状态的预测/目标各自减掉本状态的均值，剩下的方差只有动作差异解释。
        var contrastResidual = 0d;
        var contrastTotal = 0d;
        for (var index = 0; index < rows.Length; index++)
        {
            var group = groups[rows[index].State];
            var predContrast = predictions[index] - (group.Pred / group.Count);
            var targetContrast = rows[index].Target - (group.Target / group.Count);
            contrastResidual += (predContrast - targetContrast) * (predContrast - targetContrast);
            contrastTotal += targetContrast * targetContrast;
        }

        var stateCount = groups.Count;
        return new UtilityAdvantageScore(
            rows.Length,
            stateCount,
            total <= 0d ? 0d : 1d - (residual / total),
            Math.Sqrt(residual / rows.Length),
            contrastTotal <= 0d ? 0d : 1d - (contrastResidual / contrastTotal),
            Math.Sqrt(contrastResidual / rows.Length),
            targetMean,
            absTarget / rows.Length);
    }

    private sealed record UtilityAdvantageRow(
        UtilityStateSample State, BardAction Action, double Target, double[] Design);
}

/// <summary>一轮动作条件拟合的产物。</summary>
internal sealed record UtilityAdvantageFitResult(
    double[] Coefficients,
    UtilityAdvantageScore Train,
    UtilityAdvantageScore Holdout,
    int Rows,
    int States,
    int HoldoutRows,
    int HoldoutStates,
    int UnknownActions);
