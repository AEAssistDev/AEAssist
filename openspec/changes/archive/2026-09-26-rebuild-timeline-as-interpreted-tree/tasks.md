## 1. 删死代码

- [x] 1.1 删 `Strategy/` 整个目录：`StrategyControlRuntime.cs`、`StrategyControlValidator.cs`、`StrategyTimelineContracts.cs` 里的策略控制族。
- [x] 1.2 删 `Timeline/TimelineVariableStore.cs`。
- [x] 1.3 撤 `openspec/specs/combat-routine-strategy-control/`。
- [x] 1.4 把剩下真正在用的时间轴词汇表搬进 `Timeline/`（`TimelineValues.cs` / `TimelineConditions.cs` / `TimelineActions.cs`），`Strategy/` 目录消失。

## 2. 值模型与解释器

- [x] 2.1 `TimelineNodes.cs`：六种节点 + `TimelineParallelMode` + `TimelineVariableDefinition` + `TimelinePublication`。
- [x] 2.2 `TimelineInterpreter.cs`：编译期摊平成 DFS 前序数组 + 子索引表；每帧重入推进；`wait`/`delay` 每帧最多完成一次；无限循环必须有让步点；每帧步数上限兜底。
- [x] 2.3 生命周期：装载即复位、战斗相关时启动、脱战与换运行时会话复位。
- [x] 2.4 条件 AST 的 `Operands` 从 `IReadOnlyList` 改成数组，`foreach` 改下标遍历——接口枚举器会装箱，破坏稳态零分配。
- [x] 2.5 派发缓冲预分配、按计数消费，去掉 `Commit` 里重建数组的写法。
- [x] 2.6 `TimelineLimits.cs` 集中固定上限。

## 3. 解析与校验

- [x] 3.1 `TimelineJsonReader` 重写为 v3：顶层 `root` 树，按 `kind` 递归；`SupportedSchemaVersion = 3`。
- [x] 3.2 新条件 `variable`（读本 run 变量）与 `fact`（读 ACR 命名事实）的解析分支。
- [x] 3.3 补 `event` 条件的解析分支——AST 与求值器一直有它，JSON 一直没有。
- [x] 3.4 `EncounterTimelineLoader` 改成遍历节点树做引用校验；白名单加变量名与事实名。

## 4. 命名标量值通道

- [x] 4.1 Contracts：`RotationFactKind` / `RotationFactDeclaration` / `Rotation.Facts(...)` / `FrozenRotation.Facts` / `IRotationCallbackHost.FactDeclarations`。
- [x] 4.2 Contracts：`INamedValueSink`，`ICallbackContext.SetFact` / `TryGetValue`（带默认实现，不破坏既有实现者）。
- [x] 4.3 宿主：`RotationFactStore`（每会话一份，校验名字与种类，没写过的事实报"没有值"而不是 false）、`RotationManager` 容量校验与装配、`PackageRotationProxy` 把 sink 接进五种上下文。
- [x] 4.4 `TimelineInterpreter.Tick(frame, factSource)` 把事实透传给求值器；`CombatRoutineService` 在 `Tick` 前整备好。
- [x] 4.5 Demo Bard 声明并每帧发布两条真实事实（`burst.ready` / `burst.to-next-ms`）。

## 5. 测试与门禁

- [x] 5.1 新建 `TimelineInterpreterTests`：顺序推进、等待阻塞、上升沿写法、`parallel` 两种策略、有限与无限循环、帧时钟延迟、暂停不重放、变量读写、事实条件、发布拒绝、run 生命周期。
- [x] 5.2 迁移 `HotkeyInvocationTests`、`EncounterTimelineLoaderTests`（夹具改 v3，补变量条件与事实条件的校验用例）；删 `BatchActionTests`（其性质已由"发布期整次校验 + 预分配派发缓冲"结构性保证，另有 `ARrejectedPublish...` 覆盖）。
- [x] 5.3 端到端：`ProductionAcceptanceTests` 里三条——真磁盘 JSON 真的加载并派发（设置与 plan 都断言）、引用写错被拒但职业循环照跑、`acrId` 指向别的 rotation 不进候选。
- [x] 5.4 基准新增 `timeline tree advance` 档，实测 **0.00 B/frame**。
- [x] 5.5 模拟器往配置目录塞一份最小时间轴，让 `--bard-smoke` 真的经过加载与发布那条链。

## 6. 文档与规格

- [x] 6.1 重写 `docs/combat-routine-timeline-format.md`。
- [x] 6.2 重写 `src/AEAssist4/Modules/CombatRoutine/Timeline/AGENTS.md`。
- [x] 6.3 `docs/combat-routine-capacity-and-overflow.md` 的 profile 表更新。
- [x] 6.4 重写 `combat-routine-trigger-timeline` spec；改 `combat-routine-encounter-timeline` spec（trigger → 节点、加事实校验）；改 `combat-routine-fluent-rotation` spec（facts 声明与交叉校验）。
- [x] 6.5 `Modules/CombatRoutine/AGENTS.md`（文件数、类型清单）、`Scheduling/AGENTS.md`（`RunFrame` 阶段序列）、`Rotation/AGENTS.md`（新增类型、proxy 构造）、`CombatRoutine.Contracts/AGENTS.md`（新增契约类型）、`test/AEAssist4.CombatRoutine.Tests/AGENTS.md`（测试文件清单）同步。**含 `Targeting/AGENTS.md`**——它引用的 `CombatRoutineService.cs` 行号被本次改动整体推后，一并修正。
- [x] 6.6 `docs/diagrams/combat-routine-frame.mmd` 更新并重渲染 `.svg` / `.html`。
- [x] 6.7 `dotnet build AEAssist4.sln -c Release` + 全量测试 + `openspec validate --all --strict` + 模拟器冒烟跑一遍（GUI 冒烟本机未跑）。

## 7. 降级到下一个 change

- [ ] 7.1 聊天日志观测：新增 `CombatEventKind` 成员（只能追加在末尾）、`IChatGui.ChatMessage` 订阅与有界缓冲、`AttemptLedger.Correlate` 按 kind 过滤（否则非动作事件刷爆 128 条诊断）、共享服务订阅的退订与 ALC 回收验证。
- [ ] 7.2 Tether 连线观测：先 spike 确认 `FFXIVClientStructs` 的 `VfxContainer.Tethers` 字段偏移与有效性，再加进 `EntitySnapshot` 快照字段。
- [ ] 7.3 副本机制类事件源：MapEffect / EnvControl / 技能点名标记 / NPC 台词 / ActorControl / ActionEffect。需要开本仓第一个 hook，牵动宿主服务袋（Loader「同改三处」+ 模拟器两处 mock）、根 `AGENTS.md` 的 hook 规则例外、`MemApi/AGENTS.md` 的事件合成约定修订。
- [ ] 7.4 编辑器：这次只定了 schema。

## 8. 自查发现并修掉的两个缺陷

- [x] 8.1 **派发队列越界**：`loop` 不带让步点时一帧内会跑完所有轮次、每轮入队一次动作，队列长度可以远超"动作总数 ≤ ActionCapacity"这条发布期校验——`Queue` 无边界检查，第 257 次写入直接 `IndexOutOfRangeException`，且会从 `CombatFramePublisher` 的 callback 抛到框架线程。改成整批入队前先看余量：装不下就整批留到下一帧（单节点动作数 ≤ ActionCapacity，空队列一定装得下，不会活锁）。回归测试 `ALoopWithoutWaitsDefersDispatchInsteadOfOverflowingTheBuffer`。
- [x] 8.2 **加载期异常逃逸**：JSON 语法合法但字段写错（枚举拼错、字段缺失、类型不对）时，`System.Text.Json` 抛的是 `ArgumentException` / `KeyNotFoundException` / `InvalidOperationException`，而 `Load` 只接 `JsonException` + `FormatException`——一个拼错的 `mode` 会让整份文件把宿主炸掉，违反 spec"文件写坏 → 记警告 → 回退 → 职业循环照常运行"。改成 `TimelineJsonReader.Parse` 把这一族统一翻译成 `FormatException`（`IsShapeError` 一份名单，候选扫描复用），真 bug（空引用、越界）照旧上抛。回归测试 `RejectsStructurallyMalformedFieldsAsInvalidJson`（4 例）+ `QuotedSchemaVersionDoesNotEscapeTheCandidateScan`。

## 9. 顺手收紧的三处

- [x] 9.1 **删掉 `EncounterTimelineLoadOutcome.NotFound`**：`Load` 收的是显式路径、自己不再找文件，"没有候选"是选择阶段就返回 null 的，这个结局没有任何产生点。`None` **保留**当零值——默认构造的结果必须落在"没加载"上，不能落在 `Loaded` 上。枚举是宿主内部类型、不进 ABI、不落盘，重编号安全。
- [x] 9.2 **规模上限改成编译期早停**：原先先把整棵树摊平再判 `NodeCount > nodeCapacity`，峰值内存跟着那份注定被拒的树走。现在顶到上限立刻收手（`ProgramBuilder.TooLarge`），拒绝原因仍然分得开——形状非法 `InvalidValue`、纯规模超限 `CapacityExceeded`（spec 明确要求后者）。回归测试 `CapacityOverflowIsReportedAsCapacityExceededNotInvalidValue`。
- [x] 9.3 **`Publish` 校验"动作写变量必须写自己声明过的名字"**：加载器校验过，但 `TimelineInterpreter` 是公开类型，手搓的 publication 能绕过。未声明的名字会被 `ApplyPendingVariables` 塞进 `_variableValues`，而那张表经 `RotationFactStore.TryGet` 对 ACR 可读——等于凭一个动作节点就能给 ACR 凭空造一个"时间轴变量"。读变量那边不校验：读不到就是 `Unknown`，本来就安全。回归测试 `PublishRejectsWritingAnUndeclaredVariableName`。
