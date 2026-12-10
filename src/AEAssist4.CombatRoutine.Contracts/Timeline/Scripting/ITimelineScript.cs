namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 受控 C# 时间轴扩展脚本契约：由宿主或 L4 离线校验器在可回收隔离上下文中实例化，
/// 仅可通过只读帧快照与受限上下文接口交互，禁止直接访问游戏内存、IO、网络或并发原语。
/// </summary>
public interface ITimelineScript
{
    /// <summary>进入战斗上下文（战斗开始或倒计时开始）时回调一次。</summary>
    void OnFightStart(ITimelineScriptContext context);

    /// <summary>阶段状态机切换到新阶段时回调一次。</summary>
    void OnPhaseEnter(string phaseId, ITimelineScriptContext context);

    /// <summary>每个已发布战斗帧回调一次（稳态热路径，应避免托管堆分配）。</summary>
    void OnFrame(in CombatFrame frame, ITimelineScriptContext context);

    /// <summary>离开战斗上下文或卸载脚本时回调一次。</summary>
    void OnFightEnd(ITimelineScriptContext context);

    /// <summary>求值时间轴 JSON 中引用的脚本条件（<c>kind: "script"</c>, <c>entry: name</c>）。</summary>
    bool EvaluateCondition(string name, in CombatFrame frame, ITimelineScriptContext context) => false;

    /// <summary>执行时间轴 JSON 中引用的脚本动作（<c>kind: "script"</c>, <c>entry: name</c>）。</summary>
    void ExecuteAction(string name, in CombatFrame frame, ITimelineScriptContext context) { }
}
