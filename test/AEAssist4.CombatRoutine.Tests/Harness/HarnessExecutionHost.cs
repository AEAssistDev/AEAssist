using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 测试用动作执行宿主：Freeze 返回固定目标，ValidateLive/Request 可编程，统计请求次数。
public sealed class HarnessExecutionHost : IActionExecutionHost
{
    public bool Accept { get; set; } = true;
    public ContractErrorCode ValidationError { get; set; }
    public int Requests { get; private set; }
    public ResolvedActionTarget Target { get; private set; }
    public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => new(ContractErrorCode.None, 10, ResolvedActionTarget.ForObjectId(7));
    public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target) => ValidationError;
    public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) { Requests++; Target = target; return Accept; }
}
