# 设计：模拟器技能表、等级与前提

## 现状（逐条附出处）

| 事实 | 出处 |
|---|---|
| 规格表是"场景的初值"，由场景声明 | `BardScenarioController.cs:151-152`、`SimulatedActionSpec.cs:94-97` |
| `IsUnlocked` == "在表里" | `SimulatedCombatWorld.cs:563` |
| `IsLevelEnough` == "在表里"，注释写明了当时的取舍 | `SimulatedCombatWorld.cs:565-567` |
| 帧上的 `IsUnlocked` 恒 `true` | `SimulatedCombatWorld.cs:1172` |
| 替换是**无条件**的一步边，`Declare` 时建好 | `SimulatedCombatWorld.cs:405-406`、`SimulatedActionSpec.cs:38-41` |
| 解析沿替换链走到底，与等级无关 | `SimulatedCombatWorld.cs:1012-1035` |
| `IsReady` 已经是"复唱 + 动画锁 + 读条 + 资源"的合取 | `SimulatedCombatWorld.cs:581-586` |
| 真机的 `IsUnlocked` 是 `GetActionStatus(...) != 559`（559 = 没学会） | `src/AEAssist4/Framework/MemApi/MemApiAction.cs:46-49` |
| 真机的 `IsReady` 是 `GetActionStatus(...) == 0`，一个把冷却/资源/动画锁/目标合法性全算进去的 catch-all | `MemApiAction.cs:50-55` |
| 玩家等级是世界的既有字段，默认 90 | `SimulatedCombatWorld.cs:1376` |
| `PlanSequence` 对 `IsUnlocked == false` 走 `Skip`/`Abort` | `src/AEAssist.ACR.Demo/Kit/PlanSequence.cs:85-86` |
| 帧查询对"未解锁"报的是 `Locked`、对"不在表里"报的是 `NotDeclared` | `FrameQuery.cs:214-220` |

**结论**：等级这条**不需要新契约字段**——真机的 `IsUnlocked`/`IsReady` 本来就是这两个含义，模拟器只是把它们算对。前提同理：它属于 `IsReady` 那个 catch-all 的语义范围。

---

## 一、分界：表是**环境持有的数据**，世界照着表回答

这是本设计要先立的原则，其余都是推论。

- **世界的代码**：认识"等级""前提""替换边"这三种判定，不认识"诗人"。它不知道 `Raging Strikes` 是什么，只知道"表里这条要求 50 级、要求某个量谱条件"。
- **技能表**：按 `ActionId` 查的一堆条目。它是**内容**，等价于真机上的 Lumina `Action` 表——`SimulatedActionSpec.cs:13-18` 已经把它这么定性过（"这些值等价于真实环境里 Lumina 的 Action 表"）。

**名与实**：`SimulatedActionSpec` 这个类型名**不改**（"一条动作的规格"仍然准确，改名会连带动 `BardScenarioController`、测试与一堆文档注释，收益不抵）。改的是**谁拥有它**：从"场景声明的输入表"变成"环境持有的技能表"。各处注释里"场景声明进来的规格表"这个说法要跟着更新——**这是本变更最容易漏的一处**。

---

## 二、技能表的字段

在 `SimulatedActionSpec`（`SimulatedActionSpec.cs:23-56`）上增加三组字段，都放在既有字段之后：

| 字段 | 含义 | 缺省 |
|---|---|---|
| `Level` | 学会该动作所需等级 | 1（等于"任何等级都能用"，与今天的语义一致） |
| `ReplacementMinLevel` | 上面那条替换边生效的最低等级 | 0 = 无条件（**现有那条无条件替换的语义原样保留**） |
| `Preconditions` | 可用性前提列表，可为 null | null = 无前提 |

**为什么把等级门挂在既有的替换边上，而不是另立一套升级边**：`ResolveActionId`（`SimulatedCombatWorld.cs:1012-1035`）今天已经在走"沿链解析到底"这件事，链的走法、防环、查表都写好了。加一个"这条边在当前等级下生效吗"的门，比再引入一套并行的边、并让解析在两套之间定序，代价小得多，也不会出现"两条边指向不同形态"的歧义。

三种工厂 `Gcd()` / `Ogcd()` / `Item()`（`SimulatedActionSpec.cs:58-92`）**签名不动**——声明处用 `with { }` 拼，与 `castMs` / `animationLockMs` 的既定做法一致（`:66-69` 写明了这条理由）。

### 前提的条件词汇

新增一个独立、可复用的声明类型（后继变更要复用它表达"某效果只在某条件下生效"）：

```
SimulatedSkillCondition          // 一条条件：世界自身可判定的事实
  SongActive                     // 有活动歌
  ActiveSongIs(song)             // 活动歌是某一首
  OwnsStatus(statusId)           // 自己身上有某个状态（施加者是自己）
  GaugeAtLeast(field, value)     // 某个量谱读数不低于阈值
```

**词汇只列现在用得到的**（与 `JobGaugePayload` 那种"一职业一类型"的封闭做法同一个取向）；别的职业要什么，等它的场景来的时候再加一行。

判定放世界的一个纯函数里，`TryUseAction` 与 `IsReady` 共用同一份，**不允许两处各判一遍**（两处判定 = 两个可能不同的答案，正是本仓库反复在防的那一类）。

---

## 三、等级：唯一输入落在 `IsUnlocked`

### 等级从哪来

**一处**：`world.Player.Level`。不新增平行的等级字段。

覆盖方式：`--level=N` 命令行参数（`test/AEAssist4.Simulator/Program.cs:8-18` 的参数解析处），传进 `SimulatorWindow`，再交给 `BardScenarioController`。

**必须在每次 `Reset()` 之后重新施加**：`Reset()` 把玩家打回 `SimulatedPlayer.Default`（`SimulatedCombatWorld.cs:1376`，90 级），所以控制器要持有这个覆盖值，在 `ApplyScenarioToWorld`（`BardScenarioController.cs:94-143`）里发一次。漏了这一处，`--level=50` 会在切场景之后悄悄变回 90——**且不报错**，只是行为回到另一个分支。

### 落在哪

`IsUnlocked` 与 `IsLevelEnough` 都改成：

```
在技能表里 && _player.Level >= spec.Level
```

`ReadActionEntry`（`SimulatedCombatWorld.cs:1171-1172`）的 `IsUnlocked: true` 换成这个结果。

**"等级不够"与"不在表里"必须是两个答案**：

| 情形 | `Availability` | `IsUnlocked` | `ActionBlockedBy` |
|---|---|---|---|
| 不在技能表里 | `Unavailable` | null | `NotDeclared` |
| 在表里、等级不够 | `Available` | `false` | `Locked` |
| 在表里、等级够 | `Available` | `true` | 其余判定照常 |

这三行是本节的可验收产物，要写成测试钉住。

### 为什么把等级折进 `IsReady` 而不另设门

真机的 `IsReady` 是 `GetActionStatus == 0` 的 catch-all，它**本来就包含"没学会"**（`MemApiAction.cs:50-55`）。模拟器不折进去，就会出现"`IsUnlocked` 说没学会、`IsReady` 说能放"这种在真机上不可能的组合。

---

## 四、替换按等级解析

`ResolveActionId`（`SimulatedCombatWorld.cs:1012-1035`）在走每一条边之前加一句判定：`ReplacementMinLevel == 0 || _player.Level >= ReplacementMinLevel`。

于是：

- **低等级形态**（例：`heavy-shot 97`）声明"等级 ≥ 76 时解析成 `burst-shot 16495`"。90 级下解析成 16495，50 级下停在 97。**两边的技能表里都有各自的条目**——97 的等级低，16495 的等级是 76。
- **升级形态尚未学会**：玩家 50 级、ACR 却直接提交 16495 → 表里有这条、`Level = 76` → `IsUnlocked = false` → `Locked`。这正是"防止 ACR 出错"要给出的那个答案。

**既有那条无条件替换保持原样**（`ReplacementMinLevel = 0`）：`Demo2` 的 `97 → 16495` 用 `CanonicalId` 声明过（`SimulatedActionSpec.cs:120-122`），它今天在 90 级下解析成 16495；改完之后仍然如此（要么那条边改成带等级门，要么留作无条件——**由实现在表内容里二选一，并写清选了哪个**）。

---

## 五、前提门控

判定点**一处**，被两处调用：

- `IsReady`（`SimulatedCombatWorld.cs:581-586`）的合取末尾加一条前提判定 → 帧上的 `IsUsable` 跟着为假 → ACR 的 `ActionReady` 为假 → 规则跳过。这是"ACR 该跳过"的那条路，不需要 ACR 改一行。
- `TryUseAction` 的校验段（`:654-673`）在通用的 `IsReady` **之前**显式判一次等级与前提，好让 `LastFailureReason` 能说出是哪一条不满足。**这一条是本设计的可读性要求**：只靠 `IsReady` 返回 false，拒绝原因会是笼统的"不就绪"，推演跑红时没人能立刻看出是前提挡的。

### 一条必须写进文档的风险

**加前提会让模拟器变严，而变严会产生"看起来像产品 bug 的红"。**

今天 ACR 认为该发的动作，在加了前提之后可能被模拟器拒。这不是模拟器错了——**它是在报告一条 ACR 的假设**。但三种原因会长得一样（拒绝、动作打不出去、面板那一行），所以：

- 声明前提时，**逐条对着 ACR 自己的门核**：ACR 已经判过的（例：`GcdResourceRules` 自己判 `SoulVoice >= 阈值`）声明上去是冗余但安全的；ACR 没判的，声明上去**可能当场让某个场景变红**，那是一个发现，不是回归。
- 失败原因必须指名是哪一条前提（见上），否则没法区分"前提挡的"与"复唱没走完"。
- **凡是在实现过程中发现"某个前提让既有场景变红"，记下来**，在 tasks 里单列一节处理，不要为了让测试继续绿而把前提删掉。

---

## 六、场景：改状态，不改表

**技能表只有一份，场景不能局部覆盖它。** "让某个技能在某个场景里打不出来"不再是一种表达方式——要验那条分支就去改技能表（一次代码改动），不再有每个场景各留一个口子的做法。**"场景声明什么就有什么"这个调试手法正式退场**，文档里要写明，取而代之的是面板报出的技能 id 与失败原因。

保留的探针不变：`ActionBlockedBy` 报 `NotDeclared` 仍然只在"技能表里没有"时出现，与"等级不够"报的 `Locked` 不同。

**场景改的始终是状态。** 而它今天能铺的状态不够用——从开局跑，或者只铺玩家/实体/队伍/状态/量谱/遭遇，**唯独铺不了一个"正在复唱中"的动作**。于是"跑完开场爆发之后想调试循环"这件事只能靠先真跑一遍起手序列。

所以本变更给世界补一个 setup 面（只在 setup 阶段可用，与 `DeclareRange` 同一时机与同一条理由）：

- 让某个**已声明**的动作处于复唱中，并指定已过去的量；
- 让某个道具处于复唱中，并指定已过去的量。

其余（玩家、实体、队伍、状态、量谱、遭遇）今天的 `Set*` 已经够用，不新增。

### 为什么"复唱已过去量"要显式给

只给"让它进复唱"不够：起手序列打完的瞬间与打完 20 秒之后是两个不同的环境，而两者在"哪些技能就绪"上是相反的答案。"已过去量"就是区分它们的唯一那个数。

### 铺的是状态，不是历史

**场景不伪造事件流。** 铺完之后世界不会声称"某个动作曾经被提交过"——那等于替 ACR 记住它没经历过的事。

**这会造成一处可预期的差异，如实记档**：ACR 的去抖规则（`FrameQuery.RecentlyUsedAction`，`FrameQuery.cs:123` 读 `ExecutionHistory`）在铺出来的环境里读不到那段历史。影响面是有限的——真正的 gate 是复唱（已经铺了），去抖只是兜底。**典型差异**：`OgcdBurstRules` 的吃药去抖（30 秒，`OgcdBurstRules.cs:24`）在铺出来的环境里不起作用；如果场景把药铺上了复唱，这一处也不会有实际差异（药走 `_itemRecasts`，不受 `RecentlyUsedAction` 管辖）。

**如果验证下来这条差异真的碍事**，补的方向是给世界一条"记录某动作在某时刻被用过"的 setup，**但那是一个独立的决定**——它把"铺状态"扩到"铺历史"，性质变了，不该顺手加。

## 七、场景与测试的连带改动

| 要改什么 | 为什么 |
|---|---|
| `BardScenarioController.SpecsFor` 退场（`BardScenarioController.cs:151-152`） | 规格不再由场景声明 |
| 新增"开场爆发之后"场景 | 第六节那个 setup 面的第一个（也是最有用）的用例 |
| `SimulatorBardScenarioTests` 里钉住场景枚举顺序与数量的断言（`:16-32`） | 加了一个场景，枚举变了 |
| `SimulatorBardScenarioTests` 里"`Demo2` 只声明 heavy-shot"那条断言 | 它钉的是旧模型；新模型下要改钉"`Demo2` 的场景里只有 heavy-shot 那条规则会出手"之类的等价事实 |
| `docs/combat-routine-simulator-fixtures.md:9-26` 那两节 | **仓库里唯一详述"场景 = 世界 setup + 动作规格声明"的地方**，要按新职责重写：场景只剩 setup，规格归技能表；"未声明即不可用"那段的精神保留、说法换掉；并新增"铺中间态"一节 |
| `SimulatedActionSpec.cs:94-97`、`SimulatedCombatWorld.cs:565-566` 等注释 | 定性变了：从"场景声明的输入表"到"环境持有的技能表" |

---

## 八、等级与替换的数值从哪来

模拟环境里没有 Lumina `Action` 表（那是物理墙），所以等级与替换关系**只能人工写进技能表**。这与 `SimulatedActionSpec.cs:110-113` 就 oGCD 复唱时长记的那笔账是同一类问题，但**判据更弱**——复唱那条可以自辩"只影响会不会第二次就绪，不影响任何规则的正确性"，等级不能：等级错了，"某个等级下哪些技能可学会"就错了。

本变更的解法：**数值经 web 查证后人工填充**，并按来源分档标注。完整的数据表放在实现计划里（那是唯一需要逐字使用它的地方），设计文档只记**方法与分档**。

### 分档

| 档 | 含义 | 处理 |
|---|---|---|
| **多源一致** | 两个以上独立来源给出同一个值 | 直接用 |
| **单源** | 只有一个来源 | 用，注释里标"单源" |
| **约定** | 没有查到，或来源互相矛盾 | 用一组能让门开合的值，注释里标"约定"并写明理由 |

### 查证到的关键事实（多源一致）

- **学会等级**：整套诗人动作的等级表已查全（1 级 Heavy Shot 到 100 级 Radiant Encore）。
- **等级替换链**（trait 驱动，非 proc）：`97 heavy-shot → 16495 burst-shot @ 76`（Heavy Shot Mastery）、`100 venomous-bite → 7406 caustic-bite @ 64` 与 `113 windbite → 7407 stormbite @ 64`（Bite Mastery）、`36974 wide-volley → 16494 shadowbite @ 72`（Wide Volley Mastery）、`106 quick-nock → 25783 ladonsbite @ 82`（Quick Nock Mastery）、`110 bloodletter → 36975 heartbreak-shot @ 92`（Bloodletter Mastery）。
- **`117 rain-of-death` 不在替换链上**：92 级只升级 Bloodletter，Rain of Death 一直是它自己（`Enhanced Bloodletter` 只加充能层数）。
- **真机的复唱与持续时间**已查到（Raging Strikes 120s/20s、Battle Voice 120s/20s、Barrage 120s、Empyreal Arrow 15s、Bloodletter 与 Rain of Death 15s、Sidewinder 60s、Troubadour 90s、Warden's Paean 45s、Radiant Finale 110s，`Resonant Arrow Ready` 与 `Radiant Encore Ready` 各 30s）。
- **歌时长是 45 秒**（不是 30）：歌的 proc 在剩余 3 秒内不再触发，所以"唱 42 秒再换"是这条时长的推论，不是时长本身。
- **DoT 时长 30 秒**（Caustic Bite / Stormbite，3 秒一跳）。
- **灵声的获取口径**：`Soul Voice` 上限 100，**每次获得一层 Repertoire 时 +5**——不是"每个武器技能 +5"。这一条推翻了本设计的初稿假设，也是为什么累积规则要写成"歌生效 → 每 GCD 获诗心"与"获诗心 → 加灵声"两条。
- **Apex Arrow** 的最低消耗是 20（不是 50），且**消耗整个量**；灵声 ≥ 80 时授予 `Blast Arrow Ready`。

### 残留不确定（按"单源/约定"处分，写进计划的数据表注释）

- `Blast Arrow Ready` 的持续时间：未查到 → **约定**。
- `Nature's Minne` 的复唱：来源矛盾（90s / 45s）→ 取其一并标**矛盾**。
- 职能技能（Second Wind / Arm's Length / Head Graze / Foot Graze / Leg Graze / Peloton）的复唱：未查 → **约定**。
- 真机上的歌序（WM 42s → MB 42s → AP 33s）是**推演出来的换歌时机**，与世界的"歌时长 45s"是两回事；世界只实现后者。

### 一条硬约束

**不从 `AEAssist.ACR.Demo/Bard/BardActions.cs` 反推等级或数值**。那份 catalog 只声明 id/种类/目标兼容性/`RequiresReplacementResolution`，**没有等级、复唱、时长**（`Contracts` 的既定边界，约定 20）。它唯一的用处是**校验动作集合**——凡是排查到的动作，都应在 `Entries` 里找得到对应条目；找不到就是本设计或那份 catalog 有一处错了。

### 验收口径

1. **100 级下整套 catalog 必须全部解锁**——"跑满级 ACR"这条主用例的硬要求，可验（一条测试：把等级设成 catalog 支持的最高档，逐条断言每个条目都可用）。
2. **每条替换链在门的两侧各有一条断言**：低于门停在原形态、达到门解析成升级形态。
3. 低等级的分界值来自上面那张表，**不再有"全部按约定"的情况**；残留的约定项在数据表注释里逐条点名。

---

## 九、不做什么（与 Non-goals 对应，这里给理由）

- **量谱效果**：技能表里留位置，不填。它是后继变更的事，且需要条件效果词汇——本变更先把条件词汇立起来给它复用。
- **等级同步**：`EncounterSnapshot.SyncedLevel` 的现有取值与理由（`SimulatedCombatWorld.cs:1333-1334`）不动。那是"副本把玩家压到某等级"，与"玩家的自然等级"是两件事，混在一起会让"为什么这个技能不可用"有两个来源。
- **按等级改效果**（例：某技能低等级下威力低）：没有量谱/伤害模型，没有承载物。
- **改 Contracts**：不需要（见"现状"表的最后两行）。若实现中发现某条判定必须要有新的契约字段，**停下重新评估**，不要在模拟器里绕。
