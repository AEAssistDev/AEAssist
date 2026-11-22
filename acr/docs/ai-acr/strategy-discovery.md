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
