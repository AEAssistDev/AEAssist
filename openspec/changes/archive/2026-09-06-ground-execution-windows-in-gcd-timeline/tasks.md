## 1. Contracts: ExecutionWindow / WindowPreference / ActionAttempt v7.1

- [x] 1.1 `Rotation/RotationValues.cs`：`ExecutionWindow` 按 design Decision 5 重排——删除 `FirstWeaveEligible`/`SecondWeaveEligible`，新增 `WeaveLockBudgetMs`/`WeavesThatFit`/`BurstWindowEligible`/`LateWeaveEligible`；全部字段注释更新（`GcdCycle` 语义 = 回绕检测的真实周期；事实/派生分组注释）
- [x] 1.2 `WindowPreference`：删除 `FirstWeave`/`SecondWeave`，新增 `LateWeave`；枚举值注释按新语义重写（`AnySafe` = 最早安全插槽）
- [x] 1.3 `ActionAttempt` 新增 `GcdCycle long` 字段（提交时所在 GCD 周期）
- [x] 1.4 `Authoring/WeaveExt.cs`：`PreferWeave` 收敛为 `AnySafe`/`PolicyThirdWeave` 两分支（删除 First/Second 推导；`LateWeave` 由作者按动作语义显式声明，不推导）
- [x] 1.5 `Identity/PackageIdentity.cs`：`AbiMinor` 0 → 1（v7.1）

## 2. Core: 周期锚定与窗口计算重写

- [x] 2.1 新建 `Modules/CombatRoutine/Scheduling/GcdCycleTracker.cs`：`Advance(nowMs, gcdRemainingMs, gcdDurationMs)` 投影结束点回绕检测，`WrapThresholdMs = 250`，首次观察只初始化（design Decision 1）
- [x] 2.2 `CombatScheduler.cs` `ExecutionHostState`：新增 `WeaveLockBudgetMs = 600`、`GcdAnimLockEstimateMs = 500`；`GcdCycle` 注释改为"宿主周期跟踪器提供的真实周期"
- [x] 2.3 `CombatRoutineService.cs` `RunFrame`：接入 `GcdCycleTracker` 实例字段，替换 `SampledAtMs / GetGCDDurationMs()` 墙钟除法
- [x] 2.4 `CombatScheduler.Submit`：attempt 打周期戳 `GcdCycle: state.GcdCycle`
- [x] 2.5 `CombatScheduler.CalculateWindow` 重写：确认计数按 `attempt.GcdCycle == state.GcdCycle` 过滤；计算 `WeavesThatFit` 与 `RemainingWeaveCapacity`；`CanSubmitOgcd` 改为容量条件（删除 `safeWeave`）；输出 `BurstWindowEligible`/`LateWeaveEligible`，删除 First/Second 资格位
- [x] 2.6 `CombatScheduler.WindowAllows`：`LateWeave → CanSubmitOgcd ∧ BurstWindowEligible` 分支；删除 `FirstWeave`/`SecondWeave` 分支
- [x] 2.7 确认 `CombatRoutineSnapshot`/UI 诊断对 `ExecutionWindow` 的透传编译通过（仅形状变化，不加展示逻辑）

## 3. Demo ACR 迁移

- [x] 3.1 `Bard/BardPlans.cs`：`WeaveSlot` 映射改为 `First/Second → AnySafe`、`Third → PolicyThirdWeave`；爆发 buff 类步骤（`RagingStrikes`/`RadiantFinale`/`BattleVoice` 类）显式声明 `LateWeave`（`WeaveSlot` 枚举同步调整，标注时间语义）
- [x] 3.2 核对 `BardRule`/`AlwaysResolvers`/`IntentBuild` 消费面：`PreferWeave()` 返回值收敛后无需逻辑变化，`PlanGuard` 的 `SubmittedReservations` 语义不变
- [x] 3.3 更新 Demo `AGENTS.md`/作者指南中 weave 窗口相关描述（若引用 First/Second 语义）

## 4. Docs & ABI 迁移

- [x] 4.1 新增 `docs/combat-routine-abi-v7-0-to-v7-1-migration.md`（内容覆盖 v7.0 → v7.1 三处 Contracts 变化 + 作者侧迁移示例）
- [x] 4.2 更新 `docs/combat-routine-package-authoring.md` 执行窗口章节：容量推导公式、`LateWeave`/爆发窗用法、`PreferWeave` 收敛说明
- [x] 4.3 更新 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md` 与 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`（如存在窗口描述）

## 5. 测试与验证

- [x] 5.1 新增 `GcdCycleTrackerTests`：正常推进换周期、排队裁剪（<250ms 前移）不换周期、±抖动不换周期、归零后重启 +1、首次观察不递增、duration=0
- [x] 5.2 新增/改写 `CombatSchedulerTests` 窗口测试：周期 scoped 确认计数（多周期累积回归——覆盖旧缺陷：两个窗口各确认 2 插后 `CanSubmitOgcd` 仍开放）、容量矩阵（1.5/2.0/2.5/3.0s GCD → 1/2/2~3/3）、迟边界（`GcdRemaining` 在排队带与锁预算边界之间时 oGCD 关闭、与 GCD 车道无重叠）、三插策略上限回归
- [x] 5.3 新增 `LateWeave` 相位测试：前半段提交被拒且不创建 attempt、剩 `(GcdDuration − 估计锁)/2` 后放行、`BurstWindowEligible` 边界值、与 `PolicyThirdWeave` 正交
- [x] 5.4 更新手工构造 `ExecutionWindow`/`WindowPreference` 的测试：`BardInteractiveTests`、`BardCoreRotationTests`、`AuthoringHelpersTests`、`ContractsAbiPhaseOneTests`、`PriorityRequestTests`、`HarnessExecutionHost`
- [x] 5.5 更新 `AbiVersionTests` 断言（v7.1）
- [x] 5.6 `dotnet build AEAssist4.sln`（含 Demo/Benchmarks/Simulator 编译面）
- [x] 5.7 `dotnet test test/AEAssist4.CombatRoutine.Tests`
