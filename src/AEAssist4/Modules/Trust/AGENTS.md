# Trust — 亲信战友、副本辅助器与机制避险

命名空间 `AEAssist4.Trust`（`Modules/` 不入命名空间）；完整架构设计、算法细节与复审导航见 `docs/trust-module.md`。

## 本目录顶层类型

- `TrustModuleStartup` — `[Module]` 实现 `IModuleStartup`：无环注册模块内全部单例，将 `TrustCombatCoordinator` 严格转发为 `ITrustCombatFrameConsumer` 与 `ITrustRadarStateSource` 同一单例实例，并注册 `TrustModule` 为 `IModule`。

## 直属子目录

| 子目录 | 职责 |
|---|---|
| `Geometry/` | 可行走域与求解几何基础设施：`ArenaBounds`（`IWalkableDomain`）、`RollingWalkablePatch`（`16×16` 走廊位图 + 无 Navex 凸包降级）、`HazardPrimitive`（复用 `AoeShapeMath` 1-Lipschitz SDF）、`GoalSpec`、`SolverWorkspace`（预分配零 GC 工作区）。 |
| `Solver/` | 三级混合几何避险求解器：`HybridAvoidanceSolver`（L0 Horizon-Safe + 解析中轴播种 → L1 粗栅格 64-bit `SafeTimeMask` SIPP 踩尾穿行 → L2 局部投影梯度精修 + 切线拉直 + `Ambiguous` 边界投影 + 窄缝重搜）与 `SolverResult` / `SolverConfig` / `SolverPlayerState`。 |
| `Cooperative/` | 高难队友协同与双模态引擎：`PartyModeProfile`（`NpcTrustMode` / `HumanPartyMode`）、`AllyKinematicsTracker`、`CooperativeHazardResolver`（SRD 含反向逼近修正与三态状态机 + 0.4s 迟滞锁）、`RoleAnchorPriority`（分散 Voronoi 破对称）、`StackAnchorGoal`（0.8y 死区）、`TowerOccupancyTracker`（占用锁）、`KnockbackPreImage`（解析逆像 + 免疫 Buff 门控）。 |
| `Navigation/` | 宏观与微观运动协调：`MacroNavexController`（Navex IPC 规划与无 Navex 降级）、`RollingPatchSampler`（折线 `±2.0y` 免费预填 + 每帧 `<= 8` 探针限流）、`MovementArbiter`（`UserManualOverride > MicroSolver > MacroNavex` 与 `RMIWalk` 互斥握手）。 |
| `Config/` | 三层正交配置与迁移：`TrustSettings`（`DutyRunPlan` / `RadarUiSettings` / `CoopSettings`）、`DungeonManifest`（1 Territory = 1 JSON）、`BuiltInDungeonCatalog`、`DungeonManifestMigrator`（严格 `N→N+1` 单步迁移）、`LegacyTrustConfigMigrator`（旧配置离线语义抽取，强制丢弃路点/`|Y|>=200`/内联脚本）。 |
| `Flow/` | 副本自动感知与流程状态机：`AutoHazardSensor`（`CastLocation`/`CastRotation` + `IMemApiData.TryGetActionGeometry` + `OnlineDataCenter`）、`DutyCycleOrchestrator`（选本/战备/排本/掷骰/退本外层循环）、`DungeonFlowEngine`（语义检查点步骤机、开箱、交互与 `NavigateToStep`）、`PrepAndRecoveryService`、`StuckWatchdog`（3s 微偏 → 7s 重算 → 180s 退本）、`TrustTimelineScriptBridge`（复用 `AEAssist4.Timeline.Scripting` 进本前预编译 + 1.0ms 熔断）。 |
| `Bridge/` | 宿主双轨接入与 `WorldHints` 桥接：`TrustCombatCoordinator`（Priority 5 同步帧协调器）、`TrustFrameUpdater`（Priority 10 `IFrameworkUpdate` 脱战/宏观驱动）、`TrustWorldHintsChannel`、`TrustSolverHintsAdapter`、`CompositeWorldHintsProvider`（Trust 激活独占 / 回退 `BossModRebornWorldHintsAdapter`）。 |
| `Ui/` | 浮岛设置页与独立 2D 战术雷达：`TrustModule`（主窗口 4 页签，`ModuleOrder.Trust = 185`）、`RadarRenderSnapshot` / `RadarSnapshotDoubleBuffer`（双缓冲零分配快照）、`TrustRadarOverlayRenderer`（`[Service(typeof(IUiOverlayRenderer))]`，5 层 `DrawListChannelsScope` + `UiRadarCanvas` + 克制 3D 投影）。 |

## 必守不变量与红线

1. **零瞬移合规**：生产路径严禁 `SetPos` / `SetPosition`；移动仅走 `IMemApiMovement`（`RMIWalk` 合法输入）或 `IMemApiNavigation`（Navex）；开箱与交互仅沿地面走过去经 `IMemApiWorldInteraction` 执行。
2. **单线程亚毫秒零 GC**：`TrustCombatCoordinator`、`AutoHazardSensor`、`CooperativeHazardResolver` 与 `HybridAvoidanceSolver` 热路径必须单线程同步、0 B 堆分配、Release 单帧 `< 0.5ms`；严禁 `Task.Run`/后台线程（`AEAS0010`）与裸 `Stopwatch`（`AEAS0008`，耗时预算走 `IComputeClock`）。
3. **`Ambiguous` 窄缝保护**：FFXIV AOE 受击为 0y 质点；粗格仅单原语吞没才标死，多原语联合标 `Ambiguous` 交 L2 校验；等待点与走廊航点须经 `ProjectAmbiguousCellPoint` 外推至活跃危险外，SIPP 节点扩展强制 `tDepart = max(arrival, interval.Start)`。
4. **`RMIWalk` 互斥握手**：切微观移动前必须先调 `IMemApiNavigation.MoveStop()` 进入 `MovementOwner.HandoverPending` 并确认 `CurrentPlanId == 0` 才允许写入 `IMemApiMovement`；用户手动抢占松键后保持 `0.4s` 迟滞，脱险后微观保持 `>= 0.5s` 再交回宏观，落点死区限幅 `0.25~0.40y`。
5. **解耦 `!IsPaused` 与采样保活**：`ITrustCombatFrameConsumer` 在 `CombatRoutineService.RunFrame` 中不得挂在 `!IsPaused` 门控内（暂停战斗循环不可冻结避险与雷达）；启用 Trust 或雷达时必须通过 `SetTrustActiveSampling` 抑制脱战精简采样。
6. **互斥独占 `IWorldHintsProvider`**：内置求解器激活时由 `CompositeWorldHintsProvider` 独占 `WorldHints` / `ExecutionHostState` 写入权，禁止叠加外部 BMR 双重 `HoldCasts` / `ForceCancelCast`；未激活时无缝回退 BMR。
7. **防击退免疫门控与 PvP 保护**：仅观测到真实免疫 StatusId（`1209`/`160`/`2663`/`1722`/`2345`）上身且覆盖击退时刻才豁免击退位移；`TrustFrameUpdater` 与 `TrustRadarOverlayRenderer` 均须在 `Configuration.ShouldDisableInPvp` 为真时静默退出并释放控制权；`Draw()` 只读快照，严禁求解或发 Navex IPC。
8. **脚本安全与零破坏 ABI**：禁止 JSON 内联 C#，扩展脚本仅允许经 `TrustTimelineScriptBridge` 预编译独立 `.cs` 文件；不改动 `IDalamudHost` / `AEAssist4.Loader`，保持 `CombatRoutineContractVersion = 2` 向后兼容。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -namespace AEAssist4.CombatRoutine.Tests.Trust
node tools/check-ui-copy.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
```
