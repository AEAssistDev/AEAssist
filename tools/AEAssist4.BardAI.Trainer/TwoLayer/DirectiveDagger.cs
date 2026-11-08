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
    /// <param name="hold">按**决策次数**持续（&lt;=0 表示不限）。与 <paramref name="holdMs"/> 互斥，后者优先。</param>
    /// <param name="holdMs">
    /// 按**时间**持续（毫秒；0 表示用 <paramref name="hold"/>）。
    ///
    /// <para>
    /// **为什么需要它**：`hold=4` 是 4 次位图查询，而位图每帧每车道各查一次 —— 大约 200 毫秒，
    /// 比一个 GCD 还短。这种窗口里翻转一位几乎改不了任何东西，标签只能学到"这一帧要不要立刻打"，
    /// 学不到"按住等爆发窗"。窗口对齐、DoT 刷新时机、CD 技能的放置全部超出可测范围
    /// （2026-11-08 的实测：Apex 组因此拿不到任何标签，只能单开一条 `ApexHoldMs` 时间探针）。
    /// 时间探针把翻转持续到一个 GCD 以上，ΔR 与窗口项才看得见这些决策的后果。
    /// </para>
    /// </param>
    public static DirectiveRoundReading RunRound(
        FflogsReferenceSequence parse,
        string set,
        DirectiveNet net,
        List<DirectiveSample> samples,
        int probes,
        int hold,
        int holdMs,
        double minDelta,
        int round = 1)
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
        var baseWindowOgcd = baseReading.BurstWindowOgcds;
        if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_COVERAGE") == "1")
            Console.Error.WriteLine(
                $"[coverage] set={set} rank={parse.Rank} windowGcds={baseReading.BurstWindowGcds} windowOgcds={baseReading.BurstWindowOgcds} shortfall={baseReading.BurstWindowShortfall} windows={baseReading.BurstWindowCount} dotUptime={baseReading.DotUptime:0.####} align={baseReading.OwnBuffAlignShare:0.####} freeIdle={baseReading.FreeIdleCasts:0.###} alignedIdle={baseReading.AlignedIdleCasts:0.###} idle={baseReading.CdIdleCasts:0.###} ratio={baseRatio:0.####}");
        var baseDot = baseReading.DotUptime;
        var baseIdle = baseReading.CdIdleCasts;
        var baseAlign = baseReading.OwnBuffAlignShare;
        var baseFreeIdle = baseReading.FreeIdleCasts;
        var baseAlignedIdle = baseReading.AlignedIdleCasts;
        var baseShortfall = baseReading.BurstWindowShortfall;
        var baseWindows = baseReading.BurstWindowCount;
        var snapshots = baseProvider.Record!;
        var picked = PickSnapshots(snapshots, probes, round);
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
                PatchHold = holdMs > 0 ? 0 : hold,
                PatchUntilMs = holdMs > 0 ? snapshot.NowMs + holdMs : 0,
            };
            var reading = TwoLayerReplicaRunner.Run(parse, set, provider.For);
            if (double.IsNaN(reading.Ratio))
            {
                results[index] = (true, null);
                return;
            }

            var delta = CompositeDelta(reading, baseRatio, baseWindow, baseWindowOgcd, baseShortfall, baseWindows, baseDot, baseIdle, baseAlign, baseFreeIdle, baseAlignedIdle);
            if (Math.Abs(delta) <= minDelta)
            {
                // 无增益的刷新：DoT 还很新（两条都在 FreshDotFraction 以上）时，开刷新位没有收益，
                // 标签应为"不刷新"（负例）。这是 DotRefresh 组唯一的负样本来源，权重很小，只做平手裁决。
                if (group == BardDirectiveGroup.DotRefresh && !current && IsFreshDot(snapshot.Features))
                    results[index] = (true, new DirectiveSample(
                        snapshot.Lane, group, false, FreshTieWeight, snapshot.NowMs, snapshot.Features));
                else if (BardDirectiveGroups.IsSong(group))
                    // 歌切换的 ΔR 几乎为零（收益在后续覆盖上），所以正常的 ΔR 标签永远产不出 Song 样本。
                    // 平手时用空转项的符号判：切歌让 CD 技能空转变少 ⇒ 开（正例），变多 ⇒ 关（负例）。
                    // 注意 Song 也是 Fire 组，必须排在通用 Fire 负例分支之前，否则会被遮蔽。
                    results[index] = (true, SongTieSample(snapshot, group, current, reading, baseIdle));
                else if (!current && BardDirectiveGroups.ModeOf(group) == BardDirectiveMode.Fire)
                    // 其余 Fire 组（点亮即抢先打）：开了也没有 ΔR、窗口、DoT、空转的任何变化 ⇒ 不该开（负例）。
                    // 与 DotRefresh 的平手负例同一条规则；这是这些组唯一的负样本来源，否则它们会全是正例。
                    results[index] = (true, new DirectiveSample(
                        snapshot.Lane, group, false, FreshTieWeight, snapshot.NowMs, snapshot.Features));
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

            var delta = CompositeDelta(reading, baseRatio, baseWindow, baseWindowOgcd, baseShortfall, baseWindows, baseDot, baseIdle, baseAlign, baseFreeIdle, baseAlignedIdle);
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

    /// <summary>粗空转项（秒 × 技能）的权重：只保留一点，精确口径已由下面两项接管。</summary>
    private const double IdleWeight = 0.005;

    /// <summary>
    /// own-buff-align-share 项的权重：猛者窗内的高威力 GCD 威力占比每升 1 个百分点，等价于 R 上涨 0.0015。
    /// 校准依据：参考 0.73–0.77，我们在 0.10–0.57 之间；把 0.5 的差距写成 0.075 个 R，才压得过"攒着不交"的即时收益。
    /// </summary>
    private const double AlignWeight = 0.15;

    /// <summary>KPI 精确口径的空转项权重：对齐组每丢掉一次施放 = R 下降 0.02，自由组 = 0.02（门槛里两者同为 per-action 判红项）。</summary>
    private const double LossIdleWeight = 0.02;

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

    /// <summary>窗内 oGCD 覆盖项的权重：每多一发覆盖，等价于 R 上涨 0.002（KPI 口径 buff-covered-ogcds 的训练代理）。</summary>
    private const double OgcdCoverWeight = 0.002;

    /// <summary>
    /// 窗内动作短缺项的权重：每少打一件契约动作，等价于 R 下降 0.02。
    /// 校准依据：参考侧短缺 1.6–5.05 件，我们在 13–20 件；这是当前最大的 KPI 缺口，
    /// 0.002 的覆盖率权重压不住"把资源花在窗外"的即时收益，所以单列一项按件计。
    /// </summary>
    private const double ShortfallWeight = 0.02;

    /// <summary>
    /// 爆发窗个数的权重：每多开出一个三件齐开的窗，等价于 R 上涨 0.05。
    /// 这一项专门抵消「少开窗 → 期望动作变少 → 短缺自然变小」的捷径：一窗按契约有 9 项期望，
    /// 少开一窗等于把 9 项期望直接删掉，比按件扣分更便宜，所以必须同时给窗本身记功。
    /// </summary>
    private const double WindowCountWeight = 0.05;

    /// <summary>训练标签的复合增益 = ΔR + 窗内覆盖项 + DoT 项 + own-buff-align-share 项 − 空转项。R 的口径不变，其余四项把 KPI 判红的东西直接写进标签。</summary>
    private static double CompositeDelta(
        TwoLayerReplicaReading reading,
        double baseRatio,
        int baseWindow,
        int baseWindowOgcd,
        int baseShortfall,
        int baseWindows,
        double baseDot,
        double baseIdle,
        double baseAlign,
        double baseFreeIdle,
        double baseAlignedIdle) =>
        (reading.Ratio - baseRatio)
        + WindowWeight * (reading.BurstWindowGcds - baseWindow)
        + OgcdCoverWeight * (reading.BurstWindowOgcds - baseWindowOgcd)
        - ShortfallWeight * (reading.BurstWindowShortfall - baseShortfall)
        + WindowCountWeight * (reading.BurstWindowCount - baseWindows)
        + DotWeight * (reading.DotUptime - baseDot)
        + AlignWeight * (reading.OwnBuffAlignShare - baseAlign)
        - IdleWeight * (reading.CdIdleCasts - baseIdle)
        - LossIdleWeight * (reading.FreeIdleCasts - baseFreeIdle)
        - LossIdleWeight * (reading.AlignedIdleCasts - baseAlignedIdle);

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

    /// <summary>猛者剩余时间的特征下标（尺度 20 秒），用来从快照流里认出爆发窗的起点。</summary>
    private const int RagingRemainingIndex = 25;

    /// <summary>窗口起点前后要采的偏移（毫秒）：窗口前 15 秒到窗口内 10 秒，是"按住资源"唯一能兑现的那段。</summary>
    private static readonly long[] WindowProbeOffsets = [-15_000, -8_000, -2_000, 3_000, 10_000];

    /// <summary>
    /// 采样决策点：一半预算给爆发窗附近，一半仍走均匀 stride。
    /// 均匀抽样几乎落不到窗口前后，而"按住资源等窗"的收益只在窗前后十几秒内兑现，
    /// 于是窗口类决策（burst-window-actions / own-buff-align-share）拿不到标签。
    ///
    /// <para>
    /// **窗口探针要轮转**：一场 150 秒的参考只有 3–4 个爆发窗，而"窗前后"的预算只有
    /// `probes / 2`（默认 8 探针 = 4 发）。按窗口顺序从第一个开始取，4 发全部落在**第一个窗**的
    /// 四个偏移上，第二、三、四个窗一个标签都没有——训练于是只学会"开场那次要攒资源"，
    /// 而这正是 `burst-window-actions` 在 lindwurm 读到 7 的来源（4 个窗里 3 个没攒）。
    /// 现在把（窗口 × 偏移）摊平，按轮次平移起点：第 r 轮从第 `(r−1) × 窗口预算` 个组合开始取，
    /// 几轮下来每个窗、每个偏移都被采到，且同一轮的样本仍可逐位复现（无随机数）。
    /// </para>
    /// </summary>
    private static List<DirectiveSnapshot> PickSnapshots(List<DirectiveSnapshot> snapshots, int probes, int round)
    {
        if (probes >= snapshots.Count)
            return snapshots;
        if (probes <= 0)
            return [];

        var picked = new List<DirectiveSnapshot>(probes);
        var windowPicks = probes / 2;
        if (windowPicks > 0)
        {
            var windowStarts = FindBurstWindowStarts(snapshots);
            var pairs = new List<(long StartMs, long Offset)>(windowStarts.Count * WindowProbeOffsets.Length);
            for (var index = 0; index < windowStarts.Count; index++)
            {
                for (var offset = 0; offset < WindowProbeOffsets.Length; offset++)
                    pairs.Add((windowStarts[index], WindowProbeOffsets[offset]));
            }

            if (pairs.Count > 0)
            {
                var start = (int)(((long)Math.Max(0, round - 1) * windowPicks) % pairs.Count);
                for (var step = 0; step < pairs.Count && picked.Count < windowPicks; step++)
                {
                    var (startMs, offsetMs) = pairs[(start + step) % pairs.Count];
                    var snapshot = NearestSnapshot(snapshots, startMs + offsetMs);
                    if (snapshot is not null && !picked.Contains(snapshot))
                        picked.Add(snapshot);
                }
            }
        }

        var remaining = probes - picked.Count;
        if (remaining > 0)
        {
            var stride = (double)snapshots.Count / remaining;
            for (var index = 0; index < remaining; index++)
            {
                var snapshot = snapshots[(int)(index * stride)];
                if (!picked.Contains(snapshot))
                    picked.Add(snapshot);
            }
        }

        // 去重后可能不足预算（同一决策点被两条路径选中），用均匀 stride 补齐。
        var fill = probes - picked.Count;
        for (var index = 0; index < snapshots.Count && fill > 0; index++)
        {
            var snapshot = snapshots[(int)(index * (double)snapshots.Count / probes)];
            if (picked.Contains(snapshot))
                continue;
            picked.Add(snapshot);
            fill--;
        }

        return picked;
    }

    /// <summary>从快照流里按猛者剩余时间 0 → 正 的跳变认出每次爆发窗的起点（毫秒）。</summary>
    private static List<long> FindBurstWindowStarts(List<DirectiveSnapshot> snapshots)
    {
        var starts = new List<long>();
        var wasActive = false;
        foreach (var snapshot in snapshots)
        {
            var active = snapshot.Features[RagingRemainingIndex] > 0f;
            if (active && !wasActive)
                starts.Add(snapshot.NowMs);
            wasActive = active;
        }

        return starts;
    }

    /// <summary>按时间就近取一个快照（快照流按 NowMs 单调）。</summary>
    private static DirectiveSnapshot? NearestSnapshot(List<DirectiveSnapshot> snapshots, long targetMs)
    {
        var low = 0;
        var high = snapshots.Count - 1;
        if (high < 0)
            return null;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (snapshots[mid].NowMs < targetMs)
                low = mid + 1;
            else
                high = mid;
        }

        var candidate = snapshots[low];
        if (low > 0 && Math.Abs(snapshots[low - 1].NowMs - targetMs) <= Math.Abs(candidate.NowMs - targetMs))
            candidate = snapshots[low - 1];
        return candidate;
    }
}

/// <summary>
/// <see cref="BardDirective.BitCount"/> 个逻辑回归头的加权交叉熵训练（固定顺序 + 固定伪随机置换，保证同输入同权重）。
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


