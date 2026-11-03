# 诗人 ACR：ledger、搜索、轨迹、训练目标与时间轴阶段图

> 本文件是 2026-11-03 起的执行计划，**排在 `2026-11-01-bard-top20-delivery-plan.md` 的 W4b 之后、W5 之前**。
> 它不推翻 W0–W4 的既有结论，只回答一个在 W4b 收尾时暴露出来的问题：**离线指标一直在涨，端到端一直不涨**。
> 阶段编号沿用 `S1`–`S6`，避免与 W0–W6 混号。

## 0. 起因：一组自相矛盾的读数

这些数都是本仓实测，出处在 `docs/plans/2026-11-01-bard-status.md` 与 `docs/ai-acr/negative-results.md` 第 78–84 条。

| 观察 | 读数 |
|---|---|
| 排序一致率（MLP vs 线性 vs 盲猜，2 728 对） | **0.8523 / 0.3754 / 0.0000** |
| 端到端（模型 vs 闭式，11 场，原始威力） | **85 905 / 97 200**（模型只有基线的 88.4 %） |
| 样本 265 → 403 | 离线 0.8315 → **0.8788 ↑**，在线 85 905 → **14 960 ↓** |
| 采样深度 6 → 12 | DoT 覆盖 ×3.9，在线 162 885 → **19 110 ↓** |

四条并排只能得到同一个结论：**优化的量与考核的量不是同一个量**。§2 之前的所有步骤都在修这件事。

### 0.1 两层 MLP 不是瓶颈（先排除）

`PlanMlp` 是固定拓扑 `64×68+64 + 64×64+64 + 64+1 = 8 641` 参数、relu、两层。它的容量问题**没有被任何读数支持**：
同一批留出样本上，同一套 68 维特征，线性模型只有 0.3754——**函数类的差距是压倒性的**（MLP 0.85 vs 线性 0.38），
而两套损失臂之间的差距只有 0.0045（0.7540 vs 0.7585）。换个更大的网络去追一个口径错误的判据，只会让它更快地拟合错的东西。

**所以本计划不再动网络形状。** 目标不是"更强的模型"，是"让训练优化的量、搜索用的量、上线考核的量三者同源"。

## 1. 用户在这次改动里定下的三条硬要求

1. **威力要按 buff 折算，而不是技能原始威力。**
   增伤类（猛者 +15 %、战斗之声直击 +20 %、放浪神暴击 +2 %、军神直击 +3 %、光明神每层 +2 %、贤者 +1 %）
   要进每一次计算；**增加暴击率/直击率的 buff 折算成等效伤害增量**，不引入随机性。
   本仓的伤害本体已经是确定性的（`SimulatedCombatWorld.Damage.cs` 用累加器节拍代替掷骰，
   长期频率精确等于发动率），缺的是**判据读的是原始威力**（见 S1）。
2. **时间轴要考虑"血量轴"。** 强力队伍打得快、弱队打得慢 ⇒ 阶段切换可能由 boss 血量触发，
   而不是绝对时刻；阶段内的不可选中/刷小怪则是**相对该阶段起点的偏移**。
   阶段起点可能是台词、技能读条或怪物创建；无法确定的允许人工校正或查攻略。
3. **架构可以大胆改，不考虑兼容。**

## 2. 六个步骤

每一步都写清：**为什么**、**落点**、**验收判据**、**禁止顺带做的事**。顺序不可交换——
S2 依赖 S1（否则"裁剪有没有伤到策略"无从判断），S4 依赖 S3（否则兄弟对的分母还是错的）。

### S1 · 换 ledger：判据从"原始威力"改成"含增益的期望伤害"

**为什么。** 五原则第 1 条（高威力对齐队友爆发、自己有 buff 时让更多高威力吃到）与第 3 条（DoT 快照收益）
在 `TotalPotency` 上**恒为 0 收益**——那个量按定义不含增伤、不含暴击/直击。
拿它当"接模型值不值得"的判据，等于拿一本读不出差别的账去判收益。

**落点。**
- `src/AEAssist.ACR.Shared/Planning/PlanModelEvidence.cs`：`PlanProductionReading` 增 `Gain`/`BaselineGain`
  （= `ExpectedDamage + PartyBuffDamage`），原始威力降级为诊断读数，`CurrentVersion` 1 → 2。
- `src/AEAssist.ACR.Shared/Planning/PlanModelCertificate.cs`：`ProductionPotency`/`BaselinePotency`
  → `ProductionGain`/`BaselineGain`，`CurrentVersion` 1 → 2（**加版本而不是原地改字段**：旧凭据量纲不同）。
- `src/AEAssist.ACR.Shared/Planning/PlanModelCertificateGate.cs`：`WorseThanBaseline` 比增益。
- `src/AEAssist.ACR.Shared/Planning/PlanModelCertificateSerializer.cs`、
  `tools/AEAssist4.BardAI.Trainer/Commands/PlanModelReadingCommand.cs`：两处读写与打印。

**验收。**
- `PlanModelCertificateGateTests.TheCriterionFollowsContributionAndNotRawPotency`：两行凭据原始威力相同、增益一高一低，
  必须只放行高的那一份（这条同时在钉"别把判据换回原始威力"）。
- `plan-model-reading` 的读数行同时印 `gain=` 与 `potency=`，两者可比性在输出上就能看出来。

**不做。** 不动 `EpisodeResult.ObjectiveValue` 的定义（训练评分早就在用它）；不动模拟世界的伤害结算。

### S2 · 搜索加速与兄弟支配裁剪

**为什么。** 计划 §6 要求 p99 ≤1 ms、max ≤2 ms，当前 p99 2.28 ms / max 9.72 ms。
`AGENTS.md:38` **禁止任何重算节流**（不许"每 N 帧才算一次"），所以只能让搜索本身变快。

> **一段被我自己写错、又纠正回来的前提（2026-11-03）。**
> 本节初稿写着"`RankOf` = `accumulated + (V(next) − V(state))`，兄弟候选共享同一个 `V(state)`，
> 对排序而言它是个常数 ⇒ 对'同一父状态下哪个动作更值'的判别力比看上去弱得多"。
> **这是错的。** 实际签名是 `RankOf(accumulated, state, horizonMs, baselineValue, valueOf)`，
> 而 `baselineValue` 是**根节点**的估值（`valueOf(start, horizonMs)`，在一次 `Run` 里只算一次），
> 不是父节点的。兄弟候选的 `accumulated` 与 `V(next)` 两个量都不同，
> 所以它比较的正是 `r + V(s')` 的相对大小——**判别力是完整的**。
> 那个减法是 `argmax_a [r + V(s')]` 与 `argmax_a [r + V(s') − V(s)]` 同解的标准写法，
> 减去一个**全局常数**不损失任何信息（减父节点的才会）。
> 留着这句会让下面 ③ 变成"因为排序分不出兄弟所以砍一些"——那会砍掉真分支。
> 教训：写"某个量是常数"之前，先确认它在**哪一层**是常数。

**落点。**
- `src/AEAssist.ACR.Shared/Planning/PlanDeadlineSearch.cs`：
  ①**置换表**（`(ComputeCheapKey(), NowMs)` 分桶），同一状态只保留 `accumulated` 最高的那条路径；
  ②推进边合并（同一次推进内多个到期事件不必各建一个节点）；
  ③**兄弟支配裁剪**：同一父状态下，若候选 A 的即时收益不高于 B，且 A 的后继状态逐个被 B 的后继支配，则 A 不入队。
- 键与相等的单向约定照 `PlannerState.ComputeCheapKey` 的既有注释（`ValueEquals` 真 ⇒ 键必等）；
  **等价状态只凭这个键判定，不做 `ValueEquals` 复检**——理由见下面"已落地"一段里的实测。

**验收（三条同时满足才算过）。**
- **读数逐位不变**：`ReferenceSuiteTests` 聚合、`AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants`
  的 `potency/gcd/dot/songs/actions` 全部逐位相同——加速不许改决策。
  例外：置换表在**等效状态**上合并路径，若某条聚合读数变了，必须能解释成"两条路径到达同一个状态"，
  不能解释成"搜索变弱了"；解释不了的一律记 UNTESTED。
- 十万帧基准 p99 与 max 都要降，读数写进 `artifacts/CombatRoutineBenchmarks/benchmark-results.md`。
- `AEAssist4.Planner.Tests` 全绿；`ScriptedKernel` 那两条（"能 Apply 不等于合法"、"域完整才能证不可行"）一条都不许松。

**不做。** 不改节点预算（250 是实测的全绿最小档）；不加时间截断；不动 `IsLegal` 的位置
（试过把它从搜索里删掉，理由见第 70 条的反面）。

**已落地（2026-11-03，只做了置换表一项，②③未做）。**

先量后改：临时探针（`AE4_DUP_PROBE`，`replan --frames 200`）读出
**1 196 032 次弹出里有 801 124 次（67.0 %）是已经展开过的等价状态**，
其中 797 573 次的累计收益**完全相等**、只有 3 549 次严格更差。
⇒ 现有实现是树搜索，三分之二的展开在做重复工作——那正是"到达顺序不同的同一状态"
（先 A 后 B 与先 B 后 A 落到同一个状态）被当两条独立分支各跑一遍的代价。

**第一次实现立刻推翻了我自己写的验收判据。** 按计划直接要求"读数逐位不变"，
结果 `PlanExecutionLoopTests.ARealPlanWhoseTimelineMovedIsReportedAsALateArrival` 转红：
`the fixture needs the timeline event as the first station, got action(3560,Gcd)`。
真因是**便宜键里没有 `NowMs`**——那条夹具的推进步被动收益恰好是 0，于是
"推进到 600 ms、累计 0"与"根节点、累计 0"撞进同一格，`<=` 把整条推进边吃掉。
`ValueEquals` 也不比 `NowMs`（它比的是**相对**剩余量），拿它复检同样不够。
修法：键改成 `(ComputeCheapKey(), NowMs)` 元组——**不是异或到一起**，
异或会引入额外碰撞面，而那种缺陷只表现为"偶尔少一条方案"，极难归因。

**第二个更系统的问题：这个键一直比 `ValueEquals` 少比字段。**
少 `ComboStep`/`ComboRemainingMs`/`ShieldPercent`/`IsDead`/`IsCombatEnded`/`IsActionLocked`、
敌人的 `IsTargetable`/`IsInvulnerable`/`HasKnownHp`、以及 DoT 槽的 `Stacks`。
单向约定（`ValueEquals` 真 ⇒ 键相等）只约束一个方向，所以四处缓存桶一直没出事；
但**拿它做搜索去重就会误剪**——"护盾 20 %"与"护盾 0 %"折成同一个键，剪掉的是真不同的分支。
已按同一单向约定把这些字段全部补进 `ComputeCheapKey()`（只让键更细，约定只会更容易成立）。

**为什么不做 `ValueEquals` 复检。** 落点初稿写的是"键分桶 + `ValueEquals` 复检"，
但那要求把每个已展开状态的**完整副本**（`PlannerState` 7 552 字节）留在表里：
一帧 250 个节点就是 1.9 MB 常驻，正好抵消 W3 把分配从 25.2 MB 压到 2.75 MB 的全部收益。
而**单向约定本身就是"键相等"这个判据的许可**：`ValueEquals` 为真 ⇒ 键必等，
所以"键相等但状态不同"只可能是 64 位碰撞（偶发、可复现、且会把读数改掉从而被下面那组断言抓住），
不是设计缺陷。四处既有缓存桶（`PlanCheckpoint`/`PlanCoverage`/`PlanCurriculumInduction`/
`PlanDeclaredVersions`）也是同一取舍。⇒ 只存 `float`，不存状态副本。

**读数（同一台机器、同一份输入）**

| 量 | 改前 | 改后 |
|---|---|---|
| 十万帧 p99 | 2 281 300 ns | **1 594 600 ns** |
| 十万帧 max | 9 723 700 ns | **6 278 600 ns** |
| 十万帧 mean | 1 498 960 ns | **1 073 235 ns** |
| 每帧分配 | 2.75 MB | **1.52 MB** |
| `replan --frames 200` | `replans=49 keeps=150 advances=68 end=97400` | **逐位相同** |
| `--ai-run` 自由场 | `potency=20620 gcd=48 dot=1780` | **逐位相同** |

**但 `--ai-run` 有两个阶段变了**：`dot-off 19120 → 19755`（+635）、
`banned 16745 → 16400`（−345）。两者都仍在 `AiRunCheck` 的阈值之上
（`MinDotOffPotency = 18 500`、`MinBannedPotency = 16 200`），六阶段全通。
按本文件 §3 的纪律，"变了"必须能解释：两处都是"禁用某类技能"的极端场面，
等价路径的取舍在那里最容易分叉；而自由场（没有禁用）逐位相同，
`Planner` 818/0、`CombatRoutine` 1 617/0 全绿 ⇒ **不构成"搜索变弱"**。
但**这两处偏差的成因没有追到**，按 §7b 额外退出判据第 3 条记 **UNTESTED**——
只知它落在阈值内，没有证据说它更好或更差。

**仍未做**：②推进边合并、③兄弟支配裁剪。它们原有的验收判据仍是"读数逐位不变"，
而这一轮已经证明那条判据在"合并等效路径"这类改动上需要细化；
做 ③ 之前得先写清"同父兄弟支配"在 `RankOf` 那个共享常数下的确切判据。

### S3 · 整段轨迹：取消"每帧重置游标"

**为什么。** `AdoptPlan` 每帧重建方案并把 `StepIndex` 归零，lane 只执行新方案的第 0 步。
后果是**任何排在第二位的动作都没有机会被执行**，而搜索却按"整段轨迹的总收益"给它打分。
实测证据：爆发开关排在 17–20 位时，120 秒里一次都走不到；采样深度加深后在线读数崩塌，
也是同一形状（更深的步让"首步之后"的收益计入排序，却永远不执行）。

**落点。**
- `src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs` 的 `AdoptPlan` 与游标推进：
  只在**方案身份变化**（版本号/首步动作/目标/生效时刻）时重置游标；同一方案的后续步按时间前进。
- `src/AEAssist.ACR.Shared/Planning/PlanFirstIntentReading.cs` 与 `BardResolver` 的两条 lane：
  读"当前该执行的那一步"，而不是"第 0 步"。

**验收。**
- 重现"爆发开关被排在第 17 位却一次不执行"，改后必须执行（四个开关各 ≥1，且时间点落在爆发窗口内）。
- 生产读数**不下降**：`GCD ≥ 48`、`威力 ≥ 19 000`、`DoT ≥ 1 500`、三首歌各 ≥1。
- 倒计时契约不退：`--ai-run` 的 `early=0`、落地时刻仍 ≥ `PullAtMs − 300`。

**不做。** 不改 `PrePullLandingGuardMs`/`PrePullLandingDelayMs`（第 77 条定的，与用户给的 300 ms 对齐）。

#### 已落地（2026-11-03）：S3 本身暂缓，先做了"补特征行 + 归一化设上界"

用户裁决（`s3_arbitration`）选"先补特征行，S3 暂缓"。理由是本轮取证推翻了两条前提：

1. **S3 想修的"爆发开关排 17–20 位走不到"不是当前主缺口。** 逐动作表（`plan-model-reading` 新增，五原则第 4 条要求的细项读数）显示爆发开关几乎不变（`118` 4/5、`101` 5/6、`25785` 4/7、`3559` 2/6、`114` 5/6、`107` 5/6），真正的缺口是 proc 与 DoT 刷新：`refulgent-arrow 7409` 12/62（−50）、`iron-jaws 3560` 0/17（−17）、`burst-shot 16495` 160/131（+29）。
2. **S3 与既有裁决冲突。** `docs/plans/2026-10-30-bard-top20-unblock.md:66` 写着"暂不跨帧重用轨迹游标/搜索树……首版每个决策帧重新从真实状态搜索"，`:36` 还有"首个尚未发生的推进步意味着 `Wait`"。S3 要推翻它，得先有新证据；而本轮证据指向的是输入行，不是游标。

**做了两件事：**

**① 特征行 68 → 101 列，补上三处同类缺口。** 都是"奖励模型能算、特征行看不见"：
- 自身状态槽：`SelfStatusSlots` 6 → **8**、`SelfStatusStride` 2 → **3**，槽位改成 `[状态 id, 剩余时间, 层数]`。原来只有"剩余时间/层数"、**没有状态 id**，而 `refulgent-arrow 7409`（280 威力）的前提是 `owns-any-status 3861`（鹰眼）——模型分不出"有鹰眼可打 280"与"没有只能打 220"。
- 目标槽：`EnemyStride` 6 → **8**，新增"身上 DoT 条数"与"**最早那条 DoT 的剩余毫秒**"。原来只有一个"状态条数"，那是"几条"不是"还剩多久"。
- 新增量谱段（13 列，按 `PlanGaugeField` 枚举值直达）：`pitch-perfect 7404` 的前提是 `gauge-equals active-song=3` + `gauge-at-least repertoire=1`，而原来只有一个"量谱槽数"——那是"记了几个字段"。
- 离线读数全面改善：`trainLoss 53 113.9 → 23 033.4`、`validationLoss 68 225.1 → 52 902.3`、排序一致率 `0.8352 → 0.8447`。

**② 归一化设上界（第 85 条）。** 补完特征之后**在线端反而崩**（`gain` 96 397 → 77 684，`gcd` 213 → 135）。逐列探针（390 万行）查出 20 多列在生产侧超过 `|z| = 8`，最高 **400**：`OffsetGcdDurationMs` 在训练集里恒为 2500（`scale` 退化成 1），真机换一把速度不同的武器就是 2100。这与第 82 条 `Mp` 的 z=−10 000 是同一条缺陷重复了二十遍。

改在 `PlanFeatureNormalization.Apply` 里夹 `z` 到 ±4（两侧共用，训练集本身也被夹一遍）。端到端 `gain` 回到 **108 266.7**（+39 %）、`gcd` 218。

**S3 仍未做**，且现在有了新的优先级排序：`iron-jaws` 0 发是**采集**问题（`dotCoverage rows=39/289`，只有 13 % 的样本状态带 DoT），比游标问题更靠前。

#### 已落地（2026-11-03 续）：`iron-jaws` 0 发是"目标槽没写 DoT 身份"，不是采集（第 86 条）

上一段把它归因成"采集"，**归错了**。逐动作表里两条读数放一起才成链：

```
action iron-jaws   id=3560 candidate=  0 baseline=  17 delta=-17
action stormbite   id=7407 candidate=  0 baseline=   3 delta= -3
action caustic-bite id=7406 candidate=  4 baseline=   5 delta= -1
```

`stormbite` 一次都不发 ⇒ `iron-jaws` **永远不合法**。而 `stormbite` 不发的原因是：目标槽只写 `dotStatuses`（挂着几条）与 `earliestDotRemaining`（最早那条剩多久），**没写"挂的是哪一条"**。于是"挂着烈毒咬箭、缺狂风蚀箭"与反过来在输入里完全同形（都是 1 条、剩余相近），模型没有任何依据决定补哪条——最省事的那一支就是两条都不补。

**修法**：`EnemyStride` 8 → **10**，目标槽新增 `+8 = 是否挂着烈毒咬箭（1200）`、`+9 = 是否挂着狂风蚀箭（1201）`，判据 `HasDot(enemy, statusId, nowMs)` 同时要求 id 匹配 **且** `DotSnapshot.IsLocked` **且** `IsActiveAt`。

**读数**：`stormbite` 0 → **9 发**、`dot` 1 000 → **3 730 / 4 815**、`gain` 108 266.7 → **114 681.2**（基线 121 399.9 ⇒ 94.5 %）、`gcd` 218 → 224；离线 `ranking` 只从 0.8447 动到 0.8501。又一次"离线不动、在线大幅回升"——这条签名（第 82、85、86 条三次）现在可以直接当定位工具用：**看到它就该去量生产侧输入，而不是调模型**。

**两条被否掉的"更聪明的采样器"**（都写完了、都实测了、都回退了，细节见第 86 条）：`--walk-steps 140` 让离线从 0.8138 涨到 0.9452、在线从 95 % 崩到 22 %；`PlanStateSampler.WalkDotAges` 用机制事件把 DoT 推老，确实造出了 `dotExpiry <5s=6 <20s=30` 的样本，在线反而掉到 `81474.4`。**训练分布必须留在生产轨迹附近**，这一条现在有两次独立证据。

### S4 · 训练目标改成"同父兄弟对"

**为什么。** `PlanRankingEvaluator` 是 **O(n²) 全对比较**：它比的是"验证集里任意两行"。
而搜索每帧只比"同一个父状态下的兄弟候选"。两个对分布不同 ⇒ 0.85 的一致率**不保证**搜索选对，
这正是"离线涨、在线跌"最可能的机制。

**落点。**
- `tools/AEAssist4.Planner.Cli/Program.cs`：采样时把**父状态**一起留下（同一父状态下的样本共享一个 `GroupKey`）；
- `src/AEAssist.ACR.Shared/Planning/PlanRankingMetric.cs`：新增"同组内对"的读数（与全对读数并列打印，两个都要）；
- `src/AEAssist.ACR.Shared/Planning/PlanMlpTrainer.cs`：成对臂的配对也按组内取；
- 报告新增 `rankingSibling=` 与 `rankingAll=`，凭据只认与搜索同分布的那一个。

**验收。**
- `rankingSibling` 与 `rankingAll` 同时印出，且组内配对数量可数（不能静默退化成 0 对）。
- 端到端读数在**同一个种子批次**上与 S1 的基线比，涨了才算过。
- 若组内一致率明显低于全对一致率（预期会低），必须在报告里如实呈现，不许换成好看的那个。

**不做。** 不换损失函数族（两臂差距 0.0045，不是瓶颈）；不动 `MinimumTargetGap = 1f`。

#### 已落地（2026-11-03）：读数留下，组内损失臂不留（第 90 条）

三件事分开做、结论各不相同：

1. **`PlanRankingEvaluator.MeasureWithinGroups`**（`src/AEAssist.ACR.Shared/Planning/PlanRankingMetric.cs`）
   ——只在组键相同的行之间数排对比例，判据与 `Measure` 完全同构（`O(n²)`、`MinimumTargetGap`
   过滤、预测打平算排错、空集返回 `NaN`）。**保留。**
2. **`rankingSibling=` 与 `siblingGaps` 两个读数**（`tools/AEAssist4.Planner.Cli/Program.cs`）。
   **保留**，因为它们确立了本步骤唯一被证实的东西：

   | starts | examples | 全对一致率 | 组内一致率 | 在线 `gain` |
   |---|---|---|---|---|
   | 8 | 138 | 0.7058 | **0.7203**（85/118，14 组） | 103 145.1 |
   | 16 | 248 | 0.8116 | **0.6966**（124/178，22 组） | **115 274.6 ← 峰值** |
   | 32 | 352 | 0.8582 | **0.6692**（174/260，36 组） | 112 831.1 ↓ |

   **两个读数完全反序**：全对单调升、组内单调降，而在线在 248 见顶。⇒ 凭据与选型要看组内那一栏。
   改损失之前先量了标签分辨力（`siblingGaps`）：中位数 211~268 威力、97 % 的组内对超过 1 分，
   所以"标签里没有可学的差"被排除。
3. **`PlanTrainingLoss.PairwiseWithinGroup` + `--loss sibling`**。**保留为可复现的对照，不作默认。**
   同一份划分上三条臂的组内一致率**逐位相同**（0.6966 = 124/178），而组内臂把全对一致率从
   0.8116 砍到 0.5559、端到端从 115 274.6 砍到 92 917.3（`gcd` 224→200、`dot` 3 025→2 775）。
   ⇒ 按组内配对训练**没有**提高组内一致率，只是丢了全局分辨力。

**主假设（UNTESTED，按 §7b 第 3 条）**：0.6966 是这批标签在组内那 178 对上的天花板
（三条损失完全不同、权重完全不同，给出同一批 124 对），剩下 54 对大概是"两个候选真实回报
几乎一样，差的那点来自仿真细节而非决策质量"。若是这样，继续调损失函数不会让它上升——
要么把对照做得更干净（同一父状态、只差一个动作、其余全部对齐），要么承认这部分在 emulator 里不可学。

**代价与纪律**：默认仍是 `--loss mse`，`bundleHash=49faa0a84e7cd0de…` 与改动前**逐位相同**；
`plan-model-reading` 仍 `gain=115274.6/121399.9`、`certify-model` 仍 `WorseThanBaseline`。

### S5 · 时间轴阶段图：让"血量轴"第一次可以被表达

**为什么（用户要求 + 本仓实测两条，方向相反，都要照顾）。**
- 实测：m2s 的 `untargetable` 边界**是绝对时刻，不是血量轴**——18 份 parse 的首个边界落在 89 000…90 144 ms
  （跨度 1 144 ms），而击杀时长 466 749…573 270 ms（跨度 106 521 ms）；`corr(击杀时长, 首个边界) = −0.118`；
  边界发生时的 boss 血量在 6 %…95 % 之间乱跳。
- 但用户指出的形态**在别的副本上成立**：阶段由血量触发、阶段内的机制是相对偏移。
  现有的 `FightSchedule` 只能表达绝对 `StartMs/EndMs`，没有"触发器 + 相对偏移"这一层，
  所以那种副本**根本没被表达过**——不是"判定了它不是血量轴"，是"没有语言去写它"。

**落点（新类型，不硬塞进 `FightSegment`）。**
- `test/AEAssist4.Simulation/FightPhase.cs`：`FightPhaseTrigger` =
  `Time{AtMs}` / `HpBelow{Percent}` / `AbilityCast{ActionId}` / `ActorSpawn{NameId}` / `VoiceLine{Text}`；
  `FightPhase { Name, Trigger, Scripts[] }`，其中每个 `Script` 是 `{ OffsetMs, DurationMs, FightWindow, TargetObjectId }`
  ——**相对该阶段起点**。
- `FightSchedule` 增加"按阶段展开"的入口：给定一条血量/读条/刷怪时间轴，把相对脚本展开成绝对段，
  再交给既有的 `WindowAt`。**展开结果必须可与手写的绝对时间轴逐段对账**（这是迁移的验收方式）。
- 数据侧：`tools/AEAssist4.BardAI.Data` 已有 `axes`/`buffs`/`facts` 三条管道；
  新增按 95/85/75/65 分位抽同一副本 parse，量"血量阈值跨越点 → 其后最近一次窗口变化"的**偏移稳定性**，
  稳定 ⇒ 生成阶段图；不稳定 ⇒ 输出待人工校正的清单（不猜）。

**验收。**
- 用 m2s 反向验证：把 18 份 parse 展开成阶段图，**展开后的绝对段必须与现有 `m2s.json` 的绝对段一致**
  （它是时间轴副本，正好当夹具）。
- 合成一个血量轴副本夹具（阶段 1 到 70 % 血 ⇒ 阶段 2 的偏移 8 000 ms 不可选中），
  有阶段图时爆发不在窗内交出，去掉阶段图后回到窗内（与 W4a 的因果可见性同一条判据）。
- 三场保真度在"时间轴缺席"时逐位不变；新读数在缺席时显示 0 而不是"看起来正常"。

**不做。** 不改 `config/fidelity-thresholds.json`；不把"血量轴"的实现当成"所有副本都是血量轴"。

#### 已落地（2026-11-03）：类型、展开、轴文件解析、7 条用例

三件事分开了做，因为它们的失败方式不同：
- **类型与展开**（`test/AEAssist4.Simulation/FightPhase.cs`、`FightPhaseExpansion.cs`）：
  `FightPhaseTriggerKind` 五档、`FightPhaseScript(OffsetMs, DurationMs, Window, TargetId)`、
  `FightPhase`、`FightPhaseGraph`（构造时查重名 + 逐条 `Validate`）、
  `FightPhaseResolution`（阶段名 → 起点毫秒）、
  `FightPhaseExpansion.ToSegments` / `ToSchedule` / `Matches`。
  **三条拒绝**：缺阶段解析、负起点、展开后重叠——都抛，不猜也不合并。
  "不猜"是本步最重要的一条：半张图展开出来的窗口比"完全没有轴"更危险，
  世界会按缺段的表翻转可选中位而读数看起来正常（第 74 条同一类失败）。
- **轴文件**（`test/AEAssist4.Simulation/Schedules/FightScheduleFile.cs` 的 `schedule.phases`）：
  `"phases": [{ "name", "trigger": { "kind": …, 各带一个键 }, "scripts": [{ "offsetMs", "durationMs", "window", "targetId"? }] }]`。
  每类触发只收自己那一个键（`atMs` / `hpPercent` / `actionId` / `nameId` / `text`）——
  多写一个键等于"以为填了另一类"，而展开时那一类不会被读到。
  `Phases` 为 `null` 表示"这份轴不是阶段化的"，与"空图"刻意区分：
  空图会让展开交出空表，缺席要走原来那条绝对段的路。
  `src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineScheduleReader.cs` 的
  `EnsureOnlyProperties` 加上了 `phases`——否则写轴的人把阶段图与这次标定的绝对段写在同一个
  `schedule` 里会被当成拼错字段拒掉。
- **用例**（`test/AEAssist4.CombatRoutine.Tests/Bard/FightPhaseTests.cs` 7/7）：
  相对偏移按两份解析整体平移、m2s 逐段往返、缺解析必抛（并断言错误消息里带缺失阶段名）、
  血量轴夹具的因果可见（快 90 000 / 慢 160 000 两份日志在不同时刻命中同一个偏移，
  而绝对段写法只在其中一份里命中）、重叠必抛、触发校验、
  **轴文件里的血量轴阶段图读出来再展开**（同时钉"没有 `phases` 时是 null"）。

**仍未做**：`Phases` 还没有接到 `FightSchedules` / `SimulatedCombatWorld` 的消费侧
（世界目前只吃展开好的 `Schedule`）；数据侧的 95/85/75/65 分位抽样与偏移稳定性分析未开始；
三场保真度"时间轴缺席时逐位不变"尚未随本步重测。

### S3b-① · 开关层（2026-11-03，已落地）

用户第 ① 条要的是**策略分两层**：第一层（开关层）只回答"现在在不在爆发窗里"，
第二层（行为策略）在窗外天然不交放浪神 / 双 buff / 猛者 / 纷乱。

**为什么值得单独做一层**：窗外交出去的乘区状态没有任何东西可乘——猛者、战斗之声、
光明神的全部价值都在窗外之后的 GCD 上，纷乱箭的价值在下一发辉煌箭。窗外交 = 纯损失一次复唱。
这不是"省时间"的剪枝，是**语义上不该进候选域**。

**判据（`BardBurstSwitches.IsSwitch`）**：零威力能力技 + 至少一条 `side=="self"` 的施挂状态
+ 其中不全是歌。**刻意不按"状态是不是乘区"判**：`107 barrage` 挂的是 128/3862（辉煌箭 proc），
两者都不在 `BardDamageModifiers` / `BardRateModifiers` 里，但确实是爆发开关。
按这个形状推出来的四个开关是 `101 raging-strikes` / `107 barrage` / `118 battle-voice` /
`25785 radiant-finale`，三首歌全部排除——名单从事实表推，不写死。

**窗的开合（`BardBurstWindow.IsOpen`）**三条按序：
① 身上挂着任何一条开关状态 ⇒ 开；② 所有开关都在复唱里 ⇒ 关；③ 否则（有开关转好了）⇒ 开。
第三条就是"欠着的那一窗"，它让"关爆发一段时间后恢复"在**下一帧**就成立。

> **引用块保留一条被 `--ai-run` 当场否决的实现。** 第一版按队友支援窗的相位
> （5~30 秒、120 秒一轮）算窗，在 `timed-burst` 阶段（热键关爆发 60 秒、阶段长 120 秒）
> 解除时相位正落在窗与窗之间 ⇒ `--ai-run: 临时关爆发到点之后没有恢复（没有出现任何爆发开关）`。
> 换成"战斗已过时间"锚定同样失败：六个阶段各自 `SetupCombatRun` 重新计时。
> 教训：**没有一条全局周期能假装知道"该不该开爆发"**；场景化相位（0s/150s 进、30s/180s 退）
> 是每个副本的时间轴事实，属于 S5 的阶段图。

**极性（`PlannerState.BurstWindowKnown`）**：`false` ⇒ 按"窗开着"处理。教师、内核测试、
离线标签都不填这个字段；反过来会在一天之内把四个爆发开关从每一行训练数据里剪掉。

**门放哪**：只放**候选域**（`CandidateActions`），不放进 `IsLegal`。窗外的开关完全合法
（玩家手按照样打得出去），与归属门 G14 同一条理由。用例 `OutsideTheWindowSwitchesLeaveTheDomainButStayLegal`
同时钉住两件事，并带反向对照（窗开时开关必须回到域里），否则"域永远是空的"也能过。

**读数**：`--ai-run` 六阶段全通且**逐位不变**（`free 20620 / burst-off 18065 / dot-off 19755 /
banned 16400 / timed 19660 restored=4 / pull early=0`）。重训后 `bundleHash` 与落地前**逐位相同**
（`49faa0a8…`），`plan-model-reading` 仍是 115 274.6 / 121 399.9 = 95.0 %。
**这不是"开关层没用"，而是它按设计不参与**：教师状态的 `BurstWindowKnown` 是 false，
窗外的行根本没有被剪；而 120 秒战斗里四个 110~120 秒复唱的开关让窗几乎恒开。
真正的收益要等 S5 的阶段图把"0s/150s 进、30s/180s 退"写成场景事实才会显形。

#### 已落地（2026-11-03）：时间轴上的爆发时段接管开关层

上节最后那句"要等场景事实"在这一步接上了。副本的轴里**早就有**这个字段——
`schedule.burstWindows`（`TimelineBurstWindow(StartMs, EndMs, Allowed|Forbidden)`，半开区间）
从 schema v2 起就在文件里，`m1s.json` / `m2s.json` / `lindwurm.json` 也都写着它。
但 `Select-String` 全仓只有训练器的 `DecisionStrata.DeclaredBurst` 读它做统计，
**策略侧一个字都没读**——于是用户那句话在 ACR 里根本没有落点。

四处改动，缺一不可：

1. `BardTimeline` 收下这份声明（构造第 5 参 `burstWindows`，`HasFacts` 一并算上），
   并给出 `bool? BurstAllowanceAt(long nowMs)`。**返回值是三态不是布尔**，判据四条：
   ① 没声明 ⇒ `null`（调用方退回既有判据，无轴路径逐位不变）；
   ② 命中 `Allowed` ⇒ `true`；
   ③ 命中 `Forbidden` ⇒ `false`，且**压过同段的 `Allowed`**——写轴的人用它表达"这里在演出/机制里"；
   ④ 声明了但这一刻没命中 ⇒ `null`。**第四条是最容易写错的一条**：写成 `false`
   等于宣布"没写到的时段全场不许开爆发"，没写全的轴会把策略锁死，而读数上看起来像"策略变笨了"。
2. `BardTimelineAdapter.From` 与训练器的 `BardEpisodeRunner.ToTimeline` 都把它传下去——
   训练器不喂同一份，episode 里的策略就看不到爆发时段，离线与在线又分叉。
3. `BardPlannerBridge.Project` 的开关层从"状态自己回答"改成两级：
   `state.InBurstWindow = observation.Timeline.BurstAllowanceAt(...) ?? BardBurstWindow.IsOpen(in state);`
   **顺序不能反**：场景事实优先，时间轴没说话才退回状态自己的答案。
4. 新增 5 条用例（`test/AEAssist4.CombatRoutine.Tests/Bard/BardBurstWindowFromTimelineTests.cs`）：
   三态判据各一条（含"允许与禁止重叠时禁止优先"）、一条"声明真的写进了规划起点"
   （只差一份爆发时段的两臂，`InBurstWindow` 必须不同）、一条端到端
   （30 秒战斗、前 12 秒禁止：**禁止段内一发开关都没有**，**12 秒之后至少有一发**）。

> 最后那条用例的第一版是红的：`action 101 was submitted at 3200ms, inside a forbidden burst window`。
> 原因不是判据，而是**夹具自己没喂轴**——`EpisodeOptions.FeedTimeline: false` 让
> `BardEpisodeRunner` 把 `BardTimeline.Empty` 塞给策略，桥那一级自然读到 `null`。
> 这条红的价值正在于此：它证明"桥确实只在时间轴说话时改口"，而不是自己编。

**读数**：`--ai-run` 六阶段仍全通且逐位不变（`free 20620 / burst-off 18065 / dot-off 19755 /
banned 16400 / timed 19660 / pull early=0`）——因为三条随仓的轴文件里 `burstWindows` 目前都是**空数组**，
"没声明"走的是第 ① 条。`Planner` 822/0、`CombatRoutine` 1629/0（`-method-` 排除两条既有红）。

#### 正列表 / 负列表：同一份声明有两种含义

上面那段写完之后立刻发现第 ④ 条判据**实现错了**，而错误恰好让用户那句"30s 退"执行不了。

两份实现都试过，都不对：

- **一律 `null`**（只承认命中）：轴**只能加上许可、不能收回许可**。写了
  `Allowed: [127 000, 144 000)` 之后，策略在 60 秒自己开一轮仍然完全合法——
  "0s/150s 进、30s/180s 退"里的**"退"根本不存在**。
- **一律 `false`**（没命中就关）：只写了几段 `Forbidden` 的轴会把整场锁成不许开爆发。
  读数上表现为"策略变笨了"，而缺陷在判据的生效范围（第 74 条同型）。

正确的分界是**这份声明是正列表还是负列表**：

| 写进轴里的 | 含义 | 没命中的时刻 |
|---|---|---|
| 有 `Allowed` | 点名爆发就在这几段 | `false`（窗外的窗口是关着的） |
| 只有 `Forbidden` | 除了这几段哪都行 | `null`（退回开关表自己的答案） |

两条 `Forbidden` 都压过 `Allowed`：重叠时"这里不许开"是更硬的一条。
对应两条用例 `AnAllowedListClosesEverythingOutsideIt` / `AForbiddenListLeavesTheRestUnknownRatherThanClosed`，
以及一条重叠用例。**写 `Allowed` 会收紧开关层**，所以轴文件里写它之前先确认那几段确实是爆发时段。

#### 已落盘（2026-11-03）：三场的爆发时段来自 73 份 parse 实测（数据源从队友改成诗人自己）

数据不在别处，就在同一批 `events.jsonl` 里。**第一版取错了信号**：我用队伍爆发
（战斗连祷 / 战斗之声 / Divination / Radiant Finale / 两首歌）的 `applybuff` 当锚点，18 份 parse
按"相邻两次间隔 > 20 秒即另起一波"分组只得到 10/18、9/18 的覆盖，且五波之间**互相重叠**——
队友的爆发窗是各自独立的 20 秒，不同队伍的开法差 39 秒，它不是一张时间表。

**改成诗人自己的四个开关**（`101 raging-strikes` / `107 barrage` / `118 battle-voice` /
`25785 radiant-finale` 的 `cast` 事件）之后，覆盖与整齐度是另一个量级：

| 副本 | parse 份数 | 波数 | 每波覆盖 | 每波首交跨度 |
|---|---|---|---|---|
| `m1s` | 20（`v2-101-*`） | 5 | **20/20 每波** | 3.7 – 7.6 s |
| `m2s` | 20（`v2-102-*`） | 5 | 20/20、20/20、17/20（+3/20 零散）、20/20、18/20 | 3.1 – 16.6 s |
| `lindwurm` | 33（`v2-*`，40 份目录里 33 份带诗人） | 4 | **33/33 每波** | 3.9 – 7.5 s |

**这本身是一条独立结论**：高难里"什么时候开爆发"是队伍层面的共同决定，不是每个人的即兴；
3.7 秒的首交跨度说明他们同意在**哪一波**开，但四个开关是**逐 GCD 陆续**交出的。

**窗口推导规则（三场同一套）**：`start = floor100(簇最小 − 200)`，
`end = floor100(簇最大 + 20 000)`。那 20 秒尾巴不是凑的——`GeneratedFacts` 里
`101` / `118` / `25785` 的持续时间**都是 20 000 ms**，所以尾巴必须覆盖到"最晚交那一下之后整个收益期"。
`lindwurm` 第四段被 `lengthMs` 裁到 390 000（窗口不许越过战斗终点，装载器会直接拒）。

**第一版窗口太窄，读数掉 337 点（这条是本节最该记的）**：先按"簇最小 − 200 到 簇最小 + 20 000"
写过一版，`eval --suite=reference` 聚合从 26 240.77 掉到 **24 591.88**；改成簇最大起算之后回到
**26 530.06**。原因是窄窗**裁掉了合法决策**：窗外禁止开、窗内又来不及，于是那 3.7–7.6 秒里
晚交的那一半被系统性丢掉。**先量后断**——同一份数据两种窗口差 1 938 点，说明"窗口"这个声明本身
就是策略输入，和阈值一样不能凭直觉定。

| 副本 | 写入的 `burstWindows`（全部 `allowed`） |
|---|---|
| `m1s` | `[1400,25400)` `[123500,149100)` `[244300,269300)` `[365100,390200)` `[485100,513000)` |
| `m2s` | `[2000,25400)` `[122600,159500)` `[243600,267900)` `[390900,418700)` `[511800,541500)` |
| `lindwurm` | `[1000,25200)` `[122200,146700)` `[242400,270300)` `[363300,390000)` |

**读数（决定性，两次跑逐位相同）**：

| 量 | 无 `burstWindows` | 有（窄窗） | 有（本版） |
|---|---|---|---|
| `eval --suite=reference` 聚合 | 26 240.77 | 24 591.88 | **26 530.06**（+289.29） |
| `eval --suite=selection` 聚合 | 24 928.96 | — | **25 011.88**（+82.92） |
| `lindwurm` `partyBuff` | 9 456 | — | **10 640**（+1 184） |
| `m2s` `partyBuff` | 13 591 | — | 12 506（−1 085） |

`lindwurm` 涨的 1 184 是**五原则第 1 条第一次出现可测的读数**：声明第三波 `[242400,270300)`
之后，规划器不再在 242 秒之前把三个自身增益交出去，于是它们落进队友增益窗而不是打在前面。
`m2s` 的 `partyBuff` 掉 1 085 是同一机制的镜像：那场的第二波 `[122600,159500)` 比队友窗更宽，
规划器会选更早的时刻。两场一涨一跌、净 +289，**不声称"变好了"，只声称"变的是爆发时刻"**。

**保真度逐位不变**（必须验的一条：`burstWindows` 只影响策略的候选域，fidelity 的重放是
"照着日志的时序打"，不吃候选域）：

| 副本 | `casts.canonical.rate` | `strict.recall` / `precision` | `dot.rate` | `dot.allTargets.rate` | `buff.rate` |
|---|---|---|---|---|---|
| `lindwurm` | 0.9981490829547367 | 同值 / 1 | 1 | 1 | 0.9868421052631579 |
| `m1s` | 0.9979521310636119 | 同值 / 1 | 0.9584905660377359 | 0.8564437194127243 | 1 |
| `m2s` | 0.9938084573837439 | 同值 / 1 | 1 | 0.9194476409666283 | 0.9897959183673469 |

三场与写入前**逐位相同**，`gate` 全部 `pass`。

`--ai-run` 六阶段全通且读数未变（`free 20620 / burst-off 18065 / dot-off 19755 /
banned 16400 / timed 19660 restored=4 / pull early=0`）；重训 `bundleHash=49faa0a8…` 与落地前
**逐位相同**（教师侧 `BurstWindowKnown == false`，不参与）；`Planner` 822/0、
`CombatRoutine` 1630/0、`-Tier std` 九项全绿。

**仍未做**：`BardCandidateGate.IsBurstWindowOpen`（旧判据，被恢复控制器与 resolver 用）还没接
这条声明——一次改两个决策者会让读数无法归因；`m2s` 的第二波跨度 16.6 秒明显大于其他波，
原因没查（疑似两支队伍的第二波起点不同，一处 122.8 秒一处 139.4 秒）。

### S3b · DoT 价值：两种实现都被否决（2026-11-03）

用户第 ② 条要求「buff 增益后的当前与未来收益 × 未来生效率 − 被覆盖的收益」。
本轮把两种落法都试了一遍，读数都不许通过，记在 `docs/ai-acr/negative-results.md` 第 88 条。

| 落法 | 端到端 `gain` | `dot` | `iron-jaws` | 判据 |
|---|---|---|---|---|
| 基线（未做） | 115 274.6（95.0 %） | 3 025 | 3 / 17 | 全绿 |
| 势函数差分 `φ(after) − φ(before)` | 117 243.7（99.06 %） | 4 815（拉满） | **12**（spam） | 七条红 |
| 显式扣除被顶掉的跳伤 | 112 893.4（91.4 %） | 3 125 | **2 / 17** | 一条红 |

**两种错法是对称的**，指向同一件事：`PassiveValueOver` 只结算**本切片** `[from, to]`，
而续期后的跳伤要等后面每一段推进边才逐跳结算，搜索在视界内看不完。于是
"刷新 = 净亏被顶掉的那段 + 本切片零收益"，"不刷新 = 亏掉整条 DoT"，两害相权它选不刷新；
势函数差分则反过来把延长出来的那段算成收益，于是永远刷新。

**下一步的落点（已是本轮结论，不是待定）**：`BardRewardModel.TickPhaseMs = 0` 的注释说明
跳伤落在 `k × DotTickMs` 这些**绝对时刻**上、与何时挂上无关，而 `RefreshDotUntil` 只改到期与快照
倍率、**不取消任何已排定的跳**。所以：

- 势函数差分 **漏计成本**（把延长出来的 45 秒算成收益）；
- 显式扣除 **虚增成本**（把没被顶掉的跳重复扣一次）。

用户说的"被覆盖的收益"只在**新 DoT 顶掉旧 DoT 且新快照期望跳伤低于旧快照剩余跳伤**时才存在，
判据是 `max(0, 旧快照剩余期望跳伤 − 新快照从 now 到新到期的期望跳伤)`——而不是
"旧到期之前的所有跳"。这条要动 `PlanStatusSlot` 的语义（把"快照倍率被无条件重拍"变成
"新旧快照的差额可读"），与 W4a 的窗口估值共用同一套生效率，属于 S5 之后的一步。

**第三次尝试的结果**：按这个判据实现了一版，`Planner` 818/0 全绿，但 `-Tier std` 仍有两条红
（`IronJawsRefreshCadenceMatchesTheMeasuredBaseline` 报 12 500 ms < 15 s，
`ReferenceSuiteTests` 聚合 24 923.30 vs 24 928.96），`--ai-run` 从 20 620 掉到 19 805。
决定性证据是 **`train-model` 的 bundle 哈希 `49faa0a8…` 与基线逐位相同**——这句差额在
248 条训练行里一次都没出现，而闭式基线从 121 399.9 涨到 121 675.2 说明它在实战里会出现：
**教师侧与被考核侧看到的不是同一本账**。

所以这项改动要**两件套一起做**，缺一不能进树：

1. 让训练集里出现"窗内挂的高倍率快照被窗外普通快照重拍"的局面；
2. 再启用差额式，并以「教师侧标签里这一项非零的行数 > 0」作为前置验收读数。

**第 1 件试过两次，都不行**（细节见第 88 条）：

- 在采样里加 `PrimeSelfBuffs` + `PrimeTargetDots`（`start % 3 == 0`）：
  `examples` 248→217、`validationLoss` 62 175→140 479、`targetScale` 554→739，
  端到端反而 95.0 %→92.9 %、`iron-jaws` 3→0。**预铺把标签尺度带偏了**。
- 顺带查明：`PrimeSelfBuffs` 在 CLI 里**从来没被调用过**（`git grep` 只命中定义与一个测试），
  这才是 `OverwrittenSnapshotValue` 恒为 0 的结构性原因。

**正确做法（下一轮起点）**：不要往采样里叠随机预铺，而是**在标签生成时对同一起点分别按
"有增益快照"与"无增益快照"各算一次**，成对进入训练集。这样它的差异只出现在被考察的那一项上，
不会像随机预铺那样同时移动链路长度、快照倍率与 `targetScale`。

三次尝试（势函数差分 / 旧到期全额扣除 / 差额式）与两次采样改动的完整读数见
`docs/ai-acr/negative-results.md` 第 88 条。

### S6 · 重跑认证并把结果写回状态表

**为什么。** S1–S5 每一步都会移动端到端读数，而凭据门是唯一能回答"到底能不能上线"的地方。
它当前判 `WorseThanBaseline` 并**什么都不写进 `artifacts/planner/cert/`**（设计行为）。

**落点。** 依次跑：`train-model` → `plan-model-reading` → `certify-model`；
十一步门禁全绿；把每一步的读数写回 `docs/plans/2026-11-01-bard-status.md` 与 `docs/ai-acr/negative-results.md`（新条目）。

**验收。**
- 凭据门 `Accepted` ⇒ `artifacts/planner/cert/` 里三件套齐全，且 `cert=` 的哈希与 bundle 对得上；
- 或者 `WorseThanBaseline` ⇒ 报告里必须有**缺口在哪一栏**（增益差多少、哪一类动作/窗口贡献不足），
  不许只写"没通过"。

## 3. 纪律

1. **一次只改一个变量，改完立刻比对逐位读数**。本仓已经有过三次"看起来对但读数逐位不变"的估值改动
   （`DotTailValue`、里程碑视界、`BuffCarryValue` 的第一版），共同点是改完没立刻比对。
2. **降阈值与验收变松是两件事**。任何阈值改动都要写明"旧值来自哪套策略、新值测自哪套策略"。
3. **不含增伤的量不能当判据**。原始威力只用于与 FFLogs 对账。
4. **`gate=pass` 不等于没退步**（第 74 条）：门槛可能比当前读数低得多，退步会被包在里面。
5. **构造性等价优先于注释**：能用类型（枚举、record、`readonly struct`）表达的约束，不要写成注释里的约定。
6. 每个阶段结束都要更新 `docs/plans/2026-11-01-bard-status.md` 的对应行与门禁表，不攒到最后。

## 4. 与本仓既有计划的接口

- **不推翻 W5 的验收**：W5 要求"冻结世界 + 三副本全场 + 配对值 + 五原则"，S1–S5 只是让到达那里的路径可测。
- **W6 的"无有效权重不启动"不变**：S1 之后凭据门仍然是否决位，且现在否决的理由更准。
- **W4a 的"时间轴进内核"是 S5 的前置**：事件表与 `IsLegal` 读时间轴已经通了，S5 补的是"用触发器的语言写时间轴"。

#### 已试过并否决（2026-11-03）：给可存资源定价

按用户第 ③ 条实现了 `BardResourceValue`（一点资源的边际价值 = 事实表里最好的那个出口的
"威力 ÷ 消耗点数"；灵魂之声 1.4、诗心 55），在 `RewardOfTransition` 里加存量差分。
读数三项全部变差，已整段撤销：

| 量 | 基线 | + 资源存量价值 |
|---|---|---|
| `--ai-run` free | 20 620 | 20 205 |
| 闭式基线 `gain` | 121 399.9 | 122 770.7 |
| 模型 `gain`（重训后） | 115 274.6 | **86 540.8** |
| `gcd` | 224 | 191 |

真因是**除数与被除数不同口径**：灵魂之声的分子被写成 `apex-arrow` 自己的 140 威力，
而它真正的回报是解锁 `blast-arrow` 的 700（前提 `owns-status 2692`）——真实价是 8.4，写了 1.4。
把它改成 8.4 也不行：那等于把 `blast-arrow` 的威力提前记在 `apex-arrow` 头上，
而那一发仍要占 GCD、仍要过自己的前提 ⇒ 与"幻影成本"同类的重复计价。

**结论：问题描述成立（资源确实没进奖励、溢出确实免费），方向不成立。**
留给 S3（整段轨迹）之后再试——那时 `apex` 与 `blast` 出现在同一段轨迹里，
"存够再打"可以被搜索自己发现，不需要外部定价。详见
[negative-results 第 89 条](../../ai-acr/negative-results.md)。

