using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 辅助口径（信息项，不作门禁）：按技能来源识别 AoE 施放，用于"剔除 AoE 施放差距后"的 R。
/// 判据是 <see cref="BardActionTag.Aoe"/>：来源 id 能经模拟技能表映射到 <see cref="BardAction"/> 且带 Aoe 标签。
/// DoT 等状态来源（id 不在动作表）一律不算 AoE。
/// </summary>
public static class AoeDamageFilter
{
    /// <summary>来源技能 id 是否为 AoE 动作（按动作表的 Aoe 标签）。</summary>
    public static bool IsAoeSource(uint sourceId)
    {
        if (!SimulatedActionSpecs.TryGetBardActionKey(sourceId, out var key))
            return false;
        if (!BardActions.TryParseKey(key, out var action))
            return false;
        return (BardActions.Of(action).Tags & BardActionTag.Aoe) != 0;
    }

    /// <summary>威力合计，只计非 AoE 来源（单体动作与 DoT 状态）。</summary>
    public static double NonAoePotency(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var sum = 0d;
        foreach (var damage in log)
        {
            if (!IsAoeSource(damage.SourceId))
                sum += damage.Potency;
        }

        return sum;
    }
}

