namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>单个动作（或 DoT 状态）在一副本内的提交次数、伤害事件数与威力合计。</summary>
public sealed record ActionTally(string Action, bool IsDot, int Casts, int Events, double Potency);
