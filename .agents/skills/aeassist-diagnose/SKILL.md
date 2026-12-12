---
name: aeassist-diagnose
description: Use when troubleshooting the AEAssist4 Dalamud plugin (skills not firing, rotation stuck, plan not advancing, wrong decision) and you need to observe the running plugin yourself — covers the read-only debug RPC endpoint, its discovery file, and the log files it complements.
---

# AEAssist4 现场排障

本仓是 Dalamud FFXIV 插件。它带一个**只读调试 RPC**：回环上的 HTTP 端点，按需投影插件的内存状态。
遇到“技能不放”“rotation 卡住”这类问题时，用它**自己去看**，不要让用户坐在游戏里反复重试。

## 两个信息源回答不同的问题

| 你想要 | 去哪里 |
|---|---|
| **现在这个值是多少** / 最近一次裁决是什么 | 调试 RPC 端点 |
| **刚才那几秒发生了什么** | `Log/Log-*.log` |

这个分工不是风格问题：主日志走的是 async sink，缓冲区满了**静默丢行**（`CoreLogger.Initialize` 内 `WriteTo.Async` 默认 `blockWhenFull: false`），所以“日志里没有”不等于“没发生”。端点就是为这些被丢掉的时刻准备的。

## 第 0 步：运行预检脚本或读取发现文件

优先直接运行预检脚本（自动定位真机或模拟器发现文件、过滤已退出进程的残留文件，并把四个端点与主要错误码打一遍）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1
# 指定插件目录或无宿主时拉起模拟器自测：
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1 -BaseDir "$env:APPDATA\XIVLauncherCN\installedPlugins\AEAssist4"
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1 -SelfTest
```

发现文件路径固定是 `{logDir}/debug-rpc.json`（`DebugRpcPaths.LogDirectory` 取 `App.LogDirectory`）。`logDir` 由 `RuntimePathLayout.ResolveLogDirectory` 解析：

- **真机布局**：`{runtimeRoot}/Log`（常见如 `%APPDATA%\XIVLauncherCN\installedPlugins\AEAssist4\Log` 或 `%APPDATA%\XIVLauncherCN\plugin\AEAssist4\Log`；`tools/debug-rpc-preflight.ps1` 亦兼容检查 `pluginConfigs\AEAssist4\Log`）。
- **开发布局**：`Output/<Cfg>/Log/<Role>`（例如 `Output/Debug/Log/Simulator`）。

文件内容：`url` / `token` / `pid` / `startedAtMs`（`DebugRpcDiscoveryFile.Write`）。`DebugRpcServer.Start` 绑定成功后写入，`DebugRpcServer.Stop` 时删除。

**文件不存在 = 端点没在跑**（用户没在设置里勾“调试接口”），不是“坏了”。写不进去也只是少一个便利文件、端点照常回答（`DebugRpcDiscoveryFile` 吞异常并仅记 Warning）。此时直接告诉用户“去设置里打开「调试接口」”，然后**停**。

**不要扫端口。** 端口默认 27183（`DebugRpcSettings.Port`），刻意不做端口扫描——扫到的可能是别人的端口，那是个看起来成功的错答案。`Configuration.DebugRpc.Enabled` 默认 `false`，由用户在设置窗口勾选（`ConfigWindow.DrawDebugRpcSection`，中文界面「调试接口」）。

## 端点

四个端点，语义由 `DebugRpcRouter.Handle` 固定：

| 请求 | 回答 |
|---|---|
| `GET /where` | 当前有哪些 section（名字 + 一句话说明）＋ RPC 自身状态（`enabled`/`bound`/`url`/`failureReason`）。**从这里开始**——它告诉你允许问什么。它**不读任何状态**（`DebugRpcRouter.Where` 只读登记表） |
| `GET /snapshot` | 一次拿到全部 section，另带 `failures`（逐 section 的 `NotPublished` / `ProviderFault`）与 `truncatedSections`（整份字节预算用完，不是失败）（`DebugRpcRouter.Snapshot`） |
| `GET /query?path=a.b.c` | 一个值。**未命中回 404，并带上“最后成功那一层”的键列表**（`availableKeys`），不必先知道 schema 就能一层层往下问（`DebugRpcRouter.Query`、`DebugProjector.Query`） |
| `POST /loglevel` | body 就是级别名。**唯一的写端点**。返回 `previous` 与 `current`（`DebugRpcRouter.SetLogLevel`） |

`/loglevel` 接受 `debug`、`info`/`information`、`warning`/`warn`、`error`（`DebugLogLevelController.Parse`）；认不出的级别回 400 且**不改**。改成 `debug` 是拿到详细日志行的办法，`DebugLogLevelController.Set` 同时镜像 `CombatRoutine.VerboseLog` 并落盘，所以**下次启动还生效**。

路径对但方法不对是 **405**，不是 404——“端点写错”与“方法写错”必须分得开（`DebugRpcRouter.MethodNotAllowed`）。

## 鉴权与错误码

令牌在 `Authorization: Bearer <token>` 或 `?token=`（`DebugRpcRouter.ExtractToken`），采用固定时间比较（`DebugRpcRouter.HasValidToken`）。

| 状态 | 含义 | 出处 |
|---|---|---|
| 401 `unauthorized` | 令牌缺失/错误，或令牌还没生成 | `DebugRpcRouter.Handle` / `HasValidToken` |
| 403 `forbidden-host` | `Host` 头不是回环（挡 DNS rebinding）；缺失也拒 | `DebugRpcRouter.HasLoopbackHost` |
| 400 `bad-request` | HTTP 层畸形；POST 没有 `Content-Length` 也算 | `DebugRpcServer.HandleConnectionAsync`、`DebugHttpProtocol.ReadRequest` |
| 429 `busy` | 并发超限。上限 4（`MaxConcurrentRequests`），**第 5 个直接回，不入队** | `DebugRpcServer.HandleConnectionAsync` |
| 503 `framework-thread-timeout` | 取值 2 秒内（`RequestTimeout`）没排到框架线程 | `DebugRpcServer.RouteAsync` |
| 503 `stopped` | 服务正在停 | `DebugRpcServer.HandleConnectionAsync` / `RouteAsync` |
| 500 `routing-failed` | 路由层故障（provider 异常已逐 section 隔离，不应走到这里） | `DebugRpcServer.HandleOnFrameworkThread` |

服务器只监听 `IPAddress.Loopback`（`DebugRpcServer.Start`）。

## 全部 11 个 section（按 4 个 `IDebugStateProvider` 分组）

1. **`CombatRoutineDebugStateProvider`（8 个 section）**：
   - `identity` — 选中哪个 rotation、哪个职业、启用/暂停/停止，以及 `diagnosticsEnabled`（`ProjectIdentity`）
   - `frame` — 最近一帧的头部/玩家/目标/encounter，以及按 `limits` 截过的 party / entities / statuses（`ProjectFrame`）
   - `state` — 调度器上次跑用的宿主状态：GCD、动画锁、读条、weave 预算与 BossMod 提示（`ProjectState`）
   - `window` — 调度器上次算出的执行窗口：现在能提交什么（`ProjectWindow`）
   - `scheduler` — plan 状态、最近结果、attempt 计数、诊断环形缓冲（最新在尾部）（`ProjectScheduler`）
   - `verdicts` — **见下，最要紧的裁决寄存器**（`ProjectVerdicts`；诊断关闭时返回 `NotPublished`）
   - `targetSelection` — 目标准入历史拒因计数（`rejected` 与 `byCode`：`missing`/`dead`/`notTargetable`/`blocked`/`notCurrentTarget`/`notHostile`/`notListed`）、`enemyListUnavailableFrames`、以及当前帧 `enemyListAvailable` / `enemyListCount` / `blockedTargets`（`ProjectTargetSelection`）
   - `config` — 影响决策的 ACR 设置：`selectedRotationKey` / `verboseLog` / `allowTripleWeave`（`ProjectConfig`）
2. **`ActionPotencyDebugStateProvider`（1 个 section）**：
   - `actions` — 当前 rotation 动作表内每个技能的客户端名称、tooltip 文本、正则解析出的 `potencies`、未解析出威力时的 `macro`，以及 `resolvedId`、`charges`/`maxCharges`、`cooldownRemainingMs`/`cooldownDurationMs`、`isUsable`（`ActionPotencyDebugStateProvider.Project`）
3. **`PlayerStatsDebugStateProvider`（1 个 section）**：
   - `stats` — 玩家 `skillSpeed`/`spellSpeed`/`criticalHit`/`directHit`/`determination`，由当前职业定义（`JobCatalog.ForGauge`）的 `IJobClient.StatsDebugFields` 动态注入的量谱字段（如战歌与诗心，该职业无此读数时不加），以及游戏算出的 `gcdDurationMs`/`gcdRemainingMs`、`gcdBaseMs`（2500ms）和 `gcdReductionMs`（`PlayerStatsDebugStateProvider.Project`）。**问“GCD 为什么是 2415ms”先看这里**
4. **`FrameworkDebugStateProvider`（1 个 section）**：
   - `runtime` — `baseDir`、`logDir`、`coreVersion`、`logLevel` 与 `rpc` 状态（`enabled`/`bound`/`url`/`failureReason`）（`FrameworkDebugStateProvider.Project`）

枚举一律是名字不是数字（如 `"jobId": "Bard"`，`CombatRoutineDebugStateProvider.Name`）。

## `verdicts`：先看这里

它存的是**每种裁决的“最近一次”**，不是轨迹——而“最近一次是什么”恰恰是“技能为什么没放”缺的那个读数。
字段定义在 `DebugVerdictSnapshot`（投影逻辑见 `CombatRoutineDebugStateProvider.ProjectVerdicts`）：
`sequence`、`atMs`、`diagnosticsEnabled`、`frameSequence`、`lastFrameAtMs`、`counts`（`submitOk`/`submitFailure`/`planAbort`）、`lastCastBlock`、`lastMitigation`、`lastSubmitOk`、`lastSubmitFailure`、`lastPlanTransition`、`lastPlanWait`、`lastPlanWindowBlock`、`lastNoDecision`、`lastRequestRejected`、`lastFault`。

这些寄存器**写在日志门控之前**（`DebugVerdictRegisters` 各 `Note*` 方法先写入，日志门控在 `SchedulerDiagnostics`）。所以**同一件事日志因为限流只剩一条、或者干脆被 async sink 丢掉时，寄存器里仍然是最后一次的那个值**——这就是它存在的理由。

三条读法：

1. **`sequence` 只在裁决写入时 +1，帧不顶它**（`DebugVerdictRegisters.NoteFrame` 只递增 `frameSequence`，不调 `Advance`）。两次轮询比 `sequence` 就能回答“我上次看过之后有没有新的裁决”。
2. **帧循环有没有卡住看 `frameSequence` / `lastFrameAtMs`**，不要看 `sequence`：卡住时没有任何代码在跑，差值只能由调用方两次轮询得出。
3. **诊断关着时这个 section 报“没有内容”，不是空对象**：`ProjectVerdicts` 返回 `false` ＝ `NotPublished`，出现在 `/snapshot` 的 `failures` 里。空对象会被读成“什么都没发生”，而真相是“根本没在记”。用 `identity.diagnosticsEnabled` 确认。

## 操作步骤

1. 先跑 `powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1`；或直接读 `{logDir}/debug-rpc.json` 拿 `url` 与 `token`。文件不在就告诉用户去设置里打开「调试接口」，停。
2. `GET /where`，看有哪些 section、RPC 状态是什么。
3. 用 `/query?path=<section>.<字段>` 问一个**具体**问题；404 时用返回的 `availableKeys` 继续往下走。
4. 答案需要“过程”而不是“当前值”时：`POST /loglevel` 改成 `debug`，然后读 `Log/Log-*.log` 里那段时间的窗口（为**下一次**复现准备细节，当次已经发生的那几秒只有主日志里有）。

### 命令示例（Windows PowerShell）

`$baseDir` 是插件运行时根目录。**不要猜它**：从你实际读到发现文件的路径往上退一级即可（XIVLauncherCN 默认常见于 `%APPDATA%\XIVLauncherCN\installedPlugins\AEAssist4` 或 `%APPDATA%\XIVLauncherCN\plugin\AEAssist4`，随安装位置变）。

```powershell
# 读发现文件：拿 url 与 token
$baseDir = Join-Path $env:APPDATA "XIVLauncherCN\installedPlugins\AEAssist4"
$d = Get-Content (Join-Path $baseDir "Log/debug-rpc.json") | ConvertFrom-Json
$h = @{ Authorization = "Bearer $($d.token)" }

# 1) 先问有什么可问（不读任何状态）
Invoke-RestMethod "$($d.url)/where" -Headers $h | ConvertTo-Json -Depth 6

# 2) 按点查一个值；404 时用返回的 availableKeys 继续往下
Invoke-RestMethod "$($d.url)/query?path=identity.diagnosticsEnabled" -Headers $h | ConvertTo-Json -Depth 6
```

```powershell
# curl 版：token 走 query，同样可用
curl.exe -s "$($d.url)/where?token=$($d.token)"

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

两个 sink（`CoreLogger.Initialize`）：

| 文件 | 内容 | 写入方式 |
|---|---|---|
| `Log/Log-*.log` | 全部（受最低级别控制） | **异步**（`WriteTo.Async`），小时滚动、单文件 10 MB、保留 30 份 |
| `Log/Error-*.log` | 只有 Error 及以上 | **同步**，所以顺序与主日志对不齐也没关系 |

主日志不是完整记录：async sink 满了静默丢行（默认 `blockWhenFull: false`）。Release 构建默认只收 Information（`CoreLogger.DefaultMinimumLevel`），Debug 细节要靠 `/loglevel` 或“详细日志”设置打开。

## 失败模式：先这样读，再怀疑端点

- **503 `framework-thread-timeout` ＝ 游戏帧循环卡住了，不是端点坏了。** 取值被排进框架线程的排空队列并等 2 秒（`DebugRpcServer.RouteAsync`）。看到它就去看 `verdicts.frameSequence` 有没有在动。
- **拿到的值是“上一帧结束时”的状态，不是这一瞬间的。** 投影在 `FrameworkDispatcher` 的排空里跑，优先级 `UpdatePriorities.SyncContextDrain`（`0`），而战斗循环帧协调器是 `UpdatePriorities.CombatRoutine`（`5`）——排空先跑，读到的是上帧结束时的状态。这是良性的，但别拿它当“现在”。
- **HTTP 是刻意最小化的**：只认 `GET`/`POST`、只认 `Content-Length`、不保活、响应一律 `Connection: close`（`DebugHttpProtocol`）。坚持 keep-alive 或 chunked 的客户端会表现异常，换个客户端再看。
- **429 是“太忙”，与“框架线程卡住”是两件事**，别混起来读：并发槽位 4（`DebugRpcServer.MaxConcurrentRequests`），第 5 个立刻回 429。
- **只有一个实例在监听那个端口。** 端口被占时 `DebugRpcServer.Start` 不抛，只把原因记进 `DebugRpcState.Status.FailureReason` 并打一条 Error；发现文件里没有 `failureReason` 字段，所以拿不到“绑失败”这个信息——那是设置窗口里显示的东西（`ConfigWindow.DrawDebugRpcSection`）。多个游戏实例时以 `pid` 为准（`DebugRpcDiscoveryFile.Write`）。
