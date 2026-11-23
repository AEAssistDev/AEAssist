namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 某一毫秒、<b>动作结算之前</b>的充能层数（碎心箭 / 九天 / 侧风）。
///
/// <para>
/// 存在的唯一理由：`analyze inventory` 要的是"这一发<b>消费之前</b>的层数" <c>c</c>。
/// 世界在 `WorldFramePump.RunEventDriven` 的 `afterAdvance` 里已经推进完、调度器还没执行，
/// 此刻 <see cref="BardEpisodeRunner.Charges"/> 读到的就是那一发消费前的层数。
/// KPI 采样面（<c>BardKpiSampler</c>）读的是结算<b>之后</b>的世界，充能已经被扣掉——
/// 拿它当 <c>c</c> 恰好小 1，把"池里只剩一层时打掉的那一发"记成省得下的。
/// </para>
/// </summary>
/// <param name="Heartbreak">碎心箭（36975）的层数。</param>
/// <param name="EmpyrealArrow">九天连箭（3558）的层数。</param>
/// <param name="Sidewinder">侧风诱导箭（3562）的层数。</param>
internal readonly record struct ChargeReading(int Heartbreak, int EmpyrealArrow, int Sidewinder);
