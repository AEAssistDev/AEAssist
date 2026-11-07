namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// 人工轴 / 草稿轴的最小只读投影：只取 `untargetable` 段与 `targets[].targetable` 区间，
/// 不复制 `FightSchedule` 的完整解析（Data 不引用 Simulation）。
/// </summary>
public sealed record BardAxesScheduleAxis(
    string Source,
    long LengthMs,
    IReadOnlyList<BardAxesSpan> Untargetable,
    IReadOnlyList<BardAxesSpan> Targetable);
