namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **训练目标**：同一个网络在用哪一种损失拟合同一批标签。
///
/// <para>
/// 存在理由来自计划 §7b.2 第 5 条：搜索消费者要的是<b>排序</b>（在前沿上把对的候选排前面），
/// 而 MSE 回归优化的是<b>数值误差</b>。两个候选真值差 30、预测各偏 200 时，回归梯度仍在
/// 惩罚一个对排序毫无影响的偏差。所以第二臂用成对排序损失，与 MSE 基线在<b>同一批留出样本</b>上比。
/// </para>
/// <para>
/// <b>两臂的 <c>TrainLoss</c> / <c>ValidationLoss</c> 不可互比</b>：一个是"预测值差多少的平方"，
/// 另一个是"配对顺序错得多离谱的对数损失"，量纲不同。可比的数只有一个——
/// <see cref="PlanRankingMetric"/> 在同一个验证集上算出的顺序一致率，两条臂都用同一个函数算。
/// 把两个不同单位的损失并排印出来再挑小的，是本阶段最容易犯的错。
/// </para>
/// </summary>
public enum PlanTrainingLoss
{
    /// <summary>均方误差（基线臂）。</summary>
    MeanSquaredError = 0,

    /// <summary>成对 logistic 排序损失（第二臂）。</summary>
    PairwiseLogistic = 1,
}
