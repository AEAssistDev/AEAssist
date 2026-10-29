namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **可学习的线性估值器** <c>V(s) = w · φ(s)</c>：P4 里"选函数类"那一格的最小实现。
///
/// <para>
/// 为什么需要它：<c>PlanValueInducedSearch</c> 本身是一次真实搜索，但我第一次把
/// <c>BardExactValue</c>（每次都跑一遍 oracle）当估值函数传进去，于是
/// "8 个节点就达到最优"这个读数是**假的**——实测那条路径要
/// **98 次 oracle 求解**（每次上限 182 099 节点）。**诱导搜索的预算只有在
/// 估值函数便宜时才有意义**，而一个靠 oracle 算出来的 V 是当时最贵的东西。
/// </para>
/// <para>
/// 这不是"用近似替代真值来让读数好看"。区别在于**用途**：
/// 训练标签必须用真 V（<see cref="Jobs.Bard.BardExactValue"/>）；
/// 而**搜索里的排序**只需要一个便宜的估计（P5 允许的正是"仅辅助排序/估值"）。
/// 把两者混成一个函数，就是本仓反复禁止的"同一个量两种口径"。
/// </para>
/// <para>
/// 函数类刻意取线性：合同 §11 要求"函数类由数据和预算决定，不把线性或神经网络写成永久约束"，
/// 而这里要证明的是**流水线能跑通**，不是"线性已经够好"。线性还有一个好处——
/// 权重可读、可手算复核，不会掩盖拟合本身的问题。
/// </para>
/// </summary>
public sealed class PlanLinearValue
{
    /// <summary>特征条数。</summary>
    public const int FeatureCount = 3;

    // 权重：[0] = 每毫秒剩余视域的价值，[1] = 自身状态条数，[2] = 目标状态条数（含 DoT）。
    private readonly float[] _weights;

    /// <summary>用给定权重构造。</summary>
    public PlanLinearValue(ReadOnlySpan<float> weights)
    {
        if (weights.Length != FeatureCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(weights), weights.Length, $"This value function has exactly {FeatureCount} weights.");
        }

        _weights = weights.ToArray();
    }

    /// <summary>权重（只读副本，用于复核）。</summary>
    public ReadOnlySpan<float> Weights => _weights;

    /// <summary>
    /// 从一批样本上做最小二乘闭合解（正规方程）。
    ///
    /// <para>
    /// 3 个特征 ⇒ 3×3 正规方程，可以直接解，不需要迭代。选闭合解而不是梯度下降：
    /// 前者**确定性**（同样的数据必得同样的权重），而"拟合成功"这个读数在这个仓
    /// 不算退出（"拟合成功或文件生成成功不算退出"）——所以拟合过程本身不需要花哨，
    /// 它只需要可复现。
    /// </para>
    /// </summary>
    /// <param name="features">逐样本的特征向量。</param>
    /// <param name="targets">逐样本的目标值（训练标签，来自真 V）。</param>
    public static PlanLinearValue Fit(ReadOnlySpan<float[]> features, ReadOnlySpan<float> targets)
    {
        if (features.Length != targets.Length)
            throw new ArgumentException("features and targets must have the same length.", nameof(targets));
        if (features.Length < FeatureCount)
            throw new ArgumentException("at least FeatureCount samples are required to fit.", nameof(features));

        // 正规方程 A^T A w = A^T b。
        var ata = new double[FeatureCount, FeatureCount];
        var atb = new double[FeatureCount];
        for (var sample = 0; sample < features.Length; sample++)
        {
            var x = features[sample];
            var y = targets[sample];
            if (float.IsNaN(y))
                continue;

            for (var row = 0; row < FeatureCount; row++)
            {
                atb[row] += x[row] * y;
                for (var column = 0; column < FeatureCount; column++)
                    ata[row, column] += x[row] * x[column];
            }
        }

        return new PlanLinearValue(Solve3(ata, atb));
    }

    /// <summary>
    /// 3×3 线性方程组的高斯消元。奇异时返回全 0 权重（"学不出东西"），不抛、也不返回垃圾。
    /// </summary>
    private static float[] Solve3(double[,] matrix, double[] rhs)
    {
        var n = FeatureCount;
        var a = new double[n, n + 1];
        for (var row = 0; row < n; row++)
        {
            for (var column = 0; column < n; column++)
                a[row, column] = matrix[row, column];
            a[row, n] = rhs[row];
        }

        for (var pivot = 0; pivot < n; pivot++)
        {
            // 选主元：这一列绝对值最大的行。避免除一个接近 0 的数。
            var best = pivot;
            for (var row = pivot + 1; row < n; row++)
            {
                if (Math.Abs(a[row, pivot]) > Math.Abs(a[best, pivot]))
                    best = row;
            }

            if (Math.Abs(a[best, pivot]) < 1e-12)
                return new float[n]; // 奇异：学不出东西，返回 0 权重（可观测），不抛。

            if (best != pivot)
            {
                for (var column = pivot; column <= n; column++)
                    (a[pivot, column], a[best, column]) = (a[best, column], a[pivot, column]);
            }

            for (var row = 0; row < n; row++)
            {
                if (row == pivot)
                    continue;
                var factor = a[row, pivot] / a[pivot, pivot];
                for (var column = pivot; column <= n; column++)
                    a[row, column] -= factor * a[pivot, column];
            }
        }

        var solution = new float[n];
        for (var row = 0; row < n; row++)
            solution[row] = (float)(a[row, n] / a[row, row]);
        return solution;
    }

    /// <summary>
    /// 从状态取特征：剩余视域、自身状态条数、目标状态条数。
    ///
    /// <para>
    /// 只用三个**便宜**的量。不读 DoT 面板、不查表、不跑搜索——
    /// 这正是它比 <c>BardExactValue</c> 便宜的原因，也是"估值只辅助排序"的前提。
    /// </para>
    /// </summary>
    public static float[] FeaturesOf(in PlannerState state, long horizonMs)
    {
        var remaining = horizonMs > state.NowMs ? horizonMs - state.NowMs : 0;
        var self = 0;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            if (state.SelfStatuses[index].IsUsed)
                self++;
        }

        var enemy = 0;
        if (state.EnemyCount > 0)
        {
            var statuses = state.Enemies[0].Statuses;
            for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
            {
                if (statuses[index].IsUsed)
                    enemy++;
            }
        }

        return [remaining, self, enemy];
    }

    /// <summary>估一个状态的价值。**不跑搜索**，所以它可以被搜索反复调用。</summary>
    public float ValueOf(in PlannerState state, long horizonMs) => ValueOf(FeaturesOf(state, horizonMs));

    /// <summary>
    /// **按已经算好的特征向量估值。**
    ///
    /// <para>
    /// 存在的理由是"在验证集上算误差"：那批样本的 `PlannerState` 早已不在，
    /// 留下的是特征行与真值。若只提供 `ValueOf(in PlannerState, long)`，
    /// 验证误差就得靠重新构造状态或用另一套点积实现——后者会让"线性赢了多少"
    /// 变成两个口径相减。
    /// </para>
    /// </summary>
    public float ValueOf(ReadOnlySpan<float> features)
    {
        if (features.Length != FeatureCount)
            throw new ArgumentOutOfRangeException(nameof(features), features.Length, $"a feature row must have {FeatureCount} entries");

        var value = 0f;
        for (var index = 0; index < FeatureCount; index++)
            value += _weights[index] * features[index];
        return value;
    }
}
