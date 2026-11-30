using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Framework.Automation;

// 副本动作及其用于调度和确认的实际 ID、咏唱时长与冻结目标。
internal readonly record struct DutyActionChoice(ActionIntent Intent, uint ActionId, long CastTimeMs, ResolvedActionTarget Target, bool WaitForGcd);
