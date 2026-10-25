using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 的每维步长：**量出**每一维权重对 episode 目标的推动力，白化成均值为 1 的 scale。
///
/// 为什么不猜：10 维基因组里大部分字段挪一点对结果毫无影响（argmax 的平台），把它们与"少数真正
/// 决定动作选择"的维按同一个 σ 采样，等于把采样预算平摊给死维。测量口径是最小号有限差分：
/// 对每一维把当前权重推 +δ / −δ 各跑一遍同一小组场景，取 `|Δobjective| / (2δ)` 当幅值。
/// **δ 取 σ 本身，不取更小的值**：目标在动作上是阶跃的，实测 δ=0.25σ 时有 93 % 的维给出
/// 精确的 0（连正负两侧都落在同一个 argmax 上），那样量出来的只是浮点噪声，不是推动力。
///
/// 幅值 → 步长：`scale = √(amp 中位数 / amp)`，即"推动力越大的维步长越小、越没声的维步长越大"，
/// 平方根把两三个数量级的差距压到可用的范围；amp 恰好为 0 的维**不给大**而是压到下限——
/// 它在 σ 尺度上没有任何信号，大只会变成随机游走（图层 2 上一批 |w|&lt;0.05 的维就是这么漂的）。
/// 归一化把**均值**拉回 1，于是一轮采样花在目标空间上的总预算不变，只是换了分配。
///
/// 三条硬纪律：测量路径里**没有 `Random`**（逐维嵌套循环，种子无从谈起）；读数全部
/// `CultureInfo.InvariantCulture`（JSON 与日志）；缓存写盘走 `.tmp` + `Move`，半份文件不会被读。
/// </summary>
public static class SigmaScale
{
    /// <summary>默认缓存路径（与 `train-log.csv` 同一个 `artifacts/bard-ai/` 目录）。</summary>
    public const string DefaultPath = "artifacts/bard-ai/sigma-scale.json";

    /// <summary>缓存格式版本；布局或语义变了就 +1，旧文件当场拒绝而不是猜。</summary>
    public const int SchemaVersion = 1;

    // 幅值下界：目标在 1e4 量级，1e-6 "每单位权重"低于任何可分辨效应，只用来兜住除零。
    private const double AmpEpsilon = 1e-6;

    // 步长范围：8 倍已经足够把"量得出来但很弱"的维推过 argmax 边界，再大就把 σ 的含义搞没了；
    // 下限 1/8 留给量不出声的维——压小而不是放大，理由见类型注释。
    private const double MaxScale = 8.0;
    private const double MinScale = 1.0 / 8.0;

    // 测量用的场景子集只有三场，理由见 `MeasurementScenes`。
    private const int MeasurementDimsPerReport = 50;

    /// <summary>一次测量（或一次缓存加载）的读数：幅值、白化后的 scale 与它的来路。</summary>
    public readonly record struct Reading(
        // 测量时那份权重的指纹；载入缓存时用来提示"这份 scale 不是给现在这份权重量的"。
        string WeightsHash,
        // 测量时用的 σ（同时也是探测幅度 δ：目标在动作上是阶跃的，δ 小于 σ 量不到东西）。
        float Sigma,
        float Delta,
        // 三场子集的名字（顺序即求值顺序）。
        string[] Scenes,
        // 逐维原始幅值 `|Δobjective| / (2δ)`（目标单位 / 权重单位）。
        float[] Amps,
        // 逐维步长（`Whiten` 的输出，均值 ≤ 1：上限顶住时略小，`ScaleMean` 如实记着）。
        float[] Scale);

    /// <summary>
    /// 现量：对每一维跑 `+δ` / `−δ` 两组三场 episode，算幅值、白化、归一化。
    /// `threads` 是 `--threads`；每一维互相独立，`Parallel.For` 只往自己的槽里写，结果与线程数无关。
    /// </summary>
    public static Reading Measure(float[] weights, EpisodeOptions episode, float sigma, int threads, TextWriter? log)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (!float.IsFinite(sigma) || sigma <= 0f)
            throw new ArgumentOutOfRangeException(nameof(sigma), sigma, "sigma must be finite and positive.");

        // 探测幅度就是采样幅度：目标在动作选择上是阶跃的，δ 小于 σ 时绝大多数维两侧落在同一个
        // argmax 上（实测 0.25σ 有 93 % 精确为 0），量到的不是推动力而是"没推动"。
        var delta = sigma;
        var scenes = MeasurementScenes();
        // 时长封顶 150 秒（`EpisodeScenario.Free` 自己钉的就是它）：测量只要方向，不要整条十分钟轴，
        // 否则 660 次三场求值（= 1980 场 episode）会被时间轴长度放大 2~3 倍，而多出来的那段不改变动多少。
        var options = episode with { DurationMs = Math.Min(episode.DurationMs, 150_000) };
        var amps = new double[weights.Length];
        var completed = 0;
        Parallel.For(0, weights.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, index =>
        {
            var probe = (float[])weights.Clone();
            probe[index] = weights[index] + delta;
            var plus = Objective(probe, options, scenes);
            probe[index] = weights[index] - delta;
            var minus = Objective(probe, options, scenes);
            amps[index] = Math.Abs(plus - minus) / (2.0 * delta);

            var count = Interlocked.Increment(ref completed);
            if (log is not null && count % MeasurementDimsPerReport == 0)
            {
                // 成本闸：1980 场 episode 是几十秒到几分钟的量级，20 秒没有任何输出会让人以为进程挂了。
                log.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "sigma-scale: {0}/{1} dims measured", count, weights.Length));
            }
        });

        return Build(weights, sigma, delta, scenes, amps);
    }

    /// <summary>
    /// 幅值 → 每维步长（纯函数，测量与测试共用这一条）：`raw = √(m / amp)`（m = **正幅值**的中位数），
    /// amp 为 0 的维压到下限 `1/8`，再除以 raw 的均值、夹进 `[1/8, 8]`。
    ///
    /// **归一化之后的有效均值 ≤ 1**：上限真的顶住时（实测 20 维顶在 8）被夹掉的那部分不会补回来，
    /// 所以缓存里如实记 `scaleMean`（实测 0.877），不宣称"恰好 1"——那会让"总采样预算不变"变成假话。
    /// </summary>
    public static float[] Whiten(IReadOnlyList<double> amplitudes)
    {
        ArgumentNullException.ThrowIfNull(amplitudes);
        if (amplitudes.Count == 0)
            throw new ArgumentException("sigma-scale needs at least one amplitude.", nameof(amplitudes));

        var positives = new List<double>(amplitudes.Count);
        foreach (var amplitude in amplitudes)
        {
            if (!double.IsFinite(amplitude) || amplitude < 0)
                throw new ArgumentOutOfRangeException(nameof(amplitudes), "amplitudes must be finite and non-negative.");
            if (amplitude > AmpEpsilon)
                positives.Add(amplitude);
        }

        // 一个正幅值都没有，说明这份权重在任何一维上都推不动目标：白化无从谈起，直接拒绝，
        // 而不是悄悄返回全 1（那会把"量了个寂寞"伪装成"量过了"）。
        if (positives.Count == 0)
            throw new InvalidOperationException("sigma-scale: every dimension measured zero amplitude.");

        var reference = Percentile(SortedCopy([.. positives]), 0.5);
        var raw = new double[amplitudes.Count];
        for (var index = 0; index < raw.Length; index++)
        {
            // amp == 0 → 下限（压小，理由见类型注释）；其余走平方根白化。
            raw[index] = amplitudes[index] > AmpEpsilon ? Math.Sqrt(reference / amplitudes[index]) : MinScale;
        }

        // 先把原始白化值夹一次，再归一化，最后再夹一次：这一步的均值只在没顶住上限时才是 1，
        // 顶住时略小于 1（见方法注释），调用方要报告就用 `Mean`。
        var scale = new float[raw.Length];
        for (var index = 0; index < scale.Length; index++)
            scale[index] = (float)Math.Clamp(raw[index], MinScale, MaxScale);
        var mean = Mean(scale);
        if (mean > 0)
        {
            for (var index = 0; index < scale.Length; index++)
                scale[index] = (float)Math.Clamp(scale[index] / mean, MinScale, MaxScale);
        }

        return scale;
    }

    /// <summary>一组 scale 的算术均值（报告用；归一化被上限顶住时会小于 1）。</summary>
    public static double Mean(IReadOnlyList<float> scale)
    {
        ArgumentNullException.ThrowIfNull(scale);
        if (scale.Count == 0)
            return 0;
        var sum = 0d;
        foreach (var value in scale)
            sum += value;
        return sum / scale.Count;
    }

    // 幅值 → scale（`Whiten` 的唯一调用点）+ 读数包装。纯函数，测试与测量走同一条归一化。
    private static Reading Build(float[] weights, float sigma, float delta, EpisodeScenario[] scenes, double[] amps)
    {
        var scale = Whiten(amps);
        var amplitudes = new float[amps.Length];
        for (var index = 0; index < amplitudes.Length; index++)
            amplitudes[index] = (float)amps[index];

        return new Reading(HashWeights(weights), sigma, delta, [.. scenes.Select(scene => scene.Name)], amplitudes, scale);
    }

    /// <summary>基因组指纹：10 个 float 的 round-trip 文本（invariant）取 SHA-256 前 16 位。</summary>
    public static string HashWeights(float[] weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        var builder = new StringBuilder(weights.Length * 12);
        foreach (var value in weights)
            builder.Append(value.ToString("R", CultureInfo.InvariantCulture)).Append(',');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..16];
    }

    /// <summary>读缓存。长度不符当场抛；权重指纹不符只在 stderr 提示（配合 `--weights` 换权重的正常用法）。</summary>
    public static Reading Load(string path, float[] weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != SchemaVersion)
            throw new InvalidDataException($"'{path}' is not a sigma-scale v{SchemaVersion} file.");
        var dimensions = root.GetProperty("dimensions").GetInt32();
        if (dimensions != weights.Length)
            throw new InvalidDataException(
                $"'{path}' holds {dimensions} dimensions; the current policy has {weights.Length}.");

        var hash = root.GetProperty("weightsHash").GetString() ?? string.Empty;
        if (!string.Equals(hash, HashWeights(weights), StringComparison.Ordinal))
        {
            Console.Error.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "warning: sigma-scale '{0}' was measured on weights {1}, current weights are {2}; using it anyway.",
                path, hash, HashWeights(weights)));
        }

        var scenes = new List<string>();
        foreach (var element in root.GetProperty("scenes").EnumerateArray())
            scenes.Add(element.GetString() ?? string.Empty);

        var amps = ReadArray(root.GetProperty("amps"), path, "amps");
        var scale = ReadArray(root.GetProperty("scale"), path, "scale");
        // `dimensions` 与数组长度是**两**件事：手改/截断的文件可以声明 10 却又 9 个值，
        // 那样 `EvolutionStrategy` 要到第一次采样才抛，离"这份文件坏了"很远。
        if (amps.Length != dimensions || scale.Length != dimensions)
        {
            throw new InvalidDataException(string.Format(
                CultureInfo.InvariantCulture,
                "'{0}' says {1} dimensions but carries {2} amplitudes and {3} scale entries.",
                path, dimensions, amps.Length, scale.Length));
        }

        for (var index = 0; index < scale.Length; index++)
        {
            if (!float.IsFinite(scale[index]) || scale[index] <= 0f)
                throw new InvalidDataException($"'{path}' scale[{index}] = {scale[index]} must be finite and positive.");
        }

        return new Reading(hash, root.GetProperty("sigma").GetSingle(), root.GetProperty("delta").GetSingle(),
            [.. scenes], amps, scale);
    }

    private static float[] ReadArray(JsonElement element, string path, string name)
    {
        var values = new float[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
            values[index++] = item.GetSingle();
        // `GetArrayLength` 与实际枚举数不符只可能是 JSON 被截断/篡改，宁可当场拒绝也不返回半份。
        if (index != values.Length)
            throw new InvalidDataException($"'{path}' has a malformed '{name}' array.");
        return values;
    }

    /// <summary>原子写：先 `.tmp` 再 `Move`（overwrite），读到半份 JSON 是不可能的。</summary>
    public static void Save(Reading reading, string path)
    {
        // 两个数组同长是 `Load` 的硬前提，写的时候就别留下一个不满足它的文件。
        if (reading.Amps.Length != reading.Scale.Length)
        {
            throw new InvalidOperationException(string.Format(
                CultureInfo.InvariantCulture,
                "refusing to save {0} amplitudes with {1} scale entries.",
                reading.Amps.Length, reading.Scale.Length));
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var staging = path + ".tmp";
        using (var stream = File.Create(staging))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion);
            writer.WriteString("weightsHash", reading.WeightsHash);
            writer.WriteNumber("dimensions", reading.Scale.Length);
            writer.WriteNumber("sigma", reading.Sigma);
            writer.WriteNumber("delta", reading.Delta);
            // 上限顶住之后均值会略小于 1：写下来，读的人不必自己去猜"总预算变了没有"。
            writer.WriteNumber("scaleMean", Mean(reading.Scale));
            writer.WriteStartArray("scenes");
            foreach (var scene in reading.Scenes)
                writer.WriteStringValue(scene);
            writer.WriteEndArray();
            var amplitudes = DistributionOf(reading.Amps);
            writer.WriteNumber("ampMedian", amplitudes.Median);
            writer.WriteNumber("ampP10", amplitudes.P10);
            writer.WriteNumber("ampP90", amplitudes.P90);
            writer.WriteStartArray("amps");
            foreach (var amplitude in reading.Amps)
                writer.WriteNumberValue(amplitude);
            writer.WriteEndArray();
            writer.WriteStartArray("scale");
            foreach (var value in reading.Scale)
                writer.WriteNumberValue(value);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        File.Move(staging, path, overwrite: true);
    }

    /// <summary>报告行（ASCII、invariant）：scale 的均值/中位数/p10/p90，附缓存路径与死维个数。</summary>
    public static string Describe(Reading reading, string path)
    {
        var scale = DistributionOf(reading.Scale);
        var dead = 0;
        foreach (var amplitude in reading.Amps)
        {
            if (!(amplitude > AmpEpsilon))
                dead++;
        }

        return string.Format(CultureInfo.InvariantCulture,
            "sigma-scale: {0} dims, dead={1}, mean={2:0.###}, median={3:0.###}, p10={4:0.###}, p90={5:0.###}, cached={6}",
            reading.Scale.Length, dead, Mean(reading.Scale), scale.Median, scale.P10, scale.P90, path);
    }

    /// <summary>原始幅值的分布（目标单位 / 权重单位）：判断"白化到底动了多少"看这一行，不看 scale。</summary>
    public static string DescribeAmplitudes(Reading reading)
    {
        var amplitudes = DistributionOf(reading.Amps);
        return string.Format(CultureInfo.InvariantCulture,
            "sigma-scale amps: median={0:0.######}, p10={1:0.######}, p90={2:0.######} (objective per weight unit, delta={3:0.#####})",
            amplitudes.Median, amplitudes.P10, amplitudes.P90, reading.Delta);
    }

    /// <summary>scale 的 min/median/max（`EvolutionStrategy.DimensionScale` 的报告口径）。</summary>
    public static (double Min, double Median, double Max) Summarize(IReadOnlyList<float> scale)
    {
        ArgumentNullException.ThrowIfNull(scale);
        if (scale.Count == 0)
            return (0, 0, 0);
        var values = new double[scale.Count];
        for (var index = 0; index < values.Length; index++)
            values[index] = scale[index];
        var sorted = SortedCopy(values);
        return (sorted[0], Percentile(sorted, 0.5), sorted[^1]);
    }

    // 三场固定子集：覆盖"正常循环 / 关爆发 / 禁用技能"三种完全不同的梯度方向，
    // 而不是三份同类木桩。`Selection()[3]` 显式取**固定禁 empyreal-arrow + barrage** 那一场
    // （Selection 的第 4 项是 390 秒的 lindwurm 窗口场：它量的是时间轴相位（P3），且 660 场会被
    // 放大 2.6 倍；敏感度只要方向，不需要最长的那根轴）。
    private static EpisodeScenario[] MeasurementScenes() =>
    [
        EpisodeScenarios.Standard[0],
        EpisodeScenarios.Standard[1],
        EpisodeScenarios.Selection()[3],
    ];

    // 一场目标 = 三场按训练同一套加权/120 秒折算（`EpisodeSuite.Aggregate`，唯一实现）。
    // 每场一个新 policy、同一份权重：与 `EpisodeEvaluation.EvaluateAll` 同一条装配，测量不会另理解一套读数。
    // P4：plan 层开关必须跟着 `EpisodeOptions` 走——`train --plans=on --sigma-scale=auto` 若在这里
    // 建一个默认 `Off` 的 policy，白化量到的是关掉 plan 的策略，梯度方向与训练用的不是同一个。
    private static double Objective(float[] weights, EpisodeOptions episode, EpisodeScenario[] scenes)
    {
        // W1：`--gcd-arbitration` 也必须跟着走，理由同上——否则白化量到的是另一种口径。
        var policy = BardPolicy.Create(weights);
        var results = new EpisodeResult[scenes.Length];
        for (var index = 0; index < scenes.Length; index++)
        {
            results[index] = new BardEpisodeRunner(policy, episode.OpenerPlanKey, episode.PullReady)
                .Run(episode, scenes[index]);
        }

        return EpisodeSuite.Aggregate(scenes, results);
    }

    private static (double Median, double P10, double P90) DistributionOf(IReadOnlyList<float> values)
    {
        var sorted = new double[values.Count];
        for (var index = 0; index < sorted.Length; index++)
            sorted[index] = values[index];
        Array.Sort(sorted);
        return (Percentile(sorted, 0.5), Percentile(sorted, 0.1), Percentile(sorted, 0.9));
    }

    private static double[] SortedCopy(double[] values)
    {
        var copy = (double[])values.Clone();
        Array.Sort(copy);
        return copy;
    }

    // 线性插值分位数（0 ≤ fraction ≤ 1）：纯算术，与平台/文化无关。
    private static double Percentile(double[] sorted, double fraction)
    {
        if (sorted.Length == 0)
            return 0;
        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(sorted.Length - 1, lower + 1);
        var weight = position - lower;
        return (sorted[lower] * (1 - weight)) + (sorted[upper] * weight);
    }
}
