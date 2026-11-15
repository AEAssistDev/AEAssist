using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

// 真机世界探针的宿主接口。
//
// 抽这一层的理由与仓库里其他窄口子一致：`CombatRoutineService` 是 **public** 类型，
// 它的构造函数参数不能是 internal 的诊断实现；而探针又是"可关掉的旁路"，
// 测试与将来别的宿主需要一个能整体替换的落点。实现是 `WorldProbe`（`[Service(typeof(IWorldProbe))]`）。
public interface IWorldProbe
{
    /// <summary>一帧结束时调用。实现必须自行隔离异常，绝不能把异常抛回战斗链。</summary>
    void ObserveFrame(in CombatFrame frame, IReadOnlyDictionary<string, SettingValue>? settings = null);

    /// <summary>一次动作真的交给游戏之后调用；记录提交瞬间的原始读数。</summary>
    void ObserveUse(in ActionIntent intent, uint actualId, in ResolvedActionTarget target, ActionUseResult result, in CombatFrame frame,
        IReadOnlyDictionary<string, SettingValue>? settings = null);

    /// <summary>一次提交在 `ValidateLive` 被挡下时调用；`rangeCheck` 是本次射程/视线判定的结果。</summary>
    void ObserveBlocked(string code, in ActionIntent intent, uint actualId, in ResolvedActionTarget target, in CombatFrame frame, ActionRangeCheck rangeCheck,
        IReadOnlyDictionary<string, SettingValue>? settings = null);

    /// <summary>会话结束前调用（日志 sink 还活着的时候）。</summary>
    void FlushSummary();
}
