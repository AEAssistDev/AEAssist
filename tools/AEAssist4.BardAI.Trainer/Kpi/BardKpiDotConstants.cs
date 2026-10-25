namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// KPI 的两条 DoT 共享常量（采样器 / 计算器同一口径）。**帧在提交前采好**，所以施加 / 刷新之后第一次
/// 在帧上看到它时剩余已经是一步之后（实测 44_900 ms），"刚挂上"的判据取 44 秒而不是 45 秒；
/// 45 秒 = <c>BardJobFacts.DotDurationMs</c>，训练器不能直接点它（同一份源码同时链进 Simulation 与
/// BardAI，直接引用会 CS0433 二义性）。
/// </summary>
internal static class BardKpiDotConstants
{
    /// <summary>一条 DoT 的完整时长（毫秒）：45 秒 = 15 跳。</summary>
    public const long DotDurationMs = 45_000;

    /// <summary>剩余抬升到这一档（毫秒）才算"刚施加 / 刷新"，低于它是换目标那类未满档跳升。</summary>
    public const long FreshApplyThresholdMs = 44_000;
}
