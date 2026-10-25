using AEAssist4.CombatRoutine.Contracts;
// 逐类型别名，避免把 MemApi 的 ActionKind 引进来源自 Contracts 的同名枚举歧义。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine;

/// <summary>目标解析结果：成功携带已解析目标，失败携带稳定错误码。</summary>
public readonly record struct TargetResolution(
    // 是否解析成功。
    bool Succeeded,
    // 失败时的稳定错误码；成功为 None。
    ErrorCode ErrorCode,
    // 已解析目标；失败为 null。
    ResolvedActionTarget? Target)
{
    /// <summary>构造成功结果。</summary>
    public static TargetResolution Success(ResolvedActionTarget target) => new(true, ErrorCode.None, target);
    /// <summary>按稳定错误码构造失败结果。</summary>
    public static TargetResolution Error(ErrorCode code) => new(false, code, null);
}
