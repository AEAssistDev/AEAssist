using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

// 一次量谱变更的声明。
//
// 它是声明不是规则：世界照着改量谱，不解释"为什么"。世界这一侧的代码只认识"给某个字段设一个值"
// "按增量改某个字段"这几种操作，不认识"诗人"——"哪个技能该改成什么"是内容，由技能表与累积规则表给出
// （判据与 `AppliedStatuses` 完全一致：世界照着 id、时长、层数挂状态，它不知道那个状态叫什么）。
//
// 字段是数据不是形状：`Field` 是 `SimulatedGaugeField`（世界只当它是身份与显示名），
// "这个字段落在载荷的哪个槽位、怎么读怎么写"是 `JobGaugeModel` 的实现里的事。所以加一个新职业
// 要动的是那个实现与这份声明，不是世界里的判定代码。
public readonly record struct SimulatedGaugeEffect(
    // 这次效果做什么。
    SimulatedGaugeEffectKind Kind,
    // 改哪个字段；`SimulatedGaugeField.None` = 这次效果不引用字段（保留给"整体重置"那类操作）。
    SimulatedGaugeField Field,
    // Set 用：设成这个值。
    int Value,
    // Add 用：按这个增量改（负数是消耗）。
    int Delta,
    // Set 用：这个值持续多久（毫秒）；0 = 不过期。诗人用它当"歌的时长"。
    long DurationMs)
{
    /// <summary>
    /// 把某个字段设成一个值，并让它持续 <paramref name="durationMs"/> 毫秒（0 = 不过期）。
    /// 诗人用它唱歌：`Set(ActiveSong, (int)song, durationMs)`。
    /// </summary>
    public static SimulatedGaugeEffect Set(SimulatedGaugeField field, int value, long durationMs = 0) =>
        new(SimulatedGaugeEffectKind.Set, field, value, 0, durationMs);

    /// <summary>按增量改某个字段。施加时由那个职业的量谱模型钳到它自己允许的范围。</summary>
    public static SimulatedGaugeEffect Add(SimulatedGaugeField field, int delta) =>
        new(SimulatedGaugeEffectKind.Add, field, 0, delta, 0);

    /// <summary>清空"整体"那一类字段（诗人：三个 Coda 槽位）。光明神的最终乐章消耗全部尾声。</summary>
    public static SimulatedGaugeEffect ClearCodas() =>
        new(SimulatedGaugeEffectKind.ClearCodas, SimulatedGaugeField.None, 0, 0, 0);

    /// <summary>这条效果自己的生效条件；null = 无条件。不成立时这条效果不发生，动作的其余后果照常。</summary>
    public SimulatedSkillCondition? Condition { get; init; }

    /// <summary>本次量谱消耗不触发模型附带的复唱缩短（如自动弩与热冲击的差异）。</summary>
    public bool SuppressRecastAdvance { get; init; }
}

/// <summary>量谱效果的两种操作。封闭枚举：别的职业要什么操作，等它的场景来的时候再加一行。</summary>
public enum SimulatedGaugeEffectKind : byte
{
    /// <summary>把某个字段设成一个值（可带持续时间）。</summary>
    Set,
    /// <summary>按增量改某个字段。</summary>
    Add,
    /// <summary>清空一组固定字段（诗人：三个 Coda 槽位）。</summary>
    ClearCodas
}
