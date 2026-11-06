using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>一条反事实标签：某个决策点上、某一位的取值在该时刻是更好还是更坏。</summary>
public sealed record DirectiveSample(
    PlanActionKind Lane,
    BardDirectiveGroup Group,
    bool Label,
    float Weight,
    long NowMs,
    float[] Features);

/// <summary>一轮反事实评估的产物。</summary>
public sealed record DirectiveRoundReading(
    double BaseRatio,
    int Snapshots,
    int Probes,
    int Useful,
    int Samples);

/// <summary>
/// 反事实 DAgger 的主回路：跑一遍基线闭环 → 在若干决策点上把某一位翻转 H 次决策 → 同种子 CRN 复跑 →
/// 用 ΔR 给"这一位该不该开"打标签 → 交给 <see cref="DirectiveTrainer"/> 拟合。
///
/// <para>
/// 成本口径：每一轮 = 1 次基线跑 + 探针数 × 10 次复跑。单副本闭环约 3.3 秒，所以探针数要小（默认 2），
/// 轮数靠跨轮累积补足（计划 §4.2 的 M 种子同义）。
/// </para>
/// </summary>
public static class DirectiveDagger
{
    /// <summary>一次基线跑 + 一轮探针；返回新样本与读数。</summary>
    public static DirectiveRoundReading RunRound(
        FflogsReferenceSequence parse,
        string set,
        DirectiveNet net,
        List<DirectiveSample> samples,
        int probes,
        int hold,
        double minDelta)
    {
        var baseProvider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
        {
            Record = new List<DirectiveSnapshot>(),
        };
        var baseReading = TwoLayerReplicaRunner.Run(parse, set, baseProvider.For);
        var baseRatio = baseReading.Ratio;
        if (double.IsNaN(baseRatio))
            return new DirectiveRoundReading(double.NaN, 0, 0, 0, 0);

        var snapshots = baseProvider.Record!;
        var picked = PickSnapshots(snapshots, probes);
        var groups = Enum.GetValues<BardDirectiveGroup>();
        var probesRun = 0;
        var useful = 0;
        var before = samples.Count;
        foreach (var snapshot in picked)
        {
            foreach (var group in groups)
            {
                if (group is BardDirectiveGroup.None)
                    continue;

                var current = snapshot.Directive.Has(group);
                var provider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
                {
                    PatchStart = snapshot.Index,
                    PatchGroup = group,
                    PatchOn = !current,
                    PatchHold = hold,
                };
                var reading = TwoLayerReplicaRunner.Run(parse, set, provider.For);
                probesRun++;
                if (double.IsNaN(reading.Ratio))
                    continue;

                var delta = reading.Ratio - baseRatio;
                if (Math.Abs(delta) <= minDelta)
                    continue;

                useful++;
                var label = delta > 0 ? !current : current;
                samples.Add(new DirectiveSample(
                    snapshot.Lane, group, label, (float)Math.Abs(delta), snapshot.NowMs, snapshot.Features));
            }
        }

        return new DirectiveRoundReading(baseRatio, snapshots.Count, probesRun, useful, samples.Count - before);
    }

    /// <summary>跑一遍 G1 闭环，把每个决策点的位图当监督标签收集起来（不做任何探针复跑）。</summary>
    public static DirectiveRoundReading CollectImitation(
        FflogsReferenceSequence parse,
        string set,
        List<DirectiveSample> samples)
    {
        var teacher = new TeacherDirectiveProvider(
            new BardPlanningKernel(long.MaxValue),
            new ReferenceDirectiveProvider(parse));
        var before = samples.Count;
        var reading = TwoLayerReplicaRunner.Run(parse, set, teacher.For);
        samples.AddRange(teacher.Samples);
        return new DirectiveRoundReading(reading.Ratio, teacher.Calls, 0, 0, samples.Count - before);
    }

    private static List<DirectiveSnapshot> PickSnapshots(List<DirectiveSnapshot> snapshots, int probes)
    {
        if (probes >= snapshots.Count)
            return snapshots;
        if (probes <= 0)
            return [];

        var picked = new List<DirectiveSnapshot>(probes);
        var stride = (double)snapshots.Count / probes;
        for (var index = 0; index < probes; index++)
            picked.Add(snapshots[(int)(index * stride)]);
        return picked;
    }
}

/// <summary>
/// 10 个逻辑回归头的加权交叉熵训练（固定顺序 + 固定伪随机置换，保证同输入同权重）。
/// </summary>
public static class DirectiveTrainer
{
    /// <summary>学习率默认值（样本量小，取 0.05 稳）。</summary>
    public const float DefaultLearningRate = 0.05f;

    /// <summary>L2 正则默认值。</summary>
    public const float DefaultL2 = 1e-3f;

    /// <summary>从样本拟合一个 <see cref="DirectiveNet"/>；<paramref name="initial"/> 非空时从它热启动。</summary>
    public static DirectiveNet Fit(
        IReadOnlyList<DirectiveSample> samples,
        int epochs,
        float learningRate = DefaultLearningRate,
        float l2 = DefaultL2,
        ulong seed = 0x5DEECE66DUL,
        DirectiveNet? initial = null)
    {
        var weights = new float[BardDirective.BitCount * DirectiveNet.InputCount];
        var bias = new float[BardDirective.BitCount];
        if (initial is not null)
        {
            initial.CopyParameters(weights, bias);
        }

        if (samples.Count == 0)
            return new DirectiveNet(weights, bias);

        var order = new int[samples.Count];
        for (var index = 0; index < order.Length; index++)
            order[index] = index;

        var state = seed;
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            for (var index = order.Length - 1; index > 0; index--)
            {
                state = state * 6364136223846793005UL + 1442695040888963407UL;
                var swap = (int)(state >> 33) % (index + 1);
                (order[index], order[swap]) = (order[swap], order[index]);
            }

            foreach (var sampleIndex in order)
            {
                var sample = samples[sampleIndex];
                var group = (int)sample.Group - 1;
                if ((uint)group >= BardDirective.BitCount)
                    continue;

                var offset = group * DirectiveNet.InputCount;
                var score = bias[group];
                for (var feature = 0; feature < DirectiveNet.InputCount; feature++)
                    score += weights[offset + feature] * sample.Features[feature];

                var gradient = sample.Weight * (Sigmoid(score) - (sample.Label ? 1f : 0f));
                bias[group] -= learningRate * gradient;
                for (var feature = 0; feature < DirectiveNet.InputCount; feature++)
                {
                    weights[offset + feature] -= learningRate
                        * (gradient * sample.Features[feature] + l2 * weights[offset + feature]);
                }
            }
        }

        return new DirectiveNet(weights, bias);
    }

    private static float Sigmoid(float value)
    {
        if (value >= 0f)
        {
            var exp = MathF.Exp(-value);
            return 1f / (1f + exp);
        }

        var positive = MathF.Exp(value);
        return positive / (1f + positive);
    }
}


