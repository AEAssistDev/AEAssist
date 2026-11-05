using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval leaf-log`（训练方案 P3）：**把叶子查询记下来**，供残差模型训练。
///
/// <para>
/// 每个决策点记一条：特征行、该状态的**闭式估值**（生产口径）、以及从该状态按生产策略
/// 走到视界的 **ledger 回报**。残差 = 后者减前者，只学这个差额。
/// </para>
/// <para>
/// 为什么用"生产策略续跑"而不是教师：教师在这台机器上永远撞预算（`eval siblings` 记录过
/// <c>OptimalityProven=false</c>），它的标签是"更差的策略"，而残差要回答的是"闭式错在哪"，
/// 必须以**真实会走的那条路**为准。实测续跑是可复现的下界，用来当标签是诚实的。
/// </para>
/// <para>
/// **DAgger 的第 k 轮就是这里带 `--model=`**：采样轨迹改用第 k−1 轮的模型驱动
/// （`PlanGreedyRollout` 的比较器换成模型的 `EstimateReturnToGo`），于是第 k 轮采到的是
/// "上一轮策略真正会走到的那些局面"。不带模型就是 k = 0：纯闭式策略的分布。
/// 标签口径**不随轮次变**——`closedForm` 永远是纯闭式的数，否则每轮的分母都在动，
/// 四轮之间的残差就没法互相比。
/// </para>
/// <para>
/// 输出一行一条 JSONL：<c>{features, closedForm, scale, measured, episodeKey, atMs, horizonMs}</c>。
/// 不发散成一个大对象是为了能边采边追加——P3 要跑 4 轮 DAgger，每轮都是几万条。
/// </para>
/// </summary>
internal static class LeafLogCommand
{
    /// <summary>内核终点的默认值（与 `eval siblings` / `eval reconcile` / `eval deviants` 同一档）。</summary>
    private const long KernelHorizonMs = 60_000;

    /// <summary>续跑与估值的默认视界（= 模型自己看到的那个视界）。</summary>
    private const long DefaultHorizonMs = 45_000;

    /// <summary>每条轨迹最多采多少个决策点。</summary>
    private const int DefaultPoints = 40;

    /// <summary>种子起点（与 `eval e2e` / `eval ratio` 同一档训练分区）。</summary>
    private const int DefaultFirstSeed = 10_000;

    /// <summary>种子的默认个数。</summary>
    private const int DefaultSeeds = 4;

    /// <summary>续跑的步数硬上限（只防死循环；真正的终点是视界）。</summary>
    private const int MaxRolloutSteps = 64;

    /// <summary>
    /// 叶子视界 = 生产估值器被问到的跨度（<see cref="PlanFeatures.LookAheadMs"/>）。
    ///
    /// <para>
    /// 它是**生产常数**，不是命令行给的 --horizon：模型在战斗里永远被问"从现在起 37 500 ms
    /// 值多少"（`BardPlannerBridge.EventHorizonMs`），训练标签必须回答同一个问题。
    /// </para>
    /// </summary>
    private const long LeafHorizonMs = PlanFeatures.LookAheadMs;

    internal static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var horizonMs = options.SiblingHorizonMs > 0 ? options.SiblingHorizonMs : DefaultHorizonMs;
        var firstSeed = options.SeedFrom ?? DefaultFirstSeed;
        var lastSeed = options.SeedTo ?? (firstSeed + DefaultSeeds);
        var pointsPerTrajectory = options.DeviantPoints > 0 ? options.DeviantPoints : DefaultPoints;
        if (lastSeed <= firstSeed)
            throw new ArgumentException("--seeds must describe a non-empty range (from < to).");

        // **采样器 = 第 k−1 轮的策略**。不给 `--model` 就是 k = 0（纯闭式）。
        LoadedPlanModel? sampler = null;
        if (options.ModelPath is { } modelPath)
        {
            if (!File.Exists(modelPath))
                throw new InvalidDataException($"model bundle not found: {modelPath}");

            var bundle = PlanModelBundleSerializer.LoadFile(modelPath);
            var probe = BardFixture.CreateKernel(KernelHorizonMs);
            var environment = PlanModelIdentity.Environment(probe.CreateStart());
            var verdict = PlanModelBundleLoader.Inspect(bundle, in environment);
            if (!verdict.IsAccepted)
            {
                throw new InvalidDataException(
                    $"the sampler bundle cannot be loaded in this build ({verdict.Rejection}: {verdict.Detail}); "
                    + "sampling with a model production would refuse yields a distribution nothing can be trained on");
            }

            sampler = PlanModelBundleLoader.Load(bundle, in environment);
        }

        var output = options.OutputPath ?? Path.Combine("artifacts", "planner", "leaf-log.jsonl");
        var directory = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(directory);

        var written = 0;
        var discarded = 0;
        var trajectories = 0;
        var lowestLift = float.PositiveInfinity;
        var highestLift = float.NegativeInfinity;
        long tierCalls = 0, tierTerminal = 0, tierModelled = 0, tierClosedForm = 0, tierRejected = 0;

        using (var writer = new StreamWriter(output, append: false))
        {
            writer.WriteLine("# plan-leaf-log v1 horizonMs=" + horizonMs.ToString(CultureInfo.InvariantCulture));

            foreach (var fixture in new[] { "cold", "engaged" })
            {
                for (var seed = firstSeed; seed < lastSeed; seed++)
                {
                    trajectories++;
                    var collected = Measure(
                        fixture, (ulong)seed, horizonMs, pointsPerTrajectory, sampler,
                        out var dropped, out var liftLow, out var liftHigh, out var tiers);
                    tierCalls += tiers.Calls;
                    tierTerminal += tiers.Terminal;
                    tierModelled += tiers.Modelled;
                    tierClosedForm += tiers.ClosedForm;
                    tierRejected += tiers.Rejected;
                    if (!float.IsNaN(liftLow))
                    {
                        lowestLift = MathF.Min(lowestLift, liftLow);
                        highestLift = MathF.Max(highestLift, liftHigh);
                    }
                    discarded += dropped;
                    foreach (var query in collected)
                    {
                        writer.WriteLine(ToJsonLine(in query));
                        written++;
                    }
                }
            }
        }

        Console.WriteLine(
            $"leaf-log horizon={horizonMs}ms fixtures=cold,engaged seeds={firstSeed}:{lastSeed}"
            + $" trajectories={trajectories} queries={written} discarded={discarded} "
            + $"sampler={(sampler is null ? "closed-form" : sampler.Hash)} out={output}");
        if (sampler is not null && highestLift > float.NegativeInfinity)
        {
            Console.WriteLine(
                $"leaf-log: sampler lift min={lowestLift:F1} max={highestLift:F1} "
                + $"(模型的加性偏移跨状态的范围；范围窄到与候选间差值同量级以下时，排序不会变，DAgger 也就采不到新分布) "
                + $"tiers calls={tierCalls} terminal={tierTerminal} modelled={tierModelled} "
                + $"closedForm={tierClosedForm} rejected={tierRejected}");
        }

        // **一条都没有就是坏读数**：没有查询的日志会让训练器在下一个命令上以"样本为空"失败，
        // 而那时已经离开了现场。这里当场判红，退出码与"跑挂了"区分开。
        return written > 0 ? 0 : 1;
    }

    /// <summary>
    /// 沿生产策略走一条轨迹，在每个决策点记一条叶子查询。
    ///
    /// <para>
    /// 决策点去重（时刻 × 状态键）：零时长动作会让同一个状态被反复采到，
    /// 重复样本会把一条轨迹的权重放大好几倍。
    /// </para>
    /// </summary>
    private static List<PlanLeafQuery> Measure(
        string fixture,
        ulong seed,
        long horizonMs,
        int maxPoints,
        LoadedPlanModel? sampler,
        out int discarded,
        out float liftMin,
        out float liftMax,
        out (long Calls, long Terminal, long Modelled, long ClosedForm, long Rejected) tiers)
    {
        discarded = 0;
        liftMin = float.NaN;
        liftMax = float.NaN;
        tiers = default;
        var queries = new List<PlanLeafQuery>(maxPoints);

        // **内核视界必须盖住最远的那条叶子**：叶子的视界是"从它自己那一刻起 37 500 ms"，
        // 而轨迹会一路走到 60 000，两者相加超过 60 000。盖不住时内核已判终止、方案推进不了，
        // 于是 measured 恒等于 closedForm——实测 1 280 条里有 **102 条（8 %）** 落进这个
        // "残差恰好为零"的坑，而那不是"闭式算对了"，是"这一格什么都做不了还硬记了一条样本"。
        var kernel = BardFixture.CreateKernel(KernelHorizonMs + horizonMs);
        var start = BardFixture.CreateStart(kernel);
        if (!string.Equals(fixture, "cold", StringComparison.Ordinal)
            && !BardFixture.Engage(kernel, ref start, out var reason))
        {
            Console.Error.WriteLine($"leaf-log: could not build the engaged fixture: {reason}");
            discarded = maxPoints;
            return queries;
        }

        // **采样视界必须是生产估值器真正被问到的那个跨度**（`NowMs + PlanFeatures.LookAheadMs`），
        // 而不是"轨迹起点 + 一个常数"。两者在一条轨迹上越走越远：起点 +45 000 与
        // NowMs +37 500 在 t = 9 000 时差 1 500 ms，而特征表里"还剩多久"那一列是个刻度常量，
        // 训练与推理各写一套就会被归一化推到饱和区（本仓记录过 z = −600 的实测）。
        var horizon = start.NowMs + horizonMs;
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        // 采样器与标签基数**必须是两个对象**：采样器带第 k−1 轮的模型（决定走哪条路），
        // 而标签的 `closedForm` 永远来自不带模型的纯闭式估值。共用一个对象会让模型
        // 悄悄改掉分母，四轮读数就不再是同一把尺子。
        var values = new BardValueEstimator(kernel, LeafHorizonMs, sampler);
        var closedFormValues = sampler is null
            ? values
            : new BardValueEstimator(kernel, LeafHorizonMs, valueModel: null);
        var source = new ScenarioRandomSource(seed);
        var episodeKey = $"{fixture}|seed{seed}";
        var seen = new HashSet<(long, long)>();
        var modelledMin = float.PositiveInfinity;
        var modelledMax = float.NegativeInfinity;
        var state = start;
        var budget = maxPoints * 8 + 16;

        while (queries.Count < maxPoints && state.NowMs < horizon && budget-- > 0)
        {
            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            if (seen.Add((state.NowMs, state.ComputeCheapKey())))
            {
                // 每一条样本用它自己的叶子视界：训练特征与标签、推理特征与还原
                // 都落在同一个"从这一刻起往前 37 500 ms"上。
                var leafHorizon = state.NowMs + LeafHorizonMs;
                var closedForm = closedFormValues.ClosedFormValueOf(in state, leafHorizon);
                if (sampler is not null)
                {
                    var sampled = values.EstimateReturnToGo(state, leafHorizon) - closedForm;
                    modelledMin = MathF.Min(modelledMin, sampled);
                    modelledMax = MathF.Max(modelledMax, sampled);
                }
                var scale = closedFormValues.OpenLoopScaleOf(in state, leafHorizon);
                var measured = ContinuationValue(kernel, state, leafHorizon, LeafHorizonMs, values, source);
                if (!float.IsFinite(closedForm) || !float.IsFinite(measured) || !(scale > 0f))
                {
                    // 读不到的样本**不进日志**：把 NaN 写成 0 就是造一条"残差为零"的假样本，
                    // 零尺度则会造出一个无穷大的比例。
                    discarded++;
                }
                else
                {
                    queries.Add(new PlanLeafQuery(
                        FeaturesOf(in state, leafHorizon),
                        closedForm,
                        scale,
                        measured,
                        episodeKey,
                        state.NowMs,
                        leafHorizon));
                }
            }

            if (!PlanGreedyRollout.TryChoose(
                    kernel, state, horizon, buffer.AsSpan(0, count), values.EstimateReturnToGo, source, out var step))
                break;

            state = step.Next;
        }

        if (sampler is not null && modelledMax > float.NegativeInfinity)
        {
            liftMin = modelledMin;
            liftMax = modelledMax;
        }

        tiers = (values.Calls, values.TerminalHits, values.ModelledHits, values.ClosedFormHits, values.ModelRejectedHits);

        return queries;
    }

    /// <summary>
    /// 从 <paramref name="start"/> 按生产单步前瞻走到 <paramref name="targetEndMs"/>，
    /// 用 <see cref="PlanCumulativeLedger"/> 结出整段回报。
    /// </summary>
    private static float ContinuationValue(
        BardPlanningKernel kernel,
        in PlannerState start,
        long targetEndMs,
        long horizonMs,
        BardValueEstimator values,
        IPlanRandomSource source)
    {
        var steps = new List<PlanStep>(MaxRolloutSteps + 1);
        var actions = 0;
        var cursor = start;
        var continuation = new PlanAction[PlanCapacity.CandidateActions];

        for (var step = 0; step < MaxRolloutSteps && cursor.NowMs < targetEndMs; step++)
        {
            var followCount = kernel.CandidateActions(cursor, continuation, out _);
            if (followCount <= 0)
                break;

            if (!PlanGreedyRollout.TryChoose(
                    kernel, cursor, horizonMs, continuation.AsSpan(0, followCount),
                    values.EstimateReturnToGo, source, out var follow))
                break;

            if (follow.EffectiveAtMs > targetEndMs)
                break;

            steps.Add(PlanStep.FromAction(follow.Action));
            actions++;
            cursor = follow.Next;
        }

        // **一个动作都续不出来 ⇒ 这条叶子不该进训练集**：搜索从来不会在"没有候选"的
        // 叶子上问值，而实测里这种叶子（轨迹末尾，`NowMs` 已贴近视界）的
        // `measured` 会与 `closedForm` 逐位相等（1 280 条里有 71 条，5.5 %）。
        // 那不是"闭式算得准"，是"这一格没有可比的东西"——留着它只会教模型"残差为 0"。
        if (actions == 0)
            return float.NaN;

        if (cursor.NowMs < targetEndMs)
            steps.Add(PlanStep.Advance(targetEndMs));

        var ledger = PlanCumulativeLedger.TryAccumulate(
            kernel, kernel.RewardSplitOfTransition, start, CollectionsMarshal.AsSpan(steps), targetEndMs, source);

        return ledger.IsUsable ? ledger.KernelTotal : float.NaN;
    }

    /// <summary>
    /// 写特征行。**两个字段必须先归零**，否则特征口径与生产不一致：
    /// <c>CombatEndMs</c> 置未知（生产每帧的投影起点就是未知），<c>Mp</c> 置 0
    /// （训练器过去把 10 000 写进特征，模型学到的是训练集的常量）。
    /// </summary>
    private static float[] FeaturesOf(in PlannerState state, long horizonMs)
    {
        var featureState = state;
        featureState.CombatEndMs = PlannerClock.UnknownMs;
        featureState.Mp = 0;

        var features = new float[PlanFeatures.Count];
        var mask = new byte[PlanFeatures.MaskBytes];
        PlanFeatures.Write(in featureState, horizonMs, features, mask);
        return features;
    }

    private static string ToJsonLine(in PlanLeafQuery query)
    {
        // 手写而不是反射序列化：特征行是这个文件的主要体积，走 `JsonSerializer` 的
        // 数字格式会把每个 float 印成 9 位有效数字，几万条就要多花几十 MB。
        var builder = new System.Text.StringBuilder(PlanFeatures.Count * 12);
        builder.Append("{\"features\":[");
        for (var index = 0; index < query.Features.Length; index++)
        {
            if (index > 0)
                builder.Append(',');
            builder.Append(query.Features[index].ToString("R", CultureInfo.InvariantCulture));
        }

        builder.Append("],\"closedForm\":").Append(query.ClosedForm.ToString("R", CultureInfo.InvariantCulture));
        builder.Append(",\"scale\":").Append(query.Scale.ToString("R", CultureInfo.InvariantCulture));
        builder.Append(",\"measured\":").Append(query.Measured.ToString("R", CultureInfo.InvariantCulture));
        builder.Append(",\"episodeKey\":").Append(JsonSerializer.Serialize(query.EpisodeKey));
        builder.Append(",\"atMs\":").Append(query.AtMs.ToString(CultureInfo.InvariantCulture));
        builder.Append(",\"horizonMs\":").Append(query.HorizonMs.ToString(CultureInfo.InvariantCulture));
        builder.Append('}');
        return builder.ToString();
    }
}
