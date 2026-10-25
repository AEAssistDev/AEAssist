## 1. 时钟本体

- [x] 1.1 新增 `Framework/Services/IClock.cs`：只有一个成员 `ElapsedMs`，注释写清两个入口的分工（帧内用 `SampledAtMs`，帧外用 `IClock`）。
- [x] 1.2 新增 `Framework/Services/Clock.cs`：`[Service(typeof(IClock))]`，`Stopwatch.StartNew()`，不实现 `IFrameworkUpdate`。

## 2. 重基帧时钟

- [x] 2.1 `MemApiCombatFrameSnapshotSource` 构造注入 `IClock`，`MonotonicTimeMs` 从 `Stopwatch.GetTimestamp()*1000/Frequency` 改成 `clock.ElapsedMs`。**这一步与第 3、4 节必须同一次提交**——只重基不清混用点，会让 plan 的步骤预算差值恒为负。
- [x] 2.2 `SimulatorBardScenarioTests` 的 `MonotonicTimeMs > 10_000` 断言复核：模拟器用自己的 `FakeSource`，不受影响，实测通过。

## 3. 帧外取法

- [x] 3.1 `TimerManager` 构造注入 `IClock`，两处 `Environment.TickCount64` 换掉。
- [x] 3.2 `RenderProcess` 构造注入 `IClock`（经 `InGameBrowserService` 传入），三处 `DateTime.Now` 换成单调毫秒；`Process.StartTime`（墙钟）换成宿主自己记的 `_processStartedMs`。
- [x] 3.3 `CombatRoutineService.IsPaused` 改用 `LastFrame.Header.SampledAtMs`。

## 4. 调度链清除第二时钟

- [x] 4.1 `CombatScheduler.UnloadPublication` 的 `_priority.Clear` 改用 `LastFrame.Header.SampledAtMs`。
- [x] 4.2 `CombatScheduler.Stop()` 的三处统一成本地 `nowMs = LastFrame.Header.SampledAtMs`。
- [x] 4.3 确认调度链没有注入 `IClock`（帧外入口用 `LastFrame` 即可，不引入第二个源）。

## 5. AEAS0008

- [x] 5.1 新增 `Analyzers/NoDirectClockAnalyzer.cs`：Error 级，按**符号**判定（`ContainingType` + 成员名），覆盖 `using static` 的裸名形式；豁免按类型全名放行 `AEAssist4.Framework.Services.Clock`。
- [x] 5.2 `Analyzers/AGENTS.md` 规则表登记一行。

## 6. 测试

- [x] 6.1 新增 `SchedulingClockTests`：暂停/恢复后步骤预算基准仍落在帧时钟上（用 `StepDeadlineMs` 与当前帧时间同量级来判）。**已验证它不是空断言**——临时把 `Resume` 的 `nowMs` 加上 5×10⁸ 后该测试立刻失败。
- [x] 6.2 同文件加一条钉住"帧时间戳的基准是插件启动"的断言。
- [x] 6.3 `FrameworkThreadingTests.TimerManagerContinuationRunsOnThePumpingFrameworkThread` 改用假时钟推进到期：原来靠真实时间赛跑（150ms 到期 vs 80ms 睡眠），注册慢一点就变成"TCS 已完成、跟随线程池续跑"，测的就不是内联语义了。

## 7. 文档

- [x] 7.1 `Framework/Services/AGENTS.md`：服务表加 `Clock` 一行；约定区加"时间只有两个入口"一条。
- [x] 7.2 `Modules/CombatRoutine/AGENTS.md`：约定区加"整条调度链的时间只有一个来源：帧"一条（含"为什么不能注入 IClock"的测试理由）。
