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

        var baseWindow = baseReading.BurstWindowGcds;
        var baseDot = baseReading.DotUptime;
        var baseIdle = baseReading.CdIdleCasts;
        var snapshots = baseProvider.Record!;
        var picked = PickSnapshots(snapshots, probes);
        var groups = Enum.GetValues<BardDirectiveGroup>()
            .Where(group => group is not BardDirectiveGroup.None)
            .ToArray();

        // 每个探针是一条独立的闭环（各自新建世界与内核，不共享可变状态），所以探针之间可以并行。
        // 每个探针把自己的样本写进私有列表，最后按探针顺序合并，保证结果与串行时逐位一致。
        var jobs = new (DirectiveSnapshot Snapshot, BardDirectiveGroup Group)[picked.Count * groups.Length];
        for (var index = 0; index < picked.Count; index++)
            for (var g = 0; g < groups.Length; g++)
                jobs[(index * groups.Length) + g] = (picked[index], groups[g]);

        var results = new (bool Ran, DirectiveSample? Sample)[jobs.Length];
        Parallel.For(0, jobs.Length, new ParallelOptions { MaxDegreeOfParallelism = ProbeParallelism }, index =>
        {
            var (snapshot, group) = jobs[index];
            var current = snapshot.Directive.Has(group);
            var provider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
            {
                PatchStart = snapshot.Index,
                PatchGroup = group,
                PatchOn = !current,
                PatchHold = hold,
            };
            var reading = TwoLayerReplicaRunner.Run(parse, set, provider.For);
            if (double.IsNaN(reading.Ratio))
            {
                results[index] = (true, null);
                return;
            }

            var delta = CompositeDelta(reading, baseRatio, baseWindow, baseDot, baseIdle);
            if (Math.Abs(delta) <= minDelta)
            {
                // 无增益的刷新：DoT 还很新（两条都在 FreshDotFraction 以上）时，开刷新位没有收益，
                // 标签应为"不刷新"（负例）。这是 DotRefresh 组唯一的负样本来源，权重很小，只做平手裁决。
                if (group == BardDirectiveGroup.DotRefresh && !current && IsFreshDot(snapshot.Features))
                    results[index] = (true, new DirectiveSample(
                        snapshot.Lane, group, false, FreshTieWeight, snapshot.NowMs, snapshot.Features));
                else if (group == BardDirectiveGroup.Song)
                    // 歌切换的 ΔR 几乎为零（收益在后续覆盖上），所以正常的 ΔR 标签永远产不出 Song 样本。
                    // 平手时用空转项的符号判：切歌让 CD 技能空转变少 ⇒ 开（正例），变多 ⇒ 关（负例）。
                    results[index] = (true, SongTieSample(snapshot, group, current, reading, baseIdle));
                else
                    results[index] = (true, null);
                return;
            }

            var label = delta > 0 ? !current : current;
            results[index] = (true, new DirectiveSample(
                snapshot.Lane, group, label, (float)Math.Abs(delta), snapshot.NowMs, snapshot.Features));
        });

        var probesRun = 0;
        var useful = 0;
        var before = samples.Count;
        foreach (var (ran, sample) in results)
        {
            if (ran)
                probesRun++;
            if (sample is null)
                continue;
            useful++;
            samples.Add(sample);
        }

        // 绝峰专项：均匀抽样几乎碰不到灵魂之声高位（SV ≥ 70）的 GCD 决策，4 次决策的 hold 也短于一个绝峰周期，
        // 所以 Apex 组从来拿不到标签（2026-11-08 实测 cf 数据集 0 条）。这里只对高 SV 的 GCD 决策单独探针：
        // 把 Apex 组翻转，持续一个时间窗（ApexHoldMs），让 L2 直接学到"这个 SV 下放不放绝峰"。
        var apexPicks = PickApexSnapshots(snapshots, ApexProbeCount);
        foreach (var snapshot in apexPicks)
        {
            const BardDirectiveGroup group = BardDirectiveGroup.Apex;
            var current = snapshot.Directive.Has(group);
            var provider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
            {
                PatchStart = snapshot.Index,
                PatchGroup = group,
                PatchOn = !current,
                PatchHold = 0,
                PatchUntilMs = snapshot.NowMs + ApexHoldMs,
            };
            var reading = TwoLayerReplicaRunner.Run(parse, set, provider.For);
            probesRun++;
            if (double.IsNaN(reading.Ratio))
                continue;

            var delta = CompositeDelta(reading, baseRatio, baseWindow, baseDot, baseIdle);
            if (Math.Abs(delta) <= minDelta)
                continue;

            useful++;
            var label = delta > 0 ? !current : current;
            samples.Add(new DirectiveSample(
                snapshot.Lane, group, label, (float)Math.Abs(delta), snapshot.NowMs, snapshot.Features));
        }

        return new DirectiveRoundReading(baseRatio, snapshots.Count, probesRun, useful, samples.Count - before);
    }

    /// <summary>窗口对齐项的权重：窗内高威力 GCD 每多一发，等价于 R 上涨 0.002（即 0.2 个百分点）。</summary>
    private const double WindowWeight = 0.002;

    /// <summary>DoT 覆盖率项的权重：覆盖率每升 1 个百分点，等价于 R 上涨 0.01（DoT 是硬项，差异要有足够权重）。</summary>
    private const double DotWeight = 1.0;

    /// <summary>空转项的权重：独立 CD 技能每多空转一次，等价于 R 下降 IdleWeight（空转是 idle-aligned 的失败模式，R 看不见它）。</summary>
    private const double IdleWeight = 0.03;

    /// <summary>DoT "足够新"的门槛（特征 8/9 是两条 DoT 剩余时长 / 45 s）：两条都 ≥ 0.8（36 s）时刷新没有收益。</summary>
    private const float FreshDotFraction = 0.8f;
    private const int CausticFeatureIndex = 8;
    private const int StormFeatureIndex = 9;

    /// <summary>DotRefresh 平手负例的权重（很小：它只表达"没收益就不刷"，不应压过有 ΔR 的正样本）。</summary>
    private const float FreshTieWeight = 0.05f;

    // Song 组的平手标签：只看空转变化。空转减少（切歌让 CD 技能更能放）⇒ 开（正例），增加 ⇒ 关（负例）。
    // 没有空转变化则不产出样本（不硬造标签）。
    private static DirectiveSample? SongTieSample(
        DirectiveSnapshot snapshot,
        BardDirectiveGroup group,
        bool current,
        TwoLayerReplicaReading reading,
        double baseIdle)
    {
        var idleDelta = reading.CdIdleCasts - baseIdle;
        if (Math.Abs(idleDelta) < 1e-9)
            return null;

        var label = idleDelta < 0 ? !current : current;
        return new DirectiveSample(snapshot.Lane, group, label, SongTieWeight, snapshot.NowMs, snapshot.Features);
    }

    /// <summary>歌平手标签的权重（很小：它只是方向信号，不应压过有 ΔR 的正样本）。</summary>
    private const float SongTieWeight = 0.05f;

    private static bool IsFreshDot(float[] features) =>
        Math.Min(features[CausticFeatureIndex], features[StormFeatureIndex]) >= FreshDotFraction;

    /// <summary>训练标签的复合增益 = ΔR + WindowWeight × Δ窗口 + DotWeight × ΔDoT − IdleWeight × Δ空转。R 的口径不变，三项补 R 看不见的对齐、DoT 与空转代价。</summary>
    private static double CompositeDelta(TwoLayerReplicaReading reading, double baseRatio, int baseWindow, double baseDot, double baseIdle) =>
        (reading.Ratio - baseRatio)
        + WindowWeight * (reading.BurstWindowGcds - baseWindow)
        + DotWeight * (reading.DotUptime - baseDot)
        - IdleWeight * (reading.CdIdleCasts - baseIdle);

    /// <summary>绝峰专项探针的每轮次数上限。</summary>
    private const int ApexProbeCount = 12;

    /// <summary>探针并行度：每条闭环约 3.3 秒、只占一个核；默认取逻辑核数的一半，留给系统与其它进程。</summary>
    private static readonly int ProbeParallelism = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>绝峰探针的时间窗（毫秒）：一次翻转覆盖约一个 GCD 循环，比决策计数更接近绝峰的节奏。</summary>
    private const long ApexHoldMs = 6_000;

    /// <summary>灵魂之声特征（第 6 维，满值 100 归一化为 1）的 GCD 决策门槛：≥ 0.70 即 SV ≥ 70。</summary>
    private const float ApexSoulVoiceFeature = 0.70f;
    private const int ApexSoulVoiceIndex = 6;

    private static List<DirectiveSnapshot> PickApexSnapshots(List<DirectiveSnapshot> snapshots, int count)
    {
        var eligible = new List<DirectiveSnapshot>();
        foreach (var snapshot in snapshots)
            if (snapshot.Lane == PlanActionKind.Gcd && snapshot.Features[ApexSoulVoiceIndex] >= ApexSoulVoiceFeature)
                eligible.Add(snapshot);
        if (eligible.Count <= count)
            return eligible;

        var picked = new List<DirectiveSnapshot>(count);
        var stride = (double)eligible.Count / count;
        for (var index = 0; index < count; index++)
            picked.Add(eligible[(int)(index * stride)]);
        return picked;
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


