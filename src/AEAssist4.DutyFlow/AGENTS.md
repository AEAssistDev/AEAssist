# AEAssist4.DutyFlow — 通用副本流程状态机纯库

独立纯计算库（`net10.0` / `x64`，命名空间 `AEAssist4.DutyFlow`）：零 Dalamud、零 Core、零 Mechanics、零 Contracts 依赖，仅引用编译期分析器 `AEAssist4.Analyzers`。

## 本目录顶层类型

- `DutyFlowSchema.cs` — `*.flow.json` 纯数据模型与源生成 `DutyFlowJsonContext`。
- `DutyFlowValidator.cs` — 严格静态校验器（空节点、非有限坐标、相邻跳距衔接、全图 `Y=0` 塌缩、环路/断链/职能参数校验）。
- `DutyFlowCatalog.cs` — 目录驱动扫描、校验与基于 SHA-256 哈希的被动热重载（无硬编码路径、无后台线程）。
- `DutyFlowContracts.cs` — `DutyFlowContext`、64 位 `GameObjectId` 的 `DutyFlowActor`、三态 `DutyFlowPortResult`、`IDutyFlowPort` 及状态/失败枚举。
- `DutyFlowEngine.cs` — 单一纯数据驱动状态机（`Idle → RunningNode → CombatHold → Interacting → WaitingTransition → Completed / Failed`）。
- `DutyCycleOrchestrator.cs` — 亲信/剧情辅助器/常规排本外层进退本状态机（`IDutyCyclePort`）。
- `PrepAndRecoveryPlanner.cs` — 装备推荐/修理/精炼/消耗品战备状态机（`IDutyPrepPort`，须经 `IsRepairConfirmed` / `IsMateriaExtractionConfirmed` 真实确认）。
- `StuckWatchdog.cs` — 确定性三段式防卡死看门狗（3s 微偏 → 7s 重算 → 180s 中止，零墙钟依赖）。

## 约束与验证

- 所有类型均为纯被动 `Tick(in ...)`：无后台线程、无可变静态状态、无墙钟依赖。
- `Stop()` / `Reset()` 必须彻底清空活跃文档、节点索引、64 位交互目标与等待态。
- `SelectYesno` 必须依赖 `IDutyFlowPort.TryConfirmSelectYesNo(bool)` 三态结果；无回调或失败显式进入 `Failed`，绝不静默跳过。

```powershell
dotnet build src/AEAssist4.DutyFlow -c Debug -p:Platform=x64
```
