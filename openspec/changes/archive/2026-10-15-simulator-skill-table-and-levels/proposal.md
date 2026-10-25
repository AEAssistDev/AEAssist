# 让模拟器按技能 id 拥有技能表，并把等级变成真实输入

## Why

模拟环境里的"技能是什么样"今天是**场景声明的**（`BardScenarioController.SpecsFor`，`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:151-152`），表本体是 `SimulatedActionSpecs.BardDefaults`（`test/AEAssist4.Simulation/SimulatedActionSpec.cs:123-167`）。这套做法当时换来了一个很值钱的调试手法——"场景声明什么，模拟器里就有什么"（`docs/combat-routine-simulator-fixtures.md:20-26`）。但它同时定死了三件事，而这三件事都不真：

| 读数 | 今天 | 出处 |
|---|---|---|
| `IsLevelEnough` | == "这条被声明过" | `SimulatedCombatWorld.cs:567` |
| `IsUnlocked` | 恒 `true`（对已声明的动作） | `:563`、`:1172` |
| 等级替换 | 无条件，逐条手写 `CanonicalId` | `:405-406`、`SimulatedActionSpec.cs:38-41` |

旁边那段注释把当时的取舍写得很清楚：*"声明即代表'这个环境里等级满足'……本变更不为了造一条 false 分支就编一个等级出来"*（`SimulatedCombatWorld.cs:565-566`）。**当时是对的**——没有等级数据来源，编一个出来就是"假数据骗过规则"。现在不同了：等级是**世界本来就持有的一个字段**（`SimulatedPlayer.Level`，`:1376`），把它接进来不是编数据，是把一条既有事实接上。

**不接的代价有四条：**

1. **"还没学会"这条分支永远走不到。** 一个为 100 级写的 ACR，在模拟器里 50 级跑得一模一样——`IsUnlocked` 恒真，`PlanSequence`（`src/AEAssist.ACR.Demo/Kit/PlanSequence.cs:85-86`）里那段 `IsUnlocked == false → Skip/Abort` 从来没被执行过，而它是起手序列在低等级下唯一正确的走向。
2. **等级替换是假的。** 真机上 `GetAdjustedActionId` 按等级跳（`MemApiAction.cs`），模拟器里靠每条规格手写一步替换边，**且不带条件**。同一份 ACR 在两个环境里拿到的 `ResolvedId` 可能不同，而模拟器不会报错——它只是安静地给出另一个答案。
3. **规格散在每个场景里。** 加一个动作要改场景；漏一个的代价是"那个技能在模拟器里永远打不出来"。这条曾经是优点（漏声明当场可见），但它同样是"每加一个场景就抄一遍"的成本来源。
4. **没有"前提"这个概念。** Pitch Perfect 需要歌在身、Refulgent Arrow 需要 HawksEye、Apex Arrow 需要灵声——这些在真机上是游戏拒绝你的理由，在模拟器里一律放行。ACR 里凡是"我知道这时候不该有人按这个"的假设，在这里得不到任何验证。

**为什么现在做。** 这是"让模拟器跑出真机行为"这条路上最短的一段：把"技能是什么"从场景声明升格成**模拟环境持有的一份按 id 查的表**，并让等级与前提真正参与判定。做完之后，同一份 ACR 在多个等级下的行为才是可验证的——而不是"只有在恰好等于场景写死的那一档时才对"。

## What Changes

**A. 模拟器全局技能表**

模拟环境持有一份按 `ActionId` 查的职业技能表。每条 SHALL 能表达：固有属性（类别、复唱、充能、射程、资源消耗、读条、动画锁、复唱组）、**学会它的等级**、**等级替换关系**、**可用性前提**。

表由**环境**持有，不是由场景逐场景声明。场景声明的职责退到"它真正要覆盖的那几项"。

**B. 等级是世界的真实输入**

等级读世界的玩家记录（`SimulatedPlayer.Level`），命令行可以指定（`--level=N`，默认沿用世界的默认值）。`IsUnlocked` 与 `IsLevelEnough` SHALL 由"等级 ≥ 该技能的学会等级"算出来，SHALL NOT 再与"是否在表里"同义。

**C. 替换按等级解析**

`CheckActionChange` / 帧上的 `ResolvedId` SHALL 按等级解析到对应形态，不再依赖逐条手写的无条件替换边。低等级形态在高等级下解析成它的升级形态，反过来在高等级形态尚未学会时 SHALL 报"未学会"。

**D. 可用性前提**

技能表 SHALL 能声明可用性前提（例：某首歌在身、某个自身状态在身、灵声/诗心达到阈值）。前提不满足时 `IsUsable` SHALL 为假、提交 SHALL 被拒，且拒绝原因 SHALL 指出是哪一条前提。

**E. 条件词汇是共用件**

前提用的条件词汇 SHALL 是一份独立、可复用的声明（不是内联在前提判定里）。后继变更（量谱效果）要复用它表达"某效果只在某条件下生效"。

**F. 场景可以铺中间态，但不能改技能表**

技能表是环境的固定内容，**场景 SHALL NOT 局部覆盖它**——"某个技能在某个场景里打不出来"这个调试手法正式退场，取而代之的是面板报出的技能 id 与失败原因。

但场景 SHALL 能把世界直接铺成**战斗中途的某个状态**，而不是每次都从开局重放一遍：让已声明的动作处于复唱中（已过去 N 毫秒）、挂上若干状态、把量谱设成某个读数。**"开场爆发已经打完之后"**就是这类环境里最有用的一个——它让"起手序列之后循环怎么走"能被单独验证与调试，而不必先把起手序列跑一遍。

这一条的语义边界要写清楚：铺的是**状态**（复唱、状态、量谱、玩家、实体、队伍、遭遇），**不是历史**——场景不伪造"曾经发生过什么"的事件流。

**G. 场景与测试的连带改动**

场景侧不再声明规格；`SimulatorBardScenarioTests` 里钉住"`Demo2` 只声明 `heavy-shot`"的那条断言，以及各场景的 `SpecsFor`，SHALL 按新职责重写。新增一个"开场爆发之后"的场景要同步更新那个测试钉住的场景枚举（顺序与数量）。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `combat-simulation-dynamics`：动作规格的来源从"场景声明"改为"模拟环境持有的技能表"；新增三条要求——可用等级随玩家等级判定、等级替换按等级解析、可用性前提门控。

## Non-goals

- **不做量谱效果与量谱演化。** 那是后继变更（`2026-10-15-simulate-job-gauge-and-combat-run`）；本变更只把**技能表的形状**立起来，"效果"列留给它。
- **不做等级同步（level sync）。** `EncounterSnapshot.SyncedLevel` 今天的取值与理由（`SimulatedCombatWorld.cs:1333-1334`）不变——它是另一件事（副本把玩家压到某个等级），本变更只做"玩家的自然等级"。
- **不做伤害、血量、DoT 跳伤、AoE 多目标、移动。** 理由同后继变更：生产循环不读这些。
- **只填诗人的技能表。** 别的职业的表等它的场景来的时候再填；表结构要能容纳，但本变更不预先填。
- **不改生产代码与 Contracts 一行。** 等级落在 `IsUnlocked` 上正是真机的口径（`MemApiAction.cs:46-49` 的 `GetActionStatus(...) != 559`），前提折进 `IsReady` 也是真机口径（同文件 `:50-55` 的 catch-all），所以**不需要新的契约字段**——这条是本变更能不能成立的前提，若发现需要改 Contracts，停下重新评估。
- **不给场景"局部覆盖技能表"的口子。** 技能表是环境的固定内容；"让某个技能在某个场景里打不出来"不再是一种表达方式，调试靠面板报出的 id 与原因。场景能改的始终只有**世界状态**。
- **不伪造历史。** 场景铺中间态时铺的是状态，不注入"曾经发生过什么"的事件流——那会变成替 ACR 记它没经历过的事。它可能造成的差异（例：去抖类规则读不到那段历史）在 design 里记档，若要补，是一个独立的决定。
- **不删"未声明即不可用"这条探针。** 它换个说法继续存在："不在技能表里即不可用"，`ActionBlockedBy` 仍然报 `NotDeclared`，与"等级不够"报的 `Locked` 是两个不同的原因。

## Impact

- **模拟世界**（`test/AEAssist4.Simulation/`）：`SimulatedActionSpec` 扩大为"表的一条"并新增等级、替换、前提三类字段；世界按等级算 `IsUnlocked`/`IsLevelEnough`、按等级解析替换、按前提门控 `IsReady`；新增条件词汇类型；新增"把世界铺成中间态"的 setup 面（复唱、道具复唱；状态/量谱/玩家/实体/队伍/遭遇今天已有 `Set*`）。
- **模拟器**（`test/AEAssist4.Simulator/`）：`BardScenarioController` 的 `SpecsFor` 退场；`Program.cs` 新增 `--level=N` 解析并传进世界；新增"开场爆发之后"场景。
- **测试**（`test/AEAssist4.CombatRoutine.Tests/`）：等级与前提的单测、铺中间态的 setup 单测；`SimulatorBardScenarioTests` 的场景断言与场景枚举重写。
- **文档**：`docs/combat-routine-simulator-fixtures.md`（"场景声明什么就有什么"那段要按新职责重写——**这是本变更最容易漏的一处**，那段现在是仓库里唯一详述这个模型的地方）、`test/AEAssist4.Simulation/AGENTS.md`、`test/AEAssist4.Simulator/AGENTS.md`、`DalamudMock/AGENTS.md`。
- **不受影响**：线上路径；`SimulatorEnvironment` 的三张表（本变更不碰环境面）；帧、量谱、目标契约。

## Roadmap

1. `establish-simulated-combat-world` / `simulate-action-consequences` / `simulate-dalamud-game-objects`（已完成）：世界、动作后果、对象层与环境面。
2. **本变更（阶段 3）**：技能表按 id 持有 + 等级 + 替换 + 前提。
3. `2026-10-15-simulate-job-gauge-and-combat-run`（阶段 4）：量谱效果与演化、累积规则、120 秒连续推演与无人值守断言。**依赖本变更**——效果是技能表的一列，表形状由本变更定。
