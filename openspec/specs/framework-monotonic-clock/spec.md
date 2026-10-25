# framework-monotonic-clock Specification

## Purpose
规定插件内"现在几点"的唯一来源：一个插件级单调时钟 `IClock`，以及"帧内一律读帧自带时间戳"这条分工。目的是让所有跨帧的时间比较（超时保护、plan 步骤预算、定时器、节流）都落在同一个时基上——混用系统开机时长与 `DateTime` 会静默算错差值，而单元测试测不出来。

## Requirements

### Requirement: 全仓只有一个单调时钟
Core SHALL 提供 `IClock`（`Framework/Services/`），其 `ElapsedMs` SHALL 是**插件启动以来**的毫秒，单调、不受系统时钟调整影响。实现 SHALL 以 `Stopwatch`（QPC）为底层，SHALL NOT 用 `Environment.TickCount64`——后者 15.6ms 的粒度会让 ms 级定时器实际等到一个帧边界。`IClock` SHALL NOT 实现 `IFrameworkUpdate`（它没有每帧要做的事）。

Core 代码 SHALL NOT 直接使用 `Environment.TickCount`/`TickCount64`、`DateTime.Now`/`UtcNow`、`DateTimeOffset.Now`/`UtcNow`、`Stopwatch.GetTimestamp()`/`StartNew()`。这条 SHALL 由 AEAS0008 在编译期强制，严重性为 Error。唯一豁免 SHALL 是 `Clock` 自身的实现——它每一行都是这条规则要禁的 API，而"恰好一个类型例外"正是规则本身的意思（同 AEAS0003 放行 `App`）。豁免 SHALL NOT 用 `#pragma` 表达（那会把实现细节摊在源码里，且容易被顺手搬走）。

#### Scenario: 时间戳是人能读的量级
- **WHEN** 插件启动十几秒后读任一帧的 `Header.SampledAtMs`，或读 `IClock.ElapsedMs`
- **THEN** 得到的是"启动后多少毫秒"这一量级的数，不是九位数的系统开机时长

#### Scenario: 有人在业务服务里取墙钟
- **WHEN** 某个 Core 类里写了 `DateTime.Now` 或 `Environment.TickCount64`
- **THEN** 编译失败，诊断指出替代品（帧内用 `frame.Header.SampledAtMs`，帧外用 `IClock`）

#### Scenario: 定时器不受系统时钟回拨影响
- **WHEN** 系统时钟在 `TimerManager.Wait()` 等待期间被回拨
- **THEN** 到期时刻不受影响，仍按经过的单调时间触发

#### Scenario: 渲染子进程看护的节流不受墙钟调整影响
- **WHEN** `RenderProcess` 用 `IClock` 判断"距上次检查是否满 1 秒"与"进程存活是否超过 5 秒"
- **THEN** 判定只依赖单调时间；进程启动时刻用宿主自己记录的单调值，不用 `Process.StartTime`（墙钟）

### Requirement: 帧时间轴内一律用帧携带的时间戳

调度链（scheduler / plan / attempt / priority / 作者回调）的全部时间戳 SHALL 取自当前帧的 `CombatFrameHeader.SampledAtMs`；帧外入口（暂停、停止、卸载、命名命令）SHALL 用 `LastFrame.Header.SampledAtMs`。该链 SHALL NOT 注入 `IClock`、也 SHALL NOT 自行取时钟——两次取时钟的微小偏移会让同一帧产生两个时间戳，而与真实时钟混用会让计划步骤预算的差值跨时基。

每个环境 SHALL 恰好有一个帧时间戳生产点：线上是 `MemApiCombatFrameSnapshotSource`，模拟下是模拟战斗世界（见 `combat-simulation-world`）。两者 SHALL 都从注入的 `IClock` 取基准，使整条链路的时间轴是"该环境启动起"——模拟环境里那个 `IClock` 是虚拟时钟。帧时间戳 SHALL 只在环境整体重载时归零；ACR 热重载 SHALL NOT 影响它（`IClock` 是该环境的单例，不在包的 ALC 里）。

#### Scenario: 暂停与恢复不引入第二个时钟

- **WHEN** 一次 plan 步骤执行期间发生暂停再恢复
- **THEN** 该步预算基准仍落在帧时间轴上，推算出的步骤用尽时刻与当前帧时间同量级；若有人把另一个时钟灌进基准，推算值会落到另一个数量级上，这条 SHALL 被测试拦住

#### Scenario: 同一帧内的两个时间戳一致

- **WHEN** 宿主在同一帧内多次需要"现在"
- **THEN** 它们都取自该帧的 `SampledAtMs`，不出现同一帧两个不同的时间值

#### Scenario: 模拟环境下的时间戳也来自同一个时钟

- **WHEN** 模拟器在虚拟时钟上推进一帧
- **THEN** 该帧的 `Header.SampledAtMs` 与模拟世界读到的 `IClock.ElapsedMs` 是同一个值，且在两次推进之间保持不变
