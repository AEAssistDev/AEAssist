namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 一组充能技能的只读读数（计划 §2 "charge 与满层倒计时"）。由调用方从世界读出，本类型不读世界。
/// </summary>
/// <param name="Charges">当前充能层数。</param>
/// <param name="MaxCharges">最大层数；≤0 表示读不出（特征两维写 0，并置未读指示 48–50）。</param>
/// <param name="FullInMs">距满层的毫秒；已满为 0；不会充满用 +∞。</param>
public readonly record struct LearnedChargeReading(int Charges, int MaxCharges, double FullInMs);
