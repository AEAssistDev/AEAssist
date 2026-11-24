namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 某一毫秒、动作结算之前的充能层数（碎心箭 / 九天 / 侧风）：<c>analyze inventory</c> 要的是"这一发消费之前"的层数。
/// 在 <c>WorldFramePump.RunEventDriven</c> 的 <c>afterAdvance</c> 里读（<see cref="BardEpisodeRunner.Charges"/>）；
/// KPI 采样面读的是结算之后的世界，层数已被扣掉。两者不能混用，否则"池里只剩一层时打掉的那一发"会被记成省得下的。
/// </summary>
/// <param name="Heartbreak">碎心箭（36975）的层数。</param>
/// <param name="EmpyrealArrow">九天连箭（3558）的层数。</param>
/// <param name="Sidewinder">侧风诱导箭（3562）的层数。</param>
internal readonly record struct ChargeReading(int Heartbreak, int EmpyrealArrow, int Sidewinder);
