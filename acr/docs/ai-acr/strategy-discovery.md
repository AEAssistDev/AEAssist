# 策略发现：同一条链在实战与模拟里的两个相位分支

> 回答什么问题：同一套决策链在实战与模拟里为什么走出不同分支，以及由此暴露的规则形状缺口。
> 读者：要改搜索/训练面、或要把一次实测发现变成排班项与 gate 的人。
> 不回答：逐拍该打哪个（[decision-path.md](decision-path.md)）、排班项的现行取值（[policy-values.md](policy-values.md)）、单次改动怎么判（[tuning.md](tuning.md)）、搜索旋钮的账目（[search.md](search.md)）。

## 1 实战与模拟：同一条链，两个相位分支

生产与训练共用同一份代码：候选由约束集展开、`BardExpectedGain` 定价值、`GreedyPolicy` 选最大、`SchedulePlan` 强制排班项。差别不在「规划算法」，在**输入相位**。

一次实战（`Output/Release/Log/AEAssist4/` 的 175.17 秒、无时间轴、solo、无药日志）与 `trace --schedule=free --opener=none`（150 秒）的对照：

| 每 120 秒折算 | 实战 | 模拟 `free` |
|---|---|---|
| GCD | 52.1 | 50.4 |
| oGCD | 49.3 | 46.4 |
| Pitch Perfect | 15.8 | 10.4 |
| Heartbreak | 15.1 | 15.2 |
| Iron Jaws | 2.7 | 3.2 |
| 绝峰箭 | 2.7 | 1.6 |
| 歌段 | 43.25 / 43.50 / 33.94 / 45.0 | 42.70 / 42.50 / **39.30** |
| 第二圈猛者 | 123.5 | 125.7 |

四条差距；前两条是相位根因，后两条是输入不同：

1. **GCD 基准**。世界是 `SimulatedActionTiming.GcdRecastMs = 2_500f`（`src/AEAssist4.JobPack.Contracts/SimulatedActionTiming.cs:15`），实战角色是 2415（`WORLD use` 的 `cd=2415.00`，即技能速度 1162，与 `GcdMsForSkillSpeed` 的注释逐位吻合，`:28-30`）。
2. **歌轴切点与 120 秒复唱边界重合**。`WM 43 + MB 43 + AP 34 = 120` 正好等于每首歌的复唱周期，切点按构造落在复唱就绪的边界上（`BardScheduler.TryDueSong` 判 `remaining ≤ CutLead + 800`）。判据两半分工：歌分支只重问「复唱转好没有」（配额 `SongCutRetryMs`，见 [policy-values.md](policy-values.md)），爆发项按圈搁置 `BurstStepSkipGraceMs`；`SongBlockCount` 每段搁置记一次，不按重试次数记。当前读数：`trace --schedule=free --opener=none` 是 `songLapse=0ms/0`、`noteSkipped=song:1/1`、`cut AP>WM at=120900ms due=119000ms ready=120600ms margin=-1600ms`——切早了 1.6 秒、等 1 秒重问、仍在同一个 GCD 内补上，没有整段无歌；`eval --suite=selection` 的 `floors` 全 `PASS`、`songLapse=0ms`。
3. **起手资源**。实战开局 `soul=65`（上一场遗留）→ 4 发绝峰箭；模拟从 0 开始 → 2 发（`3g100` 3 发）。
4. **药水与时长**。模拟世界默认给了可用药水（`49235` 于 6.2 秒），生产侧 `BardPotionRule.IsConfigured` 未配则永不喝；且 `free` 场景钉死 150 秒，`--episode-ms` 不覆盖。

## 2 两边的共有缺口（不是「模拟器没学到」）

这几条在生产与模拟里一模一样，属于规则本身的形状：

| 缺口 | 现状 | 机制 |
|---|---|---|
| PP 单层即交 | 实战 23 发、模拟 13 发，绝大多数 1 层 | 档位 `BardPotencyScalings.cs:48-57` 1/2/3 层 = 100/220/360；排班面没有「持层」项 |
| DoT 快照不覆盖团辅窗 | 续期由 `RefreshSlotGain`（快照差价）判，free 轴 IJ = `22.7s@1.48 / 65.2s@1.01 / 107.9s@1.00 / 138.9s@1.40`；`1.00` 桶 27.6 %、`≥1.15` 桶 43.7 % | 倍率值钱才刷，排班项仍 `null`；起手窗头由 `--target-burst-gcd` 决定（默认 3 ⇒ 队伍窗 [7.5, 27.5)） |
| 首条 DoT 早于猛者 | stormbite 0.00、caustic 2.38，猛者 1.46 | 逐帧贪心不推后一步，看不见「先猛者，这条 DoT ×1.1」 |
| 爆发锚在歌轴起点 | 猛者 1.46，团辅窗从 5 秒开始 | 无时间轴时 `_cycleAnchorMs` 取 WM 落地（`BardScheduler.cs:101`） |

DoT 那条与 [negative-results.md](negative-results.md)（「靠挑时机买覆盖，这个自由度不存在」）是同一个结论：不是没想到，是**没有被排班化成必然**——所以它没有做成排班项，而是做成估值判据（倍率值钱才刷）。

## 3 现行目标函数与观测读数

**目标函数**：`ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120_000`，`RatedPotency = Σ 威力 × 增伤倍率 × e`（增伤倍率取世界结算的快照：猛者 1.15、队伍支援 1.15、光明神尾声 1.02–1.06、药水 1.10 等；`e` 是暴击/直击的期望发动系数，直伤取结算当帧、DoT 每跳取施加时的快照），不含信念 / DoT 速度。定义见 [objective-v4.md](../contracts/objective-v4.md)，`EpisodeResult.ObjectiveValue` 是唯一实现；objective-v3（只含增伤）与 v2 的读数不可比。

硬下限 `加权 objective + worst-case + 方差惩罚 + 硬下限（dotUptime / songLapse / weaveDenied / noteSkipped.song）` 默认 advisory（只打 PASS/FAIL 并点名场次，`--fail-on-floors` 才阻断）。`phase` 族三根轴都带适应度压力：目标函数看得见倍率，团辅窗平移会改世界伤害、也会改 `RatedPotency`（v3 时期的 `phase` 读数 `mean=28 737.15`、`worst=28 391.62`、`stdev=203.86` 已随换尺子作废；v4 现取 30 039.42 / 29 602.98 / 248.42，报告打 `phase axes fitness=gcd,dot,party`）。`Selection` 五场是跨代尺子，只读 audit 另设。

`trace`/`eval` 的观测读数（写进 `BardProbeTracker` 与 summary）：

| 读数 | 定义 |
|---|---|
| `songLapse` | 每次无歌时长、次数、断在哪个切点 |
| `recastMargin` | 切点 due 与该歌复唱就绪的差 |
| `dotSnapshot` | 每条 DoT 按倍率桶（1.0 / 1.15 / 1.15×1.15）的覆盖率 |
| `ppStacks` | 每次 PP 的层数分布（取施放前一帧；不做溢出层数） |
| `coda` | 每次 RF 的 Coda 数与 Encore 档位 |
| `buffOverlap` | 猛者/BV/RF/药 与团辅窗的交叠秒数 |
| `lockPerAction` | 逐动作 `(peak, spanMs)` |
| `weaveDenied` | 容量门拒绝的帧数与被拒动作 |
| `noteSkipped` | `NoteSkipped` 调用次数（含 grace 内重试），按歌/爆发分组 |

## 4 已搜过的维度与结论

| 维度 | 事实依据 | 结论 |
|---|---|---|
| 团辅顺序与错位 | 猛者 1.15/20 秒、RF 1.02–1.06、药 1.10/30 秒 | 槽位现为 `101@0 / 118@1 / 25785@1 / 107@3`；`4⁴ × 2⁴ = 4096` 格点（`acr/config/search-space-burst-head.json`，四维 `GcdOffset` × 四维 `WeaveSlot`）在加权尺子上扫完，冠军 +0.30 %，三集 20 副本配对 +0.22 %／+0.02 %／+0.61 %（合计 +0.2225 %、p = 0.0027）⇒ 已采纳为新默认；详见 [negative-results.md](negative-results.md) 的 T4.2 与 P5.2 节 |
| 窗尾 DoT 快照 | 快照锁 45 秒，窗尾刷 = 45 秒 × 1.15 | 由快照差价判据回答（`RefreshSlotGain`，排班项仍 `null`）：判的是倍率差价，「窗尾」这个位置不再是输入 |
| PP 持层 | 100/220/360（凸：边际 120 → 140） | 旧的两标量 gate 已否证（T4.4：selection 五格全负、`reference-101` −0.038 %）；S4 改成 `Decision/PitchPerfectHoldRule.cs` 的**默认开启机制**（按档位曲线 + 歌剩余 + 目标可打判，接在 `GreedyCandidates.Collect`），删掉整条开关链。三集 20 副本配对 `+1.0961 / +0.5373 / −0.4522 %`（合计 +0.5442 %、`p = 0.00013`）、selection +0.314 %；`reference-102` 仍负，留作下一轮轨迹耦合问题。见 [negative-results.md](negative-results.md) 的 S4 节 |
| 歌序重排（AP 进爆发窗） | Muse −4%/层；歌 45 秒、复唱 120 秒 | 43/43/34 是当前排班；重排未被搜索覆盖（`songAxis` 是 search 的一维） |
| 爆发包只包最强 GCD | Encore 1100、Refulgent 700 | 没有「窗内 GCD 排序」层，靠 rollout 计划给出 |
| weave 让位 | 每 GCD 2 发、槽 1/2/3 | 容量门 `BardResolver.MaxWeavesPerCycle = 2`（`Runtime/BardResolver.cs:52`） |
| 目标消失/走位提前量 | `TargetLifeEstimator` 已有 | 只在恢复路径用 |
| 多目标 AoE | >2 目标规则已有 | 单人木桩不触发，`--suite=reference` 的 m2s 轴才走 |
| 药水换时点 | 30 秒覆盖 20 秒窗+尾 | `BardPotionRule` 判起手期望，`--opener-potion` 可换 |

死亡/复活不在本表：它是**被动输入**，归 [recovery.md](recovery.md) 与死亡场景族，不当策略基因。

## 5 S6 真机复核（2026-11-23）：四条细节为什么没被自主迭代出来

> 回答什么问题：205 秒真机（134 发、0 ERR）确认的四条人工可见细节，各自落在当前训练闭环的哪一层之外；以及要动它们得按什么顺序动哪几层。
> 不回答：逐拍该打哪个（[decision-path.md](decision-path.md)）、单次改动怎么判（[tuning.md](tuning.md)）。

### 5.1 四条确认（读数与直接原因）

| # | 真机读数 | 直接原因（代码锚点） | 历史裁决 |
|---|---|---|---|
| 1 | 第 4 个 GCD 重复 `caustic-bite`：GCD2 `22632` → GCD4 `27465`（4833 ms 重打），而决策帧 `t=27258` 的 status 明确 `1200:41729:40:s`（挂着、剩 41.7 s） | `BardExpectedGain.RefreshSlotGain`（`Decision/BardExpectedGain.cs`）只按倍率差价计价、`ExpiryCost`（:348-394）只对剩 ≤ 1~2 个 GCD 槽的快掉光 DoT 计价 → **顶掉 40 s 存量是零成本**；且 GCD4 时刻猛者 125 已落地（`26296`）、战斗之声 141（`28792`）与光明神 2722/2964（`29461`）未落地，重拍快照只吃到猛者 | `negative-results.md:248`「缺口在算术，不在新增分支」、:303 单步估价对提前补 DoT 必然偏乐观 |
| 2 | `iron-jaws` 全场 **0 次**（178 处命中全是 `WORLD cd` 技能枚举）；两条 DoT 靠每 43~44 s 各自单挂维持、相位错开约 7.2 s，无 IJ 强制对齐、无窗尾提前刷快照 | 四重：`SchedulePlan.cs:33 BurstHeadHold=[3560]`、:73 `WindowTailDot=null`（T4.3 六格全同、`reference-101` 20/20 逐位相同、合计中位 0 p=0.66 否证）、`RefreshSlotGain` 平倍率时 Δ=0 使 IJ 只值直伤 100 < 填充 220、`BardSafetyPolicy.cs:70-76` pinned 分支「事实上从不触发」（`checks=17489 fires=0`） | gene miner 6 条 `gcd dot>*`（`negative-results.md:716-719`）合计可评 93/323 条、regret 12 418.854/29 047.107 = **42.8 %**，h24 仍全部可评，判定「模型视野截断造成的低估，要等 M4 的 DoT 排班/优先级机制」 |
| 3 | `heartbreak-shot` 22 发里 **19 发落在三 buff 全交叠窗外**（窗内仅 `30559/40849/159176`；全交叠连续区间只有 `[29461..45946]` 与 `[149599..166534]`） | `BardExpectedGain.cs ResourceDelta` 只认 Apex（:258），全包 `Heartbreak` 无消费者 → 没有「攒到全 buff 窗」的估值项 | `negative-results.md:105-108`「扣住九天连箭与碎心箭」三集配对 `reference-102 −0.525 %`（0 正 20 负）、`reference −0.101 %`、`reference-101 −0.827 %`，合计 **−0.439 %（p=0）**——**这条方向已被否证，不是没想到**；:188「对齐率真要提，提高的是这条 KPI 而不是威力」，参考侧 20 份 parse 窗内占比也只有 10.4/49.4 发 |
| 4 | `empyreal-arrow` 第二 oGCD 槽可插却延后：ea[3] ready `53308`/cast `54673`（+1365 ms），就绪所在周期 14 `[51612..54025]` 是 **0 个 oGCD 的空周期**；ea[10] 同样（ready `165409`/cast `166435`/cycle63 空）；另一次 `132344→150409` 漂移 **18065 ms > 2 s** | 不是 600f 与 590 的差，是容量/槽位闸门：`BardResolver.cs:52 MaxWeavesPerCycle=2`、:460-468 `RemainingWeaveCapacity<=0` 早退、`BardScheduleArbiter.cs:24 MinWeaveSlotsToYield=2`、`ExecutionWindowGates.cs:27` Asap/SecondHalfOpen、`PitchPerfectHoldRule` 剔除 PP | `negative-results.md:715` D03 `empyreal-arrow>sidewinder` +0.717 % 但 `burst-locked −16` 否决；`MaxWeavesPerCycle=2` 是已搜维度结论 |

执行链路本身零故障：134/134 accepts、`misses=0`、GCD 2019~2420 无 >2800 ms 卡顿、PP 攒层 9 发里 8 发 `repDelta=-3`、`blast-arrow` 3 发（不再浪费 2692）、`songProc source=ea` 8 条（S1 探针修复生效）。S6 唯一未满足项仍是 `Log/debug-rpc.json` 发现文件缺失。**这四条不是提交/确认链路故障，是决策层面的形状缺口。**

### 5.2 为什么没被自主迭代出来：四个边界同时成立

- **搜索面写不出组合维度**：`StrategyGenome.cs` 31 维声明 / 15 维可搜 / 16 维 pending；`SearchPoint.cs:14` 是 `Dictionary<SearchKnob, long>`（只能标量）；`opener-policy.sequence`（`StrategyGenome.cs:205-210`）、`dot-policy.anchor/lead-ms/min-remaining-ms`（:189-191）、`weave-policy.slot-preference`（:210）全 `ForPending`，`StrategyGenomeSpace.cs:80-83` 对 pending 维直接抛 `InvalidDataException`（主动拒绝参与搜索）。`acr/config/search-space*.json` 全是时机标量或槽位序号。这四条细节要的是「组合动作 / 序列 / 逐窗排序」，不是换一个时机标量；`search.md:19` 已写「逐旋钮下降找不到『两个旋钮必须一起动』的收益…当前没有这条路」。
- **尺子不归因局部损失**：`objective-v4.md:15` `ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120000` 是整场单标量、:38「目标里没有塑形项」；`evaluation.md:69,71` 24 条代理 KPI 全 `judge=none`，只剩 `control-violations>0` / `dot-uptime<0.95` 两条硬项；:46 `empyreal-drift` 单次 >2000 ms 才计、:47 `first-use-offset` 是诊断线。**一个被浪费的 GCD、一发延后的 EA、一发窗外的 HB，都不会单独进目标**；`evaluation.md:190` 试过加塑形项，结果 DoT 覆盖 98.7 %→90.6 %、总分 −3.01 %，被刷高。
- **世界缺效果落地这个事实**：（**2026-11-23 当时的口径**；S1 换代已补上，见本文 §5.6 与 `negative-results.md`「S7 状态落地换代」）`test/AEAssist4.Simulation/SimulatedCombatWorld.Action.cs:294-307` 当时状态同帧立即生效，只有 `RefreshOnlyGraceMs = 1_900` 这个未认证过渡补丁；**没有服务器固定 0.3 s + 网络的效果落地延迟**，`BardStateProjector.cs:286-331 ProjectInFlight` 也没有「已提交效果待落地」槽位。依赖精确 buff/DoT 相位的策略（问题 1/2/3）在模拟里根本没有可学的信号；`negative-results.md:205` `solve response` `written=no` 要先做「队友跟着我们爆发」这条世界事实，:214,217 支援窗对策略不可观测。
- **训练产物靠手工写回编译默认值**：`tuning.md:38,40` 搜索接受只是提案，采纳值手工写回 `SchedulePlan.Default` / `BardPolicyParameters.Default` 再编译；判据本体是「改代码分支」而不是「换一个旋钮值」。`workflow.md:9`「顺序不能换——尺子是可训面的前置，可训面是数据的前置，数据是世界的前置」、:113 逐副本配对 Δ + 符号检验、:116 KPI 只做审计、:123「必须存在的机制直接默认开启，不做成开关」。

一句话：不是「策略漏了四条规则」，是**四条细节都落在当前闭环的表达域之外**。历史上它们大多已经被发现并否证/挂起（:108 HB 否证、:248 DoT 算术裁决、:716-719 gene miner 等 M4、:715 D03 否决、本文 §2 :42「不是没想到，是**没有被排班化成必然**」），不是没看见；`negative-results.md:466,470` 把它归为「那一类决策不是换序能表达的 / 离开换序这一族」，:303,305 归为「得让估价看见下一次续期落在哪，即多步而不是单步」。

### 5.3 0.3 s 固定延迟：一条真实的 S1 世界事实，不是拟合量

- owner 2026-11-23 确认：游戏服务器在正常网络延迟之外，对所有技能 `use` 后添加的 buff/效果额外加 **0.3 s 固定延迟**才落地。本次 `use → WORLD status 首现` 实测 `caustic-bite 1408 / stormbite 1370 / raging-strikes 596 / battle-voice 663 / radiant-finale 702 / barrage 78 ms`；散布 78~1408 ms 主要来自 `intervalMs=1000` 探针采样与状态刷新帧，**不是延迟本身在变**；世界模型该建的是固定 0.3 s 机制常量，不是这串散布。
- **与 §26 的区别**：`negative-results.md:65-70` 否证、整套回退的是「拿一个与真实因果无关的**拟合量**去凑 1.9 s 宽限的洞」（当时语料只有事件到达时刻、没有逐发 cast 的因果链）；owner 给的是**服务器真实机制常量**。两者不是同一件事，不能拿 §26 否定它，也不能靠继续放宽限把它顶上。
- **对四条细节的影响**：有落地延迟，才有「团辅落地前一拍重拍快照是亏的」（问题 1）、「IJ 该在 buff 生效期间刷」（问题 2）、「HB 该攒到全 buff 交叠」（问题 3）这些相位判据的可学信号。**但 GCD4 那发不是延迟导致误判 DoT 缺失**：`t=27258` 决策帧明确看到 1200 挂着剩 41.7 s，真因是估值没给「顶掉 40 s 存量」计价。
- **边界**：作为世界实现常量不进 `MechanicsProfileHash`（只覆盖动作表字段），`TrainingWorld.RequireDeployable` 仍放行；但**改世界时序会改所有读数** → `objective-v3.md:50-52` 旧基线整体作废，必须 S1→S3 换代重取。当时状态（2026-11-23 S6 轮）：**未建模**，本轮只把事实、读数与边界写进文档（`docs/ffxiv-pve-combat-timing.md`、`acr/docs/ffxiv-brd-pve.md`、`docs/combat-routine-simulator-fixtures.md`）。**S1 换代（下一轮，见本文 §5.6 / `negative-results.md`「S7」）已建模并重取全部基线**：固定 300 ms 做成 `StatusLand` 因果落地、同包删宽限、三指纹未变而 ours 读数整体作废重取。

### 5.4 要动就是四层一起动，且顺序不能换

1. **A 世界事实**：把 0.3 s 固定延迟 + 逐发 cast 因果链做进 `SimulatedCombatWorld`（替换 `RefreshOnlyGraceMs` 过渡补丁），`BardStateProjector` 补「已提交效果待落地」槽位 → 旧基线作废、重取。（**A 的前半已于 S1 换代完成**：固定 300 ms 因果落地 + 同包删宽限 + 全部基线重取，见 §5.6；`BardStateProjector.ProjectInFlight` 的「已提交效果待落地」槽位按 owner m02446 口径本轮未动，观察层靠世界状态表延迟可见自洽。）
2. **C 尺子归因**：给报告加逐动作 / 逐窗的只读归因列（不是塑形项刷分、不动 `ObjectiveValue`），让「一发延后的 EA / 一个被浪费的 GCD」造成的整场差值能定位到具体格。（**C 已于 2026-11-23 S8 落地为只读归因通道**：逐动作 / 逐客观时间片两刀互斥穷尽、`judge = none`、不进判决、不作废基线、三指纹不变，见本文 §5.7 与 `negative-results.md`「S8」。本条原文「给目标加归因」的措辞按 owner m03193 拍板口径改为「给报告加只读列」——折进目标就是换尺子，踩 `evaluation.md:190` 刷分否证。）
3. **B 组合维度 + 联合优化器**：`opener-policy.sequence` / `dot-policy.re-pair` / `weave-policy.slot-preference` 从 `ForPending` 接出消费者，配「两个旋钮必须一起动」的联合搜索。
4. **D 默认机制**：判据验证通过的直接默认开启，不做成开关（`workflow.md:123`；S4 的 PP 攒层 `Decision/PitchPerfectHoldRule.cs` 已是这个形态）。
5. **E 六条硬约束**：顺序不可跳、不新增 `if` 分支当策略、等价基线逐位相同、三集 20 副本逐副本配对 + 符号检验才判、换函数类才算新证据、`facts-export → Codegen --verify` 顺序不能倒。

`negative-results.md:624` 的同型结论仍然成立：「本节否证的正是『靠位置触发』这件事，机制换成『靠倍率差价触发』之后，同一个位置不再有特权」——四条细节的修法同样不该是「在第 4 个 GCD / 窗尾 / 全 buff 窗各加一条 if」，而是先把世界事实与归因补齐，让判据自己长出来。

### 5.5 续：owner 选「先修问题 1/2 估值算术并配对验证」之后（2026-11-23，已采纳一条、否证一条）

上面 5.4 的 A→C→B→D 是「根治」的换代顺序，本轮**没有走那条路**（改世界时序会作废全部基线）；owner (m01917) 选的是「一次正常 S4 改动」：只改 `Decision/BardExpectedGain.cs` 的估值函数、不动世界、不作废基线。（**注**：下一轮 owner 在 m02446 拍板「一次做完整个换代」，走了 5.4 的 **A**，即状态落地换代；见本文 §5.6 与 `negative-results.md`「S7」。再下一轮 owner 在 m03127 / m03193 拍板「分层推进、先做完 C」，走了 5.4 的 **C**（只读归因通道），见本文 §5.7 与 `negative-results.md`「S8」。B/D 仍未走。本段「C/B/D 仍未走」是 2026-11-23 S6 当时的历史口径，已被 §5.7 取代。）

- **先复现 GCD4，纠正了 5.1 的措辞**：临时 probe（跑完即删）显示 GCD4 帧里 `caustic-bite Of=301.18` 只以 **4.41** 胜 `burst-shot 296.77`，`iron-jaws 357.28` 最高但被 `BurstHeadHold=[3560]` 裁掉；`RefreshSlotGain` ①=92.25 是真实快照差价（世界侧 `RefreshDotUntil` 原地重拍、跳数不损失），**「顶掉 40 s 存量」在物理上没有独立成本**——5.1 表格里那句「零成本」应读作「单步估价把整份存量换倍率一次性记成这一发的收益，看不见下一次续期前移的多步代价」，不是「该顶掉存量」。真正让 GCD4 抢格的是三者叠加：IJ 被窗头裁、静态支援窗 `[7500,27500)` 把 1.15 算进这一拍而真机团辅 `28792/29461` 尚未落地（正是 5.3 的 0.3 s 落地延迟）、无 3861 proc。
- **采纳的臂 A**：`RefreshSlotGain` ① 项乘 `elapsedFraction = (DotFullTicks − remainingTicks) / DotFullTicks`（职业事实推、无开关），② 延长项不动。这是 `:303` 单步偏乐观的**启发式代偿**、不是物理成本，也不是 `:305` 说的多步正解；与 `:641` 删掉的 `RefreshSavedGcdCredit` 方向相反。`selection 25689.56 → 25788.88 (+0.387 %)`、free 轴变成 `caustic-bite:1 stormbite:1 iron-jaws:4`（IJ 与窗对齐——问题 1/2 的形态）、`--ai-run potency 23640 → 23650` 且 `iron-jaws=3`、KPI `regression=0` 两硬项全 PASS、`scheduleHash=f784f2af…` 不变；三集 20 副本**逐副本**配对合计 `+0.3954 %（42 正 / 0 负 / 18 零，p<1e-8）`、三集无一中位为负。破坏并同步了 5 个钉住旧算术的测试、新增 1 个满存量折到 0 的用例。全量回归全绿（AcrTests 1379/1379、Fidelity 291/291、宿主 Tests 683/683、ai-run 六阶段、KPI）。完整读数见 `negative-results.md`「S6 真机复核（续）」。
- **否证并回退的臂 B**：把 `BurstHeadHold` 扩到 `[3560, 7406, 7407]` 意图「窗头交齐前不让任何 DoT 续期抢格」，结果 `CollectHeldBurstHead` 在窗头四件永远交不齐的 buff-ban / burst-locked 场景里 `BurstStepIndex < 4` 恒成立、把两条单挂与 IJ 一直扣住 → `dotUptime=20.83 % FAIL`、`--ai-run` 硬崩、三集场景零增益 → 完整回退，只留否证记录。
- **口径（2026-11-23 S6 当时）**：这两臂都在「改策略 / 改估值」层，属于 `workflow.md:113` 的正常逐副本配对判决，**不等于 5.4 的 A/C/B 换代**。真正的机制缺口（0.3 s 落地延迟的世界事实、逐窗归因、多步估值）当时仍未动；臂 A 通过只说明「这条启发式在当前尺子与当前世界上没退化」，不说明它是 5.3 落地延迟的正解。

### 5.6 续：owner 拍板「一次做完整个换代」之后（2026-11-23，5.4 的 A 已走完）

5.5 结尾说「真正的机制缺口仍未动」；下一轮 owner (m02446) 在换代决策简报后拍板 **Q1「一次做完整个换代」+ Q2「固定 300 ms + 同包删宽限」**，把 5.4 的 **A 世界事实**一次做完。完整逐字记录见 `negative-results.md`「S7 状态落地换代」，这里只记它对本文四条边界的意思：

- **A 已完成**：`SimulatedCombatWorld` 把固定 0.3 s 建成 `WorldEventKind.StatusLand` 因果落地（`public const long StatusLandDelayMs = 300`，use 捕获逐发 cast 资格、`use + 300` 精确停点挂状态/拍 DoT 快照/起算 45 秒），**同包删除** `RefreshOnlyGraceMs = 1_900` 与按 (目标,状态) 的过期表 / `RecordExpiredStatus` / `ExpiredWithinGrace` / `ShouldApplyStatus` 宽限分支。观察层 `Frame.cs:80-90` 直读世界状态表，落地窗口内自然看不到，无需另做观察延迟。5.2 第③边界（世界缺效果落地这个事实）就此补上；`BardStateProjector.ProjectInFlight` 的「已提交效果待落地」槽位按 owner 口径未动，留作后续。
- **全部基线重取，三指纹未变**：`MechanicsProfileHash.cs:15` 明文把「世界的实现（Advance 顺序、快照时机）」排除在哈希外 → `tableHash=967a026f…` / `scheduleHash=f784f2af…` / `profileHash=932750b7…` 全未变，`--allow-research` 不拒绝、codegen `--verify` 不牵动、真机侧 FFLogs 参考 `r` 与三集 parse 不用重签；但 ours 绝对读数整体作废（`objective-v3.md:50-52`）→ `eval selection aggregate 25788.88 → 25802.17`、KPI `gate pass=6 regression=0` 两硬项全 PASS、三集 20 副本 R 中位 `1.0421/1.0989/1.0729 → 1.0493/1.1041/1.083`（`artifacts/reports/scenario/landing-delay.json`）、`--ai-run potency 23530`。四个回归全绿（AcrTests 1379/1379、Fidelity 291/291、宿主 Tests 683/683、ai-run 六阶段 `dot=1780 / iron-jaws=3` 无崩溃）——owner 最担心的「300 ms 补不上 §26 那个洞、IJ 续不上」在策略正常循环里没发生。
- **PriorityModel 决策回退**（看似与「同包删宽限」字面相反）：`acr/tools/AEAssist4.BardAI.Trainer/Analysis/PriorityModel.cs` 的 `RefreshOnlyGraceMs = 1_900` / `OwnsStatusWithGrace` 全部**保留**，只订正注释。它是读外部 FFLogs parse 决策时间轴的离线优先级镜像，1900 是 cast 与状态落地之间的相位容差（外部语料口径），不是世界模拟的过渡补丁；Fidelity 291/291 全过实证它保持原样即保真，强改反而破门。`FactAlignmentCommand.cs:153` 那句「反射校对」错话也订正。
- **只走了 A，没走 C/B/D**：逐窗归因（C）、组合维度 + 联合优化器（B）、判据默认机制（D）都未动；5.4 的第 5 条六硬约束仍成立。300 ms 是可复现世界常量，网络抖动、`ProjectInFlight` 槽位、S6 清单里的 `debug-rpc.json` 发现文件仍是刻意保留的缺口。所以这次是「世界事实换代 + 全部基线重取」，**不是**「四条细节已经自主迭代出来」；5.2 的①②④边界（搜索面/尺子/训练产物）依旧成立，四条细节仍落在表达域之外。（**历史口径**：本节是 S1 换代当时写的；下一轮 owner m03193 拍板「先做完 C」，5.4 的 C 已以只读归因通道落地，见本文 §5.7 与 `negative-results.md`「S8」。B/D 仍未走。）

### 5.7 续：owner 拍板「先做完 C」之后（2026-11-23，5.4 的 C 已走完，只读归因通道）

5.6 结尾说「只走了 A，没走 C/B/D」；下一轮 owner (m03127) 逐字「先提交 然后接着走C->B->D」，在 C→B→D 分层决策简报后拍板（m03193）：**Q1「C = 只读归因通道」** + **Q2「分层推进：先做完 C」**（B/D 下一轮据 C 的读数定向）。完整逐字记录见 `negative-results.md`「S8」，这里只记它对本文四条边界的意思：

- **为什么 C 只能做只读通道**：`evaluation.md:190` 的历史否证是硬红线——训练目标一旦加塑形项，优化器会去刷那个项（学习版终端价值把 DoT 覆盖率 98.7% 拉到 90.6%、总分 −3.01%）。把逐动作/逐窗归因**折进 `ObjectiveValue` 当奖惩项 = 换尺子**，踩 `objective-v3.md:50-52`（作废 S1 刚重取的 `25802.17` 等全部 ours 读数、再重取一轮）。做成**只读观测列**则属 `workflow.md:211`「换了一条信息通道」：不换函数类、不动单标量、不作废基线、三指纹不变。
- **C 落地的是「让损失可见」，不是「让策略改变」**：现有逐副本配对 Δ 是整场聚合 `R_cand − R_base`（`PairedScenarioCommand.cs:229`）。C 新增 `Scenario/PolicyAttribution.cs`：用现有 `world.DamageLog` 的原始威力按**逐动作**（`ActionName(SourceId, IsDot)`）与**逐客观固定时间片**（`DefaultWindowMs = 30_000`，`[start, start+30000)`、D9 零填充）两刀互斥穷尽地拆账，恒等式 `Σ ByAction = Σ ByWindow = Total = Σ DamageLog.Potency = PolicyPotency`。时间片是客观时间线、不是策略可见量、不是爆发窗、不新增 `if` 分支当策略。配对列在 `PairedScenarioCommand.Compare` 逐格相减（缺失格按真实 0 计入 `GetValueOrDefault`，任一侧 `!IsReadable` 整账返回 `[]` 不补 0，照 `Both`/`PlanRewardSplit.cs` NaN 整体传播纪律）。
- **全在报告/观测面、无可训面**：完全不动世界侧 `DiagnosticDamageEvent`（85 处消费含 Fidelity 对齐）与结算账 `Damage.cs:354 TotalWeightedPotency += potency * multiplier;`；`ScenarioReading`/`PairedReport` 只加带默认值的 `init` 属性（不碰 50+ 参数主构造与三个构造点）；改动只在 `eval scenario` / `--paired` 报告路径，`trace` 与 `eval --suite=selection` 的 stdout、`PrintSet`/`PrintDelta` 四个 Δ 摘要、`PairedDelta.Of`/`PairedStats.Bootstrap`、符号检验、判决路径一行未动。归因列 `judge = none`、`Replicas[].Attribution` 只诊断、不进 accept/reject。
- **验收（全绿、等价逐位相同）**：6 个新测试（5 个 `PolicyAttributionTests` 恒等式/客观时间片/缺失格真实 0/不可评不补 0/确定性自比，1 个 `PairedScenarioTests` 真实重放等价基线逐位相同）；四项回归 AcrTests **1385/1385**、Fidelity **291/291**、宿主 Tests **683/683**、`--ai-run` 六阶段 `potency=23530 …` 与 S1 换代后 **逐位一致**；`eval --suite=selection` `aggregate 25802.17` 逐位一致、KPI `regression=0` 两硬项全 PASS、三指纹 `967a026f…`/`f784f2af…`/`932750b7…` 全未变。等价基线 `-Diff` 空是结构性结论（C 不经过 baseline 采集的 13 个 case 的 stdout）+ 读数双重证明；旧 tag 全是 S1 换代前冻结、不能当 C 对照。
- **报告形状实证**：`scenario-report.json` `attribution readable=True byAction=15 byWindow=13 total=80595=policyPotency`；`paired-report.json` 自比 60 副本 `decisionDiffered=0/60`、`signP=1`、`Σ 逐动作Δ = Σ 逐窗Δ = ΔPotency = 0`、`nonZeroDeltas=0`（28 行归因全 0）。
- **只走了 A→C，B/D 仍未走**：组合维度 + 联合优化器（B）、判据默认机制（D）都未动；5.4 的第 5 条六硬约束仍成立。B 的历史否证最密集（`negative-results.md:441` S3 93 条 0 接受、`:556` 换序族收口、`:735` 固定起手 −1.13%、`:108` HB 攒窗 −0.439%），序列/结构维要换函数类 = 重取基线；D 依赖 C/B 的验证产出且有配对背书的候选多已作为估值算术采纳进 `BardExpectedGain.cs`。`NonFiniteGain` 新形态、`ProjectInFlight` 槽位、网络抖动、`debug-rpc.json` 发现文件仍是刻意保留的缺口。所以这次是「换了一条信息通道让损失可见」，**仍不是**「四条细节已经自主迭代出来」：5.2 的①②④边界（搜索面/尺子/训练产物）依旧成立，C 的归因读数正是给下一轮 B 定向用的输入。B/D 的口径（标量组合维联合复扫 / dot re-pair 单点 / 序列结构维换函数类）须在下一轮据 C 的逐窗读数重新拍板，不闷头全做。

### 5.8 窗口库存账：每次爆发窗头「手里本来该有多少」的可复现读数

§5.7 的归因是**按伤害拆账**（钱花在哪）；这条读数是**按库存拆账**（窗头该有几层，缺的那几层长出来过没有）。实现在 `acr/tools/AEAssist4.BardAI.Trainer/Analysis/Inventory/`，命令 `analyze inventory`。它是纯观测面：**不进判决、不进目标函数、不作废基线、三指纹不变**，与 C 同类（`workflow.md:211`「换了一条信息通道」）。

**它回答什么**：每个爆发窗的窗头，每类资源（碎心箭 / 恶终箭 / 侧风箭 / 诗心 / 尾声 / 双 DoT 剩余）到了几层、上限几层、窗间"至少长出来过多少"、窗间与窗内各花掉几次；以及缺口该归到哪一档——`full`（窗头已满，没缺）/ `regen-capped`（窗间观测到的增量不够补满，产出约束，不能咎责）/ `headroom`（长得够却没攒满，是选择问题）。

**它明确不回答什么**（照 `InventoryResourceRow.cs` 的注释，不美化）：

- **不建模复唱**：窗间"涨了多少"只数逐帧观测到的**正向增量**之和，不按 `per` 推算。上一版用 `min(cap, carried + floor(elapsed / per))` 推上界，`free` 第一窗后窗间 99.2 秒它说最多 +6、实际长出 15 发，`lindwurm` 49 发 / 390 秒它说上限 29 发——模型既不是上界也不是事实，已删。原因是军神歌的诗心判定会**推进碎心箭的复唱组**（`BardGaugeModel.cs:280-284`），单层复唱不是常量。
- **不判断该不该攒**：`headroom` 只说明「窗头本可以满」，不说明「这一拍该不该扣住」。修完下界后 selection 的 70 行里**一行 `regen-capped` 都没有**：有窗头余量的 20 行全是 `headroom`（其余 10 `full`、10 `observed-only`、30 `time-unbounded`），这一列因此不再有区分能力；区分要靠本节末尾那条队列的充能区间算术。
- **不给建议动作**：整份读数只有事实与算式。
- **诗心不可归因**：`pitch-perfect` 行是 `observed-only`，诗心层数有 0.8 的判定 roll，不能把「没攒到 3 层」记成一次选择。
- **余量类只报窗头值**：尾声与双 DoT 是 `time-unbounded`（剩余量没有"层数上限"可谈），只写窗头剩余，不推缺口。
- **窗是团辅轴不是状态轴**：窗由 `101 / 118 / 25785` 的施放按事实表时长铺开再合并连通段得到，与状态真正落地的时刻差 300 ms（S7 的 `StatusLandDelayMs`）；窗长与成员相同，窗头读数用施放时刻那一帧。

**可复现命令与锚读数（selection，episode 跑道）**：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze inventory --sets=selection --copies=1 --allow-research
```

| 场景 | windows | heartbreakShots | heartbreakInside | perWindow | castsAfterLastWindow |
|---|---|---|---|---|---|
| `free` | 2 | 20 | 5 | `3,2` | 0 |
| `burst-locked` | 0 | 20 | 0 | （空） | 107 |
| `dot-locked` | 2 | 20 | 5 | `3,2` | 0 |
| `banned` | 2 | 19 | 6 | `4,2` | 2 |
| `lindwurm` | 4 | 49 | 8 | `3,2,1,2` | 0 |

`burst-locked` 的 0 个窗是场景本身把团辅全禁了、开不出窗，不是账本读失败（`readable=True`）。`lindwurm` 四个窗落在 `[1200,25600)` / `[125600,148400)` / `[247700,270200)` / `[368600,391100)`，窗 0 到手 3 层（`full`），窗 1~3 到手都是 0 层而窗间分别观测到 `clb=15/13/13`（`headroom`）。`free` 的第二窗窗头离第一窗结束 **99200 ms**——即 99.2 秒，而 `heartbreak-shot` 的可无损扣住宽度只有 `(cap − c) × per`，实测最宽的一档（`c = 1`）是 `2 × 15000 = 30000 ms`（消费时池子里有几层，宽度就窄几档，见本节末尾的两列口径），所以正确行为是「前 69 秒照打、最后 30 秒攒」，不是「从一开始就扣住」（`negative-results.md:105-108` 三集 −0.439% 否证的正是后者）。

**读这张表前必须知道的两个前提**（`analyze gaps` 的 `note` 里也写了）：

1. **`c` 在实测数据上恒 ≥ 1，`c = 0` 这一支从不出现**。充能动作每施放一次必然消耗一层，所以「消费之前的层数」最小是 1——`c = 0` 打不出这一发。上表的 selection 五场共 128 发碎心箭里 `c = 1` 占 107 发（`c = 2` 15 发、`c = 3` 6 发、`c = 0` 零发）。因此真实最宽的可无损宽度是 `(cap − 1) × per = 30000 ms`，`cap × per = 45000` 只是不可达的退化上界；`why=` 逐行写出它当时用的 `c` 与宽度。
2. **episode 与 replay 的 `c` 都取「消费之前」那一侧**。replay 由 `RoutineHost.InventoryRecorder` 在决策前采（`Scenario/RoutineHost.cs:322-336`）；episode 由 `BardEpisodeRunner.BeforeSettlement` 在世界推进完、调度器执行之前采（`acr/tools/AEAssist4.BardAI.Trainer/BardEpisodeRunner.cs`），探针逐帧取「不晚于该发时刻的最后一帧」，缺帧直接抛而不是静默补 0。这条是 `WindowInventoryLedger` 的输入契约，不是巧合：修前 episode 探针读的是动作结算**之后**的 KPI 帧，`c` 普遍比真实消费前小 1（`selection/free` 的 19–20 发里 17–18 发读到 `c = 0`），判据因此退化到 `45000 ms` 的最宽区，碎心箭六行读数与旧口径逐位相同。

> 上表与下一段的缺口读数都是「窗口前充能暂层」机制**试验之前**的 tree 上的读数。那次试验（`Decision/BardChargeHoldRule.cs`，2026-11-24）已判负并整套回退：机制在窗头前扣住充能动作，实测 `--ai-run` 五阶段全负（free −180 / burst-off −360 / dot-off −360 / banned −1480 / timed −360）、`eval --suite=selection` 五场 +106/−180/−180/−273/+8（合计 −62.59）。根因与全部证据见 `negative-results.md` 的 S9 节。本节读数因此仍是当前锚。

**两把尺子不可比**。`probe=episode` 走 `BardEpisodeRunner`（selection 的固定剧本），`probe=replay` 走世界出手日志（`--sets=reference*` 的 FFLogs 序列，`ScenarioRunner` 的 `AcceptedCasts`）。同一天同一个 `lindwurm`：

- episode 尺子：`lindwurm` `49` 发碎心箭 / `8` 发在窗内 / `perWindow=3,2,1,2`；
- replay 尺子：`reference#1` `52` 发 / `9` 发在窗内 / `perWindow=4,2,2,1`。

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze inventory --sets=reference --copies=1 --allow-research
```

`reference#1` 是别人的手打日志、窗由**他的**团辅施放定，且 `durationMs=384829` 与 episode 的 390000 不同；两个读数只能各自纵向比（同一个尺子下改前改后），**不能横向相减**。

**下界怎么定义**（`WindowInventoryLedger.cs:111-126`）：记窗头到手 `a`、窗间观测增量 `g`、窗间花掉 `s`、窗头前一层（`carried`）`c`，窗间净变化有恒等式 `a = c + g − s − o`（`o` 是观测不到的那部分，例如提前接受的施放在两帧之间归零）。于是

```
c + g = a + s + o ≥ a + s
```

`capacityLowerBound = max(c + g, a + s)`——**不钳到 `cap`**：它说的是"这一段缺口期间至少长出来过多少层"，池子会溢出、可以超过上限；`arrived + spentOutside ≤ capacityLowerBound` 是结构性恒等式（只在意料之外的状态下才破）。`kind` 拿它和 `cap` 比：`== cap` 且窗头满 → `full`；`< cap` → `regen-capped`；`≥ cap` 而窗头没满 → `headroom`。逐帧增量只加**正向**差，所以与 `s` 的计数口径不冲突：两条跑道交进来的样本都是**动作结算之前**的读数（episode 走 `BardEpisodeRunner.BeforeSettlement`，replay 走 `RoutineHost.InventoryRecorder`），`s` 取半开区间 `[prevEnd, start)`——同一毫秒里「采样在前、施放在后」这条时序是这层的输入契约。

**这条读数的消费者**：`analyze gaps`（同一套 CLI 形状）把每个 `(场景, 窗, 资源)` 变成一行缺口，按威力排序。它同样只陈述事实与算式、不给建议动作，`grossPotencyAtStake` 的倍率取不到时写 `null`。

**`gross` 与 `deliverable` 是两列，读缺口必须读后者**。`grossPotencyAtStake = bankableCharges × pot × (f − 1)` 是**毛额**：它假设攒下的层都能在窗内花掉，只表示「这一发若在窗内打出去，能多吃多少倍率差」。一窗能织入的格是有限的：`weaveSlotsEstimate = ⌊lengthMs / gcdSlotMs⌋ × maxOgcdsPerGcdSlot − 窗内排班强制要交的 oGCD 件数`（`InventoryWeaveCapacity`，**不是严格上界也不是严格下界**：窗尾不完整的槽被丢掉——偏小；GCD 网格锚在爆发锚点而不是窗头——偏大；同窗其它 oGCD 的占用没扣——偏大，且是最大的一项）。最后一项由 `otherOgcdUsesInside` 按行扣：它数的是窗内排班之外的全部 oGCD 施放（按世界动作表的类别，不写动作 id 名单），减去本行自己的消费；于是 `spareWeaveSlots = max(0, weaveSlotsEstimate − 窗内排班之外的 oGCD 施放数)`，`deliverablePotencyAtStake = min(bankableCharges, spareWeaveSlots) × pot × (f − 1)` 才是**在这个估计下**窗内腾得出的格能兑现的部分。队列排序与汇总求和都只按 `deliverable`；`gross` 留在行上作为拆分证据，不能当代收益读（S9 的机制读的是 `BardResolver` 自己的 `MaxWeavesPerCycle` / `RemainingWeaveCapacity`，不是这一列——把两者连起来是事后叙事，不是读数）。

**两列必须分开：无损 vs 相位搬移**。`bankableCharges` 与 `phaseShiftable` 回答的是两个不同的问题，合成一列就会把假信号排到队头：

- **`bankableCharges`（无损）**：多充能池的复唱计时器持续在跑、到 `cap` 封顶，所以"扣住这一发会不会溢出"取决于**那一发被消费时的层数** `c`——账本逐帧采样给出它（取不晚于该发时刻的最后一帧，与窗头取数同口径）。可无损扣住当且仅当 `c < cap` 且 `W − 该发时刻 ≤ (cap − c) × per`：`c = 1` 时宽 30 s，`c = 2` 时 15 s，`c = cap` 时 0（`c = 0` 打不出这一发，那一档只在算式里存在，见上文前提 1）。用一条固定的 `cap × per` 区间盖住整段窗间（旧口径）会把"池子只剩一层时打掉的那一发"也记成省得下，系统性多报：修前 selection 的 20 行可咎责里 14 行是侧风/九天、`potencyAtStake` 合计 `1727.459016`（其中 `1017.899460` 来自这两类），按发判之后只剩碎心箭 6 行 / `709.559556`；reference 三集 `619` 行 → `218` 行、`52936.646732` → `15255.530325`。
- **`c` 的取样侧也曾错在半边**：按发判之后 selection 的碎心箭六行与旧口径**逐位相同**（`bankable=3`、每行 `118.259926`、合计 `709.559556`）——因为 episode 探针读的是动作**结算之后**的 KPI 帧，`c` 普遍小 1（`selection/free` 的 19–20 发里 17–18 发读到 `c = 0`），判据退化回最宽的 `(cap − 0) × per = 45000 ms`。把 episode 侧也改成结算前采样（前提 2）之后，同一条命令的碎心箭合计 `709.559556 → 512.46`（18 层 → 13 层：五行被窗口收窄到 2 层，`lindwurm` 窗 2 的三发全部落在真实宽度内、仍是 3 层），reference 三集的 `218` 行 / `15255.530325` 逐位不变（那边本来就是消费前采样）。
- **`phaseShiftable`（相位搬移）**：单充能动作（侧风 3562、九天 3558）就绪时必然 `c = cap = 1`，无损宽度恒为 0——复唱在消费那一刻才起算，扣住不让复唱继续转，只是把下一次就绪整体后移。它单独给 `phaseShiftNetPotencyAtStake`（同样的倍率算式与 `null` 规则），**不进** `actionable`（那一列仍只由 `bankableCharges > 0` 决定），**也不参与排序**（主键 `deliverablePotencyAtStake` 同分时只按资源/集/场景/窗序，不再拿它当次键）；`Kind` 上给独立分档 `phase-shift`，`Why` 里写明"不是无损"。
- **`phaseShiftNetPotencyAtStake` 是净额、恒负**：扣住一发 = 窗内少打一发（`−pot`）加上那一发搬进窗里多吃的倍率（`+pot × (f − 1)`），合计 `count × pot × (f − 2)`，在 `f < 2` 时是亏。旧列（`phaseShiftPotencyAtStake = count × pot × (f − 1)`）只算了后半截，把亏的一笔写成了上行空间：reference 三集同一批 401 行旧读 `+29087.561688`（占当时"潜在回收"的 55%），改净额后读 `−103732.436110`（同一棵树、同一批行；比值 `−3.57` 正是 `f = 1.219` 时的 `(f − 2)/(f − 1)`）。selection 的 14 行同理由 `+1017.899460` 变成 `−3882.100510`。它只在"倍率差抵得过那一发本身"（`f ≥ 2`）时才可能为正——那是一句结论，不是一个可攒的量。
- **两列的保守方向都是偏长**：`per` 忽略军神歌诗心对碎心箭复唱组的推进（`BardGaugeModel.GrantRepertoire` 把那一组复唱提前），真实可无损区更短，所以 `bankableCharges` 及其 `grossPotencyAtStake` 是**上界**；相位搬移那列的净额只在 `f ≥ 2` 时才可能为正，且 `f` 是窗内最高倍率（下界），所以它同样是"亏得最少的那个估计"。
- 该队列是**诊断面不是判决面**：它给出「哪一窗缺几层、为什么缺」，但「扣住等窗」这个动作本身已被 S9 判负（净亏），所以队列的 `actionable` 列不得被读成「照做就能涨」。
