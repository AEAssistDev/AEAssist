## 1. 上半场：把"不捕获"写成可验收的话

- [x] 1.1 规格化 CA2007 的强制范围与两个豁免（`AEAssist4.Overlay`、`test/`），说明豁免的理由是宿主 API 的硬线程亲和
- [x] 1.2 规格化 `ContextFreeTask` 的承诺落在调用点：`await` 它天然不捕获，调用方不必逐个写 `ConfigureAwait(false)`
- [x] 1.3 把"装 ambient `SynchronizationContext` 求捕获"写成被拒绝的做法，连同它的覆盖面缺陷与死锁史

## 2. 下半场：把"在不在框架线程上"变成可强制的

- [x] 2.1 `TimerManager.Wait` 与 `TimerDelayAwaiter.Register` 各加一道 `EnsureFrameworkThread`
- [x] 2.2 删掉 `TimerEntry._gate` 与三处 `lock`；删掉 `SetContinuation` 里"已到期就地续下去"的分支
- [x] 2.3 `TimerManager` 构造注入 `FrameworkDispatcher`；`Dispose` 保持豁免并写清它由调用顺序保证
- [x] 2.4 重写 4 条从 `Task.Run` 注册的定时器用例为在框架线程上登记；新增 2 条"跨线程会抛"

## 3. 逐处交接归属

- [x] 3.1 `WebModuleRouter.HandleMessage` / `SendConnected` 投递到框架线程
- [x] 3.2 `WebServer` 的 `send` 改成无界队列 + 单读者泵（不阻塞调用线程、串行化发送）
- [x] 3.3 `OverlayPositionStore.Save` 投递到框架线程 + 合并重复请求（坐标打包 `long` + `Interlocked` 标志）
- [x] 3.4 `LocalizationService.OnLanguageChanged` 投递到框架线程（保护被就地增删的外部翻译源）
- [x] 3.5 `RenderProcess.Crashed` 由发出方统一在框架线程上触发
- [x] 3.6 `CoreLogger` 三个 sink 字段加发布保证（`volatile`）
- [x] 3.7 `Overlay._windowFocused` 加 `volatile`，并注明线程归属未经证实

## 4. 回归网

- [x] 4.1 `FrameworkThreadingTests` 新增 2 条 Web 路由用例（不在调用线程上跑）
- [x] 4.2 新增 `RunOnAnotherThread`（显式线程，不用 `Task.Run`）并记下 `Task.Run` 假阴性那次的成因
- [x] 4.3 全量测试通过（481 条），线程相关用例连跑多轮稳定

## 5. 文档

- [x] 5.1 `Framework/Services/AGENTS.md`：定时器的单线程与无锁、覆盖层位置回写的投递与合并
- [x] 5.2 `Framework/Web/AGENTS.md`：新增"线程"一节（路由在框架线程、发送在队列泵上）
- [x] 5.3 `Framework/Async/AGENTS.md`、`Framework/Lifecycle/AGENTS.md`、`Framework/Localization/AGENTS.md`、
      `Framework/Log/AGENTS.md`、`Framework/Browsingway/AGENTS.md`、`Framework/Modules/AGENTS.md`：同步行号与归属说明
- [x] 5.4 本规格（`framework-thread-affinity`）：清单化交接归属 + 新增一处时的五步做法

## 6. 未闭合（记为已知缺口，不在本变更内解决）

- [ ] 6.1 `RenderProcess` 的 `_process` / `_restartCount` / `_processStartedMs`：重启任务写、框架线程读。
      修它要把重启挪到框架线程上，而中间有 `Start()` / `BeginOutputReadLine()` 这类阻塞调用
- [ ] 6.2 WebSocket 出站队列与发送泵没有端到端覆盖，需要一次手工验收（开 web UI 点几下）
- [ ] 6.3 `Overlay._windowFocused` 的线程归属待证实；拿到证据后可收掉那个 `volatile`
