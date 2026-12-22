# 亲信战友、副本辅助器与机制避险模块（Trust）

本模块（目录 `src/AEAssist4/Modules/Trust/`，命名空间 `AEAssist4.Trust`）为 AEAssist4 提供合法零瞬移的自动刷本编排（亲信战友 `Trust` / 副本辅助器 `DutySupport` / 常规 `DutyFinder`）、宏观 Navex + 微观内置双层导航、单线程零分配三级混合几何避险求解、高难队友协同 SRD 状态机，以及独立 2D 战术雷达与 3D 贴地指引。

## 1. 总体分层架构

模块以**双轨帧驱动**接入宿主：战斗帧内（Priority 5）完成机制感知、协同裁决、混合求解、ACR `WorldHints` 推送与雷达快照填充；脱战与宏观帧（Priority 10）驱动刷本循环、单局流程机、走廊地形采样与运动主权仲裁；UI 浮层经 `IUiOverlayRenderer` 只读消费双缓冲快照。

```mermaid
flowchart TD
    subgraph P5["Priority 5: 战内同步帧 (解耦 !IsPaused)"]
        Frame["CombatFrame (含 CastLocation / CastRotation / IsNpcBuddy)"]
        Sensor["AutoHazardSensor + OnlineDataCenter + IMemApiData"]
        Coop["AllyKinematicsTracker + CooperativeHazardResolver (SRD三态)"]
        Solver["HybridAvoidanceSolver (L0 / L1-SIPP / L2)"]
        Coord["TrustCombatCoordinator (ITrustCombatFrameConsumer + ITrustRadarStateSource)"]
        Channel["TrustWorldHintsChannel + TrustSolverHintsAdapter"]
        Composite["CompositeWorldHintsProvider (独占 Trust / 回退 BMR)"]
        Sched["CombatScheduler (23 职业 ACR 零改动)"]
        Frame --> Coord
        Coord --> Sensor --> Coop --> Solver --> Coord
        Coord --> Channel --> Composite --> Sched
    end

    subgraph P10["Priority 10: 脱战/宏观帧 (TrustFrameUpdater)"]
        Cycle["DutyCycleOrchestrator (选本/战备/排本/掷骰/退本)"]
        Flow["DungeonFlowEngine (语义检查点/开箱/交互/StuckWatchdog)"]
        Macro["MacroNavexController (Navex 28 IPC / 无 Navex 降级)"]
        Patch["RollingPatchSampler + RollingWalkablePatch (24x24y 限流位图)"]
        Arbiter["MovementArbiter (User > Micro > Macro + HandoverPending)"]
        Cycle --> Flow --> Macro --> Arbiter
        Coord -. "LatestMicroRequest" .-> Arbiter
        Patch -. "WalkableDomain" .-> Coord
        Flow --> Patch
    end

    subgraph UI["浮岛 UI 与雷达渲染 (IUiOverlayRenderer)"]
        DoubleBuf["RadarSnapshotDoubleBuffer (零分配双缓冲)"]
        Radar["TrustRadarOverlayRenderer (ImGuiEx 5层矢量 + 克制3D投影)"]
        Panel["TrustModule (主窗口4页签 + /ae trust)"]
        Coord -. "仅雷达开启时写入" .-> DoubleBuf --> Radar
    end

    subgraph MemApi["Framework/MemApi 底层接缝 (零改动 IDalamudHost)"]
        M1["IMemApiMovement (RMIWalk Hook / 零 SetPos)"]
        M2["IMemApiNavigation (MemApiNavigation: Navex IPC 白名单)"]
        M3["IMemApiDutyControl (AgentDawn / AgentDawnStory / ContentsFinder)"]
        M4["IMemApiWorldInteraction (脱战实体 / InteractWithObject)"]
        M5["IMemApiData.TryGetActionGeometry (Lumina Action 几何)"]
    end

    Arbiter --> M1
    Arbiter --> M2
    Macro --> M2
    Patch --> M2
    Cycle --> M3
    Flow --> M4
    Sensor --> M5
```

## 2. 双模式入口与三层正交配置模型

### 2.1 双模式入口与刷本编排

入口模式与副本拓扑解耦，由 `DutyEntryMode` 统一建模：

- **`DutyEntryMode.Trust`（亲信战友）**：面向 5.0+ 可升级队员池，通过 `TrustRosterStrategy`（`BalancedLeveling` 均衡练级 / `LowestLevelFirst` 最低等级优先 / `FixedRoster` 固定编队）由 `DutyCycleOrchestrator` 动态计算 3 人阵容并经 `IMemApiDutyControl`（`AgentDawn`）发起排本。
- **`DutyEntryMode.DutySupport`（剧情辅助器）**：面向 2.0–7.x 固定剧情阵容，经 `AgentDawnStory` 直接发起排本。
- **`DutyEntryMode.DutyFinder`（常规任务搜索器）**：支持 `DutyQueueOptions`（解限 `UnrestrictedParty`、等级同步 `LevelSync`、最低装等 `MinimalItemLevel`、关闭超越之力 `SilenceEcho`）与自动确认进本弹窗。

外层循环 `DutyCycleOrchestrator` 维护 `DutyCycleState`（`SelectingDuty` → `Preparing` → `Queueing` → `WaitingForMatch` → `EnteringDuty` → `RunningDuty` → `PostDutyLooting` → `WaitingExitDelay` → `LeavingDuty` → `CooldownBetweenRuns` → `Finished`），进本前由 `PrepAndRecoveryService` 自动执行最强装备、暗物质自修 / NPC 修理与魔晶石精炼，局内补吃食物/精炼药/军票经验卷轴，通关后自动按 `TrustLootRule` 掷骰并在地面补开宝箱后延迟退本。

### 2.2 三层正交配置模型

| 层级 | 核心类型 | 职责与演进规则 |
|---|---|---|
| 第 1 层：用户刷本方案 | `TrustSettings`（挂 `Configuration.Trust`）、`DutyRunPlan`、`LevelBandDutyRule`、`RadarUiSettings`、`CoopSettings` | 决定入口模式、亲信编队、按等级段自动切本、目标次数、修理/消耗品/开箱/退本与协同/雷达偏好；`Configuration.Normalize()` 自动兜底，雷达默认关闭（`RadarUiSettings.Enabled = false`）。 |
| 第 2 层：副本拓扑清单 | `DungeonManifest`、`DungeonCheckpoint`、`ArenaBoundsDto`、`BuiltInDungeonCatalog`、`DungeonManifestMigrator` | 遵循 **1 Territory = 1 JSON**，仅保存语义检查点（`PullAnchor`、`Interactable`、`BossArena`、`Shortcut`）与场地几何，不手写走廊逐米路点（走廊连通交由 Navex）。版本演进严格执行 `N → N+1` 单步链式迁移（`IDungeonManifestMigrationStep` / `DungeonManifestV1ToV2MigrationStep`）。 |
| 第 3 层：机制覆写与扩展脚本 | `MechanicOverrideRule`（`ManifestRoleFilter` / `ManifestModeFilter`）、`AutoHazardSensor`、`TrustTimelineScriptBridge` | 约 80% 常规机制由 `AutoHazardSensor` 基于 `EntitySnapshot.CastLocation` / `CastRotation` + `IMemApiData.TryGetActionGeometry` + `OnlineDataCenter` 自动推导；仅例外机制在单文件内按职能/模式过滤覆写。复杂特殊机关与脚本禁止内联进 JSON，统一经 `TrustTimelineScriptBridge` 引用独立 `.cs` 文件并复用 `AEAssist4.Timeline.Scripting` 在**进本前同步预编译**，叠加 `IComputeClock` 单帧 `1.0ms` / 连续 5 帧耗时熔断与可回收 ALC 释放。 |

### 2.3 旧版配置离线语义抽取与合规风控红线

`LegacyTrustConfigMigrator` 提供旧版 `TrustConfig` JSON 的离线语义迁移：

- **抽取项**：`BossAreas` 场地边界、`NeedAddDangerAreaList` 白名单、`NeedIgnoreWhenAutoAddDangerArea` 黑名单、`MonsterSpellNeedAvoidList` 与机制语义规则，映射为新版 `DungeonManifest`。
- **强制丢弃项**：全部旧 `SetPos` 步进路点、全部 `|Y| >= 200` 高空/地底违规坐标（`DisallowedAltitudeThresholdYalms = 200f`）、JSON 内联 C# 脚本以及与宿主时间轴冲突的 `BossTriggerLines`，并在 `LegacyMigrationReport` 完整统计计数与告警。

**合规与防卡死红线**：
1. 生产路径**零 `SetPos` 瞬移**（含开箱、交互与死亡回跑均沿地面合法移动）。
2. 移动落点统一施加 `0.25~0.40y` 到达死区（`MovementArbiter.ArrivalDeadbandYalms`）防止高频微调抽搐。
3. 交互与开箱走 `IMemApiWorldInteraction`（`TargetSystem->InteractWithObject` + `SelectYesno` 确认），并由 `DungeonFlowEngine` 控制最大尝试次数与状态切换；支持运行时游标热跳 `DungeonFlowEngine.NavigateToStep`。
4. `StuckWatchdog` 实现三段式合规自救（默认参数）：连续无进展 `3.0s` 进入 `MicroDeflect`（偏转 `~35°` + 可选合法跳跃并向局部缓存上报受阻方向）→ `7.0s` 进入 `NavexReplan`（冷却 `6.0s` 触发宏观重算）→ `180.0s` 进入 `AbortAndRequeue` 请求优雅退本重排。

## 3. 宏观 Navex + 微观内置双层导航与运动主权仲裁

### 3.1 走廊滚动可行走位图（`RollingWalkablePatch` & `RollingPatchSampler`）

迷宫走廊缺乏手写 `ArenaBounds`，且 Navex 每次空间查询 IPC 存在诊断日志与 `DtNavMeshQuery` 分配开销，禁止在 Boss 战或走廊内每帧高频查询数十个候选点。模块采用限流局部地形缓存方案：

- **位图结构**：`RollingWalkablePatch` 以玩家量化格为锚点维护 `16 × 16 = 256` 格（单格 `1.5y`，总计 `24y × 24y`）状态位图（`Unknown` / `Walkable` / `Blocked`）；跨格时原地平移保留有效采样，按 `IMemApiNavigation.SessionEpoch` 变化整块失效清零，全程零堆分配。
- **免费预填（0 额外空间 IPC）**：`RollingPatchSampler` 直接读取活跃 `Navex.Plan.GetInfo` 的剩余路径折线，以 `±2.0y` 胶囊预填走廊主干为 `Walkable`。
- **限流脏格探针**：每帧严格上限 `<= 8` 次 `QueryGroundContains`（默认 `DefaultMaxProbesPerFrame = 6`）补采周边未知格；战内稳态下每帧 IPC 降至 `<= 2` 次。
- **落点终检**：L0 解析落点仅在命中 `Unknown` 或边界格时触发 `1` 次 `Contains + HasLineOfSight` 终检，失败立即标墙（`Blocked`）并回落 L1。
- **无 Navex 降级**：当 Navex 未安装或地图未就绪时自动切换降级域——使用最近 32 点历史足迹胶囊 + 队友与怪物坐标保守凸包（外扩 `1.5y`）+ 位移受阻方向 `3.0s` 软障碍，不掉崖也不顶墙死循环。

### 3.2 单一运动主权仲裁器（`MovementArbiter`）

`MovementArbiter` 保证任意帧最多只有一个移动写入源，避免 AEAssist4 本地移动输入与 Navex 的 `RMIWalk` Hook 发生同帧双写竞争：

- **优先级顺序**：`UserManualOverride`（用户手动按键抢占，松键后维持 `0.4s` 迟滞锁） `>` `MicroSolver`（内置几何避险） `>` `MacroNavex`（`MacroNavexController` 驱动 Navex 宏观寻路或无 Navex 直线降级）。
- **`RMIWalk` 互斥握手（`HandoverPending`）**：当主权从 `MacroNavex` 切向 `MicroSolver` 时，先调用 `IMemApiNavigation.MoveStop()` 并进入 `MovementOwner.HandoverPending`，待确认 `IMemApiNavigation.CurrentPlanId == 0` 后才允许 `IMemApiMovement` 写入本地移动输入。
- **防抖回交**：脱离危险后保持 `MicroSolver` 至少 `0.5s`（`DefaultMicroHoldAfterClearSec`）且无活跃 AOE 才交回 `MacroNavex`，避免走廊边缘反复启停抖动。

## 4. 三级混合几何求解器（L0 / L1-SIPP / L2）

FFXIV 角色受击判定为 **0y 质点**（仅地形边缘/掉崖碰撞存在约 `0.5y` 体积），因此 `0.6~1.0y` 夹缝天然可站立（默认硬安全裕度 `SafetyMarginYalms = 0.25y`，软安全裕度 `0.75y`，快照缓冲 `SnapshotCushionSec = 0.45s`）。

`HybridAvoidanceSolver` 复用 `SolverWorkspace`（预分配全部数组，按 `CellGeneration` 与 `SearchGeneration` 懒清零）与 `Contracts/Geometry/AoeShapeMath` 的 1-Lipschitz 精确 SDF，严格单线程同步执行、热路径 **0 B 堆分配**、Release 单帧预算 **`< 0.5ms`**：

| 层级 | `SolveTier` | 算法机制与护栏 |
|---|---|---|
| **L0 原地与解析直解** | `L0Stay` / `L0Analytic` | **Horizon-Safe 闸门**：原地驻留须满足未来 `L0HorizonSafeSec >= 6.0s` 全波次安全且满足 `GoalSpec`；直解落点到达后须满足 `L0MinDwellSec >= 1.5s` 驻留。<br>**解析中轴播种**：对 `Donut` 内环与近邻/相交原语对直接注入解析中轴点、切点与法向偏移候选，防止窄月环与双圆夹缝被粗栅格遗漏。<br>**动态分流**：只要存在移动/旋转原语或错开多波次（如 Exaflare），强制跳入 L1，杜绝 L0 近视走入死胡同。 |
| **L1 粗栅格 SIPP 时空走廊** | `L1CoarseSipp` | **1-Lipschitz 单原语判据**：粗格步长 `1.5~2.0y`，仅当**单个原语**满足 `SDF(center) <= -(R_cell + ε)` 时才将对应时间 bit 标死；多原语联合覆盖或部分擦边标为 `IsAmbiguous = true` 保留可通交由 L2 精查。<br>**64-bit 时空位图与 SIPP**：`CoarseCell.SafeTimeMask` 每 bit 代表 `0.25s`（覆盖 `16s`，动态原语按 `±0.25s` 保守膨胀），压缩为连续 `SafeInterval` 后以 `(CellIndex, IntervalId)` 展开 SIPP 搜索（上限 `MaxSippExpandedNodes = 2048`）；状态转移取 `tDepart = max(arrival, interval.Start)` 显式支持**原地等待并踩尾穿入刚爆区域**，终点强制满足 `TerminalDwellSec >= 1.5s`。 |
| **L2 局部精修与切线拉直** | `L2AnalyticRefined` | 在 L1 走廊内按 `CoarseCell.HazardMask`（O(1) 宽相剔除）执行局部投影梯度精修（可达 `0.01y` 级贴边精度）与任意角切线拉直。<br>**`Ambiguous` 边界保护**：对位于 `Ambiguous` 粗格的等待点与走廊航点统一调用 `ProjectAmbiguousCellPoint` 在进入至离开时间窗内做解析外推投影并钳位可行走域，防止粗格中心擦边落入活跃波次。<br>**窄缝重搜**：若 L2 证实某窄缝不可通，将对应粗格边写入 `BlockedEdges` 并推进 `SearchGeneration` 局部重搜（最多 `MaxNarrowGapRetries = 2` 轮）。 |

无可行步行逃生解时返回 `SolveTier.Unavoidable`，供上层抑制无效读条打断并转向减伤/疾跑策略。

## 5. 高难队友协同引擎

### 5.1 双模态自动判定（`PartyModeProfile`）

`TrustCombatCoordinator` 依据 `IMemApiDuty.IsHighEndDuty` 与 `PartyMemberSnapshot.IsNpcBuddy` 零配置自动切分模式：

- **`PartyPlayMode.NpcTrustMode`**：4 人亲信/剧情辅助本自动启用。硬避险（自动 AOE 与规则禁区）始终最高优；在安全域内叠加 `GoalSpec.CreateNpcOracleGoal` 软势场引导接近存活 NPC（默认 `DistanceWeight = 0.15f < NpcOracleWeight = 0.35f`，保持净吸引梯度）。
- **`PartyPlayMode.HumanPartyMode`**：真人小队与高难副本自动启用，强制关闭 `NpcOracleGoal`（权重恒为 `0`），全量启用 SRD 三态协同、分散锚点优先级、分摊死区与踩塔占用锁。

### 5.2 三类危险归属与 SRD 三态状态机

危险原语按 `HazardCertainty` 分为 `DeterministicStatic`（固定地板/读条）、`SelfOwnedBait`（自身引导）与 `AllyOwnedDynamic`（队友引导，如 MT 扇形/直线顺劈）。

对 `AllyOwnedDynamic`，`AllyKinematicsTracker` 实时追踪队友位置、速度、角速度与受控/死亡标志，`CooperativeHazardResolver` 计算逃生所需时间与 SRD（Safe Retreat Deadline）截止线：

- **结算时刻对齐**：尚未进入生效窗取 `StartSec`，进行中读条窗（`StartSec <= nowSec`）对齐至 `EndSec`（`AutoHazardSensor` 亦将读条/点名统一编码为末段结算窗 `[impactSec, impactSec + 0.35s]`）。
- **反向逼近速率修正**：根据队友清理速率 `r_clear`（正=带离，负=朝己方逼近）计算有效逃生速度 `v_eff = max(v_min, v_self + min(0, r_clear))`，队友反向冲来时显著提前撤离截止线；若起手即物理不可步行逃脱，置 `UnavoidableByWalking` 抑制无效断条抽搐。
- **三态流转**：
  1. **`TrustOwner`（信任站桩）**：`now < t_SRD - alertLead` 且引导者存活未受控、未反向冲来时豁免该硬禁区，保持读条与身位输出。
  2. **`AlertPrepare`（预备滑步）**：进入 `[t_SRD - 1.0s, t_SRD]`（亲信模式 `0.8s`）且外推未自然清除时**不打断读条**，输出 `PreferredSlidecastDir` 供滑步/瞬发窗口顺势外移。
  3. **`FallbackEvade`（硬兜底撤离）**：越过 `t_SRD`、引导者阵亡/受控或反向逼近余量不足时升级为硬禁区，允许触发 `ForceCancelCast` 逃离，并施加 `0.4s` 迟滞锁（`SrdHysteresisSec`）防撤出边界瞬间反复横跳。

### 5.3 四类专项协同原语

| 场景 | 实现类型 | 核心机制 |
|---|---|---|
| 分散（Spread） | `RoleAnchorPriority` | 确定性让位等级：读条法系(50) > 读条治疗(45) > 近战(40) > 坦克(35) > 非读条法系(30) > 非读条治疗(25) > 远敏(10)；同级按 Voronoi 半平面分边，重合时以 `EntityId` 偏序破对称，消除双人互让撞车。 |
| 分摊（Stack） | `StackAnchorGoal` | 优先对齐副本约定集合点（点名携带者偏离 `> 1.5 × radius` 时回退分摊组加权质心），并在有效半径内扣除 `0.8y` 死区（`DefaultDeadbandInsetYalms`），已在死区内保持原地零打断。 |
| 踩塔（Towers） | `TowerOccupancyTracker` | 静态优先级 `MT > ST > H1 > H2 > D1 > D2 > D3 > D4` + 占用锁定观测：队友在塔内持续停留 `> 0.4s` 且速度 `< 0.5y/s` 即锁定该塔归属，其余成员自动补空塔。 |
| 击退（Knockback） | `KnockbackPreImage` | 对定向（`Directional`）与径向（`RadialFromOrigin`）击退求闭式逆像安全域；**免疫门控红线**：仅当真实观测到 5 个防击退免疫 StatusId（`1209` 亲疏自行、`160` 沉稳咏唱、`2663` 原初的解放、`1722` 超硬化、`2345` 失传坚壁）之一上身且剩余时间覆盖击退时刻才豁免位移。 |

## 6. 独立 2D 战术雷达与 3D 贴地指引

- **`AEAssist4.ImGuiEx` 通用绘图原语**：
  - `DrawListChannelsScope`（`Safety/`）：值类型 `using` 封装 `ChannelsSplit` / `ChannelsMerge`（带 `try/catch/throw` 异常安全保护与幂等合并），满足 `AEAS0009` 与 `AEAS0014`。
  - `UiRadarCanvas`（`Controls/`）：纯逻辑世界 ↔ 画布坐标映射（`RadarOrientationMode` 支持北朝上/相机朝上、缩放、仅乘一次 `ImGuiHelpers.GlobalScale`）与通用形状顶点光栅辅助，可独立进入无头单测。
- **双缓冲零分配解耦**：`TrustCombatCoordinator` 仅在 `IsRadarVisible` 为真时写入 `RadarSnapshotDoubleBuffer`（`RadarRenderSnapshot` 预分配定长数组）；`TrustRadarOverlayRenderer`（`[Service(typeof(IUiOverlayRenderer))]`）在 `Draw()` 内只读消费，严禁执行任何求解计算或 Navex IPC。
- **5 层矢量通道与克制 3D 投影**：
  - `ChannelTerrain(0)`：Boss 场地边界或 `RollingWalkablePatch` 走廊墙体轮廓；
  - `ChannelHazards(1)`：时序分级危险区（`<1.5s` 强预警 / `1.5~4s` 中预警 / `>4s` 淡预览）；
  - `ChannelCoopOverlay(2)`：协同三态差异化着色（`TrustOwner` 虚线浅色 / `AlertPrepare` 高亮脉冲 / `FallbackEvade` 实心高危）；
  - `ChannelPlanAndIntent(3)`：L1/L2 路径折线、SIPP 等待环、最终落点、滑步箭头与近战身位扇区；
  - `ChannelEntities(4)`：Boss 面向、队友分层分色与自身朝向锥。
  - 3D 世界投影经 `IMemApiWorldProjection` 仅绘制**最终落点环**与**紧急撤离线**两项，避免视野遮挡。
- **浮岛规范与 UI 回归**：推 `IslandTheme.Push()` + `UiWindow.Begin("###ae4_trust_radar")`，PvP 区域经 `Configuration.ShouldDisableInPvp` 自动隐藏，默认关闭（可通过主窗口「亲信战友」页或 `/ae trust radar` 独立启停）；主窗口 4 页签与独立雷达浮窗已纳入模拟器 `--ui-test` 的 `MainWindowAndHostModulesSuite` 自动化布局与截图回归。

## 7. 宿主集成、DI 装配与红线契约

### 7.1 双轨每帧管线与 `!IsPaused` 解耦

- **Priority 5（`CombatRoutine`）**：`CombatRoutineService.RunFrame` 在帧采样发布后、调度器决策前同步调用 `ITrustCombatFrameConsumer.OnCombatFramePublished`（即 `TrustCombatCoordinator`）。该入口**独立于 `!IsPaused` 门控**，暂停战斗循环不会冻结自动避险与 2D 雷达；同时通过 `MemApiCombatFrameSnapshotSource.SetTrustActiveSampling(RequiresFullFrameSampling)` 抑制脱战精简采样，避免走廊切波次丢帧。
- **Priority 10（`UpdatePriorities.TrustFrameUpdate`）**：`TrustFrameUpdater`（`[Service]` 实现 `IFrameworkUpdate`）在脱战或 ACR 暂停态持续驱动外层刷本循环、单局流程机、走廊地形采样与 `MovementArbiter`，并在 PvP 区域自动静默释放所有移动主权。

### 7.2 `IWorldHintsProvider` 互斥独占与 ACR 零改动兼容

`CompositeWorldHintsProvider`（`[Service(typeof(IWorldHintsProvider))]`）统一汇聚两条通道：
1. 内置通道 `TrustWorldHintsChannel`：由 `TrustSolverHintsAdapter` 将 `SolverResult` 无分配映射为 `WorldHints` 与 `WorldHintsFrameOutput`（驱动 `ExecutionHostState` 的 `HoldCasts` / `ForceCancelCast` / `MaxCastTimeMs` / `KnockbackAtMs` / `IsDashSafe` 等）。
2. 外部回退通道 `BossModRebornWorldHintsAdapter`（`IExternalWorldHintsSource`）：包装既有 `BossModRebornIpc`。

**互斥原则**：当内置 Trust 求解器激活时独占 `WorldHints` 与宿主执行控制权（不叠加 BMR 双重 `HoldCasts`/`ForceCancelCast`）；未激活时无缝回退外部 BMR。全部 23 个职业 ACR 无需修改一行代码即可自动遵守滑步窗、断条避险、禁危险突进与防击退协同。

### 7.3 DI 无环装配、ABI 零破坏与 5 项 `IMemApi*` 接缝

- **无环 DI 装配**：`TrustModuleStartup`（`[Module]` 实现 `IModuleStartup`）集中注册全部内部单例，并将 `TrustCombatCoordinator` 严格转发为 `ITrustCombatFrameConsumer` 与 `ITrustRadarStateSource` 同一实例；主窗口页 `TrustModule` 排序为 `ModuleOrder.Trust = 185`；宿主命令经 `HostCommandService` 暴露 `/ae trust [on|off|radar|status|step <n>]`。
- **零破坏 ABI 契约**：`IDalamudHost` 与 `src/AEAssist4.Loader/` 零改动；`CombatRoutineContractVersion` 保持 `Current = 2` / `MinSupported = 1`（`HeaderAndSnapshots` 仅向后兼容新增 `PartyMemberSnapshot.IsNpcBuddy`、`EntitySnapshot.CastLocation`、`EntitySnapshot.CastRotation` 3 个 `init` 属性）。
- **5 项 `IMemApi*` 接缝与分析器边界**：
  1. `IMemApiMovement` / `MemApiMovement`：主线程 `RMIWalk` Hook（合法输入，降级 `SetRotation` + `/automove`，标注 `[SuppressMessage("AEAssist4", "AEAS0010")]` 与既有捕获 Hook 一致）。
  2. `IMemApiNavigation` / `MemApiNavigation`：Navex 28 项 IPC 网关，受 `HostBoundaryInvariantsAnalyzer`（`AEAS0014`）定向白名单放行 `GetIpcSubscriber`。
  3. `IMemApiDutyControl` / `MemApiDutyControl`：`AgentDawn` / `AgentDawnStory` / `ContentsFinder`、自动确认、退本、过场、掷骰、最强装备/修理/精炼。
  4. `IMemApiWorldInteraction` / `MemApiWorldInteraction`：脱战安全枚举宝箱/机关/出口/修理 NPC 与 `TargetSystem->InteractWithObject` / `SelectYesno` 交互。
  5. `IMemApiData.TryGetActionGeometry` / `MemApiData`：读取 Lumina `Action` 的 `CastType` / `EffectRange` / `XAxisModifier` / `Range` / `TargetArea` / `OmenId`。

## 8. 复审导航与离线验证指南

### 8.1 按目录快速阅读路径

| 阅读目的 | 优先阅读路径 |
|---|---|
| 模块边界与红线速览 | `src/AEAssist4/Modules/Trust/AGENTS.md`、`TrustModuleStartup.cs` |
| 宿主双轨接入与 `WorldHints` 桥接 | `src/AEAssist4/Modules/Trust/Bridge/`（`TrustCombatCoordinator`、`TrustFrameUpdater`、`CompositeWorldHintsProvider`、`TrustSolverHintsAdapter`） |
| 几何原语、滚动位图与三级求解器 | `src/AEAssist4/Modules/Trust/Geometry/`、`Solver/HybridAvoidanceSolver.cs`、`Solver/SolverResult.cs` |
| 高难队友协同 SRD 与专项原语 | `src/AEAssist4/Modules/Trust/Cooperative/`（`CooperativeHazardResolver`、`AllyKinematicsTracker`、`PartyModeProfile`、`RoleAnchorPriority`、`StackAnchorGoal`、`TowerOccupancyTracker`、`KnockbackPreImage`） |
| 宏观 Navex 与运动主权仲裁 | `src/AEAssist4/Modules/Trust/Navigation/`（`MovementArbiter`、`MacroNavexController`、`RollingPatchSampler`） |
| 配置模型、迁移与刷本/单局流程机 | `src/AEAssist4/Modules/Trust/Config/`、`Flow/`（`DutyCycleOrchestrator`、`DungeonFlowEngine`、`AutoHazardSensor`、`StuckWatchdog`、`TrustTimelineScriptBridge`） |
| 2D 雷达与浮岛主界面 | `src/AEAssist4.ImGuiEx/Safety/DrawListChannelsScope.cs`、`Controls/UiRadarCanvas.cs`、`src/AEAssist4/Modules/Trust/Ui/` |
| 底层接缝与离线替身 | `src/AEAssist4/Framework/MemApiInterface/IMemApi{Movement,Navigation,DutyControl,WorldInteraction}.cs`、`src/AEAssist4/Framework/MemApi/MemApi*.cs`、`test/AEAssist4.Simulator.Mocks/MockMemApi*.cs` |

### 8.2 `MechanicAvoidanceDriver` 三大闭环与本地验证命令

`test/AEAssist4.CombatRoutine.Tests/Trust/MechanicAvoidanceDriver.cs` 与 `MechanicAvoidanceEndToEndTests.cs` 串联真实 `SimulatedCombatWorld`（含原生 `TryCancelCast` 与 `CastLocation`/`CastRotation`）、`MockMemApi*`、求解/协同/仲裁链路与真实 `CombatRoutineService`（含读条法系与近战模板），覆盖三组全链路闭环回归：

1. **多波次 Exaflare + `0.8y` 窄缝 SIPP 穿尾闭环**：验证 0 吃伤、等待踩尾穿入已炸波次并站入 `0.8y` 窄缝、Release 单帧 `< 0.5ms` 与稳态核心热路径 **0 B** 堆分配。
2. **狭长弯曲走廊 Navex 交接与降级闭环**：验证 `MacroNavex → HandoverPending → MicroSolver → MacroNavex` 零双写、0 越界、探针 `<= 8/帧` 且战内稳态 `<= 2/帧`，以及无 Navex 保守凸包降级 0 IPC 零吃伤。
3. **高难队友协同与亲信双模态闭环**：验证 MT 拉走顺劈全程 `TrustOwner` 零位移零断条；MT 发呆经 `AlertPrepare` 至 `FallbackEvade` 触发真实 `TryCancelCast` 逃离；MT 反向逼近（`ClearingRate < -2.0 y/s`）显著提前触发兜底撤离；以及 `NpcTrustMode` 自动识别 + `NpcOracleGoal` 净吸引梯度服从硬避险。

```powershell
# 1. 构建宿主与测试工程（Debug / Release 均须显式指定 Platform=x64）
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64

# 2. 运行全部 Trust 单元测试与 Release 延迟/零分配闭环门禁
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -namespace AEAssist4.CombatRoutine.Tests.Trust

# 3. 校验 UI 文案、AGENTS 规则链预算与离线模拟器 UI 自动化（含亲信战友页与 2D 雷达浮窗）
node tools/check-ui-copy.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
dotnet build test/AEAssist4.Simulator -c Debug -p:Platform=x64
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ui-test
```
