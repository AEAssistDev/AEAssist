> 回答什么问题 / 读者 / 不回答什么：回答这个包的范围、非目标、一帧的决策顺序与名词；读者是第一次读 `AEAssist.ACR.BardAI` 的人；不回答具体公式（见 [valuation.md](valuation.md)）、判据归属（见 [decision-path.md](decision-path.md)）与验证命令（见 [verification.md](verification.md)）。

> 代码行号锚定 2026-11-06 的 T4 切换（两层架构上线）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 本文写**当下**的形态：L1 精确收益贪心 + L2 十位二值指挥。T4 之前的束搜索形状只在 [negative-results.md](negative-results.md) 与 [T4 切换方案](../plans/2026-11-06-bard-t4-switch.md) 里作为记录保留。

# 范围与非目标

## 范围

| 事实 | 出处 |
|---|---|
| 只对满级 100 负责；动作表直接声明 100 级形态，不做低等级替换链 | `BardAiPackageEntry.GetRotations`（`MinLevel` / `MaxLevel`） |
| 同一时刻最多两个 `focus` 目标；目标表最多声明 A / B 两个焦点位 | `BardState.FocusTargetA/B`、`BardState.FocusTargetCount` |
| 超过两个可攻击目标时只做 AoE 命中，不单独给第三个目标上 DoT | `BardState.HostileCount` 与 `PlanEnemySlot.AoeCoverage` 放大群体技能 Gain（`GreedyCandidates.Collect`） |
| 允许战斗中死亡；死亡 / 复活按死前爆发相位恢复 | 实现是 `BardRecoveryController`；状态与读数见 [recovery.md](recovery.md) |
| 队友是固定抽象：每 120 秒一个支援窗 `[5s, 25s)`，队伍爆发窗 `[5s, 30s)`；不读真实队友 buff | `BardObservation.PartyBuffCycleMs/StartMs/DurationMs`、`DirectiveFeatures.PartyBuffCycleMs/StartMs/DurationMs` |
| 不处理移动；会阻止输出的机制统一成「不可选中 / 锁行动 / 免疫」窗口 | `BardTimelineAdapter.From` |
| 数据只从 FFLogs v2 取；v2 没有的事实不建模 | 训练器 `tools/AEAssist4.BardAI.Trainer/AGENTS.md`「目录 · `Fflogs/`」 |

## 非目标

- 不做低等级替换链、完整 AoE 循环、爆发药规划、真实机制脚本。
- 不模拟真实队友技能：队友伤害只按固定相位与固定倍率计。
- 不做全周期（120 秒以上）规划：L1 只看当前这一发的精确收益，L2 只看 34 维标量特征；两层都没有"往后推 N 步"的搜索。历史读数与为什么放弃搜索见 [negative-results.md](negative-results.md)。
- 不改宿主契约与模拟世界的战斗机制；包只通过 ACR 契约提交动作。
- 不恢复 oGCD 档位贪心；需要对照时查归档计划里的读数，不在发布包里留第二份实现（方案 §4.3-P1）。

## 一帧的决策顺序

```text
宿主帧
  ResolverLane.Always   StartOpener：倒计时 / 开打 3 秒内请求固定起手 plan（仅起手；生产默认不设）
  ResolverLane.Gcd      BardTwoLayerResolver.ResolveGcd
  ResolverLane.Ogcd     BardTwoLayerResolver.ResolveOgcd
        同一帧只刷新一次（BardPolicy 一行转发，两车道共享）
          → BardControl.Advance + 设置同步（关爆发 / 关 DoT / 禁用名单）
          → 帧门（_refreshedAtMs）
          → BardObservation.Refresh（一帧只读事实）
          → BardStateProjector.Project（world → PlannerState）
          → BardConstraintSource.ContributeMerged（复活 DoT 门 / 定时抑制 / 设置开关 / 禁用名单）
          → BardRecoveryController.UpdateDeathState（死亡 → 清窗起点）
          → L2：DirectiveFeatures.Build（23 状态 + 11 组 Gain）→ DirectiveNet.Decide（10 位）
          → L1：GreedyCandidates.Collect（车道 / 位过滤 / 覆盖数 / kernel.IsLegal / 约束集）
                → BardExpectedGain.Of（直伤 + DoT 差值 + 灵魂之声存量）
                → GreedyExecutor.Select（Fire 优先 → 最大 Gain → 目录序号小者）
          → BardSafetyPolicy（`iron_jaws_safety` 触发时改判成伶牙俐齿）
  → ResolverResult（IntentBuild.Gcd / IntentBuild.Ogcd，倒计时窗口内带 prePull）
```

两层的分工只有一句话：**L1 回答"现在哪个动作最值"，L2 回答"哪些该放行、哪些该按住"**。L2 不选动作也不选目标，L1 不决定开不开爆发、开不开歌、什么时候续 DoT。

## 名词表

| 名词 | 含义 | 出处 |
|---|---|---|
| GCD 槽 | 一个 2 500 ms 的决策单元；槽内最多两发 oGCD | `BardTwoLayerResolver.MaxWeavesPerCycle`、`ExecutionWindow.GcdCycle` |
| 落点 / 提交 | 策略返回 `ResolverResult`，由宿主调度器决定哪一帧真的打出 | `BardTwoLayerResolver.ResolveGcd/ResolveOgcd` |
| 快照倍率 | DoT 在施加 / 刷新那一刻锁住的增伤倍率，之后每跳按它结算 | `BardSessionMemory`、`PlanStatusSlot.DotSnapshot` |
| 诗心（Repertoire） | 放浪神期间 DoT 跳数给的层数，兑换完美音调 | `BardMechanics.MaxRepertoireFor`、`DirectiveFeatures` |
| 灵魂之声（Soul Voice） | 量谱资源；绝峰箭 / 爆裂箭的兑换池 | `BardMechanics.MaxSoulVoice`、`BardExpectedGain.ResourceDelta` |
| 尾声（Coda） | 三首歌各给一种，光明神按种类数加伤 | `BardMechanics.CodaCountOf` |
| 爆发窗 `t_w` | L2 的四个 Fire 组（Party / Finale / Song / BarragePotion）点亮后由 L1 落地 | `BardDirectiveGroups`、`DirectiveNet` |
| 位（Directive） | 十个二值开关：四个 Fire 组 + 六个 Release 组 | `Directive/BardDirective.cs` |
| 保底 / 兜底 | 没有时间轴或没有覆盖信息时仍能工作的固定值或固定序列 | `BardSongSchedule` 的固定表（见 [valuation.md](valuation.md)） |
| 承诺 | 跨帧执行契约：一个 GCD 周期内不改口 | **已删除（S4）**：B1d 实测冗余，读数见 [negative-results.md](negative-results.md) §4 |
| 意图标签 | 派生诊断标签（`PinnedIntent ?? ClassifyIntent(...)`），不参与动作排序 | **已删除（X2）**：旧实验（`intent-match` / 训练器意图计数）已删，包内不再产出该标签 |
| DoT 黑名单 | 时间轴声明「不可施加 DoT」的 `dataId`；硬约束 | `BardTimeline.IsDotBlacklisted`、`BardStateProjector` |
| 候选资格 | 只决定「现在能不能进候选」，不改估值 | `GreedyCandidates.Collect`（`kernel.IsLegal` + 位 + 时间轴窗禁 + 换歌门） |
| 安全冗余 | 用户可调的提前量，不是收益参数 | `BardSafetyPolicy.DefaultIronJawsSafetyMs`（判据 `BardSafetyPolicy.MustRefresh`）、`BardAiSettings` 的 `iron_jaws_safety` |
| 织入预算 | 一个 GCD 周期内最多两发 oGCD；宿主报的 `RemainingWeaveCapacity` 更小时以它为准 | `BardTwoLayerResolver.IsWeaveBudgetSpent` |
