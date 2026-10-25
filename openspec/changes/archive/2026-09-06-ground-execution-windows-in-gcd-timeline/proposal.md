## Why

ExecutionWindow 目前是"配置容量 + 序数插槽"模型，与真实战斗节奏脱节：

1. **插槽容量来自配置而非时间**。`CalculateWindow` 用 `MaxWeaves`（默认 2）+ `AllowTripleWeave` 布尔推导容量（`CombatScheduler.cs:339`），表达不了真实节奏——oGCD 可填充数随 GCD 时长变化（约 70% 窗口塞 2、20% 塞 1、10% 塞 3），生产路径 `ExecutionHostState` 甚至从不覆写默认值，三插永远关闭。
2. **每插 ~0.6s 动画锁预算这一核心物理常数不存在**。迟边界 `safeWeave = GcdRemaining >= AnimationLock + Latency + Margin`（`CombatScheduler.cs:342`）中 AnimationLock 项在车道开放（要求锁=0）时恒为 0，实际门槛 ≈ 180ms。结果：`GcdRemaining` 200~500ms 段 oGCD 车道仍开着，插下去锁会越过 GCD 结束点 → 顶迟下一 GCD（GCD 空转）；同时 GCD 车道 ≤500ms 开启，两车道在 180~500ms 双开重叠。
3. **第一/第二窗口是序数语义，不是时间语义**。`FirstWeaveEligible = canOgcd && confirmedWeaves == 0`（`CombatScheduler.cs:344`）表示"已确认插槽数"，与爆发 buff 需要的"后半窗口"（如 2.5s GCD 在剩 ~1s 时使用，即 `(GcdDuration − 0.5)/2`）没有对应物。序数模型下第二插在锁清零后立刻发射，GCD 越长偏早越多（3s GCD 早 ~0.65s）。
4. **致命实现缺陷：ConfirmedWeaveCount 无周期锚定**。统计只按 epoch 过滤（`CombatScheduler.cs:326-337`），Confirmed 是终态、`_attempts` 仅 64 容量淘汰 → 一个 epoch 内单调增长。首个窗口确认 2 插后 `remaining = 0`，`CanSubmitOgcd` 本 epoch 内永久关闭，序数资格永久失效——"每个 GCD 窗口 0~3 插"的基本节奏在结构上不成立。测试未覆盖：轮换测试手工 `new ExecutionWindow(...)`，scheduler 测试均为单周期短序列。
5. **GcdCycle 是假的**。`SampledAtMs / GcdDurationMs`（`CombatRoutineService.cs:128`）墙钟除法与真实 GCD 起点无关，SkS/加速改变时长时漂移；`WaitUntilNextGcd`/plan 等待建立在这个假周期上。

## What Changes

### 真实 GCD 周期锚定
- 新增 `GcdCycleTracker`：以 GCD 剩余时间投影结束点（`now + remaining`）的回绕检测推进周期，替代墙钟除法；排队裁剪与采样抖动不推进周期
- `ActionAttempt` 增加 `GcdCycle` 字段，提交时打周期戳
- `ConfirmedWeaveCount` 仅统计属于当前 GCD 周期的已确认 weave（修复缺陷 4）

### 时间推导插槽容量
- `ExecutionHostState` 新增 `WeaveLockBudgetMs = 600`（每插动画锁预算，即"0.6s 填一个 ogcd"）与 `GcdAnimLockEstimateMs = 500`（GCD 自身后摇估计）
- `WeavesThatFit = ⌊(GcdRemaining − AnimationLock − Latency − Margin) / WeaveLockBudget⌋`；`RemainingWeaveCapacity = max(0, min(WeavesThatFit, 策略上限) − 已确认 − 已提交)`
- 删除失效的 `safeWeave`（容量 ≥ 1 已蕴含"该插的锁 + 延迟 + 余量放得下"）；附带消除 GCD 排队段与 oGCD 车道的双开重叠带
- `MaxWeaves`/`AllowTripleWeave` 降级为策略上限，不再充当物理模型

### 后半窗口（爆发窗）一等语义
- `BurstWindowEligible = GcdRemaining ≤ (GcdDuration − GcdAnimLockEstimate) / 2`（2.5s GCD → 剩 1.0s 开，与需求公式一致）
- `WindowPreference` 删除 `FirstWeave`/`SecondWeave`（序数语义并入 `AnySafe`——单帧单提交 + 预留已保证顺序，序数偏好无可表达行为），新增 `LateWeave`（等后半窗口开，未开 = 正常等待）
- `ExecutionWindow` 记录按"事实 / 派生"重排为 v6 形状（删除 First/Second 资格位，新增 `WeaveLockBudgetMs`/`WeavesThatFit`/`BurstWindowEligible`/`LateWeaveEligible`）

### ABI v7.0 → v7.1 与文档
- `AbiMinor` +1（破坏性 Contracts 变更，仓库内受信任 DLL 直接重编译）
- 新增 `docs/combat-routine-abi-v7-0-to-v7-1-migration.md`；更新作者指南与相关 AGENTS.md
- Demo Bard：`WeaveSlot` 映射迁移，爆发 buff 步骤改用 `LateWeave`

## Capabilities

### New Capabilities

（无新增 capability）

### Modified Capabilities
- `combat-routine-execution-windows`: GCD 周期真实锚定、时间推导 weave 容量、每插锁预算迟边界、后半窗口与 LateWeave、ExecutionWindow 记录 v6、周期 scoped 确认计数
- `combat-routine-scheduling`: 窗口 gate 语义更新（时间推导容量参与 CanSubmitGcd/CanSubmitOgcd 计算）
- `combat-routine-authoring-helpers`: `PreferWeave` 语义收敛（AnySafe/PolicyThirdWeave；LateWeave 由作者显式声明）

## Impact

- **Contracts**（BREAKING）：`Rotation/RotationValues.cs`（`ExecutionWindow` 字段重排、`WindowPreference` 枚举增删、`ActionAttempt.GcdCycle`）、`Authoring/WeaveExt.cs`、`Identity/PackageIdentity.cs`（`AbiMinor` +1）
- **Core**：`Modules/CombatRoutine/Scheduling/CombatScheduler.cs`（`CalculateWindow` 重写、`WindowAllows`、`Submit` 打周期戳）、新建 `Scheduling/GcdCycleTracker.cs`、`Scheduling/CombatRoutineService.cs`（tracker 接入、`ExecutionHostState` 新字段）、`Scheduling/CombatRoutineSnapshot.cs`（透传，编译面）
- **Demo ACR**：`Bard/BardPlans.cs`（`WeaveSlot` → `WindowPreference` 映射）、爆发类步骤启用 `LateWeave`
- **Tests**：更新所有手工构造 `ExecutionWindow` 的测试（`BardInteractiveTests`/`BardCoreRotationTests`/`AuthoringHelpersTests`/`ContractsAbiPhaseOneTests`/`PriorityRequestTests`/`HarnessExecutionHost`/`CombatSchedulerTests`）与 ABI 版本断言；新增周期回绕、周期 scoped 计数（旧缺陷回归）、容量矩阵、迟边界、LateWeave 相位测试
- **Docs**：新增 ABI v7.0 → v7.1 迁移指南；更新 `combat-routine-package-authoring.md` 窗口章节、Contracts 与 `Modules/CombatRoutine` 的 AGENTS.md
