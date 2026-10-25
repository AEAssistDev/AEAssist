# 任务：调试 RPC

逐任务的 TDD 步骤、每个任务的 Files / Interfaces / 验证命令在 `docs/superpowers/plans/2026-10-17-debug-rpc.md`。本文件只列任务边界与它们的产出，供核对进度。

## 1. 投影框架（Framework/Diagnostics）

`DebugProjectionLimits` / `DebugSectionInfo` / `DebugSectionUnavailableReason` / `IDebugStateProvider` / `DebugProjector`。
产出：逐 section 隔离故障、四重封顶（与取数源怎么写无关）、点分路径导航且未命中时给"最后成功那一层的键"。

## 2. 调度状态出口（快照 v4）

`CombatScheduler.LastHostState` + 快照带上 `LastFrame` / `HostState`。
产出：宿主此刻看到的帧与状态能被读到。**这是一次 64 字节的栈拷贝，与既有的 `LastFrame` 那行同性质，所以没有门控**。

## 3. 「最近一次裁决」寄存器（快照 v5）

`DebugVerdicts.cs` + `SchedulerDiagnostics` 各写入点 + 调度器转发。
产出：每个门控**之前**写入的当前值（提交成功/失败、plan 迁移、plan 等待、plan 被窗口挡、无人给意图、请求被拒、边界异常）与各计数。零分配是硬要求（卡住时每秒约 26 次）。

## 4. 战斗循环的 section（七个）

`CombatRoutineDebugStateProvider`：`identity` / `frame` / `state` / `window` / `scheduler` / `verdicts` / `config`。
产出：冷启动（没 rotation、没帧）时七个 section 照样都在、都是对象，不许缺段。`verdicts` 在诊断门控关着时报"未发布"。

## 5. 最小 HTTP 协议层

`DebugHttpProtocol` / `DebugHttpRequest` / `DebugHttpResponse` / `DebugHttpReadOutcome`。
产出：纯函数、绝不抛、`Incomplete` 与 `Malformed` 分得开（流式读取的前提）、三条上限（单行 8 KB / 头块 16 KB / body 64 KB）。

## 6. 路由与鉴权

`DebugRpcRouter` / `DebugRpcState` / `DebugRpcStatus` / `IDebugLogLevelController`。
产出：四条端点的语义、令牌与 `Host` 校验、`/query` 的逐层导航。路由器**不知道线程这回事**，所以能裸跑。

## 7. 回环服务器

`DebugRpcServer` / `DebugRpcDiscoveryFile` / `IDebugRpcPaths` / `DebugRpcSettings` + `Configuration.DebugRpc` + `App.LogDirectory`。
产出：接受循环、并发上限（第 5 个立刻 429）、封送到框架线程并带期限、发现文件、可热启停、`Start()` 绝不外抛。

## 8. 开关、日志级别与设置界面

`DebugLogLevelController` + `CoreLogger.MinimumLevel` + 设置窗口一节 + `CoreEntry` 按配置启动 + 六条中英文案。
产出：用户能开、能看状态；端点能读能写日志级别，并与持久化开关双向一致。

## 9. 框架自身的 section（runtime）

`App.BaseDirectory` + `FrameworkDebugStateProvider`，section `runtime`。
产出：回答"现在跑的到底是哪一份构建、日志在哪、级别是什么、端点自己开着没有"——日志目录在 Debug/Release 两份输出下是同名不同物。

## 10. openspec 规格与文档

本 change 目录、`openspec/specs/debug-rpc/spec.md`（新 capability）、`framework-thread-affinity` 的交接登记与遗留标注、各 `AGENTS.md` 的收尾核对。

## 11. 日志技能（`.dsh/skills/aeassist-diagnose/`）

给后续的 agent 一份可执行的排障入口：先读发现文件 → `/where` → `/query` 问一个具体问题 → 需要历史就打开 `debug` 再读日志。

## 验收

一条端到端检查：**从"发现症状"到"得到一个具体假设"必须零次人工往返**——即只看端点与日志就能把"为什么没出技能"收敛到一个可证伪的假设。另加发布门禁（全量测试 + benchmark 阈值）。
