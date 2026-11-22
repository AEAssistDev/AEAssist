> 回答什么问题 / 读者 / 不回答什么：回答伤害、DoT、战歌、爆发窗与灵魂之声各自怎么折成同一个数、单位是什么、代码承认哪些边界；读者是改估值或核对读数的人；不回答判据归哪层（见 [decision-path.md](decision-path.md)）与参数现值（见 [tuning.md](tuning.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 现行估值只有一处消费者：**L1 的 `BardExpectedGain.Of`**。它算的是"这一发的精确即时收益"，不是"未来 N 步的总收益"；排班项覆盖的时机（换歌、爆发窗头的开关、纷乱箭）不走估值，由 `SchedulePlan` 按时刻强制交出，估值在这些动作上只作兜底与同刻并列时的裁决。

# 单位

所有估值折成**伤害单位**：`威力 × 增伤倍率 × 期望修正`，不含信念。同状态下公共因子在比较里约掉，但**必须逐项乘上**——它们决定"现在打哪一发"。DoT 跳伤、直伤、灵魂之声折算到同一个尺度后才能互相比较。

# 玩家侧倍率 M

```text
M = 猛者(1.15) × 光明神(1 + 0.02 × 尾声种类数) × 队伍支援窗(1.15) × 爆发药(1.10)
M = clamp(M, 1, 2)
```

- 实现：`BardDamageModel.CurrentMultiplier`；四个常数与 `BardState.HasPotionBuff` 的读法都在那里。
- 光明神层数为 0 时不乘（读不全按「没有」处理）。
- 爆发药只在读到状态时乘；读不到按 1.0，不猜。

# L1 的即时收益

```text
Gain(a, t) = DirectRewardOf(before, a, t) + DotDelta(before, after, t) + ResourceDelta(before, after, a, t)
           + BardSongValue.Delta(before, after) − ProcOverwriteCost(before, a)
```

各段的实现分别是 `BardRewardModel.DirectRewardOf`（共享内核，逐位复用）、`BardExpectedGain.DotDelta`、`BardExpectedGain.ResourceDelta`、`BardSongValue.Delta`、`BardExpectedGain.ProcOverwriteCost`。任一段出 NaN（快照倍率或暴击/直击率未知）就整条候选按不可结算处理，**不猜**。

`ProcOverwriteCost` 是唯一一个**扣分**项：手里已挂着鹰眼（`BardStatusIds.HawksEye = 3861`）时，再交一发「会挂鹰眼」的武器技能会顶掉那一发没打出去的辉煌箭。就绪只有一个槽，所以这次顶掉的期望代价是

```text
cost = (DirectRewardOf(辉煌箭) − DirectRewardOf(碎心箭)) × ProcPermille / 1000
     = (280 − 220) × 0.35 = 21 威力            （碎心箭 35%，重弩/快弩/风暴/影噬 20%–35%）
```

它**不看**时间轴、副本与剩余战斗时长，也**不扣**「握着 proc 打别的 GCD」——鹰眼 30 秒不会被别的武器技能吃掉，那类只是相位，不是欠账（KPI `refulgent-proc-waste` 的注释里记着 lindwurm 的 15 条里 13 条属于这一类）。读数：`acr/docs/ai-acr/negative-results.md` 的「鹰眼 proc 顶掉的期望代价」。

唯一的例外是**安全层当帧点名的那一件**（`BardConstraintScope.SafetyForced`）：它不按不可结算剔除，而是 `Gain = 0` 进域并记 `BardDecisionAudit.UnknownGain`——改判不依赖收益，剔掉它等于静默少一次续期；0 收益在策略排序里自然沉底，只有 `BardSafetyPolicy.IndexOf` 会认领它。豁免还有两个限定：只在落在当前目标（槽 0）时生效，且要求 `kernel.Apply` 成功（读不出分的 NaN 也可能是"这一发打不出去"）。

## 直伤

```text
DirectRewardOf = 威力 × PotencyOf(档位) × HitsOf(段数) × M(t) × ExpectedFactorAt(t) × PartyFactor(t)
```

- `PotencyOf`（`BardPotencyScalings`）：纷乱箭对影噬箭 / 百首龙牙箭改的是**威力**（300 / 220），不改善段数。
- `HitsOf`（`BardHitScalings`）：只对辉煌箭（`BarrageHits = 3`）与 70 级以下的直击生效；其余动作在纷乱箭下仍是一段。
- `ExpectedFactorAt`（`BardRateModifiers`）：`(1 + critRate × (critMult − 1)) × (1 + dhRate × (dhMult − 1))`。
- `PartyFactor`（`PlanPartyProfile.Baseline.PlayerDamageFactorAt`）：队伍支援窗的乘子。
- 零威力动作（三件爆发开关、纷乱箭、三首歌、防御类）这里返回 0。

## DoT

```text
ΔDoT = Σ_变化的槽位 ( 结算后剩余跳伤 − 结算前剩余跳伤 − 不刷新时的反事实基线 )
单跳 = 单跳威力 × 快照倍率 × ExpectedFactorOf(slot)
```

- 结算前后都按 `BardRewardModel.TryResolveTickWindow` 取有效跳（左开右闭、`[生效时刻, min(到期, 目标寿命))`），**只对发生变化的那几个槽位求和**：没变的槽位即使倍率未知也不该毒化这一发的评分。
- **反事实基线不能省**（历史两段的形状：旧 `BardExpectedGain.RefreshBaseline` 按"旧 DoT 活不活得过一个 GCD 槽"分两支，该函数在 P4 已删除；现行判据是 `BardExpectedGain.RefreshSlotGain`，把快照差价 + 直伤 − GCD 机会成本一次算完，下面两支的机制仍是它的由来）：
  - **旧 DoT 活得过一个 GCD 槽**：真实的替代不是"从此不再刷"，而是"下一格再刷"。两种做法拿到的跳数几乎一样（45 秒窗口只平移一个槽），差的只是这一个槽里旧快照与新快照的差价。所以这一支的基线取"下一格刷新比不动作多出来的那一份"，净额只剩**边际差价**（约一跳 × 倍率差）。
  - **旧 DoT 活不过一个槽**：下一格已经来不及，替代是"掉光后重铺"，这时才用"到期后按基准倍率 1.0 重挂"那一支。满倍率下伶牙俐齿的 DoT 部分恰好归零，只剩本体 100——这正是"伶牙俐齿不该每 7.8 秒打一次"的算术来源。缺这一项时 G0 的 held-out `R` 从 0.7836 掉到 0.7251（每 rank 都低 5–6%，与 68 个 GCD × 120 威力吻合）。
  - 只按第二种算（2026-11-20 之前的样子）会把"提前一格重拍快照"记成赚了整整一份 DoT 的差价：实测 lindwurm 在 17.4 s / 123.9 s / 142.3 s 三处，伶牙俐齿被判成比爆发射击高 79.6，而重放里换成爆发射击反而多 120（正好是 220 − 100 的直伤差）。改成边际口径后三轴逐副本配对 **+1.324 % / +0.647 % / +0.121 %**（53 正 7 负 / 60 副本）。
- 跳相位固定：跳伤落在 `k × 3 000 ms` 的绝对时刻（`BardRewardModel.TickPhaseMs = 0`），与世界的 `SetDotTickPhase(0)` 同口径。
- 目标寿命：`PlanEnemySlot.EstimatedRemainingLifeMs` 截断终点；寿命未知或 ≤ 0 时按整条 45 秒算。
- 快照倍率由 `BardSessionMemory` 跨帧记录进槽位（`PlanStatusSlot.DotSnapshot`）；从未观察到按 1.0。

## 灵魂之声

绝峰箭是唯一需要给"存量"定价的动作：它清空灵魂之声，而爆裂箭（700 威力）要求打它之前 SV ≥ 80。

```text
bank       = DirectRewardOf(绝峰箭) × 每点灵魂之声的这份价值
ResourceDelta = (之前 SV < 80 且之后拿到 blast-ready) ? DirectRewardOf(爆裂箭) − bank : −bank
```

- 每点价值取这一发自己的每点效率（`SoulVoicePotencyPerPoint`），增伤 / 发动率 / 队伍支援 / 段数天然跟随，不需要另给常数。
- SV 低于 20（打不出去）或本就有 blast-ready 时不重复计价。
- 缺这一段时爆裂箭永远出不来（实测 0 发，参考 8 发）；补上后 held-out `R` 从 0.9681 抬到 **1.0323**。

# 战歌

歌的价值分两笔算，都在 `BardSongValue.Delta(before, after)` 里，它由 L1 的 `BardExpectedGain.Of` 调：

```text
Delta = Of(afterSong, after) − Of(beforeSong, before) + SwitchStockDelta(beforeSong, afterSong, before)
SwitchStockDelta = −PitchPerfectPotency(repertoire) + MuseGrantPotency(beforeSong, afterSong, repertoire)
```

- `Of(song, state)`（`BardSongValue.Of`）只给**正在唱的那一首**的存量价值：剩余拍数 × 每拍价值。换歌不会把旧歌的拍数带过来，所以不在唱就返回 0。
- `PerTick(song, state)`（`BardSongValue.PerTick`）是每拍价值：灵魂之声 `5 × 7 = 35` 威力，加歌的专属项——放浪神给完美音调的**边际**档位（1/2/3 层 = 100/220/360 的差，满层为 0）、军神给 3 秒的 4 %/层加速、贤者给 7.5 秒碎心箭组复唱缩减；乘 `ProcPermille / 1000`（每 3 秒一次判定）。
- `SwitchStockDelta` 是**换歌清空诗心**的唯一一处算术（`BardSongValue.SwitchStockDelta`）：`repertoire > 0` 时把没打出去的诗心按 `BardDamageModel.PitchPerfectPotency`（1/2/≥3 = 100/220/360）折成损失，再补上军神→贤者/放浪神时 `MuseGrantPotency` 给的加速。歌自然到期（`beforeRemaining <= 0`）时不收这笔清仓费。
- 这条损失同时是 L1 依赖偏序（`Decision/ResourceDependency.cs`）的判据来源：常规胜者是换歌、且本格还剩 ≥2 发织入槽时，诗心出口先于那一发换歌。
- 歌什么时候切**不由这条算术决定**：切点来自 `SchedulePlan.SongAxis` 的排班项（`BardSongCycle.CutLeadMs` 给三首各自的尾段提前量，`BardSongCycle.LayoutFor(cycleMs)` 从周期长度推出 `43 / 43 / 34` 秒）。`BardSongValue.Delta` 只用于排班未覆盖时的兜底与同刻并列的裁决——它的差值恒为正（旧歌只剩几跳、新歌满 15 跳），单独拿它决定切歌会在 3 秒内把三首全按掉，然后 80 秒无歌。
- 边界：军神的 4 %/层加速只体现在 `PerTick` 的折算里，执行层仍按宿主给的 GCD 剩余走。

# 爆发窗

**没有开窗打分。** 开不开爆发是策略面的决定：收益算术对零威力动作给不出正值，本轮由宿主侧 `IPolicyProvider` 或 V1 的排班数据在指定时刻交出，候选生成只负责把合法动作摆出来。所以：

- 没有死区 `D`、没有门提前量、没有窗口候选枚举。
- 外部时间轴若声明"这段时间不要开爆发"，`GreedyCandidates.Collect` 直接把这几个动作从候选域里去掉（`PlannerState.BurstWindowKnown && !InBurstWindow`）。这条是**硬掩码**，不是估值。
- `BardResolver` 没有看门狗，超时不会替玩家补开。

# 代码承认的近似

| 近似 | 出处 |
|---|---|
| 直伤不含信念 / 暴击 / 直击的等级曲线，只乘期望修正 | `BardRateModifiers.ExpectedFactorAt` |
| 九天连箭的 +1 诗心不建模；诗心只从 DoT 跳来 | `BardMechanics.GrantRepertoire` |
| 军神的诗心 GCD 加速不建模（执行层只认宿主给的 GCD 剩余） | `BardResolver` |
| 群体技能按"以该目标为圆心、半径 5 雅尔姆里能打到几个"放大，不逐个结算 | `BardStateProjector.GreedyCoverage`、`GreedyCandidates.Collect` |
| 五个防御动作的即时收益恒 0，因此事实上不出手 | `BardExpectedGain.Of` |
| DoT 跳相位固定为 `k × 3 000 ms`，不随世界变化 | `BardRewardModel.TickPhaseMs` |
