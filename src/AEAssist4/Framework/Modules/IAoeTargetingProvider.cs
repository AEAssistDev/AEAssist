using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.Modules;

// ACR 的AoE收益评估入口，宿主负责回调门控与异常隔离。
public interface IAoeTargetingProvider
{
    /// <summary>只评估，不提交动作；没有可用AoE、回调不可用或失败时返回默认值。</summary>
    AoeTargetingDecision SelectAoeTarget(in CombatFrame frame, AoeTargetingContext targets, long epoch);
}
