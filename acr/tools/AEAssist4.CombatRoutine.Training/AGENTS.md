# CombatRoutine Training — 通用训练库

离线训练与保真测量的公共库：只放与职业无关的口径与算法，职业 id 由 `FidelityProfile` 注入。被 `AEAssist4.BardAI.Trainer`、`AEAssist4.CombatRoutine.Fidelity` 与 `AEAssist4.CombatRoutine.Tests` 引用。

两半：直属文件是保真测量（日志 vs 世界的事件级对齐、认证、CSV 读写），`Host/` 是训练宿主（把模拟世界与 Core 生产调度器接成可分段推进的机器）。两半都不认职业 id。

## 目录

- 直属 `FidelityProfile.cs` — 职业事实：DoT 状态、自动攻击 id、认证 buff 集合。
- `JobPacks.cs` — 运行期把诗人/机工职业包注册进 `JobPackRegistry`（训练库本身仍不认职业 id）。
- `Profiles/` — 机制 profile 契约与哈希（`MechanicsProfileManifest` / `MechanicsProfileHash`，从 `AEAssist4.Simulation` 迁入）。
- `FidelityEvents.cs` — 日志事件与窗口记录（cast / DoT 窗口 / 跳 / 伤害 / 死亡 / buff 区间 / proc 归因）。
- `FidelityReplayFacts.cs` — 重放共用口径：状态 guid 偏移、滞留队列原因。
- `FidelityMeasurement.cs` — 日志与世界的事件级对齐（cast / DoT 窗口 / 全局跳 / buff 区间）。
- `FidelityStrictMatcher.cs` — 严格一对一认证匹配器（precision / recall 分开）。
- `FidelityCastLedger.cs` — 原始 cast 证据（目标 actor、包号、源行号）。
- `FidelityCertification.cs` — 认证门判据与四态结果。
- `CsvTable.cs` — 训练日志的 CSV 表读写。
- `Host/` — 训练宿主（见下节）。

## `Host/`：训练宿主

- `WorldExecutionHost.cs`：`IActionExecutionHost` 实现，把 `Freeze / ValidateLive / Request` 接到世界上；目标解析、射程、就绪全部问世界。
- `WorldFramePump.cs`：世界 + 调度器 + 发布器。`RunEventDriven` 按世界的停点（事件批 / 提前入队的出手 / 倒计时归零）推进，每个停点求值一次，是训练与评估的新时序；`Run` 保留为固定步长入口（旧读数与逐步对照用）。动作表来自 `IRotationCallbackHost.ActionCatalog`。
- `EpisodeSplit.cs` / `EpisodeTraceRecord.cs` / `EpisodeTraceWriter.cs` / `PairedStats.cs`：episode 分区、JSONL 轨迹记录与配对统计，只依赖 BCL。
- `RepositoryRoot.cs`：从 `AppContext.BaseDirectory` 向上找 `AEAssist4.sln`，供随源码走的配置与语料定位。

依赖 Core + Contracts + Simulation；只引用职业包数据面（`AEAssist4.JobPack.*`，供 `JobPacks.RegisterAll` 转发），不引用任何生产者包（`AEAssist.ACR.*`），也不引用 Simulator。

### 新职业训练器需要自备

1. 包与 rotation 宿主：实现 `IRotationCallbackHost`（动作目录、resolver、plan 请求），把包的状态投影接到调度器。
2. 场景：世界铺法（目标、队伍、初始资源）、episode 分区与随机种子。
3. KPI 与门禁：指标采样、参考侧读数、阈值。
4. 日志/语料入口：下载、缓存、重放与对账。
5. CLI：子命令与参数校验。

### 拆分顺序

已抽出：执行宿主、帧推进、episode 分区/轨迹/配对统计、仓库根。
下一批可抽：`EpisodeSuite`、`LeadTimeAnalyzer`、`TrainingPerturbation` 里不依赖诗人状态的部分，配合 `IEpisodeScenario`（动作脚本 + 世界铺法）与 `ITrainingPolicyHost`（策略工厂）。搬动前先确认没有引用 `BardState` / `BardActions`。

## 约定

- 不写死任何职业 id；测量入口读 `FidelityMeasurement.Profile`，由职业适配层在启动时设置。
- 时间一律用战斗毫秒；容差是常量，改动要同步报告契约。
- 纯函数优先；不读文件、不读世界，输入由调用方构造。

```powershell
dotnet build tools/AEAssist4.CombatRoutine.Training -c Debug -p:Platform=x64
dotnet build tools/AEAssist4.BardAI.Trainer -c Debug -p:Platform=x64
```
