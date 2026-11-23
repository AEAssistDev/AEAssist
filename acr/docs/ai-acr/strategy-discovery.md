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
| PP 单层即交 | 实战 23 发、模拟 13 发，绝大多数 1 层 | 档位 `BardPotencyScalings.cs:93-99` 1/2/3 层 = 100/220/360；排班面没有「持层」项 |
| DoT 快照不覆盖团辅窗 | 续期由 `RefreshSlotGain`（快照差价）判，free 轴 IJ = `22.7s@1.48 / 65.2s@1.01 / 107.9s@1.00 / 138.9s@1.40`；`1.00` 桶 27.6 %、`≥1.15` 桶 43.7 % | 倍率值钱才刷，排班项仍 `null`；起手窗头由 `--target-burst-gcd` 决定（默认 3 ⇒ 队伍窗 [7.5, 27.5)） |
| 首条 DoT 早于猛者 | stormbite 0.00、caustic 2.38，猛者 1.46 | 逐帧贪心不推后一步，看不见「先猛者，这条 DoT ×1.1」 |
| 爆发锚在歌轴起点 | 猛者 1.46，团辅窗从 5 秒开始 | 无时间轴时 `_cycleAnchorMs` 取 WM 落地（`BardScheduler.cs:133-138`） |

DoT 那条与 [negative-results.md](negative-results.md)（「靠挑时机买覆盖，这个自由度不存在」）是同一个结论：不是没想到，是**没有被排班化成必然**——所以它没有做成排班项，而是做成估值判据（倍率值钱才刷）。

## 3 现行目标函数与观测读数

**目标函数**：`ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120_000`，`WeightedPotency = Σ 威力 × 倍率`（倍率取世界结算的增伤快照：猛者 1.15、队伍支援 1.15、光明神尾声 1.02–1.06、药水 1.10 等），不含信念 / 暴击 / 直击。定义见 [objective-v3.md](../contracts/objective-v3.md)，`EpisodeResult.ObjectiveValue` 是唯一实现；objective-v2 的原始威力读数不可比。

硬下限 `加权 objective + worst-case + 方差惩罚 + 硬下限（dotUptime / songLapse / weaveDenied / noteSkipped.song）` 默认 advisory（只打 PASS/FAIL 并点名场次，`--fail-on-floors` 才阻断）。`phase` 族三根轴都带适应度压力：目标函数看得见倍率，团辅窗平移会改世界伤害、也会改 `WeightedPotency`（实测 `phase` 八场 `mean=28 737.15`、`worst=28 391.62`、`stdev=203.86`，报告打 `phase axes fitness=gcd,dot,party`）。`Selection` 五场是跨代尺子，只读 audit 另设。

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
| weave 让位 | 每 GCD 2 发、槽 1/2/3 | 容量门 `BardResolver.MaxWeavesPerCycle = 2`（`Runtime/BardResolver.cs:83`） |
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
| 1 | 第 4 个 GCD 重复 `caustic-bite`：GCD2 `22632` → GCD4 `27465`（4833 ms 重打），而决策帧 `t=27258` 的 status 明确 `1200:41729:40:s`（挂着、剩 41.7 s） | `BardExpectedGain.RefreshSlotGain`（`Decision/BardExpectedGain.cs:176-227`）只按倍率差价计价、`ExpiryCost`（:348-394）只对剩 ≤ 1~2 个 GCD 槽的快掉光 DoT 计价 → **顶掉 40 s 存量是零成本**；且 GCD4 时刻猛者 125 已落地（`26296`）、战斗之声 141（`28792`）与光明神 2722/2964（`29461`）未落地，重拍快照只吃到猛者 | `negative-results.md:248`「缺口在算术，不在新增分支」、:303 单步估价对提前补 DoT 必然偏乐观 |
| 2 | `iron-jaws` 全场 **0 次**（178 处命中全是 `WORLD cd` 技能枚举）；两条 DoT 靠每 43~44 s 各自单挂维持、相位错开约 7.2 s，无 IJ 强制对齐、无窗尾提前刷快照 | 四重：`SchedulePlan.cs:71 BurstHeadHold=[3560]`、:73 `WindowTailDot=null`（T4.3 六格全同、`reference-101` 20/20 逐位相同、合计中位 0 p=0.66 否证）、`RefreshSlotGain` 平倍率时 Δ=0 使 IJ 只值直伤 100 < 填充 220、`BardSafetyPolicy.cs:82-85` pinned 分支「事实上从不触发」（`checks=17489 fires=0`） | gene miner 6 条 `gcd dot>*`（`negative-results.md:716-719`）合计可评 93/323 条、regret 12 418.854/29 047.107 = **42.8 %**，h24 仍全部可评，判定「模型视野截断造成的低估，要等 M4 的 DoT 排班/优先级机制」 |
| 3 | `heartbreak-shot` 22 发里 **19 发落在三 buff 全交叠窗外**（窗内仅 `30559/40849/159176`；全交叠连续区间只有 `[29461..45946]` 与 `[149599..166534]`） | `BardExpectedGain.cs:250-282 ResourceDelta` 只认 Apex（:258），全包 `Heartbreak` 无消费者 → 没有「攒到全 buff 窗」的估值项 | `negative-results.md:105-108`「扣住九天连箭与碎心箭」三集配对 `reference-102 −0.525 %`（0 正 20 负）、`reference −0.101 %`、`reference-101 −0.827 %`，合计 **−0.439 %（p=0）**——**这条方向已被否证，不是没想到**；:188「对齐率真要提，提高的是这条 KPI 而不是威力」，参考侧 20 份 parse 窗内占比也只有 10.4/49.4 发 |
| 4 | `empyreal-arrow` 第二 oGCD 槽可插却延后：ea[3] ready `53308`/cast `54673`（+1365 ms），就绪所在周期 14 `[51612..54025]` 是 **0 个 oGCD 的空周期**；ea[10] 同样（ready `165409`/cast `166435`/cycle63 空）；另一次 `132344→150409` 漂移 **18065 ms > 2 s** | 不是 600f 与 590 的差，是容量/槽位闸门：`BardResolver.cs:83 MaxWeavesPerCycle=2`、:460-468 `RemainingWeaveCapacity<=0` 早退、`BardScheduleArbiter.cs:27 MinWeaveSlotsToYield=2`、`ExecutionWindowGates.cs:27` Asap/SecondHalfOpen、`PitchPerfectHoldRule` 剔除 PP | `negative-results.md:715` D03 `empyreal-arrow>sidewinder` +0.717 % 但 `burst-locked −16` 否决；`MaxWeavesPerCycle=2` 是已搜维度结论 |

执行链路本身零故障：134/134 accepts、`misses=0`、GCD 2019~2420 无 >2800 ms 卡顿、PP 攒层 9 发里 8 发 `repDelta=-3`、`blast-arrow` 3 发（不再浪费 2692）、`songProc source=ea` 8 条（S1 探针修复生效）。S6 唯一未满足项仍是 `Log/debug-rpc.json` 发现文件缺失。**这四条不是提交/确认链路故障，是决策层面的形状缺口。**

### 5.2 为什么没被自主迭代出来：四个边界同时成立

- **搜索面写不出组合维度**：`StrategyGenome.cs` 31 维声明 / 15 维可搜 / 16 维 pending；`SearchPoint.cs:19` 是 `Dictionary<SearchKnob, long>`（只能标量）；`opener-policy.sequence`（`StrategyGenome.cs:219-223`）、`dot-policy.anchor/lead-ms/min-remaining-ms`（:189-191）、`weave-policy.slot-preference`（:210）全 `ForPending`，`StrategyGenomeSpace.cs:113-118` 对 pending 维直接抛 `InvalidDataException`（主动拒绝参与搜索）。`acr/config/search-space*.json` 全是时机标量或槽位序号。这四条细节要的是「组合动作 / 序列 / 逐窗排序」，不是换一个时机标量；`search.md:19` 已写「逐旋钮下降找不到『两个旋钮必须一起动』的收益…当前没有这条路」。
- **尺子不归因局部损失**：`objective-v3.md:11` `ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120000` 是整场单标量、:26「目标里没有塑形项」；`evaluation.md:69,71` 24 条代理 KPI 全 `judge=none`，只剩 `control-violations>0` / `dot-uptime<0.95` 两条硬项；:46 `empyreal-drift` 单次 >2000 ms 才计、:47 `first-use-offset` 是诊断线。**一个被浪费的 GCD、一发延后的 EA、一发窗外的 HB，都不会单独进目标**；`evaluation.md:190` 试过加塑形项，结果 DoT 覆盖 98.7 %→90.6 %、总分 −3.01 %，被刷高。
- **世界缺效果落地这个事实**：（**2026-11-23 当时的口径**；S1 换代已补上，见本文 §5.6 与 `negative-results.md`「S7 状态落地换代」）`test/AEAssist4.Simulation/SimulatedCombatWorld.Action.cs:294-307` 当时状态同帧立即生效，只有 `RefreshOnlyGraceMs = 1_900` 这个未认证过渡补丁；**没有服务器固定 0.3 s + 网络的效果落地延迟**，`BardStateProjector.cs:616-669 ProjectInFlight` 也没有「已提交效果待落地」槽位。依赖精确 buff/DoT 相位的策略（问题 1/2/3）在模拟里根本没有可学的信号；`negative-results.md:205` `solve response` `written=no` 要先做「队友跟着我们爆发」这条世界事实，:214,217 支援窗对策略不可观测。
- **训练产物靠手工写回编译默认值**：`tuning.md:38,40` 搜索接受只是提案，采纳值手工写回 `SchedulePlan.Default` / `BardPolicyParameters.Default` 再编译；判据本体是「改代码分支」而不是「换一个旋钮值」。`workflow.md:9`「顺序不能换——尺子是可训面的前置，可训面是数据的前置，数据是世界的前置」、:113 逐副本配对 Δ + 符号检验、:116 KPI 只做审计、:123「必须存在的机制直接默认开启，不做成开关」。

一句话：不是「策略漏了四条规则」，是**四条细节都落在当前闭环的表达域之外**。历史上它们大多已经被发现并否证/挂起（:108 HB 否证、:248 DoT 算术裁决、:716-719 gene miner 等 M4、:715 D03 否决、本文 §2 :42「不是没想到，是**没有被排班化成必然**」），不是没看见；`negative-results.md:466,470` 把它归为「那一类决策不是换序能表达的 / 离开换序这一族」，:303,305 归为「得让估价看见下一次续期落在哪，即多步而不是单步」。

### 5.3 0.3 s 固定延迟：一条真实的 S1 世界事实，不是拟合量

- owner 2026-11-23 确认：游戏服务器在正常网络延迟之外，对所有技能 `use` 后添加的 buff/效果额外加 **0.3 s 固定延迟**才落地。本次 `use → WORLD status 首现` 实测 `caustic-bite 1408 / stormbite 1370 / raging-strikes 596 / battle-voice 663 / radiant-finale 702 / barrage 78 ms`；散布 78~1408 ms 主要来自 `intervalMs=1000` 探针采样与状态刷新帧，**不是延迟本身在变**；世界模型该建的是固定 0.3 s 机制常量，不是这串散布。
- **与 §26 的区别**：`negative-results.md:65-70` 否证、整套回退的是「拿一个与真实因果无关的**拟合量**去凑 1.9 s 宽限的洞」（当时语料只有事件到达时刻、没有逐发 cast 的因果链）；owner 给的是**服务器真实机制常量**。两者不是同一件事，不能拿 §26 否定它，也不能靠继续放宽限把它顶上。
- **对四条细节的影响**：有落地延迟，才有「团辅落地前一拍重拍快照是亏的」（问题 1）、「IJ 该在 buff 生效期间刷」（问题 2）、「HB 该攒到全 buff 交叠」（问题 3）这些相位判据的可学信号。**但 GCD4 那发不是延迟导致误判 DoT 缺失**：`t=27258` 决策帧明确看到 1200 挂着剩 41.7 s，真因是估值没给「顶掉 40 s 存量」计价。
- **边界**：作为世界实现常量不进 `MechanicsProfileHash`（只覆盖动作表字段），`TrainingWorld.RequireDeployable` 仍放行；但**改世界时序会改所有读数** → `objective-v3.md:50-52` 旧基线整体作废，必须 S1→S3 换代重取。当时状态（2026-11-23 S6 轮）：**未建模**，本轮只把事实、读数与边界写进文档（`docs/ffxiv-pve-combat-timing.md`、`acr/docs/ffxiv-brd-pve.md`、`docs/combat-routine-simulator-fixtures.md`）。**S1 换代（下一轮，见本文 §5.6 / `negative-results.md`「S7」）已建模并重取全部基线**：固定 300 ms 做成 `StatusLand` 因果落地、同包删宽限、三指纹未变而 ours 读数整体作废重取。

### 5.4 要动就是四层一起动，且顺序不能换

1. **A 世界事实**：把 0.3 s 固定延迟 + 逐发 cast 因果链做进 `SimulatedCombatWorld`（替换 `RefreshOnlyGraceMs` 过渡补丁），`BardStateProjector` 补「已提交效果待落地」槽位 → 旧基线作废、重取。（**A 的前半已于 S1 换代完成**：固定 300 ms 因果落地 + 同包删宽限 + 全部基线重取，见 §5.6；`BardStateProjector.ProjectInFlight` 的「已提交效果待落地」槽位按 owner m02446 口径本轮未动，观察层靠世界状态表延迟可见自洽。）
2. **C 尺子归因**：给目标加逐动作 / 逐窗的归因（不是塑形项刷分），让「一发延后的 EA / 一个被浪费的 GCD」进得去逐副本配对 Δ。
3. **B 组合维度 + 联合优化器**：`opener-policy.sequence` / `dot-policy.re-pair` / `weave-policy.slot-preference` 从 `ForPending` 接出消费者，配「两个旋钮必须一起动」的联合搜索。
4. **D 默认机制**：判据验证通过的直接默认开启，不做成开关（`workflow.md:123`；S4 的 PP 攒层 `Decision/PitchPerfectHoldRule.cs` 已是这个形态）。
5. **E 六条硬约束**：顺序不可跳、不新增 `if` 分支当策略、等价基线逐位相同、三集 20 副本逐副本配对 + 符号检验才判、换函数类才算新证据、`facts-export → Codegen --verify` 顺序不能倒。

`negative-results.md:624` 的同型结论仍然成立：「本节否证的正是『靠位置触发』这件事，机制换成『靠倍率差价触发』之后，同一个位置不再有特权」——四条细节的修法同样不该是「在第 4 个 GCD / 窗尾 / 全 buff 窗各加一条 if」，而是先把世界事实与归因补齐，让判据自己长出来。

### 5.5 续：owner 选「先修问题 1/2 估值算术并配对验证」之后（2026-11-23，已采纳一条、否证一条）

上面 5.4 的 A→C→B→D 是「根治」的换代顺序，本轮**没有走那条路**（改世界时序会作废全部基线）；owner (m01917) 选的是「一次正常 S4 改动」：只改 `Decision/BardExpectedGain.cs` 的估值函数、不动世界、不作废基线。（**注**：下一轮 owner 在 m02446 拍板「一次做完整个换代」，走了 5.4 的 **A**，即状态落地换代；见本文 §5.6 与 `negative-results.md`「S7」。C/B/D 仍未走。）

- **先复现 GCD4，纠正了 5.1 的措辞**：临时 probe（跑完即删）显示 GCD4 帧里 `caustic-bite Of=301.18` 只以 **4.41** 胜 `burst-shot 296.77`，`iron-jaws 357.28` 最高但被 `BurstHeadHold=[3560]` 裁掉；`RefreshSlotGain` ①=92.25 是真实快照差价（世界侧 `RefreshDotUntil` 原地重拍、跳数不损失），**「顶掉 40 s 存量」在物理上没有独立成本**——5.1 表格里那句「零成本」应读作「单步估价把整份存量换倍率一次性记成这一发的收益，看不见下一次续期前移的多步代价」，不是「该顶掉存量」。真正让 GCD4 抢格的是三者叠加：IJ 被窗头裁、静态支援窗 `[7500,27500)` 把 1.15 算进这一拍而真机团辅 `28792/29461` 尚未落地（正是 5.3 的 0.3 s 落地延迟）、无 3861 proc。
- **采纳的臂 A**：`RefreshSlotGain` ① 项乘 `elapsedFraction = (DotFullTicks − remainingTicks) / DotFullTicks`（职业事实推、无开关），② 延长项不动。这是 `:303` 单步偏乐观的**启发式代偿**、不是物理成本，也不是 `:305` 说的多步正解；与 `:641` 删掉的 `RefreshSavedGcdCredit` 方向相反。`selection 25689.56 → 25788.88 (+0.387 %)`、free 轴变成 `caustic-bite:1 stormbite:1 iron-jaws:4`（IJ 与窗对齐——问题 1/2 的形态）、`--ai-run potency 23640 → 23650` 且 `iron-jaws=3`、KPI `regression=0` 两硬项全 PASS、`scheduleHash=f784f2af…` 不变；三集 20 副本**逐副本**配对合计 `+0.3954 %（42 正 / 0 负 / 18 零，p<1e-8）`、三集无一中位为负。破坏并同步了 5 个钉住旧算术的测试、新增 1 个满存量折到 0 的用例。全量回归全绿（AcrTests 1379/1379、Fidelity 291/291、宿主 Tests 683/683、ai-run 六阶段、KPI）。完整读数见 `negative-results.md`「S6 真机复核（续）」。
- **否证并回退的臂 B**：把 `BurstHeadHold` 扩到 `[3560, 7406, 7407]` 意图「窗头交齐前不让任何 DoT 续期抢格」，结果 `CollectHeldBurstHead` 在窗头四件永远交不齐的 buff-ban / burst-locked 场景里 `BurstStepIndex < 4` 恒成立、把两条单挂与 IJ 一直扣住 → `dotUptime=20.83 % FAIL`、`--ai-run` 硬崩、三集场景零增益 → 完整回退，只留否证记录。
- **口径（2026-11-23 S6 当时）**：这两臂都在「改策略 / 改估值」层，属于 `workflow.md:113` 的正常逐副本配对判决，**不等于 5.4 的 A/C/B 换代**。真正的机制缺口（0.3 s 落地延迟的世界事实、逐窗归因、多步估值）当时仍未动；臂 A 通过只说明「这条启发式在当前尺子与当前世界上没退化」，不说明它是 5.3 落地延迟的正解。

### 5.6 续：owner 拍板「一次做完整个换代」之后（2026-11-23，5.4 的 A 已走完）

5.5 结尾说「真正的机制缺口仍未动」；下一轮 owner (m02446) 在换代决策简报后拍板 **Q1「一次做完整个换代」+ Q2「固定 300 ms + 同包删宽限」**，把 5.4 的 **A 世界事实**一次做完。完整逐字记录见 `negative-results.md`「S7 状态落地换代」，这里只记它对本文四条边界的意思：

- **A 已完成**：`SimulatedCombatWorld` 把固定 0.3 s 建成 `WorldEventKind.StatusLand` 因果落地（`public const long StatusLandDelayMs = 300`，use 捕获逐发 cast 资格、`use + 300` 精确停点挂状态/拍 DoT 快照/起算 45 秒），**同包删除** `RefreshOnlyGraceMs = 1_900` 与按 (目标,状态) 的过期表 / `RecordExpiredStatus` / `ExpiredWithinGrace` / `ShouldApplyStatus` 宽限分支。观察层 `Frame.cs:80-90` 直读世界状态表，落地窗口内自然看不到，无需另做观察延迟。5.2 第③边界（世界缺效果落地这个事实）就此补上；`BardStateProjector.ProjectInFlight` 的「已提交效果待落地」槽位按 owner 口径未动，留作后续。
- **全部基线重取，三指纹未变**：`MechanicsProfileHash.cs:18-21` 明文把「世界的实现（Advance 顺序、快照时机）」排除在哈希外 → `tableHash=967a026f…` / `scheduleHash=f784f2af…` / `profileHash=932750b7…` 全未变，`--allow-research` 不拒绝、codegen `--verify` 不牵动、真机侧 FFLogs 参考 `r` 与三集 parse 不用重签；但 ours 绝对读数整体作废（`objective-v3.md:50-52`）→ `eval selection aggregate 25788.88 → 25802.17`、KPI `gate pass=6 regression=0` 两硬项全 PASS、三集 20 副本 R 中位 `1.0421/1.0989/1.0729 → 1.0493/1.1041/1.083`（`artifacts/reports/scenario/landing-delay.json`）、`--ai-run potency 23530`。四个回归全绿（AcrTests 1379/1379、Fidelity 291/291、宿主 Tests 683/683、ai-run 六阶段 `dot=1780 / iron-jaws=3` 无崩溃）——owner 最担心的「300 ms 补不上 §26 那个洞、IJ 续不上」在策略正常循环里没发生。
- **PriorityModel 决策回退**（看似与「同包删宽限」字面相反）：`acr/tools/AEAssist4.BardAI.Trainer/Analysis/PriorityModel.cs` 的 `RefreshOnlyGraceMs = 1_900` / `OwnsStatusWithGrace` 全部**保留**，只订正注释。它是读外部 FFLogs parse 决策时间轴的离线优先级镜像，1900 是 cast 与状态落地之间的相位容差（外部语料口径），不是世界模拟的过渡补丁；Fidelity 291/291 全过实证它保持原样即保真，强改反而破门。`FactAlignmentCommand.cs:153` 那句「反射校对」错话也订正。
- **只走了 A，没走 C/B/D**：逐窗归因（C）、组合维度 + 联合优化器（B）、判据默认机制（D）都未动；5.4 的第 5 条六硬约束仍成立。300 ms 是可复现世界常量，网络抖动、`ProjectInFlight` 槽位、S6 清单里的 `debug-rpc.json` 发现文件仍是刻意保留的缺口。所以这次是「世界事实换代 + 全部基线重取」，**不是**「四条细节已经自主迭代出来」；5.2 的①②④边界（搜索面/尺子/训练产物）依旧成立，四条细节仍落在表达域之外。
