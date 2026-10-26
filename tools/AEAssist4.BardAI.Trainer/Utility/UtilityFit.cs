using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个采样状态上的一条转移：`(features(s), a, r, features(s'), done)`（`brd-utility-v1`）。
/// `NextFeatures` 是**下一格**（一个 GCD 槽）的特征；`Done` = 这个动作已经把战斗推到终点。
/// </summary>
internal sealed record UtilityTransitionSample(
    double[] NextFeatures,
    double Reward,
    bool Done,
    string Action);

/// <summary>
/// 一个采样状态：特征 + 它这一格**枚举到的全部动作**（探索臂 = 关掉三道候选资格门后仍然合法的
/// GCD 动作；oGCD 仍归生产策略，不进动作集）。`V0Target` 是现行搜索的价值（8 槽最优序列分）。
/// </summary>
internal sealed class UtilityStateSample
{
    internal required double[] Features { get; init; }

    internal required IReadOnlyList<UtilityTransitionSample> Actions { get; init; }

    /// <summary>D4 的 V_0 目标（现行搜索的价值，或价格化的 Monte-Carlo 一步改进值）。</summary>
    internal required double V0Target { get; init; }

    /// <summary>`V0Target` 的来源：`mc` = 采样状态上的 `max_a Q^π(s,a)` 续跑；`search` = 现行搜索的 8 槽分。</summary>
    internal required string V0Source { get; init; }

    /// <summary>留出状态：不参与拟合，只算备份残差。</summary>
    internal bool Holdout { get; set; }

    /// <summary>这个状态属于哪一场（报告用）。</summary>
    internal required string Scenario { get; init; }

    /// <summary>状态时刻（毫秒，报告用）。</summary>
    internal required long AtMs { get; init; }
}

/// <summary>
/// 一轮拟合的读数。**收敛判据是 Bellman 残差**（`V_k(s)` 对 `max_a [r + V_k(s')]` 的 MSE，伤害单位的
/// 平方），不是回归拟合残差：函数类能在有限样本上拟合到 0，而 V 仍可能离不动点很远——用拟合残差
/// 会「一拟合准就停」，把没收敛的 V 当收敛。`FitResidual` 只作诊断（这一轮岭回归拟合得好不好）。
/// </summary>
internal readonly record struct UtilityIterationRow(
    int Iteration,
    double TrainBellmanResidual,
    double HoldoutBellmanResidual,
    double FitResidual,
    int TrainStates,
    int HoldoutStates,
    double MaxAbsCoefficient);

/// <summary>拟合值迭代的产物。</summary>
internal sealed record UtilityFitResult(
    double[] V0Coefficients,
    double[] Coefficients,
    IReadOnlyList<UtilityIterationRow> Rows,
    int StoppedAtIteration,
    bool Improved);

/// <summary>
/// D4 的**拟合值迭代**（`V_{k+1}(s) = max_a [r + V_k(s')]`，γ = 1、episodic）。纯算术、无随机数：
/// 岭回归用正规方程 + 全主元消去，特征顺序固定，平手规则固定，所以同一批样本两跑逐位相同。
///
/// 三个口径写死在这里：
/// <list type="number">
/// <item>**拟合的是 V 的备份目标，不是策略轨迹上的回报**：每个状态的目标是它这一格**最优动作**的
///       `r + V_k(s')`。学 `A(s,a) = Q(s,a) − V(s)` 时，`V` 就是这里拟合出来的那一份。</item>
/// <item>**V_0 = 现行价值估计**：采样状态上有 D0 式续跑（`max_a Q^π(s,a)`，由采样器填进
///       `V0Target`）就用它；没有就退回现行搜索的 8 槽最优序列分（"一步替代"）。V_0 只决定起点；
///       收敛判据是留出状态上的备份残差不再下降。</item>
/// <item>**留出按状态下标等距取**（每 `holdoutEvery` 个取 1 个），不随机：同一个状态集在任何机器上
///       留出同一批状态。留出只算残差，不参与拟合。</item>
/// </list>
/// 岭惩罚按 `lambda × mean(diag(XᵀX))` 缩放，**bias 列不罚**；`lambda = 0` 时退化成普通最小二乘
/// （合成测试用这一档）。
/// </summary>
internal static class UtilityFit
{
    /// <summary>
    /// 跑 V_0 拟合 + 最多 <paramref name="maxIterations"/> 轮备份迭代。留出残差第一次不再下降就停，
    /// 返回残差最低的那一版权重（不是最后一版）。
    /// </summary>
    internal static UtilityFitResult Run(
        IReadOnlyList<UtilityStateSample> states,
        int maxIterations,
        double lambda,
        int holdoutEvery = 5)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (states.Count == 0)
            throw new ArgumentException("Fitted value iteration needs at least one state.", nameof(states));
        if (maxIterations < 1)
            throw new ArgumentOutOfRangeException(nameof(maxIterations), maxIterations, "Need at least one iteration.");
        if (!(lambda >= 0d) || !double.IsFinite(lambda))
            throw new ArgumentOutOfRangeException(nameof(lambda), lambda, "lambda must be finite and >= 0.");
        if (holdoutEvery < 0)
            throw new ArgumentOutOfRangeException(nameof(holdoutEvery), holdoutEvery, "holdoutEvery must be >= 0.");

        MarkHoldout(states, holdoutEvery);
        var columns = BardUtilityFeatures.Count;
        var train = states.Where(static state => !state.Holdout).ToArray();
        var holdout = states.Where(static state => state.Holdout).ToArray();

        // V_0：现行价值估计（MC 续跑优先，其次 8 槽分）。只用训练状态拟合；留出状态不参与。
        var v0Targets = train.Select(static state => state.V0Target).ToArray();
        var v0 = PartitionedRidge(
            train.Select(static state => state.Features).ToArray(), v0Targets, columns, lambda);
        var coefficients = v0;
        var best = coefficients;

        var rows = new List<UtilityIterationRow>(maxIterations + 1);
        var stoppedAt = 0;
        var improved = false;
        var bestResidual = double.PositiveInfinity;
        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            // 本轮的目标 = 用**当前** V 做的备份。
            var targets = new double[train.Length];
            for (var index = 0; index < train.Length; index++)
                targets[index] = BackupTarget(train[index], coefficients);

            // 收敛读数：当前 V 的 Bellman 残差（训练 / 留出）。
            var trainBellman = BellmanResidual(coefficients, train, targets);
            var holdoutTargets = new double[holdout.Length];
            for (var index = 0; index < holdout.Length; index++)
                holdoutTargets[index] = BackupTarget(holdout[index], coefficients);
            var holdoutBellman = holdout.Length == 0
                ? trainBellman
                : BellmanResidual(coefficients, holdout, holdoutTargets);

            var next = PartitionedRidge(
                train.Select(static state => state.Features).ToArray(), targets, columns, lambda);
            var fitResidual = Residual(next, train, targets);
            var maxAbs = next.Max(static value => Math.Abs(value));
            rows.Add(new UtilityIterationRow(
                iteration, trainBellman, holdoutBellman, fitResidual,
                train.Length, holdout.Length, maxAbs));
            if (holdoutBellman < bestResidual)
            {
                bestResidual = holdoutBellman;
                best = next;
                improved = true;
                coefficients = next;
                continue;
            }

            // Bellman 残差不再下降：保留上一版（残差更低的那一版），不再往下迭代。
            stoppedAt = iteration;
            break;
        }

        return new UtilityFitResult(v0, best, rows, stoppedAt, improved);
    }

    /// <summary>
    /// 一个状态的备份目标：`max_a [r + (done ? 0 : V(s'))]`；没有动作（终点）时为 0。
    /// 公开给报告与单测（合成 MDP 直接核对这一条算术）。
    /// </summary>
    internal static double BackupTarget(UtilityStateSample state, ReadOnlySpan<double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(state);
        var best = double.NegativeInfinity;
        foreach (var action in state.Actions)
        {
            var value = action.Reward + (action.Done ? 0d : Dot(action.NextFeatures, coefficients));
            if (value > best)
                best = value;
        }

        return double.IsNegativeInfinity(best) ? 0d : best;
    }

    /// <summary>线性取值 `Σ β_i f_i`（特征与系数长度必须一致）。</summary>
    internal static double Dot(ReadOnlySpan<double> features, ReadOnlySpan<double> coefficients)
    {
        if (features.Length != coefficients.Length)
        {
            throw new ArgumentException(
                $"Feature/coefficient length mismatch ({features.Length} vs {coefficients.Length}).");
        }

        var value = 0d;
        for (var index = 0; index < features.Length; index++)
            value += features[index] * coefficients[index];
        return value;
    }

    /// <summary>
    /// **分区岭回归**（Frisch–Waugh–Lovell）：先把"纯时间趋势"列（bias / elapsed / fightRemaining /
    /// fightEndKnown）投影掉，再用岭回归拟合剩下的特征。为什么不是普通岭回归：
    /// V 的水平主要由"还剩多少战斗时间"解释，资源/DoT 特征与时间强相关；联合拟合会把 DoT 剩余
    /// 学成**负**系数（"DoT 在场时离结束更近，所以 V 更低"），接进叶子后策略不再补 DoT。
    /// 分区拟合让非时间系数只吃**同一时刻附近**的变异，符号与量级才可迁移。
    /// 这是"线性/岭回归"的一种参数化方式，不改函数类（仍然是 44 个特征的线性函数）。
    /// </summary>
    internal static double[] PartitionedRidge(
        IReadOnlyList<double[]> rows,
        IReadOnlyList<double> targets,
        int columns,
        double lambda)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(targets);
        if (columns < 1)
            throw new ArgumentOutOfRangeException(nameof(columns));
        if (rows.Count != targets.Count)
            throw new ArgumentException($"Design matrix has {rows.Count} rows but y has {targets.Count} values.");
        if (rows.Count == 0)
            throw new ArgumentException("Partitioned ridge needs at least one row.", nameof(rows));

        var trend = TrendColumns.Where(column => column < columns).ToArray();
        if (trend.Length == 0 || trend.Length >= columns)
            return Ridge(rows, targets, columns, lambda);

        var trendCount = trend.Length;
        var trendNormal = new double[trendCount, trendCount];
        var trendRhs = new double[trendCount];
        for (var row = 0; row < rows.Count; row++)
        {
            var design = rows[row];
            for (var left = 0; left < trendCount; left++)
            {
                var aLeft = design[trend[left]];
                if (aLeft == 0d)
                    continue;
                trendRhs[left] += aLeft * targets[row];
                for (var right = left; right < trendCount; right++)
                    trendNormal[left, right] += aLeft * design[trend[right]];
            }
        }

        for (var left = 0; left < trendCount; left++)
            for (var right = 0; right < left; right++)
                trendNormal[left, right] = trendNormal[right, left];

        var trendCoefficients = Solve((double[,])trendNormal.Clone(), (double[])trendRhs.Clone(), trendCount);

        // 非趋势列的投影系数 γ_j（用同一组趋势列），以及去掉趋势后的 y。
        var nonTrend = new int[columns - trendCount];
        var cursor = 0;
        for (var column = 0; column < columns; column++)
        {
            if (!trend.Contains(column))
                nonTrend[cursor++] = column;
        }

        var gammas = new double[nonTrend.Length][];
        for (var index = 0; index < nonTrend.Length; index++)
        {
            var column = nonTrend[index];
            var rhs = new double[trendCount];
            for (var row = 0; row < rows.Count; row++)
            {
                var design = rows[row];
                for (var left = 0; left < trendCount; left++)
                    rhs[left] += design[trend[left]] * design[column];
            }

            gammas[index] = Solve((double[,])trendNormal.Clone(), rhs, trendCount);
        }

        var residualRows = new double[rows.Count][];
        var residualTargets = new double[rows.Count];
        for (var row = 0; row < rows.Count; row++)
        {
            var design = rows[row];
            var residual = new double[columns];
            for (var index = 0; index < nonTrend.Length; index++)
            {
                var column = nonTrend[index];
                var projected = 0d;
                for (var left = 0; left < trendCount; left++)
                    projected += gammas[index][left] * design[trend[left]];
                residual[column] = design[column] - projected;
            }

            var trendValue = 0d;
            for (var left = 0; left < trendCount; left++)
                trendValue += trendCoefficients[left] * design[trend[left]];
            residualRows[row] = residual;
            residualTargets[row] = targets[row] - trendValue;
        }

        var residualCoefficients = Ridge(residualRows, residualTargets, columns, lambda);

        // 还原到原始特征：非趋势列取残差系数；趋势列减去"被投影掉的那一份"，再加回趋势拟合。
        var coefficients = new double[columns];
        for (var index = 0; index < nonTrend.Length; index++)
        {
            var column = nonTrend[index];
            var value = residualCoefficients[column];
            coefficients[column] += value;
            for (var left = 0; left < trendCount; left++)
                coefficients[trend[left]] -= gammas[index][left] * value;
        }

        for (var left = 0; left < trendCount; left++)
            coefficients[trend[left]] += trendCoefficients[left];
        return coefficients;
    }

    // 纯时间趋势列：bias / 战斗已过 / 距战斗结束 / 结束时刻是否已知。按名字解析，重排特征表时不会静默错位。
    private static readonly int[] TrendColumns = ResolveTrendColumns();

    private static int[] ResolveTrendColumns()
    {
        string[] names = ["bias", "elapsedOf600s", "fightRemainingOf600s", "fightEndKnown"];
        var indices = new int[names.Length];
        for (var index = 0; index < names.Length; index++)
        {
            var found = Array.IndexOf(BardUtilityFeatures.Names, names[index]);
            if (found < 0)
            {
                throw new InvalidOperationException(
                    $"Utility trend feature '{names[index]}' is missing from BardUtilityFeatures.Names.");
            }

            indices[index] = found;
        }

        return indices;
    }


    /// <summary>
    /// 岭回归：解 `(XᵀX + λ·s·I_offbias) β = Xᵀy`，`s = mean(diag(XᵀX))`。全主元消去保证同输入同输出。
    /// </summary>
    internal static double[] Ridge(
        IReadOnlyList<double[]> rows,
        IReadOnlyList<double> targets,
        int columns,
        double lambda)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(targets);
        if (columns < 1)
            throw new ArgumentOutOfRangeException(nameof(columns));
        if (rows.Count != targets.Count)
            throw new ArgumentException($"Design matrix has {rows.Count} rows but y has {targets.Count} values.");
        if (rows.Count == 0)
            throw new ArgumentException("Ridge regression needs at least one row.", nameof(rows));

        var normal = new double[columns, columns];
        var rhs = new double[columns];
        for (var row = 0; row < rows.Count; row++)
        {
            var design = rows[row];
            if (design.Length != columns)
                throw new ArgumentException($"Row {row} has {design.Length} values; expected {columns}.", nameof(rows));
            var target = targets[row];
            for (var left = 0; left < columns; left++)
            {
                var aLeft = design[left];
                if (aLeft == 0d)
                    continue;
                rhs[left] += aLeft * target;
                for (var right = left; right < columns; right++)
                    normal[left, right] += aLeft * design[right];
            }
        }

        for (var left = 0; left < columns; left++)
            for (var right = 0; right < left; right++)
                normal[left, right] = normal[right, left];

        if (lambda > 0d)
        {
            var trace = 0d;
            for (var index = 0; index < columns; index++)
                trace += normal[index, index];
            var scale = trace / columns;
            if (scale > 0d)
            {
                // bias 列（下标 0）不罚：罚它会系统性把 V 的水平拽向 0，而水平正是 V_0 要保留的东西。
                for (var index = 1; index < columns; index++)
                    normal[index, index] += lambda * scale;
            }
        }

        return Solve(normal, rhs, columns);
    }

    // 高斯消去 + 部分主元（平手取下标小的），解一个稠密对称正定系统。列数固定 44，直接做。
    private static double[] Solve(double[,] matrix, double[] rhs, int columns)
    {
        for (var pivot = 0; pivot < columns; pivot++)
        {
            var bestRow = pivot;
            var bestAbs = Math.Abs(matrix[pivot, pivot]);
            for (var row = pivot + 1; row < columns; row++)
            {
                var abs = Math.Abs(matrix[row, pivot]);
                if (abs > bestAbs)
                {
                    bestAbs = abs;
                    bestRow = row;
                }
            }

            if (bestAbs < 1e-12)
                continue;
            if (bestRow != pivot)
            {
                for (var column = pivot; column < columns; column++)
                    (matrix[pivot, column], matrix[bestRow, column]) = (matrix[bestRow, column], matrix[pivot, column]);
                (rhs[pivot], rhs[bestRow]) = (rhs[bestRow], rhs[pivot]);
            }

            var diagonal = matrix[pivot, pivot];
            for (var row = pivot + 1; row < columns; row++)
            {
                var factor = matrix[row, pivot] / diagonal;
                if (factor == 0d)
                    continue;
                for (var column = pivot; column < columns; column++)
                    matrix[row, column] -= factor * matrix[pivot, column];
                rhs[row] -= factor * rhs[pivot];
            }
        }

        var solution = new double[columns];
        for (var row = columns - 1; row >= 0; row--)
        {
            var sum = rhs[row];
            for (var column = row + 1; column < columns; column++)
                sum -= matrix[row, column] * solution[column];
            var diagonal = matrix[row, row];
            solution[row] = Math.Abs(diagonal) < 1e-12 ? 0d : sum / diagonal;
        }

        return solution;
    }

    private static double Residual(double[] coefficients, IReadOnlyList<UtilityStateSample> states, double[] targets)
    {
        if (states.Count == 0)
            return 0d;
        var sum = 0d;
        for (var index = 0; index < states.Count; index++)
        {
            var predicted = Dot(states[index].Features, coefficients);
            var error = predicted - targets[index];
            sum += error * error;
        }

        return sum / states.Count;
    }

    // Bellman 残差：`V(s)` 与它自己的备份目标 `max_a [r + V(s')]` 的 MSE。与 `Residual` 的区别是
    // 预测值取**当前** V，而不是拟合出来的下一版——收敛判据必须用它（见 `UtilityIterationRow`）。
    private static double BellmanResidual(
        double[] coefficients, IReadOnlyList<UtilityStateSample> states, double[] targets)
    {
        if (states.Count == 0)
            return 0d;
        var sum = 0d;
        for (var index = 0; index < states.Count; index++)
        {
            var error = Dot(states[index].Features, coefficients) - targets[index];
            sum += error * error;
        }

        return sum / states.Count;
    }

    // 留出：每 `holdoutEvery` 个状态取 1 个（下标 `holdoutEvery - 1`、`2 * holdoutEvery - 1`…）。
    // 状态数不足以同时留出与训练时（≤ 2 个）不留出，残差按训练集报（报告里写 n）。
    internal static void MarkHoldout(IReadOnlyList<UtilityStateSample> states, int holdoutEvery)
    {
        foreach (var state in states)
            state.Holdout = false;
        if (holdoutEvery < 2 || states.Count < holdoutEvery + 1)
            return;
        for (var index = holdoutEvery - 1; index < states.Count; index += holdoutEvery)
            states[index].Holdout = true;
    }
}
