# 策略基因组、只读归因与库存缺口诊断

本页记录策略可表达维度（`StrategyGenome`）、模拟与真机的输入相位边界、帧级观测/伤害拆账归因与窗口库存/缺口诊断工具。以下全部诊断与研究工具均为只读观测面，不修改生产决策、不进入 `ObjectiveValue`、不替代逐副本配对判决。

## 策略基因组与维度账目（`Genome/StrategyGenome.cs`）

`search genome [--space=<path>] [--allow-research]` 只读打印当前基因组声明（总计 6 类基因、31 个声明维：**15 个可搜维**与 `SearchKnobs.All` 一一对应，**16 个未接线维**标为 `pending`，`StrategyGenomeSpace.RejectPendingKnobNames` 拒绝未接线维进入搜索）：

| 基因 | 可搜维（15） | 未接线维（16，`pending`） |
|---|---|---|
| `song-axis` | 3 首歌切点（`song-cut-lead-first/second/third-ms`）+ `song-cut-weave-lead-ms` | `permutation`、`weave-slot`、`not-ready` |
| `burst-axis` | 4 件窗头偏移（`burst-head-offset-*`）+ 4 件织入格（`weave-slot-*`）+ `apex-raging-remaining/cooldown-ms` + `burst-step-skip-grace-ms` | `permutation`、`raging-unweavable-offset`、`radiant-finale-unweavable-offset` |
| `dot-policy` | 0 | `anchor`、`lead-ms`、`min-remaining-ms`（对应 `WindowTailDot`，默认关闭且不进搜索面） |
| `pp-policy` | 0 | `hold-stacks`（`PitchPerfectHoldRule` 默认启用机制，非可调面）、`heart-source`、`overflow-margin` |
| `weave-policy` | 0 | `per-gcd-cap`、`slot-preference`、`song-cut-yield` |
| `opener-policy` | 0 | `sequence`（起手序列由 plan key 声明，非排班标量） |

- `discretePoints` 仅乘显式离散表维度，`searchablePoints` 再乘整数区间维度档数（`StrategyGenome.Counts`）。
- 组合/序列类规则（如自定义起手序列、跨拍多步 DoT 重配、逐窗 oGCD 排序）均不在当前标量 `SearchPoint` 表达域内。

## 模拟与真机的输入边界

生产与模拟世界共用同一决策代码；两者表现差异来源于输入相位与世界模型边界：

| 维度 | 模拟世界 | 真机环境 |
|---|---|---|
| GCD 基准 | `SimulatedActionTiming.GcdRecastMs = 2500ms`（裸装） | 随实际技能速度变化（如 2415ms） |
| 效果落地延迟 | 固定因果延迟 `StatusLandDelayMs = 300ms`（`WorldEventKind.StatusLand`，use 捕获资格、use + 300ms 挂状态与拍 DoT 快照） | 固定 0.3s 服务器处理延迟 + 实时网络抖动 |
| 队友支援窗 | 固定周期 `[5s, 25s)` every 120s（`SimulatedPartySpec.Default`） | 实际队友团辅施放时刻 |
| 起手资源与药水 | 灵魂之声从 0 起步，世界默认配置可用药水 | 继承上场残留量谱；药水仅在 `BardPotionRule.IsConfigured` 为真时生效 |

## 观测读数与只读伤害归因

### 九项运行观测（`Observability/ObservabilityReadings.cs`）

`trace` 与 `eval --suite=` 附带 9 项只读观测（不进 `ObjectiveValue`）：`songLapse`（断歌时长/次数/切点对）、`recastMargin`（切点 due 与复唱就绪之差）、`dotSnapshot`（DoT 按实际倍率直方图占比 + `ironJaws` 逐发锁定倍率）、`ppStacks`（施放前诗心 1/2/3 层分布）、`coda`（光明神尾声层数与返场余音档位）、`buffOverlap`（猛者/战歌/光明神/药水与团辅窗重叠秒数）、`lockPerAction`（逐动作动画锁峰值与跨度）、`weaveDenied`（容量门拒绝次数）、`noteSkipped`（歌按段计、爆发按次计）。另输出观测完整性计数 `obsGapMs` / `skippedFrames`。

`eval --suite=selection` 与 `phase` 附带 `floors`（`dotUptime` / `songLapse` / `weaveDenied` / `noteSkipped.song`），默认 advisory，仅传 `--fail-on-floors` 时阻断。

### 只读伤害拆账（`Scenario/PolicyAttribution.cs`）

`eval scenario` 与 `--paired` 对每份 parse 的 `world.DamageLog` 单遍切分出两套互斥穷尽的原始威力账（`judge = none`，不进 `ObjectiveValue` 与符号检验）：
- `ByAction`：按动作名拆账（DoT 带 `dot:` 前缀）。
- `ByWindow`：按固定宽度 `DefaultWindowMs = 30_000ms` 的客观时间片拆账（零填充时间序，非爆发窗）。
- **守恒恒等式**：`Σ ByAction = Σ ByWindow = Total = PolicyPotency`；配对比较时 `Σ 逐动作 Δ = Σ 逐窗 Δ = ΔPolicyPotency`。任一侧 `!IsReadable` 时返回空列表，不补 `0`。

## 窗口库存账与缺口/机会诊断

三组纯只读研究命令位于 `acr/tools/AEAssist4.BardAI.Trainer/Analysis/`：

```powershell
# 1) 窗口库存账（selection 走 episode 探针；reference* 走 fflogs replay 探针；--from-log= 可只读单份日志）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze inventory `
  --allow-research --sets=selection --copies=1

# 2) 机制缺口队列（按可兑现威力降序）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze gaps `
  --allow-research --sets=selection --copies=1

# 3) oGCD 充能池纯算术周期上界（不建世界、不读日志）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze opportunity
```

### 1. 库存账（`Analysis/Inventory/InventoryCommand.cs`）

以 `101 / 118 / 25785` 施放展开并合并连通段得到爆发窗，统计各资源（碎心箭、九天、侧风、诗心、尾声、双 DoT）在窗头到手层数 `a`、窗间正向观测增量 `g`、窗间消费 `s` 与前窗余量 `c`：

```text
capacityLowerBound = max(c + g, a + s)    // 不钳位至 cap，恒满足 a + s <= capacityLowerBound
```

- 分类：`a == cap` 为 `full`；`capacityLowerBound < cap` 为 `regen-capped`；其余窗头未满为 `headroom`。
- 诗心（受 0.8 随机判定影响）标 `observed-only`；尾声与双 DoT 标 `time-unbounded`（仅报窗头值）。
- **消费前采样契约**：episode（`BardEpisodeRunner.BeforeSettlement`）与 replay（`RoutineHost.InventoryRecorder`）均在动作结算前采样，取不晚于施放时刻的最后一帧。
- **两把尺子不可横比**：`probe=episode` 与 `probe=replay` 的窗口来源与时长不同，仅可同尺子纵向比较。

### 2. 缺口队列（`Analysis/Inventory/GapsCommand.cs`）

将窗间消费按充能结构区分为两类独立列，仅诊断不作判决：

- **无损可攒层数（`bankableCharges`）**：按单发消费前层数 `c` 判定（实测 `c >= 1`），满足 `c < cap` 且 `W − t <= (cap − c) × per` 方计入无损可攒（单充能动作 `c = cap = 1` 宽度恒为 `0`）。因忽略诗心对碎心箭复唱组的推进，该值为上界。
- **毛额 vs 可兑现（队列排序键）**：
  - `grossPotencyAtStake = bankableCharges × pot × (f − 1)`；
  - `spareWeaveSlots = max(0, weaveSlotsEstimate − otherOgcdUsesInside)`；
  - `deliverablePotencyAtStake = min(bankableCharges, spareWeaveSlots) × pot × (f − 1)`（唯一排序与求和键）。
- **相位搬移（`phaseShiftable`）**：单充能动作推迟只造成整体复唱后移，净额 `phaseShiftNetPotencyAtStake = count × pot × (f − 2)`（`f < 2` 时恒为负），单列 `kind = phase-shift`，不进 `actionable` 且不参与排序。

### 3. 纯算术机会上界（`Analysis/Opportunity/OpportunityCommand.cs`）

不运行模拟器，直接由动作复唱、充能上限与周期计算各 oGCD 的单周期理论发数、均匀窗内基线、最优相位窗内发数、相位稳定性与 `grossPotencyPerCycle`，并按是否能被三集 20 副本聚合观测标注 `needsTargetedReading`。

## 其余只读研究子命令

`Program.cs` 另挂接以下离线只读研究命令（全部不修改生产策略）：`analyze deviation`（单点偏离前缀威力差）、`analyze apex` / `apex-shadow`（绝峰/爆裂上界与离线状态表对拍）、`analyze headroom`（`dot-refresh` / `burst-gcd` 可兑现余量）、`analyze priority-facts` / `priority-model`（动作效果依赖图与单副本 beam 前瞻对拍）、`analyze gene-miner`（悔值 ledger 挖掘与配对验证）、`analyze dot-refresh` / `dot-ledger`（DoT 刷新账本）与 `search table`（配对重放学习状态桶优先级表）。
