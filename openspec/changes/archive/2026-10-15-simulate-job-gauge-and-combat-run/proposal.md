# 让模拟世界的量谱随战斗演化，并跑满 120 秒诗人循环

## Why

**世界会走时间了，动作也有后果了，但量谱仍然是死的。**

`establish-simulated-combat-world` 与 `simulate-action-consequences` 之后，世界能推进虚拟时间，提交动作会让复唱起转、动画锁置位、状态挂上又到期。但**量谱只有 `SetGauge` 一个写入口**（`test/AEAssist4.Simulation/SimulatedCombatWorld.cs:330`），**没有任何动作会改它，时间也不推它**——它从 `Reset()` 到推演结束一直是那份 fixture（`:1329` `DefaultGauge`）。

这决定了两件事今天验证不了：

1. **生产诗人的量谱分支永远走同一个方向。** 循环里 `JobGauge?.Bard` 被读的字段有四个：`SoulVoice`（`GcdResourceRules` 的 Apex Arrow 阈值）、`Repertoire`（`OgcdResourceRules` 的 Pitch Perfect 条件）、`ActiveSong`（`BardTriggerTable` 的无歌恢复、`OgcdSongRules` 的歌序推进、`OgcdResourceRules` 的 WM 判定）、`SongRemainingMs`（`OgcdSongRules` 的推进时机）。量谱恒定 → 这四个判断的**取值恒定** → "该换歌了""够灵声了""该唱 Pitch Perfect 了"这些分支在模拟器里要么永远成立要么永远不成立。
2. **爆发窗口的四条规则永远不参与求解。** `OgcdBurstRules`（`src/AEAssist.ACR.Demo/Bard/Resolvers/OgcdBurstRules.cs:32-36`）里 Raging Strikes 是使能技、其余三条声明 `BurstTier.Big`，而档位由 `BardBurst.Tier(frame)` 从 **`HasOwnedStatus(RagingStrikesStatus)`** 推出来。可 `SimulatedActionSpecs.BardDefaults`（`test/AEAssist4.Simulation/SimulatedActionSpec.cs:123-167`）里 **40 条技能的 `AppliedStatusId` 全是 0**——**今天没有任何动作会挂任何状态**。于是使能状态永远不存在、窗口永远不开、那三条规则永远不跑。同一件事也砸在 DoT 上：`GcdDotRules` 读到"DoT 不在"，会按"维持"逻辑反复重打。

**而现有验证手段到不了这里。** `--bard-smoke` 每个场景只切一次、推一格（那时在 `test/AEAssist4.Simulator/SimulatorWindow.cs:298-309`，落地后在 `:314-323`），文档自己写着：**"跑不出推进几十个 GCD 周期那种序列"**。也就是说，上面两条今天既没有测试覆盖，也没有一次连续推演能证明它。

**为什么现在做。** 上一阶段把"动作有后果"这条规则立起来了；把量谱接进同一个模型，是把模拟从"能跑通、画得出"推到"战斗流程可以完全模拟"之间最短的一段。做完之后，"模拟器里跑一个持续 120 秒的 ACR"才有意义——在那之前，跑 120 秒和跑 1 秒的区别只是同一个分支被重复了 48 遍。

## What Changes

> **前置**：本变更依赖 `2026-10-15-simulator-skill-table-and-levels`。那个变更把"技能是什么"从场景声明升格成**模拟环境持有的一份按 id 查的技能表**，并立起了一份可复用的**条件词汇**（`SimulatedSkillCondition`）。本变更的"效果"是那张表的一列，"效果的条件"复用那份词汇。

**A. 量谱按虚拟时间演化**

`Advance` 增加一步：歌的剩余时间递减，归零则歌结束（活动歌回到"无"、诗心清零）。与既有的 `AdvanceStatuses` 同一个形状：一条纯函数，读时不补算。（`AdvanceStatuses` 那时在 `SimulatedCombatWorld.cs:932`，落地后在 `:1377`；`AdvanceGauge` 在 `:1402`。）

**B. 技能表按声明改变量谱，效果可带条件**

技能表里的一条 SHALL 能声明量谱效果：设置活动歌与其时长、增减灵声、增减诗心。效果 SHALL 能带一个条件（复用前置变更立起的条件词汇），**条件不成立时该效果不发生**——这是"对 buff 的依赖、联动"落到效果上的那一半。

成功提交时施加，**失败的提交一个字段都不改**（与既有口径一致）。取值一律钳在契约允许的范围内——量谱载荷是闭值，越界会被发布器判为不可用（`openspec/specs/combat-routine-job-gauges/spec.md` 的"Soul Voice is out of range"一条），世界不该产出会被自己拒绝的值。

**C. 量谱累积规则由环境声明，并受生效条件门控**

真机上"歌生效期间每打一个武器技能攒灵声"是一条**规则**，不是某个技能的属性。环境 SHALL 能声明这类规则：**在某个条件下、每提交一个某类动作，量谱某项按声明的量累积**。数值来自声明（`SHALL NOT` 在世界的代码里写死成某个职业的常量），条件由声明给出（本变更用的是"活动歌非空"）。

**D. 诗人技能效果声明（状态施加需要一次小升级）**

给技能表里诗人那 40 条补齐"它到底干什么"：自身 buff（Raging Strikes / Battle Voice / Barrage / Straight Shot / Apex Arrow）、目标 DoT（Caustic Bite / Stormbite / Iron Jaws）、三首歌的量谱效果、Apex Arrow 的灵声消耗。自身状态的**施加链路**今天就是通的（`ActionTarget.Self` → `ActionTargetResolver.Resolve` 取 `frame.Player.ObjectId`（`src/AEAssist4/Modules/CombatRoutine/Targeting/ActionTargetResolver.cs:20-22`）→ 世界 `ApplyStatus` 挂到玩家身上、`SourceObjectId` 是自己 → `FrameQuery.HasOwnedStatus` 扫的就是这一条），但**声明的形状不够用**：单值的 `AppliedStatusId` 表达不了 Iron Jaws 一次刷新两条 DoT（`GcdDotRules.IronJawsRefreshDue` 要求两条同时在身，`src/AEAssist.ACR.Demo/Bard/Resolvers/GcdDotRules.cs:33-36`），也表达不了 Blast Arrow Ready 只在灵声足够时才授予。所以状态施加升成**可多条、每条可带条件的列表**，条件复用同一份条件词汇——与量谱效果的条件是同一个机制、同一处判定。

**E. 120 秒连续推演与无人值守断言**

新增一条 `--combat-run`：选中生产诗人、铺场景、循环"推进虚拟时间 + 触发一帧生产管线"直到跑满 120 秒**模拟时间**（与渲染帧数无关，实机数秒），然后断一组不变量、用退出码判定。断言分两类：**结构**（GCD lane 与 oGCD lane 都出过手、歌切换过、灵声到过阈值、诗心到过非零）——防"世界退化"；**精确计数**（动作提交数、GCD 周期数）——钉住回归基线。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `combat-simulation-dynamics`：新增四条要求——量谱随虚拟时间演化、动作按声明改变量谱、量谱累积规则由环境声明并受生效条件门控、状态施加可多条且可带条件。

## Non-goals

- **不做伤害与血量。** 生产诗人循环**没有任何规则读目标 HP**（已逐条核对：`GcdDotRules` / `GcdResourceRules` / `GcdFillerRules` / `Ogcd*Rules` / `BardBurst` / `BardReserve` 都没读）。做 DoT 跳伤、目标掉血、目标死亡是给世界加戏，不改循环行为。
- **不做 AoE 多目标命中。** 一个动作命中一个目标的模型不变。
- **不做移动。** 世界没有移动规则，Contracts 也没有移动 API。
- **不做其他职业的量谱。** 效果词汇只落诗人现在用到的那几项；别的职业要什么，等它的场景来的时候再加一行。
- **不改生产 ACR 代码，也不改 Contracts。** 本变更只动模拟世界、模拟器与文档。若推演暴露出循环自身的问题（例如某条规则在真机上也走不到），记下来单独开变更——"为了让 120 秒跑绿"不是改生产代码的理由。
- **不把诗人规则写进世界的代码。** 条件是声明的，数值是声明的（见"What Changes" C）。

## Impact

- **模拟世界**（`test/AEAssist4.Simulation/`）：`SimulatedCombatWorld` 加量谱演化与效果施加；`SimulatedActionSpec` 加效果声明位，状态施加从四个单值 `AppliedStatus*` 字段升成可带条件的 `SimulatedAppliedStatus` 列表；新增量谱效果与累积规则两个声明类型。
- **模拟器**（`test/AEAssist4.Simulator/`）：新增 `--combat-run` 的参数解析、驱动器与断言。量谱初值经世界既有的 `SetGauge` 铺放——口子已在（PostOpener 场景已在用，`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:198-199`），无需新增。
- **测试**（`test/AEAssist4.CombatRoutine.Tests/`）：量谱效果、量谱演化、累积规则门控的单测；`SimulatorEnvironmentTests` 的三张表**不应**受影响（本变更不碰环境面）。
- **文档**：`docs/combat-routine-simulator-fixtures.md`（新增命令与它验证/验证不到什么）、`docs/combat-routine-release-baseline.md`（发布门禁命令）、`test/AEAssist4.Simulation/AGENTS.md`、`test/AEAssist4.Simulator/AGENTS.md`、`DalamudMock/AGENTS.md`。
- **不受影响**：线上路径一行不改；真实适配器、`ServiceRegistrar`、帧与量谱契约、`SimulatedEnvironment` 的三张表都不动。

## Roadmap

1. `establish-simulated-combat-world`（阶段 0，已完成）：世界与虚拟时钟。
2. `simulate-action-consequences`（阶段 1，已完成）：动作产生后果。
3. `simulate-dalamud-game-objects`（阶段 2，已完成）：世界支撑的 Dalamud 对象层 + 环境面清单。
4. `2026-10-15-simulator-skill-table-and-levels`（阶段 3，**本变更的前置**）：技能表按 id 持有 + 等级 + 等级替换 + 可用性前提 + 条件词汇。
5. **本变更**（阶段 4）：量谱效果（可带条件）与量谱演化、累积规则、120 秒连续推演与无人值守断言。
6. 后续候选：录制与回放；其他职业的技能表与效果词汇。
