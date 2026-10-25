namespace AEAssist4.Simulator;

/// <summary>
/// 模拟器的四种无人值守模式的开关值。它们互斥（见 `Program.ParseMode`）：
/// 三者驱动的是同一个 rotation，同帧交错会互相改状态，跑出一条看着像产品 bug 的红。
///
/// <see cref="None"/> = 交互模式（`--smoke` 与 `--level=N` 都不是"模式"，它们与任何一个模式都能并存）。
/// </summary>
public enum SimulatorMode : byte
{
    /// <summary>交互模式：开窗口、等人操作。</summary>
    None,
    /// <summary>`--bard-smoke`：依次跑完全部 Bard 场景，每个推一格。</summary>
    BardSmoke,
    /// <summary>`--combat-smoke`：画出战斗模块的 ACR 面板并换一次 rotation。</summary>
    CombatSmoke,
    /// <summary>`--combat-run`：跑满 120 秒模拟时间，断一组不变量。</summary>
    CombatRun,
    /// <summary>`--ai-run`：把 AI 诗人包装进生产装配跑满 120 秒，断这一版 AI 的基线；不开窗口。</summary>
    AiRun
}
