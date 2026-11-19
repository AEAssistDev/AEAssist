namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>
/// 线性分段威力：`威力 = PotencyAtBase + PotencyPerPoint × (字段值 − FieldBase)`，字段值低于 `FieldBase`
/// 时退回规格里的固定威力。
///
/// 与 <see cref="SimulatedPotencyScaling"/> 分工：档表适合"档数很少且真实就是离散的"（完美音调 1/2/3 档、
/// 返场余音 1/2/3 种尾声）；线性的适合"每一点都涨"的（绝峰箭：灵魂之声 20→140，每 +1 点 +7，100→700）。
/// 用 10 点一档去近似绝峰箭会在 25 点这种读数上少算 35 威力，而那正是"总威力"要算准的地方。
/// </summary>
public readonly record struct SimulatedLinearPotencyScaling(
    // 动作 id。
    uint ActionId,
    // 读哪个字段。
    SimulatedGaugeField Field,
    // 线性段的起点（字段值）。
    int FieldBase,
    // 起点处的威力。
    float PotencyAtBase,
    // 每一点字段值增加的威力。
    float PotencyPerPoint);
