using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.Automation;

// 单个可配置的辅助动作；阈值、状态或范围由其触发条件解释。
internal sealed record PhantomAction(uint Id, bool IsGcd, PhantomTrigger Trigger, uint Parameter = 0, long MinimumIntervalMs = 0)
{
    public ActionCatalogKey Key { get; } = new($"{DutyActionAutomation.KeyPrefix}{Id}");
    public bool TargetsDead => Trigger == PhantomTrigger.Raise;
}
