# 机制避险故障模式库（按六层归类）

本文件沉淀跨副本通用的机制避险故障模式、日志特征与核查不变量。每次排查出新的通用根因时，按文末模板追加；单一主题条目增多后可拆分为 `references/<topic>.md`。

---

## 层 1：脚本与感知层

### 1.1 重复发圈（`AutoHazardSensor` 未抑制）
- **现象特征**：`CastStarted` 瞬间目标点突然偏移或高频来回跳变。
- **日志信号**：同一技能读条开始时 `trust.move.plan` 的 `hazards` 计数出现非预期倍增。
- **核查不变量**：脚本组件必须通过 `RegisterOwnedIds` 声明其接管的全部 `ActionId`（含纯视觉读条）、`HeadmarkerId` 与 `TetherId`。

### 1.2 脚本几何 / 原点 / 预测计时失配
- **现象特征**：`trust.hit.unplanned` 报告 `script_active_hit_outside`，或提前跳回正在判定的 AoE。
- **日志信号**：对照 `enc.event`（`CastStarted`）的 `castX`/`castZ`/`castRot`/`castType`/`effectRange`/`xAxis`/`omenId`/`targetArea`，与脚本发射参数或 `CastFinished` 实际结束时刻不一致。
- **核查不变量**：形状、半径/半宽、原点来源须与 Lumina 一致；预测倒计时在真实 `OnCastStarted` 到达后必须重同步。
- **易踩陷阱**　长条的 `effectRange` 是长度，侧移距离看 `xAxis` 的一半。头标的事件主体可能是被点名队员，定向扇形应从施法者指向该队员。

### 1.3 场地边界 / 空洞失配
- **现象特征**：贴边或跨平台时求解器把玩家引向虚空或误判场地外。
- **日志信号**：`trust.arena_mismatch`（`script_walkable_but_floor_missing` 或 `script_outside_but_floor_solid`）。
- **地面缺失**　场内至少 3 个阻挡格共边连通，或玩家脚下单格被阻挡时告警。`insideBlockedCells` 是场内计入的总格数，`playerX/Z` 是玩家位置。孤立阻挡格仍参与寻路判定。脚本预热期间仅校验生效的场地。
- **核查不变量**：多腔体/岛屿场地避免用跨虚空的大矩形替代；动态挖空或切换阶段需对齐场地边界与 `BossArenaGate`。

### 1.4 脚本缺少归因标识
- **现象特征**：受击复盘日志无法把脚本危险区精确关联到对应技能。
- **核查不变量**：所有 `HazardSpec` 构造函数尽量显式传入 `actionId:`（见 `data/duties/AGENTS.md`）。

### 1.5 离开首领场地后仍沿用禁打规则
- **现象特征**　手选小怪后可以输出，目标死亡后无法自动接敌。
- **日志信号**　`trust.context` 仍显示上一阶段，玩家已在场外，后续战斗缺少 `target.switch`。
- **核查不变量**　无首领匹配、已脱战且越过场地缓冲区时释放旧阶段。战斗中首领暂时消失时保留阶段。

---

## 层 2–3：目标构造、纯库几何与多波求解层

### 2.1 重叠长短读条主轮视界截断
- **现象特征**：短读条与长读条重叠时，玩家先反向跑进长读条死角，或在边缘触发 20–30ms 高频乒乓。
- **日志信号**：刚踩入或离开短读条边缘的帧内，`trust.move.plan` 的 `TargetPoint` 在两个相距很远的点间瞬间翻转。
- **核查不变量**：首轮求解（`allowWave0Relaxation=true`）在无紧迫未满足硬目标时，必须强制覆盖完整联合视界 `nowSec + L0HorizonSafeSec`（`enforceJointHorizon` 须同时透传至 L0、`EvaluateAftermathCandidates`、`CoarseSippPlanner.Search`、`AnalyticRefiner.RefineCorridor/RefinePoint` 与 L2 验收）；确实无联合安全区时再跌落 `TryBuildWave0RelaxedPass`。

### 2.2 多重叠未来波次缺少方向梯度
- **现象特征**：多波降级阶段，玩家在多个等价危险位置之间无法偏向下一波真正安全的象限。
- **日志信号**：Wave 0 逃生方向随机或偏向远离下一波安全区的角落。
- **核查不变量**：`MultiWaveLookahead.EvaluateSingleFutureWaveEscape` 在单步/交替投影无法逃离多重叠未来威胁（如多十字簇）时，在有界场地内须有兜底采样以输出真实距离梯度，避免退化为平顶罚分。

### 2.3 切线拉直等待点违反运动学可达性
- **现象特征**：目标点很远（`dist > 10y`），却突然 `takeover=None`，甚至开疾跑原地罚站。
- **日志信号**：`trust.move.plan` 显示远距目标但 `takeover=None`，玩家坐标长时间静止。
- **核查不变量**：
  - `AnalyticRefiner.RefineCorridor` 的 `canWaitAtAnchor` 必须校验 `dist(anchor, candidate) / effSpeed <= (relT - departT) + 0.05f`，严禁丢弃前段接近路径并把 `Wait` 拉回起点。
  - `HybridAvoidanceSolver` L2 验收的 `arriveSec` 必须计入各航点累计等待时长 `totalWaitRel`。

### 2.4 SIPP / L2 放行晚到或危险格内原地等待
- **现象特征**：临近判定时求解器给出 `Unavoidable` 并让玩家原地站定直到吃死，或规划“等当前 AoE 炸完再迈一步”。
- **日志信号**：`playerMoving=false`、目标距当前位置很近且处于待结算威胁内，直到 `ActionEffect` 命中。
- **核查不变量**：
  - `CoarseSippPlanner.Search` 与 L2 验收须**硬拒绝** `arrivedAfterEarliestThreat`（不可仅靠软罚分）。
  - `CoarseSippPlanner` 在当前节点处于危险格（`IntervalId == 255`）时禁止原地等待危险结束（`maxDepart <= cur.ArrivalTimeSec + 0.05f`）。
  - L2 在 `alreadyMissedSnapshot` 时不得接受起点 `Wait` 计划，应交由 `ComputeEmergencyEscapePoint` 立即移动，并检查应急迟滞是否锁死在微小死区。

---

## 层 4–5：轨迹封装、实时护栏、离散位移与执行提示层

### 4.1 携带救命位移的短距保底计划被提前过期或误熔断
- **现象特征**：已有可用救命位移且目标安全，但技能始终没有被提交。
- **日志信号**：`trust.move.plan` 在极短时间内反复切换，`trust.guard.fallback` 出现 `ImminentHazardReflexFallback` 或 `LateCommitMismatch`。
- **核查不变量**：
  - `TacticalPipelineKernel` 在 `res.PlannedMobility.HasAction` 时，须保证末段 `DepartAtSec` 至少覆盖 `max(startSec + 0.5f, ExecuteAtSec + 0.5f)`，避免短距保底步行计划在下帧立即过期。
  - `SyncRealtimeGuard` 的 `IsLateCommitSpliceCompatible` 与 `ImminentHazardReflexFallback` 判定中，当存在 `PlannedMobility.HasAction && IsSurvivalMandatory` 且 `LandingPosXZ` 安全（且偏差仍在 `MaxTrackingDeviationYalms` 内）时须放行，避免在 `MobilityFsmSystem` 提交前丢弃救援计划。

### 4.2 `Unavoidable` 危局未推荐安全队友传送
- **现象特征**：步行已无法脱险（`Tier == Unavoidable`），安全队友在技能射程内但传送推荐为空或增益不足未触发。
- **日志信号**：`RecommendedTeleportAllyObjectId == 0` 或 `TeleportGainYalms` 为负。
- **核查不变量**：`WorldHintsAndEdgeLogSystem.BuildHintsContext` / `TrySelectRecommendedTeleportAlly` 在 `Tier == Unavoidable` 且步行目标本身不安全时，不应因短距门槛跳过推荐，也不能按「步行距 − 队友距不安全目标」得出负收益而扼杀救援。

### 4.3 高速位移 / 外部干扰引发护栏频繁回退
- **现象特征**：执行位移技能或受到击退后短时间内连续触发 `trust.guard.fallback`。
- **日志信号**：密集出现 `TrackingDeviationFallback`（偏离原步行轨迹）、`LateCommitMismatch`（晚落地拼接超容差）或 `ImminentHazardReflexFallback`。
- **核查不变量**：排查滑行/位移窗口与轨迹重建时机，先确认是否是上层规划错误诱发了多余的紧急位移（如 2.1）。

### 4.4 离散位移可用性五门核查顺序
排查「救命位移为何没放」时，按以下顺序逐门检查，避免跳步漏看：
1. `CombatObjectiveBuilder.BuildMobilityOptions` / `CollectSafeAlliesForMobility`（射程、安全窗、`IsSurvivalOnly`）
2. `MobilityEdgePlanner.ValidateDisplacementKinematics`（`SlideDash` 全程清障、`landSec` 早于死线缓冲）
3. `TacticalPipelineKernel` 轨迹保活（见 4.1）
4. `SyncRealtimeGuard` 接管与防误熔断（见 4.1）
5. `WorldHintsAndEdgeLogSystem` 推荐提示 / `MobilityFsmSystem` 提交门控

### 4.5 对敌位移的目标与落点
- **现象特征**　禁打时仍请求对敌位移，或后跳落点与预期方向相反。
- **日志信号**　对照 `trust.context`、位移目标、施放距离和 `sched.submit.fail`。
- **核查不变量**　对敌位移遵守当帧禁打规则。后跳按目标距离检查射程，按远离目标的固定距离计算落点。执行前按当前目标重算落点。无界场地已有采样时，滑步只能落在已确认且可达的地面上。

---

## 层 6：受击追踪与复盘层

### 6.1 友方宠物与有益 Buff 误报意外受击
- **现象特征**：战斗中无明显伤害却频发 `trust.hit.unplanned`（`status_only` / `status_applied`）。
- **日志信号**：源实体为队友召唤物/宠物，或应用的是增益类状态。
- **易踩陷阱**：`MemApiCombatFrameSnapshotSource.GetCategory` 会把**不可选中敌方 Boss 辅助实体**也标为 `CombatEntityCategory.Friendly` / `IsHostile == false`！**严禁**按 `Category == Friendly` 或 `IsHostile == false` 过滤，否则会漏报真实机制伤害与易伤。
- **核查不变量**：
  - 仅按 `OwnerObjectId` 归属玩家/小队、`Category == PartyMember` 与 `IMemApiData.GetStatusCategory(statusId) == 1`（有益 Buff）过滤。
  - `MechanicsUnplannedHitTracker` 存在**两个** `ObserveFrame` 重载（旧版与复盘版），任何过滤规则修改必须两边同步更新。

### 6.2 成功回避凝视后仍记录受击
- **现象特征**　结算时朝向安全，玩家未受伤也没有新增负面状态。
- **日志信号**　`trust.hit.unplanned` 将对应凝视的零伤害效果记为受击。
- **核查不变量**　按施法者、动作和结算时间匹配凝视，区分正视与背对要求。`CastFinished` 可能早于效果回执。实际伤害与负面状态独立记录。

---

## 新增条目模板

追加新模式时复制以下结构，聚焦可跨副本复用的不变量而非单个技能流水账：

```markdown
### X.Y <通用故障模式名称>
- **现象特征**：<用户或日志里看到的典型症状>
- **日志信号**：<关键事件名、字段值或时间关系>
- **易踩陷阱**：<可选，容易误改或漏改的边界>
- **核查不变量**：<通用修复原则与对应模块>
```
