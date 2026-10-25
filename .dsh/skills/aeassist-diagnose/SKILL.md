---
name: aeassist-diagnose
description: Use when troubleshooting the AEAssist4 Dalamud plugin (skills not firing, rotation stuck, plan not advancing, wrong decision) and you need to observe the running plugin yourself — covers the read-only debug RPC endpoint, its discovery file, and the log files it complements.
---

# AEAssist4 现场排障

本仓是 Dalamud FFXIV 插件。它带一个**只读调试 RPC**：回环上的 HTTP 端点，按需投影插件的内存状态。
遇到"技能不放""rotation 卡住"这类问题时，用它**自己去看**，不要让用户坐在游戏里反复重试。

## 两个信息源回答不同的问题

| 你想要 | 去哪里 |
|---|---|
| **现在这个值是多少** / 最近一次裁决是什么 | 调试 RPC 端点 |
| **刚才那几秒发生了什么** | `Log/Log-*.log` |

这个分工不是风格问题：主日志走的是 async sink，缓冲区满了**静默丢行**（`src/AEAssist4/Framework/Log/CoreLogger.cs:97-103`，`WriteTo.Async` 默认 `blockWhenFull: false`），
所以"日志里没有"不等于"没发生"。端点就是为这些被丢掉的时刻准备的。

## 第 0 步：找发现文件

路径固定是 `{baseDir}/Log/debug-rpc.json`。`baseDir` 是插件程序集目录（`CoreEntry.cs:27-28` 取自 `AssemblyLocation`），
日志目录 = `{baseDir}/Log`（`src/AEAssist4/App.cs:45-46`），发现文件写在 `App.LogDirectory` 下（`src/AEAssist4/Framework/Diagnostics/DebugRpcPaths.cs:9`）。

文件内容：`url` / `token` / `pid` / `startedAtMs`（`src/AEAssist4/Framework/Diagnostics/DebugRpcDiscoveryFile.cs:24-31`）。
绑定成功后写（`DebugRpcServer.cs:76`），`Stop()` 时删（`DebugRpcServer.cs:138`）。

**文件不存在 = 端点没在跑**（用户没在设置里勾"调试接口"），不是"坏了"。
写不进去也只是少一个便利文件、端点照常回答（`DebugRpcDiscoveryFile.cs:8-10`、`:34-37` 全部吞异常）。
此时直接告诉用户"去设置里打开「调试接口」"，然后**停**。

**不要扫端口。** 端口默认 27183（`src/AEAssist4/Config/DebugRpcSettings.cs:16`），
刻意不做端口扫描（同文件 `:14-15`）——扫到的可能是别人的端口，那是个看起来成功的错答案。
`Configuration.DebugRpc.Enabled` 默认 false（`:10`），由人在设置窗口勾选（`src/AEAssist4/Framework/Windows/ConfigWindow.cs:70-85`，中文界面「调试接口」）。

## 端点

四个，语义由 `src/AEAssist4/Framework/Diagnostics/DebugRpcRouter.cs:30-37` 固定：

| 请求 | 回答 |
|---|---|
| `GET /where` | 当前有哪些 section（名字 + 一句话说明）＋ RPC 自身状态（`enabled`/`bound`/`url`/`failureReason`）。**从这里开始**——它告诉你允许问什么。它**不读任何状态**（`DebugRpcRouter.cs:40-56`，只读登记表） |
| `GET /snapshot` | 一次拿到全部 section，另带 `failures`（逐 section 的 `NotPublished` / `ProviderFault`）与 `truncatedSections`（整份字节预算用完的，那不是失败）（`:59-78`） |
| `GET /query?path=a.b.c` | 一个值。**未命中回 404，并带上"最后成功那一层"的键列表**（`availableKeys`），所以你不必先知道 schema 就能一层层往下问（`:80-106`、`DebugProjector.cs:110-122`） |
| `POST /loglevel` | body 就是级别名。**唯一的写端点**。返回 `previous` 与 `current`（`:108-126`） |

`/loglevel` 接受 `debug`、`info`/`information`、`warning`/`warn`、`error`（`src/AEAssist4/Framework/Diagnostics/DebugLogLevelController.cs:37-45`）；
认不出的级别回 400 且**不改**（`DebugRpcRouter.cs:112-119`）。改成 `debug` 是拿到详细日志行的办法，它同时镜像
`CombatRoutine.VerboseLog` 并落盘（`DebugLogLevelController.cs:31-32`），所以**下次启动还生效**。

路径对但方法不对是 **405**，不是 404——"端点写错"与"方法写错"必须分得开（`DebugRpcRouter.cs:205-207`）。

## 鉴权与错误码

令牌在 `Authorization: Bearer <token>` 或 `?token=`（`DebugRpcRouter.cs:145-155`），固定时间比较（`:140-142`）。

| 状态 | 含义 | 出处 |
|---|---|---|
| 401 `unauthorized` | 令牌缺失/错误，或令牌还没生成 | `DebugRpcRouter.cs:22-23`、`:128-143` |
| 403 `forbidden-host` | `Host` 头不是回环（挡 DNS rebinding）；缺失也拒 | `DebugRpcRouter.cs:27-28`、`:157-175` |
| 400 `bad-request` | HTTP 层畸形；POST 没有 `Content-Length` 也算 | `DebugRpcServer.cs:176-181`、`DebugHttpProtocol.cs:119-126` |
| 429 `busy` | 并发超限。上限 4，**第 5 个直接回，不入队** | `DebugRpcServer.cs:36`、`:183-187` |
| 503 `framework-thread-timeout` | 取值 2 秒内没排到框架线程 | `DebugRpcServer.cs:39`、`:249-254` |
| 503 `stopped` | 服务正在停 | `DebugRpcServer.cs:259-260` |
| 500 `routing-failed` | 路由层坏了（provider 的异常已经被逐 section 隔离，不该走到这里） | `DebugRpcServer.cs:262-271` |

服务器只监听 `IPAddress.Loopback`（`DebugRpcServer.cs:69`）。

## section 名单

由 `src/AEAssist4/Modules/CombatRoutine/Diagnostics/CombatRoutineDebugStateProvider.cs:30-39` 登记，七个：

- `identity` — 选中哪个 rotation、哪个职业、启用/暂停/停止，以及 `diagnosticsEnabled`（`ProjectIdentity`，`:71-81`）
- `frame` — 最近一帧的头部/玩家/目标/encounter，以及按 `limits` 截过的 party / entities / statuses（`ProjectFrame`，`:83-141`）
- `state` — 调度器上次跑用的宿主状态：GCD、动画锁、读条、weave 预算（`ProjectState`，`:143-158`）
- `window` — 调度器上次算出的执行窗口：现在能提交什么（`ProjectWindow`，`:160-178`）
- `scheduler` — plan 状态、最近结果、attempt 计数、诊断环形缓冲（最新在尾部）（`ProjectScheduler`，`:180-198`）
- `verdicts` — **见下，这是最要紧的一个**
- `config` — 影响决策的 ACR 设置：`selectedRotationKey` / `verboseLog` / `allowTripleWeave`（`ProjectConfig`，`:294-300`）
- `stats` — 玩家技能速度/咏唱速度（`PlayerState.Attributes[45/46]`）、战歌与诗心、`repertoireGcdMultiplier`，以及游戏算出的 GCD 时长/剩余、2500ms 基准和减少量（`PlayerStatsDebugStateProvider.cs:30`）。**问"GCD 为什么是 2415ms"先看这里**，它把"速度输入 / Repertoire 层数 / 游戏结果"放在同一段；框架自己的 `runtime`（构建/日志目录/级别/端点状态）由 `FrameworkDebugStateProvider` 提供。

枚举一律是名字不是数字（`"jobId": "Bard"`，`:321-323`）。

## `verdicts`：先看这里

它存的是**每种裁决的"最近一次"**，不是轨迹——而"最近一次是什么"恰恰是"技能为什么没放"缺的那个读数。
字段名在 `src/AEAssist4/Modules/CombatRoutine/Scheduling/DebugVerdicts.cs` 的 `DebugVerdictSnapshot`：`sequence`、`atMs`、
`frameSequence`、`lastFrameAtMs`、`counts`（`submitOk`/`submitFailure`/`planAbort`）、
`lastSubmitOk`、`lastSubmitFailure`、`lastPlanTransition`、`lastPlanWait`、`lastPlanWindowBlock`、
`lastNoDecision`、`lastRequestRejected`、`lastFault`（`:130-162`；投影出的 JSON 键名见 `CombatRoutineDebugStateProvider.cs:208-290`）。

这些寄存器**写在日志门控之前**（`Scheduling/AGENTS.md` 的「裁决寄存器」一节，
写入点如 `SchedulerDiagnostics.EmitSubmitFailure` 在 `_failGate` 之前）。所以**同一件事日志因为限流只剩一条、
或者干脆被 async sink 丢掉时，寄存器里仍然是最后一次的那个值**——这就是它存在的理由。

三条读法：

1. **`sequence` 只在裁决写入时 +1，帧不顶它**（`DebugVerdicts.cs:188-190`、`:258-262`）。
   两次轮询比 `sequence` 就能回答"我上次看过之后有没有新的裁决"。
2. **帧循环有没有卡住看 `frameSequence` / `lastFrameAtMs`**，不要看 `sequence`：卡住时没有任何代码在跑，
   差值只能由调用方两次轮询得出。
3. **诊断关着时这个 section 报"没有内容"，不是空对象**：provider 返回 `false` ＝ `NotPublished`，出现在 `/snapshot` 的
   `failures` 里（`CombatRoutineDebugStateProvider.cs:200-206`、`DebugProjector.cs:58-62`）。
   空对象会被读成"什么都没发生"，而真相是"根本没在记"。用 `identity.diagnosticsEnabled` 确认（`CombatRoutineDebugStateProvider.cs:79-80`）。

## 操作步骤

1. 读 `{baseDir}/Log/debug-rpc.json` 拿 `url` 与 `token`。文件不在就告诉用户去设置里打开「调试接口」，停。
2. `GET /where`，看有哪些 section、RPC 状态是什么。
3. 用 `/query?path=<section>.<字段>` 问一个**具体**问题；404 时用返回的 `availableKeys` 继续往下走。
4. 答案需要"过程"而不是"当前值"时：`POST /loglevel` 改成 `debug`，然后读 `Log/Log-*.log` 里那段时间的窗口。
   这一步是为**下一次**复现准备细节，当次已经发生的那几秒只有主日志里有。

### 命令示例（Windows PowerShell）

`$baseDir` 是插件程序集所在目录。**不要猜它**：从你实际读到发现文件的路径往上退一级即可
（XIVLauncher 的默认安装是 `%APPDATA%\XIVLauncherCN\plugin\AEAssist4`，但它随安装位置变）。

```powershell
# 读发现文件：拿 url 与 token
$baseDir = Join-Path $env:APPDATA "XIVLauncherCN\plugin\AEAssist4"
$d = Get-Content (Join-Path $baseDir "Log/debug-rpc.json") | ConvertFrom-Json
$h = @{ Authorization = "Bearer $($d.token)" }

# 1) 先问有什么可问（不读任何状态）
Invoke-RestMethod "$($d.url)/where" -Headers $h | ConvertTo-Json -Depth 6

# 2) 按点查一个值；404 时用返回的 availableKeys 继续往下
Invoke-RestMethod "$($d.url)/query?path=identity.diagnosticsEnabled" -Headers $h | ConvertTo-Json -Depth 6
```

```powershell
# curl 版：token 走 query，同样可用
curl.exe -s "http://127.0.0.1:27183/where?token=$($d.token)"

# 打开详细日志，为下一次复现准备细节（返回 previous / current）
Invoke-RestMethod "$($d.url)/loglevel?token=$($d.token)" -Method Post -Body "debug"
```

```powershell
# 端点没在跑时的兜底：只看日志。Get-Content 的 -Path 不接受通配，先挑出最新那份。
$latest = Get-ChildItem (Join-Path $baseDir "Log") -Filter "Log-*.log" |
    Sort-Object LastWriteTime | Select-Object -Last 1
Get-Content $latest.FullName -Tail 200
```

## 日志文件

两个 sink（`src/AEAssist4/Framework/Log/CoreLogger.cs:95-112`）：

| 文件 | 内容 | 写入方式 |
|---|---|---|
| `Log/Log-*.log` | 全部（受最低级别控制） | **异步**，小时滚动、单文件 10 MB、保留 30 份（`:97-103`） |
| `Log/Error-*.log` | 只有 Error 及以上 | **同步**（`:104-111`），所以顺序与主日志对不齐也没关系 |

主日志不是完整记录：async sink 满了静默丢行（`:97` 的 `WriteTo.Async`，默认 `blockWhenFull: false`）。
Release 构建默认只收 Information（`:26-31`），Debug 细节要靠 `/loglevel` 或"详细日志"设置打开。

## 失败模式：先这样读，再怀疑端点

- **503 `framework-thread-timeout` ＝ 游戏帧循环卡住了，不是端点坏了。** 取值被排进框架线程的排空队列并等 2 秒
  （`DebugRpcServer.cs:236-254`）。看到它就去看 `verdicts.frameSequence` 有没有在动。
- **拿到的值是"上一帧结束时"的状态，不是这一瞬间的。** 投影在 `FrameworkDispatcher` 的排空里跑，
  优先级 0（`src/AEAssist4/Config/UpdatePriorities.cs:7`），而战斗循环的帧协调器是 5（`:15`）——排空先跑，
  读到的是上帧结束时的状态。这是良性的，但别拿它当"现在"。
- **HTTP 是刻意最小化的**：只认 `GET`/`POST`、只认 `Content-Length`、不保活、响应一律 `Connection: close`
  （`DebugHttpProtocol.cs:7-8`、`:148-149`）。坚持 keep-alive 或 chunked 的客户端会表现异常，换个客户端再看。
- **429 是"太忙"，与"框架线程卡住"是两件事**，别混起来读：并发槽位 4，第 5 个立刻回 429（`DebugRpcServer.cs:34-36`）。
- **只有一个实例在监听那个端口。** 端口被占时 `Start()` 不抛，只把原因记进状态并打一条 Error
  （`DebugRpcServer.cs:82-89`）；发现文件里没有 `failureReason` 字段，所以拿不到"绑失败"这个信息——
  那是设置窗口里显示的东西（`ConfigWindow.cs:90-91`）。多个游戏实例时以 `pid` 为准（`DebugRpcDiscoveryFile.cs:28-29`）。
