## Why

**这套东西有两半，只有一半是被强制的。**

「异步续体不被拽回调用方线程」那一半做得很好，而且是构建期挡的：`CA2007` 提为编译错误
（`.editorconfig:26-41`），Core 的公共异步出口返回 `ContextFreeTask`（`Framework/Async/`），把"不捕获"
钉在**签名**上。所以漏写 `ConfigureAwait(false)` 编译不过，调用方甚至不必记得。

「这段代码在不在框架线程上」那一半**完全没有强制**。`FrameworkDispatcher.EnsureFrameworkThread()`
（`FrameworkDispatcher.cs:49`）就是为此存在的原语，而到 2026-09-27 为止**全仓零调用**——它自己一行
都没被用过。于是线程归属停留在 AGENTS.md 的口头约定上，而 2026-09-27 的审计查出的真实跨线程状态交接
有 7 处，全都是"不报错、不崩、偶尔坏"的那种：

- `WebModuleRouter.HandleMessage` 由 WebSocket 接收线程调用，却改 `ModuleManager` 的选中项、跑
  `OnSelected`/`OnDeselected`、把消息交给模块自己（`WebModuleRouter.cs:88`、`:99`）
- `OverlayPositionStore.Save` 在覆盖层的 STA 线程上写 `Configuration` 并 `SavePluginConfig`，而框架线程
  也在写同一个实例
- `LocalizationService.OnLanguageChanged` 在 Dalamud 线程上重建 `_externalSources`——一个被框架线程
  就地增删的 `Dictionary`
- `RenderProcess.Crashed` 有个触发点是线程池上的重启任务，订阅方复位的 `_size`/`_hasRenderError` 是
  ImGui 每帧读的
- `CoreLogger` 的三个 sink 字段没有发布保证，而读发生在任意线程上
- `TimerManager` 的续体握手里有一把锁，暗示这个类宽容跨线程，可它唯一的堆（`PriorityQueue`）
  不是线程安全的——锁只护住了握手，放过了真正的数据竞争
- `Overlay._windowFocused` 被 WndProc 路径与 ImGui 路径同时读写

**为什么现在沉淀成规格。** 这几处已经修完（2026-09-27），但每一处的理由只活在代码注释和 AGENTS.md 里。
下次有人加一条新的跨线程路径，没有东西会拦住他——上半场（不捕获）漏了编译不过，下半场（线程归属）漏了
要等线上偶发才被发现。这份规格把下半场也变成一句有确定含义、可以逐条对照检查的话：**哪些线程会碰到
框架线程的东西、三条交接路径各自的契约是什么、新增一处跨线程点必须怎么做。**

## What Changes

本变更**不改运行行为**，只把 2026-09-27 已落地的线程模型改动固化为契约（新 capability
`framework-thread-affinity`），并顺带修掉规格化过程中发现的最后一处不一致。四条要求：

**A. 框架线程是游戏状态的唯一所有者。** 每帧服务、模块、ACR 调度链都在框架线程上；宿主只有一个
`IFramework.Update` 入口，禁止自行订阅（既有 AEAS0003）。

**B. 异步续体一律不捕获调用方上下文。** 保持现状（CA2007 + `ContextFreeTask`），并把它写进规格：
「不捕获」由类型签名保证，不由每个调用点记得。

**C. 回到框架线程只有两条已定义的路径，都不经过 `TaskCompletionSource`。** 回调式 `Post`（永不内联）、
await 式 `SwitchToFrameworkThread`（续体直接进队列，机制保证）。加上定时器这条"过一会儿回到框架线程"。

**D. 定时器是严格单线程的。** `TimerManager.Wait` 与续体登记都必须在框架线程上，跨线程当场抛；
因为整条路径单线程，`TimerEntry` 全文无锁，`PriorityQueue` 的竞争在构造上就不存在。

**E. 每一处跨线程状态交接都有明确归属。** 规格逐条列出上面那 7 处的归属，作为"新增一处时照什么抄"的样板。

**F. 新增跨线程点的做法。** 这条是规格存在的主要理由：需要改框架状态就投递；事件在非框架线程上触发
就由**发事件的那一方**投递（而不是要求每个订阅方记得）；同步钩子（如 WndProc）不能投递，只能把
共享字段收紧到原子可见。

## Capabilities

### New Capabilities

- `framework-thread-affinity`: 全仓唯一的线程亲和契约——哪条线程拥有游戏状态、异步续体怎么做到不捕获、
  跨线程交接有几条路以及各自的保证、新增一处跨线程状态交接必须怎么做。

### Modified Capabilities

无。`framework-monotonic-clock` 里那条「`TimerManager.Wait()` 不受系统时钟回拨影响」的场景不变
（deadline 仍取自 `IClock`）；本变更加的是同一个类的**线程**契约，不是时间契约。

## Impact

- **代码**：本变更不引入新的代码改动（2026-09-27 的改动已落地并通过 481 条测试）。列在这里是为了
  说明这份规格绑定的是哪一批实现：`TimerManager` / `TimerDelay`（去锁 + 亲和检查）、`WebModuleRouter`
  + `WebServer`（投递 + 非阻塞出站队列）、`OverlayService.OverlayPositionStore`（投递 + 合并）、
  `LocalizationService`（投递）、`RenderProcess`（`Crashed` 在框架线程触发）、`CoreLogger`（volatile）、
  `Overlay`（volatile）。
- **测试**：`FrameworkThreadingTests` 是这份规格的回归网（14 → 16 条）。规格里每条"会抛""不在调用线程
  上跑"的断言，都对应其中一条已存在的用例。
- **文档**：`Framework/Services/AGENTS.md`（线程模型一节）、`Framework/Web/AGENTS.md`（新增"线程"一节）、
  `Framework/Async/AGENTS.md`、`Framework/Localization/AGENTS.md`、`Framework/Log/AGENTS.md`、
  `Framework/Browsingway/AGENTS.md`、`Framework/Lifecycle/AGENTS.md` 已同步。本规格是它们之上那份
  可验收的总述。
- **不受影响**：线上行为、帧契约、ACR 包接口都不动。`AEAssist4.Overlay` 的 STA 线程与
  `AEAssist4.Browsingway.Renderer` 的子进程仍各有自己的线程模型（规格里单独划出边界）。
