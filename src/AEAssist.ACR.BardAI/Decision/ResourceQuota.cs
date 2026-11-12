namespace AEAssist.ACR.BardAI.Decision;

/// <summary>资源类别：周期配额按语义分类，不携带动作标识。</summary>
public enum QuotaResource : byte
{
    /// <summary>两条持续伤害的刷新机会。</summary>
    DotRefresh = 0,

    /// <summary>诗心存量。</summary>
    Repertoire = 1,

    /// <summary>灵魂之声存量。</summary>
    SoulVoice = 2,

    /// <summary>爆发冷却与充能。</summary>
    BurstCooldown = 3,
}

/// <summary>
/// 一个周期内的单项配额：某类资源在给定相位保留多少单位。
/// 纯值，不进 <c>PlannerState</c>、不进 Contracts；动作身份由离线臂按语义特征
/// 从事实表查出后注入，不写在这个类型里。
/// </summary>
/// <param name="Resource">资源类别。</param>
/// <param name="PhaseMs">相位：周期起点的毫秒偏移。</param>
/// <param name="Amount">配额量（整数单位）。</param>
public readonly record struct ResourceQuota(QuotaResource Resource, long PhaseMs, int Amount)
{
    /// <summary>空配额不产生任何动作步。</summary>
    public bool IsEmpty => Amount <= 0 || PhaseMs < 0;
}
