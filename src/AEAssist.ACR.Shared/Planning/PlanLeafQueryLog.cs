namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一条叶子查询**：搜索在一个叶子状态上问过"这里值多少"，以及事后结出来的真实回报。
///
/// <para>
/// 为什么把"问过"与"结出来"放在同一条记录里：残差标签是
/// <c>(measured − closedForm) / scale</c>，三项必须来自**同一个状态、同一个视界、同一条随机线**。
/// 分两处采集再按时刻对齐，会在零长度动作（同一毫秒上的若干 oGCD）上错配，
/// 而错配的样本不会报错，只会让模型的损失看起来"怎么训都下不去"。
/// </para>
/// <para>
/// <see cref="ClosedForm"/> 是**生产口径**的闭式读数（<c>HorizonScore + BuffCarryValue</c>），
/// <see cref="Scale"/> 是同一状态的开环填充尺度——两者都由生产代码给出，不是这里另写近似。
/// 理由见 <see cref="PlanResidualLabel"/>：残差的基数与分母都必须是生产真正会用的那两个数，
/// 否则训练与还原各说各话。
/// </para>
/// </summary>
/// <param name="Features">特征行（宽 <see cref="PlanFeatures.Count"/>）。</param>
/// <param name="ClosedForm">该状态上的闭式估值（生产口径）。</param>
/// <param name="Scale">该状态上的开环填充尺度（残差的分母）。</param>
/// <param name="Measured">从该状态走到视界的 ledger 回报。</param>
/// <param name="EpisodeKey">这条样本属于哪条轨迹（划分按它分组，杜绝泄漏）。</param>
/// <param name="AtMs">状态时刻（诊断与排序用，不参与训练）。</param>
/// <param name="HorizonMs">叶子的视界（绝对时刻）。</param>
public readonly record struct PlanLeafQuery(
    float[] Features,
    float ClosedForm,
    float Scale,
    float Measured,
    string EpisodeKey,
    long AtMs,
    long HorizonMs);

/// <summary>
/// **叶子查询日志**：把叶子查询攒起来，并给出可直接喂给训练器的残差样本。
///
/// <para>
/// 它是 P3"数据来自叶子查询日志钩子"这一条的全部实现面：采集方只管
/// <see cref="Record(in PlanLeafQuery)"/>，口径（比例化、κ 截断、丢弃读不到的样本）
/// 只在 <see cref="ToTrainingExamples"/> 里写一次。
/// </para>
/// <para>
/// <b>丢弃不猜。</b> 闭式、尺度、实测任一读不到（<c>NaN</c> 或非正尺度）时这条样本不进训练集：
/// 把 NaN 当 0 会让"这里没算出来"变成"这里是零"，而零残差是这条路线里最常见的假信号；
/// 零尺度则会造出一个无穷大的标签。丢弃条数单独报出来，审计时"丢了多少"必须与被丢样本一样可见。
/// </para>
/// </summary>
public sealed class PlanLeafQueryLog
{
    private readonly List<PlanLeafQuery> _queries = new();

    /// <summary>采集到的条数（含随后会被丢弃的样本）。</summary>
    public int Count => _queries.Count;

    /// <summary>被丢弃的样本数（闭式 / 尺度 / 实测读不到）。</summary>
    public int Discarded { get; private set; }

    /// <summary>丢弃的原因（首个原因留档，便于定位是哪一侧坏了）。</summary>
    public string? FirstDiscardReason { get; private set; }

    /// <summary>记一条叶子查询。</summary>
    public void Record(in PlanLeafQuery query) => _queries.Add(query);

    /// <summary>清空（同一进程里跑多条世界线时用）。</summary>
    public void Clear()
    {
        _queries.Clear();
        Discarded = 0;
        FirstDiscardReason = null;
    }

    /// <summary>
    /// 把日志转成残差样本：<c>Target = clip((measured − closedForm) / scale, ±κ)</c>。
    ///
    /// <para>
    /// <see cref="PlanTrainingExample.EpisodeKey"/> 直接用 <see cref="PlanLeafQuery.EpisodeKey"/>：
    /// 训练器的划分按它分组，于是"同一场战斗的样本"不会被劈到训练集与验证集两侧。
    /// 调用方负责把种子与副本编进这个键里——那是采集方的知识，不是本类的。
    /// </para>
    /// </summary>
    public PlanTrainingExample[] ToTrainingExamples()
    {
        var examples = new List<PlanTrainingExample>(_queries.Count);
        foreach (var query in _queries)
        {
            if (query.Features is null || query.Features.Length != PlanFeatures.Count)
            {
                Discarded++;
                FirstDiscardReason ??= $"feature row is {query.Features?.Length ?? 0} wide, expected {PlanFeatures.Count}";
                continue;
            }

            var ratio = PlanResidualLabel.Ratio(query.Measured, query.ClosedForm, query.Scale);
            if (float.IsNaN(ratio))
            {
                Discarded++;
                FirstDiscardReason ??= $"measured={query.Measured:G6} closedForm={query.ClosedForm:G6} scale={query.Scale:G6}";
                continue;
            }

            examples.Add(new PlanTrainingExample(
                query.Features,
                PlanResidualLabel.Clip(ratio),
                query.EpisodeKey));
        }

        return examples.ToArray();
    }
}
