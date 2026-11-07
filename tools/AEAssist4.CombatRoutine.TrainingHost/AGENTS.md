# AEAssist4.CombatRoutine.TrainingHost — 通用训练宿主

职业无关的训练宿主：把 `SimulatedCombatWorld`、Core 生产调度器（`CombatScheduler` + `CombatFramePublisher`）和 `IActionExecutionHost` 接成可分段推进的机器。新职业训练器复用这一层，只提供自己的包、场景与 KPI。

依赖 Core + Contracts + Simulation；**不引用任何 ACR 包**，也不引用 Simulator。

## 目录

- `WorldExecutionHost.cs`：`IActionExecutionHost` 实现，把 `Freeze / ValidateLive / Request` 接到世界上；目标解析、射程、就绪全部问世界。
- `WorldFramePump.cs`：世界 + 调度器 + 发布器；`Run` 按 100ms 推进、同帧多次求值，可选 `onFrame` / `stop` / `afterAdvance`。动作表来自 `IRotationCallbackHost.ActionCatalog`。
- `EpisodeSplit.cs` / `EpisodeTraceRecord.cs` / `EpisodeTraceWriter.cs` / `PairedStats.cs`：episode 分区、JSONL 轨迹记录与配对统计，只依赖 BCL。
- `RepositoryRoot.cs`：从 `AppContext.BaseDirectory` 向上找 `AEAssist4.sln`，供随源码走的配置与语料定位。

## 新职业训练器需要自备

1. 包与 rotation 宿主：实现 `IRotationCallbackHost`（动作目录、resolver、plan 请求），把包的状态投影接到调度器。
2. 场景：世界铺法（目标、队伍、初始资源）、episode 分区与随机种子。
3. KPI 与门禁：指标采样、参考侧读数、阈值。
4. 日志/语料入口：下载、缓存、重放与对账。
5. CLI：子命令与参数校验。

## 拆分顺序

已抽出：执行宿主、帧推进、episode 分区/轨迹/配对统计、仓库根。
下一批可抽：`EpisodeSuite`、`LeadTimeAnalyzer`、`TrainingPerturbation` 里不依赖诗人状态的部分，配合 `IEpisodeScenario`（动作脚本 + 世界铺法）与 `ITrainingPolicyHost`（策略工厂）。搬动前先确认没有引用 `BardState` / `BardActions` / `BardTuning`。

## 验证

```powershell
dotnet build tools/AEAssist4.CombatRoutine.TrainingHost -c Debug -p:Platform=x64
dotnet build tools/AEAssist4.BardAI.Trainer -c Debug -p:Platform=x64
```
