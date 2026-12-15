# CombatRoutine 容量与溢出策略

## 原则

CombatRoutine 的声明、frame、历史、请求与诊断全部有界，用于保证每帧成本、内存占用与 ALC root 数量可预测；热路径不得按动作 ID、callback key 或事件数自动扩容。

声明型输入在 candidate prepare 阶段深冻结并完整校验。超过容量、重复 key、非法 catalog 或不完整 binding 拒绝整个目录，撤掉该候选产生的全部资源（ALC、翻译表、命令 handler、registry 单元、UI session），不截断部分发布（hotkey 无容量上限校验，见下表）。重载为 break-before-make，失败轮次该目录缺席。

运行期采样不连贯（玩家缺失、拷贝失败、容量溢出、generation 变化）时整帧跳过：本帧不发布、回调不执行，仅累计跳过计数。量谱载荷结构非法（版本不符、种类与槽位不匹配、填了多个槽位）仅丢弃量谱分区，帧照常发布并累计 `DroppedInvalidGauge`。

## 当前 Profile

| 区域 | 容量 | 源码位置 |
|---|---:|---|
| action catalog / action state | 256 | `RotationManager.ActionStateCapacity` / `CombatFramePublisher` |
| resolver | 256 | `RotationManager.ResolverCapacity` |
| Plan / Plan step | 64 / 512 | `RotationManager.PlanCapacity` / `PlanStepCapacity` |
| named command | 128 | `RotationManager.CommandCapacity` |
| rotation fact | 32 | `RotationManager.FactCapacity` |
| hotkey | 无强制上限 | 目录不按容量拒绝 |
| timeline 节点 / 动作 / 变量 | 1024 / 1024 / 64 | `TimelineLimits.NodeCapacity` / `ActionCapacity` / `VariableCapacity` |
| timeline 循环次数 / 延迟毫秒 | 1024 / 3600000 | `TimelineLimits.MaxLoopTimes` / `MaxDelayMs` |
| timeline 每帧推进步数 | 1024 | `TimelineLimits.MaxStepsPerFrame` |
| timeline 脚本异常 / 超时熔断 | 3 连续异常（1 构造）/ 5 帧 &gt; 1.0ms | `TimelineScriptHost` |
| frame entity / party / status / event | 256 / 8 / 512 / 256 | `CombatFramePublisher` |
| frame enemy list / blocked target | 64 / 16 | `CombatFramePublisher` / `TargetRejectionMemory.Capacity` |
| frame range check cache | 128 | `FrameRangeCheckCache.Capacity` |
| scheduler active attempt / execution history | 64 / 64 | `CombatScheduler.AttemptCapacity` / `ExecutionHistoryCapacity` |
| scheduler diagnostic | 128 | `SchedulerDiagnostics.DiagnosticCapacity` |
| priority request / history | 64 / 256 | `PriorityRequestQueue.Capacity` / `PriorityRequestFacade.HistoryCapacity` |
| manual action queue | 4 | `ManualActionQueue.Capacity` |

以上数值属于当前 host profile，不属于 ABI 永久常量；调整时需同步实现、candidate 校验、测试与本文。

## 帧体积

`CombatFrame` 为固定体量纯值 struct，每帧发布与回调视图刷新时值拷贝，托管分配为 0。其中的 `JobGaugePayload` 内部使用 `[StructLayout(LayoutKind.Explicit)]` 联合体 `JobGaugeUnion` 叠加 22 个非托管职业量谱结构，配合 `_filledMask` 位掩码与 `_activeSlot` 紧凑存储（一帧至多填充一个槽位，`Unsafe.SizeOf<JobGaugePayload>() <= 64` 字节，由 `HotPathAndRegistryTests` 锁定）。

## 消费规则

- 已发布帧内集合为空即确实为空；未知单值用 nullable 承载，不用零值或 `false` 伪装可读事实。
- 宿主运行前提（职业匹配、玩家存活、战斗相关性 gate）由宿主保证，不满足前提的帧不进入 Plan/resolver（见 [combat-routine-package-authoring.md](combat-routine-package-authoring.md)）。
- 采样不连贯的帧不到达回调，跳过原因累计在 `FramePublishDiagnostics`。
- event / history 保持宿主单调 sequence 顺序；`Submitted` 不得因后续记录丢失而推断为 `Confirmed`。事件窗口在跳帧时照常推进。
- 声明超限在 publication 前整目录拒绝，不截断采样前 N 项。
- priority request 满时返回结构化 `Capacity` 拒绝。
- resolver 触发 plan 走 `RequestPlan` 语义（`Accepted` / `Busy` / `UnknownPlan` / `Closing`）；同时最多一个激活中 plan，外来提交不推进也不失败该 plan。
- diagnostics 满时按有界策略丢弃/覆盖并累计溢出计数，只保留纯值，不持有 exception、delegate、frame 或 ALC 对象。
