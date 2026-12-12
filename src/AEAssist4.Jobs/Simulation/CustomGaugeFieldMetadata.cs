namespace AEAssist4.Jobs;

/// <summary>职业定义自管量谱字段元数据：声明自定义槽位、显示名与合法值域，无需扩展宿主封闭枚举。</summary>
public readonly record struct CustomGaugeFieldMetadata(
    // 自定义量谱槽位编号（由职业定义内部约定）。
    byte Slot,
    // 字段显示名（用于诊断输出）。
    string Name,
    // 字段合法下界（含）。
    int MinValue,
    // 字段合法上界（含）。
    int MaxValue);
