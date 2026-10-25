## Why

时间轴的数据模型选错了。它现在是**扁平 trigger 表 + `mode` / `repeat` / `scope` 三个概念**，而这三个概念存在的唯一理由是给"无生命周期的表"补上生命周期——补法还是坏的：

- `Encounter` / `Phase` 身份**恒传 0**（`CombatRoutineService.cs` 那行），`InvalidateScopes` 于是每帧把状态清掉，`OncePerScope` 实际退化成"条件为真期间每帧触发"。这个坑在 `docs/combat-routine-timeline-format.md` 里记着，但没修。
- 顺序只能靠变量 + scope 拼。作者想写"等敌人读条 → 拉爆发 → 等 8 秒 → 开减伤"，没有直白的表达方式。

对照旧版 AEAssist 的 triggerline：它是**树 + 阻塞式语义**，`序列 / 并行 / 选择 / 循环 / 延迟 / 等待条件 / 行为` 就是为这个用法设计的。这套表达力是本仓完全丢掉的，而它才是"时间轴"这个东西的价值所在。

## What Changes

### 扁平表 → 六种节点的树

节点封闭为 `sequence` / `parallel`（`WaitAll` | `FirstWins`）/ `loop` / `wait` / `delay` / `action`。JSON 顶层从 `triggers[]` 变成 `root`，`schemaVersion` 升到 **3**；v2 **直接拒**，不做兼容层——两套模型并存才是最大的理解成本。

旧格式的三种 mode 与两种 repeat 都能用这六种节点表达，代价是作者要显式写出来：

| 旧 | 新 |
|---|---|
| `OnRise` | `sequence[wait(not C), wait(C), ...]` |
| `WhileTrue` | `loop(0)[wait(C), ...]` |
| `Cooldown` | `loop(0)[wait(C), ..., delay(n)]` |
| 2D 轨道节点 | `wait(encounter.CombatElapsedMs >= X)` |

**砍掉**：`if`/非阻塞立即判断（与阻塞语义冲突）、`select`（与 `FirstWins` 重叠）、子轴引用、清理等待节点（`FirstWins` 的作废已覆盖）、脚本节点（既有 spec 已禁）。编辑器是另一个 change，这次只定 schema。

### 显式解释器，而不是 async 协程

旧版靠 TCS + 协程泵 + 主线程闸门实现阻塞语义。这里换成**每帧重入的同步状态机**：节点树在 `Publish` 时编译成 DFS 前序的扁平数组，运行状态是几张同长的预分配数组。

理由不是洁癖：本仓禁止裸 `await Task`（`.editorconfig` 那条 CA2007），因为 ACR 热重载会在框架线程同步等待。协程模型会直接撞上它。换掉之后 TCS、协程泵、线程闸门三样都不需要，稳态推进实测 **0 B/frame**（基准档 `timeline tree advance`）。

### 顺带消失的概念

`mode`、`repeat`、`scope`、`TimelineIdentities`、`StrategyScopeIdentity`、`TimelineVariableScope`、变量 `transient`、`CloseScope`。树自带生命周期（装载即复位、战斗相关时启动、脱战复位），这些全是补丁。**`Encounter`/`Phase` 恒 0 那个 bug 不是被修好，而是随机制一起不存在了。**

将来真要"按阶段重置"，正确形态是让宿主把阶段身份作为帧事实暴露出来、作者用 `wait` 等它——比 scope identity 更好表达，也不违反"条件只读当前 frame"。

### 补齐两个真实的表达力缺口

1. **变量只能写、不能读。** `TimelineVariableCondition` 新条件补上了这条；以前 `variables` 声明出来没有任何条件读得到它。
2. **`event` 条件在 JSON 里表达不了。** AST 与求值器里一直有 `TimelineEventCondition`，但 `TimelineJsonReader` 没有对应分支。补上了。

### 命名标量值通道：ACR 也能参与

旧版有 `Rotation.AddTriggerCondition`——ACR 能注册自定义条件。本仓的"把手"全在动作一侧（mutation / plan binding / command / hotkey），条件一侧是空的，时间轴能读的事实全是宿主硬编码的。

新增：ACR 用 `Rotation.Facts(...)` 声明一组命名标量事实，在 `OnUpdate` 里通过 `ILifecycleContext.SetFact` 写入；时间轴用 `fact` 条件读它们。对称地，`ICallbackContext.TryGetValue` 让 ACR 读得到时间轴变量——`docs/wotou-acr-requirements.md` 的 30.5 早就把"读取 typed exposed variable"列为验收项。

写错名字或种类不符 SHALL 抛设置读取异常（与读设置同一种错误口径），把 rotation 标成故障并提示重载——不能静默丢弃。

**已知的时序**：`OnUpdate` 在时间轴**之后**跑，所以时间轴这一帧读到的是 ACR 上一帧报的数。不为同帧可见去动 `RunFrame` 的定序——`OnExecutionEvent` 读上一帧窗口已有先例。这条写进了 `Timeline/AGENTS.md` 与格式文档。

### 删掉的死代码

`StrategyControlRuntime` + 六类 payload + `StrategyControlMutation` 动作 + 相关纯值类型（约 250 行），以及 `TimelineVariableStore`（176 行）。依据：前者生产里**没有任何读取方**（全仓 grep 只命中它自己、`TimelineRuntime` 与测试），JSON 里也没有对应的 `kind`；后者零注册零调用。`openspec/specs/combat-routine-strategy-control/` 一并撤掉。

### 补上发布门禁的洞

现状：仓库里**一份真实时间轴 JSON 都没有**，`--bard-smoke` 里那个叫 `SettingsHotkeyTimeline` 的场景是直接调 `ApplyMutation`/`Dispatch`（配置目录没 JSON → `ResolveActiveTimeline` 返回 null），基准里也没有任何时间轴档。**整条时间轴生产路径零覆盖，门禁挡不住任何时间轴回归。**

补法：Tests 加一段端到端（真磁盘 JSON → 真 `EncounterTimelineLoader` → 真解释器 → 经 `CombatRoutineService` 派发给 Demo rotation，断言设置与 plan 真的落了）；模拟器往配置目录塞一份最小时间轴让冒烟真的走那条链；基准加一档。

### 行为不变的部分

条件的求值语义（三值、`Unknown` 永远不等于 `False`）、动作的五类与加载期引用校验、`DrainDispatched` 之后那段派发逻辑（`CombatRoutineService.RunFrame` 一个字没改）、容量有界的总原则、文件放哪与怎么挑候选——全部不变。

**可感知的变化**：`schemaVersion` 必须是 3；旧轴需要按上表重写。暂停语义与旧版一致（暂停不重放）。

## 非目标

- **编辑器**：游戏内或独立进程都不做。这次只负责把地基铺平——稳定的 `kind`、明确的 schemaVersion、可读的加载期诊断。
- **副本机制类事件源**：MapEffect / EnvControl / 技能点名标记 / NPC 台词 / ActorControl / ActionEffect 战果。验证过 Dalamud 对这批**零公开 API**（`Dalamud.xml` 全量搜索 0 命中），必须开本仓第一个 hook，牵动宿主服务袋、根 `AGENTS.md` 的 hook 规则例外、`MemApi/AGENTS.md` 的事件合成约定修订、以及 `AttemptLedger` 的 `External:` 诊断泄压。单开一个 change，先做 spike。
- **聊天日志与 Tether 观测**：原计划随本次搭进，实做时判定都不便宜——聊天要新增 `CombatEventKind` 成员并让 `AttemptLedger.Correlate` 按 kind 过滤（否则非动作事件会刷爆 128 条诊断），还要处理共享服务订阅的 ALC 回收；Tether 需要真机验 `VfxContainer.Tethers` 的字段偏移与有效性。两项都降级到下一个 change。
- **时间轴变量的跨会话持久化**：变量随 run 复位，`TimelineVariableStore` 删除。
- **作者侧脚本 / 动态编译**：既有 spec 已禁。
