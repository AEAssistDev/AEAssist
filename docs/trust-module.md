# 亲信战友、副本辅助器与机制避险模块（Trust）

本模块（目录 `src/AEAssist4/Modules/Trust/`，命名空间 `AEAssist4.Trust`）为 AEAssist4 提供合法零瞬移的自动刷本编排（亲信战友 `Trust` / 副本辅助器 `DutySupport` / 常规 `DutyFinder`）、宏观 Navex + 微观内置双层导航、**v2 双轨异步高精度联合规划引擎**（主线程 `< 0.15ms` 硬实时护栏 + 专用单后台线程 Layer 1–4 绝本多人联动与多阶段时空耦合求解）、非阻塞疾跑全生命周期调度与 63s 跨阶段预留、高难队友协同 SRD 状态机、**v3 跨阶段黑板机制 SDK 与 14 分区全副本剧本包**（覆盖 1,366 Boss 模块、8 大绝境战深度精修与 103 个 2.0–7.0 流式 C# NPC 四人本流程）、**v4 全宿主共享黑板、源码优先按需单副本 Roslyn 编译与磁盘缓存、8 人确定性站位与输出保持槽位、按副本独立多攻略方案、`combat-log-v1` `cat="trust"` 诊断、FFLogs 闭环仿真（`TrustReplay`）及外部可视化工作台（`Trust Studio`）**，以及独立 2D 战术雷达与 3D 贴地指引。完整覆盖清单见 [trust-coverage-matrix.md](trust-coverage-matrix.md)。

## 1. v1 → v2 架构演进、核心改进对照与审校裁决

Trust v1 解决了常规 4 人本自动刷本、走廊 Navex 交接、单阶段 L0/L1-SIPP/L2 同步避险与高难单人 SRD 协同；但在绝本多阶段运动会（TEA / DSR / TOP / FRU）下，单线程 `< 0.5ms` 同步预算、`0.45s` 粗放快照缓冲、无跨阶段耦合与阻塞式疾跑通道无法满足物理精度与零震荡要求。v2 在**零改动 v1 底层底座**（5 项 `IMemApi*`、`RollingWalkablePatch`、`MovementArbiter`、`DungeonManifest`、`IDalamudHost`、ABI `CombatRoutineContractVersion = 2`）的前提下完成结构性升级，并通过架构交叉审校明确废弃了三类纸面工程陷阱。

### 1.1 v1 → v2 核心改进对照表

| 维度 | v1 架构现状 | v2 架构改进 | 审校裁决与废弃的纸面陷阱 | 实测指标（Release x64） |
|---|---|---|---|---|
| **执行与并发模型** | Priority 5 主线程同步跑 L0/L1-SIPP/L2（`< 0.5ms`），难以承载多阶段耦合与 8 人精确 CSP | **主线程同步实时护栏** `SyncRealtimeGuard`（`< 0.15ms`）+ **无锁三缓冲** `TripleBufferChannel<T>` + **专用单后台线程** `AsyncTacticalComputeHost`（`MaxSolverConcurrency = 1`）+ EWMA/P95 前向预测起算 $t_{\text{commit}}$ | 废弃 `MaxSolverConcurrency = 2`（双 Arena 翻倍内存并扩大 `AEAS0010` 审查面）；仅 `AsyncTacticalComputeHost` 单点豁免 `AEAS0010`，通道零 `AEAS0011` 豁免 | 主线程 `SyncRealtimeGuard` 均值 **`1.63 us`**（峰值 `4 us < 150 us`）、**`0 B`** GC；后台 3 阶段耦合+双动态连线+旋转激光均值 **`3.449 ms`**（`< 6.0 ms`）、**`0 B`** GC |
| **网络延迟与 10Hz 口径** | 单一粗放 `SnapshotCushionSec = 0.45s`，未区分急停/连续切边与 `ActionEffect` 实测解封 | `LatencyBudgetModel` 将 `RTT_cap = 150ms` 仅作网络项硬封顶，独立建模 10Hz（`100ms`）上报节拍、急停 flush、服务端抖动与固定空间硬裕度 `0.20y` | 废弃「总冗余强封 `150ms` 漏算 10Hz 切边」及「穿尾盲加 `200ms` / 写死 `50ms`」陷阱；严禁再按 $v \cdot 0.15\text{s}$ 二次扩张空间裕度 | B1–B5 双向 `150ms` + 10Hz + `0~80ms` tick 抖动下 **0 滞后真值受击**、**0 静止/朝向违例** |
| **绝本多人联动与可维护性** | 仅覆盖常规 AOE、单人分散/分摊/踩塔/击退；缺乏跨帧分身推理与 8 人组合匹配 | **三层解耦**：Core 固化 8 类零副本硬编码正交原语 + 声明式 `StrategyProfile` JSON（`Game8`/`Moogle`/`WildUnified`/`NaPf` 热切换）+ 极薄 `ITrustChoreographyScript`/`ITrustChoreographySink`；Layer 1 因果剧本图 + Layer 2 匈牙利 / Exact B&B | 废弃「按副本硬编码上万行进 Core」与「速度投影 `>3.5y/s` 抢位重绑定」（必发斜穿误让与双人礼让死锁）；落地 **4 条防震荡重绑定硬判据** | B1–B5 多流派 JSON 零代码切换；高速路过/1.0s 迟疑 **0 误让**；占错/阵亡单阶段重绑定 **`<= 1` 次**，双客户端非对称 `RoleRank` **1 步收敛 0 震荡** |
| **几何求解与时空规划** | 单阶段 1.5–2.0y 粗栅格 64-bit SIPP（16s，`0.25s/bit`），无回返等式与多阶段联合优化 | **Exact Analytic SDF + `0.30y` 极窄夹缝中轴 + 5 步 Analytic Chebyshev 爬山**（`< 0.01y`）+ 32 点反向可达 DAG DP + **两级封顶网格**（全场 `1.0y 40×40` + 局部 `0.33y 32×32`）+ `UInt128` 128-bit SIPP + 懒惰精确 CCD | **废弃手写 `Int64` 通用 2D 多边形布尔与非凸 Minkowski 和**（单圆 ~140 顶点极易池溢出/共线退化冲破 `40~100ms`）；**废弃 `0.25y` 自适应四叉树**（旋转激光扫全图退化为 25,600 格爆 L2 Cache） | `0.30y` 极窄夹缝 Chebyshev 误差 **`< 0.01y`**；`Return` 回返落点误差 **`< 0.5y`**；100% 比特级确定性复现 |
| **疾跑调度与跨阶段预留** | 无疾跑运动学规划；既有 `host.utility.3` 存在 `Freeze`/`ValidateActionLive` resolve miss 且 `PendingUtility` 队头阻塞 | 非阻塞预约器 `SprintScheduleRequest` + 双阶段职业护栏（Soft 护输出 vs Hard PONR 强断条）+ 暂停直通热病硬闸 + `TimelineSprintReservationAdvisor` `63.0s` 跨阶段最短下界预留 + 破锁 `SprintUnavailable_DegradePlan` | **废弃阻塞式 `PendingUtility` 队列**（等待 oGCD 窗时会锁死下游 `Mitigation`、防击退 `FrameworkAction` 与 GCD）；修补暂停直通口热病自杀洞；同帧前移阶段推进消除 1 帧错位 | `SprintSchedulingAndReservationTests` **15/15** 全绿；B3/B4 **0 非 PONR 吞 RDM `1249`/NIN `496`**、**0 63s 预留违规** |
| **离线仿真与 2D 雷达遥测** | `MechanicAvoidanceDriver` 仅连续历史环，缺 10Hz 量化；雷达仅单阶段轨迹 | 注入 `DeterministicDelayedTacticalExecutor`（虚拟延迟 `20ms`）+ `ClientPositionPacketQuantizer`（10Hz + 急停/大转向 flush + 双向 `150ms` + 抖动）；2D 雷达新增 `1→2→3` 多阶段徽章、连线带、冲刺与延迟仪表 | 废弃真实 `Thread.Sleep` 测试（CI 偶发抖动）与无 10Hz 量化环（会漏放连续切边擦边 Bug） | Trust 全量单元测试 **`123/123`** 通过（含 v1 7 闭环 + B1–B5 11 项回归）；`--ui-test` `LayoutErrors = 0` |

### 1.2 v2 双轨执行总体架构

模块以**同步实时护栏 + 异步高精度规划 + 脱战宏观管线**三轨协同接入宿主：Priority 5 战斗帧内由主线程完成确定性事件感知、Layer 1/2 轻量状态推进与 `< 0.15ms` `SyncRealtimeGuard` 实时裁决，经无锁三缓冲将快照投递至单专用后台线程 `AsyncTacticalComputeHost`（以 EWMA+P95 估计的前向提交时刻 $t_{\text{commit}}$ 起算 Layer 3/4 联合轨迹）；Priority 10 驱动刷本外层循环、走廊采样与 `MovementArbiter`；UI 浮层只读消费双缓冲快照。

```mermaid
flowchart TD
    subgraph P5["Priority 5: 主线程同步帧 (<0.15ms, 0 B GC, 解耦 !IsPaused)"]
        Frame["CombatFrame (含 CastLocation / CastRotation / Headmarker / Tether / ActionEffect)"]
        PhaseSync["CombatRoutineService 同帧预推进 TimelinePhaseState"]
        Sensor["AutoHazardSensor + AllyKinematicsTracker + CooperativeHazardResolver (SRD)"]
        L12["TrustTimelineScriptBridge -> ChoreographyGraphBuilder (L1) + CombinatorialSlotSolver (L2)"]
        SprintAdv["TimelineSprintReservationAdvisor (63.0s 跨阶段最短下界预留)"]
        Coord["TrustCombatCoordinator (ITrustCombatFrameConsumer + ITrustRadarStateSource)"]
        Guard["SyncRealtimeGuard (急停/凝视背对/轨迹O(1)跟踪/t_commit C0衔接/0.30s防呆/L0 Reflex)"]
        Hints["TrustSolverHintsAdapter -> TrustWorldHintsChannel -> CompositeWorldHintsProvider"]
        Sched["CombatScheduler (非阻塞 SprintScheduleRequest + Soft职业护栏/Hard PONR强断条)"]
        Frame --> PhaseSync --> Coord
        Coord --> Sensor --> L12
        Coord --> SprintAdv
        Coord --> Guard
        Guard --> Hints --> Sched
    end

    subgraph IPC["无锁三缓冲通信 (TripleBufferChannel, 零 AEAS0011 豁免, 0 B GC)"]
        InBuf["Input TripleBuffer (TacticalInputSlot, 最新帧覆盖背压)"]
        OutBuf["Output TripleBuffer (CommittedTrajectoryPlan, 原子代际发布)"]
    end

    subgraph Bg["专用单后台线程: AsyncTacticalComputeHost (唯一 AEAS0010 豁免, MaxConcurrency=1)"]
        Ewma["EWMA+P95 前向预测起算 t_commit = t_0 + T_solve_hat"]
        Adapter["ChoreographyToPlannerAdapter (L1+L2 -> MultiStagePlanProblem)"]
        L3A["Layer 3A: AnalyticKeyframeExtractor (Exact SDF + 0.30y中轴 + 5步Chebyshev)"]
        L3BC["Layer 3B/3C: MultiStageCoupledPlanner (32点反向DAG + 两级封顶网格 + 128-bit SIPP + 懒惰CCD)"]
        L4["Layer 4: SprintKinematicPlanner (7.8->6.0分段速度 + t_PONR + 63s硬锁 + 破锁降级)"]
        Arena["AsyncSolverArena (后台独占 Generation 懒清零工作区)"]
        Ewma --> Adapter --> L3A --> L3BC --> L4
        Arena -. "独占零分配" .-> L3A
        Arena -. "独占零分配" .-> L3BC
    end

    Coord -. "P0/P1/P2 提交 & InvalidateEpoch" .-> InBuf --> Ewma
    L4 --> OutBuf -. "O(1) 原子消费" .-> Guard

    subgraph P10["Priority 10: 脱战/宏观帧 (TrustFrameUpdater)"]
        Cycle["DutyCycleOrchestrator (选本/战备/排本/掷骰/退本)"]
        Flow["DungeonFlowEngine (语义检查点/开箱/交互/StuckWatchdog)"]
        Macro["MacroNavexController (Navex 28 IPC / 无 Navex 降级)"]
        Patch["RollingPatchSampler + RollingWalkablePatch (24x24y 限流位图)"]
        Arbiter["MovementArbiter (User > Micro > Macro + HandoverPending)"]
        PausedSprint["TryExecutePausedSprintDirect (热病/冻结/占用硬闸)"]
        Cycle --> Flow --> Macro --> Arbiter
        Coord -. "LatestMicroRequest" .-> Arbiter
        Coord -. "暂停/无循环态直通" .-> PausedSprint
        Patch -. "WalkableDomain" .-> Coord
        Flow --> Patch
    end

    subgraph UI["浮岛 UI 与 2D 战术雷达 (IUiOverlayRenderer)"]
        DoubleBuf["RadarSnapshotDoubleBuffer (零分配双缓冲)"]
        Radar["TrustRadarOverlayRenderer (5层矢量 + 1->2->3徽章 + 连线带 + Async/Lag仪表)"]
        Panel["TrustModule (主窗口4页签 + /ae trust)"]
        Coord -. "仅雷达开启时写入" .-> DoubleBuf --> Radar
    end

    subgraph MemApi["Framework/MemApi 底层接缝 (v1 零改动底座)"]
        M1["IMemApiMovement (RMIWalk Hook / 零 SetPos)"]
        M2["IMemApiNavigation (MemApiNavigation: Navex IPC 白名单)"]
        M3["IMemApiDutyControl (AgentDawn / AgentDawnStory / ContentsFinder)"]
        M4["IMemApiWorldInteraction (脱战实体 / InteractWithObject)"]
        M5["IMemApiData + IMemApiAction (Lumina 几何 / 疾跑 CD 与动画锁)"]
    end

    Arbiter --> M1
    Arbiter --> M2
    Macro --> M2
    Patch --> M2
    Cycle --> M3
    Flow --> M4
    Sensor --> M5
    PausedSprint --> M5
```

## 2. v2 双轨异步执行与 150ms 紧致网络冗余口径

### 2.1 主线程 `< 0.15ms` 同步实时护栏与前向预测起算

后台求解耗时通常为 `2~6ms`（最坏受控 `<= 25ms`），若从采样时刻 $(p(t_0), t_0)$ 起算，疾跑状态下回传时玩家已偏离近 `0.2y`。v2 通过以下闭环消除异步陈旧性与空窗风险：

1. **严格单后台线程 + 零锁三缓冲**：
   - `AsyncTacticalComputeHost`（`Modules/Trust/Async/`）是 Trust 模块唯一允许标注 `[SuppressMessage("AEAssist4", "AEAS0010")]` 的薄宿主类（线程名 `AE4.Trust.TacticalSolver`，`MaxSolverConcurrency = 1`）。后台循环顶层具备 broad `try/catch` + `CoreLogger.Warning`（满足 `AEAS0013`），严禁触碰任何 Dalamud / MemApi / ImGui / `Configuration`，使用注入 `IComputeClock` 度量耗时（遵守 `AEAS0008`），`Dispose()` 仅置退出位并唤醒事件，**严禁在框架线程调用 `Thread.Join`**。
   - 主线程与后台通过双组 `TripleBufferChannel<T>`（`Interlocked.Exchange` / `Volatile` 原子索引翻转，**零 `AEAS0011` 豁免、稳态 0 B GC**）交换 `TacticalInputSlot`（8 队友 / 64 原语 / 8 禁止弧）与 `CommittedTrajectoryPlan`（32 段 / 16 锚点 / 8 槽位）。输入端天然具备最新帧覆盖背压；切图、重开、阶段跳变、流派切换或关闭 Trust 时调用 `InvalidateEpoch()` 立即递増纪元并抢占取消在途计算。
2. **EWMA + P95 前向预测起算 $t_{\text{commit}}$**：
   - 后台维护 32 样本滑动环与 EWMA+P95 估算器 $\hat{T}_{\text{solve}} = \text{clamp}(\mu + 2\sigma,\; 8\text{ms},\; 25\text{ms})$，将起算原点前推至 $t_{\text{commit}} = t_0 + \hat{T}_{\text{solve}}$（自身沿旧承诺轨迹外推、队友按平滑速度外推并钳位可行走域）。
   - 若在 $t_1 \le t_{\text{commit}}$ 完成发布，主线程无缝续走旧轨迹至 $t_{\text{commit}}$ 实现 **$C^0$ 零停顿交接**；若偶发轻超时（$t_1 > t_{\text{commit}}$），检查 $\|p_{\text{self}}(t_1) - p_{\text{new}}^*(t_1)\| \le 0.25\text{y}$ 则平滑切入，超限则抛弃该代方案并立刻按 `P0Critical` 重排。
3. **主线程硬实时护栏 `SyncRealtimeGuard`（实测均值 `1.63 us` / `0 B` GC）**：
   - **热病 / 静止 / 冻结急停**：命中禁动窗零帧延迟截断移动输入并下发 `SuppressActions = true` / `HoldCasts = true`。
   - **多凝视背对与强移锁向**：同步计算多凝视禁止弧并集的补集最小转角 $\theta^*$ 并下发 `SuppressTargetFacingActions = true`；强移前锁定精确朝向。
   - **承诺轨迹 $O(1)$ 跟踪与四重熔断回退**：对最新有效轨迹二分求值；当出现纪元不匹配、异步陈旧超过 `150ms`、追踪偏差 `> 0.60y` 或未来 `0.30s` 突发原语 SDF 侵入时，立即回退 v1 `HybridAvoidanceSolver` L0 Reflex 应急推离并递增代际取消旧任务。

### 2.2 150ms 紧致网络冗余口径（`LatencyBudgetModel`）

v2 拆离了**网络往返项**与**游戏物理协议项**（移动中客户端每 `100ms` / 10Hz 上报一次坐标包，急停或大角度转向触发即时 flush）：令有效网络延迟 $\text{RTT}_{\text{eff}} = \min(\widehat{\text{RTT}}_{\text{p95}},\, 150\text{ms})$（无采样默认 `150ms`），**固定空间硬裕度 `HardSpatialMarginYalms = 0.20y`**（仅兜底轨迹追踪误差，严禁再叠加 $v \cdot 0.15\text{s}$ 二次空间扩张）。

| 时序类别 | `LatencyBudgetModel` 精确公式 | 上界（`RTT_eff = 150ms`） | 工程语义 |
|---|---|---|---|
| **离开危险区（终点急停）** | $\Delta T_{\text{exit}}^{\text{stop}} = \text{RTT}_{\text{eff}} + T_{\text{frame}}(17) + T_{\text{flush}}(33)$ | **`<= 200ms`** | 终点停步触发 stop-flush，无需等满 10Hz 周期 |
| **离开危险区（连续跑动切边）** | $\Delta T_{\text{exit}}^{\text{run}} = \text{RTT}_{\text{eff}} + T_{\text{pos\_tick}}(100) + T_{\text{frame}}(17)$ | **`<= 267ms`** | Pantokrator / 连续穿浪不急停时必须计入 10Hz 上报节拍，杜绝 `0.60~0.78y` 擦边 |
| **穿尾踏入已结算区（双模解封）** | 实测收到 `ActionEffect`：`0ms`；外推预测波：$T_{\text{srv\_jitter}}(80) + T_{\text{net\_jitter}}(40)$ | **`0ms` / `120ms`** | 下行延迟与出圈反向抵消；收到 `ActionEffect` 即刻释放绝本 `1.2s` 穿浪最大窗口 |
| **静止 / 热病 / 冻结截断与解禁** | $\Delta T_{\text{still\_pre}} = \min\big(400\text{ms},\; \text{RTT}_{\text{eff}} + 2 \cdot T_{\text{pos\_tick}}(200) + T_{\text{frame}}(17)\big)$ | **`<= 367ms`（封顶 `400ms`）** | 保证快照前连续两拍坐标零差且零平 A/动作；**解禁必须等 `StatusRemoved`/`ActionEffect` 或 `t_end + 150ms` 兜底** |
| **凝视背对 / `Return` 定身前锁向** | $\Delta T_{\text{face}} = \text{RTT}_{\text{eff}} + T_{\text{pos\_tick}}(100) + T_{\text{turn}}(50)$（`Return` 再加 `50ms` 定身包抖动） | **`<= 300ms` / `<= 350ms`** | 同步下发 `SuppressTargetFacingActions = true` 防止平 A 或指向技掰回朝向 |

## 3. 绝本超复杂多人联动三层解耦（Layer 1 & Layer 2）

为杜绝每个绝本在 Core 中堆积上万行副本硬编码并支持不同服务器/野队攻略流派零代码切换，v2 在 `Modules/Trust/Choreography/` 建立三层解耦架构：

### 3.1 8 类正交核心原语、声明式流派 JSON 与极薄副本脚本

1. **Core 固化的 8 类领域无关正交原语（`ChoreographyPrimitives.cs`，纯值类型、零副本硬编码）**：
   - `SlotAssignmentRule`：8 人离散槽位匹配规则（支持 `PriorityQueue`、`SymbolPairing` ○×△□、`TopologyUncrossing` 环网防交叉、`RoleBalancedPairStack` Support+DPS 配平、`DynamicStackRank` 层数队列）。
   - `CloneProjectionRule`：`EntityId(Player) ↔ EntityId(Clone)` 映射与延迟回放（如 TEA P4 未来观测 α/β）。
   - `DebuffWaveExpander`：短/中/长多档倒计时与闭环传染状态机边展开（如 FRU P3 时间压缩·绝、TOP P3 Hello World）。
   - `CoupledBandConstraint`：双边距离带 $d(p_i, p_j) \in [d_{\min}, d_{\max}]$（如 TOP `Mid Glitch [20, 26]y` / `Remote Glitch >= 35y`、光暴锁链 `>= 8y`）、最远/最近引导及友方目标保护（如 FRU P4 北侧水晶 Minkowski 膨胀禁区）。
   - `TemporalAnchorConstraint`：`Return` 回返锚点等式 $p(t_{\text{ret}}^+) = p(t_{\text{place}})$ 与定身前朝向约束（Shadoweye）。
   - `TrailingWaveSpec`：多波步进波次与 `ConfirmedResolvedAtSec`（`ActionEffect` 实测到达即时归零解封）。
   - `KinematicsOverrideSpec`：静止/热病/冻结、多源凝视、击退 + 强制移动复合逆像（严守真实 5 个防击退免疫 StatusId 门控）。
   - `SprintWindowDeclaration`：与 `.encounter.json` 的 `Tags` / `PhaseGraph` 挂接的疾跑需求声明。
2. **声明式攻略流派配置（`StrategyProfile` & `StrategyProfileCatalog`）**：
   - 将 8 人优先级表（如 `H1 MT ST D1 D2 D3 D4 H2`）、顺/逆时针旋转偏好、光暴交叉交换对表、Y 字锚点模板与疾跑预留标签抽离为 JSON，内置 `Game8` / `Moogle` / `WildUnified` / `NaPf` 四套预设并支持热切换；构造时预烘焙 $O(1)$ 零分配 `RoleRank` 与非对称让位驻留查表。
3. **极薄副本脚本（`ITrustChoreographyScript` & `ITrustChoreographySink`）**：
   - 复用 `TrustTimelineScriptBridge` 的进本前预编译、`IComputeClock` 单帧 `1.0ms` / 连续 5 帧熔断与可回收 ALC 释放机制；外部 `.cs` 脚本仅将 `ActionId / StatusId / Headmarker / MapEffect` 映射为上述 8 类原语，严禁在脚本中手写寻路、几何或疾跑调度逻辑。

### 3.2 Layer 1 因果剧本图与 Layer 2 防震荡 8 人 CSP 求解

- **Layer 1 `ChoreographyGraphBuilder`**：在固定预分配容量（8 阶段 / 128 原语 / 16 耦合约束 / 8 槽位，热路径 0 B GC）内将当前帧事件与 8 类原语展开为多阶段因果有向图 `ChoreographyGraph`，支持条件分支未揭晓预留与揭晓即时剪枝，并由 `ChoreographyToPlannerAdapter` 零分配桥接至 Layer 3（无活跃剧本时自动无缝退回单阶段精确求解）。
- **Layer 2 `CombinatorialSlotSolver`**：按耦合类型双模精确求解——独立槽位走 **8×8 匈牙利算法**（`< 0.02ms`），成对符号/环网防交叉/职能配平走 **Exact Branch-and-Bound + 属性预分组 + 下界剪枝**（`< 0.8ms`）。
- **4 条防震荡重绑定硬工程判据（根除活人迟疑、斜穿误让与双人礼让死锁）**：
  1. **三阶段门控（`RebindGatePhase`）**：
     - **启动保护期**（`t_elapsed < 1.2s && t_rem > 2.5s`）：死守攻略流派标准槽位，**仅队友阵亡（`!IsAlive`）**允许立即补位，完全屏蔽活人看标迟疑与斜穿路过（且不预累计占槽驻留）。
     - **被动补位期**（`t_elapsed >= 1.2s && t_rem > T_commit`）：判定队友“真占错位”必须**同时满足 4 项硬合取（AND，废除速度投影抢位）**：① 进入核心半径 `<= 1.8y`（塔取真实塔半径）；② 低速驻停 `||v_i|| <= 1.2 y/s`；③ 连续驻留 `>=` 非对称 `RoleRank` 阈值；④ 存在无人认领空槽且本机赴空槽满足 `t_travel + ΔT_exit <= t_rem - 0.30s`。
     - **承诺锁死期**（`t_rem <= max(1.0s, t_travel_alt + ΔT_exit + 0.25s)`）：硬锁当前槽位，除非原位必死且空槽可达。
  2. **Tabu 单向禁回退锁**：一旦从原槽重绑定至备选槽，对原槽施加 **`1.5s` 单向禁回退锁**，即便队友随后让出也不回跳，把稳定信号留给人类队友。
  3. **非对称 `RoleRank` 破对称**：按攻略优先级 `H1 < MT < ST < D1 < D2 < D3 < D4 < H2` 分层设置让位驻留阈值（高优 `0.75s` 坚持原位 → 低优 `0.45s` 先让并先锁 Tabu），即使多台客户端同跑本求解器也能 **1 步收敛、0 震荡**。
  4. **连续微调优先于离散换槽**：在 `Mid Glitch [20y, 26y]` 等距离带中搭档偏移 `2~3y` 时禁止触发 CSP 换槽，交由 Layer 3 按搭档实时坐标连续重投影（带 `0.40y` 死区）。

## 4. Layer 3/4 高精度多阶段规划与疾跑全生命周期

### 4.1 Layer 3 精确解析 SDF、反向可达 DAG 与封顶两级 SIPP（`Modules/Trust/Planner/`）

`TacticalPipelineKernel` 在后台独占的 `AsyncSolverArena`（按 `Generation` 懒清零，0 B GC）上依次运行三步求解：

1. **Layer 3A `AnalyticKeyframeExtractor`（精确解析关键帧抽取）**：
   - 完全摒弃易溢出退化的手写多边形布尔，复用 `Contracts/Geometry/AoeShapeMath` 的 1-Lipschitz Exact Analytic SDF。
   - 组合「成对解析边界交点 + **`0.30y` 极窄夹缝中轴播种** + 槽位/回返/水晶/连线/分支先验锚点」，再执行 5 步 **Analytic Chebyshev 最大内切圆爬山**（+ 8 向微抛光），以 **`< 0.01y` 精度**抽取每阶段 24~32 个按规范 ID 排序的结构候选点。
2. **Layer 3B `MultiStageCoupledPlanner`（反向可达剪枝 + 携疾跑前向 DAG DP）**：
   - **反向可达传播（$S_m \to S_1$）**：在每阶段 $\le 32$ 个候选点间做 $O(32^2)$ 精确运动学剪枝，原生支持 `Return` 回返等式 $p(t_{\text{ret}}^+) = p(t_{\text{place}})$、击退 + 强制移动复合逆像 $T_{\text{FM}}(T_{\text{KB}}(p_{\text{pre}}), \theta)$（严格受真实防击退免疫 Buff 门控）、友方水晶禁区与条件分支 Minimax 折中站位。
   - **前向耦合 DAG DP**：状态空间携带 `(StageIndex, KeyframeIndex, SprintState: Ready / Active / OnCooldown)`，一次联合评估多阶段可行性与疾跑介入时机。
3. **Layer 3C 分级过渡走廊 + 两级封顶网格 `128-bit` SIPP + 懒惰精确 CCD**：
   - **第一级（快速精确走廊）**：直连 / 等待 / 切线路径直接运行 1-Lipschitz 区间二分精确 CCD，无碰撞 `< 0.2ms` 直出。
   - **第二级（复杂穿尾/迷宫）**：采用**固定上界两级封顶网格**——全场 `1.0y`（`40×40 = 1600` 格）+ 仅在窄缝/起终点展开的局部 `0.33y`（`32×32 = 1024` 格），彻底消除自适应四叉树被旋转激光打穿退化的风险；每格携带 **`UInt128` 128-bit `SafeTimeMask`**（`0.125s/bit` 覆盖 `16s`，更长由多阶段分段承载，上限 `4096` SIPP 节点），遵循 `LatencyBudgetModel` 的 `200/267ms` 出圈、`ActionEffect` `0ms` vs 预测 `120ms` 穿尾及静止窗禁位移边。动态距离带 `[d_min, d_max]` 与旋转射线**仅对 SIPP 实际展开的少量边做懒惰精确 CCD 校验**，不在全图预光栅化。

### 4.2 Layer 4 疾跑运动学规划、非阻塞调度与 `63.0s` 跨阶段预留

1. **运动学建模与破锁降级（`SprintKinematicPlanner`）**：
   - 精确积分疾跑中途到期从 `7.8 → 6.0 y/s` 的分段速度曲线（直接读取 `SharedCombatFacts.SprintStatusId = 50` 剩余时长）、oGCD 织入延迟 $\tau_{\text{weave}}$、闭式最晚开启不归点 $t_{\text{PONR}}$ 与早开触发窗 $t_{\text{trigger}}^* \le t_{\text{PONR}} - 0.25\text{s}$。
   - 统一三级优先级：`MandatoryHard`（物理必死可达性 / 剧本硬声明）`>` `ContingencySafety` `>` `UptimeOptimization`。
   - **破锁自动降级（`SprintUnavailable_DegradePlan`）**：若当前即死机制被迫破锁消耗疾跑，导致未来 `< 60s` 的硬性疾跑窗冷却中，立即激活替代降级方案（`EarlyDepartureInterruptCast` 提前 `1.5s` 断条抢跑 / `MinimaxMidpointStance` 预站折中边 / `MobilityMacroJump` 启用带 `IgnoresIntermediateHazards` 的职业位移技能 Macro-Jump 边）。
2. **宿主非阻塞预约与双阶段职业护栏（`Modules/CombatRoutine/Scheduling/`）**：
   - 修复既有 `host.utility.3` 在 `Freeze` / `ValidateActionLive` 的 resolve miss（允许无 `_rotation` 直检冷却，设 `AllowIdleOgcd = true, PrePull = !inCombat`）。
   - **废弃阻塞式 `PendingUtility`**：`ICombatRoutineService.RequestSprintScheduled(SprintScheduleRequest)` 写入非阻塞预约槽；`CombatScheduler.TrySelectScheduledSprint` 在 oGCD 窗未自然开放或命中软窗护栏时**绝不返回 `true` 阻塞下游**，确保 `Mitigation`、`FrameworkAction`（含亲疏自行/沉稳咏唱防击退）与正常 GCD 零停顿执行。
   - **双阶段职业护栏（`SprintJobGuardrails`）**：
     - **Soft 预约窗** `[t_trigger*, t_PONR - 0.35s]`：检测到赤魔 `Dualcast(1249)`、忍者 `Mudra(496)` / `TenChiJin(1186)`、引导技（占星 `CollectiveUnconscious(848)` / 机工 `Flamethrower(1205)` / 舞者 `Improvisation(1827)` / 骑士 `PassageOfArms(1175)`）或活跃读条时**暂缓不发**，同时借 `WorldHints.MaxCastTimeMs` 抑制临近 PONR 新起长读条，等自然瞬发窗无损织入。
     - **Hard PONR 抢救窗** `nowMs >= PonrMs - 350`（仅 `MandatoryHard`）：立即联动 `ObserveAndManageCast` 触发 `ForceCancelCast` 强断读条，**无视全部职业护栏**经 `DecisionSource.HardSprint` 无锁强交疾跑保命。
   - **暂停/无循环态安全直通（`TryExecutePausedSprintDirect`）**：硬闸拦截 `actionsSuppressed`、`occupied`、`isDead`、`isCasting`、动画锁、冷却以及 `Pyretic` / `Freezing` 禁动模式，彻底封堵热病期直通拉疾跑自杀漏洞。
3. **`63.0s` 跨阶段预留与同帧阶段对齐（`TimelineSprintReservationAdvisor`）**：
   - `CombatRoutineService` 在调用 `ITrustCombatFrameConsumer` 之前执行 `SyncPhaseStateBeforeFrameConsumers`（同帧预推进 `TimelinePhaseState` 并复用于后续 `Tick`），消除 Trust 感知滞后时间轴 1 帧的错位。
   - `TimelineSprintReservationAdvisor` 沿 `TimelinePhaseGraph.Transitions` 用零分配 Dijkstra 按**最短转阶段耗时下界**前瞻未来 **`63_000ms`**（`60s CD + 3s` 轴漂移，防压血跳阶段漏预留），匹配 `"sprint_required"` / `"mandatory_sprint"` 标签与外部 `SprintWindowHint`；命中后封锁 `UptimeOptimization` 与非致命请求，仅允许 `MandatoryHard` 破锁并自动置 `IsDegradePlanRequired = true`。

## 5. 双模式入口、三层配置与合规底座（v1 零改动保留）

### 5.1 双模式入口与刷本编排

入口模式与副本拓扑解耦，由 `DutyEntryMode` 统一建模：

- **`DutyEntryMode.Trust`（亲信战友）**：面向 5.0+ 可升级队员池，通过 `TrustRosterStrategy`（`BalancedLeveling` 均衡练级 / `LowestLevelFirst` 最低等级优先 / `FixedRoster` 固定编队）由 `DutyCycleOrchestrator` 动态计算 3 人阵容并经 `IMemApiDutyControl`（`AgentDawn`）发起排本。
- **`DutyEntryMode.DutySupport`（剧情辅助器）**：面向 2.0–7.x 固定剧情阵容，经 `AgentDawnStory` 直接发起排本。
- **`DutyEntryMode.DutyFinder`（常规任务搜索器）**：支持 `DutyQueueOptions`（解限 `UnrestrictedParty`、等级同步 `LevelSync`、最低装等 `MinimalItemLevel`、关闭超越之力 `SilenceEcho`）与自动确认进本弹窗。

外层循环 `DutyCycleOrchestrator` 维护 `DutyCycleState`（`SelectingDuty` → `Preparing` → `Queueing` → `WaitingForMatch` → `EnteringDuty` → `RunningDuty` → `PostDutyLooting` → `WaitingExitDelay` → `LeavingDuty` → `CooldownBetweenRuns` → `Finished`），进本前由 `PrepAndRecoveryService` 自动执行最强装备、暗物质自修 / NPC 修理与魔晶石精炼，局内补吃食物/精炼药/军票经验卷轴，通关后自动按 `TrustLootRule` 掷骰并在地面补开宝箱后延迟退本。

### 5.2 三层正交配置模型与 v2 配置项

| 层级 | 核心类型 | 职责与演进规则 |
|---|---|---|
| 第 1 层：用户刷本与求解方案 | `TrustSettings`（挂 `Configuration.Trust`）、`DutyRunPlan`、`LevelBandDutyRule`、`RadarUiSettings`、`CoopSettings` | 决定入口模式、亲信编队、按等级段切本、目标次数、修理/消耗品/开箱/退本与协同/雷达偏好；v2 增量新增 `AsyncSolverEnabled`、`NetworkLatencyCapMs`（`Normalize()` 硬钳制 `[0, 150]` ms）、`ActiveStrategyProfileId`（`Game8`/`Moogle`/`WildUnified`/`NaPf`）、`AutoSprintEnabled`、`SprintReservationEnabled`。雷达默认关闭（`RadarUiSettings.Enabled = false`）。 |
| 第 2 层：副本拓扑清单与流派 | `DungeonManifest`、`DungeonCheckpoint`、`ArenaBoundsDto`、`BuiltInDungeonCatalog`、`DungeonManifestMigrator`、`StrategyProfile` | 遵循 **1 Territory = 1 JSON**，仅保存语义检查点（`PullAnchor`、`Interactable`、`BossArena`、`Shortcut`）与场地几何，不手写走廊逐米路点（走廊连通交由 Navex）。版本演进严格执行 `N → N+1` 单步链式迁移（`IDungeonManifestMigrationStep` / `DungeonManifestV1ToV2MigrationStep`）。绝本攻略流派独立声明于 `StrategyProfile` JSON。 |
| 第 3 层：机制覆写与扩展脚本 | `MechanicOverrideRule`（`ManifestRoleFilter` / `ManifestModeFilter`）、`AutoHazardSensor`、`TrustTimelineScriptBridge` | 常规机制由 `AutoHazardSensor` 基于 `EntitySnapshot.CastLocation` / `CastRotation` + `IMemApiData.TryGetActionGeometry` + `OnlineDataCenter` 自动推导；复杂绝本机制通过 `TrustTimelineScriptBridge` 承载 `ITrustChoreographyScript` 独立 `.cs` 文件（进本前同步预编译 + 单帧 `1.0ms` / 连续 5 帧熔断 + 可回收 ALC 释放），禁止 JSON 内联 C#。 |

### 5.3 旧版配置离线语义抽取与合规风控红线

`LegacyTrustConfigMigrator` 提供旧版 `TrustConfig` JSON 的离线语义迁移：抽取 `BossAreas`、`NeedAddDangerAreaList`、`NeedIgnoreWhenAutoAddDangerArea`、`MonsterSpellNeedAvoidList` 与规则映射为 `DungeonManifest`；**强制丢弃**全部旧 `SetPos` 步进路点、全部 `|Y| >= 200` 违规坐标（`DisallowedAltitudeThresholdYalms = 200f`）、JSON 内联 C# 脚本及与宿主时间轴冲突的 `BossTriggerLines`，并在 `LegacyMigrationReport` 完整统计告警。

**合规与防卡死红线**：
1. 生产路径**零 `SetPos` 瞬移**（含开箱、交互与死亡回跑均沿地面合法移动）。
2. 移动落点统一施加 `0.25~0.40y` 到达死区（`MovementArbiter.ArrivalDeadbandYalms`）防止高频微调抽搐。
3. 交互与开箱走 `IMemApiWorldInteraction`（`TargetSystem->InteractWithObject` + `SelectYesno` 确认），支持运行时游标热跳 `DungeonFlowEngine.NavigateToStep`。
4. `StuckWatchdog` 三段式合规自救：连续无进展 `3.0s` 进入 `MicroDeflect`（偏转 `~35°` + 可选合法跳跃并上报受阻方向）→ `7.0s` 进入 `NavexReplan`（冷却 `6.0s` 触发宏观重算）→ `180.0s` 进入 `AbortAndRequeue` 优雅退本重排。

## 6. 宏观 Navex + 微观内置双层导航、运动主权仲裁与 v1 应急内核

### 6.1 走廊滚动可行走位图（`RollingWalkablePatch` & `RollingPatchSampler`）

- **位图结构**：`RollingWalkablePatch` 以玩家量化格为锚点维护 `16 × 16 = 256` 格（单格 `1.5y`，总计 `24y × 24y`）状态位图（`Unknown` / `Walkable` / `Blocked`）；跨格原地平移，按 `IMemApiNavigation.SessionEpoch` 变化整块清零，全程零堆分配。
- **免费预填与探针限流**：`RollingPatchSampler` 直接读取活跃 `Navex.Plan.GetInfo` 剩余路径折线以 `±2.0y` 胶囊预填走廊主干；每帧脏格探针硬上限 `<= 8` 次 `QueryGroundContains`（默认 `6`），战内稳态降至 `<= 2` 次/帧；落点命中 `Unknown` 或边界格仅触发 `1` 次 `Contains + HasLineOfSight` 终检。
- **无 Navex 降级**：自动切换最近 32 点历史足迹胶囊 + 队友与怪物坐标保守凸包（外扩 `1.5y`）+ 受阻方向 `3.0s` 软障碍。

### 6.2 单一运动主权仲裁器（`MovementArbiter`）

- **优先级**：`UserManualOverride`（手动按键抢占，松键后维持 `0.4s` 迟滞锁）`>` `MicroSolver`（内置几何避险）`>` `MacroNavex`（`MacroNavexController`）。
- **`RMIWalk` 互斥握手（`HandoverPending`）**：从 `MacroNavex` 切向 `MicroSolver` 时先调用 `IMemApiNavigation.MoveStop()` 进入 `HandoverPending`，确认 `CurrentPlanId == 0` 后才允许 `IMemApiMovement` 写入本地输入；脱险后保持 `MicroSolver` 至少 `0.5s`（`DefaultMicroHoldAfterClearSec`）再交回宏观。

### 6.3 同步三级混合求解器（`HybridAvoidanceSolver`，兼作 L0 Reflex 实时兜底）

FFXIV 角色受击判定为 **0y 质点**（仅地形边缘/掉崖碰撞存在约 `0.5y` 体积）。`HybridAvoidanceSolver` 复用预分配 `SolverWorkspace`（`CellGeneration`/`SearchGeneration` 懒清零，0 B GC，Release `< 0.5ms`），在关闭异步模式时独立承担常规避险，在 v2 异步模式下作为 `SyncRealtimeGuard` 的同步 L0 Reflex 应急内核：

- **L0 原地与解析直解（`L0Stay` / `L0Analytic`）**：Horizon-Safe（`>= 6.0s`）与驻留（`>= 1.5s`）闸门 + `Donut`/近邻原语解析中轴播种；遇移动/旋转或错开多波次强制转 L1。
- **L1 粗栅格 SIPP（`L1CoarseSipp`）**：`1.5~2.0y` 粗格 1-Lipschitz 单原语判据（多原语联合覆盖标 `IsAmbiguous` 留交 L2）+ 64-bit `SafeTimeMask`（`0.25s/bit` 覆盖 `16s`，上限 `2048` 节点，`tDepart = max(arrival, interval.Start)` 支持等待踩尾穿入）。
- **L2 局部精修与切线拉直（`L2AnalyticRefined`）**：按 `HazardMask` 宽相剔除执行 `0.01y` 级局部投影梯度精修、`ProjectAmbiguousCellPoint` 边界保护与最多 2 轮 `BlockedEdges` 窄缝重搜；物理不可步行逃生时返回 `SolveTier.Unavoidable`。

## 7. 高难队友协同引擎（SRD 三态与专项协同原语）

### 7.1 双模态自动判定（`PartyModeProfile`）

- **`PartyPlayMode.NpcTrustMode`**：4 人亲信/剧情辅助本自动启用。硬避险始终最高优；安全域内叠加 `GoalSpec.CreateNpcOracleGoal` 软势场引导接近存活 NPC（默认 `DistanceWeight = 0.15f < NpcOracleWeight = 0.35f`，保持净吸引梯度）。
- **`PartyPlayMode.HumanPartyMode`**：真人小队与高难副本自动启用，强制关闭 `NpcOracleGoal`（权重恒为 `0`），全量启用 SRD 三态、分散/分摊/踩塔/击退原语与 v2 绝本编排。

### 7.2 SRD 三态状态机与四类基础协同原语

对 `AllyOwnedDynamic` 队友引导危险，`AllyKinematicsTracker` 追踪队友速度、角速度与受控/死亡，`CooperativeHazardResolver` 引入反向逼近清理速率 $r_{\text{clear}}$ 修正有效逃生速度 $v_{\text{eff}} = \max(v_{\min}, v_{\text{self}} + \min(0, r_{\text{clear}}))$，驱动三态流转：

1. **`TrustOwner`**：`now < t_SRD - alertLead` 且引导者存活未受控、未反向冲来时豁免该硬禁区，零断条输出。
2. **`AlertPrepare`**：进入 `[t_SRD - 1.0s, t_SRD]`（亲信模式 `0.8s`）输出 `PreferredSlidecastDir`，不打断读条。
3. **`FallbackEvade`**：越过 `t_SRD`、引导者阵亡/受控或反向逼近余量不足时升级硬禁区并允许 `ForceCancelCast`，施加 `0.4s` 迟滞锁（`SrdHysteresisSec`）。

| 场景 | 实现类型 | 核心机制 |
|---|---|---|
| 分散（Spread） | `RoleAnchorPriority` | 确定性让位等级（读条法系 50 > 读条治疗 45 > 近战 40 > 坦克 35 > 非读条法系 30 > 非读条治疗 25 > 远敏 10）+ 同级 Voronoi 半平面与 `EntityId` 破对称。 |
| 分摊（Stack） | `StackAnchorGoal` | 优先副本约定集合点（携带者偏离 `> 1.5 × radius` 回退加权质心），有效半径内扣 `0.8y` 死区零打断。 |
| 踩塔（Towers） | `TowerOccupancyTracker` | 静态优先级 `MT > ST > H1 > H2 > D1 > D2 > D3 > D4` + 停留 `> 0.4s` 且 `< 0.5y/s` 占用锁。 |
| 击退（Knockback） | `KnockbackPreImage` | 定向与径向击退闭式逆像；**免疫门控红线**：仅真实观测到 5 个免疫 StatusId（`1209` 亲疏自行、`160` 沉稳咏唱、`2663` 原初的解放、`1722` 超硬化、`2345` 失传坚壁）之一上身且覆盖击退时刻才豁免位移。 |

## 8. 独立 2D 战术雷达 v2 遥测与浮岛 UI

- **`AEAssist4.ImGuiEx` 通用绘图原语**：`DrawListChannelsScope`（`Safety/`，异常安全值类型封装 `ChannelsSplit/Merge`，满足 `AEAS0009`/`AEAS0014`）与 `UiRadarCanvas`（`Controls/`，世界 ↔ 画布映射与单次 `GlobalScale` 缩放）。
- **零分配双缓冲与 5 层矢量通道**：`TrustCombatCoordinator` 仅在 `IsRadarVisible` 时写入 `RadarSnapshotDoubleBuffer`；`TrustRadarOverlayRenderer`（`IUiOverlayRenderer`）在 `Draw()` 内纯只读渲染，严禁求解或发 Navex IPC：
  - `ChannelTerrain(0)`：Boss 场地边界或 `RollingWalkablePatch` 走廊墙体轮廓；
  - `ChannelHazards(1)`：时序分级危险区（`<1.5s` 强预警 / `1.5~4s` 中预警 / `>4s` 淡预览）；
  - `ChannelCoopOverlay(2)`：SRD 三态着色 + **v2 `RadarTetherLink[16]` 队友槽位归位虚线与 `[d_min, d_max]` 红/绿/琥珀连线距离带**；
  - `ChannelPlanAndIntent(3)`：L1/L2 或 v2 多阶段折线、**`RadarStageWaypoint[16]` 编号徽章 `1→2→3`（栈上 `Utf8.TryWrite` 零分配格式化）**、SIPP 等待环、`Return` 回返锚点、冲刺触发点图标与近战身位扇区；
  - `ChannelEntities(4)`：Boss 面向、队友分层分色与自身朝向锥；3D 投影仅绘最终落点环与紧急撤离线。
- **v2 实时遥测顶栏与浮岛设置页**：
  - 顶栏实时展示 `Async X.Xms | Lag XXX/150ms`（`> 130ms` 琥珀、`> 150ms` 或 Guard Reflex 接管高亮告警）以及冲刺状态标签（`Ready` / `Active` / `Reserved(63s)` / 冷却倒计时）。
  - 主窗口「亲信战友」页（`TrustModule`，`ModuleOrder.Trust = 185`，4 页签，`/ae trust [on|off|radar|status|step <n>]`）已纳入 v2 异步求解开关、`NetworkLatencyCapMs`（`<= 150ms`）、攻略流派下拉选择与冲刺预留开关，PvP 区域自动隐藏。

## 9. 宿主集成、DI 无环装配与红线契约

- **双轨每帧与 `!IsPaused` 解耦**：Priority 5 `CombatRoutineService.RunFrame` 在帧采样发布及 `SyncPhaseStateBeforeFrameConsumers` 之后、调度器决策前同步调用 `ITrustCombatFrameConsumer`（独立于 `!IsPaused` 门控），并经 `SetTrustActiveSampling` 在 Trust/雷达开启时抑制脱战精简采样；Priority 10 `TrustFrameUpdater` 驱动脱战循环、走廊采样、`MovementArbiter` 与暂停态安全冲刺直通，PvP 区域自动静默释放主权。
- **`IWorldHintsProvider` 互斥独占与四项特殊信号**：`CompositeWorldHintsProvider` 在 Trust 激活时独占 `WorldHints`（避免与外部 BMR 双重 `HoldCasts`/`ForceCancelCast`），未激活时无缝回退 `BossModRebornWorldHintsAdapter`；v2 完整接线 `TrustSolverHintsAdapter` 的 `SuppressActions`、`SuppressTargetFacingActions`、`ImminentSpecialMode`、`ForbiddenDirectionsActive`，全部 23 职业 ACR 零改动生效。
- **无环 DI 装配与零破坏 ABI**：`TrustModuleStartup` 集中无环注册 v1/v2 全部单例，将 `TrustCombatCoordinator` 转发为 `ITrustCombatFrameConsumer` 与 `ITrustRadarStateSource` 同一实例；`IDalamudHost` 与 `AEAssist4.Loader` 零改动，`CombatRoutineContractVersion` 保持 `Current = 2` / `MinSupported = 1`。
- **5 项 `IMemApi*` 接缝**：`IMemApiMovement`（主线程 `RMIWalk` Hook，零 `SetPos`）、`IMemApiNavigation`（Navex 28 项 IPC 白名单 `AEAS0014`）、`IMemApiDutyControl`、`IMemApiWorldInteraction`、`IMemApiData.TryGetActionGeometry`（叠加既有 `IMemApiAction` 查疾跑 CD 与动画锁）。

## 10. 复审导航与五大绝本标杆（B1–B5）离线验收指南

### 10.1 复审快速阅读路径

| 复审关注点 | 优先阅读路径 |
|---|---|
| 模块边界、不变量与单点豁免清单 | `src/AEAssist4/Modules/Trust/AGENTS.md`、`src/AEAssist4.Analyzers/AGENTS.md`、`TrustModuleStartup.cs` |
| v2 双轨异步宿主、三缓冲、150ms 延迟模型与实时护栏 | `src/AEAssist4/Modules/Trust/Async/`（`LatencyBudgetModel`、`TacticalSnapshotChannel`、`AsyncTacticalComputeHost`、`SyncRealtimeGuard`、`ITacticalComputeExecutor`、`TacticalComputeModels`） |
| 绝本 8 类正交原语、声明式流派 JSON 与防震荡 8 人 CSP | `src/AEAssist4/Modules/Trust/Choreography/`（`ChoreographyPrimitives`、`StrategyProfile`、`ChoreographyGraphBuilder`、`CombinatorialSlotSolver`）、`Flow/TrustTimelineScriptBridge.cs` |
| Layer 3/4 精确解析 SDF、封顶网格 SIPP 与疾跑运动学 | `src/AEAssist4/Modules/Trust/Planner/`（`MultiStagePlanModels`、`AsyncSolverArena`、`AnalyticKeyframeExtractor`、`MultiStageCoupledPlanner`、`SprintKinematicPlanner`、`TacticalPipelineKernel`） |
| 非阻塞疾跑预约、职业护栏与 63s 跨阶段预留 | `src/AEAssist4/Modules/CombatRoutine/Scheduling/`（`SprintScheduleRequest`、`CombatScheduler`、`CombatRoutineService.Execution`）、`src/AEAssist4/Modules/Trust/Flow/TimelineSprintReservationAdvisor.cs` |
| 宿主双轨接入、桥接器、v2 雷达遥测与配置 | `src/AEAssist4/Modules/Trust/Bridge/`（`ChoreographyToPlannerAdapter`、`TrustCombatCoordinator`、`TrustFrameUpdater`、`TrustSolverHintsAdapter`）、`Ui/`、`Config/TrustSettings.cs` |
| v1 底座（走廊位图、仲裁、L0/L1/L2、SRD、刷本循环） | `src/AEAssist4/Modules/Trust/{Geometry,Solver,Cooperative,Navigation,Flow}/`、`Framework/MemApi/MemApi*.cs` |
| 10Hz 双向 150ms 仿真真值与 B1–B5 端到端回归 | `test/AEAssist4.CombatRoutine.Tests/Trust/`（`ClientPositionPacketQuantizer`、`DeterministicDelayedTacticalExecutor`、`MechanicAvoidanceDriver`、`UltimateBenchmarkTests`、`MechanicAvoidanceEndToEndTests`） |

### 10.2 确定性 10Hz / 双向 150ms 真值模型与五大绝本标杆（B1–B5）

离线回归通过两项确定性基础设施杜绝真实线程调度抖动并还原实机物理延迟：

- **`DeterministicDelayedTacticalExecutor`**：实现 `ITacticalComputeExecutor`，在测试线程内同步确定性调用 `TacticalPipelineKernel`，按虚拟时钟 `simNowMs + simulatedComputeLatencyMs`（默认 `20ms`，支持脚本化延迟序列与 `InvalidateEpoch` 抢占取消）挂入交付队列，零 `Thread.Sleep`、100% 比特级复现。
- **`ClientPositionPacketQuantizer`**：模拟真实 FFXIV 移动中 **`100ms`（10Hz）坐标上报节拍**、急停/大角度转向即时 flush、`75ms` Uplink + `75ms` Downlink（双向 **`150ms`**）以及确定性 `0~80ms` 服务端 tick 抖动；受击判定强制读取服务端滞后坐标与双拍静止真值。

`UltimateBenchmarkTests`（11 项回归）与 `MechanicAvoidanceEndToEndTests`（7 项 v1 闭环回归）共同构成发布门禁：

| 标杆 | 绝本场景 | 核心验收原语（声明式 JSON + 极薄脚本驱动） | 硬门禁结果 |
|---|---|---|---|
| **B1** | **TOP P2 索尼远近线**（Party Synergy） | `Game8` & `Moogle` 流派 JSON 热切换 + 4 组 ○×△□ Exact B&B + `Mid Glitch [20,26]y` 搭档偏移 `2.5y` 连续重投影 + `Remote Glitch >=35y` 极限拉距触发疾跑 | 0 滞后受击、0 换槽震荡 |
| **B2** | **FRU P3 时间压缩·绝**（Ultimate Relativity） | 11s/21s/31s 短中长因果链 + `Return` 反向剪枝锚点等式 + 定身前 `>=350ms` 朝外锁向防 Shadoweye | 回返落点误差 `<0.5y`、0 视线死宣、0 误炸 |
| **B3** | **FRU P4 结晶时间**（Crystallize Time） | `Tidal Light` `1.2s` 波次 `ActionEffect` `0ms` 即时穿尾解封 + 北侧 `Fragment of Fate` 水晶 `8.5y` 禁区 + 前置 `<55s` 软窗严守 `63s` 预留 | 0 吃浪、0 炸水晶、0 预留违规 |
| **B4** | **TOP P1 Looper → Pantokrator** | 跨阶段 `63s` 预留禁 Looper 预支 + Pantokrator 10Hz 连续跑动 `267ms` 切边 + RDM `Dualcast(1249)` 软窗暂缓 & NIN `Mudra(496)` Hard PONR 兜底 | 0 非 PONR 破坏职业状态、0 吃伤 |
| **B5** | **TEA Wormhole / 未来观测 α+β** | `Player ↔ Clone` 分身回放 + `Stillness` 提前 `<=400ms` 断输入并等 `StatusRemoved` 解禁 + 击退/强移复合 + 4 组队友扰动（路过/1.0s 迟疑/占错/阵亡） | 路过/迟疑 0 误让、占错/阵亡单阶段重绑定 `<=1` 次、0 静止违例 |

### 10.3 本地验收命令

```powershell
# 1. 构建宿主与测试工程（Debug / Release 均须显式指定 Platform=x64）
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64

# 2. 运行全部 Trust 单元测试（含 v1 闭环 + v2 B1–B5 标杆 + v3 绝本/流程仿真与零分配门禁）
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -parallel none -namespace AEAssist4.CombatRoutine.Tests.Trust

# 3. 单独运行五大绝本标杆（B1–B5）与 10Hz/150ms 真值回归
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.Trust.UltimateBenchmarkTests

# 4. 校验 UI 文案、AGENTS 规则链预算与离线模拟器 UI 自动化（含亲信战友页与 2D 雷达浮窗）
node tools/check-ui-copy.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
dotnet build test/AEAssist4.Simulator -c Debug -p:Platform=x64
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ui-test
```

## 11. v2 → v3 架构演进：跨阶段黑板、14 分区剧本包与流式 NPC 副本流程

Trust v2 建立了主线程 `< 0.15ms` 护栏 + 专用单后台线程多阶段耦合规划引擎与绝本 8 类正交原语，但全版本副本机制知识与 2.0–7.0 四人本 NPC 流程仍依赖手工编写或通用 `AutoHazardSensor` 推导，且缺乏跨阶段空间地标/序列持久化能力。Trust v3 在**严格保持 `CombatRoutineContractVersion = 2` 零破坏性、不改动 `IDalamudHost` 与 `AEAssist4.Loader`、不引入任何 `SetPos` 瞬移**的前提下，通过四层解耦完成全版本副本剧本化与 NPC 流程流式化升级。

### 11.1 底层感知微补丁（Contracts / MemApi / Simulation，零破坏 ABI）

- **契约层增量扩展（`src/AEAssist4.CombatRoutine.Contracts/CombatFrame/`）**：
  - 新增 `EntityObjectKind` 枚举；
  - 向 `EntitySnapshot` 追加 8 项具名 `init` 可空/默认兼容字段：`ObjectKind`、`OwnerObjectId`、`EventState`、`ModelState`、`AnimState1`、`AnimState2`、`RenderFlags`、`CastTotalMs`（已有构造调用零破坏）；
  - 向 `StatusSnapshot` 追加 `ExtraParam`（承接麻将序号、层数、方向角等原生附加参数）；
  - 向 `CombatEventKind` 追加 `EventVfx` 与 `LegacyMapEffect`，保持 `CombatRoutineContractVersion = 2`。
- **采集与仿真贯穿（`Framework/MemApi/` & `test/AEAssist4.Simulation/`）**：
  - `MemApiCombatFrameSnapshotSource` 填充 `ObjectKind` / `OwnerObjectId` / `CastTotalMs` / `ExtraParam`，并在 `TrustActiveSampling` 开启时经静态偏移 + `ReadProcessMemory` 安全读取原生 `EventState` / `RenderFlags` / `ModelState` / `AnimState1` / `AnimState2`，严格维持 256 实体零堆分配缓冲容量；
  - `MemApiCombatEventCapture` 补齐 `EventVfx` / `LegacyMapEffect` 解码与 `SetDirectorData` 捕获；
  - `SimulatedCombatWorld` 同步支持全部实体感知字段、`Status.ExtraParam` 与 `EventVfx` / `LegacyMapEffect` / `NpcYell` 事件发射，由 `TrustPerceptionSeamTests` 回归守护。

### 11.2 独立纯库 SDK（`src/AEAssist4.Trust.EncounterSdk/`）

独立 `net10.0` 纯库，仅引用 `AEAssist4.CombatRoutine.Contracts`（`Private=false`）与 `AEAssist4.Analyzers`，**零 Core / 零 Dalamud / 零 `SetPos` / 稳态热路径 `0 B` 堆分配**：

| 模块 | 核心类型 | 设计要点 |
|---|---|---|
| 跨阶段黑板 | `EncounterBlackboard` | 跨越同一 Pull 全部阶段永久存活（仅 `ResetRun()` 清空）：32 槽 `PersistedSpatialMarker`（含 `UpsertSpatialByEntity`、`GetSpatialsByTag`、`SortClockwiseAround` 与 `ExposeToRadar` 地标标签）、8×16B 字节序列槽（如奈尔台词 / 信念崩塌序列）及 64 槽类型化键值（`Int64`/`Float`/`Vector2`/`EntityId`/`BitMask`）。 |
| 状态机与组件模型 | `EncounterModule`、`EncounterStateMachine` / `Builder`、`EncounterComponent` | 24 类强类型事件虚方法（施法/结算/Buff/连线/点名/地图特效/EventState/EventVfx/NpcYell/模型状态等）；跨阶段追踪组件覆写 `KeepOnPhaseChange => true` 在转阶段保留实例并收到 `OnPhaseChanged`。 |
| 40+ 标准机制组件 | `Components/`（`AoeComponents`、`DynamicAoeComponents`、`CooperativeComponents`、`TetherAndTowerComponents`、`KinematicsComponents`、`CombatAndPersistenceComponents`） | 覆盖定/动态 AOE、钢铁/月环/扇形/直线/十字/连续穿尾、分散/分摊/踩塔/连线/拉断锁链、击退/凝视/热病/薄冰/强移/错乱、优先转火/驱散/打断与跨阶段 `PersistentObjectTracker`。 |
| 抽象输出接缝 | `ITrustMechanicSink`、`SdkPayloads` | 纯值类型零分配载荷，将机制预警、协同槽位、距离带、回返锚点、冲刺窗口与黑板地标推送至宿主适配器，解耦任何寻路/求解器实现。 |
| 流式 C# 副本流程 SDK | `Flow/`（`DungeonFlowAttribute`、`DungeonFlowModule`、`DungeonFlowGraph` / `IDungeonFlowBuilder`、`DungeonFlowNodes`、`NpcRoleBehaviorProfile`、`DungeonFlowRuntime`） | 强类型流式声明 `Pull`（拉怪波次与单波/一波拉策略）、`Interact`（门/开关/宝箱/区域谜题）、`Boss`、`Transition`（传送/捷径）与 `BranchGate`（动态分支门，如溶洞红珊瑚/静语庄园 Return）；内置 T/H/M/R/C 五职能行为矩阵（非 T 严守 `NpcTankLead` + `DragAggroToNpcTank`）。 |
| 确定性包索引 | `Packs/`（`EncounterModuleAttribute`、`TrustPackIndex` / `TrustPackEntry` 及源生成 `TrustPackIndexJsonContext`） | 启动期仅按索引定位 `TerritoryId` / `PrimaryDataId` / `DutyKey` 对应单包 DLL 与 SHA-256，不扫描全部程序集。 |

### 11.3 宿主运行时集成（`Modules/Trust/Encounters/`、`Flow/`、`Ui/`）

```mermaid
flowchart LR
    Frame["CombatFrame + 24类增量事件"] --> Tracker["EncounterWorldTracker (256实体/8队友零分配视图)"]
    Tracker --> Host["TrustEncounterHost (1.0ms×5帧/异常熔断)"]
    Loader["TrustPackLoader + TrustPackLoadContext (可回收ALC单包流式加载)"] -. "按Territory/PrimaryDataId/DutyKey按需装配" .-> Host
    Loader -. "DungeonFlowModule" .-> FlowV3["DungeonFlowEngine v3 (流式C#优先 / 兼容JSON清单)"]
    Host --> Mod["Active EncounterModule + EncounterBlackboard (跨阶段持久)"]
    Mod --> Sink["TrustMechanicSinkAdapter (零分配翻译)"]
    Sink --> V2["v2 TrustCombatCoordinator (Layer 1-4 异步规划 + SyncRealtimeGuard)"]
    Mod -. "PersistedSpatialMarker (ExposeToRadar)" .-> Radar["2D 战术雷达 (NL-1/2/3 / CRYSTAL 地标 + 阶段/流程遥测)"]
    Host -. "未命中或熔断回退" .-> Fallback["AutoHazardSensor 通用推导"]
```

- **`EncounterWorldTracker`**：增量合成 256 实体/8 队友 `EncounterWorldView` 与 24 类事件流，热路径零堆分配。
- **`TrustMechanicSinkAdapter`**：将 `ITrustMechanicSink` 输出零分配翻译为 v2 `HazardPrimitive` 与 8 类 `ChoreographyPrimitives`（含 `SlotAssignmentRule`、`CloneProjectionRule`、`CoupledBandConstraint`、`TemporalAnchorConstraint`、`TrailingWaveSpec`、`KinematicsOverrideSpec`、`SprintWindowDeclaration`），直接复用 v2 异步双轨与 10Hz/150ms 物理口径。
- **`TrustPackLoader` & `TrustPackLoadContext`**：启动期仅读取 `TrustPacks/pack-index.json`（不加载任何 Pack DLL）；进本按需以 `File.ReadAllBytes` → `MemoryStream` 注入独立可回收 `AssemblyLoadContext`（`isCollectible: true`，绝不锁定磁盘 DLL），切本/换包时自动卸载回收。
- **`TrustEncounterHost`**：托管当前激活的 `EncounterModule`，经 `IComputeClock` 监控单帧耗时，连续 5 帧超 `1.0ms` 或抛出任何未捕获异常即刻熔断卸载并无缝回退 `AutoHazardSensor`。
- **`DungeonFlowEngine` v3 与 2D 雷达遥测**：优先由 `TrustPackLoader` 装配对应 `TerritoryId` 的流式 C# `DungeonFlowModule`（缺失时自动兼容既有 JSON `DungeonManifest`）；`RadarRenderSnapshot` 增量新增黑板持久空间地标槽与当前机制阶段/流程节点遥测，2D 雷达实时绘制如绝巴哈 `NL-1`/`NL-2`/`NL-3`/`MY-NL` 与绝伊甸 `CRYSTAL` 标注。

### 11.4 离线 Roslyn 转译工厂与 14 分区剧本包（`tools/AEAssist4.TrustScriptGen/` & `trust-packs/`）

- **离线转译与 Gate 1–5 门禁**：`tools/AEAssist4.TrustScriptGen`（独立离线 CLI，支持 `extract` / `compile-all` / `audit`）基于 Roslyn 递归静态符号表求值提取全版本副本机制与旧版 `TrustConfig` 语义（强制剔除全部 `SetPos`、`TriggerLines`、`|Y| >= 200` 与内联 C#），输出独立解决方案 `trust-packs/AEAssist4.TrustPacks.sln`（仅引用 `AEAssist4.Trust.EncounterSdk`、`AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.Analyzers`，零 Core/Dalamud 依赖，Debug & Release x64 均 0 Warning）。
- **14 分区剧本包全量覆盖**：包含 6 个资料片四人本包（ARR/HW/SB/ShB/EW/DT，共 **103 个强类型流式 C# `DungeonFlowModule`**，其中 36 本融合净化后的旧版 `TrustConfig` 路径并内置溶洞红珊瑚/静语庄园钥匙与 Return/铜铃升降梯/黄金谷果实/幻龙残骸捷径等区域解谜）、1 个绝境战专包（`TrustPack.Ultimates`）、3 个大型/零式/24 人本包、2 个讨伐极神包、1 个深层/多变/异闻包与 1 个特殊/探索/剧情战包，总计 **1,366 个 Boss `EncounterModule`**；明细见 [trust-coverage-matrix.md](trust-coverage-matrix.md)。
- **8 大绝境战深度精修与跨阶段联动（`TrustPack.Ultimates`）**：
  - **绝巴哈（UCOB）**：5 阶段状态机，P1 经 `PersistentObjectTracker` 捕获 3 枚拘束器（`Oid 0x1E88FF`）写入 `EncounterBlackboard` 并以 `NL-1`/`NL-2`/`NL-3` 投射至 2D 雷达；P2 完整展开 14 条奈尔台词序列；P3 灾厄三重奏基于巴哈姆特实时方位调用 `SortClockwiseAround` 动态映射 OT/Party/MT 拘束器并以 `MY-NL` 高亮本机目标拘束器，贯穿进军/黑炎/天地/连击/群龙八重奏（`MandatoryHard` 疾跑）与 P4/P5 百万核爆/地火穿尾；
  - **其余 7 大绝本**：绝神兵（UWU，蛮神觉醒跨阶段黑板与土石流/石牢/乱击疾跑）、绝亚历山大（TEA，P2 麻将/Nisi + P4 未来观测 α/β 分身跨帧黑板投影）、绝龙诗门神/本体（DSW1/DSW2，次元裂隙与 P6→P7 灭杀誓言跨阶段黑板）、绝欧米茄（TOP，P1–P6 `DynamisTracker` 跨阶段层数黑板与 63s 预留）、绝伊甸（FRU，P1–P5 北侧友方水晶 `CRYSTAL` 跨阶段黑板保护与 `Return`/结晶时间疾跑）及 7.x 绝本（DMU，5 阶段真伪与元素水晶跨阶段黑板）；全部 8 绝本均通过 `TrustUltimatePacksPartATests` 与 `TrustUltimatePacksPartBTests` 的真实 `TrustPackLoader` + 10Hz/150ms 双轨异步仿真回归（0 可规避受击、单帧 `< 1.0ms`、稳态 `0 B` 堆分配）。

### 11.5 v3 复审导航与本地验收命令

| 复审关注点 | 优先阅读路径 |
|---|---|
| 底层感知微补丁与仿真支撑 | `src/AEAssist4.CombatRoutine.Contracts/CombatFrame/`、`src/AEAssist4/Framework/MemApi/MemApiCombatFrameSnapshotSource.cs`、`MemApiCombatEventCapture.cs`、`test/AEAssist4.CombatRoutine.Tests/Trust/TrustPerceptionSeamTests.cs` |
| v3 纯库 SDK（黑板/状态机/40+组件/流式流程） | `src/AEAssist4.Trust.EncounterSdk/`（`EncounterBlackboard`、`EncounterStateMachine`、`Components/`、`Flow/`、`Packs/`）、`TrustEncounterSdkTests.cs` |
| v3 宿主运行期与流式引擎 | `src/AEAssist4/Modules/Trust/Encounters/`、`Flow/DungeonFlowEngine.cs`、`Ui/TrustRadarOverlayRenderer.cs`、`TrustEncounterHostIntegrationTests.cs` |
| 离线转译工厂、14 包与覆盖矩阵 | `tools/AEAssist4.TrustScriptGen/`、`trust-packs/`、[trust-coverage-matrix.md](trust-coverage-matrix.md)、`TrustDungeonFlowPacksTests.cs` |
| 8 大绝境战深度精修与 10Hz/150ms 仿真 | `trust-packs/TrustPack.Ultimates/`、`TrustUltimatePacksPartATests.cs`、`TrustUltimatePacksPartBTests.cs` |

```powershell
# 重建离线转译工具与全量 14 分区剧本包（Debug & Release 均须 0 Warning）
dotnet build tools/AEAssist4.TrustScriptGen -c Release -p:Platform=x64
dotnet build trust-packs/AEAssist4.TrustPacks.sln -c Debug -p:Platform=x64
dotnet build trust-packs/AEAssist4.TrustPacks.sln -c Release -p:Platform=x64

# 离线抽取与 Gate 1–3/5 审计（刷新 pack-index.json SHA-256 与 docs/trust-coverage-matrix.md）
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll extract
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll audit
```

## 12. v3 → v4 架构演进：共享黑板、源码按需编译、8 人确定性站位与可视化工具链

Trust v3 建立了纯库机制 SDK、14 分区预编译剧本包与 103 个四人本流式 C# 流程，但在跨子系统状态共享、单副本快速定制与热重载、多客户端 8 人站位零冲突、按副本多攻略与输出保持优化、实机受击取证以及离线回放与可视化编辑上仍有明显缺口。Trust v4 在**严守 `CombatRoutineContractVersion = 2` 零破坏 ABI、`IDalamudHost`/`AEAssist4.Loader` 零改动、零 `SetPos` 瞬移与热路径 0 B 堆分配**的前提下完成六大支柱升级。

### 12.1 全宿主 Run 级共享黑板（`IRunBlackboard` & `RunBlackboardService`）

- **契约与零分配实现（`src/AEAssist4.CombatRoutine.Contracts/Encounter/`）**：新增 `SharedBlackboardTypes`、`IRunBlackboard` / `IRunBlackboardRead` 与定长零堆分配实现 `SharedEncounterBlackboard`（覆盖变量、标志位、`Int64`/`Float`/`Vector2`/`EntityId`/`BitMask`、32 槽持久化空间地标与 8 条字节序列槽），并在 `ITimelineEncounterContext` 与 `ITimelineJobContext` 增量暴露带默认实现的 `Blackboard` 属性（零破坏既有脚本 ABI）。
- **宿主唯一生命周期与双边打通**：`RunBlackboardService`（`[Service]` 单例，`Modules/CombatRoutine/Timeline/`）同时接线 `EncounterSensorHost`、`TimelineScriptHost`、`CombatRoutineService` 与 `TrustEncounterHost`；`AEAssist4.Trust.EncounterSdk.EncounterBlackboard` 通过 `AttachSharedBlackboard` 透明直通宿主共享黑板（100% 兼容 14 分区剧本包既有调用）。
- **严格 Run 级语义**：仅当 `TimelineInterpreter.RunGeneration` 变化（开怪/团灭重开/切本）调用 `SyncRun` 时才清空，**转阶段绝不清空**；所有变更边沿自动按来源记入结构化战斗日志（时间轴侧记 `enc.bb.write` / `enc.bb.reset`，Trust 侧记 `trust.bb.write`）。

### 12.2 源码优先 + 进本按需单副本 Roslyn 编译与磁盘缓存

```mermaid
flowchart LR
    Src["TrustScripts/trust-index.json + 纯 .cs 源码"] --> Loader["TrustPackLoader (v4 源码优先 / 优雅回退 v3 DLL)"]
    Ovr["Config/Trust/Overrides/<DutyKey>/*.cs 用户覆写"] --> Loader
    Loader --> Compiler["TrustScriptCompiler (安全静态扫描 + SHA-256 指纹)"]
    Compiler -- "命中缓存" --> Cache["TrustScripts/.cache/<DutyKey>_<hash>.dll"]
    Compiler -- "首次或改动" --> Roslyn["单副本 1~N 个 .cs 按需 Roslyn 编译 -> 写入 .cache/"]
    Cache --> Alc["TrustPackLoadContext (可回收 ALC, 不锁盘)"]
    Roslyn --> Alc
    Alc --> Host["TrustEncounterHost + DungeonFlowEngine"]
    V3["TrustPacks/pack-index.json + 14 包预编译 DLL"] -. "源码缺失时优雅回退" .-> Loader
```

- **源码真源与导出（`TrustSourceIndex` & `TrustScriptGen export-sources`）**：`trust-packs/` 作为唯一源码真源，`TrustScriptGen export-sources` 静态解析全部 `[EncounterModule]`（含 `DeclareStrategies` 声明的 `StrategyPresetIds`）与 `[DungeonFlow]`（含 `AddBoss<T>` 引用及同目录配套组件），生成确定性 `trust-packs/trust-index.json` 并将纯 `.cs` 与索引导出至 `Output/{Debug,Release}/TrustScripts/`。
- **按需单副本编译与安全门禁（`TrustScriptCompiler`）**：进本按 `TerritoryId` / `ContentFinderConditionId` 仅提取当前副本所需的 1~N 个 `.cs`，在 Roslyn 编译前强制执行安全静态扫描（阻断 `SetPos`/`SetPosition`、`System.IO`/`System.Net`/`System.Threading`/`Process`/`InteropServices`、`unsafe`、非法中文字面量与 `Stopwatch`），以全部源码内容 SHA-256 命中 `TrustScripts/.cache/` 磁盘缓存，经可回收 `TrustPackLoadContext` 装载且绝不锁定磁盘文件。
- **双模加载、后台预热与单文件热重载（`TrustPackLoader`）**：支持同步 `CompileDutyOnDemand`、非阻塞后台预热 `EnsureDutyCompiledAsync` 及 `HotReloadDuty` 热重载；优先叠加 `Config/Trust/Overrides/<DutyKey>/*.cs` 用户覆写，当源码目录缺失时自动优雅回退至 v3 `TrustPacks/pack-index.json` 预编译 DLL 模式。

### 12.3 8 人确定性站位解析与输出保持（Uptime）槽位优化

- **8 客户端乱序零冲突站位（`PartyPositionResolver` & `PartyRosterSnapshot`）**：
  - 在 `PartyMemberSnapshot` 增量追加 `ResolvedPartyPosition`，在 `EncounterWorldView` 新增零分配站位查询（`GetPartyPosition` / `GetEntityPartyPosition`）；
  - `PartyPositionResolver`（`Modules/Trust/Cooperative/`）按 `(JobSortRank, EntityId)` 确定性推导全队最多 8 人的无碰撞双射 `EntityId ↔ PartyPosition`（`MT..D4`），并支持 `PartyPositionOverrideTable` 按 `EntityId` 或槽位显式锁定，保证 8 台小队顺序各异的客户端解析结果 **100% 一致**且热路径 0 B GC。
- **Uptime 感知槽位求解（`SlotUptimeAffinity` & `CombinatorialSlotSolver`）**：
  - 在 `SdkPayloads` 与 `ChoreographyPrimitives` 新增 `SlotUptimeAffinity`（`Neutral` / `MeleeMaxUptime` 近战内圈贴 Boss / `CasterLowMove` 法系低移动 / `OuterBait` 远敏外圈引导）；
  - `CombinatorialSlotSolver` 在 8×8 匈牙利与 Exact B&B 双路径均引入规范序成员排序、双线性优先级破对称与 `SlotUptimeAffinity` 收益项，在**严守 `AllowedPositions` / `PreferredPosition` 攻略硬约束**的前提下最大化近战与读条输出保持，稳态保持 0 B 堆分配。

### 12.4 按副本独立多攻略方案体系与 `/ae trust strat`

- **独立声明与热切换（`src/AEAssist4.Trust.EncounterSdk/Strategy/`）**：新增 `EncounterStrategyModels`、`EncounterStrategyCatalog`、`EncounterStrategyRuntime` 与 `EncounterModule.DeclareStrategies` 钩子；每个副本独立声明多套主流攻略预设与细粒度机制选项，并持久化于 `TrustSettings.EncounterStrategies`（不污染其余副本）。
- **浮岛 UI 与聊天命令热切换**：主窗口 `TrustModule` 展示当前副本活跃攻略预设与各机制选项覆写；支持 `/ae trust strat [预设名|reset]` 实时查询、切换当前副本攻略或恢复默认（非独立攻略副本自动回退切换全局 `StrategyProfileCatalog` 预设）。
- **六大核心绝本多攻略与 Uptime 升级**：`TrustPack.Ultimates` 已为 **UCOB / FRU / TOP / TEA / DSW2 / UWU** 六大绝境战落地 `DeclareStrategies`（各含 3 套主流预设及 2–3 项真实驱动站位与优先级的独立机制选项，默认预设与 v3 行为 100% 兼容），全量对接 `ActiveStrategy`、`GetPartyPosition` 与 `SlotUptimeAffinity`。

### 12.5 `combat-log-v1` `cat="trust"` 诊断与未规划受击抓拍

- **11 类低频边沿 `trust.*` 事件**：在 `CombatLogCategory` 新增 `Trust`（`"trust"`），由 `CombatLog.Trust.cs` / `CombatLogSession.Trust.cs` 提供零分配守卫入口，涵盖 `trust.load`、`trust.compile`、`trust.flow.node`、`trust.phase`、`trust.bb.write`、`trust.slot.assign`、`trust.slot.rebind`、`trust.move.plan`、`trust.sprint.plan`、`trust.guard.fallback` 及 **`trust.hit.unplanned`**（当玩家受到未在活跃机制计划中的高危伤害时自动抓拍 `actionId`/`sourceDataId`/`damage`/`playerX`/`playerZ` 与阶段上下文）。
- **离线诊断闭环**：`tools/combat-log-analyzer.mjs` 升级支持 `diagnose --focus trust` 与 HTML 报告 Trust 诊断面板，自动汇总加载/编译耗时、流程推进、黑板写入、槽位重绑定、护栏熔断与按 `actionId` 归类的未规划受击补洞建议；详细字段定义见 [combat-log-schema-v1.md](combat-log-schema-v1.md)。

### 12.6 FFLogs 闭环仿真（`TrustReplay`）与外部可视化工作台（`Trust Studio`）

- **离线闭环仿真与多攻略 A/B 对比（`tools/AEAssist4.TrustReplay` → `Output/Tools/TrustReplay/`）**：
  - 支持 `replay`（兼容国服 FFLogs 缓存 JSON + 可选 `.replay-augment.json`）、`replay-log`（直接回放 `combat-log-v1` JSONL）与 `compare`（`StrategyAbComparator` 多攻略/多视角 A/B 差异对比）；
  - 复用真实 10Hz/150ms 滞后真值（`ReplayPacketQuantizer`、`ReplayDelayedTacticalExecutor`）与队友对抗扰动，量化输出 `AvoidableHits`、`UnavoidableHits`、`MeleeOutOfRangeSec`、`TotalMoveDistanceYalms`、`AvgScriptFrameUs` 与 `SteadyStateAllocBytes`，并可导出 `combat-log-v1` JSONL 与 2D 轨迹 JSON。
- **外部可视化工作台（`tools/AEAssist4.TrustStudio` → `Output/Tools/TrustStudio/`，一键入口 `open-trust-studio.bat`）**：
  - 仅绑定 `127.0.0.1` 回环地址的本地 HTTP 服务，全部写接口强制校验 `X-Studio-Token`，`TrustStudioPathGuard` 严格拒绝任何路径穿越，保存用户覆写前强制通过 `TrustScriptCompiler` 安全静态扫描与 Roslyn 编译校验；
  - 提供 `/api/index`、`/api/flow`、`/api/duty`、`/api/encounter`、`/api/compile-check`、`/api/save-override`、`DELETE /api/override`、`/api/replay` 与 `/api/parse-combat-log`；
  - 内嵌零 npm 依赖暗色浮岛风格三合一 SPA（副本流程 DAG 可视化 / Boss 机制与 8 人多攻略工作台 / 2D 轨迹回放与 `combat-log-v1` 日志诊断一键跳转，支持中英切换）。

### 12.7 v4 复审导航与本地验收命令

| 复审关注点 | 优先阅读路径 |
|---|---|
| 全宿主共享黑板与 `cat="trust"` 日志 | `src/AEAssist4.CombatRoutine.Contracts/Encounter/SharedEncounterBlackboard.cs`、`src/AEAssist4/Modules/CombatRoutine/Timeline/RunBlackboardService.cs`、`src/AEAssist4/Framework/Log/CombatLog.Trust.cs`、`TrustSharedBlackboardAndLogTests.cs` |
| 源码优先编译缓存与热重载 | `src/AEAssist4/Modules/Trust/Encounters/TrustScriptCompiler.cs`、`TrustPackLoader.cs`、`tools/AEAssist4.TrustScriptGen/Generate/SourceExporter.cs`、`TrustSourceCompileAndCacheTests.cs` |
| 8 人确定性站位、Uptime 与多攻略 | `src/AEAssist4/Modules/Trust/Cooperative/PartyPositionResolver.cs`、`src/AEAssist4.Trust.EncounterSdk/Strategy/`、`TrustPartyPositionAndStrategyTests.cs`、`TrustUltimateMultiStrategyTests.cs` |
| FFLogs 闭环仿真与 Trust Studio | `tools/AEAssist4.TrustReplay/`、`tools/AEAssist4.TrustStudio/`、`open-trust-studio.bat`、`TrustFflogsReplayTests.cs`、`TrustStudioServerTests.cs` |

```powershell
# 1. 构建 v4 工具链（Release x64，0 Warning）并导出源码索引与全量审计
dotnet build tools/AEAssist4.TrustScriptGen -c Release -p:Platform=x64
dotnet build tools/AEAssist4.TrustReplay -c Release -p:Platform=x64
dotnet build tools/AEAssist4.TrustStudio -c Release -p:Platform=x64
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll export-sources
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll extract
dotnet Output/Tools/TrustScriptGen/AEAssist4.TrustScriptGen.dll audit

# 2. 启动外部可视化工作台（127.0.0.1 回环，默认自动打开浏览器）
.\open-trust-studio.bat

# 3. 离线回放与多攻略 A/B 对比 / 战斗日志 Trust 诊断
dotnet Output/Tools/TrustReplay/AEAssist4.TrustReplay.dll replay --fflogs <fflogs.json> --pos D1 --strategy game8
dotnet Output/Tools/TrustReplay/AEAssist4.TrustReplay.dll compare --fflogs <fflogs.json> --strat-a game8 --strat-b moogle
node tools/combat-log-analyzer.mjs diagnose <log.jsonl|zip> --focus trust
```

---

## 13. 统一 FFLogs 影子替换三引擎仿真与纯数据标点体系（v5）

原地收口 `tools/AEAssist4.TrustReplay` 与 `tools/AEAssist4.TrustStudio` 为全仓唯一的 FFLogs 采集、三引擎无伤害闭环仿真与可视化复盘工作台（移除冗余 `tools/fflogs-job-audit.mjs`）：

- **统一数据层（`TrustReplay/Data/`）**：`FflogsV2Client`（唯一 FFLogs v2 GraphQL 采集器，抓取 `phaseTransitions`、敌友全量事件与 `includeResources: true` 坐标）、`EncounterTape`、`ArenaCoordinateCalibrator`（自动检测 `100x` 缩放与平移，零标点依赖）、`SparseTrajectoryReconstructor`（速度钳位插值 + 瞬移阶跃）、`RaidBuffCatalog`（真实队友漂移团辅窗口）、`EncounterSignalSynthesizer`（6 大绝本缺失客户端信号反推合成 + `FidelityReport`）。
- **四级 0 死亡替身选择（`SubstitutionTargetSelector`）**：硬门禁过滤阵亡、非战斗（`inactive-in-fight`）与 `Unknown`/`LimitBreak` 虚拟演员；按 `ExactJob` → `SameSubRole`（跨职业替身）→ `SameRole` → `Explicit` 自动匹配，并生成只读 `HumanGhostReference` 对照线。
- **纯数据场地标点库（`config/waymarks/` + `TrustReplay/Waymarks/`）**：直接兼容 `Em-Six/FFXIVWaymarkPresets`（`WaymarkPresetPlugin`）单对象/数组 JSON，按副本×攻略分层解析并经 `MockMemApiFieldMarkers` 注入；**无标点时返回 `WaymarkPresetDocument.Empty`，100% 零影响运行**。
- **三引擎无伤害闭环内核（`TriEngineReplayRunner` + `MechanicAdjudicator`）**：基于 `SimulationMode.MechanicsOnly`（跳过暴击/直击随机数与扣血，保留零方差 `基础威力 × 真实团辅倍率`），同帧耦合 ACR（动态加载 23 职业 DLL）+ Timeline（共享 `IRunBlackboard`）+ Trust（10Hz/150ms 避险），实时触发滑步窗外断读条、近战射程/身位、突进/后跳位移回写（`ActionDisplacementCatalog`）与防击退/减伤覆盖评分（`DefensiveActionMap`）。
- **统一复盘工作台（`TrustStudio`）**：新增 `GET /api/waymarks`、`POST /api/waymarks/import`、`POST /api/tape/inspect`、`POST /api/tri-replay`；前端叠加可选标点层、`HumanGhost` 虚影轨迹与可点击跳帧的 **5 轨联动甘特图**（Boss/团辅/时间轴/替身 ACR/HumanGhost）。

```powershell
# 1. 拉取 FFLogs 战斗并运行三引擎影子替换闭环回放（支持 --no-waymarks 验证零依赖）
dotnet Output/Tools/TrustReplay/AEAssist4.TrustReplay.dll fetch --encounter 1073 --realm global --out-dir artifacts/replays/ultimates/raw
dotnet Output/Tools/TrustReplay/AEAssist4.TrustReplay.dll tri-replay --fflogs <bundle.json> --encounter ucob --strategy game8 --acr-dir Output/Release/ACR
dotnet Output/Tools/TrustReplay/AEAssist4.TrustReplay.dll matrix --fflogs <bundle.json> --encounter ucob --strategies game8,cn-pug,naur
dotnet Output/Tools/TrustReplay/AEAssist4.TrustReplay.dll waymarks --encounter ucob --strategy game8
```
