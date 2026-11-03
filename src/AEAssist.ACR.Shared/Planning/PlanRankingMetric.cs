namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **排序读数**：一个估值器把"同一批候选里谁更值"排对了多少比例。
///
/// <para>
/// 这个类型存在的理由，是 <see cref="PlanTrainingLoss"/> 那两臂的损失<b>不可互比</b>：
/// MSE 的分母是"目标差的平方"，成对损失的分母是"对数的配对"。把它们并排印出来再挑小的，
/// 比的是两个单位不同的数。真正要回答的问题是"搜索消费者拿到以后排得对不对"，
/// 于是两条臂都必须用<b>同一个函数</b>、在<b>同一批留出样本</b>上算这个比例。
/// </para>
/// <para>
/// <b>为什么用"对"而不是"逐行误差"</b>：搜索在前沿上只需要知道 A 比 B 好，
/// 而 A、B 各自偏多少无所谓。一对 (i, j) 在目标上相差超过 <see cref="MinimumTargetGap"/>
/// 时算"这一对有意义"——目标几乎相等的两行排成任何顺序都不该被记成错。
/// </para>
/// </summary>
public readonly record struct PlanRankingMetric(int Agreed, int Comparable)
{
    /// <summary>
    /// **算作"有意义的一对"的最小目标差。**
    ///
    /// <para>
    /// 取 1.0 是因为标签单位是"剩余威力的期望"，而一次 GCD 的威力量级在 100 以上：
    /// 差 1 分的两行在搜索里可以互换，把它们记成排错只会把读数压向 0.5 并掩盖真实差异。
    /// 这个数是**判据的一部分**，所以它是常量而不是参数——两条臂必须用同一个值，
    /// 否则它们的"排对比例"不是同一个量。
    /// </para>
    /// </summary>
    public const float MinimumTargetGap = 1f;

    /// <summary>排对的比例；没有可比对时是 <c>NaN</c>（不是 0，也不是 1）。</summary>
    public float Agreement => Comparable == 0 ? float.NaN : (float)Agreed / Comparable;

    /// <summary>一行可读摘要，供 CLI 与测试共用。</summary>
    public string Describe()
    {
        var agreement = float.IsNaN(Agreement)
            ? "NaN"
            : Agreement.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        return $"{agreement}({Agreed}/{Comparable})";
    }
}
/// <summary>
/// **在同一个验证集上给任意估值函数算排序一致率。**
/// <para>
/// 它是 <see cref="PlanRankingMetric"/> 的唯一计算入口。两条臂（MSE 与成对损失）
/// 各自训练出权重，然后都从这里过一遍——这样"哪条臂排序更好"是两个可比值相减，
/// 而不是两个不同单位的损失相减。
/// </para>
/// <para>
/// 复杂度是 <c>O(n²)</c>：验证集只有几十到几百行，而"每一对都要看"正是这个读数的定义，
/// 用采样近似会让两条臂拿到不同的对集合，于是比较重新变得不可比。
/// </para>
/// </summary>
public static class PlanRankingEvaluator
{
    /// <summary>
    /// 用 <paramref name="predict"/> 给每一行打分，再数它把多少对排对了。
    /// 目标为 <c>NaN</c> 的行跳过（那一行没有真值，不是"打平"）。
    /// </summary>
    public static PlanRankingMetric Measure(
        ReadOnlySpan<float[]> features,
        ReadOnlySpan<float> targets,
        Func<ReadOnlySpan<float>, float> predict)
    {
        ArgumentNullException.ThrowIfNull(predict);
        if (features.Length != targets.Length)
            throw new ArgumentOutOfRangeException(nameof(targets), targets.Length, "features and targets must be the same length");

        var predictions = new float[features.Length];
        for (var index = 0; index < features.Length; index++)
            predictions[index] = float.IsNaN(targets[index]) ? float.NaN : predict(features[index]);

        var agreed = 0;
        var comparable = 0;
        for (var first = 0; first < features.Length; first++)
        {
            if (!float.IsFinite(predictions[first]))
                continue;

            for (var second = first + 1; second < features.Length; second++)
            {
                if (!float.IsFinite(predictions[second]))
                    continue;

                var gap = targets[first] - targets[second];
                if (MathF.Abs(gap) < PlanRankingMetric.MinimumTargetGap)
                    continue;

                comparable++;
                var predicted = predictions[first] - predictions[second];
                // 预测打平（含 NaN 差值）算排错：一个分不出顺序的估值器对前沿没有帮助。
                if (gap > 0f ? predicted > 0f : predicted < 0f)
                    agreed++;
            }
        }

        return new PlanRankingMetric(agreed, comparable);
    }

    /// <summary>
    /// **只在同一个决策点内部**数排对比例：<paramref name="groups"/> 相同的一批行才算一对。
    ///
    /// <para>
    /// <b>为什么还需要这个读数。</b> <see cref="Measure"/> 数的是"验证集里任意两行"，
    /// 而搜索实际只比较<b>同一父状态下的兄弟候选</b>。两个分布不是同一个量：前者里大量是
    /// 跨 episode 的行（"这一场打到 300 秒"对"那一场打到 60 秒"，差几千），后者是
    /// "这一发打烈毒咬箭还是爆发射击"（差一两百）。
    /// </para>
    /// <para>
    /// <b>实测过反序。</b> 2026-11-03 的样本量曲线：样本 138 / 248 / 352 的全对一致率是
    /// 0.7058 → 0.8116 → 0.8582（单调上升），而同一批产物在 `plan-model-reading` 上的
    /// 端到端增益是 103 145 → 115 275 → <b>112 831</b>（在 248 见顶后回落），DoT 从
    /// 3 025 掉到 1 295。只盯全对一致率会一路往上调样本量，然后在线上看到回落。
    /// 所以报告必须两个都印，凭据只认与搜索同分布的那一个。
    /// </para>
    /// <para>
    /// <b>组键的产生方式。</b> 由调用方给（`train-model` 用"阶段 + 起点 + 视界"），
    /// 本类型不猜——组是数据集的属性，不是估值器的属性。
    /// </para>
    /// </summary>
    public static PlanRankingMetric MeasureWithinGroups(
        ReadOnlySpan<float[]> features,
        ReadOnlySpan<float> targets,
        ReadOnlySpan<long> groups,
        Func<ReadOnlySpan<float>, float> predict)
    {
        ArgumentNullException.ThrowIfNull(predict);
        if (features.Length != targets.Length || features.Length != groups.Length)
            throw new ArgumentOutOfRangeException(nameof(groups), groups.Length, "features, targets and groups must be the same length");

        var predictions = new float[features.Length];
        for (var index = 0; index < features.Length; index++)
            predictions[index] = float.IsNaN(targets[index]) ? float.NaN : predict(features[index]);

        var agreed = 0;
        var comparable = 0;
        for (var first = 0; first < features.Length; first++)
        {
            if (!float.IsFinite(predictions[first]))
                continue;

            for (var second = first + 1; second < features.Length; second++)
            {
                if (groups[first] != groups[second])
                    continue;

                if (!float.IsFinite(predictions[second]))
                    continue;

                var gap = targets[first] - targets[second];
                if (MathF.Abs(gap) < PlanRankingMetric.MinimumTargetGap)
                    continue;

                comparable++;
                var predicted = predictions[first] - predictions[second];
                if (gap > 0f ? predicted > 0f : predicted < 0f)
                    agreed++;
            }
        }

        return new PlanRankingMetric(agreed, comparable);
    }
}
