namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// ResolverResult 构造 helper：提供 Gcd/Ogcd/Potion 的统一 intent 构造。
/// deadline 为 null（resolver 路径，由宿主按窗口决定），容量与关闸不由意图声明（走宿主策略）。
/// </summary>
public static class IntentBuild
{
    /// <summary>构造 GCD intent：ActionKind.Gcd、ActionLane.Gcd、默认对当前目标。</summary>
    /// <param name="key">目录键。</param>
    /// <param name="target">目标；null = 当前目标。</param>
    /// <param name="prePull">
    /// 这一发允许在**开怪之前**落地（倒计时最后 <c>CombatScheduler.PrePullLeadMs</c> 之内）。
    /// 只有作者显式声明为真时宿主才会在战斗开始前接受它；默认假，因为提前出手会把 Boss 拉起来。
    /// </param>
    public static ResolverResult Gcd(ActionCatalogKey key, ActionTarget? target = null, bool prePull = false) =>
        ResolverResult.Execute(new(key, ActionKind.Gcd, ActionLane.Gcd, target ?? ActionTarget.CurrentTarget, PrePull: prePull));

    /// <summary>构造 oGCD intent：ActionKind.Ogcd、ActionLane.Ogcd、默认对当前目标。
    /// 默认时机的意思是"有位置就放"；只有爆发类 buff 才传 SecondHalf。
    /// 极特殊 oGCD 可传 <see cref="ConfirmPolicy.FireAndForget"/> 跳过服务器确认。</summary>
    /// <param name="key">目录键。</param>
    /// <param name="weave">编织时机。</param>
    /// <param name="target">目标；null = 当前目标。</param>
    /// <param name="confirm">服务器确认策略。</param>
    /// <param name="prePull">这一发允许在开怪之前落地；默认假。</param>
    public static ResolverResult Ogcd(
        ActionCatalogKey key,
        WeaveTiming weave = WeaveTiming.Asap,
        ActionTarget? target = null,
        ConfirmPolicy confirm = ConfirmPolicy.AwaitServer,
        bool prePull = false) =>
        ResolverResult.Execute(new(
            key, ActionKind.Ogcd, ActionLane.Ogcd, target ?? ActionTarget.CurrentTarget,
            Weave: weave, Source: key.Value, ConfirmPolicy: confirm, PrePull: prePull));

    /// <summary>构造药水 intent：ActionKind.Potion、ActionLane.Ogcd、目标为自身。
    /// key 应指向 catalog 里 Kind 为 Potion 的条目；该条目把 CanonicalId 声明为 0 时，
    /// 具体吃哪瓶药由宿主按玩家职业与用户配置决定，作者不需要也不应该知道物品 id。</summary>
    public static ResolverResult Potion(ActionCatalogKey key, WeaveTiming weave = WeaveTiming.Asap) =>
        ResolverResult.Execute(new(
            key, ActionKind.Potion, ActionLane.Ogcd, ActionTarget.Self,
            Weave: weave, Source: key.Value));
}
