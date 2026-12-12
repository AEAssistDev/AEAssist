namespace AEAssist4.Jobs;

/// <summary>
/// 动作或累积规则触发的量谱变更声明；字段读写由职业的 <see cref="JobGaugeModel"/> 实现。
/// </summary>
public readonly record struct SimulatedGaugeEffect(
    // 变更操作类型。
    SimulatedGaugeEffectKind Kind,
    // 目标字段（ClearCodas 等整体操作为 SimulatedGaugeField.None）。
    SimulatedGaugeField Field,
    // Set 使用的目标值。
    int Value,
    // Add 使用的增量（负数为消耗）。
    int Delta,
    // Set 使用的持续毫秒（0 表示不过期）。
    long DurationMs)
{
    /// <summary>将字段设为指定值，并持续 <paramref name="durationMs"/> 毫秒（0 表示不过期）。</summary>
    public static SimulatedGaugeEffect Set(SimulatedGaugeField field, int value, long durationMs = 0) =>
        new(SimulatedGaugeEffectKind.Set, field, value, 0, durationMs);

    /// <summary>按增量改某个字段。施加时由那个职业的量谱模型钳到它自己允许的范围。</summary>
    public static SimulatedGaugeEffect Add(SimulatedGaugeField field, int delta) =>
        new(SimulatedGaugeEffectKind.Add, field, 0, delta, 0);

    /// <summary>清空"整体"那一类字段（诗人：三个 Coda 槽位）。光明神的最终乐章消耗全部尾声。</summary>
    public static SimulatedGaugeEffect ClearCodas() =>
        new(SimulatedGaugeEffectKind.ClearCodas, SimulatedGaugeField.None, 0, 0, 0);

    /// <summary>这条效果自己的生效条件；null = 无条件。不成立时这条效果不发生，动作的其余后果照常。</summary>
    public SimulatedActionCondition? Condition { get; init; }

    /// <summary>本次量谱消耗不触发模型附带的复唱缩短（如自动弩与热冲击的差异）。</summary>
    public bool SuppressRecastAdvance { get; init; }
}

/// <summary>量谱变更操作枚举。</summary>
public enum SimulatedGaugeEffectKind : byte
{
    /// <summary>把某个字段设成一个值（可带持续时间）。</summary>
    Set,
    /// <summary>按增量改某个字段。</summary>
    Add,
    /// <summary>清空一组固定字段（诗人：三个 Coda 槽位）。</summary>
    ClearCodas
}
