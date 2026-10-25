namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// P4 的三个 plan。**顺序只用于诊断枚举，不进基因组**——plan 层是结构，不占权重槽位。
/// </summary>
public enum BardPlanId : byte
{
    /// <summary>爆发：至少三件爆发开关就绪，或爆发窗已开。</summary>
    Burst,
    /// <summary>刷新 DoT：任一条 DoT 进刷新窗口，且目标可攻击。</summary>
    DotRefresh,
    /// <summary>为队友支援窗口留爆发：窗口临近、还没进窗口、至少一件开关就绪。</summary>
    HoldForPartyBuff,
}
