namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **残差标签**（训练方案 P3）：模型只学"闭式估值错在哪"，不学回报本身。
///
/// <para>
/// 标签定义：<c>ρ = (measured − closedForm) / scale</c>，其中 <c>measured</c> 是从该状态按
/// 生产策略走到视界、用 <see cref="PlanCumulativeLedger"/> 结出来的真实回报，<c>closedForm</c>
/// 是同状态的 <c>HorizonScore + BuffCarryValue</c>，<c>scale</c> 是同一状态的
/// **开环填充价值**（<c>剩余 GCD 槽 × 当前填充威力</c>，见 <c>BardValueEstimator.OpenLoopScaleOf</c>）。
/// </para>
/// <para>
/// <b>为什么要除 scale，而不是直接回归差额。</b> 实测（`eval leaf-log --seeds=10000:10004
/// --points=40`，320 条样本）：闭式落在 <c>[0, 1546.7]</c>，而实测落在
/// <c>[88.9, 7732.2]</c>；差额中位数 <b>3179</b>、p95 <b>6286</b>、最小 <b>0</b>、**没有一条是负的**。
/// 差额几乎就是"未来那十几发 GCD 的伤害"——闭式按定义不计它（`BuffCarryValue` 只算已挂增伤，
/// 不算还没做的决策）。所以差额不是"小修正"，它是同一个量级的大项；直接回归它，网络在学
/// "从零把 V 学出来"，残差化带来的好处全没了。
/// </para>
/// <para>
/// 除掉开环填充价值之后，同一个样本变成 <c>0.0 … 1.6</c> 的比例，中位数约 <b>0.80</b>：
/// 这才是"闭式错在哪"能表达的量（"这一段的实际产出是开环填充的 0.8 倍"）。κ 于是可以取
/// 一个真正小的数（<see cref="ClipRatio"/> = 2），最坏情况退化为 <c>闭式 ± 2 段开环填充</c>，
/// 而不是"± 几千"那种等于没截的界。
/// </para>
/// <para>
/// <b>κ 截断不是装饰</b>：比例同样是重尾的（含随机数与对手行为），极端样本会把回归拉偏；
/// 截断之后"模型最多把闭式改多少"有了上界。
/// </para>
/// </summary>
public static class PlanResidualLabel
{
    /// <summary>
    /// 产物里 <c>labelUnit</c> 取这个值时，装载方按"比例残差"解释模型输出。
    ///
    /// <para>
    /// 单位串进哈希（见 <see cref="PlanModelBundle.LabelUnit"/>），所以"同一批权重按比例残差读"
    /// 与"按 return-to-go 读"是两份不同的产物，不会被静默互换。
    /// </para>
    /// </summary>
    public const string LabelUnit = "residual-ratio";

    /// <summary>
    /// κ：比例残差的截断绝对值。
    ///
    /// <para>
    /// 取 0.25 是**量出来的，不是拍的**。κ 就是"模型最多能把闭式改动多少"，而它直接决定
    /// 分布外时能坏到什么程度。同一份 k=0 残差模型在 5 个种子上的读数
    /// （`plan-model-reading`，闭式基线 120 827.5）：
    /// <list type="bullet">
    /// <item>κ = 2：增益 <b>49 707</b>（−58.9 %）——模型可以整体推翻闭式，直接崩。</item>
    /// <item>κ = 0.25：增益 <b>118 528</b>（−1.9 %）。</item>
    /// <item>κ = 0：增益 120 135（−0.6 %），此时模型输出被完全截掉，等价于不装模型。</item>
    /// </list>
    /// 也就是说：这份模型在**训练分布内**拟合得很好（验证损失 0.0053，盲基线 0.675），
    /// 但它没法替换闭式；它能安全做的是小幅修正。κ = 0.25 段开环填充 ≈ 半发 GCD，
    /// 正是"这一步该打哪个"的量级，也正是计划 §P3"κ 小、最坏退化为闭式"那句话的兑现。
    /// </para>
    /// </summary>
    public const float ClipRatio = 0.25f;

    /// <summary>比例残差：<c>(实测 − 闭式) / scale</c>；<c>scale ≤ 0</c> 或任一读不到时返回 <c>NaN</c>。</summary>
    public static float Ratio(float measured, float closedForm, float scale)
    {
        if (!float.IsFinite(measured) || !float.IsFinite(closedForm) || !float.IsFinite(scale) || scale <= 0f)
            return float.NaN;

        return (measured - closedForm) / scale;
    }

    /// <summary>把比例截到 <c>[−κ, +κ]</c>；<c>NaN</c> 原样传出（"读不到"不是 0）。</summary>
    public static float Clip(float ratio) =>
        float.IsNaN(ratio) ? ratio : Math.Clamp(ratio, -ClipRatio, ClipRatio);

    /// <summary>按 <c>V = closedForm + clip(ρ) · scale</c> 还原成可用的估值。</summary>
    public static float Compose(float closedForm, float ratio, float scale)
    {
        if (!float.IsFinite(closedForm) || float.IsNaN(ratio) || !float.IsFinite(scale) || scale <= 0f)
            return closedForm;

        return closedForm + (Clip(ratio) * scale);
    }
}
