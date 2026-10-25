namespace AEAssist4.Simulation;

/// <summary>
/// 一次伤害事件的**基准**暴击/直击率与倍率（由 <see cref="SimulatedCombatStats"/> 折算，或在测试里直接给）。
///
/// 它是基准而不是最终值：战歌、战斗之声这类**发动率增益**在判定那一刻叠上去（`SimulatedRateModifier`），
/// 所以同一份基准在不同 buff 下会判出不同结果——这正是真机行为（DoT 每跳也按当下的发动率判定）。
/// </summary>
public readonly record struct SimulatedHitRates(
    // 暴击发动率（0..1）。
    double CriticalHitRate,
    // 暴击倍率（>1）。
    double CriticalHitMultiplier,
    // 直击发动率（0..1）。
    double DirectHitRate,
    // 直击倍率（固定 1.25）。
    double DirectHitMultiplier)
{
    /// <summary>无暴击/无直击（测试里要"干净的 1.0"时用它）。</summary>
    public static SimulatedHitRates None => new(0, 1, 0, 1);
}
