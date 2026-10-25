namespace AEAssist4.Config;

// Update 管线优先级集中定义。越小越先执行。
// [Update(UpdatePriorities.Xxx)] 引用这些常量；新增每帧服务时在此声明，编号**追加到现有最大值之后**（2 与 4 是历史空槽，不复用）。
public static class UpdatePriorities
{
    public const int SyncContextDrain = 0;
    public const int Timer = 1;
    // 槽位 2 曾给 `MemApiParty` 的帧边界刷新用，那个适配器在 S15 整体删除了（它 17 个成员里只有
    // `All.Count` 一处调用点，见 `Framework/MemApi/AGENTS.md`）。**编号不复用**：理由与槽位 4 相同。
    public const int MemApiActionTracking = 3;
    // 槽位 4 曾给 `CombatRoutineHotkeys` 预留，但那个类从来不是 `IFrameworkUpdate`（热键在
    // `CombatRoutineService.ProcessFrame` 内部被调用），所以它一直没有实现者，常量已删除。
    // **编号不复用**：这里不再声明 4，新增的任何服务都往 7 之后排——把别的服务塞进 4 会让
    // "优先级 4 = 热键"这个已经写进文档与架构图的编号变成另一个意思。
    public const int CombatRoutine = 5;
    public const int ModuleUpdate = 6;
    // 浮层布局的节流落盘（`Framework/Windows/RotationOverlayRenderer`）：拖动窗格之后最多每
    // 500ms 写一次盘。放在 ModuleUpdate 之后是因为它**不参与任何决策**——它只把渲染器攒下的
    // 位置写进 `overlay-layout.json`，早一点晚一点不影响本帧任何结果。
    public const int OverlayLayoutFlush = 7;
}
