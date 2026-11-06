namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 贪心打分的纯输入（只读快照）：两条 DoT 的剩余跳数与快照倍率、当前增伤倍率、诗心、灵魂之声、纷乱箭是否在身上。
/// 全部由世界公开读数给出；打分本身不碰世界。
/// </summary>
public readonly record struct LearnedGreedyInputs(
    int CausticTicks,
    int StormTicks,
    float CausticSnapshot,
    float StormSnapshot,
    float Multiplier,
    int Repertoire,
    int SoulVoice,
    bool Status128);
