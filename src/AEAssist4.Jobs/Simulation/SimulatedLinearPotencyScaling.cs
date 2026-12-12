namespace AEAssist4.Jobs;

/// <summary>
/// 线性量谱威力缩放：<c>PotencyAtBase + PotencyPerPoint × (字段值 − FieldBase)</c>；字段低于 <c>FieldBase</c> 时回退动作默认威力。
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
