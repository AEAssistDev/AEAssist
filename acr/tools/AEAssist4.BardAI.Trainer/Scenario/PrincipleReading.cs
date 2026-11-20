using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 一次配对重放里的原则账：六条指标与 KPI 同名同向，但读的是**同一次世界重放**的账，
/// 不是 `eval kpi` 的合成场景报告（那条跑道的计时装配钉死在出厂值，无法给候选换排班）。
///
/// <para>
/// 口径对齐：`control-violations` / `burst-overlap-gcds` / `burst-window-actions` 直接取
/// <see cref="ScenarioReplicaReading"/> 的同名读数（同一份 monitor 与窗口回放）；`resource-waste`
/// 与 `wasted-burst-ms` 走宿主的决策日志（每发提交时刻的灵魂之声 / 诗心与动作 id）；
/// `dot-clip-per-min` 走世界状态时间轴的 DoT 刷新事件（刷新前还剩多少被裁掉）。
/// </para>
/// </summary>
public readonly record struct PrincipleReading(
    // 绝峰箭时灵魂之声 < 80、完美音调时诗心 < 2、纷乱箭的 proc 没被三种武器技能之一吃掉，三项之和。
    int ResourceWaste,
    // 每次 DoT 刷新裁掉的旧剩余之和 ÷ (activeMs / 60 000)。
    double DotClipPerMin,
    // 爆发开关 buff 时长落在免疫窗里的毫秒。
    long WastedBurstMs,
    // 违反本场限制的提交次数。
    int ControlViolations,
    // 窗内基础威力 ≥ 200 的 oGCD 次数（越高越好）。
    int BurstCoveredGcds,
    // 每窗逐动作短缺合计（越低越好）。
    int BurstWindowShortfall)
{
    /// <summary>两场读数相加：配对门比较的是同批副本上的总和（副本时长相同）。</summary>
    public static PrincipleReading operator +(PrincipleReading left, PrincipleReading right) => new(
        left.ResourceWaste + right.ResourceWaste,
        left.DotClipPerMin + right.DotClipPerMin,
        left.WastedBurstMs + right.WastedBurstMs,
        left.ControlViolations + right.ControlViolations,
        left.BurstCoveredGcds + right.BurstCoveredGcds,
        left.BurstWindowShortfall + right.BurstWindowShortfall);

    /// <summary>逐项相减（候选减对手）；正数 = 候选更大。</summary>
    public static PrincipleReading operator -(PrincipleReading left, PrincipleReading right) => new(
        left.ResourceWaste - right.ResourceWaste,
        left.DotClipPerMin - right.DotClipPerMin,
        left.WastedBurstMs - right.WastedBurstMs,
        left.ControlViolations - right.ControlViolations,
        left.BurstCoveredGcds - right.BurstCoveredGcds,
        left.BurstWindowShortfall - right.BurstWindowShortfall);

    /// <summary>一行账：六条指标逐项列出，便于日志里复核。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"resourceWaste={ResourceWaste} dotClipPerMin={DotClipPerMin:0.###} "
        + $"wastedBurstMs={WastedBurstMs} controlViolations={ControlViolations} "
        + $"burstCoveredGcds={BurstCoveredGcds} burstWindowShortfall={BurstWindowShortfall}");
}
