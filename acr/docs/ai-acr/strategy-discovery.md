# 策略发现：从「排班七旋钮」到「可被搜索的结构」

> 回答什么问题：为什么同一套决策链在实战与模拟里走出不同的分支、为什么现有训练发现不了这些分支、以及要补哪几层才能让系统自己把策略搜出来。
> 读者：要改搜索/训练面、或要把一次实测发现变成排班项与 gate 的人。
> 不回答：逐拍该打哪个（[decision-path.md](decision-path.md)）、排班项的现行取值（[policy-values.md](policy-values.md)）、单次改动怎么判（[tuning.md](tuning.md)）、搜索旋钮的账目（[search.md](search.md)）。

## 1 实战与模拟：同一条链，两个相位分支

生产与训练共用同一份代码：候选由约束集展开、`BardExpectedGain` 定价值、`GreedyPolicy` 选最大、`SchedulePlan` 强制排班项。差别不在「规划算法」，在**输入相位**。

一次实战木桩（`Output/Release/Log/AEAssist4/Log-2026112120.log`，175.17 秒、无时间轴、solo、无药）与 `trace --schedule=free --opener=none`（150 秒）的对照：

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
2. **歌轴切点与 120 秒复唱边界重合**（**已修**，见下方）。`WM 43 + MB 43 + AP 34 = 120` 正好等于每首歌的复唱周期，切点按构造落在复唱就绪的边界上（`BardScheduler.cs` 的 `TryDueSong`：`remaining ≤ CutLead + 800`）。实测余量：AP→WM 只差 50 毫秒（晚切 0.69 秒），下一刀 WM→MB 差 0.36 秒即被判非法；过去这一刀会让**整条歌轴**搁置 5 秒（`SongBlockedUntil` 直接取 `BurstStepSkipGraceMs`），一个不到 2 秒的错过被放大成 5 秒相位漂移——实战 WM 到期到 MB 落地之间有 **1.49 秒无歌**、MB 晚 4.3 秒；模拟侧反方向 AP→WM 差 1.6 秒 → 同样 5 秒搁置 → AP 段 39.3 秒、第二圈爆发整体 +4.5 秒。
   **修法**：歌分支改用 `SongCutRetryMs`（`1000`，见 [policy-values.md](policy-values.md)），只重问「复唱转好没有」，爆发项继续按圈搁置 `BurstStepSkipGraceMs`；`SongBlockCount` 同时从「每次调用记一次」改成「每段搁置记一次」，否则读数会被重试次数刷爆。
   **新读数**（`2026-11-22`）：`trace --schedule=free --opener=none` 的 `songLapse=0ms/0`、`noteSkipped=song:1/1`、`cut AP>WM at=120900ms due=119000ms ready=120600ms margin=-1600ms`——即「切早了 1.6 秒、等 1 秒重问、仍在同一个 GCD 内补上」，不再有整段无歌；`eval --suite=selection` 的 `floors` 从 `FAIL(songLapse:lindwurm)`（`songLapse=8600ms`）变成 `PASS`（`songLapse=0ms`），`lindwurm` 单场 24484 → 24641；套餐 `aggregate` 22645.14 → 22686.29。
3. **起手资源**。实战开局 `soul=65`（上一场遗留）→ 4 发绝峰箭；模拟从 0 开始 → 2 发（`3g100` 3 发）。
4. **药水与时长**。模拟世界默认给了可用药水（`49235` 于 6.2 秒），生产侧 `BardPotionRule.IsConfigured` 未配则永不喝；且 `free` 场景钉死 150 秒，`--episode-ms` 不覆盖。

## 2 两边的共有缺口（不是「模拟器没学到」）

这几条在生产与模拟里一模一样，属于规则本身的形状：

| 缺口 | 现状 | 机制 |
|---|---|---|
| PP 单层即交 | 实战 23 发、模拟 13 发，绝大多数 1 层 | 档位 `BardPotencyScalings.cs:93-99` 1/2/3 层 = 100/220/360；排班面没有「持层」项 |
| DoT 快照不覆盖团辅窗 | 旧实机：四条 IJ 落在 38.6 / 74.8 / 108.7 / 145.6，全在窗外（团辅窗 [5,25) 与 [125,145)）；旧树的 gain 里 `IJ = 100 + 220×(1−clipped)²` 把续期节拍钉在剩 8–12 秒 | **P4 已改**：续期改由 `RefreshSlotGain`（快照差价）判，free 轴 IJ = `22.7s@1.48 / 65.2s@1.01 / 107.9s@1.00 / 138.9s@1.40`，`1.00` 桶 48.4 % → 27.6 %、`≥1.15` 桶 4.2 % → 43.7 %；起手窗头改由 `--target-burst-gcd` 决定（默认 3 ⇒ 队伍窗 [7.5, 27.5)） |
| 首条 DoT 早于猛者 | stormbite 0.00、caustic 2.38，猛者 1.46 | 逐帧贪心不推后一步，看不见「先猛者，这条 DoT ×1.1」 |
| 爆发锚在歌轴起点 | 猛者 1.46，团辅窗从 5 秒开始 | 无时间轴时 `_cycleAnchorMs` 取 WM 落地（`BardScheduler.cs:133-138`） |

DoT 那条与 `negative-results.md`（「靠挑时机买覆盖，这个自由度不存在」）是同一个结论：不是没想到，是**没有被排班化成必然**——所以 P4 没有把它做成排班项，而是把它做成估值判据（倍率值钱才刷），见 `negative-results.md` 的 P4 节。

## 3 为什么现有训练发现不了

1. 场景是手写固定相位：`free` 150 秒、GCD 恒定、队伍固定 `[5s,25s)×1.15`、初始量谱空；实战点（175 秒 / 2415 / soul=65 / 无药 / 无时间轴 / solo）不在集合里。
2. 相位扰动只由 `episode.PerturbSeed` 构造（`Episode/TrainingPerturbation.cs:29,64`），eval/trace/selection 默认不装；装了也只改平均值，不产生「分支间差 5 秒」的读数。
3. 目标函数当时是 `TotalPotency / max(1, ActiveMs) × 120s`（**P1 已换成加权威力**，现行口径见 §4.5），没有歌 uptime、DoT 快照覆盖、Coda、PP 层数。
4. 「训练」只动 7 个旋钮（`negative-results.md:129-135`），结构性问题不在搜索空间。
5. Fidelity 的 `UNTESTED` 恰好覆盖量谱/Coda/药水（`docs/contracts/brd-fidelity-v1.md:43,142`），cast-precision 已在 FAIL 区间。
6. 决策级搜索存在但停在分析命令里：`PriorityRolloutPolicy` 只解 GCD 车道、8 步前向（`tools/AEAssist4.BardAI.Trainer/Analysis/PriorityRolloutPolicy.cs:21`），结果不回灌任何策略；`PlanDeadlineSearch` 只被测试调用。

## 4 补哪几层：策略发现的四层机制

### 4.1 观测层（先让问题可见）

`trace`/`eval` 增加以下读数，写进 `BardProbeTracker` 与 summary：

| 读数 | 定义 |
|---|---|
| `songLapse` | 每次无歌时长、次数、断在哪个切点 |
| `recastMargin` | 切点 due 与该歌复唱就绪的差 |
| `dotSnapshot` | 每条 DoT 按倍率桶（1.0 / 1.15 / 1.15×1.15）的覆盖率 |
| `ppStacks` | 每次 PP 的层数分布（取施放前一帧；不做溢出层数） |
| `coda` | 每次 RF 的 Coda 数与 Encore 档位 |
| `buffOverlap` | 猛者/BV/RF/药 与团辅窗的交叠秒数 |
| `lockPerAction` | 逐动作 `(peak, spanMs)`；现在整场只有 6 条 `WORLD lock` |
| `weaveDenied` | 容量门拒绝的帧数与被拒动作 |
| `noteSkipped` | `NoteSkipped` 调用次数（含 grace 内重试），按歌/爆发分组 |

### 4.2 世界输入族

- `--skill-speed`（`GcdMsForSkillSpeed` 直接可用）三档 1000/1162/1300；只比相位稳定性与决策质量，不比 DPS（模型没有暴击/直击期望差）。
- 逐动作动画锁：`BardActionTable.cs:42` 现在全按 600 声明（药水 1500，`:57`），先按实测分档、再按动作填 `AnimationLockMs`。
- 起手状态族（`soul`/`rep`/`codas`/药水/队伍规模）与长度族（90/150/175/300 秒）、目标寿命族。

### 4.3 基因组：把策略结构搬进搜索空间

| 基因 | 取值域（由事实表推出） |
|---|---|
| `songAxis` | 三首歌排列（6 种）× 每首切点 × 织入槽偏好（1/2/3）× 复唱未就绪时「等或搁置」 |
| `burstAxis` | 猛者/BV/RF/Barrage 的 `GcdOffset` 与排列、绝峰暂缓参数 |
| `dotPolicy` | 窗头/窗尾/任意、提前量、最小剩余 |
| `ppPolicy` | 持到几层、诗心来源清单、溢出余量 |
| `weavePolicy` | 每 GCD 上限、槽位偏好、歌切让位 |
| `openerPolicy` | 前 8–10 个 GCD 的序列（搜索生成，替代手写 3g100） |

### 4.4 发现器：rollout → regret → 基因 → 蒸馏

1. 把 `PriorityRolloutPolicy` 扩到 oGCD 车道与歌切/心碎/侧风/九天，horizon 4–8、beam 32–128。
2. **regret ledger**：每个决策点记「贪心期望值 − rollout 最优值」，按决策类型聚合。这是自动发现的心跳——不需要人列问题清单。
3. **gene miner**：把高 regret 的重复模式翻译成基因组里的一个条件，用 suite 验证；不成立写进 `negative-results.md`。
4. **蒸馏**：rollout 的 8 步计划当教师，学生只能是「排班项 + 贪心 + gate」，目标写成「学生在同一 episode 上 regret ≤ ε」。

### 4.5 目标函数

`加权 objective + worst-case + 方差惩罚 + 硬下限（dotUptime / songLapse / weaveDenied / noteSkipped.song）`；硬下限默认 advisory（只打 PASS/FAIL 并点名场次，`--fail-on-floors` 才阻断）。场景加 `phase` 族（GCD 2415/2500、团辅窗 ±2 秒、DoT 相位 ±1 秒）。`Selection` 五场保持不动（跨代尺子），只读 audit 另设。

**现行目标函数（P1 之后的唯一口径）**：`ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120_000`，`WeightedPotency = Σ 威力 × 倍率`（倍率取世界结算的增伤快照：猛者 1.15、队伍支援 1.15、光明神尾声 1.02–1.06、药水 1.10 等），不含信念 / 暴击 / 直击。定义见 [objective-v3.md](../contracts/objective-v3.md)，`EpisodeResult.ObjectiveValue` 是唯一实现；v2 的原始威力读数**不可比、全部作废**。

`phase` 族里三根轴都带适应度压力：目标函数现在看得见倍率，团辅窗平移会改世界伤害、也会改 `WeightedPotency`，所以 `party` 不再是纯诊断轴（实测 `phase` 八场 `mean=28 737.15`、`worst=28 391.62`、`stdev=203.86`，±2 秒两场分开；报告打 `phase axes fitness=gcd,dot,party`）。

## 5 还没被挖掘的策略（都能由事实推出，不靠攻略）

| 策略 | 事实依据 | 现在为什么没有 | 发现路径 |
|---|---|---|---|
| 歌序重排（AP 进爆发窗） | Muse −4%/层；歌 45 秒、复唱 120 秒 | 43/43/34 写死 | `songAxis` 搜索 |
| 窗尾 DoT 快照 | 快照锁 45 秒，窗尾刷 = 45 秒 × 1.15 | **已由 P4 的快照差价判据回答**（`RefreshSlotGain`，排班项仍 `null`）：free 轴 `1.00` 桶 48.4 % → 27.6 %、`≥1.15` 桶 4.2 % → 43.7 %；「窗尾」这个位置不再是输入，判的是倍率差价 | regret ledger（已完成） |
| PP 持层 | 100/220/360 | 排班面没有这一项 | rollout 对比 |
| 团辅顺序与错位 | 猛者 1.15/20 秒、RF 1.02–1.06、药 1.10/30 秒 | P3 把槽位钉成 `101@0 / 118@0 / 25785@1 / 107@1`（四槽两拍）；`4⁴ = 256` 格点在**原始威力**尺子上扫过并配对否证（选优集 +0.87 %，`reference-101` 中位 −0.066 %、p = 0.82）。**P5 在加权尺子上重扫时 space 误钉了 `song-cut-lead-third-ms=11000`，读数作废；P5.2 改回 `9500` 后冠军 `0/1/1/3`（+0.30 %），三集 20 副本配对 +0.22 %／+0.02 %／+0.61 %（合计 +0.2225 %、p = 0.0027）⇒ 已采纳为新默认**，见 [negative-results.md](negative-results.md) 的 T4.2 节。同一次还加了「第几格」这一维（`BurstHeadStep.WeaveSlot`），格点从 `4⁴` 变 `4⁴ × 2⁴ = 4096` | 排列穷举（已扫完并采纳；织入槽维留给搜索自己选） |
| 爆发包只包最强 GCD | Encore 1100、Refulgent 700 | 没有「窗内 GCD 排序」层 | rollout 计划直接给出 |
| weave 让位 | 每 GCD 2 发、槽 1/2/3 | `MaxWeavesPerCycle=2` | 扩 rollout 至 oGCD |
| 目标消失/走位提前量 | `TargetLifeEstimator` 已有 | 只在恢复路径用 | `targetLife` 族 |
| 多目标 AoE | >2 目标规则已有 | 单人木桩不触发 | 多目标族 |
| 药水换时点 | 30 秒覆盖 20 秒窗+尾 | `BardPotionRule` 只在 BV/RF 后 | 基因组 `potionOffset` |

死亡/复活不在本表：它是**被动输入**，归 `recovery.md` 与死亡场景族，不当策略基因。

## 6 里程碑

| 里程碑 | 内容 | 验收读数 |
|---|---|---|
| M0 | 观测层 + `--skill-speed` | trace 九项读数、2415 下的断档率 |
| M1 | rollout 扩 oGCD + regret ledger | suite 的 top-20 regret 决策 |
| M2 | gene miner → PP / 窗尾 IJ / 切歌余量 | 每个基因 before/after objective + worst-case |
| M3 | 基因组 + CMA-ES + phase 族 | selection 五场重跑、负结果归档 |
| M4 | 生产化（排班/gate/文档） | 生产 trace 里 `songLapse=0`、`noteSkipped` 收敛（`2026-11-22` 前半已达成：2510 与 2415 两档都是 `songLapse=0ms/0`、`noteSkipped=song:1/1`，selection `floors` 由 `FAIL(songLapse:lindwurm)` 转 `PASS`）。另外三条被否证：T4.2 猛者槽位格点（`reference-101` 中位 −0.066 %、p = 0.82，且多出 `FAIL(noteSkipped:lindwurm)`）、T4.3 窗尾 IJ（六格读数退化到同一点，selection −30.74、phase −30.00）、T4.4 PP 持层（`ppStacks` 上移但 selection 五格全负、`reference-101` 中位 −0.038 %），默认值都保持原样。**这三条的尺子要分开看**：T4.2/T4.3/T4.4 全部是在 **P1 之前的原始威力尺子**上做的，当时目标函数看不见任何倍率；**T4.2 已在加权尺子上重判并翻转**（P5 那次 space 误钉 `11000` 读数作废；P5.2 改回 `9500` 后冠军 `0/1/1/3`、+0.30 %，三集配对合计 +0.2225 %、p = 0.0027 ⇒ 采纳为新默认）；T4.3 不必重跑——P4 已把它换成快照差价判据（结算见 `negative-results.md` 的 P4 节）；T4.4 不必重跑——PP 的 100/220/360 是固定威力、不吃任何增伤乘区，换货币对它逐位无影响。 |


