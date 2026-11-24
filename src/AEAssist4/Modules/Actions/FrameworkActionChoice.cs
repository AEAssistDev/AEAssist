using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Actions;

/// <summary>框架选中的动作及其已锁定的对象目标。</summary>
internal readonly record struct FrameworkActionChoice(
    ActionIntent Intent, uint ActionId, long CastTimeMs = 0, ResolvedActionTarget? Target = null);
