namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次续跑到同步点的结果：期望伤害账（<c>TotalExpectedDamage + PartyBuffDamage</c>）与同步点遗留的 SV、Repertoire。
/// </summary>
/// <param name="Damage">同步点的价值（与 P0.5 同口径）。</param>
/// <param name="SoulVoice">同步点灵魂之声。</param>
/// <param name="Repertoire">同步点诗心层数。</param>
public sealed record LearnedLabelRolloutOutcome(double Damage, int SoulVoice, int Repertoire);
