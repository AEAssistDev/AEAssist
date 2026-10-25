## Why

全仓有三套"现在"，而且混用：

- `Environment.TickCount64`——自开机、15.6ms 粒度。`TimerManager` 用它算 deadline，`CombatScheduler` 的停止/卸载路径用它写历史时间戳，`CombatRoutineService.IsPaused` 用它喂 `SetPaused`。
- `Stopwatch.GetTimestamp()`——自开机（QPC）。帧时间轴的唯一来源，经 `MonotonicTimeMs` 落进 `CombatFrameHeader.SampledAtMs`。
- `DateTime.Now`——墙上时钟。`RenderProcess` 用它做子进程看护节流。

两个问题：

**一、数字没法读。** `SampledAtMs` 是五亿量级的"自开机毫秒"。日志、诊断、`ActivePlan` 的截止时间全是这个数——排查时看不出"这是刚才还是五分钟前"。全仓**没有任何一处**是"从插件启动算起"。

**二、混用会在看不见的地方出错。** `PlanStateMachine` 的步骤预算算的是两个时间戳之差。帧侧写 `_stepTickMs` 用的是帧时钟，而 `SetPaused` / `Stop` 灌进去的是 `TickCount64`——两者起点不同、粒度差三个数量级。今天这个混用几乎无害，纯粹是因为两个时钟都"自开机"、量级接近，而且 `PlanStateMachine.cs:66-67` 会把 `_stepTickMs` 无条件重写成当前值、下一帧自愈，净损失约一帧。但这是个巧合，不是设计：任何一侧换了基准（比如这次把帧时钟重基到插件启动）就会变成恒为负的差值，`delta <= 0` 永远早返回，超时保护静默失效——**而单元测试测不出来**，只有游戏里跑久了才暴露。

## What Changes

### 新增 `IClock`（插件级单调时钟）

`Framework/Services/IClock.cs` + `Clock.cs`：`ElapsedMs` = 插件启动以来的毫秒，底层 `Stopwatch`（不是 `TickCount64`：后者 15.6ms 粒度会让"等 1ms"实际等到一个帧边界）。`[Service]` 由源生成器注册。**不实现 `IFrameworkUpdate`**——它没有每帧要做的事。

### 帧时钟重基

`MemApiCombatFrameSnapshotSource.MonotonicTimeMs` 从 `Stopwatch.GetTimestamp() * 1000 / Frequency` 改成 `IClock.ElapsedMs`。这一改，整条 ACR 链路（`SampledAtMs`、plan 的 deadline、attempt 的 deadline、priority 的 TTL、`FrameQuery` 的时间窗）自动变成"插件启动后多少毫秒"，消费侧一行都不用动。

### 清掉其余取法

- `TimerManager` 的两处 → `IClock`。
- `RenderProcess` 的三处 `DateTime.Now` → `IClock`；`Process.StartTime`（墙钟）换成自己记的单调时刻。
- `CombatScheduler` 的四处 → `LastFrame.Header.SampledAtMs`。
- `CombatRoutineService.IsPaused` → `LastFrame.Header.SampledAtMs`。

### 调度器的链路**不**注入 `IClock`

`scheduler / plan / attempt / priority` 的时间全部来自帧。理由不是洁癖：测试与模拟器的 `FakeSource` 注入的是任意起点（`10_000`、`100`、`++_now`），任何真实时钟混进去立刻就是跨时基的负差值。`LastFrame.Header.SampledAtMs == 0` 只在"从未发布过帧"时出现，而那时 `_priority` / `_attempts` / `_activePlan` 必然都是空的。

### 新增 AEAS0008

Error 级，禁 `Environment.TickCount/TickCount64`、`DateTime.Now/UtcNow`、`DateTimeOffset.Now/UtcNow`、`Stopwatch.GetTimestamp/StartNew`。豁免采用分析器内按类型全名白名单放行 `Clock` 自己——precedent 是 AEAS0003 放行 `App`。用 `#pragma` 会把实现细节摊在源码里且容易被搬走。

### 行为不变的部分

`TimerManager` 的到期语义、`RenderProcess` 的看护阈值、调度器的所有判定结果都不变；变的只是时间轴基准与粒度。**唯一可感知的是 `SampledAtMs` 的绝对值**：日志与诊断里从"自开机"变成"自插件启动"。ACR 热重载不会重置它（`IClock` 是 Core 单例，不在 ACR 的 ALC 里），只有插件整体重载才会。
