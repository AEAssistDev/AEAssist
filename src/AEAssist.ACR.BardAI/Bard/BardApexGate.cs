using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 绝峰箭的资源门：**灵魂之声没到"打完会给预备"的那条线时，这一发不进候选域**。
///
/// <para>
/// <b>为什么这不是第二套策略判据。</b>与 <see cref="BardDotRefreshGate"/>、
/// <see cref="BardBurstAnchor"/>、窗外门同一条理由：这些动作在门槛之下**完全合法**
/// （玩家手按照样按得出），只是不该由规划器挑。判据因此放在候选域而不是
/// <see cref="BardPlanningKernel.IsLegal"/>——放进 `IsLegal` 会让内核说"非法"、世界说"合法"，
/// 世界一致性测试当场分叉。
/// </para>
/// <para>
/// <b>实测缺口（2026-11-05）。</b>150 s 的 lindwurm 里 AI 打 10 发绝峰箭、
/// <c>blast-arrow</c>（爆破箭）**一发都没有**；参考序列同一场打 6.1 发绝峰箭、
/// 6.0 发爆破箭。KPI 的 <c>resource-waste</c> 逐发记着原因：`apexLowSoulVoice=10`，
/// 也就是说 10 发全在灵魂之声 &lt; 80 时交出去。把绝峰箭整条禁掉之后同一场
/// <c>objective 89447 → 89869</c>（+422）、<c>potency 67620 → 68050</c>（+430）——
/// **这 10 发是净亏**，不是"打了也白打"，而是花了 GCD 换回比填充箭更低的伤害。
/// </para>
/// <para>
/// <b>为什么 80 这条线不用写死。</b>事实表自己就把门槛挂在 `apex-arrow` 的那条状态上：
/// 2692（爆破箭预备）的施加条件是 <c>gauge-at-least / soul-voice / 80</c>。
/// 于是本门从 <see cref="BardActionTable.Actions"/> 里扫出"施加状态带量谱门槛"的那条动作
/// 与门槛值，与 <see cref="BardBurstAnchor"/> 从倍率表推锚是同一个做法——**没有一个 id 被写死**。
/// 数据版本把门槛挪到 90，这里跟着挪。
/// </para>
/// <para>
/// <b>读不到量谱时放行。</b><see cref="PlannerState.TryGetGauge"/> 返回 false 的含义是
/// "这个字段不在状态里"（离线夹具、教师、内核测试都如此），而"缺失"不能被当成"值为 0"——
/// 那会把整条绝峰箭从所有离线路径上剪掉。锚序门拿"没声明"当"已知关闭"也是同一个错。
/// 
/// </para>
/// </summary>
public static class BardApexGate
{
    /// <summary>被门槛保护的动作 id；事实表里扫不到时是 0（此时本门完全不参与）。</summary>
    public static readonly int ActionId;

    /// <summary>量谱门槛（事实表里写的是 80）；<see cref="ActionId"/> 为 0 时无意义。</summary>
    public static readonly int GaugeThreshold;

    static BardApexGate()
    {
        var bestActionId = 0;
        var bestThreshold = 0;

        foreach (var spec in BardActionTable.Actions)
        {
            foreach (var applied in spec.AppliedStatuses)
            {
                if (applied.Condition is not { } condition)
                    continue;
                if (!string.Equals(condition.Kind, "gauge-at-least", StringComparison.Ordinal))
                    continue;
                if (!string.Equals(condition.Field, "soul-voice", StringComparison.Ordinal))
                    continue;
                if (condition.Value <= bestThreshold)
                    continue;

                bestThreshold = condition.Value;
                bestActionId = spec.ActionId;
            }
        }

        ActionId = bestActionId;
        GaugeThreshold = bestThreshold;
    }

    /// <summary>这一发要不要进候选域。</summary>
    /// <param name="state">规划状态。</param>
    /// <param name="spec">候选动作的规格。</param>
    public static bool ShouldOffer(in PlannerState state, in BardActionSpec spec)
    {
        if (ActionId == 0 || spec.ActionId != ActionId)
            return true;

        // **终局爆发**：主目标快死了，攒着的灵魂之声不再等门槛——再等就带进棺材了。
        if (state.InFinalBurst)
            return true;

        // 读不到量谱 ⇒ 不判（见类型注释最后一段）。
        if (!state.TryGetGauge(PlanGaugeField.SoulVoice, out var soulVoice))
            return true;

        if (soulVoice < GaugeThreshold)
            return false;

        // **窗外的取舍（2026-11-08 重新量过）**：让绝峰箭"只在爆发窗里交"在五场参考集上是净负——
        // free +430，但 dot-locked −699、lindwurm −515，聚合 −38。原因是窗外的灵魂之声会封顶，
        // 每颗诗心都是白丢；150 秒木桩里窗只开两次，其余 100 秒憋着等于把整段诗心扔掉。
        // 所以这里**只保留 ≥ 门槛**这一条（低于 80 的绝峰箭比填充箭还低），
        // "尽量留进爆发期"靠 L2 的位与 `BardBurstAnchor` 的自然时序，不再用硬门挡。
        return true;
    }
}
