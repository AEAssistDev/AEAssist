namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 前瞻模型的一次输入：动作落地时刻与技能表 id；两个量谱读数留 -1 时由模型自己推。
/// 真实回放会把观测到的灵魂之声／诗心填进来——绝峰箭与完美音调的档位由它们决定，而诗心是 80 % 的 proc。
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
