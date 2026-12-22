# Trust — 亲信战友、副本辅助器与机制避险

命名空间 `AEAssist4.Trust`（`Modules/` 不入命名空间）；v1→v2 架构演进、审校裁决、数学口径与 B1–B5 复审导航见 `docs/trust-module.md`。

## 本目录顶层类型

- `TrustModuleStartup` — `[Module]` 实现 `IModuleStartup`：无环注册 v1/v2 全部单例（含 `TimelineSprintReservationAdvisor`、`StrategyProfileCatalog`、`ChoreographyGraphBuilder`、`CombinatorialSlotSolver`、`TacticalPipelineKernel`、`AsyncTacticalComputeHost`、`SyncRealtimeGuard`），将 `TrustCombatCoordinator` 严格转发为 `ITrustCombatFrameConsumer` 与 `ITrustRadarStateSource` 同一单例，并注册 `TrustModule` 为 `IModule`。

## 直属子目录

| 子目录 | 职责 |
|---|---|
| `Async/` | v2 双轨异步基础设施：`LatencyBudgetModel`（150ms 网络封顶 + 10Hz 独立建模）、`TripleBufferChannel<T>`（无锁三缓冲、零 `AEAS0011` 豁免）、`AsyncTacticalComputeHost`（唯一 `AEAS0010` 单后台线程 + EWMA/P95 前向预测 $t_{\text{commit}}$）、`SyncRealtimeGuard`（主线程 `< 0.15ms` 护栏 + L0 Reflex 回退）、`ITacticalComputeExecutor`、`TacticalComputeModels`。 |
| `Choreography/` | v2 绝本多人联动（Layer 1/2）：`ChoreographyPrimitives`（8 类领域无关零副本硬编码原语）、`StrategyProfile` / `StrategyProfileCatalog`（声明式流派 JSON：`Game8`/`Moogle`/`WildUnified`/`NaPf`）、`ChoreographyGraphBuilder`（Layer 1 因果剧本图）、`CombinatorialSlotSolver`（Layer 2 匈牙利 + Exact B&B + 4 条防震荡重绑定判据）。 |
| `Planner/` | v2 多阶段耦合求解与疾跑规划（Layer 3/4）：`MultiStagePlanModels`、`AsyncSolverArena`（后台独占 `Generation` 懒清零）、`AnalyticKeyframeExtractor`（Exact SDF + `0.30y` 中轴 + 5 步 Chebyshev `< 0.01y`）、`MultiStageCoupledPlanner`（32 点反向 DAG + 两级封顶网格 `1.0y/0.33y` + `128-bit` SIPP + 懒惰 CCD）、`SprintKinematicPlanner`（`7.8→6.0` 分段速度 + `t_PONR` + 破锁降级）、`TacticalPipelineKernel`。 |
| `Geometry/` | 可行走域与基础几何：`ArenaBounds`（`IWalkableDomain`）、`RollingWalkablePatch`（`16×16` 走廊位图 + 无 Navex 凸包降级）、`HazardPrimitive`（复用 `AoeShapeMath` 1-Lipschitz SDF）、`GoalSpec`、`SolverWorkspace`。 |
| `Solver/` | v1 同步三级混合求解器（兼作 v2 `SyncRealtimeGuard` L0 Reflex 内核）：`HybridAvoidanceSolver`（L0 Horizon-Safe/解析中轴 → L1 64-bit SIPP → L2 局部投影精修与 `Ambiguous` 边界保护）与 `SolverResult` / `SolverConfig` / `SolverPlayerState`。 |
| `Cooperative/` | 高难队友协同与双模态：`PartyModeProfile`（`NpcTrustMode` / `HumanPartyMode`）、`AllyKinematicsTracker`、`CooperativeHazardResolver`（SRD 含反向逼近修正 + 0.4s 迟滞锁）、`RoleAnchorPriority`、`StackAnchorGoal`、`TowerOccupancyTracker`、`KnockbackPreImage`（解析逆像 + 免疫 Buff 门控）。 |
| `Navigation/` | 宏观与微观运动协调：`MacroNavexController`、`RollingPatchSampler`（折线 `±2.0y` 免费预填 + 每帧 `<= 8` 探针限流）、`MovementArbiter`（`UserManualOverride > MicroSolver > MacroNavex` 与 `RMIWalk` 互斥握手）。 |
| `Config/` | 三层正交配置与迁移：`TrustSettings`（含 v2 `AsyncSolverEnabled`、`NetworkLatencyCapMs` 硬钳 `[0,150]`、`ActiveStrategyProfileId`、`AutoSprintEnabled`、`SprintReservationEnabled`）、`DungeonManifest`、`BuiltInDungeonCatalog`、`DungeonManifestMigrator`（`N→N+1`）、`LegacyTrustConfigMigrator`。 |
| `Flow/` | 感知、流程与预留：`AutoHazardSensor`、`TimelineSprintReservationAdvisor`（`63.0s` 跨阶段最短下界预留 + 破锁降级）、`TrustTimelineScriptBridge`（预编译 `.cs` + `ITrustChoreographySink`/`ITrustChoreographyScript` + `1.0ms` 熔断）、`DutyCycleOrchestrator`、`DungeonFlowEngine`、`PrepAndRecoveryService`、`StuckWatchdog`（3s→7s→180s）。 |
| `Bridge/` | 宿主双轨接入：`TrustCombatCoordinator`（Priority 5 双轨协调器）、`TrustFrameUpdater`（Priority 10 宏观与暂停态安全冲刺直通）、`ChoreographyToPlannerAdapter`（L1+L2→L3 零分配桥接）、`TrustWorldHintsChannel`、`TrustSolverHintsAdapter`（含 4 项特殊机制信号）、`CompositeWorldHintsProvider`（Trust 独占 / 回退 BMR）。 |
| `Ui/` | 浮岛设置与 2D 战术雷达：`TrustModule`（`ModuleOrder.Trust = 185`）、`RadarRenderSnapshot` / `RadarSnapshotDoubleBuffer`（零分配双缓冲，含 `RadarStageWaypoint[16]` 与 `RadarTetherLink[16]`）、`TrustRadarOverlayRenderer`（5 层矢量、`1→2→3` 徽章、`Async/Lag` 与冲刺状态顶栏、克制 3D 投影）。 |

## 必守不变量与红线

1. **零瞬移合规**：生产路径严禁 `SetPos` / `SetPosition`；移动仅走 `IMemApiMovement`（`RMIWalk`）或 `IMemApiNavigation`（Navex）；交互仅走 `IMemApiWorldInteraction`。
2. **唯一 `AEAS0010` 接缝与无锁零 GC**：全模块仅 `AsyncTacticalComputeHost` 单点豁免 `AEAS0010`（`MaxSolverConcurrency = 1`，后台禁触 Dalamud/MemApi/ImGui/`Configuration`，`Dispose` 禁在框架线程 `Join`）；主线程 ↔ 后台仅走 `TripleBufferChannel<T>`（零 `AEAS0011` 豁免、0 B GC）；主线程 `SyncRealtimeGuard` `< 0.15ms`/0 B GC；耗时度量统一走 `IComputeClock`（禁裸 `Stopwatch` `AEAS0008`）。
3. **150ms 延迟与 10Hz 物理口径**：`LatencyBudgetModel` 网络硬封顶 `150ms`、固定空间硬裕度 `0.20y`（禁按移速二次扩张）；急停 `<= 200ms`、连续跑动切边 `<= 267ms`、`ActionEffect` 穿尾 `0ms` vs 预测 `120ms`、静止/热病截断 `<= 400ms`（等 `StatusRemoved`/`ActionEffect` 或 `t_end + 150ms` 解禁）、凝视 `<= 300ms` / `Return` `<= 350ms`。
4. **非阻塞疾跑与 63s 跨阶段预留**：疾跑仅走非阻塞 `SprintScheduleRequest`（严禁阻塞下游 `Mitigation`/防击退/GCD）；Soft 窗保护 RDM `1249` / NIN `496,1186` / 引导技（`848`/`1205`/`1827`/`1175`）与活跃读条，仅 `MandatoryHard` 进 Hard PONR（`<= 350ms`）强断条抢交；暂停直通 `TryExecutePausedSprintDirect` 严守热病/冻结硬闸；`TimelineSprintReservationAdvisor` 沿 `PhaseGraph` 最短下界预留 `63.0s`，破锁须触发 `SprintUnavailable_DegradePlan`。
5. **防震荡 8 人重绑定（4 条硬判据）**：启动保护期（`t_elapsed < 1.2s && t_rem > 2.5s`）仅阵亡补位；被动补位期须四条件硬合取（核心半径 `<= 1.8y`/塔半径、`||v|| <= 1.2 y/s`、非对称 `RoleRank` 驻留 `0.75s→0.45s`、空槽可达余量 `>= 0.30s`）；承诺锁死期硬锁；离开原槽施加 `1.5s` 单向 Tabu 锁；距离带偏移优先连续重投影（`0.40y` 死区）。
6. **`RMIWalk` 互斥、解耦 `!IsPaused` 与 `WorldHints` 独占**：切微观前须 `MoveStop()` 至 `HandoverPending` 且 `CurrentPlanId == 0`（手操松键 `0.4s`、脱险保持 `>= 0.5s`、死区 `0.25~0.40y`）；`ITrustCombatFrameConsumer` 解耦 `!IsPaused` 且在 `SyncPhaseStateBeforeFrameConsumers` 后运行，启用时开 `SetTrustActiveSampling`；`CompositeWorldHintsProvider` 激活时独占 `WorldHints`，未激活回退 BMR。
7. **防击退免疫、PvP 保护与零破坏 ABI**：仅真实观测 5 个免疫 StatusId（`1209`/`160`/`2663`/`1722`/`2345`）覆盖击退时刻才豁免；PvP 静默释放控制权；`Draw()` 纯只读；禁 JSON 内联 C#，不改 `IDalamudHost`/`AEAssist4.Loader`，保持 `CombatRoutineContractVersion = 2`。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -parallel none -namespace AEAssist4.CombatRoutine.Tests.Trust
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.Trust.UltimateBenchmarkTests
node tools/check-ui-copy.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
```
