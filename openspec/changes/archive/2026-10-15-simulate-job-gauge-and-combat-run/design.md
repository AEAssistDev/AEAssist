# 设计：量谱随战斗演化与 120 秒连续推演

## 现状（逐条附出处）

> **这一节记的是改动之前的事实**（2026-10-15 定稿时的实测），用来支撑下面的设计取舍。表里的行号是那时的值，
> 落地之后已移位——要按行号找代码请以当前文件为准；这一节的事实本身（"量谱只有 `SetGauge` 一个写入口"之类）
> 在本变更落地后都已经不成立了。
>
> 落地后的当前行号：`Advance` 在 `SimulatedCombatWorld.cs:124`（`AdvanceGauge` 在 `:1402`）、`TryUseAction` 在
> `:920`、`Reset` 在 `:202`、`DefaultGauge` 在 `:1821`、`SimulatedActionSpec` 在 `SimulatedActionSpec.cs:25`、
> `BardDefaults` 在 `:147`、`--bard-smoke` 的遍历在 `SimulatorWindow.cs:314-323`。

| 事实 | 出处 |
|---|---|
| 量谱只有 `SetGauge` 一个写入口，动作与时间都不碰它 | `test/AEAssist4.Simulation/SimulatedCombatWorld.cs:330` |
| 量谱初值是场景 fixture，`Reset()` 回到这一份 | `SimulatedCombatWorld.cs:1329`、`:189` |
| `Advance` 的演化步骤是固定的六步：时钟 → 复唱 → 动画锁 → 咏唱 → 状态 → 道具复唱 | `SimulatedCombatWorld.cs:116-125` |
| 动作规格是 `readonly record struct`，已有 4 个 `AppliedStatus*` 字段 | `test/AEAssist4.Simulation/SimulatedActionSpec.cs:23-56` |
| `BardDefaults` 40 条技能的 `AppliedStatusId` **全是 0** | `SimulatedActionSpec.cs:123-167` |
| 成功提交时的"效果"只有：进复唱、动画锁、咏唱、扣 MP、挂状态 | `SimulatedCombatWorld.cs:676-694` |
| `ActionTarget.Self` 解析成 `frame.Player.ObjectId`，无需改链路 | `src/AEAssist4/Modules/CombatRoutine/Targeting/ActionTargetResolver.cs:20-22` |
| 世界的玩家分支让"给自己上 buff"能通过 live 校验 | `SimulatedCombatWorld.cs:1254-1284` |
| 玩家 objectId = 1 = `PartyMemberObjectId`，且第 1 个实体就是它 | `SimulatedCombatWorld.cs:1376`、`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:118,229` |
| 爆发三条规则用 `OgcdSelf`（目标是自身），档位由 `BardBurst.Tier(frame)` 按"RagingStrikes 状态在身"推出（`OwnedStatusRemaining is not null`，即 `HasOwnedStatus` 的定义） | `src/AEAssist.ACR.Demo/Bard/Resolvers/OgcdBurstRules.cs:32-36`、`Resolvers/BardRule.cs:24`、`Bard/BardBurst.cs:52,56-66,112-113` |
| `--bard-smoke` 每场景只推一格 | `test/AEAssist4.Simulator/SimulatorWindow.cs:298-309` |
| 文档自陈"跑不出推进几十个 GCD 周期那种序列" | `docs/combat-routine-simulator-fixtures.md:85` |

**结论**：状态那半边的**施加链路**不需要新机制，但**声明形状**要升一次级（单值 `AppliedStatusId` 表达不了 Iron Jaws 一次刷两条 DoT、也表达不了 Blast Arrow Ready 的条件授予，见第五节）；量谱那半边才真的缺机制。

---

## 一、边界：世界知道"怎么改量谱"，不知道"哪个技能该改成什么"

这是本设计唯一需要先立的原则，其余都是它的推论。

量谱是**状态**，状态住在世界里（`openspec/specs/combat-simulation-world/spec.md` 的"唯一持有可变状态"一条）。所以"改量谱"这件事必须发生在世界内部——不能在场景或替身里改，否则同一批事实又有了第二个答案。

但"哪个技能设置哪首歌""歌生效时每 GCD 攒多少灵声"是**内容**，不是机制。按同一个 spec 的判据（"不随战斗变化的静态数据不进世界"的反面），内容由声明给出。

于是分界是：

- **世界的代码**：`ApplyGaugeEffect(effect)` —— 照着效果改量谱。它只认识"设置活动歌""按增量改灵声/诗心"这几种操作，不认识"诗人"。
- **声明**：那 40 条技能各带哪些效果、累积规则的条件与数值。

**这与 `AppliedStatus*` 字段今天的处境完全一致**——世界照着 `AppliedStatusId` 挂状态，它不知道"Raging Strikes 是个爆发 buff"，只知道"这个 id、这个时长、这几层"。

---

## 二、量谱效果：加在技能表条目上

> **前置**：技能表与其条目类型由 `2026-10-15-simulator-skill-table-and-levels` 定形。本节说的"技能表条目"就是那个变更里扩大后的 `SimulatedActionSpec`。

### 形状

技能表条目那时已有 4 个 `AppliedStatus*` 字段（`SimulatedActionSpec.cs:50-56`），"动作成功之后会怎样"本来就在这份表里。量谱效果是同一类事实，**放同一处**，不另开一张按 id 查的平行表——两处声明就是两个可能不同步的地方。（落地后那四个单值字段已被 `AppliedStatuses` 列表**换掉**，见第五节；效果那两列现在是 `AppliedStatuses` 与 `GaugeEffects`。）

新增一个声明类型：

```
SimulatedGaugeEffect          // 一次量谱变更
  SetSong(song, durationMs)   // 设置活动歌与时长（诗心归零、歌计时起转）
  AddSoulVoice(delta)         // 按增量改灵声，钳到契约范围
  AddRepertoire(delta)        // 按增量改诗心，钳到契约范围
  Condition                   // 可空：复用前置变更立起的条件词汇，不成立则本条效果不发生
```

条目增加一个 `IReadOnlyList<SimulatedGaugeEffect>? GaugeEffects` 字段，**默认为 null 表示"这个动作不改量谱"**——绝大多数动作如此，不给它们付一份空列表的分配。

### 为什么不改 `Gcd()` / `Ogcd()` 的工厂签名

`SimulatedActionSpec.cs:66-69` 已经写明了本仓的既定做法：**口子开给"提交之后世界会变"的那部分，其余靠 `with { }` 拼**。`castMs` / `animationLockMs` 就是照这条开的两个口子。效果声明同理——它是内容，声明处用 `with { }` 写更清楚（一眼看见"这条技能额外改了量谱"），工厂签名保持"固有属性"的语义。

### 施加点

`TryUseAction` 的成功路径（那时在 `SimulatedCombatWorld.cs:676-694`，落地后在 `:920` 起）末尾，紧挨着现有的 `AppliedStatusId` 施加。**失败路径一行不改**——现有的"校验全过才改状态"已经保证了失败时一个字段都不动，量谱效果只是复用这条保证。

量谱效果的施加顺序写进注释。**落地时这一步比原设计更细**：最终顺序是**量谱效果 → 状态（含容量预检）→ 累积规则**，且量谱效果与状态的**条件**读的是"本动作落下之前"那份量谱快照（`castGauge`），只有累积规则读当前量谱。原因是 Apex Arrow 的 Blast Arrow Ready 条件是"灵声 ≥ 80"而它自己会把灵声打掉（见第五节的 `AppliedStatuses` 那张表）——条件若读落下之后的量谱就永远不成立。逐条理由与代价写在实现处的注释与 SDD 账本的 R9/R13。

### 钳制

量谱载荷是闭值，发布器会把越界样本整个判为不可用（`openspec/specs/combat-routine-job-gauges/spec.md` 的"Soul Voice is out of range"一条）。**世界不该产出会被自己的发布器拒绝的值**，所以 `AddSoulVoice` / `AddRepertoire` 一律钳到契约允许的范围（`BardGauge` 的灵声与诗心各自的范围），不钳就等着帧整片不可用。

---

## 三、量谱演化：`Advance` 的第六步

`Advance`（那时在 `SimulatedCombatWorld.cs:116-125`，落地后在 `:124`）增加 `AdvanceGauge(deltaMs)`，插在 `AdvanceStatuses` 之后、`AdvanceItemRecasts` 之前——量谱成为第六步，道具复唱顺延为第七。

规则：

- 有活动歌时，`SongRemainingMs -= deltaMs`，钳到 0；
- 归零时歌结束：活动歌回到"无"、诗心归零。

**读时不补算**——与既有约定一致（`SimulatedCombatWorld.cs:17-20` 三条硬口径之一）。这样"未推进时量谱不动"是结构性成立的，不需要额外守护。

**不做的**：世界的量谱演化里**没有**"每 GCD 攒灵声"——那是第四节的累积规则，触发源是动作提交，不是时间。

---

## 四、累积规则：条件 + 触发类别 + 效果

真机上"歌生效期间每打一个武器技能攒灵声"是一条**规则**，不是某个技能的属性。所以不能塞进 `SimulatedActionSpec`。

新增一个声明类型：

```
SimulatedGaugeRule
  Condition     // 复用前置变更的条件词汇（本变更用到的是 SongActive）
  TriggerKind   // 哪一类动作触发（Gcd / Ogcd / Item，用既有的 SimulatedActionKind）
  Effect        // 复用第二节的 SimulatedGaugeEffect
```

世界持有 `DeclareGaugeRules(...)`（setup 阶段声明，与 `DeclareRange` 同一时机与同一条理由：运行中改声明是可复现性的敌人）。

施加点：`TryUseAction` 成功路径里，**在动作自己的 `GaugeEffects` 之后**。顺序有意义（先把这个技能自身的效果落定，再让规则按"当前有没有歌"累积），写进注释。

条件判定用**施加完本动作自身效果之后的量谱**——所以"唱了一首歌的那个 GCD"本身就能吃到累积（歌已经在生效）。这一条要写进注释，否则将来有人改顺序会得到"第一首歌的第一个 GCD 不攒"这种差一拍的怪行为。

数值全部来自声明。**世界代码里不出现"5 这个数"**：声明的增量与钳制上限都从 `SimulatedGaugeEffect` 带进来。

---

## 五、诗人技能效果（内容层）

给技能表里诗人那 40 条补上效果与状态（`SimulatedActionSpecs.BardDefaults`，那时在 `SimulatedActionSpec.cs:146-225`，落地后在 `:147` 起；两条累积规则另在 `SimulatedActionSpecs.BardGaugeRules`，`:271`）。注意分工：**前置变更补的是 `Level` / `ReplacementMinLevel` / `Preconditions`，本变更补的是状态与 `GaugeEffects`**——同一份表的两次填充，中间隔了一次 review。

### 状态施加的形状升级（先于内容的小机制）

单值的 `AppliedStatus*` 字段表达不了两条已查实的行为：**Iron Jaws 一次刷新两条 DoT**（`GcdDotRules.IronJawsRefreshDue` 要求两条同时在身，`src/AEAssist.ACR.Demo/Bard/Resolvers/GcdDotRules.cs:33-36`——单值字段只能刷一条，Iron Jaws 会被反复选中而 DoT 有一半时间不在），以及 **Blast Arrow Ready 只在灵声达到阈值时才授予**（真机口径）。所以状态施加升成**列表**，每条可带一个条件（复用与量谱效果、可用性前提同一份条件词汇与同一处判定）。表里今天没有任何条目用过那四个单值字段，是替换的最便宜时机。

按循环真正读到的门来分四组：

1. **自身 buff**（决策读 `HasOwnedStatus`）：Raging Strikes、Battle Voice、Barrage、Straight Shot（HawksEye）、Apex Arrow（Blast Arrow Ready）、以及爆发档位读到的两条 proc（Resonant Arrow Ready / Radiant Encore Ready）。爆发窗口靠这一组才能开。
2. **目标 DoT**（决策读 `OwnedStatusRemaining`）：Caustic Bite / Stormbite / Iron Jaws。缺这一组，DoT 维持规则会按"DoT 不在"反复重打。
3. **量谱**：三首歌 → `SetSong`（时长用查到的真机值 **45 秒**——来源是前置变更 `2026-10-15-simulator-skill-table-and-levels` design 第八节的查证记录（多源一致档）；生产侧同口径：`BardSongs.cs:53` `MaxSongLengthMs = 45_000`，换歌判据 `OgcdSongRules.cs:36` 按它算窗口）；Apex Arrow → `AddSoulVoice(-100)` 的消耗（真机上 Blast Arrow 不消耗灵声，不给它声明效果）。
4. **累积规则**：`SongActive + Gcd → AddSoulVoice(N)`、`SongActive + Gcd → AddRepertoire(N)`。

**数值的口径**：这一层不是从游戏数据抄的，抄不到（模拟环境里没有 Lumina 表——`SimulatedActionSpec.cs:110-113` 已经就 oGCD 复唱时长记过同一笔账）。判据与那里相同：**这个值只影响"同一次推演里它会不会第二次就绪/第二次攒满"，不影响任何规则的正确性**。所以给一组能让门开合的约定值，并把"它们是约定值"写进注释。

**状态时长**：**技能连击/自身 buff 的持续时间统一按 30 秒记**（用户定的口径：没查到具体数值的一律 30 秒）。查到的按查到值——`Resonant Arrow Ready` 与 `Radiant Encore Ready` 各 30 秒（与这条约定恰好同值）；两条 DoT（Caustic Bite / Stormbite）30 秒。`Blast Arrow Ready` 未查到 → 30 秒，注释里标「约定」。**这条统一口径只覆盖"查不到"的那部分**，不覆盖歌时长（45 秒）与已经查实的复唱。

**哪些技能挂哪个状态**要逐条对着 `AEAssist.ACR.Demo/Bard/BardActions.cs` 的状态常量表核，不要凭印象。

**关于 oGCD 的复唱**：`SimulatedActionSpec.Ogcd` 的默认是 60 秒的**约定值**（`SimulatedActionSpec.cs:114`），一度导致所有 oGCD 在一场 120 秒推演里只出手一两次。**前置变更已把主要 oGCD 换成查证到的真机复唱与充能**（Raging Strikes / Battle Voice / Barrage 120s、Empyreal Arrow 15s、Bloodletter 15s 三层充能、Sidewinder 60s 等，见前置变更 design 第八节）。本变更直接受益：oGCD lane 在 120 秒里按真实节奏轮转，第 6 节的计数类断言才有意义。

---

## 六、120 秒连续推演

### 入口

`--combat-run`，与 `--bard-smoke` / `--combat-smoke` 同级的第三个模式。`Program.cs:8-18` 的参数解析处加一项，并**加进现有的互斥守卫**（`Program.cs:10-13`）：三种模式都驱动同一个 rotation，同帧交错会跑出一条看着像产品 bug 的红。

驱动实现放 `test/AEAssist4.Simulator/CombatRunCheck.cs`，与 `CombatSmokeCheck.cs` 并列、同一形状（每帧被调一次、返回 true 表示收工）。

### 时长是**模拟时间**

世界的虚拟钟与渲染帧数解耦（`openspec/specs/combat-simulation-world/spec.md` 的"模拟时间由虚拟时钟推进"一条），所以 120 秒是 120_000 毫秒**模拟时间**，推完即收工，实机耗时以秒计。

步长取 100ms（与 `BardScenarioController.DefaultAdvanceMs` 一致）：1200 步。**步长不取更大**——GCD 是 2500ms、插槽窗口在亚秒级，步长粗过窗口粒度会让 weaving 判定失真；**也不取更小**——那是在为一个不存在的精度付 10 倍的机时。

每一步：`world.Advance(dt)` → `MockFramework.TriggerFrame()`（推一帧生产管线）。两件事都必须做：前者让世界演化，后者让循环真的被求值一次。

### 场景

用一个自己的 setup，不用现成场景：**量谱初值取"无歌、灵声 0、诗心 0"**（不是 `DefaultGauge` 那份），这样无歌恢复的触发规则（`BardTriggerTable`）会起手，歌循环从零走起；实体/队伍/遭遇沿用 `SingleTarget` 的形状（一个友好 = 玩家自己、一个可打的靶、在战斗中）。

动作规格声明整套诗人默认集 + 累积规则。

### 断言

分两类，都要：

**结构类**（防"世界退化"——这是本变更真正的探针，和当初"未声明即不可用"要防的是同一类问题）：

1. 跑满 120_000ms 虚拟时间，无未捕获异常；
2. **GCD lane 与 oGCD lane 都成功提交过动作**；
3. **歌切换过 ≥ 1 次**（量谱的 `ActiveSong` 在推演过程中出现过两个不同的非空取值）；
4. **灵声到过阈值**（出现过 `>=` 循环里那个阈值的读数）；
5. **诗心到过非零**；
6. **零"未声明"失败**——所有被拒的提交都不是 `NotDeclared` 那一类（声明齐了）。

**计数类**（回归基线）：

7. GCD 周期数、成功提交数各等于一个**精确值**。

第 7 条的流程是：先把实现跑通并**打印实测值**，再把断言钉成那个值并注明"这是回归基线，改动世界行为时预期会变"。**不要**在第 7 条里写一个"看起来差不多"的推导值——它会在第一次行为调整时给出一个没人看得懂的差值。

### "用过的动作"从哪读

结构类断言 2 需要"本场推演里哪些动作被成功提交过"。这个观察**放世界**：

- 世界已经有一组观察计数（`ActionRequests`、`LastActionId`、`LastFailureActionId`、`DeclaredActionCount`），加一条**按声明的动作 id 计的成功提交次数**是同一类东西；
- 放进世界的理由是**"哪些动作被用过"是会随战斗变化的状态**，按契约它属于世界；而模拟器**不得持有会随战斗变化的状态**（`test/AEAssist4.Simulator/AGENTS.md` 约定 6）。若把这份账放在 `CombatRunCheck` 里，模拟器就多了一份平行状态；
- 顺带的好处：xUnit 侧的量谱测试也能读同一份账，不必各记一套。

容量上它跟着规格表的容量走（定长数组，与规格表同下标），不新增一个会溢出的集合。

**这一条是本设计里最需要评审的地方**：如果评审认为"为测试加世界状态"不划算，替代方案是让驱动器用帧里的 `ExecutionHistory` 自己累计——但那要接受"模拟器持有一份战斗态"，与约定 6 有张力。

### 断言失败时的可读性

参照 `CombatSmokeCheck.RequireRotation`（`CombatSmokeCheck.cs:91-102`）的做法：失败消息要把**观测到的实际值**一起报出来（歌切换了几次、两条 lane 各提交了几个、灵声峰值多少），而不是只说"预期 X 实得 Y"。推演跑完才失败的情况下，没有实测值的错误消息等于要人再跑一遍才能开始查。

---

## 七、测试落位

模拟器侧只有一条端到端入口（`--combat-run`），**语义断言归 xUnit**——这是本仓既定的分工（`docs/combat-routine-simulator-fixtures.md:85` 末段）。

| 要验什么 | 落在哪 |
|---|---|
| 量谱效果施加、失败不改、钳制 | `test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTests.cs`（新增用例） |
| 歌计时递减与到期结束 | 同上 |
| 累积规则：条件成立/不成立/未声明类别 | 同上 |
| 三条 smoke/run 的互斥 | `test/AEAssist4.CombatRoutine.Tests/` |
| "跑满 120 秒、两条 lane 都出过手、歌切换过" | `--combat-run` 的退出码 |

---

## 八、确定性与复现

本变更不引入随机数、墙钟或线程依赖：累积规则的触发是"提交了一个 GCD"这个确定性事件，条件是量谱的一个确定取值，增量来自声明。同一份声明 + 同一个步进序列仍然逐帧全等（既有的"同一脚本逐帧全等"用例应当继续通过，并应把 120 秒推演也纳入它的口径）。

---

## 九、不做什么（与 Non-goals 对应，这里给理由）

- **伤害/血量/DoT 跳伤**：循环不读目标 HP，做了不改任何决策。真机上的 DoT 会跳伤，但那是"世界更像真的"，不是"循环的门能开"。
- **AoE 多目标命中**：同上，`CountHostileHits` 读的是实体几何，已经能算；命中结算不在本变更的门槛上。
- **把歌门控累积写死进世界的代码**：条件是声明的。世界的代码里出现"活动歌"这个判断是允许的（它就是量谱的一个字段），出现"5"这个数值不允许。
