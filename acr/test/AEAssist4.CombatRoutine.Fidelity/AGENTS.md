# AEAssist4.CombatRoutine.Fidelity — 事件级保真度与数据门禁测试

将日志事件重放进模拟世界并逐事件对账，同时覆盖数据管道、职业事实哈希一致性、搜索空间、优先模型与自对弈测试。通用保真测量/对齐/认证实现来自 `AEAssist4.CombatRoutine.Training`，本工程承载诗人场景、配置与断言。

工程引用宿主 `AEAssist4`、`Simulation`、`Contracts`、`ImGuiEx` 与 ACR 侧 `BardAI`、四个 `JobPack.*`、`BardAI.Trainer`、`BardAI.Research`、`CombatRoutine.Training`、`CombatRoutine.DataPipeline`。

## 直属类型

- **基础与注册**：`JobIds`（含 `StatusTable` / `ActionTable` / `ObjectTable` / `FixtureStatusTable` / `ItemTable`）、`JobPackRegistration`（`ModuleInitializer` 注册四职业包）、`ConsoleCaptureCollection`。
- **保真重放与认证**：`DirectWorldReplayTests`、`FidelityCastLedgerTests`、`FidelityCertificationTests`、`FidelityCertificationBuilderTests`、`FidelityStrictMatcherTests`、`FidelityGateTests`、`AddTargetTests`、`SecondTargetTests`、`TargetClassificationTests`。
- **事实与数据管道**：`FactsReconciliationTests`、`FactsDotClockTests`、`AxesConsensusTests`、`PartyBuffsTests`、`FflogsBardActorPickerTests`、`FflogsOfflineReadTests`、`JobProfileTests`、`ReferencePipelineTests`、`LearnedFactAlignmentTests`、`Top20AuditTests`、`Top20EnvironmentTests`、`Top20ScoreTests`。
- **规划、搜索与自对弈**：`HardSetTests`、`LeagueStoreTests`、`LearnedCrnTests`、`MatchLedgerTests`、`PfspSamplerTests`、`PriorityFactsTests`、`PriorityModelTests`、`PriorityTableCandidateProfileTests`、`PriorityTableTests`、`RegretProposalTests`、`ResponseSolveOptionTests`、`SearchSpaceTests`、`SelfPlayMatchTests`、`WindowPlacerTests`。

## 目录

| 目录 | 职责 |
|---|---|
| `Scenarios/` | `brd-ids.json`：测试用诗人状态/动作/对象 ID 表，随输出复制并由 `JobIds` 加载 |

## 关键门禁语义

- **重放排队语义**（`DirectWorldReplayTests`）：GCD 窗口内的 oGCD 只等动画锁而非 GCD 转好；GCD 仍等 GCD 转好；动画锁始终生效。
- **目标落点隔离**（`AddTargetTests`、`SecondTargetTests`）：小怪单目标 DoT（7406/7407/3560）与第二敌对目标（`boss2`）路由默认不合并、不串目标。
- **状态与直伤对账**（`FidelityGateTests`）：日志读取器覆盖技能表建模的全部自身状态（125/128/2692/2964/3861/3862/3863 与三首歌）；直伤与自动攻击分轨、直伤锚定施法时刻而非伤害时间戳、未建模动作保留逐事件列表（`Unmapped` / `UnmappedByAction`）、单条世界事件不可重复配对。
- **Top20 审计与评分**（`Top20AuditTests`、`Top20ScoreTests`、`Top20EnvironmentTests`）：缺失缓存/字段落排除并附 reason 而不补 0；报告级聚类 bootstrap 取单侧下界，双跑逐字节确定且不触碰凭据文件。
- **事实对账**（`FactsReconciliationTests`）：核验各职业包暴露的 `FactsHash` 与其自身事实一致。

## 本地约定

- 全部测试仅使用临时目录，不读真实 FFLogs 缓存、不写仓库 `artifacts/`。
- `Scenarios/brd-ids.json` 提供语义名映射，测试不写死零散数字 ID。

## 验证

```powershell
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```
