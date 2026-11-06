using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Diagnostics;

/// <summary>
/// 决策点上的一个 GCD 候选与它当下的分数。**只给离线蒸馏读**（把计划里的动作当标签、
/// 学"哪一发该优先"），生产路径不产生也不消费它。
/// 只带分数、不带特征：这一版只拟合每个意图的**动作偏置**（等于一张学出来的优先级表），
/// 特征权重仍由 ES 训练——两者混在一起拟合会让"改了什么"说不清。
/// </summary>
public readonly record struct BardCandidateScore(BardAction Action, float Score);

