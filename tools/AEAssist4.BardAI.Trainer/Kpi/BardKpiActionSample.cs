namespace AEAssist4.BardAI.Trainer;

/// <summary>一个动作在某个采样帧上的 KPI 事实（只读；就绪/剩余来自决策期的动作面，充能与有效复唱来自世界）。</summary>
/// <param name="Ready">决策期这一发是否就绪（可用性 / 等级 / 资源 / 复唱 / 动画锁 / 前提全部成立）。</param>
/// <param name="CooldownRemainingMs">决策期还剩多久能按（毫秒；多充能技能报的是单层剩余）。</param>
/// <param name="Charges">这一帧世界的充能层数（调度器执行之后现读）。</param>
/// <param name="MaxCharges">世界的最大充能层数（技能表声明值）。</param>
/// <param name="RecastMs">世界的**有效单层复唱**（毫秒，含动作速度/诗心加速；不从静态表反算）。</param>
public readonly record struct BardKpiActionSample(
    bool Ready,
    float CooldownRemainingMs,
    byte Charges,
    byte MaxCharges,
    float RecastMs);
