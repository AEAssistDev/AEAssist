namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 小规模 **NNLS**（Lawson–Hanson 主动集）。D3 只有 5 列（`brd-prices-v1` 固定五特征），
/// 所以这里不引外部求解器、也不做稀疏/迭代近似：正规方程 + 全主元消去，两步都确定。
///
/// 契约（`docs/contracts/brd-prices-v1.md`）：`y = ΔV`、`A = Δx`、`min ||Aβ − y||₂, β ≥ 0`。
/// v1 的样本每行只有一列非零（逐特征中心差分），所以 `AᵀA` 是五个对角块——算法对此不做假设，
/// 一般形式照样给出同一个解，但**不做跨特征信息**（没有联合最小二乘的额外假设）。
/// 平手时取**下标最小**的列、内层求逆用固定顺序的全主元消去：同一批样本两跑逐位相同。
/// </summary>
internal static class Nnls
{
    /// <summary>
    /// 解 `min ||Aβ − y||₂`（β ≥ 0）。`rows[i]` 长度 = 列数；`y.Length == rows.Count`。
    /// 返回长度 = 列数的系数向量（未进主动集的列恒 0）。
    /// </summary>
    internal static double[] Solve(IReadOnlyList<double[]> rows, IReadOnlyList<double> y, int columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(y);
        if (columns < 1)
            throw new ArgumentOutOfRangeException(nameof(columns));
        if (rows.Count != y.Count)
            throw new ArgumentException($"Design matrix has {rows.Count} rows but y has {y.Count} values.", nameof(y));

        var normal = new double[columns, columns];
        var rhs = new double[columns];
        for (var row = 0; row < rows.Count; row++)
        {
            var design = rows[row];
            var target = y[row];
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

        var coefficients = new double[columns];
        var passive = new bool[columns];
        var gradient = new double[columns];
        var candidate = new double[columns];
        // 每次外层把一个列拉进主动集；列数固定 5，上限只是防"数值上永远不收敛"的病态输入。
        var maxOuter = (columns * 4) + 16;
        for (var outer = 0; outer < maxOuter; outer++)
        {
            // w = Aᵀ(y − Ax)；不在主动集里的列里挑最大的正梯度。
            for (var column = 0; column < columns; column++)
            {
                var value = rhs[column];
                for (var other = 0; other < columns; other++)
                    value -= normal[column, other] * coefficients[other];
                gradient[column] = value;
            }

            var chosen = -1;
            var best = 0d;
            for (var column = 0; column < columns; column++)
            {
                if (passive[column] || gradient[column] <= best)
                    continue;
                best = gradient[column];
                chosen = column;
            }

            if (chosen < 0)
                break;
            passive[chosen] = true;

            var converged = false;
            for (var inner = 0; inner < maxOuter && !converged; inner++)
            {
                // z = argmin on the passive set（其余列 0）；x 在非主动列上保持 0。
                Array.Clear(candidate);
                if (!SolvePassive(normal, rhs, passive, candidate))
                {
                    // 数值上奇异（五个特征全是 0 的一列等）：把这一列退回非主动集，交给下一轮。
                    passive[chosen] = false;
                    break;
                }

                var blocking = -1;
                var alpha = 1d;
                for (var column = 0; column < columns; column++)
                {
                    if (!passive[column] || candidate[column] > 0d)
                        continue;
                    var ratio = coefficients[column] / (coefficients[column] - candidate[column]);
                    if (ratio < alpha)
                    {
                        alpha = ratio;
                        blocking = column;
                    }
                }

                if (blocking < 0)
                {
                    for (var column = 0; column < columns; column++)
                        coefficients[column] = passive[column] ? candidate[column] : 0d;
                    converged = true;
                    break;
                }

                for (var column = 0; column < columns; column++)
                {
                    coefficients[column] = passive[column]
                        ? coefficients[column] + (alpha * (candidate[column] - coefficients[column]))
                        : 0d;
                }

                passive[blocking] = false;
                if (coefficients[blocking] < 1e-12)
                    coefficients[blocking] = 0d;
            }
        }

        for (var column = 0; column < columns; column++)
            if (coefficients[column] < 0d)
                coefficients[column] = 0d;
        return coefficients;
    }

    // 只解主动集上的正规方程：G_PP z_P = b_P，非主动列 z = 0。全主元消去（行/列都选最大绝对值），
    // 平手取最小下标——所有选择都只由矩阵决定，与调用次序无关。
    private static bool SolvePassive(
        double[,] normal, double[] rhs, bool[] passive, double[] destination)
    {
        var columns = rhs.Length;
        var index = new int[columns];
        var matrix = new double[columns, columns + 1];
        var count = 0;
        for (var column = 0; column < columns; column++)
        {
            if (!passive[column])
                continue;
            index[count] = column;
            count++;
        }

        if (count == 0)
            return true;

        for (var row = 0; row < count; row++)
        {
            for (var column = 0; column < count; column++)
                matrix[row, column] = normal[index[row], index[column]];
            matrix[row, count] = rhs[index[row]];
        }

        for (var pivot = 0; pivot < count; pivot++)
        {
            var bestRow = pivot;
            var bestColumn = pivot;
            var best = 0d;
            for (var row = pivot; row < count; row++)
            {
                for (var column = pivot; column < count; column++)
                {
                    var value = Math.Abs(matrix[row, column]);
                    if (value <= best)
                        continue;
                    best = value;
                    bestRow = row;
                    bestColumn = column;
                }
            }

            if (best < 1e-12)
                return false;

            if (bestRow != pivot)
                for (var column = pivot; column <= count; column++)
                    (matrix[pivot, column], matrix[bestRow, column]) = (matrix[bestRow, column], matrix[pivot, column]);
            if (bestColumn != pivot)
                for (var row = 0; row < count; row++)
                    (matrix[row, pivot], matrix[row, bestColumn]) = (matrix[row, bestColumn], matrix[row, pivot]);

            var diagonal = matrix[pivot, pivot];
            for (var row = 0; row < count; row++)
            {
                if (row == pivot)
                    continue;
                var factor = matrix[row, pivot] / diagonal;
                if (factor == 0d)
                    continue;
                for (var column = pivot; column <= count; column++)
                    matrix[row, column] -= factor * matrix[pivot, column];
            }

            // 列交换记在 index 里（物理换列 + 这里同步逻辑下标），回代时按它归位。
            (index[pivot], index[bestColumn]) = (index[bestColumn], index[pivot]);
        }

        for (var column = 0; column < columns; column++)
            destination[column] = 0d;
        for (var row = 0; row < count; row++)
            destination[index[row]] = matrix[row, count] / matrix[row, row];
        return true;
    }
}
