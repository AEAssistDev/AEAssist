namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// ResolverResult 构造 helper：提供 Gcd/Ogcd/Potion 的统一 intent 构造。
/// deadline 为 null（resolver 路径，由宿主按窗口决定），容量与关闸不由意图声明（走宿主策略）。
/// </summary>
public static class IntentBuild
{
    /// <summary>构造 GCD 意图（默认当前目标）；<paramref name="prePull"/> 为 true 时允许在倒计时预拉窗口内提交。</summary>
    public static ResolverResult Gcd(ActionCatalogKey key, ActionTarget? target = null, bool prePull = false) =>
        ResolverResult.Execute(new(key, ActionKind.Gcd, ActionLane.Gcd, target ?? ActionTarget.CurrentTarget, PrePull: prePull));

    /// <summary>构造 oGCD 意图（默认当前目标、<see cref="WeaveTiming.Asap"/>）；爆发类增益可传 <see cref="WeaveTiming.SecondHalf"/>。</summary>
    public static ResolverResult Ogcd(
        ActionCatalogKey key,
        WeaveTiming weave = WeaveTiming.Asap,
        ActionTarget? target = null,
        ConfirmPolicy confirm = ConfirmPolicy.AwaitServer,
        bool prePull = false) =>
        ResolverResult.Execute(new(
            key, ActionKind.Ogcd, ActionLane.Ogcd, target ?? ActionTarget.CurrentTarget,
            Weave: weave, Source: key.Value, ConfirmPolicy: confirm, PrePull: prePull));

    /// <summary>构造药水意图（<see cref="ActionKind.Potion"/>、自身目标）；<c>CanonicalId</c> 为 0 时由宿主按职业与配置解析物品 ID。</summary>
    public static ResolverResult Potion(ActionCatalogKey key, WeaveTiming weave = WeaveTiming.Asap) =>
        ResolverResult.Execute(new(
            key, ActionKind.Potion, ActionLane.Ogcd, ActionTarget.Self,
            Weave: weave, Source: key.Value));
}
