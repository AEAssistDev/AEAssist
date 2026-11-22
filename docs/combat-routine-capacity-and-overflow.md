# CombatRoutine 容量与溢出策略

## 原则

CombatRoutine 的声明、frame、历史、请求和诊断全部有界。固定容量用于保证 Update 成本、内存占用和 ALC root 数可预测，不是安全配额。不得在热路径按任意 action ID、callback key 或事件数量自动扩容。

声明型输入在 candidate prepare 阶段深冻结并完整校验。超过容量、重复 key、非法 catalog 或不完整 binding 会拒绝整个目录，失败时撤掉该候选产生的全部东西（ALC、翻译表、命令 handler、registry 单元、UI session），不留半成品，不允许截断后部分发布。（例外见下表 hotkey 一行：那个上限还没接上校验。）重载是严格 break-before-make，所以失败的那一轮该目录就是缺席、不保留旧加载（两段顺序与原因见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`）。运行期采样不连贯（玩家缺失、拷贝失败、容量溢出、generation 变了）时宿主整帧跳过：本帧不发布、回调不执行，只累计跳过原因计数。**量谱不在这一族里**：载荷结构非法（结构版本不符、种类与填了内容的槽位对不上、填了多个槽位）只丢掉量谱分区——帧照常发布、回调照常执行、`SkippedFrames` 不动，另计一笔 `DroppedInvalidGauge` 与丢掉的原因。已发布帧因此完全可信：集合为空即确实为空，未知事实用字段级 nullable 承载；事件批的完整性由 `CombatEventBatch.Loss` 表达。

## 当前 Profile

| 区域 | 容量 |
|---|---:|
| action catalog/action state | 256 |
| resolver | 256 |
| Plan | 64 |
| Plan step | 512 |
| named command | 128 |
| hotkey | 无强制上限（目录不按容量拒绝） |
| timeline 节点 / 动作 / 变量 | 256 / 256 / 32 |
| timeline 循环次数 / 延迟毫秒 | 1024 / 3600000 |
| timeline 每帧推进步数 | 512 |
| frame entity/party/status/event | 256 / 8 / 512 / 256 |
| scheduler active attempt/diagnostic | 64 / 128 |
| priority request/history | 64 / 256 |
| execution history | 64 |
| Demo custom opener step | 24 |

这些数字是当前 host profile，不属于 ABI 永久常量。修改时必须同步实现、candidate 校验、Contracts profile publication、测试和本文，并重新运行 Release profile。

## 帧的大小（不是容量，是每帧都要拷的体积）

帧是一条固定体量的值：20 个职业的量谱全填进载荷时 `Unsafe.SizeOf<CombatFrame>()` = **1232 字节**（不含量谱本身 832），其中职业量谱载荷 `JobGaugePayload` 占 **440 字节**（不含量谱本身 40）。它在每帧发布与每次回调视图刷新时各拷一次，不产生托管分配（`frame publisher` 档仍稳定 0.00 B/frame），但体量是实打实的成本。

量谱载荷是 440 字节而不是几十，因为它是**闭合联合**：一个职业一个可空槽位，一帧只填其中一个，其余全是 `null`。要压回几十字节只有写手工重叠的联合体（`[StructLayout(LayoutKind.Explicit)]`），代价是"读错职业的槽位会拿到另一个职业的位模式"从不可能变成可能，还要在契约里引入 `unsafe`；契约的价值正是"类型上不可能拿错"。

`CombatFrameStaysWithinItsSizeBudget`（`test/AEAssist4.CombatRoutine.Tests/Contracts/ContractsAbiPhaseOneTests.cs:24`）钉着 **1344 字节**的上界，其中 40 字节留给目标选择挂上帧的两份借用分区（敌对列表快照、视线拒绝快照）。抬它需要一次明确的决定。

## 消费规则

- 已发布帧内的集合为空即确实为空；单值事实的未知用 nullable 表示，不能用零值或 `false` 伪装可读事实。
- 宿主运行前提（职业匹配、玩家存活、战斗相关性 gate）由宿主保证：不满足前提的帧不进入 Plan/resolver、不产生回调。前提的完整清单与例外见[作者指南的「宿主运行前提」](combat-routine-package-authoring.md)。
- 采样不连贯的帧不会到达任何回调；跳过原因累计在宿主诊断（`FramePublishDiagnostics`），仅作诊断，不能据此推断本帧数据。
- event/history 保留宿主稳定 sequence 顺序；Submitted 不得因后续记录丢失而猜成 Confirmed。事件窗口在跳帧时照常推进，不留空洞。
- action catalog 等声明超限在 publication 前失败；不能在 frame 中只采样前 N 项。
- priority request 满时返回结构化 `Capacity` 拒绝；不得暴露或扩展可变 queue。
- resolver 规则触发 plan 激活走既有 `RequestPlan` 语义（Accepted/Busy/UnknownPlan/Closing，无新队列、无回调句柄）；激活中的 plan 同时只有一个，外来提交不推进也不失败它。
- diagnostics 满时丢弃/覆盖策略必须只保留纯值并累计溢出，不能保留 exception、delegate、frame 或 ALC 对象。
