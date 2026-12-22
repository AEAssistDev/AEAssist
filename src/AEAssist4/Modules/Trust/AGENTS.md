# Trust — 亲信战友、副本辅助器与机制避险

命名空间 `AEAssist4.Trust`（`Modules/` 不入命名空间）；v1→v4 演进、数学口径与复审导航见 `docs/trust-module.md`，14 包覆盖矩阵见 `docs/trust-coverage-matrix.md`；纯库 SDK 见 `src/AEAssist4.Trust.EncounterSdk/AGENTS.md`，14 分区剧本包见 `trust-packs/AGENTS.md`；离线回放与可视化工作台见 `tools/AEAssist4.TrustReplay`、`tools/AEAssist4.TrustStudio`（`open-trust-studio.bat`）。

## 本目录顶层类型

- `TrustModuleStartup` — `[Module]` 实现 `IModuleStartup`：无环注册 v1–v4 单例（v2 求解/编排/异步总线 + v3/v4 `PartyPositionResolver`、`EncounterWorldTracker`、`TrustMechanicSinkAdapter`、`TrustPackLoader`、`TrustEncounterHost` 并接入 `RunBlackboardService`），将 `TrustCombatCoordinator` 转发为 `ITrustCombatFrameConsumer` 与 `ITrustRadarStateSource` 同一单例，注册 `TrustModule`。

## 直属子目录

| 子目录 | 职责 |
|---|---|
| `Async/` | v2 双轨异步基础设施：`LatencyBudgetModel`（150ms/10Hz）、`TripleBufferChannel<T>`（无锁三缓冲、零 `AEAS0011`）、`AsyncTacticalComputeHost`（唯一 `AEAS0010` 单后台线程 + EWMA/P95 $t_{\text{commit}}$）、`SyncRealtimeGuard`（`< 0.15ms` 护栏 + L0 回退）、`ITacticalComputeExecutor`、`TacticalComputeModels`。 |
| `Choreography/` | v2/v4 绝本多人联动（Layer 1/2）：`ChoreographyPrimitives`（8 类正交原语 + `SlotUptimeAffinity`）、`StrategyProfile`/`Catalog`（`Game8`/`Moogle`/`WildUnified`/`NaPf`）、`ChoreographyGraphBuilder`（L1 因果图）、`CombinatorialSlotSolver`（L2 匈牙利 + Exact B&B + Uptime 亲和与 4 条防震荡判据）。 |
| `Planner/` | v2 多阶段规划与疾跑（Layer 3/4）：`MultiStagePlanModels`、`AsyncSolverArena`（懒清零）、`AnalyticKeyframeExtractor`（Exact SDF + `0.30y` 中轴 + Chebyshev）、`MultiStageCoupledPlanner`（反向 DAG + 两级封顶网格 `1.0y/0.33y` + `128-bit` SIPP + 懒惰 CCD）、`SprintKinematicPlanner`、`TacticalPipelineKernel`。 |
| `Encounters/` | v3/v4 剧本包与源码按需运行期：`EncounterWorldTracker`（256 实体/8 队友世界视图与事件合成）、`TrustMechanicSinkAdapter`（SDK 原语与 `SlotUptimeAffinity` 零分配翻译）、`TrustScriptCompiler`（单副本按需 Roslyn 编译、安全静态扫描与 `.cache/` 哈希缓存）、`TrustPackLoadContext`/`TrustPackLoader`（优先 `TrustScripts/trust-index.json` + `Overrides/` 热重载，优雅回退 `TrustPacks/pack-index.json` 可回收 ALC）、`TrustEncounterHost`（挂接 `RunBlackboardService`、`PartyPositionResolver`、多攻略同步与 `1.0ms`×5 帧熔断）。 |
| `Geometry/` | 可行走域与几何：`ArenaBounds`、`RollingWalkablePatch`（`16×16` 走廊位图 + 无 Navex 降级）、`HazardPrimitive`、`GoalSpec`、`SolverWorkspace`。 |
| `Solver/` | v1 同步三级混合求解器（兼作 L0 Reflex）：`HybridAvoidanceSolver`（L0 → L1 64-bit SIPP → L2 投影精修）与 `SolverResult`。 |
| `Cooperative/` | 高难协同与双模态：`PartyModeProfile`、`PartyPositionResolver`（8 人确定性无碰撞双射 `MT..D4` 与显式覆盖）、`AllyKinematicsTracker`、`CooperativeHazardResolver`（SRD + `0.4s` 迟滞锁）、`RoleAnchorPriority`、`StackAnchorGoal`、`TowerOccupancyTracker`、`KnockbackPreImage`（5 个免疫 Buff 门控）。 |
| `Navigation/` | 宏观与微观协调：`MacroNavexController`、`RollingPatchSampler`（折线预填 + `<= 8` 探针/帧）、`MovementArbiter`（`User > Micro > Macro` + `RMIWalk` 互斥）。 |
| `Config/` | 三层配置与迁移：`TrustSettings`（含 v2 异步/`NetworkLatencyCapMs <= 150`/流派/疾跑预留 + v4 按副本 `EncounterStrategies`）、`DungeonManifest`、`BuiltInDungeonCatalog`、`DungeonManifestMigrator`、`LegacyTrustConfigMigrator`。 |
| `Flow/` | 感知、流程与预留：`AutoHazardSensor`、`TimelineSprintReservationAdvisor`（`63.0s` 跨阶段预留）、`TrustTimelineScriptBridge`、`DutyCycleOrchestrator`、`DungeonFlowEngine`（v3/v4 优先驱动流式 C# `DungeonFlowModule` 与职能矩阵，兼容旧 JSON）、`PrepAndRecoveryService`、`StuckWatchdog`（3s→7s→180s）。 |
| `Bridge/` | 宿主双轨接入：`TrustCombatCoordinator`（P5 协调器 + v4 `TrustEncounterHost` + `cat="trust"` 含 `trust.hit.unplanned` 日志）、`TrustFrameUpdater`（P10 宏观与暂停疾跑直通）、`ChoreographyToPlannerAdapter`、`TrustWorldHintsChannel`、`TrustSolverHintsAdapter`、`CompositeWorldHintsProvider`（Trust 独占 / 回退 BMR）。 |
| `Ui/` | 浮岛设置与 2D 雷达：`TrustModule`（`ModuleOrder.Trust = 185`，按副本多攻略预设/选项覆写与 `/ae trust strat`）、`RadarRenderSnapshot`/`DoubleBuffer`（含多阶段徽章、连线带与黑板地标）、`TrustRadarOverlayRenderer`（5 层矢量、`NL-1/2/3` 黑板地标、机制阶段/流程节点与 `Async/Lag` 顶栏）。 |

## 必守不变量与红线

1. **零瞬移合规**：严禁 `SetPos` / `SetPosition`；移动仅走 `IMemApiMovement`（`RMIWalk`）或 `IMemApiNavigation`（Navex）；交互走 `IMemApiWorldInteraction`。
2. **唯一 `AEAS0010` 接缝与零 GC**：仅 `AsyncTacticalComputeHost` 单点豁免 `AEAS0010`（`MaxSolverConcurrency = 1`，后台禁触 Dalamud/MemApi/ImGui/`Configuration`，`Dispose` 禁 `Join`）；主线程 ↔ 后台仅走 `TripleBufferChannel<T>`（零 `AEAS0011`、0 B GC）；`SyncRealtimeGuard` `< 0.15ms`/0 B GC；计时走 `IComputeClock`（禁 `Stopwatch` `AEAS0008`）。
3. **150ms 延迟与 10Hz 口径**：`LatencyBudgetModel` 网络封顶 `150ms`、固定空间裕度 `0.20y`（禁按移速二次扩张）；急停 `<= 200ms`、连跑切边 `<= 267ms`、`ActionEffect` 穿尾 `0ms` vs 预测 `120ms`、静止/热病截断 `<= 400ms`（等 `StatusRemoved`/`ActionEffect` 或 `t_end+150ms` 解禁）、凝视 `<= 300ms` / `Return` `<= 350ms`。
4. **非阻塞疾跑与 63s 预留**：走非阻塞 `SprintScheduleRequest`；Soft 窗保护 RDM `1249` / NIN `496,1186` / 引导技（`848`/`1205`/`1827`/`1175`）与活跃读条，仅 `MandatoryHard` 进 Hard PONR（`<= 350ms`）强断条；暂停直通守热病/冻结硬闸；`TimelineSprintReservationAdvisor` 预留 `63.0s`，破锁触发 `SprintUnavailable_DegradePlan`。
5. **防震荡 8 人重绑定**：启动保护期（`< 1.2s && t_rem > 2.5s`）仅阵亡补位；被动补位须四条件硬合取（半径 `<= 1.8y`/塔半径、`||v|| <= 1.2`、非对称 `RoleRank` 驻留 `0.75s→0.45s`、空槽余量 `>= 0.30s`）；承诺期硬锁；离开原槽加 `1.5s` Tabu 锁；距离带优先连续重投影（`0.40y` 死区）。
6. **`RMIWalk` 互斥、v3 熔断与 `WorldHints` 独占**：切微观前 `MoveStop()` 至 `HandoverPending` 且 `CurrentPlanId == 0`（手操 `0.4s`、脱险 `>= 0.5s`、死区 `0.25~0.40y`）；`ITrustCombatFrameConsumer` 解耦 `!IsPaused` 且在 `SyncPhaseStateBeforeFrameConsumers` 后执行；`TrustEncounterHost` 单帧 `1.0ms`×5 帧或异常自动熔断回退 `AutoHazardSensor`；`CompositeWorldHintsProvider` 激活独占 `WorldHints`。
7. **免疫门控、PvP 与零破坏 ABI**：仅真实观测 5 个防击退 StatusId（`1209`/`160`/`2663`/`1722`/`2345`）才豁免；PvP 静默释放控制权；`Draw()` 纯只读；禁 JSON 内联 C#，不改 `IDalamudHost`/`AEAssist4.Loader`，保持 `CombatRoutineContractVersion = 2`。

## 验证

```powershell
dotnet build trust-packs/AEAssist4.TrustPacks.sln -c Release -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -parallel none -namespace AEAssist4.CombatRoutine.Tests.Trust
node tools/check-ui-copy.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
```
