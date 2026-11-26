namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 默认分母的推导账：取三场 selection 实测 <c>policyPer120s</c> 的中位数（<see cref="Potency"/>），
/// 同时把「纯表推导」的中间量一起带出来——读者能看见那条路为什么被否掉，而不是只看到一个数。
/// </summary>
internal sealed record OpportunityCycleEstimate(
    decimal Potency,
    string Basis,
    IReadOnlyList<decimal> Samples,
    int GcdForms,
    decimal GcdPotencySum,
    decimal GcdPotencyAverage,
    long GcdSlots,
    long GcdSlotMs,
    decimal TableUpperPotency);
