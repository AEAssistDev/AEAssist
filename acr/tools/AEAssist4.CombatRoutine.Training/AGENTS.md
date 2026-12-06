# AEAssist4.CombatRoutine.Training — 通用训练与保真公共库

职业无关的离线训练宿主与事件级保真测量库，被 `AEAssist4.BardAI.Trainer`、`AEAssist4.CombatRoutine.Fidelity`、`AEAssist4.CombatRoutine.AcrTests` 与 `AEAssist4.CombatRoutine.Benchmarks` 引用。

工程依赖宿主 `AEAssist4`、`Simulation`、`Contracts`、`ImGuiEx` 以及四个职业内容包（`AEAssist4.JobPack.Bard` / `Machinist` / `WhiteMage` / `Warrior`，仅用于 `JobPacks.RegisterAll()` 注册）；不引用任何生产入口包（`AEAssist.ACR.*`）或 `AEAssist4.Simulator`。

## 直属类型

- `JobPacks`：`RegisterAll()` 将诗人、机工士、白魔法师、战士四个职业包注册进 `JobPackRegistry`（`JobPacks.cs:13-19`）。
- `FidelityProfile`：由职业适配层注入的事实配置（DoT 状态、自动攻击 ID、认证 buff 集合）。
- `FidelityEvents`：日志事件与窗口纯值记录（cast / DoT 窗口 / 跳 / 伤害 / 死亡 / buff 区间 / proc 归因）。
- `FidelityReplayFacts`：重放共用口径（状态 guid 偏移、滞留队列原因）。
- `FidelityMeasurement`：日志与模拟世界的事件级对齐。
- `FidelityStrictMatcher`：严格一对一外部认证匹配器（precision / recall 分开统计）。
- `FidelityCastLedger`（含 `FidelityCastLedgerRow`、`FidelityCastLedgerOutcome`）：原始施法对账表。
- `FidelityCertification`（含 `Status`）：四态认证门判据。
- `BardWorldGaugeExtensions`：世界层诗人量谱只读扩展辅助。

## 目录

| 目录 | 职责 |
|---|---|
| `Host/` | 职业无关训练宿主：`WorldExecutionHost`（`IActionExecutionHost` 接世界）、`WorldFramePump`（`RunEventDriven` 事件驱动停点推进与 `Run` 固定步长推进）、`RepositoryRoot`（以 `AEAssist.ACR.sln` 定位 ACR 根与 `host-fixtures/`）、`PumpTiming`、`ReplicaReplay`、`DeterministicRandom`、`EpisodeSplit`、`EpisodeTraceRecord`、`EpisodeTraceWriter`、`PairedDelta`、`PairedStats`、`RatioBootstrap`、`RatioSummary` |
| `Profiles/` | 机制 profile 契约与哈希校验：`MechanicsProfileManifest`、`MechanicsProfileHash` |

## 本地约定

- 测量逻辑不写死职业 ID，运行时由职业适配层配置 `FidelityMeasurement.Profile`。
- 时间单位统一为战斗毫秒；容差常量与报告契约同步维护。
- `RepositoryRoot.Find()` 向上查找 `AEAssist.ACR.sln`（含单仓下 `acr/AEAssist.ACR.sln` 形态），找不到即抛 `DirectoryNotFoundException`（`Host/RepositoryRoot.cs:12-28`）。
- 测量函数保持无文件 IO、无副作用，输入由调用方构造。

## 验证

```powershell
dotnet build acr/tools/AEAssist4.CombatRoutine.Training -c Debug -p:Platform=x64
dotnet build acr/tools/AEAssist4.BardAI.Trainer -c Debug -p:Platform=x64
```
