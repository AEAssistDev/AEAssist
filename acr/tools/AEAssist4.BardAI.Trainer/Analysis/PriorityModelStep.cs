namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 前瞻模型的一次输入：动作在什么时刻、以哪一条技能表 id 落地，以及决策那一刻世界给出的两个量谱读数。
///
/// <para>
/// 两个量谱读数默认是 -1（"不知道，请你自己推"）。真实回放这条路会把
/// <c>RoutineHost.DecisionLog</c> 观测到的灵魂之声／诗心填进来——绝峰箭的档位与完美音调的档位
/// 直接由它们决定，而诗心是 80 % 的 proc，光看 时间轴 推不出来。让模型用观测值取档、
/// 其余部分照常推算，保真检验量的才是"伤害账对不对"，而不是"能不能猜中 proc"。
/// </para>
/// </summary>
internal readonly record struct PriorityModelStep(
    // 动作落地时刻（毫秒，从战斗开始算起）。
    long AtMs,
    // 技能表 id。
    uint ActionId,
    // 决策那一刻的灵魂之声；-1 = 由模型自己推。
    int SoulVoice = -1,
    // 决策那一刻的诗心；-1 = 由模型自己推。
    int Repertoire = -1);
