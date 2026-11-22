# Simulator Bard Fixture 指南

## 入口

场景由 `test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs` 的 `BardScenarioController` 驱动。它**不实现任何 MemApi 接口**：随战斗变化的状态在 `SimulatedCombatWorld` 里，帧由世界按 `ICombatFrameSnapshotSource` 的形状提供，动作机制按 `IMemApiAction` 的形状提供；控制器只做选场景、一次 setup、一次交互。**技能表不在这儿**——它是环境持有的 `SimulatedActionSpecs`。

场景经 Simulator DI 替换真实 MemApi，加载真实 `BardAI.dll`，状态经过生产 frame publisher、callback registry、authoring、timeline、scheduler、目标锁定、事件关联和 reload owner；不得直接调用 Bard callback。

## 场景 = 世界 setup

场景改的是 `ApplyScenarioToWorld`（`BardScenarioController.cs:183`）里写的**世界初值**，不是又一份常量表：

- 玩家、遭遇、实体、队伍、状态、量谱各有唯一出处（世界的字段），场景只写它要覆盖的那几项，其余留在默认值上。
- **技能表不归场景**：它是**环境持有的那一份**（`BardActionTable.BardDefaults`，`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:95`；类本身在 `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:10`），等价于真机上的 Lumina `Action` 表——世界按 id 查它，场景改不动它；模拟器替用户挑的那瓶药也属于这一份。
- 场景**只做 setup，不做战斗规则**：提交之后的后果（复唱起转、动画锁、资源扣除、buff、掉血）由世界按技能表自己推。
- 要"从战斗中途起跑"时用 `PutOnRecast` / `PutItemOnRecast` **铺状态**（见"铺中间态"），不伪造历史。
- 时间也是世界的一件状态：`Select` 推一格，其余由按钮或 `--bard-smoke` 的遍历推进。

## 不在技能表里即不可用

世界里的动作机制只有一份输入：环境持有的技能表。**表里没有的动作一律报不可用**——就绪读数为假、`TryUseAction` 返回带动作 id 的失败。表里漏了哪一条会当场表现为动作打不出去：面板的"世界状态"区报出动作 id 与失败原因（不在表里、等级不够、前提不满足、复唱没走完、类目不匹配各有说法），不会用假就绪骗过规则。

表由环境持有、不随场景变；调试手法是面板本身——表里少了哪一条，面板报出动作 id 与原因；要改表就改环境那一份（`BardActionTable.BardDefaults`，`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:95`，一处），所有场景一起变。补条目是**改环境那份技能表**，不是在替身里塞一个恒 `true`。

## 等级与前提：技能表上的门

每一行带三道"现在能不能用它"的门，判定只有一处实现（`IsReady` 与 `TryUseAction` 共用）：

- **等级**（`Level`）：学会所需等级。玩家等级是世界的**输入**（默认 90，`--level=N` 或 `SetPlayerLevel` 改）。等级不够时帧上报"在表里但锁着"（`Availability.Available` + `IsUnlocked` false，`ActionBlockedBy` 报 `Locked`），与"不在表里"（`Unavailable` + `NotDeclared`）是两件事。
- **替换门**（`ReplacementMinLevel`）：低级形态解析成升级形态的起点；门以下停在原形态，所以低级形态自己必须也在表里。
- **前提**（`Preconditions`）：`SimulatedSkillCondition` 写的一组条件，全部满足才可用；失败原因点名是哪一条。

`--level=N` 在起手写进世界（不等第一次 `Select`），每次 `Reset()` 后重新施加。写坏的参数（`--level`、`--level=`、`--level=abc`、1..100 之外的数）当场抛，不静默回落到 90 级（`test/AEAssist4.Simulator/Program.cs:104`）。

`OwnsStatus` / `OwnsAnyStatus` 前提都有行使者：`straight-shot` / `burst-shot`（按 `ProcPermille = 350` 采样，35 %）给鹰眼 3861、`apex-arrow` 给 Blast Arrow Ready 2692、`barrage` 给纷乱箭 128 与 Resonant Arrow Ready 3862、`radiant-finale` 给 Radiant Encore Ready 3863。`refulgent-arrow` / `shadowbite` 的门是"鹰眼**或**纷乱箭"；消费型 proc 在伤害结算**之后**由 `ConsumedStatuses` 吃掉（先吃会把 3 段算成 1 段）。供给断了或前提被删都会让 `SimulatedBardEffectDataTests` 红。`apex-arrow` 的灵魂之声阈值会真的变：量谱铺到阈值以上它就可用。

`straight-shot` 的替换边：真机探针的 `resolvedId` 是 7409，70 级起 98 解析成辉煌箭（`7409.CanonicalId = 98`、`ReplacementMinLevel = 70`），70 级以下停在 98；98 仍声明"授予鹰眼"（低等级没有别的来源，真机无样本可核，记在"已知分歧"）。

### 量谱随战斗演化

三件事都接进世界：

- **动作按声明改它**：`GaugeEffects`（`SimulatedGaugeEffect`：设歌 / 加灵魂之声 / 加诗心，可带条件）；施加值**钳在契约允许的范围内**，越界会被发布器把整片判为不可用。
- **时间推它**：`Advance` 的第六步（`AdvanceGauge`）让歌计时递减，归零则歌结束（活动歌回"无"、诗心归零）。
- **累积由规则声明**：`DeclareGaugeRules`（`SimulatedGaugeRule`：条件 + 触发类别 + 效果）；诗人包的规则表里是灵魂之声 +5 一条，诗心由 `BardGaugeModel` 的歌内 3 秒判定推进（`JudgeRepertoire`，`acr/src/AEAssist4.JobPack.Bard/BardGaugeModel.cs:369`），贤者那一路通过 `TryTakeRecastAdvance` 减碎心箭复唱。

世界的代码里不出现具体增量数值（增量与钳制上限由声明带入），条件判定只有一处实现（`ConditionMet`）。量谱效果与状态的条件读"这一发落下之前"的量谱，累积规则读当前量谱（Apex Arrow 的条件是灵魂之声 ≥ 80，而它自己会打掉灵魂之声）。

**概率与消耗的四条硬规则**：

- **独立采样，不走确定性节拍。** 诗心 80%（`BardGaugeFacts.ProcPermille = 800`）、鹰眼 35% / 重射与速射 20%（`SimulatedAppliedStatus.ProcPermille`）一律经 `SimulatedProcSampler.Judge(seed, source, 绝对时刻, 序号, 分子, 分母)`；键是**(接缝, 绝对时刻, 序号)**而非"第几次调用"，所以改推进粒度或中间插一发别的技能都不改这一发的运气。seed 由世界持有（`ProcSeed`，`DeclareProcSeed` 可改）并作为参数传进量谱模型，模型不存 seed。声明 `SimulatedProcScript` 时该接缝改由脚本判，**脚本与采样互斥**。
- **一次提交里每条状态只裁决一次。** `TryUseAction` 在容量预检与施加两个循环之前算好"这次给不给"的位图（`ProcAllows`），两处共用；分两次采样会抽到两个不同结果，而两条路都不会红。
- **诗心判定挂歌自己的 3 秒计时器**：起唱/换歌相位归零，45 秒的歌判 14 次（45.0 秒到期那次不判）。诗心满层不阻止灵魂之声继续涨；自然判定与 `empyreal-arrow` 走同一个 grant 入口。贤者歌的 grant 即时推进碎心箭/死亡箭雨组 7 500 ms，不积诗心层。
- **有序择一消耗**：`ConsumeOnlyFirstAvailableStatus` 是通用机制；辉煌箭/影噬箭的顺序为 `[128, 3861]`，两条共存时只吃纷乱箭、保留鹰眼。未声明此字段的多状态消耗仍全吃。

`RefreshOnlyGraceMs = 1_900` 与按 (目标, 状态) 记录的过期表是**未认证过渡补丁**：它允许最近到期的状态被刷新，用来弥补瞬时施加模型的时序偏差，不是真实技能规则。两条 B1a 宽限测试只钉住这个补丁，不构成外部保真证据。真实日志存在 `cast < DoT expiry < apply`，应由 cast 捕获刷新资格、应用队列延迟刷新落地来解释；替换必须与因果应用队列同包，不能靠继续放宽限刷分。给 DoT 加落地延迟来替代宽限的做法试过、不成立，理由见 `negative-results.md`。

### 伤害记账与 DoT 快照

不做"攻击力 × 武器伤害"公式（那需要主属性与武器面板），但**副属性那一半是真建模的**：`SimulatedCombatStats` 按 100 级公式折算暴击/直击/信念；发动率增益对**直伤**在判定时叠加、对 **DoT** 在施加时锁进快照。

- **面板属性 → 率与倍率**（`SimulatedCombatStats` / `SimulatedHitRates`）：暴击率 `(INT(200×(暴击−420)/2780)+50)/1000`、暴击倍率 `(同档+1400)/1000`、直击率 `INT(550×(直击−420)/2780)/1000`、直击倍率 `1.25`、信念倍率 `(1000+INT(140×(信念−440)/2780))/1000`；裸装 420/420/440 → 5% / ×1.4、0% / ×1.25、×1.0。
- **DoT 速度强度** `(1000+INT(130×(技能速度−420)/2780))/1000`（1162 → 1.034），**只乘 DoT/HoT**；直伤的速度收益已经在"GCD 更短、打更多发"里。`--skill-speed=N` 同时设这两个。
- **确定性判定**：禁止随机数，改用**累加器节拍**——每次伤害事件把发动率加进累加器，满 1 触发并减 1（25% = 每 4 次一发）。
- **发动率增益**（`SimulatedRateModifier`，条件读状态）：放浪神的小步舞曲 2216 +2% 暴击、军神的赞美歌 2218 +3% 直击、战斗之声 141 +20% 直击；直伤在判定时叠加，DoT 在施加时锁进快照（`SimulatedCombatWorld.Effects.cs:202`）。三首歌的团辅真机挂在队友身上，模拟器也挂在自己身上，换歌时由下一条歌的 `ConsumedStatuses` 清掉另外两条。
- **直伤**：`ResolvePotency`（分段威力）× 段数 × 增伤 × 信念 × 暴击/直击，逐段累加；段数由 `DeclareHitScalings` 声明（只有纷乱箭让"辉煌箭/直线射击"打 3 段）。
- **DoT 锁面板**：`ApplyStatus` 在施加/刷新时把增伤倍率拍进 `StatusRuntime.SnapshotMultiplier`，暴击/直击的率与倍率同时拍进 `StatusRuntime`，每 3 秒一跳按快照判；刷新重拍。
- **三本账**：`TotalPotency`（及 `DirectPotency`/`DotPotency`、`PotencyByAction`、`PotencyByStatus`）是不含增伤与暴击/直击的**原始威力**口径，与 ACT 的 potency 对齐，只作对照与诊断；`TotalWeightedPotency`（及 `WeightedDirectPotency`/`WeightedDotPotency`）是**加权威力**——每次结算的威力乘上本次增伤倍率（直伤按当帧、DoT 按施加时快照），是训练判据的分子（`acr/docs/contracts/objective-v3.md`）；`TotalAdjustedPotency` 乘上判出的暴击/直击倍率与 DoT 速度，`TotalDamageDealt` 再乘增伤/信念，两者只作诊断。`DamageCoefficient = TotalDamageDealt / TotalPotency` 是总威力系数（不含攻击力/武器伤害的绝对刻度）。`--combat-run` 账单都打，轨迹 CSV 表头附威力分表。

增伤/易伤（`SimulatedDamageModifier`）：猛者强击 125 +15%、光明神的最终乐章 2964 按尾声种类数 1 + 2%×层数、贤者的叙事谣（歌在唱）+1%。**伤害不扣 HP**（扣了木桩会中途死掉，计数基线会变成"伤害够不够高"）。分段威力（`DeclarePotencyScalings`）：完美音调按诗心 1/2/3 → 100/220/360，影噬箭在纷乱箭下 200→300、百首龙牙箭 140→220（换威力，不是加段数），返场余音按 3863 层数 700/800/1100，档从高到低取第一个成立的；每点都涨的（绝峰箭：灵魂之声 20→140、每 +1 点 +7、100→700）走 `DeclareLinearPotencyScalings`。

### 尾声（Coda）

三种歌各给一种尾声（贤者→Mage、军神→Army、放浪神→Wanderer），`BardGaugeModel.Apply` 在唱歌时写进 `Coda1..3`（最多 3 种，重复唱不重复加）；`CodaCount` 由三个槽位**派生**。光明神的最终乐章要求 ≥1 种尾声，按**清除前**的数量给 2964（20 秒）与 3863（30 秒）的层数——`SimulatedAppliedStatus.StacksFromGauge` 就是"层数从量谱取"的声明；返场余音再按 3863 的层数取 700/800/1100。

## 铺中间态：让场景从战斗中途起跑

`PutOnRecast(actionId, elapsedMs)` / `PutItemOnRecast(itemId, elapsedMs)`（`SimulatedCombatWorld.Setup.cs:432`、`:458`）把世界铺成"这几发刚打完"：写的就是既有的复唱状态（动作走复唱组表、道具走道具复唱表），`Advance` 推的是它、就绪读的也是它。`PostOpener` 就是这么铺出来的。

- **铺的是状态，不是历史。** 世界不会因此声称动作被提交过：`ActionRequests`、动作序号、`LastActionId` 与待投递动作事件都不动；ACR 侧基于历史的读数（`RecentlyUsedAction`）在这类场景里读不到那一段——**可预期的差异**。
- **已过去量必须指定。** "刚打完"与"打完 20 秒"在"哪些技能就绪"上是相反的答案。超出总时长钳到总时长，负数钳到 0；多充能技能照充能语义算。

只在 setup 阶段用；未声明的 id、类别写反的（拿 `PutOnRecast` 去铺道具）当场抛。

## 对象表、队伍列表与目标管理器都是世界的视图

**以 Dalamud 对象形状问世界得到的是同一份状态**：对象表（`MockObjectTable`）枚举出的就是世界的实体表，队伍列表（`MockPartyList`）就是世界的队伍表，目标管理器（`MockTargetManager`）的当前/焦点/鼠标指向读写都落在世界上。对象本身（`WorldGameObject` 一族）只持有 `(世界, objectId)`，成员被读到时才去世界现查，所以**世界一变，同一个对象的读数跟着变**。

调试：`world.Entities.Length` 与对象表枚举数对不上就是 bug；技能"打不出来"时先看目标管理器里当前目标解析成了什么。

## 撞墙的接口降级成什么样

不是所有 `IMemApiXxx` 都跑生产代码。判据（"每一处读是不是都落在服务接口 + 标量/纯值上"）与 12 个适配器的逐个归属在 `test/AEAssist4.Simulator/AGENTS.md` 的归属表，这里只列**降级形态**：

| 接口 | 模拟下是什么 |
|---|---|
| `IMemApiData` | 内置少量技能/物品名与 5 瓶药（静态数据） |
| `IMemApiIcon` | **所有取图/取 id 报"取不到"**：图标 id 返 0、纹理返 null，UI 走既有降级分支 |
| `IMemApiJobGauge` | 只报世界当前那一份量谱，其余职业报形状正确的空值 |
| `IMemApiDuty` | 随战斗变化的部分读世界；副本名与人数是固定 fixture |
| `IMemApiAction` | 模拟战斗世界整体接走：**技能表里有行的动作才有后果** |
| `IMemApiCombat` / `IMemApiCountdown` | **仍是真实实现**（撞内存但还没有替身）；当前没有读它们，所以不炸 |

**跑生产代码的那几个**（`MemApiAura`、`MemApiClient`、`MemApiTextures`，以及带窄口子的 `MemApiTarget`）读的服务全部由世界供给。

## 场景

| 场景 | 主要验证 |
|---|---|
| `Countdown` | 可用 encounter countdown 与 opener 选择。 |
| `SingleTarget` | 当前目标、单体 action state 和普通 GCD 决策。 |
| `PostOpener` | 与 `SingleTarget` 同一套实体布局，世界被铺成"开场爆发刚打完"（四个爆发手段与药水在复唱里、Wanderer's Minuet 已唱起来）：验证以"打了一会儿之后"为前提的规则。 |
| `Area` | 多敌人/hitbox 输入与 AoE 分支。 |
| `PartyUtility` | party slot、友方目标和 utility weave；GCD 在转（周期号能推进）。 |
| `SourceLoss` | player 等采样来源失败及 event partial；宿主整帧跳过，表现为保守 hold。 |
| `PlanInterruption` | active Plan 被 forced request 中断后从 fresh frame 重判。 |
| `SettingsHotkeyTimeline` | 下一 publication 可见的 setting mutation、hotkey priority request 和 timeline 路径。 |
| `CombatReload` | 战斗中 session 替换，不执行旧 callback/request。 |
| `FailedCandidateLeavesNoRotation` | 严格 break-before-make：候选加载失败后当前没有 rotation。 |

fixture 的 player、current target、entities、party、source-owned statuses、BRD gauge、encounter、action sampler 和 events 都来自同一场景 cutoff（同一份世界状态）。可读空集合与来源失败必须分开；来源失败返回 `null`/`false`/`count = 0`（`Loss` 表达事件缺口），让 Core 整帧跳过，不能填零值或空集合伪装成功。世界的玩家职业默认与所加载 `AEAssist.ACR.BardAI` 包的 `SupportedJobs` 一致（`JobId.Bard`）。非 SourceLoss 场景均为存活 + 战斗中（Countdown 额外带 15s 倒计时，opener 经宿主 Plan 路径执行，resolver 在倒计时期间不开放）。

## 运行

```powershell
dotnet run --project test/AEAssist4.Simulator
dotnet run --project test/AEAssist4.Simulator -- --smoke
dotnet run --project test/AEAssist4.Simulator -- --bard-smoke
dotnet run --project test/AEAssist4.Simulator -- --combat-smoke
dotnet run --project test/AEAssist4.Simulator -- --combat-run     # 跑满 120 秒模拟时间，断一组不变量
dotnet run --project test/AEAssist4.Simulator -- --level=50     # 把玩家等级铺成 50（默认 90 级）
```

**三种模式互斥**（`--bard-smoke` / `--combat-smoke` / `--combat-run`）：它们驱动同一个 rotation，同帧交错会互相改状态；任意两个同时给出会当场抛，消息点名是哪两个开关（`Program.ParseMode`）。`--smoke` 与 `--level=N` 不是"模式"，与任何一个都能并存。

交互模式使用 `Simulator Bard scenarios` 面板选场景，推进按钮让模拟时间往前走，"世界状态"区显示玩家等级、GCD 剩余、动画锁、已声明动作数与最近一次失败（`SimulatorWindow.cs:425`）。`--bard-smoke` 对全部场景做"切换 → 推进一步"并退出，失败返回非零。新增场景时同时更新 controller enum、`ApplyScenarioToWorld`、面板、smoke 遍历和 `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/SimulatorBardScenarioTests.cs`；场景要用的动作若不在**环境那份技能表**里，补的是 `BardActionTable.BardDefaults`（`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:95`）。

### `--combat-run`：120 秒连续推演

它选中 `AEAssist.ACR.BardAI`、铺一份"从零开始"的跑道（无歌、灵魂之声 0、诗心 0、GCD 刚打出去），然后**只经一个入口**推进演——窗口路径（`SimulatorWindow.OnRenderFrame` 每帧调 `Advance`）与无头调用方（xUnit）都是它：

```csharp
check.Seed();                                                // 铺跑道 + 打开循环，只做一次
while (!check.ObserveAndAdvance(CombatRunCheck.StepMs)) { }   // 直到跑满 120 秒模拟时间
```

`ObserveAndAdvance` 一步做三件事：`world.Advance(100)` 让世界演化（复唱、状态、量谱、歌计时）、在**这同一份世界**上把生产管线推 `CombatRunCheck.EvaluationsPerStep` 次（目前 2，两次之间世界不演化）、然后观察读数。**"一步推几次"只有这一处定义**：`SimulatorWindow` 在 `--combat-run` 模式下不自己触发（`SimulatorWindow.cs:209` 的判据，`OnUpdateFrame` 在 `:200-217`）。**"谁多推了一次"有两道闸，都在 `ObserveAndAdvance` 这条共用路径上**：入口对账——从上一步收工到现在 `FrameCount` 一次都不许动（`CombatRunCheck.cs:251-257`）。原来还有第二道"无头测试断整场总数"的闸，那条用例已随决策层空壳化删除；现在只剩入口这道账。窗口那份 `MockFramework` 是 xUnit 看不见的对象，所以只能靠入口那道账。

跑满之后断一组不变量、用退出码判定（`CombatRunCheck`）：

- **结构类**：两条 lane 都成功提交过动作；歌切换过 ≥ 1 次；灵魂之声到过 30（`SoulVoiceThreshold`，2026-10-31 由 60 修订，见下「阈值修订记录」）；诗心到过非零；被拒提交里零"不在技能表里"那一类。
- **计数类**（下界，跑道是 AI 包；精确阈值归 `--ai-run` 与 `AiBardCombatRunTests`）：GCD ≥48 发 / oGCD ≥24 发 / 动作种 ≥15 / 两条 lane 各 ≥6 / ≥8 种 / 合计 ≥70 发。精确观测值逐字进账单；只在跑道铺的 100 级成立。与推演形状的关系是**单向**的：每步**少于**两次求值会改它（一次时读 GCD 47 发 / 合计 75 发），**两次及以上读数饱和**（三次与两次逐字相同）——步形状靠上面那两道闸。
- **逐发类**：相邻两发 GCD 的间隔逐对比。计数只回答"一共打了几发"（隔一格发一发、总数凑得上照样绿）；逐对比才回答"**每一次都接上了没有**"。三条判据：间隔**下界** `MinGcdRecastMs`（`CombatRunCheck.cs:101`，= 一格按 4 层诗心加速后的 2100ms）、**上界** `MaxGcdGapMs`（`CombatRunCheck.cs:94`，= 一格 + 一步 + 100ms 余量 = 2700ms；采样粒度 100ms，100~200ms 的量化抖动正常，**整整一格白白过去**才叫缝）、**格数**（发数不少于无加速时的格数 `RunLengthMs / GcdRecastMs`），外加第一发不晚于 `MaxFirstGcdMs`（`CombatRunCheck.cs:109`，= 2500，跑道的构造值）。
- **产物**：`Output/<Config>/Simulator/combat-run-trace.csv` 是**逐发轨迹**（`#` 开头的参数与账单 + `atMs,actionId,kind,sameMoment` 逐发一行）；`kind=Gcd` 那些行相邻 `atMs` 之差应落在一格复唱的加速范围内。无头测试不传落点，不落盘。

失败消息一律带观测到的实际值（歌切换次数、两条 lane 各提交几个、灵魂之声峰值）。推演长度是 **120 秒模拟时间**（实机耗时以秒计）；步长 100ms（GCD 2500ms、插槽窗口亚秒级：更粗会让 weaving 判定失真，更细是在为一个不存在的精度付十倍机时）。

**它验证不到什么**：`--bard-smoke` 每次切场景只推一格时间，跑不出"推进几十个 GCD 周期"那种序列（动作语义结论归 `SimulatedCombatWorldTests` 与 `SimulatorBardScenarioTests`）；`--combat-smoke` 只到"面板画得出来、画的是真实加载的包、切换后当前项跟着变"。`--combat-run` 覆盖"连续时间"这一档，边界是：跑的是**模拟时间不是墙钟**；**不模拟鼠标**；**只覆盖 AI 诗人包这一条循环**。三条命令跑完都该看日志：`Framework update ... threw` 与 `OnUpdateFrame error` 都应为 0（日志在 `Output/<Config>/Log/Simulator/Log-*.log`，`dotnet run` 的 stdout 始终为空）。**`--combat-run` 的每帧异常走渲染那条路**：`update` 相位的触发在这个模式下不推了，异常由 `OnRenderFrame` 的 catch 接住并重抛，所以日志里要找 `OnRenderFrame error`、退出码也非零。

## 阈值修订记录

跑道的门槛是**冻结值**：改了要留记录，否则下一个人分不清"这是标定"还是"这是把红改绿"。四栏如下。

### `SoulVoiceThreshold` 60 → 30（2026-10-31）

| 栏 | 内容 |
|---|---|
| **改前** | `private const byte SoulVoiceThreshold = 60;`（`CombatRunCheck.cs:53`），注释说"这条跑道上的实测峰值是 75"。 |
| **改后** | `private const byte SoulVoiceThreshold = 30;`，注释改成"它证明量谱被推起来，不是在评判 AI 该攒到多高"。 |
| **理由** | 60 的来历：若内核的奖励模型只读事实表的**基础档**威力，绝峰箭（16496）按 140 定价，而它按灵魂之声线性取档（20→140、每点 +7、100→700）——满资源实际 700，**被低估 5 倍**。于是"打绝峰箭"排在别的 GCD 之后，量谱一路攒到 75，60 这个门槛才立得住。<br>奖励模型读档位威力后（`BardPotencyScalings` + `BardRewardModel.DirectRewardOf`），同一场跑道的**峰值降到 40**：不是量谱没被推起来，而是它被**及时花掉**了。抬着 60 会要求 AI 继续攒着不用，等于把缺陷锁进门槛。<br>同一条跑道的连带读数：威力合计 20 415 → **21 475**（直伤 19 695 / DoT 1 780），辉煌箭 13 发 **15 段（纷乱箭加成 2 段）**，GCD 49 发 / oGCD 45 发，歌切换 3 次。 |
| **改动时是否已看过 sealed 结果** | **不适用**：这条门槛在模拟器跑道（`test/AEAssist4.Simulator`）上，不属于规划器验收，两者没有共享的冻结结果。它自己的判据是"这条跑道上的实测值"，改前改后都由 `SimulatorBardScenarioTests` 当场重算。 |

**这条修订为什么不算"把红改绿"**：判据的方向没变（仍然是"量谱被动作推起来过"），变的只是"推起来"在这条跑道上的最小值；而同时变好的两个读数（威力 +1 060、辉煌箭加成从 0 段到 2 段）是**独立于这个门槛**的——它们由 `SimulatorBardScenarioTests` 的其余断言把关，不受 `SoulVoiceThreshold` 影响。
