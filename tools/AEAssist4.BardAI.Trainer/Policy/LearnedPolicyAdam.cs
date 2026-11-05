namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>手写 Adam（β1=0.9、β2=0.999、ε=1e-8），与 π₀ 的实现口径一致；所有累加顺序固定，保证逐位确定。</summary>
internal sealed class LearnedPolicyAdam
{
    private const double Beta1 = 0.9d;
    private const double Beta2 = 0.999d;
    private const double Epsilon = 1e-8d;
    private readonly double[] _m;
    private readonly double[] _v;
    private long _t;

    /// <summary>以参数个数构造。</summary>
    public LearnedPolicyAdam(int size)
    {
        _m = new double[size];
        _v = new double[size];
    }

    /// <summary>对 <paramref name="parameters"/> 做一步 Adam 更新（梯度已含 L2 项）。</summary>
    public void Step(double[] parameters, double[] gradient, double learningRate)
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
            parameters[i] -= learningRate * mHat / (Math.Sqrt(vHat) + Epsilon);
        }
    }
}
