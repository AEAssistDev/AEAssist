> 回答什么问题 / 读者 / 不回答什么：回答这个包的范围、非目标、一帧的决策顺序与名词；读者是第一次读 `AEAssist.ACR.BardAI` 的人；不回答具体公式（见 [valuation.md](valuation.md)）、判据归属（见 [decision-path.md](decision-path.md)）与验证命令（见 [verification.md](verification.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：Learned 已删除（A8b-4）、PlanLayer 已移入 `Experimental`（A8b-3）、周期承诺已删除（S4）；下图是“Model + Beam 单通道 + oGCD 集合枚举”的形态。现状与目标的差异逐项标注。

# 范围与非目标

## 范围

| 事实 | 出处 |
|---|---|
| 只对满级 100 负责；动作表直接声明 100 级形态，不做低等级替换链 | `BardAiPackageEntry.GetRotations`（`MinLevel` / `MaxLevel`） |
| 同一时刻最多两个 `focus` 目标；目标表最多声明 A / B 两个焦点位 | `BardState.FocusTargetA/B`、`BardState.FocusTargetCount` |
| 超过两个可攻击目标时只做 AoE 命中，不单独给第三个目标上 DoT | `BardState.HostileCount` 只放大 AoE 伤害（`BardDamageModel.cs:171`） |
| 允许战斗中死亡；死亡 / 复活按死前爆发相位恢复 | 实现是 `BardRecoveryController`（A1-2）；状态与读数见 [recovery.md](recovery.md) |
| 队友是固定抽象：每 120 秒一个支援窗 `[5s, 25s)`，队伍爆发窗 `[5s, 30s)`；不读真实队友 buff | `BardObservation.PartyBuffCycleMs/StartMs/DurationMs`、`BardWindowPlanner.PartyBurstStartMs/PartyBurstDurationMs` |
| 不处理移动；会阻止输出的机制统一成「不可选中 / 锁行动 / 免疫」窗口 | `BardTimelineAdapter.From`（`BardTimelineAdapter.cs:23-32`） |
| 数据只从 FFLogs v2 取；v2 没有的事实不建模 | 训练器 `tools/AEAssist4.BardAI.Trainer/AGENTS.md`「目录 · `Fflogs/`」 |

## 非目标

- 不做低等级替换链、完整 AoE 循环、爆发药规划、真实机制脚本。
- 不模拟真实队友技能：队友伤害只按固定相位与固定倍率计。
- 不做全周期（120 秒以上）规划；搜索视界是 8 个 GCD 槽（`BardSequenceSearch.DefaultDepth`），开窗候选 30 秒（`BardWindowPlanner.HorizonMs`）。读数见 [negative-results.md](negative-results.md)「全周期规划」。
- 不改宿主契约与模拟世界的战斗机制；包只通过 ACR 契约提交动作。
- 不恢复 oGCD 档位贪心；需要对照时查归档计划里的读数，不在发布包或 `Experimental/` 留第二份实现（方案 §4.3-P1）。

## 一帧的决策顺序（目标态）

```text
宿主帧
  ResolverLane.Always   StartOpener：倒计时 / 开打 3 秒内请求固定起手 plan
  ResolverLane.Gcd      BardDecisionLoop.Decide(Gcd)
  ResolverLane.Ogcd     BardDecisionLoop.Decide(Ogcd)
        同一帧只跑一次 Refresh，产出 BardFrameFacts（State / Views / Timeline / Control / Tuning）
          → BardSessionMemory（上一发 GCD、窗起点/计数、DoT 快照、历史水位）
          → BardRecoveryController（死亡 / 复活、补歌、补 DoT）
          → BardCandidateGate（Ready + 玩家控制 + 黑名单）
          → BardScorer：默认 Model + Beam = BardSequenceSearch
               8 槽 / 束宽 8；GCD 前 6 候选 + 3 个结构动作
               每个 GCD 槽枚举 oGCD 集合：∅ / 单发 / 双发（上限 OgcdSetBranches）
          → BardSafetyPolicy（`iron_jaws_safety` 触发时覆盖成伶牙俐齿）
  → ResolverResult（IntentBuild.Gcd / IntentBuild.Ogcd）
```

现状：`BardRecoveryController` 已落地（A1-2，死亡/复活与补歌/补 DoT 从 `BardPolicy` 抽出，行为逐位不变）；`BardSessionMemory` 已落地（A1-1，上一发 GCD / 窗起点 / DoT 快照 / 历史水位从 `BardPolicy` 抽出，行为逐位不变）；`BardCandidateGate` 已落地（A1-3，候选资格与目标投影从 `BardPolicy` 抽出，行为逐位不变）；`BardDiagnostics` 已落地（A1-5，派生诊断标签 `CurrentIntent` 与 oGCD 提交读数从 `BardPolicy` 抽出，行为逐位不变，`BardPolicy` 只留转发）；`BardDecisionLoop` 已落地（A1-4，搜索 / 选招 / 开窗迟滞与两份每帧缓存从 `BardPolicy` 抽出，行为逐位不变，`BardPolicy` 只做装配与转发）；`BardResolver` 已落地（A1-6，两条 lane 的 `ResolveGcd` / `ResolveOgcd`、每帧刷新与 lane 读数从 `BardPolicy` 抽出，行为逐位不变，`BardPolicy` 只留一行转发）；`BardSafetyPolicy` 已落地（B-安全层，`iron_jaws_safety` 的判据与默认值集中到新类型，`BardSequenceSearch.IronJawsMustRefresh` 只留一行转发，行为逐位不变）。`BardFrameFacts` 仍是 A 阶段抽出的目标类型，HEAD 上那些职责在 `BardObservation` 与 `BardState`。oGCD 的**集合枚举已落地**（B1b，`CollectOgcdOptions`，第一槽多分支、更深槽单步最优）；**周期承诺已删除**（S4，B1d 实测冗余，第二发由下一帧的正常选择提交；读数见 [negative-results.md](negative-results.md) §4）。

## 名词表

| 名词 | 含义 | 出处 |
|---|---|---|
| GCD 槽 | 一个 2 500 ms 的决策单元；槽内最多两发 oGCD | `BardRollout.GcdSlotMs` |
| 落点 / 提交 | 策略返回 `ResolverResult`，由宿主调度器决定哪一帧真的打出 | `BardResolver.ResolveGcd/ResolveOgcd` |
| 快照倍率 | DoT 在施加 / 刷新那一刻锁住的增伤倍率，之后每跳按它结算 | `BardSessionMemory`（A1-1，由 `BardPolicy` 持有并转发） |
| 诗心（Repertoire） | 放浪神期间 DoT 跳数给的层数，兑换完美音调 | `BardRollout.RepertoireOverflowPotency` |
| 灵魂之声（Soul Voice） | 量谱资源；绝峰箭 / 爆破箭的兑换池 | `BardRollout.MaxSoulVoice/BlastArrowSoulVoiceThreshold` |
| 尾声（Coda） | 三首歌各给一种，光明神按种类数加伤 | `BardRollout.MaxCodaCount` |
| 爆发窗 `t_w` | 由 `BardWindowPlanner` 选的窗口起点（绝对战斗时刻） | `BardWindowPlanner.ChooseWindowStart`；迟滞在 `BardDecisionLoop.EnsureWindowStart`（A1-4） |
| 保底 / 兜底 | 没有时间轴或没有覆盖信息时仍能工作的固定值或固定序列 | `BardSongSchedule` 的固定表（见 [valuation.md](valuation.md)） |
| 承诺 | 跨帧执行契约：一个 GCD 周期内不改口 | **已删除（S4）**：B1d 实测冗余，读数见 [negative-results.md](negative-results.md) §4 |
| 意图标签 | 派生诊断标签 `PinnedIntent ?? ClassifyIntent(...)`，不参与动作排序 | `BardDiagnostics.CurrentIntent`（A1-5；`BardPolicy` 只转发） |
| DoT 黑名单 | 时间轴声明「不可施加 DoT」的 `dataId`；硬约束 | `BardSequenceSearch.cs:384-385` |
| 候选资格 | 只决定「现在能不能进候选」，不改估值 | `BardCandidateGate.AllowedByKnowledge`、`BardSequenceSearch.IronJawsDue/PitchPerfectDue/ApexArrowDue` |
| 安全冗余 | 用户可调的提前量，不是收益参数 | `BardSafetyPolicy.DefaultIronJawsSafetyMs`（判据 `BardSafetyPolicy.MustRefresh`）、`BardAiSettings` 的 `iron_jaws_safety` |
