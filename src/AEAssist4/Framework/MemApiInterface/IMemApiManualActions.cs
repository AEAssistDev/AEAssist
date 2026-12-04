using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.MemApi;

// 仅为已验明来自热栏的普通技能提供拦截；接收方拒绝时继续交给游戏。
public interface IMemApiManualActions
{
    void SetCapture(Func<ManualActionPress, bool>? capture);
}

// 按键瞬间锁定变化后的技能、原始槽位动作和目标，等待期间不跟随选中目标。
public readonly record struct ManualActionPress(
    uint BaseActionId, uint ActualId, bool IsGcd, ResolvedActionTarget Target,
    ulong PlayerId, uint TerritoryId, JobId Job, long PressedAtMs)
{
    internal const long LifetimeMs = 3_000;
}
