# 诗人 ACR 现状、职业机制与重组方案（架构简报）

> 性质：只读调研汇总，供后续架构决策使用。没有运行 `--ai-run` 或 Simulator，运行时行为未经验证。
> 标注"未核实"的内容没有读到证据。行号为调研时的快照，改动后就对不上了。
> 仓库：G:\Work\AEAssist4。
>
> **T4 已落地（2026-11-06）**：生产不再是束搜索。现在的形状是 **L1 精确即时收益贪心 + L2 十位二值指挥**，
> 文中描述的 `BardResolver` / `BardPlannerBridge` / `BardDecisionLoop` / `BardSequenceSearch` / `BardTargetArbiter` /
> `BardValueEstimator` 等类型已整链删除。本文件保留为**调研快照与负结果证据**：判断与读数仍然成立，
> 但"现状"一词指 2026-11-06 之前。现行形状见 [`README.md`](README.md) 与
> [`decision-path.md`](decision-path.md)，切换做法见 [`plans/2026-11-06-bard-t4-switch.md`](../plans/2026-11-06-bard-t4-switch.md)。

## 0. 结论先行

1. 生产决策并不由 `BardTuning` 10 维驱动。生产每帧走规划器路径：`BardResolver` → `BardPlannerBridge`（`RunPlannerLoop` / `PlanDeadlineSearch`）→ 方案首步 → lane 执行，中间经过手写的合法性门。
2. 手写束搜索 `BardSequenceSearch.Decide` 生产不可达：`BardDecisionLoop.EnsureSequenceDecision`（`BardDecisionLoop`）没有生产调用者。下游的 `IsDue`、`DamageOgcdDue`、`BardWindowPlanner`、`BardTargetArbiter`、`BardSafetyPolicy.MustRefresh` 都是死路径。
3. `BardTuning` 10 维对生产决策效果为 0。生产固定使用 `BardTuning.Prior`（`BardAiRotationEntry.cs:118`）。`DotRefreshWindowMs` 没有任何读者（X4）。
4. 真正改变生产决策的学习产物只有 `candidate-prior.json`，它只覆盖 oGCD 首步，且需要领先 `PriorOverrideMargin=0.6` 才覆盖（`BardPlannerBridge.cs:216,937-992`）。
5. `plan-model.bundle.json` 被装载后置 null，不参与估值。原因是 `certification=0`（Development），而 `BardModelBundleResource` 的 `IsUsableForProduction` 只接受 Certified。因此值模型的"模型档"在生产中恒不命中。
6. 候选资格的生产判据是 Shared 层的七道手写门（`BardPlanningKernel.cs:833-900`）。这些门里的常量是手写的，正是第 3 点要替换的对象。
7. 爆发窗口有两个来源，合并是隐式 OR：时间轴声明（`BardStateProjector.cs:166-172`，`declaredBurst ?? BardBurstWindow.IsOpen`）与手动控制（`BardControl.IsBlocked`）。两者之间没有显式优先级。
8. 训练历史：唯一的训练入口是 `train`（10 维 OpenAI-ES）。已否决的路线很多（388 维 ES、D3 价格拟合、D4 续期价值、W10 坐标搜索、逐帧优势相加、LCS 门）。根因基本都是"收益落在 0.3% 噪声线内"或"特征与水平项共线被吸收"。
9. 仓库体量大头是可再生产物：`artifacts/` 约 5.2 GB、`.tmp/` 约 1.2 GB、`Output/` 约 1.1 GB。`Shared/Planning` 174 个文件中有 18 个生产不可达。

---

## 1. 职业机制（诗人，PvE）

数据来源约定：下文标"已确认"的来自游戏或日志；"手写"的是代码里的常量；"未核实"的没有证据。权威动作数据在 `src/AEAssist.ACR.Shared/Generated/Facts.g.cs`（由 `facts-export` 生成），事实唯一源是 `BardJobFacts`。

### 1.1 时序基础
- GCD 复唱 2500ms，固定，速度未建模（模拟器 `SimulatedCombatWorld` 的 GCD 逻辑，见 test/AEAssist4.Simulation）。
- 动画锁 600ms（真机峰值 535–540ms）。所有诗人技能瞬发。
- 排队窗口 500ms，每车道一发。阻塞原因有 Recast / AnimationLock / Cast（`SimulatedCombatWorld.Queue.cs:136-209`）。
- 死亡：清空自身状态与量谱，保留复唱。复活后记 `LastResurrectionAtMs`，恢复窗 30s。
- 射程：仅核实 `quick-nock` 与 `ladonsbite` 为 12y，其余以 Facts 的 `RangeYalms` 为准。

### 1.2 动作表（已确认项与手写项混合，见注释）
GCD：
- 重射 97，威力 160，挂鹰眼 3861 30s 20%。被爆发射击替换（Lv76）。
- 直线射击 98，威力 200。
- 伶牙俐齿 3560，威力 100，挂风蚀 1200 与毒 1201（均 RefreshOnly），附鹰眼 35%。
- 烈毒咬 7406，威力 150，替换 Lv64 的 100（Venomous Bite）。
- 狂风蚀箭 7407，威力 100，替换 windbite 113（Lv64）。
- 爆发射击 16495，威力 220，替换 97（Lv76）。
- 绝峰箭 16496，威力 140→700，随 SV 线性增长。前提 SV≥20，扣 100。
- 爆破箭 25784，威力 700，需 buff 2692（SV≥80 时给，10s）。
- 纷乱箭 7409，威力 280，需 3861 或 128。
- 影噬箭 16494，威力 200（纷乱箭中为 300）。
- 共鸣箭 36976，威力 640，需 3862。
- 返场余音 36977，威力 700/800/1100，需 3863（消耗尾声）。

oGCD：
- 猛者 101，120s 复唱，持续 20s，增伤 ×1.15。
- 战斗之声 118，120s，持续 20s。
- 光明神 25785，110s 复唱，需尾声≥1 并清空尾声，给 2964（20s）与 3863（30s）。层数 = 尾声种类，每层 +2%。
- 三首歌：贤者 114 / 军神 116 / 放浪神 3559，各 120s 复唱，持续 45s。
- 九天连箭 3558，威力 260，15s，唱歌中 +1 诗心。
- 完美音调 7404，威力 220，复唱 1000ms，消耗全部诗心（层 1=100，2=220，≥3=360）。
- 失血 110（130）、死亡箭雨 117（100）、碎心 36975（180）：15s×3 充能，共用复唱组 9。
- 纷乱箭 107，120s，变为 128（10s）并给 3862（30s）。
- Sidewinder 3562，威力 400，60s。威力未核实。

排除不进决策：112、7551/7553/7554、7557（`BardActions.cs:55`）。

### 1.3 状态与资源
歌：
- 放浪神状态 2216（暴击 +2%）、贤者 2217（伤害 +1%）、军神 2218（直击 +3%）（`BardStatusIds.cs:21-25`）。
- 循环：放浪神 → 贤者 → 军神（`BardSongCycle.cs:99-106`）。
- 每首自然持续 45s，复唱 120s。切短时为 43/43/34（`BardSongCycle.cs:16-22,43-62`）。
- 实测（lindwurm 2026-11-05，`BardSongCycle.cs:19-22`）：唱满 45s 时军神在 96.3s 结束，贤者要到 130.7s 才好，中间 34.4s 无歌。
- 周期偏移：放浪神 0、贤者 43s、军神 86s。

诗心（Repertoire）：
- 歌中每 3s 判定一次，判定点为 3、6、…、42s，共 14 次，每次 80% 独立伯努利（已确认：`docs/ffxiv-brd-pve.md:74`；`BardGaugeModel.cs:308-326,365-387`）。
- 层上限：放浪神 3、军神 4、贤者 0（`BardGaugeFacts.cs:28-37`）。
- 贤者不存层，每次获得使碎心/失血/死亡箭雨的复唱减 7.5s（`BardGaugeModel.cs:404-418`）。
- 换歌清零诗心（`BardGaugeModel.cs:158-226`）。
- 诗心在放浪神歌中还会给 Muse（已确认）。

灵魂之声（SV）：
- 范围 0–100，不随 GCD 累积，只靠诗心，每层 +5（`BardGaugeFacts.cs:76`；`SimulatedActionSpec.cs:501-508`）。
- 满 100 后仍给 SV，但 clamp 丢弃，即溢出。
- 溢出价（手写）：SV=35（`BardRollout`）；诗心层溢出价 140（`BardTuning.cs:54`）。

军神加速与 Muse/Ethos：
- 军神唱中每层诗心给速度 −4%（下限 0.84，`BardGaugeModel.cs:441-451`）。估值中未建模。
- 切歌时按旧层数发 Muse 10s：层 1–4 对应 1/2/4/12%（`BardGaugeFacts.cs:40-63`；`BardGaugeModel.cs:243-258`）。
- Ethos：自然到期只存 30s（`BardGaugeModel.cs:336-340`）。
- Ethos / Muse / PP 的可用性与歌相关（未完全核实，以 Facts 为准）。

尾声：唱歌各给一种，最多 3 种。光明神与返场余音消耗尾声（`BardGaugeModel.cs:228-235,260-275`）。

PP 威力：0 层不可用，1 层 100，2 层 220，≥3 层 360（`BardDamageModel.cs:260-266`）。

### 1.4 DoT
- 烈毒咬：45s，20/跳。狂风蚀箭 / 伶牙俐齿中的风蚀：45s，25/跳（Facts Statuses）。
- 全局 3s 时钟相位（`SimulatedCombatWorld.Time.cs:185-232`）。跳伤点在目标可选中且存活时结算（`SimulatedCombatWorld.Time.cs:211-223`）。目标消失后跳伤不结算。
- 宽限 1900ms（`SimulatedCombatWorld.Effects.cs:162-167`，非官方补丁）。
- 伶牙俐齿是 RefreshOnly。刷新收益阈值 ratio > 1.216（手写，由 675/555 拟合，`BardDotValuation.cs:45,168-169`）。剩余跳数估值 ceil，伤害 floor（`:53,:115-120`）。
- 快照：施加或刷新时锁定倍率与暴击/直击率（`SimulatedCombatWorld.Effects.cs:155-180`）。

### 1.5 爆发结构
- 20s 窗口由猛者、战斗之声、光明神组成（`BardWindowSchedule.cs:26-39`；`SimulatedActionSpec` 396-400）。
- 窗内 GCD 固定 2500ms，窗内只有爆发射击 220 档。
- 起手示例（`src/AEAssist.ACR.Shared/BardOpeners.cs:107-120`）：倒计时狂风蚀箭（countdown 1500）→ 放浪神 → 战斗之声 → 烈毒咬 → 光明神 → 猛者 → 爆发射击 → 药水 → 碎心 → 爆发射击 → 九天 → 返场余音。九天放在返场余音之前，是为了避免光明神被挡后连带损失（`BardOpeners.cs:16-21`）。
- 增伤乘子：猛者 ×1.15、光明神 +2%/层、贤者 ×1.01、药水 ×1.10（`BardDamageModel.cs:22,25`；模拟器 520-526，药水 `SimulatedActionSpec` 174-175）。
- 队伍增益手写：队伍 [5,30) ×2，支援 [5,25) ×1.15（`BardDamageModel.cs:29`；AGENTS）。

### 1.6 "攒资源、留到爆发"的机制含义
- SV 只靠诗心获得，且无衰减。因此攒 SV 只能靠歌中的诗心判定。
- 换歌会清空诗心，所以切歌本身会打断攒资源。
- 绝峰箭消耗 SV，爆破箭需要 SV≥80 才能获得其 buff。
- Ethos 与 Muse 的时间窗口在歌切换时结算，攒的是歌的层数。
- 留技能到爆发：oGCD 的 hold/commit 冗余或掉分（negative-results §4）。窗内没有"留"的契约，执行层无承诺机制。

### 1.7 未建模（游戏存在）
- 军神加速对 GCD / oGCD / 自动攻击的全部效果：仅模拟器建模（`BardGaugeModel.cs:441-451`），估值未建模。
- 技能速度与咏唱：模拟器有公式，Bard 固定 2500。
- 暴击与直击随机：估值用面板假设（暴击 5%/1.4、直击 1.25，`BardDamageModel.cs:45-54`）。
- 多目标衰减：`docs/ffxiv-brd-pve.md:59` 未解决，估值无 falloff。
- 2217 不一致：`BardDamageModel.cs:11-17` 注释说不入表，但模拟器世界表有 ×1.01（`SimulatedActionSpec` 524）。
- 团辅只有一条队友曲线（模拟器 AGENTS）。

### 1.8 数值来源分类
- 已确认（游戏或日志）：歌 45s / 复唱 120s；DoT 3s / 45s；诗心 80% 判定 14 次（`docs/ffxiv-brd-pve.md:74`）；Muse 1/2/4/12%、10s；Ethos 30s；SV+5；光明神 2/4/6%（docs:50,186）；绝峰 140–700、共鸣 640、返场 700/800/1100（docs:253-254）；复唱 120s 与 PP 1000ms（真机 2026-10-18，`docs/world-probe.md`）；2692 10s、1200/1201 45s；动画锁 535–540。
- 手写常量（生产或死路径均有）：43/43/34；LeadMs 2000（唯一经验值）；MinArmysMs 20000；`ProcPermille` 800（Facts）；刷新比 1.216；θ=2.0、slack 200、apexHold 5000、windowLead 250、deadZone 0.04、溢出 35/140（`BardTuning.cs:28-61`）；DefaultWindowMs 20000；OGCD 默认 60s、道具 30s；宽限 1900；队伍/支援乘子。
- 未核实：Sidewinder 400；各动作射程；死亡后 10 秒不重挂 DoT 的细则；`docs/ai-acr/valuation.md`（未读）。

---

## 2. 当前 ACR 决策管线（生产路径）

### 2.1 装配与每帧调用图（T4 之后的形状）

> 本节原记束搜索链的装配与每帧调用图，那套代码已在 T4 整链删除。下面是现行两层的同一张图；
> 想回看旧链的形状，读 [`plans/2026-11-06-bard-t4-switch.md`](../plans/2026-11-06-bard-t4-switch.md) 的 §1 对照表。

- 装配：`BardAiPackageEntry.CreateRotation` 只做一件事——`DirectivePolicyResource.Load()` 读出嵌入的位策略，
  再交给 `BardAiRotationEntry.Create(control, host)`；后者组装 catalog、两条 lane 的 resolver 委托、命令与 UI。
  旧链那套 `BardPlanningKernel` + 模型 bundle + candidate prior 的装载顺序随 W5 一起删了。
- 每帧：`BardAiRotationEntry` 的两条 `Resolver(...)` 委托 → `BardPolicy.ResolveGcd` / `ResolveOgcd`
  → `BardTwoLayerResolver` 同名方法。
- `BardTwoLayerResolver.Refresh` 的顺序（一次刷新，两条 lane 共用）：`BardControl.Advance` → 设置同步
  （`BurstEnabled`/`DotEnabled`/`BannedActions`/`IronJawsSafety`）→ 帧门 → `BardObservation.Refresh`
  → `BardStateProjector.Project` → `BardConstraintSource.ContributeMerged` → `UpdateDeathState`
  → `ReconcilePendingSubmission` → `TrackBurstWindow` → `RecordLiveState`。
- 决策：L2 出十位（`DirectiveFeatures` + `DirectiveNet`）→ L1 的 `GreedyCandidates.Collect`
  → `ApplySafetyLayer`（恢复期剔爆发开关）→ `ForcedIronJaws`（安全层改判）→ `GreedyExecutor.Select`
  → `IntentBuild.Gcd` / `IntentBuild.Ogcd`（预拉窗口内带 `prePull: true`）。
- 估值：只有一条路——`BardExpectedGain.Of` 的即时收益（直伤 + DoT 差值 + 灵魂之声存量）。
  没有束搜索、没有 `V(h)`、没有 `BardValueEstimator` 的三档回退。

### 2.2 生产判据清单（规则 · 位置 · 能否由数据替代）
1. 让路门：`BardResolver`，`PlanFirstIntentGate.MustYield`。时序规则，不宜替代。
2. 首步合法性五道：`BardResolver` unknown-action、`:917` wrong-lane-kind、`:923` burst-switch-held、`:939/946` target-gone、`:955/957` dot-guard。协议或安全规则，不宜替代。
3. IsDead 与 HasAttackableTarget：`BardResolver.cs:479,484`。不宜替代。
4. 安全冗余裁剪 0–5s：`BardResolver` `ClampSafetyMs`，输出只进死路径。可删。
5. 先验覆盖：`BardPlannerBridge` margin 0.6；`:227` OgcdOnly；`:937-992` 触发条件。可由学习阈值替代。
6. 叶值闭式下界：`BardValueEstimator`；`BuffCarryFillerFallbackPotency=220`（`:388`）。可由训练替代，但需先有认证模型。
7. 内核常量：`BardPlanningKernel.cs:37` MinimumDotTicks=4；`:46` PrePullLandingGuardMs=300；`:64` PrePullLandingDelayMs=1200。部分可由数据替代。
8. 候选门七道（`BardPlanningKernel.cs:833-900`）：`BurstSwitches`、`BurstAnchor`、`BardApexGate`、`BardSongCutGate`（`:865`）、`BardPitchPerfectGate`、`BardHeartbreakGate`（HoldHorizonMs=37500 `:41`，HoldSinceMs=20000 `:44`）、`BardDotRefreshGate`（RefreshDeadlineMs=3000、SnapshotRefreshWindowMs=8000、RefreshRatioThreshold=1.216，`BardDotRefreshGate.cs:49,66,79`）。这是候选资格，最适合由训练替代。
9. 歌周期：`BardSongCycle.cs:50-56`。游戏机制，不宜替代。
10. 伤害与倍率表：`BardRateModifiers.cs:65-83`；`BardDamageModifiers.cs:54-60`；`BardRewardModel.cs:44` TickPhaseMs=0；`BardPotencyScalings.cs:67-69`。游戏事实，应只来自 `BardJobFacts`。
11. 爆发开关价：`BardObservation.cs:765-771`（窗内 120/80/100，窗外 750/400/250/560）。可由数据替代；`BardValuation.BurstSwitchScale` 未接线。
12. 换歌估值：`BardObservation.cs:801-809`（SameSongReprice 60、SongOpportunityDivisor 45000）。可由数据替代。
13. 恢复期：`BardRecoveryController.cs:262-266` 补歌；`:435-439` BurstSoonMs。协议规则。
14. 首步 token 与 PendingSubmission 回执：`BardResolver`。协议规则。
15. 模型装载门：`BardAiPackageEntry.cs:53`（两层架构下只剩 L2 的 `directive-policy.txt`）与 `BardModelBundleResource`（旧链的值模型装载门，随搜索链下线）。与数据替代直接相关。

### 2.3 死路径（生产不可达，只被测试或工具引用）
- 整条手写束搜索：`BardSequenceSearch`（Decide / Expand / CollectGcdCandidates；`DefaultIronJawsSafetyMs` 与 `IronJawsDue` 因常量与测试仍被引用）、`BardOgcdOptions`（`Collect` `:97/:209`）、`BardSequenceValuation`（`IsDue :16` 调用方 1 处 `BardOgcdOptions`；`DamageOgcdDue :28` 调用方 1 处 `:237`）、`BardWindowPlanner`（`ChooseWindowStart :121`，`WindowGateLeadMs` `:157`，`WindowDeadZone` `:140`）、`BardWindowSchedule`、`BardTargetArbiter`（`FillSlotBitmap :26`，`ChooseSecondary :77`）、`BardSafetyPolicy.MustRefresh :33`（`ClampSafetyMs` 仍活，输出只进死路径）、`BardDamageModel.ObjectiveDamage`（生产引用 0，测试 4，工具 2）、`BardSearchRequest`、`BardSequenceDecision`、`BardCandidateScore`、`BardRolloutRules`、`BardSongSchedule`。
- `BardDecisionLoop` 类本身仍活（`TryBeginRefresh`、`EndRefresh`、`DropCrossFrameStateBefore`、`ClearOnRecoveryEdge`、`SongPlan`、`IronJawsSafetyMs`），但 `EnsureSequenceDecision`、`EnsureWindowStart`、`CopyCandidates`、`ModelScore`、`BuildSearchSettings`、`FillSlotBitmap` 是死的。
- 仅测试或工具引用：`BardPolicy.CopyCandidates / CopyGcdCandidates / CurrentRoot / EstimateReturnToGoOf`；`IBardOgcdCommitObserver`（训练器接缝）。
- 未核实：`ActionTables`、`BardSongCoverage`、`BardRollout`、`BardStatusIds` 的生产可达性，只按引用计数判断。

### 2.4 BardTuning 10 维的决策侧消费者（全部在死路径）
| 维 | 字段 | 决策侧消费者 | 生产效果 |
|---|---|---|---|
| 0 | PartyBuffWeight θ | ObjectiveDamage、BardWindowPlanner、BardSequenceValuation.PartyCredit | 0 |
| 1 | DotRefreshWindowMs | BardValuation.FromTuning 存入后无读者（X4） | 0 |
| 2 | DotRefreshRatio | BardSequenceValuation.cs:54-55 | 0 |
| 3 | ApexHoldForWindowMs | BardSequenceValuation.cs:120 | 0 |
| 4 | PitchPerfectSlackMs | BardSequenceValuation.cs:89 | 0 |
| 5 | WindowGateLeadMs | BardWindowPlanner.cs:157；BardSequenceValuation.cs:118 | 0 |
| 6 | WindowDeadZone | BardWindowPlanner.cs:140 | 0 |
| 7 | SoulVoiceOverflowPrice | BardSequenceSearch.cs:196；BardRollout.cs:327 用 Prior 常量 | 0 |
| 8 | RepertoireOverflowPrice | BardSequenceSearch.cs:197 | 0 |
| 9 | OgcdSetBranches | BardOgcdOptions.cs:91 | 0 |

训练参数只经 `BardPolicy.Create(float[])`（`BardAiRotationEntry.cs:29`，仅工具调用）。用户设置同理：`WindowPlan` 仅死路径读（`BardDecisionLoop.cs:364/391`）；`IronJawsSafety` 仅死路径读（`BardDecisionLoop`，默认 2s，`BardAiSettings.cs:164`）。`SongPlan` 只影响恢复补歌（`BardResolver` → `BardRecoveryController.cs:262-266`）。

---

## 3. 时间轴与手动控制

### 3.1 时间轴数据模型
- 全部为 long 毫秒，t=0 为战斗开始（`ICombatTimeline.cs:8`）。
- `TimelineSchedule`（`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineSchedule.cs:15-20,36-48`）：LengthMs、Segments、DotBlacklist、Targets、BurstWindows。没有独立的 FightEnd，ACR 侧 `FightEndMs = LengthMs > 0`（`BardTimelineAdapter.cs:41`）。
- `TimelineSegment`：半开区间 [StartMs, EndMs)，Window 是 `TimelineWindowFlags`：Untargetable=1、Invulnerable=2、ActionLocked=4、PlayerDead=8（清自身 buff、歌与量谱，不动目标 DoT 与复唱）。
- `TimelineBurstWindow` + `TimelineBurstMode`：Allowed=0（20s 窗必须整段落在时段内）、Forbidden=1（与 20s 窗重叠即禁）。
- `TimelineTarget`：DataId、Role（Focus=0 最多 2 个同时可选中；Aoe=1）、SpawnMs、DespawnMs?、Targetable（半开，空表示整存活期可选中）。ObjectId 仅合成世界用，实战恒 0。
- `TimelineDotBlacklistEntry`：DataId≠0。
- ACR 侧 `BardTimeline`（`BardTimeline.cs:18-38`）：窗口、FightEndMs、Targets、DotBlacklist（uint[]）、BurstWindows。`BardTimelineFlags` 没有 PlayerDead，已并入 ActionLocked（`BardTimelineAdapter.cs:28-29`）。

### 3.2 时间轴来源
- JSON 格式：`docs/contracts/fight-schedule.md`（schemaVersion=2）。解析 `src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineScheduleReader.cs:15-50`；校验 `:203-256`（Focus 可选中 >2 抛错 `:253-254`）；`burstWindows` `:178-201`；`ParseBurstMode :286-291`。
- 生产路径：`EncounterTimelineLoader`（`Timelines/{territoryId}/*.json`，回退 default，`FindCandidates :72-97`）→ `CombatRoutineService.ResolveActiveTimeline`（`CombatRoutineService.cs:498-531`：场景 → acrId → 用户临时选择 → 第一份；失败时 Warning 并无轴）→ `:436` `_timelineSnapshot?.Set(...)` → `CombatTimelineProvider` → `BardAiRotationEntry.cs:113,115,120`；`RefreshTimeline :165-176`（引用变化才重建）。
- 真实战斗的时间轴是否自动产出：未核实。代码中只见用户或编辑器放置的 JSON。`FflogsV2ScheduleDraft.cs` 可生成草稿，目标表留空。
- 模拟：`test/AEAssist4.Simulation/Schedules/{m1s,m2s,lindwurm}.json`，三份都声明 burstWindows，均为 mode=allowed。`SimulatedCombatWorld.Frame.cs:112-122` 只在有轴时逐帧推进 `CombatElapsedMs`。
- 无轴时"自动推算"的实际输入：`BardBurstWindow.IsOpen`（`BardBurstWindow.cs:51-80`，只看自身开关 buff 与复唱）；`BardWindowPlanner.ChooseWindowStart` 只用周期性的队伍相位 PartyPeak，但它是死路径，所以生产中无轴时的窗口决定未核实。

### 3.3 时间轴的消费点
- 开关层：`BardStateProjector.cs:171-173` `declaredBurst = BurstAllowanceAt(facts.TimelineElapsedMs ?? state.NowMs)`；为 null 时退回 `BardBurstWindow.IsOpen`。`BardTimeline.BurstAllowanceAt :149-173`（Forbidden 压 Allowed `:163-164`；仅 Allowed 声明时窗外为 false `:172`）。
- 规划器合法性：`InBurstWindow` 被 `BardPlanningKernel.cs:833`、`BardApexGate.cs:98`、`BardHeartbreakGate.cs:67` 读取（具体影响未核实）。
- 候选门：`BardPlanningKernel.cs:833`（窗口已知且不在窗内则不交 `BardBurstSwitches.IsSwitch` 动作）、`:845` `BardBurstAnchor.MayOffer`。
- DoT：`BardObservation.cs:481` 按 DataId 判黑名单 → `BardCandidateGate.cs:62,100`、`BardTargetArbiter.cs:39,57`、`BardRecoveryController.cs:367`、`BardSequenceSearch`。
- 目标选择：`BardTargetArbiter`（EstimatedDotTicks ≥ RequiredDotTicks）。
- 寿命：`BardObservation.cs:562` → `TargetLifeEstimator.Estimate`（`TargetLifeEstimator.cs:41-126`，despawn 与 HP 外推取 min `:88`）→ `BardRollout.cs:308,317,477`。
- oGCD 窗：`BardOgcdOptions` `!control.BurstBlocked`。歌切换：`BardDecisionLoop` songOnBurst 只看 BurstBlocked，不读时间轴；`BardPolicyMode`。
- 投影：`BardTimelineProjection.cs:62-99`；`Invulnerable` 不投影（`:108-110`）。
- 窗口评分：`BardWindowPlanner`（Untargetable 格记 0 `:98`；FightEnd 截断 `:89`）。死路径。

### 3.4 手动控制
- `BardControl`（`src/AEAssist.ACR.BardAI/Ai/Runtime/BardControl.cs`）：`_burstDisabled` / `_dotDisabled`（`:17-18`，ApplySettings 写入）；`_banned` ulong 位图（`:21`，位 = BardAction 枚举值）；`_burstSuppressUntilMs` / `_dotSuppressUntilMs` 为绝对解禁时刻，默认 long.MinValue（`:29-30`）；`_lastAdvanceMs`（`:37`）。
- 属性：`BurstBlocked :40 = disabled || IsSuppressed`；`DotBlocked :43`；`BannedActions :66`；`Constraints :156`。
- 方法：`ApplySettings :72-77`（唯一调用 `BardResolver`，训练器 `BardEpisodeRunner.cs:281`）；`Advance :91-101`；`SuppressBurst :107` / `SuppressDot :111`；`Suppress :115-127`（已有更晚 until 则保留）；`IsBlocked :162-185`（约束 IsProhibited，时基未知则保守 true `:179-180`）；`IsBlockedBy :195-202`（BurstShot 对名单豁免 `:195`；爆发类标签 `:199-200`；DoT 类标签 `:201-202`）；`ParseBannedActions :207-220`。
- 对外命令 `BardAiCommands.cs:24-53`：SuppressBurst / SuppressDot，时长 = LockSeconds 四舍五入到秒，时基 `frame.Header.SampledAtMs`（`:43`），输出 Chat.Print（`:50`）。
- 设置 `BardAiSettings.cs`：`burst`（Toggle 默认 true，`:107-110`，说明"关掉后猛者/战斗之声/光明神/纷乱箭一律不出手"）；`dot`（默认 true，`:116-119`）；`ban`（OrderedUniqueList，Capacity 8，`:124-134`，爆发射击禁不掉）；`lock_seconds`（Slider 默认 60，15–180 step 5，`:149-159`）；`iron_jaws_safety`（0–5 秒，默认 2.0，`:160-170`）；`opener`（Select 默认 "3g100"，`:94-104`）。mutation `:209-216`（burst.on/off、dots.on/off、ban.clear）；Preset restore `:219-222`；按钮 restore `:135-143`；热键 `:174-206`（Ctrl+B / Ctrl+Shift+B / Ctrl+G / Ctrl+Shift+G 为 mutation；Ctrl+Alt+B / G 为 SuppressBurst / SuppressDot 命令）；Panes `:225-237`。
- 持久化：设置键经宿主设置系统，具体存储路径未核实。定时抑制是运行期内存态，不持久化。`ResetForNewRotation` 是否清空它未核实。

### 3.5 两条路径的合并（核心问题）
- 两套时间戳：手动用 `SampledAtMs`（`BardResolver` Advance；`BardAiCommands.cs:43`）；时间轴用 `TimelineElapsedMs`（`BardObservation.cs:296` 写入；`:251-255`：真机取 `Encounter.CombatElapsedMs`，否则进战斗边沿重锚；`BardState.cs:66`）。`BardAiCommands.cs:35-42` 记录过一次时基错配缺陷（B2）。
- 没有显式优先级，二者在不同层做 OR：
  - 爆发：时间轴只写 `state.InBurstWindow`（`BardStateProjector.cs:171-172`），不改 BardControl。手动硬禁走 `BardControl.IsBlocked`（`BardCandidateGate.cs:58`、`BardRecoveryController.cs:301,376`），以及约束 `BardConstraintSource.Contribute`（定时窗口或开关 open-ended；名单逐条 ActionBan；这个文件的 `Contribute` 入口现在在 `:216` 附近，名单那段在 `:221-230`）。时间轴 Allowed 不解除手动禁用（代码路径推断，未见读取时间轴的分支）。T4 之后这条判据没有变，只是消费点从束搜索的候选域换成 `GreedyCandidates.Collect` 的位过滤 + `kernel.IsLegal`。
  - DoT：时间轴黑名单（DataId）与手动 DotBlocked 在候选层同为"禁止"，互不覆盖。
  - 歌轴只看手动 BurstBlocked（`BardDecisionLoop`），不看时间轴 Forbidden。
  - 时间轴 Forbidden 压 Allowed 只在 `BardTimeline` 内部（`:163-164`）。
- 约束生产者 Owns（`BardConstraintSource.cs:83-88`）只含 5 个手动或复活守卫来源，不含时间轴。时间轴经 `PlanTimelineEvent` 投影（`BardTimelineProjection.cs`）。
- 结论：爆发允许 = 时间轴（声明）∧ ¬手动禁，是隐式的，且两者时基不同。这是第 2 点要解决的问题。

### 3.6 安全相关
- `IronJawsSafetyMs`：注入路径 `BardResolver` `SyncIronJawsSafety` 直接写 `_decision`，不经 BardControl（注释 `:1063-1064` 说明数值旋钮走公开属性注入）。使用点 `BardDecisionLoop`（伶牙俐齿冗余改判，`IronJawsSafetyMs>0 && MustRefresh`），属死路径。
- 训练器 `EpisodeScenario`（`BurstBlocked` / `DotBlocked` / `BannedActions`，`EpisodeScenario.cs:22-26`）注入手动控制作为夹具，不是可训参数。`lock_seconds` 是否参与训练：未核实。

---

## 4. 训练与评估管线

### 4.1 训练产物
- 10 维 `BardTuning`（`BardTuning.cs:20` Count=10）：PartyBuffWeight 2.0、DotRefreshWindowMs 8000、DotRefreshRatio 1.216、ApexHoldForWindowMs 5000、PitchPerfectSlackMs 200、WindowGateLeadMs 250、WindowDeadZone 0.04、SoulVoiceOverflowPrice 35、RepertoireOverflowPrice 140、OgcdSetBranches 4。默认即手写先验 `BardTuning.Prior`。
- `train`（唯一的 ES 训练入口）：`tools/AEAssist4.BardAI.Trainer/EvolutionStrategy.cs`，镜像采样 + 秩塑形（`:4-8,77-99` Ask，`:102-132` Tell，秩 `:111`，Sigma 衰减 0.995、下限 0.002 `:131`）。`EvolutionStrategy.cs:8` 注释写"≈280 维、种群 24"，已过时。目标 = `EpisodeEvaluation.EvaluateAll` 的 ObjectiveValue = ExpectedDamage + PartyBuffDamage，无塑形（`TrainCommand.cs:182`，`EpisodeResult.cs:179`）。产物 `artifacts/bard-ai/genome.json`（`TrainCommand.cs:281-282`），日志 `artifacts/bard-ai/train-log.csv`（`:160-165`）。`CompareOnRuler`（`:26`）需 95% 下界 > 0。运行时是否读取 genome.json：未核实（默认用 Prior）。
- S7 十维坐标搜索是人工扫描，不是 ES（`readings.md:156-170`）：训练族 +0.22%，尺子 −0.1%，留出 mix7 −0.9%，未采纳。

- `plan-model.bundle.json`（**已随 T4 删除**）：由 `tools/AEAssist4.Planner.Cli` 的 `train-model` 生成，那个工程已下线。标签 = 滚动教师搜索（PlanTeacher），默认 budget 500000，fightLength 60s。模型臂走训练器里的 MLP 拟合（`PlanMlpTrainer` 与 `PlanLinearValue` 都已在 T4 删除），盲零基线作对照。导出前 `PlanModelBundleLoader.Inspect` 校验（这个类型仍在），失败 FailGate。仓内产物标记 `source=dev-uncertified`、`certification=none`。运行时当前不用（见 2.2 第 5、15 条）。Trainer 的 `plan-model-reading` 子命令读它并写 `artifacts/planner/dev/plan-model.reading.json`，是"凭据门"的唯一证据——该子命令同样在 T4 删除。

- `candidate-prior.json`：由 `eval fit-candidates`（`FitCandidatesCommand.cs`）生成。输入是 `eval deviants --pairs --json` 的同父候选标签（首步强制 + 生产续跑实测回报）。模型 `score(a,s) = bias[a] + Σ w[a][i]·z(f_i)`（`:15`），165 维（`:34`），240 epochs（`:37`），lr 0.08 衰减 0.02（`:40,43`），L2 lambda 300（`:57`），split seed 10016（`:56`，train = Seed<split，`:67-68`）。运行时链路：`BardCandidatePriorResource` → `BardAiPackageEntry.cs:53`（T4 起这条链路已删除，两层只装载 `directive-policy.txt`）→ `BardCandidatePrior.cs TryScore :73`。采纳数字（32 seed +0.95%，留出 64 seed +0.69%，CI 下界均 >0）只来自注释，未核实。设计教训（`FitCandidatesCommand`）：闭式 top-1 0.397 → 静态动作表 0.679；165 维岭回归 regret 96.5 → 65.1 但 top-1 不涨。缺的是动作级先验，不是更深的网络。

- leaf 残差链（dev）：`eval leaf-log`（`LeafLogCommand.cs:34,96`）→ `artifacts/planner/leaf-log.jsonl`；`eval leaf-train`（`LeafTrainCommand.cs:26-38,99`）→ `artifacts/planner/residual.model.json`（三臂：残差 MLP、线性残差、盲零）。运行时无引用。`LeafTrainCommand.cs` 是工作区唯一未提交改动，不要删。

### 4.2 数据来源
- `artifacts/fflogs/v2/`（394 MB，每场 kpi/parse 缓存，`.token.json`）；`v2-101-aN`、`v2-102-aN` 每份 11–36 MB；`reference/` 1.47 MB；`reference-101` / `-102` 各约 1.7 MB；`top20` 2.9 MB；`schedules/` 含 `fights.json` 与 fight10-* 原始与摘要，以及 `Download-BardTop.ps1`、`Analyze-Downtime.ps1`。
- `artifacts/fflogs/reference/reference-sequences.jsonl`（20 行，605 KB）：每行一场 parse，字段 `{rank, player, server, patch, reportId, fightId, bardActorId, bossActorId, aDPS, rDPS, durationMs, kill, actions:[{t,id,name,kind,mapped,target}]}`。来源是 FFLogs v2（cn.fflogs.com）top-20 aDPS，导入器 `tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2Importer.cs`（未读）。参考集与 reference / reference-101 / reference-102 的 manifest 映射未核实。
- heldout：`artifacts/fflogs-heldout/heldout-{101,102,104}`（用途未核实）。
- 参考集清单：`artifacts/bard-ai/dataset/manifest.json`（特征 schema v2）；`artifacts/baselines/{a0,b1,b2,b3}/manifest.json`（评估基线）。
- fight schedule：`test/AEAssist4.Simulation/Schedules/{lindwurm,m1s,m2s}.json`（schemaVersion 2）。lindwurm lengthMs 390000，untargetable 段 209900–221500ms。由 top-20 aDPS parse 标定。解析器 `FightScheduleFile.cs`。

### 4.3 世界模型与保真度
- 训练环境：`test/AEAssist4.Simulation`，`SimulatedCombatWorld` 分部（Action / Damage / Effects / Queue / Recast / StatusTimeline / Gauge / Schedule 等）、`StatusRuntime`、`BardGaugeModel`、`SimulatedProcScript` / `SimulatedProcSampler`（脚本化 proc）、`VirtualClock`、`Profiles/brd-research-7x-l100.json`（RequireDeployable 门）。
- 队伍：`SimulatedPartySpec.Default`，每 120s 的 [5s, 25s) 段玩家伤害 ×1.15（negative-results §18）。
- 保真度现值（`readings.md:474-527`，2026-11-01，B6 棘轮）：

| 副本 | cast | DoT 主目标窗 | DoT 全目标覆盖 | buff |
|---|---|---|---|---|
| lindwurm | 95.1% | 100.0% | 100% | 100% |
| m1s | 96.9% | 92.1% | 82.4% | 100% |
| m2s | 93.0% | 83.6% | 73.2% | 100% |

阈值 `config/fidelity-thresholds.json`：lindwurm 82.9/66.0/78.2，m1s 84.8/83.0/87.0，m2s 78.5/68.4/73.5（`readings.md:501-505`）。`readings.md:525-527`：量谱、诗心、多目标 DoT、队友 buff 相位未认证；"deployable=true 不代表世界可替代日志"。

- 内部机制（DoT、状态、资源的实现）：未逐个读取。

### 4.4 评估与验收
- `eval --suite=selection --allow-research`（`readings.md:121-139`）：5 场，free（150s）、burst-locked、dot-locked、banned（各 120s）、lindwurm（378.4s）。
- aggregate 读数：A0 29642.97（`readings.md:27`）；B2 29614.02（`:43`，旧口径）；B3 + rollout 修复后 29058.59（`readings.md:397-406`，当前基线，日期未核实），较 B2 −1.9%。
- aggregate = ExpectedDamage + PartyBuffDamage，按 120s 折算。
- KPI 五原则（`docs/ai-acr/evaluation.md:7-11`；`docs/contracts/brd-kpi-v1.md`）：
  1. 爆发与对齐（burst-window-actions、party-align-share、own-buff-align-share，威力加权 `evaluation.md:35-36`）
  2. 空转（idle-free ≤ 同副本 top-20；无参考退到 <1，`evaluation.md:44,85-90`）
  3. DoT（dot-uptime ≥ 95%；dot-snapshot-net ≥ 0）
  4. 资源（resource-waste 逐项报告，不设门，`:108`）
  5. 控制（control-violations = 0 为硬项，`:115`）
  指标不进训练目标（`evaluation.md:162`）。gate = 五原则逐项非回归，任一硬项劣化即否决（`:168`）。
- KPI 基线 A4（`readings.md:177-203`，2026-10-25，旧口径，`:188-190` 声明不作现值）：free abc-uptime 100.8%，idle-free 1.245，party-align 82.8%，dot-uptime 100%；dot-locked dot-uptime 0%（DoT 关）。B3 后的 KPI 现值需重跑 `eval kpi --allow-research --suite=selection`。
- gate 实现：`.github/workflows/gate.yml` 已写，但 `gate.yml:23` 明说"尚未在真实 runner 上跑过"。`KPI read-only` 步骤（`:125`）`--suite=reference --thresholds=config/thresholds-7.5.json`，无 `--fail-on-regression`（`:117-119`）。`config/thresholds-7.5.json` 存在性未核实。

### 4.5 Trainer 命令分级
顶层 mode（`Program.cs:257-277`）：train、eval、run、fflogs-benchmark、fit（`:261` NotYetImplemented）、fit-terminal-value（`:264`）、dot-timing（`:267`）、window-order（`:269`）、intent-match（`:271`）、bundle（`:273`）、trace（`:274`）、death-recovery（`:275`）、ogcd-loss（`:276`）、plan-model-reading（`:277`）、facts-export（`:37`）、fidelity（`:39-42`）、baseline。

eval 子命令白名单（`Program.cs:25-28`）：kpi、decisions、ceiling、structure、kpi-reference、kpi-thresholds、reconcile、siblings、stability、e2e、ratio、deviants、fit-candidates、leaf-log、leaf-train。不在表中的 utility、prices 在 `:83` 报 UnknownCommand。

- A 生产或验收主路径：train（`TrainCommand.cs`）；eval 默认（selection / baseline，`EvalCommand.cs`）；eval kpi（gate 用）；eval kpi-reference、kpi-thresholds（`ThresholdsCommand.cs` 525 行）；facts-export（gate 用）；fidelity（`FidelityCommand.cs` 1338 行，B6 棘轮）；fit-candidates + deviants（candidate-prior 生产链）；plan-model-reading（凭据门）；bundle（交付文件，调用方未核实）。e2e（`:208`）注释自称"唯一采纳尺子"，但仓内 0 处脚本引用，存疑。
- B 只读诊断：ceiling（D0 离线测量）、decisions（D1）、death-recovery、ogcd-loss、ratio（仅 `ReferenceSuiteTests.cs:95`）、fflogs-benchmark（`FflogsReplayTests.cs:153`）、run、structure（D6 已冻结）、reconcile。除 `ratio`、`fflogs-benchmark`、`death-recovery` 外，其余子命令与它们读的报告在 T4 的 W6 一并删除（`Program.RemovedInT4` 留了墓碑），这里的清单是历史。
- C 已否决或墓碑：fit、fit-terminal-value（`version-drill.ps1:752` 仍引用）、dot-timing（X2 已删）、window-order、intent-match（X2 已删）。utility / prices 已删（R4.3，D4 / D3）。`--party-buffs`（§18）、`--prices`、`--utility` 已删。
- D 无人引用或失效：siblings、stability、trace（0 处）；leaf-log / leaf-train（残差无人读）。
- 失效脚本：`tools/version-drill.ps1` 的 `:491, 503, 541, 543, 752` 仍引用已删的 `eval prices`、`eval utility`、`fit-terminal-value`。

### 4.6 历史负结果（docs/ai-acr/negative-results.md，§ 为标题号）
- §1（`:14`）388 维策略 ES 不成立：C1 蒸馏最好 −1.7%，已删。拟合落在 ±0.2–0.3% 相位噪声。
- §2（`:22`）LCS 当门不成立：LCS +2.6–2.8pp 时 Selection 仅 +0.07%，与 objective 不同向。
- §3（`:30`）单格 D−HoldGain −10.52%：留需要跨格束搜索。
- §4（`:38`）oGCD hold/commit 冗余或掉分：窗内没有"留"，执行层无承诺契约。
- §5（`:55`）解析式终端价值毛值 −10.2%，已删。§6（`:63`）20 维 V 的 proc 特征接入 −0.38%，已删（S3b）。§11（`:103`）学习版终端价值 DoT 覆盖 98.7% → 90.6%，总分 −3.01%。目标不加塑形。
- §7（`:71`）手工交互权重 16 组无一 ≥ +0.3%；线性第二层表达不了窗内第几发。
- §8（`:79`）全周期规划 −0.04% ~ +0.08%，墙钟 ×2.6，不作方向。
- §9（`:87`）去 ApexArrowDue 门 −3.78%；§10（`:95`）去 PitchPerfectDue 门 −1.11%。保留门。
- §12（`:111`）W10 坐标搜索：训练族 +0.22%，尺子 −0.1%，留出 −0.9%。唯一强信号 OgcdSetBranches 1 → −28.9%。
- §13（`:124`）B6 预设阈值 99/95/95 结构上不可达，改为棘轮。
- §14（`:135`）逐帧优势不可加：D0 上界 +13.3%，真实顺序贪心 +0.62%。
- §15（`:144`）D3 价格 NNLS 接入叶子：Selection −0.73%，Heldout −1.98%。根因：DoT 剩余价与 TerminalStock 双计；窗口价错位；GCD 价在等深束不可辨识。已删（R4.3）。
- §16（`:153`）D4 效用：状态 V −6.91%，逐动作 Q −6.61%。根因：水平项被时间特征吸收；线性类排不了动作（contrast r² −2.51 / −3.14）。已删。
- §17（`:163`）程序收口：D5/X4/X5 不做；X3（删手写动作表）缺替代物，推迟。
- §18（`:172`）队友 buff 逐 parse 相位撤销：分位不是相位（lindwurm Battle Litany p10=5.7s、p50=129s）；统一为 `SimulatedPartySpec.Default`。
- §19（`:184`）鹰眼 applybuff 锚定不成立；§23（`:451`）鹰眼换键成立。§20–34 仅标题。

仍成立的结论：
- 手写先验是局部最优（`readings.md:94`；`docs/ai-acr/target-architecture.md` 风险 5）。
- 收益不超过 0.3% 噪声线不算收益（AGENTS 规则 5）。
- 目标不加塑形。
- 线性函数类排不了动作差（§16）。
- 逐帧优势不可加（§14）。
- fidelity 只能棘轮。
- candidate-prior 的收益来自动作级先验，深网络不增 top-1。

---

## 5. 项目结构与删除候选

### 5.1 工程依赖
- `AEAssist.ACR.BardAI` → Contracts、Analyzers；并以 `Compile Include` 链接 `src/AEAssist.ACR.Shared` 的 BardOpeners / PlanSequence / SequenceStep / BardJobFacts / Generated/Facts.g.cs，以及整个 `Planning/**`。不引用 Core。
- `AEAssist4`（Core）→ Contracts、ImGuiEx、Analyzers。
- `Loader` → 只引用 Analyzers，运行时反射调用 `CoreEntry`。
- `Simulation` → Core、Contracts；`Simulator` → Core、Simulation；`Trainer` → Core、Simulation、ACR.BardAI（不引用 Simulator）；`Fidelity` → Simulation、Trainer、Data、Codegen、ACR.BardAI；`CombatRoutine.Tests` → 多数；`Benchmarks` → Contracts、Core、ACR.BardAI。
- `Planner.Tests` / `Planner.Cli` 用 `Compile Include` 编译 `Planning/**`，不引用 ACR。
- 无引用：Analyzers 之外的 Codegen、Data 无人依赖（Data 被 Fidelity 用）。ImGuiEx 只被 Core 使用。

### 5.2 运行时必需 vs 门禁离线
- 运行时必需：Loader → Core → Contracts / ImGuiEx；ACR.BardAI → Contracts；ACR.Shared（含 Planning/ 174 个文件）；Analyzers（编译期源生成器）。
- 仅门禁或离线：Simulation、Simulator（`--ai-run`）、Trainer（facts-export、eval kpi）、Data、Codegen（verify）、Fidelity、Planner.Tests、Planner.Cli（replan --require-coverage）、CombatRoutine.Tests、Benchmarks、Analyzers.Tests。

### 5.3 体量（排除 bin/obj）
- `artifacts/`：30722 文件，5262 MB。最大项：`planner-work/tmp` 2150 MB（17949 文件）；`fflogs/v2` 376 MB；`worktrees/perf` 335 MB；`fflogs-heldout/heldout-102/101/104` 约 247/232/186 MB；`CombatRoutineBenchmarks/diag.txt` 182 MB；`build/sln-tmp` 180 MB；`build/trainer-tmp` 145 MB；`reports/p9` 140 MB；`tmp/AEAssist4.RotationManagerTests` 45 MB。
- `.tmp/`：13144 文件，1189 MB（6255 json、5544 jsonl、1157 log）。
- `Output/`：2262 文件，1149 MB。最大项：`Debug/Simulator` 351 MB；`Release/Simulator` 273 MB；`Experimental/Simulator` 153 MB；`Tools/BardAI.Trainer` 148 MB；`Tools/Planner.Cli` 145 MB。
- `openspec/changes/archive` 1.36 MB；`docs/archive` 0.87 MB；`.superpowers` 6.3 MB；`.dsh` 4.6 MB。
- `docs/ai-acr/negative-results.md` 428 KB（4262 行）；`readings.md` 67 KB（717 行）；`SimulatedActionSpec.cs` 49 KB（615 行）。
- 与任务描述偏差：`Planner.Tests` 约 2.97 万行（不是 10 万）；`CombatRoutine.Tests` 约 3.95 万行；`Trainer` 约 3.51 万行。
- git 跟踪 1923 个文件。`.tmp/`、`Output/`、`artifacts/`、`.superpowers/`、`.idea/` 都被 gitignore。

### 5.4 删除候选（分档）
A 档，可直接删（无引用、gitignore 产物或一次性探针）：
- `.tmp/`（1189 MB，低风险）。`DocReferenceTests` 已排除。
- `Output/`（1149 MB，低风险）。删后需重新构建，gate 会重建。
- `artifacts/planner-work/tmp/`（2150 MB，低风险）。先查 `git worktree list`，`wp3-worktree` 可能是注册 worktree。
- `artifacts/CombatRoutineBenchmarks/diag.txt`（182 MB）。
- `artifacts/build/sln-tmp`、`artifacts/build/trainer-tmp`（325 MB）。
- `artifacts/probe*`、`tmp*`、`scratch`、`sizecheck`、`utility-smoke*`、`tmp-lumina-inspect`、`tmp-sim-inspect`、`test-temp`、`temp`（未逐个核实）。
- `.superpowers/`（6.3 MB）、`.idea/`（6 个文件）。

B 档，需先迁移依赖或核对：
- `artifacts/worktrees/perf`（335 MB）：注册 worktree 需 `git worktree remove`。
- `artifacts/fflogs/*` 与 `artifacts/fflogs-heldout/*`（约 1.3 GB，原始数据，中风险）。
- `docs/ai-acr/readings.md`（67 KB）：被 24 个文件引用（高风险）。
- `docs/archive/`（0.87 MB）：被引用（高风险）。`DocReferenceTests` 把它列入排除，但 `docs/README.md` 与 `documentation.md` 仍引用。
- `openspec/changes/archive/`（1.36 MB）：中风险，收益低。
- Trainer 中 D4 残留：已在 T4 的 W6 整批删除（`Trainer/Interventions/`、`Ceiling/`、`Structure/`、`Decisions/`、`OgcdLoss/` 五个目录与五个 eval 子命令）。
- Trainer 大量 eval 子命令：只有 `eval kpi` 与 `facts-export` 在 CI 中使用，其余需逐个核对。

C 档，应保留：
- `src/AEAssist4`、`AEAssist4.Loader`、`AEAssist4.ImGuiEx`、`AEAssist4.CombatRoutine.Contracts`、`AEAssist4.Analyzers`、`AEAssist.ACR.BardAI`、`AEAssist.ACR.Shared`（含 Planning）、`AEAssist4.BardAI.Codegen`。
- `test/AEAssist4.Simulation`（`SimulatedActionSpec.cs` 被 85 个文件引用；ACR 侧曾在注释里按行号引用它，那些注释已在 T4 连同旧链删除）。
- `test/AEAssist4.Simulator`、`CombatRoutine.Tests`、`Planner.Tests`、`BardAI.Fidelity`、`CombatRoutine.Benchmarks`、`Analyzers.Tests`、`tools/AEAssist4.BardAI.Trainer`（facts-export、eval kpi）、`tools/AEAssist4.BardAI.Data`（Fidelity 门禁）、`tools/AEAssist4.Planner.Cli`（replan）。
- `docs/ai-acr/negative-results.md`（428 KB，被 62 个文件引用）：应拆分归档，不删。
- `config/`、`.claude/`、`.dsh/`（codemap-mcp 源码）、`Output/Experimental` 对应配置（`gate.yml` 的 `-c Experimental` 依赖它）。
- 唯一未提交改动：`tools/AEAssist4.BardAI.Trainer/Commands/LeafTrainCommand.cs`，不能删。

### 5.5 生产不可达的 Shared/Planning 文件（18 个）
从非 Planning 的 src（含 BardAI）出发做名字正则与传递闭包，可达 156，不可达 18：
`PlanCounterExample`、`PlanGreedyReferenceSolver`、`PlanGreedyRollout`、`PlanLatencySampler`、`PlanLeafQueryLog`、`PlanMlpTrainer`、`PlanModelCertificate`、`PlanModelCertificateGate`、`PlanModelCertificateSerializer`、`PlanModelEvidence`、`PlanModelInfluenceGate`、`PlanRankingMetric`、`PlanStateExplorer`、`PlanTrainingLoss`、`PlanTrajectoryImprover`、`PlanWaitCandidates`、`PlanWaitGenerator`、`PlanWaitInstant`。

注意：这 18 个全部只被 test/tools 或彼此引用，删除前必须同步处理 `Planner.Tests`、`Planner.Cli` 与训练器。`Jobs/Bard/` 下 21 个文件全部生产可达。`BardPlannerBridge` 注释称 `BardPlanningKernel` 在 src 中零构造点，已过时（实际在 `BardAiPackageEntry.cs:61` 与 `BardPlannerBridge` 构造）。

### 5.6 文档与注释的过时点（需要一并修）
- `docs/ai-acr/targets-and-timeline.md:73-75` 称 BurstWindows "适配器不读、BardTimeline 也没有这个字段"，与 `BardTimelineAdapter.cs:44` 和 `BardTimeline.cs:38` 矛盾。
- `BardTimeline.cs:8-9`、`:120-123` 称"策略侧一个字都没读 burstWindows"，实际 `BardStateProjector.cs:171` 已读。
- `DecisionStrata` 这个文件（第 23 行）称"轴没声明爆发时段"，三份 JSON 均声明（该文件已在 T4 的 W6 删除）。`ReferenceSuiteTests.cs:56` 同类过时。
- `BardControl.cs:138-139` 两个 `<summary>` 连续重复。
- `EvolutionStrategy.cs:8` 写"≈280 维、种群 24"，已过时。
- `Program.cs:263/266` 写 D4 已整条删除，但 Trainer 的 `Interventions/` 与 `PolicyRotationHost` 里仍有残留（读取者未核实）；这批残留已在 T4 的 W6 删除。
- `docs/ai-acr/negative-results.md` 与 `docs/ai-acr/open-gaps.md`：open-gaps 的阻断 1 为"版更流水线不可重放（gate 汇总器未实现）"；重要 2 为"事实层手写 SimulatedActionSpecs.BardDefaults 经 facts-export 生成，非推导"。

---

## 6. 改造方案（架构层面）

### 6.1 目标与优先级（用户原始排序）
1. 文件结构便于理解与编辑。
2. ACR 同时支持外部手动控制（主要控爆发）与按副本时间轴自动推算爆发/不爆发。
3. **ACR 决策主要基于 AI 训练，而非手写大量优先级策略或人工先验。（最重要）**
4. 精简代码，去掉不需要的。

约束：不考虑兼容性；允许破坏性改动；用户要求一步到位，不做"逐道替换"式的分阶段迁移。

### 6.2 第 3 点（最重要）：让学习来决定动作，手写层只留协议与安全
现状问题：
- 生产决策由 Shared 层的七道门加上一堆手写常量决定（2.2 节）。学习产物只改 oGCD 首步（candidate-prior）。BardTuning 10 维对生产无效。
- 训练目标是 ES 对 10 维，效果被已有负结果限制（收益在噪声线内）。

目标形态（建议方向，具体模型结构留给后续讨论）：
- 决策来源 = 学习得到的策略，输入是职业事实 + 观测状态 + 时间轴派生特征，输出是动作或持有。
- 保留的手写层仅限于"协议与安全"硬规则：让路门（`BardResolver`）、首步合法性五道（`BardResolver`）、IsDead / HasAttackableTarget、DoT 守卫、时间轴的硬掩码（Forbidden 窗、Untargetable、ActionLocked）、用户手动硬禁、游戏事实（只来自 BardJobFacts）。
- 需替换的手写判据：七道候选门（`BardPlanningKernel.cs:833-900`）、`BardDotRefreshGate` 的 3000/8000/1.216、`BardSongCutGate` 的 LeadMs 2000 / MinArmysMs 20000、窗口价表（`BardObservation.cs:765-771`）、换歌估值（`:801-809`）、先验覆盖 margin 0.6（`BardPlannerBridge`）、内核常量（`BardPlanningKernel.cs:37,41,44,46,64`）。
- 训练目标：沿用 ExpectedDamage + PartyBuffDamage，不加塑形（§4.6，§11 失败）。KPI 五原则只作守门（否决），不进目标（`evaluation.md:162`）。

关键约束（来自负结果，设计时必须回应）：
- 线性函数类排不了动作差（§16）。水平项会被时间特征吸收（§16）。因此不能只用线性 V 或线性 Q。
- 逐帧优势不可相加（§14）。序列级或窗级的学习才有意义。
- 深网络不增 top-1（candidate-prior 的教训）。收益来自动作级先验。
- 收益必须超过 0.3% 噪声线才算数（AGENTS 规则 5）。
- plan-model 要用上，必须先过认证（certification 门），否则只能保持 dev。是否保留认证门是一项决策。

方案候选（供讨论，不是定论）：
- A：保留规划搜索框架（`PlanDeadlineSearch` 的 lane 结构），把七道门替换为学习得到的候选资格与动作级先验（扩展 candidate-prior 的思路到 GCD 与持有决策）。叶值仍用闭式或学习值。改动较小，风险是候选覆盖率。
- B：用学习策略直接输出动作（以规划器作教师做蒸馏，再用 ES 或更多 rollout 微调）。删除大部分手写门。风险是训练成本与可解释性。
- C：只学叶值，保留全部手写门。与当前负结果一致，但违背第 3 点，不推荐。

推荐：方案 B。规划器不作教师；初始策略取自 FFLogs 参考序列的行为克隆，之后由同世界反事实 rollout 标签迭代。方案 A、C 不采用。

现行细化（2026-11-06）：方案 B 拆成两层落地。动作层不该学——"当前哪个动作最值"是精确威力期望的算术，交给 L1 贪心层（无状态纯函数，按 Gain(a, t) 选动作与目标）；学习只保留 L2 指挥层，输出约 10 个二值 Directive（放行/Hold 与直接触发）。于是"学习直接出动作"的准确含义是"学习决定现在放行哪些组、L1 决定组内哪个动作最值"，手写层仍只限协议与安全。依据、位表与阶段见 [两层架构计划](<../plans/2026-11-06-bard-two-layer-plan.md>)。

### 6.3 第 2 点：时间轴与手动控制统一为"爆发许可"
现状：两路 OR，时基不同（SampledAtMs 与 TimelineElapsedMs）。时间轴只写 `InBurstWindow`，手动走 `BardControl.IsBlocked`。歌切换只看手动。（3.5 节）

目标：
- 增加一个单一的"爆发许可"计算点，输入时间轴（Allowed/Forbidden/Untargetable/ActionLocked）、手动（burst 开关、suppress-until、ban）、时基统一为一个时钟，输出一个许可状态。
- 显式优先级：手动硬禁 > 时间轴 Forbidden > 时间轴 Allowed 要求 > 学习决策。时间轴 Allowed 不解除手动禁用。
- 时间轴派生特征送入学习层：距下一窗口的时间、是否在窗内、距战斗结束的时间、目标存活窗口、DoT 黑名单。学习层因此能学会"攒资源到窗口前"。
- 手动控制的语义保持（SuppressBurst 与 LockSeconds），但只作为许可状态的一个输入。
- 时基统一：只保留一套时间源，修复 B2。

未决：
- 没有时间轴时的 fallback。候选：空轴 = 不限制，由学习层自行决定；或从队伍相位推导伪轴（现行 `BardWindowPlanner` 的 PartyPeak，但它是死路径）。需要决策。
- 真实战斗轴的来源（目前只有模拟器有三份 JSON）。需要决策。

### 6.4 第 1 点：文件结构（一步到位的目标布局）
现状问题：
- `src/AEAssist.ACR.BardAI/Ai/` 下 Runtime、Decision、Search、Valuation、Diagnostics 混杂，死路径与活路径混在一起。
- `src/AEAssist.ACR.Shared/Planning/` 174 个文件，其中 18 个不可达，且 Planner.Tests、Planner.Cli 通过 Compile Include 直接编译它。
- 有大量同名、同职责的类（BardSequence*、BardWindow*、BardDecisionLoop 与 BardPlannerBridge 等）。

建议布局（方向）：
- `src/AEAssist.ACR.BardAI/`
  - `Package/`：入口、资源装载、设置、命令、热键、UI 绑定。
  - `Control/`：爆发许可（统一的时间轴 + 手动输入）、BardControl 的合并结果。
  - `Timeline/`：ACR 侧的 BardTimeline、Adapter、Projection。
  - `Policy/`：决策入口（Resolver、FirstIntent 端口、协议门）。
  - `Learned/`：模型装载、特征、推理（candidate-prior 及后续模型）。
  - `Safety/`：仅协议与安全硬规则。
- `src/AEAssist.ACR.Shared/`：只保留 Jobs/Bard（facts、openers、SongCycle）与生产需要的 Planning 核心（约 156 个文件，后续再收敛）。
- `test/`：保持每个工程一个职责；删除 Planner 旧路径相关测试。
- `tools/AEAssist4.BardAI.Trainer/`：只保留 train、eval（selection、kpi、kpi-reference、kpi-thresholds）、facts-export、fidelity、fit-candidates（+ deviants）、plan-model-reading、bundle（待核实）。
- `docs/ai-acr/`：拆分 negative-results 为"结论清单"与"归档过程"；合并 readings 中的当前基线；修正 §5.6 的过时点。文档网测试需同步。

注意：`docs/` 与 AGENTS.md 改动会触发 `DocReferenceTests`、`AgentsTypeInventoryTests`、`DirectoryNavigationTests`、`SpecLanguageTests`，它们在 gate 的 Test 步骤中运行（`DOC_REFERENCE_SOFT=1`）。删改路径会让 gate 变红。

### 6.5 第 4 点：精简
- A 档直接删（5.4 节）。
- 删除 2.3 节列出的死路径类与对应测试。
- 删除 `BardTuning` 中无消费者的字段，或整个 10 维结构（取决于 6.2 的选择）。`DotRefreshWindowMs` 是最明确的删除对象。
- 删除 `ClampSafetyMs` 的死输出链；删除 `TryModelledValue` 在无认证模型时的死分支（或保留认证门，见 6.2）。
- 删除 `leaf-log` / `leaf-train` 残差链（运行时无引用）。`LeafTrainCommand.cs` 的未提交改动需先处理。
- 删除 `version-drill.ps1` 中失效引用，或删除该脚本。
- 修复 5.6 节列出的过时注释。

### 6.6 实施顺序（一次性提交，但内部有验证顺序）
用户要求一步到位，但仍需按下列顺序验证，避免无法定位回归：
0. 冻结基线：记录当前 `eval --suite=selection` aggregate（29058.59）、KPI（重跑）、`--ai-run` 输出、gate 各步骤的绿红。
1. 结构与死代码：删除 A 档与 2.3 节死路径，不改变行为。用 `--ai-run` 与 Test 步骤确认输出不变。
2. 时间轴与手动统一：实现单一爆发许可，统一时基。对 selection 的 burst-locked、banned 场景做回归。
3. 学习决策替换：按 6.2 的 A 或 B 方案替换七道门与手写常量。以 selection aggregate 作为尺子，KPI 五原则作守门，收益需超过噪声线（0.3%）。
4. 文档与测试同步：DocsNets、AGENTS.md、`docs/ai-acr/` 同步到新结构。
5. 门禁：gate.yml 全部步骤在真实 runner 上跑通（`open-gaps` 阻断 5 仍未关闭）。

注意：步骤 3 的效果无法保证。历史经验是多数学习改动都在噪声线内。

---

## 7. 未核实项与风险

- 时间轴：真实战斗轴的来源与格式（只有模拟器三份 JSON）；无轴时的爆发窗口决定（死路径）。
- 运行时：`genome.json` 是否被运行时读取；`ResetForNewRotation` 是否清空手动抑制；设置持久化路径。
- 决策：`BardPlanningKernel.cs:833-900` 的 InBurstWindow 完整影响；`BardObservation.ExpectedPotency` 的 Views 生产消费范围；`BardRollout`、`BardSongCoverage`、`ActionTables`、`BardStatusIds` 的生产可达性（只按引用计数判断）。
- 反射与 DI 间接使用未逐个核验。运行时（`--ai-run`、Simulator）未验证，全部为静态读码与 grep 结论。
- 训练：candidate-prior 的 32 / 64 seed 数字来自注释；`bundle` 命令的调用方；`e2e` 的采纳地位；`Trainer` 帮助文本（`Program.cs:309+`）。
- 游戏：Sidewinder 400；各动作射程；死亡后 10 秒不重挂 DoT 的细则；Ethos / Muse / PP 的歌相关可用性；2217 不一致。
- 未读文件：`docs/contracts/objective-v2.md`、`docs/contracts/mechanics.md`、`docs/ai-acr/recovery.md`、`docs/ai-acr/valuation.md`、`docs/combat-routine-release-baseline.md`、`openspec/specs/combat-routine-{encounter-timeline,trigger-timeline,runtime-control,hotkeys,ai-bard}/spec.md`、`readings.md:382-396 / :529-618`、`Data/DataCli.cs`、`Data/Reference/`、`test/AEAssist4.BardAI.Fidelity`、`src/AEAssist4.BardAI.Codegen`。
- 删除风险：`Shared/Planning` 18 个文件删除会影响 `Planner.Tests`、`Planner.Cli` 与训练器；`docs/ai-acr` 删改会让 DocsNets 红；`artifacts/fflogs` 为原始数据，删除前确认是否为 Fidelity 或 heldout 输入。

---

## 7.5 用户决策（m00093）与对应的方案修订

以下四点是用户在调研后给出的决定，覆盖前文相应的推荐与未决项。

### 决策 1：学习策略直接出动作
- 采用 6.2 的方案 B 方向：学习策略直接输出动作（或持有），不再保留七道候选门、手写 DoT 刷新阈值、歌切判据、窗口价表、先验覆盖 margin 等判据类手写规则。
- 规划器（`PlanDeadlineSearch` 与 `BardPlannerBridge`）删除：它不是生产骨架，也不是教师、安全网或初始策略来源。训练期的反事实评估走世界 rollout（见现行计划），初始策略来自 FFLogs 参考序列，不来自对规划器的蒸馏。
- 保留的手写层只限于协议与安全硬规则：让路/时序协议（`BardResolver`）、首步合法性（`:908-957`）、IsDead 与 HasAttackableTarget、时间轴硬掩码（Untargetable、ActionLocked、Forbidden 窗）、用户手动硬禁、职业事实（只来自 `BardJobFacts`）。
- 训练目标不变（ExpectedDamage + PartyBuffDamage，不加塑形），KPI 五原则作为否决门。
- 细化（2026-11-06）：学习层的动作输出收窄为约 10 个二值 Directive，组内动作排序由 L1 精确威力期望完成；"学习直接出动作"仍成立，但不包含"逐帧比较所有动作收益"这件事。见 [两层架构计划](<../plans/2026-11-06-bard-two-layer-plan.md>)。

### 决策 2：无时间轴时的 fallback
- 无轴时**不做无限制**，而是固定周期爆发：每 120s 一轮，即一个 20s 爆发窗口（猛者、战斗之声、光明神）位于每个 120s 周期内。
- 依据：三首歌复唱 120s、猛者与战斗之声复唱 120s，爆发轮天然以 120s 为周期（见 §1.2、§1.5）。
- 相位（已定，m00102）：战斗开始即计为 t=0，之后每 120s 一轮，即第 k 轮的爆发窗口为 [120k s, 120k+20 s)；双团辅约在 120k+5 s 开出，强化持续到 120k+25 s，与 `SimulatedPartySpec.Default` 的 [5, 25) 一致（m00082）。不再与起手对齐，起手位置由下文决策 5 的可选约束决定。
- 该 fallback 只在时间轴缺失时启用；有时间轴时以时间轴的 burst 声明为准（见 6.3）。

### 决策 3：plan-model 的认证门是什么
- 位置：`src/AEAssist.ACR.Shared/Planning/PlanModelCertification.cs:25-31`，枚举 `PlanModelCertification { Development = 0, Certified = 1 }`。
- 含义：值模型产物自身声明"允许用在哪里"。`Development` 产物可装载、可做对照与测试，**不可作为生产估值来源**；`Certified` 产物是环境冻结后重采重训的产物，才可进生产估值。
- 生效点：`BardModelBundleResource` 的 `IsUsableForProduction` 要求 Certified；旧链在 `BardAiPackageEntry.CreateRotation` 里不满足时传 null。这条链路已在 T4 删除，两层只装载 `directive-policy.txt`。因此 `plan-model.bundle.json`（`certification=0`）在生产中不生效。
- 设计动机（文件注释记载）：曾把 dev 产物接入生产估值，1200 帧读数从 GCD 48 / DoT 1780 / 威力 19415 掉到 GCD 31 / DoT 0 / 威力 12840；该模型只见过 86 个样本，验证集 24 行。即"同一份产物在不同构建里行为不同"的风险被落成了字段。
- 对本次改造的含义（已定，m00102）：plan-model 完全删除，认证门随之删除，不保留 Development/Certified 二态，也不另设 provenance 门。leaf 残差链一并删除。§5.5 中大部分 Planning 文件属于这两条链，随之删除。
- 若新学习产物落盘，只需记录训练数据哈希与评估读数，供复现使用，不设生产准入门。

### 决策 4：哪些保留，哪些删除（针对现有可调项）
| 项 | 建议 | 理由 |
|---|---|---|
| `BardTuning` 10 维（含 Prior 常量） | **删除** | 全部是手写先验，生产无效（§2.4）；学习策略替代后无消费者。 |
| `candidate-prior.json` 与 `BardCandidatePrior` | **删除** | 其价值是动作级先验，会被学习策略吸收；`PriorOverrideMargin` 一并删。 |
| `plan-model.bundle.json`、`PlanModelCertification`、`PlanModelCertificate*`、`PlanModelEvidence`、`PlanModelInfluenceGate` | **删除**（已定，m00102） | 值函数角色消失，认证门无对象（决策 3）。 |
| leaf 残差链（`eval leaf-log`、`leaf-train`、`residual.model.json`） | **删除** | 运行时无引用，本身即否决方向。注意 `LeafTrainCommand.cs` 有未提交改动，删前需确认。 |
| `WindowPlan`（用户设置） | **删除** | 窗口由固定 120s 轮（无轴时）或时间轴（有轴时）决定，不再需要 Auto 或手动开窗模式。 |
| `SongPlan`（用户设置） | **删除** | 生产只影响恢复补歌（§2.4）；歌切换由学习策略决定，补歌作为协议规则保留在恢复控制器内即可。 |
| `IronJawsSafetyMs`（用户设置，0–5s） | **保留为硬约束**（已定，m00126） | 当前只在死路径生效（`BardDecisionLoop`）。改为硬性约束（伶牙俐齿冗余安全窗口）以硬掩码形式进入决策层，不参与训练，与 AGENTS"安全层不参与训练"一致。 |
| `burst` 开关（用户设置） | **保留** | 手动控制主要入口（用户目标 2）。 |
| `dot` 开关（用户设置） | **保留** | 手动控制入口。 |
| `ban` 名单（用户设置，8 项上限） | **保留** | 手动硬禁，符合目标 2。 |
| `lock_seconds`（用户设置，默认 60） | **保留，不参与训练**（已定，m00126） | 作为 SuppressBurst/SuppressDot 的时长，属于手动控制，只作为运行期输入，不进入训练参数。 |
| `opener` 选择（用户设置） | **改为可选约束**（已定，m00102，见决策 5） | 不再是默认先验，删除内建起手表；仅在副本需要时由用户指定团辅窗口约束。 |
| `BardControl` 的 suppress-until 与 `BardConstraintSource` 的名单约束 | **保留，合并为单一许可点** | 见 6.3。 |
| `BardSafetyPolicy.ClampSafetyMs` 与 MustRefresh | **删除** | 死路径（§2.3）。 |

### 决策 5：起手改为可选约束（m00102）
- 不同队伍、不同副本的起手需求不同。团辅（猛者、战斗之声）开在第几个 GCD 的窗口内，取决于副本实战需求，不是固定常识。
- 默认：不指定起手，学习策略在最优位置开团辅（即由学习决定）。
- 可选：用户可指定约束，形如"两个团辅在第 N 个 GCD 窗口内开出"。约束作为硬掩码进入决策层，不是先验；学习策略在约束内自行优化其余动作。
- 与时间轴的关系：约束是手动控制的一种，与时间轴的 burst 声明并存；优先级见 6.3。
- 删除内建 `BardOpeners` 起手表作为默认先验（`src/AEAssist.ACR.Shared/BardOpeners.cs`）。它可保留为"示例约束"的来源数据，但不参与默认决策。

### 决策 6：固定周期的相位定义（m00102）
- 战斗开始即 t=0。无轴 fallback 的爆发窗口为 [120k s, 120k+20 s)，k=0,1,2,…。
- 有时间轴时仍以时间轴为准；fallback 仅在无轴时启用。

## 8. 给下一位（更聪明的）模型的开放问题（已答项见 §7.5）

1. 候选资格的学习形式：用动作级评分（candidate-prior 思路）扩展到 GCD 与"持有"决策，还是直接学策略？
2. 七道门中哪些是协议、哪些是策略？能否把策略类的门全部降为学习特征？
3. 时间轴派生特征的最小集合是什么？能否让学习层学会"攒 SV 到窗口前"而不靠手写时机？
4. 无轴时的 fallback 应该是"不限制"还是"伪轴"？
5. plan-model 的认证门是否值得保留？认证需要的证据（`plan-model.reading.json`）当前是否可得？
6. BardTuning 10 维是否保留？如果保留，哪些维度有真实消费者？
7. 用户设置 `WindowPlan`、`SongPlan` 删除，`IronJawsSafety` 保留为硬约束（已答，§7.5）。
8. `lock_seconds` 不参与训练（已答，§7.5）。
9. 训练目标是否需要调整以覆盖时间轴（爆发与否）的价值？目前 objective 只看伤害与 party buff。
10. 评估尺子：selection aggregate 的 −1.9%（B2 → B3）是否来自 rollout 修复，而非策略变化？需要复核。

## 9. 目标与边界补充（m00082）

- 最终目标：在几乎所有副本环境里，按最终总威力比肩或超越 FFLogs 诗人表现（逐副本比较，含完全留出的副本）。
- 训练世界的基础事实（职业数值、倍率、急速含 Army's Muse、DoT 机制）必须与真实一致，不随机化；校准依据是 FFLogs 数据。
- 真实副本时间轴由 FFLogs 数据生成再微调；时间轴生成器以后再做。
- AoE：可攻击目标 ≥3 时直接用 AoE 技能，不训练，也不建模衰减。

## P0-⓪ 事实对齐读数（学习策略）

读数来源：`dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data align --generated-on=2026-11-06`（三副本参考集，60 parse，去重 0，缺缓存 0）；机读 `artifacts/reports/facts-alignment/facts-readings.json`（`brd-facts-alignment-v1`）。只记读数，不改本文件既有结论。

| 事实 | 样本 | 读数（中位 / 分位 / 份额） | 设定 | 结论 |
|---|---|---|---|---|
| GCD 间隔·无歌 | 10188 | 中位 2495 ms，P05 2093，P95 2582 | 2500 ms（§1.1） | 对齐（偏差 −5 ms，容差 ±25） |
| GCD 间隔·仅军神 2218 | 428 | 中位 2098 ms，P05 2090，P95 2500 | 2500 ms | 偏差（−402 ms） |
| GCD 间隔·仅 Army's Muse | 973 | 中位 2191 ms，P05 2179，P95 2448 | 2500 ms | 偏差（−309 ms） |
| GCD 间隔·两者同时 | 14 | 中位 2184 ms | 2500 ms | 样本不足（<30） |
| 2217 贤者 ×1.01 | 38232 | 层内加权中位比 1.01（分层 2） | 1.01 | 对齐（偏差 0） |
| 1000125 猛者 ×1.15 | 49426 | 层内加权中位比 1.145（分层 28） | 1.15 | 对齐（偏差 −0.005，容差 ±0.01） |
| 2964 光明神 ×(1+0.02n) | 49347 | 开/关层内加权中位比 1.075（分层 28，层数不在 applybuff） | 无逐层设定 | 无法判定 |
| DoT 宽限 1900 | 1406 | 到期后（施放−到期 >0）可判样本 0 | 1900 ms | 无法判定 |
| 3 s 相位·同目标两 DoT | 129 对 | \|相位差\| 中位 0.16 ms，份额 1 | 0 ms | 对齐 |
| 跳伤相位集中度 R | 258 | 中位 1，份额 1 | 1 | 对齐 |
| 相邻跳间隔落 3000 整数倍 ±50 | 21003 | 20997/21003 = 0.9997 | 网格 | 对齐 |
| 施加到第一跳 ≤3050 ms | 1909 | 中位 1560，P05 179，P95 2852，超界 0 | ≤3000 | 对齐 |

要点：
- §1.1 与 §1.3 冲突的读数：无歌时 GCD 间隔中位 2495 ms（与固定 2500 一致）；军神或 Army's Muse 窗口内中位缩短到 2098 / 2191 ms。读数方向与急速一致，但未分层（诗人施放组成、读条、oGCD 插入等混杂），只作方向证据，不作倍率定论。
- 量级未定：分组按 GCD 起点时刻是否有歌，未按层数分层，也未剔除读条/oGCD 插入；间隔 >6 s 不计。"−4%/层"（§1.3）无法从本读数核对。
- DoT 宽限：712 次伶牙俐齿（3560）施放中，到期后（施放−到期 >0）可判样本为 0，因此 1900 ms 无法由本数据判定。到期前施放却未在 3 s 内施加的 2 条需排查。结算延迟中位 1292 ms 只作诊断，不作判据。
- 3 s 全局相位：同目标两 DoT 相位差中位 0.16 ms，R 中位 1，网格份额 0.9997，首跳 ≤3050 ms 份额 1。全局 3 s 时钟成立。
- 模拟世界对照（只记录，未改）：`test/AEAssist4.Simulation/SimulatedCombatWorld.cs:73` `RefreshOnlyGraceMs = 1_900` 与读数默认值一致；`:149` `DotTickIntervalMs = 3000` 与读数周期一致（`LearnedFactAlignmentTests` 反射校对）。
- 棘轮：`config/fidelity-thresholds.json` 本轮未写入。schema `brd-fidelity-thresholds-v1` 只允许 `fights.{lindwurm,m1s,m2s}.{cast,dot,buff}` 比率，本轮读数（GCD、倍率、相位）不是这三类比率，无法入门槛，也未改 schema。
- 数据缺口：光明神层数与军神层数在 applybuff 中不可得；缺 DoT 到期后仍施放 3560 的样本；歌窗内 Muse+军神同时出现仅 14 次。
- 测试：`test/AEAssist4.BardAI.Fidelity/LearnedFactAlignmentTests.cs`（7 条，合成数据，手算期望写在断言旁）。

## P0.5 天花板读数（学习策略）

- 命令与产物：`eval learned-ceiling`（已注册于 Program.cs）→ `artifacts/reports/learned-ceiling/ceiling.json`；代码 `tools/AEAssist4.BardAI.Trainer/LearnedCeiling/`；测试 `test/AEAssist4.BardAI.Fidelity/LearnedCeilingTests.cs`（7 条，手算 regret / 交叉拟合 / 分位数 + 同种子两次逐位一致）。
- 范围：60 份参考 parse（reference / 101 / 102 各 20），683 个结构性 GCD 决策位：窗起点 120、歌切换 114、IJ 前 116、DoT 施加 117、目标切换 96、随机 120。
- K = 4（四类手写邻域）+ 参考 = 5 候选：NONE / 延后一槽 / 换 DoT 目标（boss↔boss2）/ 时机后移 ≤500 ms。理由：没有学习策略可提供 top-K，这四类是离散邻域的全集。
- M = 16 个 CRN 种子（超出计划 M≈4–8）。理由：M=4 时交叉拟合两半各仅 2 种子，in-sample 0.508% 与交叉拟合 −0.294% 分歧不可判；M=16 后两者收敛为 0.183% / −0.133%。
- 指标：regret = max_候选 均值 − 参考均值；占 Σ 参考整场威力（7 138 467，M 种子均值）。
  - in-sample 总和 0.183%（13 050）：取 max 有向上偏置，作上界参考。
  - 交叉拟合总和 −0.133%（−9 469）：选择与评估种子分离，判定以此为准。
- 单状态分布（占所在 parse 参考威力 %）：中位 0，p90 0.053，均值 0.017；按类型 in-sample 占比：窗起点 0.013、歌切换 0.025、IJ 前 0.038、DoT 施加 0.026、目标切换 0.017、随机 0.064。
- 最佳候选计数（683）：参考 517、时机后移 98、延后一槽 49、NONE 19、换目标 0（69 个可用状态中从未胜出）。
- 判定：交叉拟合 −0.133% 与 in-sample 0.183% 均 < 0.3%，满足"路线停"数值阈值。仅为建议，由主代理裁定，本节不终止计划。
- 解读限制：
  1. 增益只覆盖"单步偏离参考 + 参考续接"的四类邻域，不是最优多步策略的上界；学习策略若依赖多步协同，本读数不覆盖。
  2. 候选是手写邻域，不是学习器的 top-K。
  3. 续跑为 t=0 整场重放，价值 = TotalExpectedDamage + PartyBuffDamage（期望口径，同训练评分）；未实现 D7 截断残值（偏差：未计残值，代价是每次续跑整场）。
  4. 结构性时刻由动作 id 代理（101 / 114·116·3559 / 3560 / AppliesDot / 目标切换），未读真实资源阈值与 DoT 剩余时间。
  5. 第二 boss 路由开启；add 路由未开（addTarget=false）。
- 成本：M=16 全量 683 状态约 74 s（单进程）。
- 未决：是否加入多步候选或放大 M 复核；路线停裁定归主代理。

## P1 π₀ 行为克隆读数（学习策略）

- 产物：`artifacts/reports/pi0/pi0-report.json`（`eval pi0 --allow-research` 写出；`artifacts/` 已 gitignore）。代码：`tools/AEAssist4.BardAI.Trainer/Pi0/`（纯 C#，线性 softmax，手写 Adam，无 ML 依赖）。测试：`test/AEAssist4.BardAI.Fidelity/LearnedPi0Tests.cs`（4 条，同种子权重逐位一致、标签窗口手算例、零权重 NLL = ln k、并列取小下标）。
- 模型：29 类（28 个 BardAction + NONE）× 59 特征 + 偏置 = 1740 参数；特征只含时间轴派生量（SV、Repertoire、Coda、歌、血量充能、BardStatus、队友窗、GCD 剩余、就绪位），不含 boss、rank、player。
- 标签：每个 GCD 锚点产出一对决策点（GCD 车道 + oGCD 车道）；oGCD 标签 = 锚点后 (t_g, t_g+N·700] 内第一条 oGCD，无则 NONE。主 N=1；敏感性 N=3 仅作留出读数。
- 数据集（60 parse，决策点 N=1 共 23 456）：reference 3 234 GCD / 3 234 oGCD（其中 NONE 2 606）；reference-101 4 330 / 4 330（NONE 3 637）；reference-102 4 164 / 4 164（NONE 3 230）。强制并入掩码（重放与日志不同步）GCD 合计 5 534、oGCD 合计 616。
- 留出（N=1）：boss 留出（训练 reference+reference-101，验证 reference-102）top-1 0.8327、NLL 0.521；parse 留出（随机 80/20，SplitSeed 固定）top-1 0.8647。top-1 与 NLL 仅为读数，不是验收。
- 闭环：boss 留出模型在 reference-102 的 20 副本上以同条件重放（FightSchedule.Free、median GCD、日志推出的 ProcScript、ProcSeed）。R = π₀ 威力 / 参考威力：中位 0.4558，最小 0.387，最大 0.546；20 副本全部完赛，控制违规 0，R<1 占比 100%。bootstrap 2000 次对中位数的单侧 5% 下界 0.4386、95% 上界 0.4609（报告 `closedLoopRatio`）；R<1 占比 1.0。
- selection 五场（free / burst-locked / dot-locked / banned / lindwurm）：全部完赛，违规 0；仅合法性读数，无逐场参考威力。
- 按动作威力差（参考 − π₀，20 副本求和）：Refulgent Arrow 287 000 vs 48 160；Stormbite 14 800 vs 232 600（过度施放）；Empyreal Arrow 173 680 vs 15 600；Heartbreak 152 100 vs 21 780；Apex/Blast/Rain of Death/Ladonsbite 为 0。Ladonsbite 与 Rain of Death 为 AoE，按计划 §0 排除在候选外，属设计内缺口。
- KPI 五原则：未测（eval kpi 的采样挂在 BardPolicy 的 PolicyRotationHost 上，π₀ 宿主未接 BardKpiSampler；报告中明确写"未测"，未补 0）。
- 判定：π₀ 作废、P2 从随机初始化起步（闭环 R 中位 0.456 < 1.0）。
- 失败原因（推断，未逐项消融）：① 特征不足：无窗口距离、溢出比、DoT 剩余时长，π₀ 不知道何时该织爆发或刷新 DoT；② 标签过短：N=1 的 oGCD 标签只覆盖一个 700 ms 槽，爆发/织入的多发意图没有被监督；③ 动作空间：每 GCD 只产出一个单步锚点，多步协同（先 DoT 后爆发）无法表达；④ Stormbite 过度施放提示 DoT 刷新缺特征。
- 偏差（均写入报告 deviations）：oGCD 未展开为 3 个织入槽；闭环只跑 reference-102 的 20 副本（训练集不进闭环）；selection 无参考威力，不做比值。

## AoE 单体化口径（范围变更，用户裁定）

- 裁定原话："对于AOE技能, 暂时先这样: 重放的时候, 一视同仁把AOE技能替换成单体, 结算也只结算一个目标. 或者在比较的时候, 把AOE技能差距排除, 只比对AOE技能之外"。本节采用第一种作为主口径，第二种作为辅助报告。
- 计划 `docs/plans/2026-11-06-bard-learned-policy-plan.md` 第 16 行原为"不训练 AoE…AoE 衰减不建模"，本节覆盖该行；计划文件本身未改。
- 口径：AoE 在重放与学习中按单体结算。开关 `AoeHandling`（`SingleTargetUniform` | `Excluded`）默认 `SingleTargetUniform`；`Excluded` 复现旧行为（Pi0 排除 Aoe 标签动作）。
- 重放：参考序列与策略在同一世界同一规则下比较；AoE 每次施放只结算 1 个目标（记录目标；记录为 party 或负 targetID 时落主目标 boss）。
- 偏差：单体结算会高估多目标 AoE 的价值（真实 AoE 对多个敌人的伤害按 1 个目标计入，参考与策略两侧同向放大）。本节不修正该偏差。
- R 的口径：主口径 R = 策略威力 / 参考威力，两侧均为单体结算；辅助口径 R' 为信息项、不作门禁，= 剔除 AoE 来源伤害后、仅比较非 AoE 动作威力之和的比值。
- 未进入词表的动作：无游戏 id 的 AoE 动作仍排除（见 SimulatedActionSpecs.BardDefaults）。
