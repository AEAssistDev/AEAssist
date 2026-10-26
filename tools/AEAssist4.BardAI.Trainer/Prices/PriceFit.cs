using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一个被采样到、且至少有一个特征可扰动的决策帧。</summary>
internal sealed record PriceStateSample(
    string Fight,
    long FrameMs,
    PriceFrameState State,
    bool Holdout);

/// <summary>
/// 一条**配对样本**：`y = Q(+ε) − Q(−ε)`、`A = Δx`（`brd-prices-v1` 的口径，**不除 2ε**）。
/// `Feature` 指出这一行落在哪一列；其余列为 0（v1 逐特征回归）。
/// </summary>
internal sealed record PricePairedSample(
    string Fight,
    long FrameMs,
    PriceFeature Feature,
    double DeltaValue,
    double DeltaFeature,
    bool Holdout);

/// <summary>逐特征的拟合读数。`Estimate` 为 null = 该特征没有任何训练行（未拟合，不写 0）。</summary>
internal sealed record PriceFeatureFit(
    PriceFeature Feature,
    string Key,
    double? Estimate,
    double Unconstrained,
    double StandardError,
    double ConfidenceLow,
    double ConfidenceHigh,
    int TrainRows,
    int HoldoutRows,
    double SumSquares,
    double RmseTrain,
    double RmseHoldout,
    double MeanDeltaValue);

/// <summary>D3 的拟合产物（纯值）：系数、逐特征读数与整体残差。落盘在 <see cref="PriceCommand"/>。</summary>
internal sealed record PriceFitResult(
    IReadOnlyList<PriceFeatureFit> Features,
    IReadOnlyList<PricePairedSample> Samples,
    IReadOnlyList<PriceStateSample> States,
    int Episodes,
    int FightCount,
    double R2,
    double RmseTrain,
    double RmseHoldout,
    double MeanDeltaValue)
{
    /// <summary>五个系数；任何一项未拟合 → 抛（B5/`Prices.g.cs` 拒绝出包）。</summary>
    internal double[] RequireCoefficients()
    {
        var values = new double[Features.Count];
        for (var index = 0; index < Features.Count; index++)
        {
            values[index] = Features[index].Estimate
                            ?? throw new InvalidDataException(
                                $"price '{Features[index].Key}' is unfitted (no training rows); refusing to ship it.");
        }

        return values;
    }
}

/// <summary>
/// D3 的**配对扰动采样 + NNLS 拟合**（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` §D3）。
///
/// 每个样本是同一状态下的两次完整续跑（生产策略跑到战斗结束），只把一个特征 ±1 个单位；
/// 续跑本身复用 `CeilingHarness` 的装配（`BardPolicy` + `PolicyRotationHost` + `BardEpisodeRunner`），
/// 不另写世界驱动。扰动/观测接缝见 <see cref="PriceEpisodePlan"/>。
///
/// **三条自检**（与 D0 的空值自检同一口径）：
/// <list type="number">
/// <item>带观测帧的基线必须与裸基线**逐位相同**（`RequireSameRun`）——接缝不制造增益；</item>
/// <item>GCD 的 + 臂就是生产续跑，`Q(+1 GCD)` 必须等于基线（同一条自检）；</item>
/// <item>`Δx` 从**两侧观测到的状态**算，不从公式推——扰动被钳位/没落地时 A 如实变小，不用 2ε 冒充。</item>
/// </list>
/// 采样是确定性的：决策点按 `AtMs` 升序，取每 `stride` 个、每场再截到 `maxStates`；
/// 同输入两跑逐位相同（无随机数、无墙钟、并行只影响顺序不影响结果）。
/// </summary>
internal static class PriceSampler
{
    /// <summary>训练 / 留出的状态划分步长：每 5 个采样状态取 1 个留出（下标 0 起算）。</summary>
    internal const int DefaultHoldoutEvery = 5;

    /// <summary>一条 DoT 的扰动步长（毫秒）。</summary>
    private const long DotStepMs = 3_000L;

    /// <summary>窗口的扰动步长（毫秒）。</summary>
    private const int WindowStepMs = 3_000;

    /// <summary>
    /// 采样 + 拟合。返回的 `States` / `Samples` 顺序 = (fight, frame, feature) 的确定性顺序。
    /// </summary>
    internal static PriceFitResult Fit(
        IReadOnlyList<CeilingFight> fights,
        EpisodeOptions episode,
        float[] weights,
        int workers,
        int stride,
        int maxStates,
        int holdoutEvery)
    {
        ArgumentNullException.ThrowIfNull(fights);
        ArgumentNullException.ThrowIfNull(weights);
        if (fights.Count == 0)
            throw new ArgumentException("At least one fight is needed for price fitting.", nameof(fights));
        if (workers < 1)
            throw new ArgumentOutOfRangeException(nameof(workers), workers, "--workers must be at least 1.");
        if (stride < 1)
            throw new ArgumentOutOfRangeException(nameof(stride), stride, "--price-stride must be at least 1.");
        if (maxStates < 1)
            throw new ArgumentOutOfRangeException(nameof(maxStates), maxStates, "--price-max-states must be at least 1.");
        if (holdoutEvery < 2)
            throw new ArgumentOutOfRangeException(nameof(holdoutEvery), holdoutEvery, "--holdout-every must be at least 2.");

        var states = new List<PriceStateSample>(maxStates * fights.Count);
        var work = new List<PriceWork>();
        var episodes = 0;

        foreach (var fight in fights)
        {
            // ① 裸基线 + 候选观测面 → 决策点（与 D0 完全相同的那两跑）。
            var snapshots = new List<GcdCandidateSnapshot>(512);
            var baseline = CeilingHarness.RunBaseline(fight, episode, weights, snapshots.Add);
            var (decisions, _) = CeilingHarness.CollectDecisions(baseline, snapshots, limit: null);
            if (decisions.Count == 0)
                continue;

            var sampled = SampleIndices(decisions.Count, stride, maxStates);
            var probeFrames = new List<long>(sampled.Count);
            foreach (var index in sampled)
                probeFrames.Add(decisions[index].AtMs);

            // ② 带观测帧的基线：必须与裸基线逐位相同（接缝自检），否则这一场的状态快照不属于同一条 episode。
            var probePlan = new PriceEpisodePlan(null, probeFrames);
            var probed = CeilingHarness.RunBaseline(fight, episode, weights, null, pricePlan: probePlan);
            RequireSameRun(fight, baseline, probed);
            // 观测本身不扰动世界：两个读数必须等于裸基线的目标（这条与 `CeilingHarness.RequireSameRun`
            // 同一个语义，换成这里的可比较量）。
            if (probed.ObjectiveValue != baseline.ObjectiveValue
                || probed.ExpectedDamage != baseline.ExpectedDamage
                || probed.PartyBuffDamage != baseline.PartyBuffDamage
                || probed.GcdSubmissions != baseline.GcdSubmissions
                || !probed.Trace.SequenceEqual(baseline.Trace))
            {
                throw new InvalidDataException(
                    $"fight '{fight.Name}': the price probe baseline is not bit-identical to the plain baseline; "
                    + "the paired samples would come from another episode.");
            }

            var holdoutCounter = 0;
            foreach (var decisionIndex in sampled)
            {
                var decision = decisions[decisionIndex];
                if (!probePlan.Observed.TryGetValue(decision.AtMs, out var state))
                {
                    throw new InvalidDataException(
                        $"fight '{fight.Name}': no state snapshot at {decision.AtMs}ms; the probe frame was skipped.");
                }

                var sampleIndex = states.Count;
                var holdout = holdoutCounter % holdoutEvery == 0;
                holdoutCounter++;
                states.Add(new PriceStateSample(fight.Name, decision.AtMs, state, holdout));

                foreach (var feature in Enum.GetValues<PriceFeature>())
                {
                    if (!IsEligible(feature, in state))
                        continue;
                    work.Add(new PriceWork(fight, episode, weights, sampleIndex, feature, decision.AtMs, state,
                        holdout, baseline.ObjectiveValue, baseline.GcdSubmissions));
                }
            }
        }

        // ③ 每个 (状态, 特征) 两条续跑（GCD 只有 −1 一条：+1 就是生产续跑本身）。
        var rows = new PricePairedSample?[work.Count];
        Parallel.For(
            0,
            work.Count,
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            index => rows[index] = RunPair(work[index]));

        var samples = new List<PricePairedSample>(rows.Length);
        foreach (var row in rows)
            if (row is not null)
                samples.Add(row);

        episodes = work.Sum(static item => item.Feature == PriceFeature.Gcd ? 1 : 2);
        var fits = FitFeatures(samples);
        var (r2, rmseTrain, rmseHoldout, meanY) = Overall(samples, fits);
        return new PriceFitResult(fits, samples, states, episodes, fights.Count, r2, rmseTrain, rmseHoldout, meanY);
    }

    // 决策点抽样：从 0 起每 `stride` 个取一个，最多 `maxStates` 个（确定性；不随机、不按读数选）。
    private static List<int> SampleIndices(int decisionCount, int stride, int maxStates)
    {
        var indices = new List<int>(Math.Min(maxStates, decisionCount));
        for (var index = 0; index < decisionCount && indices.Count < maxStates; index += stride)
            indices.Add(index);
        return indices;
    }

    // 单个 (状态, 特征) 的配对。返回 null = 实际 Δx 为 0（扰动没落地），这一行没有信息，不补 0。
    private static PricePairedSample? RunPair(in PriceWork work)
    {
        var feature = work.Feature;
        var perturbation = feature == PriceFeature.Gcd
            ? new PricePerturbation(work.FrameMs, feature, -1)
            : new PricePerturbation(work.FrameMs, feature, +1);

        // + 侧：GCD 用生产续跑本身；其它特征跑 +1。
        double plusObjective;
        PriceFrameState plusState;
        if (feature == PriceFeature.Gcd)
        {
            plusObjective = work.BaselineObjective;
            plusState = work.State;
        }
        else
        {
            var plusPlan = new PriceEpisodePlan([perturbation], [work.FrameMs]);
            var plus = CeilingHarness.RunForced(
                work.Fight, work.Episode, work.Weights, new ForcedDecisionPlan([]),
                pricePlan: plusPlan);
            plusObjective = plus.ObjectiveValue;
            plusState = plusPlan.Observed.TryGetValue(work.FrameMs, out var observed)
                ? observed
                : throw new InvalidDataException(
                    $"fight '{work.Fight.Name}': the + arm never probed {work.FrameMs}ms.");
        }

        // − 侧：跑 −1。
        var minusPerturbation = new PricePerturbation(work.FrameMs, feature, -1);
        var minusPlan = new PriceEpisodePlan([minusPerturbation], [work.FrameMs]);
        var minus = CeilingHarness.RunForced(
            work.Fight, work.Episode, work.Weights, new ForcedDecisionPlan([]), pricePlan: minusPlan);
        if (!minusPlan.Observed.TryGetValue(work.FrameMs, out var minusState))
        {
            throw new InvalidDataException(
                $"fight '{work.Fight.Name}': the - arm never probed {work.FrameMs}ms.");
        }

        var deltaValue = plusObjective - minus.ObjectiveValue;
        var deltaFeature = feature switch
        {
            PriceFeature.SoulVoice => plusState.SoulVoice - minusState.SoulVoice,
            PriceFeature.Repertoire => plusState.Repertoire - minusState.Repertoire,
            PriceFeature.DotRemaining => DotDelta(plusState, minusState),
            PriceFeature.WindowSecond => plusState.WindowSeconds - minusState.WindowSeconds,
            PriceFeature.Gcd => work.BaselineGcdSubmissions - minus.GcdSubmissions,
            _ => throw new ArgumentOutOfRangeException(nameof(work), feature, "unknown price feature"),
        };

        if (deltaFeature == 0d)
            return null;

        return new PricePairedSample(
            work.Fight.Name, work.FrameMs, feature, deltaValue, deltaFeature, work.Holdout);
    }

    private static double DotDelta(in PriceFrameState plus, in PriceFrameState minus)
    {
        var causticScale = BardDotValuation.CausticTickPotency / BardPrices.StandardDotTickPotency;
        var stormScale = BardDotValuation.StormTickPotency / BardPrices.StandardDotTickPotency;
        var caustic = (SumRemaining(plus, BardStatusIds.CausticBite)
                       - SumRemaining(minus, BardStatusIds.CausticBite)) / (double)DotStepMs;
        var storm = (SumRemaining(plus, BardStatusIds.Stormbite)
                     - SumRemaining(minus, BardStatusIds.Stormbite)) / (double)DotStepMs;
        return (caustic * causticScale) + (storm * stormScale);
    }

    private static long SumRemaining(in PriceFrameState state, uint statusId)
    {
        var total = 0L;
        foreach (var dot in state.Dots)
            if (dot.StatusId == statusId)
                total += dot.RemainingMs;
        return total;
    }

    // 资格只看基线状态：两侧都能落在合法区间里才采。DoT 的 ±3 s 要求剩余在 [3 000, 42 000]。
    private static bool IsEligible(PriceFeature feature, in PriceFrameState state) => feature switch
    {
        PriceFeature.SoulVoice => state.SoulVoice is >= 1 and < 100,
        PriceFeature.Repertoire => state.MaxRepertoire >= 2
                                   && state.Repertoire >= 1
                                   && state.Repertoire < state.MaxRepertoire,
        PriceFeature.DotRemaining => HasPerturbableDot(in state),
        PriceFeature.WindowSecond => true,
        PriceFeature.Gcd => true,
        _ => false,
    };

    private static bool HasPerturbableDot(in PriceFrameState state)
    {
        foreach (var dot in state.Dots)
        {
            if (dot.RemainingMs >= DotStepMs && dot.RemainingMs <= BardRollout.DotDurationMs - DotStepMs)
                return true;
        }

        return false;
    }

    // 逐特征 NNLS（v1 每行只有一列非零，A 是五个对角块；这里照一般形式解，不额外假设跨特征信息）。
    private static IReadOnlyList<PriceFeatureFit> FitFeatures(IReadOnlyList<PricePairedSample> samples)
    {
        var features = Enum.GetValues<PriceFeature>();
        var fits = new List<PriceFeatureFit>(features.Length);
        foreach (var feature in features)
        {
            var trainRows = samples.Where(row => row.Feature == feature && !row.Holdout).ToArray();
            var holdoutRows = samples.Where(row => row.Feature == feature && row.Holdout).ToArray();
            var key = KeyOf(feature);
            if (trainRows.Length == 0)
            {
                fits.Add(new PriceFeatureFit(feature, key, null, 0d, 0d, 0d, 0d, 0, holdoutRows.Length,
                    0d, double.NaN, double.NaN, double.NaN));
                continue;
            }

            var design = new double[trainRows.Length][];
            var target = new double[trainRows.Length];
            var sumSquares = 0d;
            var sumCross = 0d;
            var sumTarget = 0d;
            for (var index = 0; index < trainRows.Length; index++)
            {
                var row = trainRows[index];
                design[index] = new double[features.Length];
                design[index][(int)feature] = row.DeltaFeature;
                target[index] = row.DeltaValue;
                sumSquares += row.DeltaFeature * row.DeltaFeature;
                sumCross += row.DeltaFeature * row.DeltaValue;
                sumTarget += row.DeltaValue;
            }

            var coefficients = Nnls.Solve(design, target, features.Length);
            var estimate = coefficients[(int)feature];
            var unconstrained = sumSquares > 0d ? sumCross / sumSquares : 0d;
            var meanTarget = sumTarget / trainRows.Length;
            var ssr = 0d;
            for (var index = 0; index < trainRows.Length; index++)
            {
                var residual = target[index] - (estimate * design[index][(int)feature]);
                ssr += residual * residual;
            }

            var degrees = Math.Max(1, trainRows.Length - 1);
            var standardError = sumSquares > 0d ? Math.Sqrt(ssr / degrees / sumSquares) : 0d;
            var holdoutRmse = Rmse(holdoutRows, estimate);
            fits.Add(new PriceFeatureFit(
                feature, key, estimate, unconstrained, standardError,
                estimate - (1.96d * standardError), estimate + (1.96d * standardError),
                trainRows.Length, holdoutRows.Length, sumSquares,
                Math.Sqrt(ssr / trainRows.Length), holdoutRmse, meanTarget));
        }

        return fits;
    }

    private static double Rmse(IReadOnlyList<PricePairedSample> rows, double coefficient)
    {
        if (rows.Count == 0)
            return double.NaN;
        var sum = 0d;
        foreach (var row in rows)
        {
            var residual = row.DeltaValue - (coefficient * row.DeltaFeature);
            sum += residual * residual;
        }

        return Math.Sqrt(sum / rows.Count);
    }

    private static (double R2, double RmseTrain, double RmseHoldout, double MeanTarget) Overall(
        IReadOnlyList<PricePairedSample> samples, IReadOnlyList<PriceFeatureFit> fits)
    {
        var coefficientOf = new Dictionary<PriceFeature, double>();
        foreach (var fit in fits)
            coefficientOf[fit.Feature] = fit.Estimate ?? 0d;

        var train = samples.Where(static row => !row.Holdout).ToArray();
        var holdout = samples.Where(static row => row.Holdout).ToArray();
        var mean = train.Length == 0 ? 0d : train.Average(static row => row.DeltaValue);
        var sse = 0d;
        var sst = 0d;
        foreach (var row in train)
        {
            var predicted = coefficientOf[row.Feature] * row.DeltaFeature;
            var residual = row.DeltaValue - predicted;
            sse += residual * residual;
            var centered = row.DeltaValue - mean;
            sst += centered * centered;
        }

        var rmseHoldout = holdout.Length == 0
            ? double.NaN
            : Math.Sqrt(holdout.Average(row =>
            {
                var residual = row.DeltaValue - (coefficientOf[row.Feature] * row.DeltaFeature);
                return residual * residual;
            }));
        return (
            sst > 0d ? 1d - (sse / sst) : double.NaN,
            train.Length == 0 ? double.NaN : Math.Sqrt(sse / train.Length),
            rmseHoldout,
            mean);
    }

    private static string KeyOf(PriceFeature feature) => feature switch
    {
        PriceFeature.SoulVoice => "soulVoicePoint",
        PriceFeature.Repertoire => "repertoireStack",
        PriceFeature.DotRemaining => "dotThreeSecondRemaining",
        PriceFeature.WindowSecond => "windowSecond",
        PriceFeature.Gcd => "gcdOpportunity",
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "unknown price feature"),
    };

    // 观测帧基线必须与裸基线逐位相同（与 `CeilingHarness.RequireSameRun` 同义；门在读数上，不在注释里）。
    private static void RequireSameRun(CeilingFight fight, EpisodeResult plain, EpisodeResult probed)
    {
        if (plain.ObjectiveValue == probed.ObjectiveValue
            && plain.ExpectedDamage == probed.ExpectedDamage
            && plain.PartyBuffDamage == probed.PartyBuffDamage
            && plain.GcdSubmissions == probed.GcdSubmissions
            && plain.Trace.SequenceEqual(probed.Trace))
        {
            return;
        }

        throw new InvalidDataException(
            $"fight '{fight.Name}': the price probe baseline is not bit-identical to the plain baseline; "
            + "the paired samples would belong to another episode.");
    }

    private readonly record struct PriceWork(
        CeilingFight Fight,
        EpisodeOptions Episode,
        float[] Weights,
        int StateIndex,
        PriceFeature Feature,
        long FrameMs,
        PriceFrameState State,
        bool Holdout,
        double BaselineObjective,
        int BaselineGcdSubmissions);
}
