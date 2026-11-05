using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 小批量 Adam 训练（手写，纯 C#）。损失 = 掩码内 softmax 交叉熵的批均值 + L2(W)·<see cref="Pi0Constants.L2"/>。
/// 同 seed、同数据顺序 → 逐位一致（打乱用 LearnedScenarioRandom，所有累加顺序固定）。
/// </summary>
public static class Pi0Trainer
{
    /// <summary>训练一个模型。</summary>
    public static Pi0Model Train(IReadOnlyList<Pi0DecisionPoint> points, ulong seed, int epochs = Pi0Constants.Epochs)
    {
        ArgumentNullException.ThrowIfNull(points);
        var model = new Pi0Model(seed);
        var classes = model.Classes;
        var features = model.Features;
        var gradW = new double[model.Weights.Length];
        var gradB = new double[classes];
        var adamW = new Adam(model.Weights.Length);
        var adamB = new Adam(classes);
        var probs = new double[classes];
        var order = new int[points.Count];
        for (var i = 0; i < order.Length; i++)
            order[i] = i;
        var rng = new LearnedScenarioRandom(seed ^ Pi0Constants.TrainSeed);

        for (var epoch = 0; epoch < epochs; epoch++)
        {
            Shuffle(order, rng);
            for (var start = 0; start < order.Length; start += Pi0Constants.BatchSize)
            {
                var end = Math.Min(order.Length, start + Pi0Constants.BatchSize);
                Array.Clear(gradW);
                Array.Clear(gradB);
                for (var k = start; k < end; k++)
                {
                    var point = points[order[k]];
                    Accumulate(model, point, probs, gradW, gradB);
                }

                var scale = 1d / (end - start);
                for (var i = 0; i < gradW.Length; i++)
                    gradW[i] = gradW[i] * scale + Pi0Constants.L2 * model.Weights[i];
                for (var c = 0; c < classes; c++)
                    gradB[c] *= scale;
                adamW.Step(model.Weights, gradW);
                adamB.Step(model.Bias, gradB);
            }
        }

        return model;
    }

    // 单点的梯度累加：掩码内 softmax；标签位 g = p - 1，其余 g = p。
    private static void Accumulate(Pi0Model model, Pi0DecisionPoint point, double[] probs, double[] gradW, double[] gradB)
    {
        var x = point.Features;
        var mask = point.Mask;
        var features = model.Features;
        var max = double.NegativeInfinity;
        for (var c = 0; c < model.Classes; c++)
        {
            if ((mask & (1UL << c)) == 0)
                continue;
            probs[c] = model.Score(x, c);
            max = Math.Max(max, probs[c]);
        }

        var sum = 0d;
        for (var c = 0; c < model.Classes; c++)
        {
            if ((mask & (1UL << c)) == 0)
                continue;
            probs[c] = Math.Exp(probs[c] - max);
            sum += probs[c];
        }

        for (var c = 0; c < model.Classes; c++)
        {
            if ((mask & (1UL << c)) == 0)
                continue;
            var g = probs[c] / sum - (c == point.Label ? 1d : 0d);
            gradB[c] += g;
            var row = c * features;
            for (var j = 0; j < features; j++)
                gradW[row + j] += g * x[j];
        }
    }

    private static void Shuffle(int[] order, LearnedScenarioRandom rng)
    {
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
    }

    // 手写 Adam（β1=0.9, β2=0.999, ε=1e-8）。
    private sealed class Adam
    {
        private const double Beta1 = 0.9d;
        private const double Beta2 = 0.999d;
        private const double Epsilon = 1e-8d;
        private readonly double[] _m;
        private readonly double[] _v;
        private long _t;

        public Adam(int size)
        {
            _m = new double[size];
            _v = new double[size];
        }

        public void Step(double[] parameters, double[] gradient)
        {
            _t++;
            var c1 = 1d - Math.Pow(Beta1, _t);
            var c2 = 1d - Math.Pow(Beta2, _t);
            for (var i = 0; i < parameters.Length; i++)
            {
                var g = gradient[i];
                _m[i] = Beta1 * _m[i] + (1d - Beta1) * g;
                _v[i] = Beta2 * _v[i] + (1d - Beta2) * g * g;
                var mHat = _m[i] / c1;
                var vHat = _v[i] / c2;
                parameters[i] -= Pi0Constants.LearningRate * mHat / (Math.Sqrt(vHat) + Epsilon);
            }
        }
    }
}
