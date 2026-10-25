## Purpose

规定全仓唯一的线程亲和契约：哪条线程拥有游戏状态、"异步续体不捕获调用方上下文"怎么被保证、跨线程回到框架线程有几条路以及各自的承诺、以及新增一处跨线程状态交接必须怎么做。目的是让"这段代码只跑在框架线程上"成为一句可以被逐条对照检查的话，而不是口头共识——因为违反它的代价不是崩溃或异常，是偶发、静默、单元测试测不出来的错误结果。

## ADDED Requirements

### Requirement: 框架线程是游戏状态的唯一所有者

宿主 SHALL 只有**一个**每帧入口：由持有 `IFramework.Update` 的那一处逐项调用全部每帧服务。Core 代码 SHALL NOT 自行订阅 `IFramework.Update`（这条由 AEAS0003 在编译期强制）。

每帧服务、模块、ACR 调度链（scheduler / plan / attempt / priority / 作者回调）SHALL 全部在框架线程上执行，且 SHALL NOT 在这一链上再开线程或投递到线程池。

`FrameworkDispatcher` SHALL 在框架线程上被显式标记（`MarkFrameworkThread()`），未标记时 `Post` / `SwitchToFrameworkThread` SHALL 同步抛异常，而不是等到某个 await 点上才异步失败。

#### Scenario: 未标记就投递

- **WHEN** 框架线程尚未被标记时调用 `FrameworkDispatcher.Post`
- **THEN** 当场抛 `InvalidOperationException`，错误信息指出标记方法未调用

#### Scenario: 唯一的每帧入口

- **WHEN** 除宿主那一处以外的任何代码写 `IFramework.Update += ...`
- **THEN** 编译失败（AEAS0003）

### Requirement: 异步续体不捕获调用方上下文

Core 与模拟器的每一处 `await` SHALL 显式 `ConfigureAwait(false)`，且这条 SHALL 由 CA2007 在**编译期**强制（严重性 Error），SHALL NOT 依赖人工检查。

Core 的公共异步出口 SHALL 返回 `ContextFreeTask` / `ContextFreeTask<T>`，SHALL NOT 返回裸 `Task` / `Task<T>`。对 `ContextFreeTask` 的 `await` 天然不捕获，所以这条保证 SHALL 落在**类型签名**上——调用方即使漏写 `ConfigureAwait(false)` 也不会被捕获，不必逐个调用点记得。

框架线程上 SHALL NOT 安装任何 ambient `SynchronizationContext`。

`AEAssist4.Overlay` 工程 SHALL 豁免 CA2007（它依赖 `OverlayThread` 装的 `WindowsFormsSynchronizationContext`，WebView2/WinForms 的线程亲和要求裸 `await` 回 STA 线程）；`test/` 同样豁免（xunit 自带的上下文是良性的）。

#### Scenario: 有人在 Core 里裸 await Task

- **WHEN** Core 代码写出不显式 `ConfigureAwait(false)` 的 `await someTask`
- **THEN** 编译失败，诊断指向 CA2007

#### Scenario: 调用方怎么写都不捕获

- **WHEN** 在框架线程上装一个"只入队、永不排空"的 `SynchronizationContext`，然后 `await` 一个返回 `ContextFreeTask` 的方法
- **THEN** 续体不被投入那个上下文

#### Scenario: 反例必须拦住整条释放链

- **WHEN** 一次 ACR 会话释放在框架线程上被同步等待（`GetAwaiter().GetResult()`），而释放链上存在在途的异步写入
- **THEN** 整个释放过程在有界时间内完成，不因为"续体在等一个永不排空、其排空线程正卡在等待里"而挂死

#### Scenario: 帧内一律取帧自带时间戳

- **WHEN** 同一帧内多处需要"现在"
- **THEN** 都取自该帧的 `Header.SampledAtMs`，不出现同一帧两个时间值（分工见 `framework-monotonic-clock`）

### Requirement: 回到框架线程只有两条已定义的路径，都不经过 Task

需要从非框架线程回到框架线程时，SHALL 且只 SHALL 使用以下两条路径之一，两条 SHALL NOT 用 `TaskCompletionSource` 实现（"TCS 会在完成线程上内联跑续体"只是默认、不是保证）。

**回调式**：`FrameworkDispatcher.Post(action)` SHALL 只入队、SHALL NOT 在调用线程上就地执行——否则"投递到框架线程"会在最需要它的场景下悄悄跑在当前线程上。

**await 式**：`FrameworkDispatcher.SwitchToFrameworkThread()` SHALL 返回自定义 awaiter 的可等待对象，其续体 SHALL 被直接投进队列、由框架线程排空时同步调用，因此"await 之后在框架线程上继续"SHALL 是机制保证。已经在该线程上时 SHALL 同步完成、零跳转。

排空投递队列时，单个回调抛异常 SHALL NOT 带走同一批里的其余回调（异常被隔离并记录）。

#### Scenario: 从别的线程投递不在调用线程上执行

- **WHEN** 一个非框架线程调用 `Post`
- **THEN** 回调不在此刻的调用线程上运行；只有在框架线程排空之后才运行

#### Scenario: 从别的线程 await 交接

- **WHEN** 一个非框架线程 `await SwitchToFrameworkThread()`
- **THEN** 续体在框架线程上继续，且这个结论在反复执行下稳定成立（不依赖续体调度器的默认行为）

#### Scenario: 已在线程上时零跳转

- **WHEN** 在框架线程上调用 `SwitchToFrameworkThread()`
- **THEN** 该等待对象在求值 `IsCompleted` 时即为已完成，不产生任何队列往返

#### Scenario: 一个回调抛异常不带走同批其余工作

- **WHEN** 排空队列时某个回调抛异常
- **THEN** 同一批里其余回调照常各被调用一次，异常被记录而不是冒泡出排空循环

### Requirement: 定时器是严格单线程的

`TimerManager.Wait` SHALL 只能在框架线程上调用；对返回值的 `await`（即续体的登记）SHALL 同样只在框架线程上发生。两者各自 SHALL 有一道框架线程检查，违反时 SHALL 当场抛异常，SHALL NOT 静默降级。

因为整条路径单线程，`TimerManager` 与其条目 SHALL NOT 使用任何锁、`Interlocked` 或 `volatile`。这条 SHALL NOT 被改成"加锁以兼容跨线程调用"——该做的收紧契约，不是补锁：`PriorityQueue` 不是线程安全的，续体握手上的锁只挡得住握手那一小块，挡不住堆本身。

到期时续体 SHALL 在框架线程上、就在到期那一帧的 `OnFrameworkUpdate` 调用内同步跑完。等待方在续体里 SHALL 只做该做的那点事——它会拖住本帧后续阶段。

单个等待 SHALL NOT 支持提前结束条件；需要"最多等 N 毫秒，但条件满足就走"的调用方 SHALL 自行注册 `IFrameworkUpdate`。

`Dispose` SHALL 是唯一不检查框架线程的入口，且这个豁免 SHALL 由调用顺序保证：宿主 SHALL 先摘掉 `IFramework.Update` 订阅、再释放容器。

#### Scenario: 跨线程调用 Wait

- **WHEN** 一个非框架线程调用 `TimerManager.Wait`
- **THEN** 当场抛 `InvalidOperationException`

#### Scenario: 跨线程登记续体

- **WHEN** 在框架线程上取得等待对象，却在别的线程上求值它的 awaiter 并登记续体
- **THEN** 登记这一步当场抛 `InvalidOperationException`，而不是让续体丢失（等待方永远挂起）

#### Scenario: 续体在到期那一帧内跑完

- **WHEN** 定时器到期，宿主在框架线程上调用一次到期检查
- **THEN** 该次调用返回时续体已经跑完，且运行在框架线程上

#### Scenario: deadline 从登记那一刻起算

- **WHEN** 等待时长为 N 毫秒，而经过的时间不足 N 毫秒
- **THEN** 不触发；走满 N 毫秒才触发

#### Scenario: 释放时取消未到期的等待

- **WHEN** 容器释放时堆里还有未到期的等待
- **THEN** 每个等待方都拿到取消（按 await 的常规语义抛出），不会有等待方既不完成也不失败

### Requirement: 每一处跨线程状态交接都有明确归属

会碰到框架线程状态的非框架线程来源 SHALL 逐一定义归属。当前清单如下，新增一处时 SHALL 照此登记，SHALL NOT 留下"某个后台线程顺手改了一下"这种没有归属的交接。

- **WebSocket 消息路由**：处理 SHALL 在框架线程上执行（它要改模块选中项、跑模块的回调、把消息交给模块自己）。`send` 回调 SHALL 不阻塞调用线程——真正发送 SHALL 在一个单读者出站队列的泵上进行，这既是为了不让回复从框架线程发出时把整帧卡住，也为了串行化（`WebSocket` 同一时刻只允许一个发送在飞）。
- **覆盖层位置回写**：由覆盖层的 STA 线程触发，SHALL 投递回框架线程后再写 `Configuration` 并落盘。同一时刻 SHALL 只留一个待处理的请求，后来的只覆盖坐标——位置变更在拖动时会高频触发，照单投递就是每帧多次落盘。
- **本地化重建**：语言切换回调在 Dalamud 的线程上触发，其重建 SHALL 投递到框架线程——它枚举的外部翻译源是一个被框架线程就地增删的 `Dictionary`。两个字典本体整体换新、从不就地改，所以跨线程读到的永远是某个完整版本。
- **子进程崩溃事件**：SHALL 由发出方统一在框架线程上触发（其触发点之一在线程池上），SHALL NOT 要求每个订阅方各自记得封送。
- **日志 sink**：静态 sink 字段由框架线程写一次、任意线程读，SHALL 有发布保证，使其他线程不见到陈旧的空引用。
- **同步钩子（WndProc）**：窗口过程回调需要**同步**返回是否吞掉该消息，因此 SHALL NOT 投递；这类路径上的共享状态 SHALL 收紧到原子可见。
- **命名管道 IPC**：服务端回调在对方的 RPC 线程上执行，订阅方 SHALL 各自封送回框架线程；这条现状已满足，作为"应当长什么样"的样板登记。

#### Scenario: 页面点一下切模块

- **WHEN** Web 前端发来一条切模块的消息
- **THEN** 模块选中项的变更、被切换模块的回调，都发生在框架线程上，而不是接收该消息的线程上

#### Scenario: 对端不读数据

- **WHEN** 某个 WebSocket 对端停止读取，导致发送会长时间等待
- **THEN** 框架线程不被阻塞在发送上

#### Scenario: 拖动覆盖层窗口

- **WHEN** 用户连续拖动覆盖层窗口
- **THEN** 配置的写入与落盘只发生在框架线程上，且同一时刻最多只有一个待处理的位置写请求

#### Scenario: 切换游戏语言

- **WHEN** Dalamud 触发语言切换
- **THEN** 外部翻译源的枚举与重建发生在框架线程上，不与框架线程上的注册/注销并发

#### Scenario: 渲染子进程崩溃

- **WHEN** 渲染子进程崩溃、看门狗在线程池上执行重启
- **THEN** 崩溃事件仍在框架线程上被触发，订阅方在线程池上被调到的情况不存在

#### Scenario: 后台线程记一条日志

- **WHEN** WebSocket 接收线程或子进程输出回调线程记一条日志
- **THEN** 它看得见已经装配好的 sink，日志不会静默消失

### Requirement: 新增一处跨线程状态交接的做法

新增任何会让非框架线程碰到框架线程状态的代码时，SHALL 按以下顺序处理：

1. **能消掉就消掉**：如果这条路径本来就只该在框架线程上，就地收紧契约（入口处检查并当场抛），SHALL NOT 用锁去"尽力兼容"跨线程调用。
2. **要改框架状态就投递**：用 `Post` 或 `SwitchToFrameworkThread`，SHALL NOT 直接在非框架线程上改。
3. **事件在非框架线程上触发时，由发出方投递**，而不是要求每个订阅方各自记得封送——订阅方多一个就多一处会漏。
4. **同步钩子不能投递**：需要同步返回结果的回调（WndProc 一类）SHALL 只把共享状态收紧到原子可见，SHALL NOT 为了"统一走投递"而改变其同步语义。
5. **新增的每一条交接 SHALL 带一条回归用例**，钉住"它不在调用线程上跑"或"它当场抛"——这两件事都不会自己显形。

投递目标 SHALL NOT 是"装在框架线程上的 `SynchronizationContext`"。它只拦 `await` 续体，拦不住同步调用；而实际查出的跨线程危害绝大多数是同步调用。且这条路上装过的上下文与框架线程上的同步等待凑成过死锁：排空线程正卡在等待里，队列永不排空。

#### Scenario: 新增一处后台线程要改框架状态

- **WHEN** 一处后台完成的工作需要更新框架线程上的状态
- **THEN** 它显式投递回去，并在入口处检查框架线程；代码里不出现为跨线程而加的锁

#### Scenario: 有人提议装同步上下文来"防遗漏"

- **WHEN** 有人提议在框架线程上安装 `SynchronizationContext` 以捕获所有续体
- **THEN** 这条被拒绝，理由是它只覆盖 `await` 续体、不覆盖同步调用，且与框架线程上的同步等待相冲

## 边界：不属于本能力的两个工程

`AEAssist4.Overlay`（独立 STA 线程跑 WinForms + WebView2）与 `AEAssist4.Browsingway.Renderer`（独立子进程）各有自己的线程模型，本能力只规定它们与 Core 的**交界**（哪一侧投递、事件的线程归属），不规定其内部。它们的线程亲和来自宿主 API 的硬要求（WebView2/WinForms 要求 STA、CEF 有渲染线程），SHALL NOT 被"统一到框架线程"。
