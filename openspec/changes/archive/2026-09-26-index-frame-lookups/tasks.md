## 1. 契约：索引类型与帧字段

- [x] 1.1 新增 `Contracts/CombatFrame/FrameIndex.cs`：`ActionStateIndex`（桶表存"槽位 + 1"、0 为空桶、探测有显式上界）与 `StatusIndex`（含 `NextOfSameKey` 同键链，倒序遍历 + 链头插入使链自然按槽位升序）。哈希与探测只在这两个类型里写一遍，宿主只调 `Build`。
- [x] 1.2 `CombatFrame` 末尾追加 `ActionIndex` / `StatusIndex` 两个带默认值的定位参数；`ICombatFrame` 加对应只读属性。**不用默认接口成员**（DIM 是虚调用，会把这条热路径拖慢）。
- [x] 1.3 `AbiMajor` 9 → 10 并补 v10 摘要；同步 `AbiVersionTests.cs`、`ContractsAbiPhaseOneTests.cs`、`docs/combat-routine-release-baseline.md`、`test/.../AGENTS.md`。

## 2. 宿主：建表与填表

- [x] 2.1 `CombatFramePublisher` 的 `_actions` 换成 `ActionSamplerPlan(Entries, Index)`，在 `ConfigureActions` 里作为**一个整体**原子发布；桶表每次换代新分配（`LastFrame` 跨帧持有旧帧）。
- [x] 2.2 `Buffer` 加 `StatusIndexBuckets` / `StatusIndexNext`；状态索引在 `TryPublish` 的 generation 复查之后、造帧之前就地重建（跳帧不付这份钱）。
- [x] 2.3 新增 `MatchesDeclaration` 核对：换代后第一帧校验来源按声明顺序回填，不符按采样故障整帧跳过。

## 3. 契约：FrameQuery

- [x] 3.1 `Action` / `Status` 走索引，索引为空回退线扫。
- [x] 3.2 全部方法改成 `in TFrame` 泛型（`where TFrame : ICombatFrame`），消除宿主握着具体帧时的按值装箱。
- [x] 3.3 `OwnedStatusRemaining` 加 1-id / 2-id 零分配重载；施加者条件放进扫描；有索引时沿同键链走到底。`RecentlyUsedAction` 的布尔式补上显式括号。

## 4. 宿主与 ACR 消费点

- [x] 4.1 `AttemptLedger.ConfirmItems`、`CombatRoutineService.Freeze`、`TimelineRuntime.ActionFact` 改用 helper。
- [x] 4.2 `TimelineRuntime.StatusFact` 走 `First` + `Next` 链（条件可能带施加者/剩余时长过滤，不能只取首条）。
- [x] 4.3 删 `BardBurst.cs` 为绕开 `params` 分配而写的私有扫描，改用 1-id 重载。

## 5. 测试与基准

- [x] 5.1 新增 `FrameIndexDifferentialTests`：索引 vs 线扫随机差分（200 轮，固定种子）、空索引回退、同键最小槽位、`[他人施加, 玩家施加]` 的自身状态回归、跨缓冲轮换、来源乱序回填跳帧。
- [x] 5.2 Benchmark 新增 `action lookup` / `status lookup` 两档；实测 `30552 → 64 B/frame`、`51152 → 64 B/frame`（余下 64 B 是基准程序每帧建委托的固定开销，既有的 `idle` profile 同为 192 B/frame）。
- [x] 5.3 修 `AEAssist4.CombatRoutine.Benchmarks.csproj` 一直缺的 Dalamud 开发引用（见下"顺带修掉的既有缺陷"）。

## 6. 文档

- [x] 6.1 `Contracts/AGENTS.md` 补 v10 破坏性变更段（索引字段 + 泛型化的理由）。
- [x] 6.2 `Modules/CombatRoutine/Targeting/AGENTS.md`：`TryPublish` 分段补状态索引与核对，新增一条"两张索引建表时机不同、别合并"的约定。
- [x] 6.3 `docs/combat-routine-performance.md` 记新 profile 与零分配结论。

## 7. 回调边界的整帧装箱（同一次改动里一并修）

- [x] 7.1 新增 `Scheduling/FrameView.cs`：`ICombatFrame` 的可复用实现，宿主侧唯一一个实例。
- [x] 7.2 `PackageView` 每帧就地改写它；`ResolveLanes` / `RunLifecycle` / `AdvancePlan` / `Deliver` / `InvokeNamedCommand` 全部改走 `_callbackFrame`；`ResolveLanes` 不再需要帧参数。
- [x] 7.3 缓存交给 ledger 的 `OnAttemptTransition` 委托（`Settle` 每帧转三次方法组，每次分配一个委托）。
- [x] 7.4 实测：`full Bard no-decision` 53755 → 0.01 B/frame、mean 8702 → 2420 ns；`idle` / `event correlation` / `dynamic Plan wait/retry` / `diagnostics-disabled` 的 192 B/frame 一并归零。

## 顺带修掉的既有缺陷（不在本 change 的规格面内，但同批提交）

- [x] A. `OwnedStatusRemaining` 漏匹配玩家自己那条（同一 `(目标, 状态)` 被别人先挂上时）——属规格与实现不一致，已在 §3.3 修掉并加回归测试。
- [x] B. Benchmark 工程缺整组 Dalamud 开发引用（`AEAssist4` 那边全是 `Private=false`，运行时由 Dalamud 提供），导致**任何**走到 `CoreLogger` 的 profile 直接 `FileNotFound` 崩掉——连日志没初始化也一样，因为 JIT 解析 `Serilog.Logger` / `IPluginLog` 就要加载程序集。照抄 `AEAssist4.Simulator.csproj` 的引用列表补齐。这条与索引无关，是跑本 change 的性能验证时才撞上的。
