using AEAssist4.CombatRoutine.TrainingHost;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 进程级评测开关：由 <c>--single-target</c> 在 <see cref="CliOptions.Parse"/> 时设定，默认关。
/// 开启后，策略侧（AI 臂）看到的帧只保留当前目标为可选中敌对（见 <see cref="SingleTargetFrameSource"/>），
/// 使覆盖/敌对计数恒为 1；世界结算、重放臂与生产代码都不变。
/// </summary>
public static class SingleTargetScope
{
    private static bool _enabled;

    /// <summary>当前进程是否启用单目标视图（默认 false）。</summary>
    public static bool Enabled => _enabled;

    /// <summary>设定当前进程的单目标视图开关。</summary>
    public static void Set(bool enabled) => _enabled = enabled;
}
