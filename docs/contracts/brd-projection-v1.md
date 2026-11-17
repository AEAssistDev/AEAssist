# 投影契约（brd-projection v1）

执行面吃的是 `PlannerState`，世界给的是 `ICombatFrame`。两者之间那一步叫**投影**，实现在
`BardStateProjector` 的 `Project`（唯一的投影入口）。
本契约规定：**哪些字段被投影、凭什么、读不到时是什么、谁在消费它。**

契约的动机是一句话：**投影不许编造。** 冷启动（第一帧）与中途接管（换场、读条中、
量谱读不到）必须走同一条路径，且"我不知道"不能被写成"是 0"。后者在读数上完全无症状——
错误的动作被拒绝与被接受的推理一样自信。

## 起点：`EmptyUnknown` 而不是 `CreateStart`

`EmptyUnknown`（`src/AEAssist.ACR.BardAI/Bard/BardPlanningKernel.cs:423`）与
`CreateStart`（同文件 `:348`）的差别，就是"编造"与"不编造"的差别：

| | `CreateStart` | `EmptyUnknown` |
|---|---|---|
| 复唱组层数 | 每个组填满 `MaxCharges`，`Stamp = Applied` | 全部 `0` 层，`Stamp = Unknown` |
| 量谱 | 11 个字段各写一个"已知的 0" | **一个槽都不写**（`GaugeSlotCount = 0`） |
| `CombatEndMs` | `_horizonMs`（构造内核时的视界） | `PlannerClock.UnknownMs`；随后只有时间轴投影写入声明总长的估计值 |
| 用途 | 训练/教师/求解器夹具（"这一场从头开始"是真的） | 生产投影（"从头开始"是编的） |

`CreateStart` 的两条假设只对离线夹具成立，所以它没有被改掉；生产路径改走 `EmptyUnknown`。
计划 §5.1 的原话是"不得从 `CreateStart()` 带出满 CD、满资源、预设歌或完整状态时长"。

**为什么层数不能简单留 0**：`IsLegal` 对 `Charges == 0` 的组报
`"no charge left in the recast group"`，所以"全部 0 层"会让**所有带复唱的动作用不了**，
搜索域只剩等待。因此 `ProjectRecastGroups`（`:642`）必须逐组问一遍帧：读得到的组填真实层数
并标 `Observed`，读不到的组**才**留在 0 层 + `Unknown` 戳。这是"决定合法性的未知 ⇒ 不提交"
的正确读法，不是"把未知当 0"。

## 已知性怎么编码

三条互不替代的载体，同时存在是刻意的：

1. **哨兵值** `PlannerClock.UnknownMs = long.MinValue`。选 `long.MinValue` 而不是 `-1`
   是为了让漏判未知的减法一眼算出离谱数（`NowMs + UnknownMs` 会得到负数）。
2. **显式未知位**。`PlannerState.GcdRemainingUnknown` / `AnimationLockUnknown`
   （`src/AEAssist4.CombatRoutine.Ai/Planning/PlannerState.cs:49`、`:64`）。
   **只写哨兵不够**：`IsGcdReady` 是 `GcdRemainingMs <= 0`，而 `long.MinValue <= 0` 为真，
   于是"读不到"会被读成"已经就绪"——正好是 §5.1 禁止的缺值归一。
   位的**极性是反的**（`Unknown` 而非 `Known`）：默认 `false` 必须等于"已知"，
   否则今天所有直接写 `GcdRemainingMs` 的调用点会一夜之间变成"读数未知"。
3. **`PlanFactStamp`**（`src/AEAssist4.CombatRoutine.Ai/Planning/PlanFactStamp.cs`）。
   零值即未知；`IsKnown` 答"有没有数"，`IsReliable`（`Measured`/`Exact`）答"能不能进硬判定"。
   `PlanEnemySlot.IsActionable` 就用 `Stamp.IsReliable`，估计值不许过门。

## 字段矩阵

五列 = **来源 / 单位与时间域 / 已知性 / 失效条件 / 消费者**。
机器可核对的三列（来源档、用途档、分组）写在
`src/AEAssist.ACR.BardAI/Runtime/BardProjectionMatrix.cs` 的 `Rows` 里，由
`BardProjectionTests` 逐行钉住；本表补上散文两列。

**来源档**三个取值，含义固定：

- `Observed` —— 帧里直接有这个量，照搬。
- `Derived` —— 由帧的量算出或由模型常数兜底，**不是**照搬。
- `Absent` —— 结构上到不了规划器（帧契约没有这个量，或 `PlannerState` 没有对应字段，
  或没有写入点）。这是**缺能力**，不是"这一帧没读到"。

**用途档**两个取值：

- `Legality` —— 决定动作合不合法/安全。未知 ⇒ 不提交相关动作。
- `Valuation` —— 只影响估值。未知 ⇒ 可以估计/放行，但结果必须带缺口标记。

### (1) GCD 基准与速度、复唱组、动画锁、在途

| 字段 | 来源 | 单位与时间域 | 已知性 | 失效条件 | 用途 | 消费者 |
|---|---|---|---|---|---|---|
| `GcdRemainingMs` | `Observed`（`ExecutionWindow.GcdRemainingMs`） | 毫秒，相对帧时刻的**剩余** | 读得到 ⇒ 值 + `GcdRemainingUnknown=false`；读不到 ⇒ 哨兵 + `true` | 窗口不报 GCD；`GcdRemainingUnknown` 为真 | Legality | `IsLegal` 的 GCD 门（`BardPlanningKernel.cs:506`）、`NextGcdAtMs`、`CandidateActions` 的等待 |
| `GcdDurationMs` | `Derived`（帧报了用帧的，没报用模型常数） | 毫秒，单槽时长 | 恒已知；**没有未知位** | 帧不报单槽时长 ⇒ 退回 `GeneratedFacts.GcdSlotMs` | Valuation | 等待动作的保守时刻、`BardEventSchedule` |
| `AnimationLockRemainingMs` | `Observed`（`ExecutionWindow.AnimationLockRemainingMs`） | 毫秒，剩余 | 同 GCD，配 `AnimationLockUnknown` | 窗口不报；未知位为真 | Legality | `IsLegal` 的动画锁门（`:515` 先判未知位再比 `> 0`） |
| `RecastGroups[].Charges` | `Observed`（`ActionStateSnapshot.CurrentCharges`，经 `GroupKeyOf` 归组） | 层数，0..`MaxCharges` | 读得到 ⇒ `Observed`；读不到 ⇒ `0` + `Unknown` | 动作表没有该条目；`CanonicalId == 0`；同组多条取**最大**层数 | Legality | `IsLegal` 的复唱门（`"no charge left in the recast group"`） |
| `RecastGroups[].NextChargeAtMs` | `Derived`（`NextChargeRemainingMs` 或 `NowMs + perCharge`） | 毫秒，绝对时刻 | 满层时 `UnknownMs`（"没有下一层"不是"马上有一层"） | `CooldownDurationMs` 与模型常数取较大者 | Legality | 复唱门、`RemainingToNextChargeMs` |
| `InFlight[]` | `Observed`（`ExecutionHistory` 按 `AttemptId` 折叠终态） | 提交/生效时刻，毫秒 | 只有真正没定论的才进表（§5.5） | 历史被截断（`CutoffMs > 0`）⇒ 只是下界 | Legality | `PlannerState.HasInFlight`、重入判定 |
| `CastActionId` / `CastRemainingMs` | `Observed`（`Player.IsCasting` + 两个字段） | 动作 id、毫秒 | 没在读条 ⇒ 已知的 0（不是缺省值） | `IsCasting` 为真但字段缺失 ⇒ 按 0 | Legality | `BardEventSchedule` 的 `CastFinished` 边界 |

**`GcdDurationMs` 为什么没有未知位**：它只影响"按了以后多久能再按"的估值，不影响"现在能不能按"。
用模型常数是**有意的保守近似**，与"把缺失读成 0"是两件事，所以矩阵标 `Derived` 而不是
`Absent`，也不加未知位。

**`GroupKeyOf` 为什么必须查事实表**：帧的 `ActionStateSnapshot.RecastGroup` 是游戏自己的冷却组
下标；内核的组键来自 `BardActionTable.GroupKeyOf`（`spec.RecastGroup >= 0 ? spec.RecastGroup
: ExclusiveGroupBase + spec.ActionId`）。GCD/失血箭两档（57/9）碰巧同值，但**独占动作在内核里是
`100 + 动作 id`**，游戏侧报 -1/0。直接比的结果是所有独占组永远填不上——读数上只表现为
"那些 oGCD 从来不合法"，几乎无法归因。

### (2) 自身状态与量谱

| 字段 | 来源 | 单位与时间域 | 已知性 | 失效条件 | 用途 | 消费者 |
|---|---|---|---|---|---|---|
| `SelfStatuses[]` | `Observed`（`frame.Statuses` 里 `TargetObjectId == 玩家`） | 绝对到期时刻（毫秒，帧时基） | `Observed`；到期读不到 ⇒ `UnknownMs`（`IsActiveAt` 返回 false） | 容量 16 打满 ⇒ `DroppedSelfStatuses` 计数 | Legality | `BardMechanics` 的全部 proc 前提（鹰眼 3861、弹幕 128、爆破箭 2692、共鸣箭 3862、返场 3863） |
| `ActiveSong` | `Observed`（`JobGauge.Bard.ActiveSong`） | 枚举 | 量谱读不到 ⇒ **一个字段都不进表** + 缺口记 `ActiveSong` | `JobGauge` 为 null | Legality | 歌曲切换与尾声、`CodaCountOf` |
| `SongRemainingMs` | `Observed` | 毫秒 | 同上 | 同上 | Legality | 歌曲续接 |
| `Repertoire` / `SoulVoice` | `Observed` | 层数 | 同上 | 同上 | Legality | `Apex Arrow` 的门、诗心 |
| `CodaMage`/`CodaArmy`/`CodaWanderer` | `Observed`，**按种类聚合三个槽** | 0/1 各一位 | 同上 | 同上 | Legality | `BardMechanics.CodaCountOf`（`BardMechanics.cs:226`）、`RadiantFinale` 层数 |
| `MuseEthos` | `Absent` | — | 结构性缺失 | 帧契约 `BardGauge` 没有 Muse/Ethos | Valuation | 无（进不了推演） |
| `GlobalProcTicks` | `Absent` | — | 结构性缺失 | 同上 | Valuation | 无 |

**尾声为什么必须按种类聚合**：帧的 `BardGauge(Coda1,Coda2,Coda3)` 是**三个槽**（谁先拿到谁占
前面），而内核的 `CodaMage/CodaArmy/CodaWanderer` 是**三种尾声各一位**。`FrameQuery.CodaCount`
数的就是"三个槽里有几个非 `None`"，与槽号无关；游戏侧 `MemApiJobGauge.cs:114` 也只做
`CodaAt(g.Coda, 0/1/2)` 摊平，不保证按类型排槽。按位置映射会把中途进槽的尾声整个丢掉，
后果是尾声计数少一——`RadiantFinale` 的层数与 `Apex Arrow` 的门都跟着错。

### (3) 目标实例

| 字段 | 来源 | 单位与时间域 | 已知性 | 失效条件 | 用途 | 消费者 |
|---|---|---|---|---|---|---|
| `Enemies[].Identity` | `Derived`（`PlanTargetId.For(ObjectId, 生命周期序号)`） | 对象 id + 重生代次 | 恒已知 | 按 `ObjectId` 去重；容量 4 打满 ⇒ `DroppedTargets` 计数 | Legality | 目标选择、DoT 记账 |
| `Enemies[].IsTargetable` | `Observed`（`BardTarget.IsTargetable`） | 布尔 | 恒已知 | 时间轴窗口（今天不接） | Legality | `IsActionable` |
| `Enemies[].Hp` / `MaxHp` / `HasKnownHp` | `Observed`（百分比） | 0..100 相对量，**不是真实 HP** | 读不到 ⇒ `HasKnownHp = false`，HP 不写 0 也不留"满血"默认值 | 观测层只给百分比 ⇒ 不能用于伤害计算（P3 伤害模型） | Valuation | 斩杀判定、`TerminalValue` 之外的估值 |
| `Enemies[].DistanceMilliYalms` | `Observed` | 千分之一码 | 未知 ⇒ **显式 -1**（不是 0） | `BardTarget.DistanceYalms` 为 null | Legality | 射程判定 |
| `Enemies[].HitboxRadiusMilliYalms` | `Absent` | 千分之一码 | 恒 -1 | 观测层不报碰撞箱 | Valuation | 无（`IsLegal` 今天不读） |
| `Enemies[].Statuses[]` | `Observed`（`frame.Statuses` 里 `TargetObjectId == 该敌` 且来源是玩家或未知） | 绝对到期时刻 | `Observed`；到期读不到 ⇒ **不填**（占槽且无效） | 容量 8 打满 ⇒ `DroppedEnemyStatuses` 计数 | Valuation | `BardMechanics` 的 `RefreshOnly` 前提（"已经有这条状态才刷新"） |
| （DoT 面板快照） | `Absent` | — | 恒 `PlanDotSnapshot.Unlocked` | 观测层不报面板数 ⇒ 不编一份 | Valuation | — |

**敌人状态表为什么重要**：旧投影一张敌人状态表都不填，于是 `BardMechanics` 的 `RefreshOnly`
前提在推演里恒为假——"刷 DoT"那条路径**结构上不在搜索域里**，而搜索照样交出看起来完整的方案。
这是本契约最想拦的一类错误：不是精度差一点，是一整块搜索域不存在。

**只收玩家挂的**：`StatusSnapshot.SourceObjectId` 等于玩家才进表。别人打的 DoT 不是诗人的资源，
算进"已经有这条状态"会让刷新判断凭空成立。来源读不到（null）时**也收**——"不知道谁挂的"
比"当作不是自己挂的"更保守，后者会重复施加。

### (4) 队友 buff、玩家控制、义务、时间轴

| 字段 | 来源 | 单位与时间域 | 已知性 | 失效条件 | 用途 | 消费者 |
|---|---|---|---|---|---|---|
| 队友 buff 相位 | `Absent` | — | 结构性缺失 | 观测层算得出 `BardState.PartyBuffActive`，但 `PlannerState` **没有对应字段** | Valuation | 无 |
| `Constraints` | `Derived`（内核构造参数 `BardPlanningKernel(constraints:)`） | — | 随构造给定 | 桥构造时传 null ⇒ 规划器看不见玩家控制 | Legality | `IsLegal` 的约束评估 |
| `Obligations[]` | `Absent` | — | 结构性缺失 | 今天没有投影写入点 | Valuation | `BardEventSchedule`（读了但没有内容） |
| `TimelineEvents[]` | `Derived`（`BardTimelineProjection.Project`，输入是宿主发布的 `BardTimeline`） | 毫秒，规划时基 | 宿主发布轴且 `TimelineElapsedMs` 已知时写入；窗口按 `Observed` 写、终点按 `Estimated` 写 | 宿主不发布轴（`BardTimeline.Empty`）⇒ 一格不写，路径与接线前逐位相同 | Legality | `BardEventSchedule`（`BardEventSchedule.cs:27`）、`IsLegal` 的窗口门 |
| `Phase` | `Absent` | — | 结构性缺失 | 没有投影写入点 | Valuation | — |

**`TimelineEvents` 这一行的诚实之处**：生产者只有时间轴投影一条路。宿主**不发布**轴时一格都不写，
所以"没有轴 ⇒ 行为不变"是结构性的；轴存在时，"哪些事会影响决策"就由这张表与终止标量承担。
窗口与终点都不是观测层采到的：窗口是宿主对轴的声明，终点是轴的**估计**总长——后者的标注见下一节。

### (5) 来源与缺口

| 字段 | 来源 | 单位与时间域 | 已知性 | 失效条件 | 用途 | 消费者 |
|---|---|---|---|---|---|---|
| `Versions` | `Derived`（`PlanDeclaredVersions.Next`，只取离散观测事实） | 四个版本号 | 恒已知 | **刻意排除** `*RemainingMs`/`NowMs`/`CombatEndMs`/敌人 HP/敌人距离 | Legality | 计划缓存键、重规划判据 |
| `SessionEpoch` | `Observed`（`Header.RuntimeSessionId`） | 会话号 | 0 ⇒ 记缺口 `SessionEpoch` | 帧头没给会话号 ⇒ 无法证明"同一个 ObjectId 是同一场里的那个" | Legality | 目标身份、缓存失效 |
| `HistoryCutoffMs` | `Observed`（`ExecutionHistory.CutoffMs`、`Events.Loss.Kind`） | 毫秒 / 枚举 | `> 0` 或 `Loss.Kind != Complete` ⇒ 记缺口 | 历史截断 / 事件源丢批 | Legality | `ProjectionGaps` |

**缺口清单只记会改变决策的几项**（`ProjectGaps`，`:779`）：GCD 剩余读不到、动画锁读不到、
历史被截断、事件丢失（记成 `HistoryCutoffMs + ":event-loss"`，成因与上一项不同）、会话号缺失。
把每个可空字段都记一遍的后果是清单永远非空、于是没有人再看它——**一份总是报警的清单与没有
清单等价**。

## `PlanningHorizonEnd` 与 `CombatEnd` 分离

计划 §6.2 ①：`h` 不是 `CombatEnd`。投影里 `state.CombatEndMs` **不写 `horizonMs`**
（旧写法在已删的 `BardPlannerBridge.Project` 里）；时间轴声明了 `FightEndMs`、且换算到规划时基后
**仍在未来**时，`BardTimelineProjection.Project` 才把它写进这个标量，来源是
`PlanFactStamp.Estimated`（`Inferred` + `Estimated`，`IsReliable == false`）。

**它是"这一集按轴在哪里结束"的估计，不是"本次击杀发生在哪一毫秒"。** 声明总长来自
`TimelineSchedule.lengthMs`（`CombatTimeline.FightEndMs` 的注释写明"估计值，不是真值"），
所以报告、标签与归因都不得把它写成击杀时刻——这两件事在 `planner-v1` 的截断七档里分属
`CombatEnded` 与 `HorizonReached`，混写会让"截断"看起来像"打完了"。

终点未知时唯一合法的编码就是"未知"。把 `h` 写进去会让 `TerminalValue` 在视界处返回 0，
于是"叶子价值没估"从读数上整个消失——那不是一个估计被设得太乐观，而是**缺陷变得不可见**。

决策面不设视界（`new BardPlanningKernel(long.MaxValue)`），剩下的要求只有一条：**只有已知的终局才写
`CombatEndMs`**——`BardStateProjector` 只在时间轴给了 `FightEndMs`（或战斗真的结束时）才填它，
其余一律 `UnknownMs`。声明已经过去时也回到 `UnknownMs`：估计没应验，写一个过去的终点会把
整段历史都读成"已终局"。`PlanScoringWindow.Prepare`
（`src/AEAssist4.CombatRoutine.Ai/Planning/PlanScoringWindow.cs:52`）与它的 `IsTruncated` 标注仍在内核里，
只是线上路径不再用它裁剪。

**代价要写下来**：执行面今天**没有 `V(h)` 的估计**（那是 R3.1 的"统一 G+V"），
所以任何走出视界的轨迹分数都是**下界**。决策面对此的处理不是补一个估计，而是压根不做跨视界的
比较——策略接缝看到的是候选集合与投影状态，选择规则只比当前这一发的即时收益。
**"没有末端价值"这件事仍然是缺口**，只是它不再伪装成一个被设得乐观的参数。

## 未测与不建议依赖的

- **`PartyBuffs` / `Phase` / `Obligations` / `MuseEthos` / `GlobalProcTicks` / `EnemyHitbox`
  六行是 `Absent`**：它们的共同含义是"这个维度今天到不了规划器"。
  依赖它们得出"规划器考虑了 X"的结论一律不成立。
- **`DistanceMilliYalms` 未知时是 -1，不是 0**：`IsLegal` 今天对 0 与 -1 行为相同（都放过），
  所以决策不变；但状态里记着的事实不同，读它的人没有理由怀疑。
- **DoT 面板快照恒 `Unlocked`**：`PlanDotSnapshot` 的五个乘数读不到时返回
  `UnknownMilli = int.MinValue`、`Stamp = Unknown`。今天没有生产者，所以"这是 DoT 但面板读不到"
  与"这不是 DoT"仍是两件事，不要把它们读成一件事。

## 相关

- 规划器状态与事实标记：`docs/contracts/planner-v1.md`
- 观察层（投影的输入）：`docs/contracts/observation-v1.md`


