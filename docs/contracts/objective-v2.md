# 训练目标契约（objective v2）

训练器的目标、场景形状、选择集、队友支援窗口、观测布局与 mask 政策。实现位置：训练器
`EpisodeResult`（目标）、`TrainCommand.Train`（选择集）、`test/AEAssist4.Simulation`（战斗世界与队伍账）、
`src/AEAssist.ACR.BardAI/Ai`（观测与 mask）。

## 1. 目标

```csharp
// 唯一目标：期望贡献 = 自己的期望伤害 + 团辅给队友的增量伤害。
// 两项都是确定性期望值（不按暴击/直击的实际判定）。
public double ObjectiveValue => ExpectedDamage + PartyBuffDamage;
```

- **单位**：伤害点（与 `EpisodeResult.ExpectedDamage` / `SimulatedCombatWorld.PartyBuffDamage`
  同一把尺）。不是威力、不是 ACT 的 DPS、不是百分比。
- `ExpectedDamage` = `SimulatedCombatWorld.TotalExpectedDamage`：同一份威力按**当时**的暴击/直击
  发动率取期望，已含增伤（猛者/战斗之声/光明神/战歌）、信念与 DoT 快照。**DoT 的收益只在这里
  出现一次**，覆盖率不单列目标项。
- `PartyBuffDamage` = `max(0, PartyDamage − PartyBaseDamage)`（`SimulatedCombatWorld.Party.cs`）：
  只有玩家的 `PartyWide` 团辅（含 §4 的支援窗口）能改变它；队友的基准 DPS 与爆发窗口是常数，
  不进目标。

DoT 覆盖率与漏拍**仍要采集**（`EpisodeResult.DotUptime` / `GcdGaps` / `FirstGcdMs` / `ExpectedGcds` /
`GcdSubmissions`），但只进报告与 `train-log.csv` 的诊断列，**不进目标**。

### 聚合

```text
aggregate = Σ weight_i × ObjectiveValue_i × (120000 / duration_i) / Σ weight_i
```

折算到 120 秒视界，否则十分钟场次独占适应度（唯一实现在 `Episode/EpisodeSuite.cs` 的
`Aggregate`，`EpisodeEvaluation.EvaluateAll` 调用它；训练族与选择集共用这一个函数）。
`duration_i` 是这一场**实际能打多久**（时间轴 `LengthMs` 与 `killScale` 之后的视界），
不是排期名义长度。

## 2. 一场 episode 的形状（RunShape）

一个 run shape 由四件事确定，报告里必须写全，否则读数不可比：

| 维度 | 取值 | 来源 |
|---|---|---|
| 起手 | `none` / `prepull` / `3g100` / … | `--opener=`，`BardAiRotationEntry.CreateOpenerPlans()` |
| 跑道 | `pull`（开打那一拍 GCD 就绪）/ `rolling`（GCD 刚打出去） | `--runway=`，`TrainingWorld.Create` |
| 时间轴 | `free` / `mixN` / `lindwurm`（+`killScale`） | `--schedule=`，`FightSchedules.Resolve` |
| 时长 | 时间轴长度 × killScale，未声明则 `--episode-ms` | `FightSchedules.DurationFor` |

生产口径 = `--opener=3g100 --runway=pull`。**训练器与 `--ai-run` 的跑道不同**
（`--ai-run` 的自由阶段铺"战斗中途"），两边读数不逐位相同，别拿一边核另一边。

## 3. 选择集（哪份权重算"这一代最好"）

**全局 best 只在固定选择集上评**（`EpisodeScenarios.Selection()`）：

```text
free + burst-locked + dot-locked + banned + lindwurm(killScale 1.00)
```

- 权重沿用场景自身（`2 : 1 : 1 : 1` + `lindwurm` 的 `1.5`），聚合方式与训练族**同一个函数**
  （`EpisodeSuite.Aggregate` 的 120 秒折算，`Episode/EpisodeSuite.cs:99`），所以选择分与这一代的
  fitness 同量纲、只差场景清单。
- 选择集**每代都不变**：`banned` 是固定的禁用名单（`empyreal-arrow` + `barrage`），
  不是 `Training(generation)` 里按代轮换的那份；轮换名单的 fitness 不能跨代比大小。
  `TrainCommand.Train` 每代只把这一代最好的那个候选放到选择集上评一次（5 场，不是 5×种群）。
- **候选 fitness 用 11 场训练族**（`EpisodeScenarios.Training`，`EpisodeScenarios.cs:141`）：
  轮换禁用、`mix1..4`、`lindwurm` 三截短变体都在这一份里。轮换只影响"这一代的梯度"，
  不影响"谁是最优"。
- **heldout（`mix5..8`）不参与选优**，只在 `eval --suite=heldout` 里出现。
- `sealed` / `stress` 只读，不进任何调参流程。

**确定性**：世界没有随机源；训练族每一场钉一份运气脚本（`EpisodeScenarios.LuckProfiles`，
共 3 份），同一代里所有候选共用同一批脚本，按 `(场景序号 + generation) % 3` 轮换。
同一 `(seed, weights, EpisodeOptions)` 的重跑规则见 `docs/contracts/trajectory-v1.md`。

## 4. 队友支援窗口（+15%）

每个爆发期的 **5~25 秒**假设队友提供 **20 秒的 15% 增伤**，用来奖励"高威力技能优先在这个窗口里用、
快转好的技能留到窗口里"。

| 参数 | 值 | 位置 |
|---|---|---|
| `SupportStartMs` | `5_000` | `SimulatedPartySpec` |
| `SupportDurationMs` | `20_000` | 同上 |
| `SupportFactor` | `1.15` | 同上 |
| 周期 | `SimulatedPartySpec.CycleMs` = `120_000` | 同上（与队友爆发窗口共用周期） |
| 锚点 | **战斗开始**（世界累计的 `CombatElapsedMs`，只在 `InCombat` 时累加） | `SimulatedCombatWorld.Time.cs` |

- **作用面**：玩家自己的伤害（直伤 + DoT 快照），经 `DamageMultiplierFor`
  （`SimulatedCombatWorld.Damage.cs:139`）乘进去。**不乘队友伤害**（`PartyDamageMultiplier`
  一个字不动）——否则同一份 15% 会被算两次（一次自己的伤害、一次队友的增量）。
- **不进威力账**：`TotalPotency` 是"不含增伤"的原始威力，所以 FFLogs 对照（§6）不被污染。
- **锚战斗开始**：真机的 15 秒倒计时里 `InCombat` 为 false，窗口只在战斗开始后累计，
  倒计时不吃掉第一个窗口。
- **对策略可见**（否则学不会"留技能"）：`BardState.PartyBuffActive` / `NextPartyBuffMs`，
  经第一层状态特征 22 / 23 进入决策（§5 的布局）。第二层仍看不到相位。
- 诊断账：`SimulatedCombatWorld.PotencyInSupportWindow`（窗口内的原始威力），只进报告。

## 5. 观测、布局与 mask 政策

### 布局

生产与训练的基因组是 **`BardTuning` 的 10 维**（字段顺序见 `BardTuning.ToWeights`，append-only）。
388 维旧布局（`PolicyLayout`）与它的解码路径已删除（X1）：`BardTuning.FromWeights` 与训练器的
`GenomeLoader.LoadWeights` 都只认 10 维，其它长度一律抛。`ModeState` / `ActionFeature` / `Hold` 等偏移不再是契约。

### mask 政策

候选集只由三件事决定：

```csharp
BardCandidateGate.AllowedByKnowledge(action, view, state, control) =>
    view.Ready                          // 等级 / 复唱 / 射程 / PreconditionsMet（SimulatedCombatWorld.Action.cs:31）
    && !control.IsBlocked(action)       // 玩家的手动控制（BardControl.IsBlockedBy）
```

外加 `ResolveGcd` 的"没有可攻击目标就不出手"（`FrameQuery.HasAttackableTarget`）。
`IntentAllowed` 只剩两条：手动关爆发、手动关 DoT。

**没有战术 mask**：防御技的威胁、爆发会不会被吞、诗心/灵魂之声层数、DoT 到期与快照、有没有歌、
单目标 AoE 都不做硬门，全部交给估值。估值分两条通道：

- 默认通道只用 `BardDamageModel.ObjectiveDamage`（纯伤害 + 团辅 θ）；DoT 按倍率快照口径定价。
- `BardObservation.ExpectedPotency` 是等价威力口径（DoT 同样按快照定价），训练器/诊断读它；决策不读。

改估值必须有 `trace` 读数，不能靠“把 mask 挪进估值里”。

## 6. FFLogs 指标（北极星）

- **指标 = 原始总威力 `TotalPotency`，不是伤害**。它与 ACT 的 potency 同口径，
  不含增伤/暴击/信念，因此 §4 的 +15% 不影响它。
- **国服 FFLogs v1 没有 `damage` 事件**，所以 top-20 的"总威力"由
  `reference-sequences.jsonl` 在**同一个世界**里重放得到（`fflogs-benchmark --axis=lindwurm`）。
- 报告字段：逐 parse 的 `TotalPotency`、top-20 均值与中位数、AI 的绝对值与比值、
  重放提交率（`submitted/delayed/dropped/skipped`）。
- **重放提交率 < 90% 时，`aiRatio` 不能直接读**：人类一侧被丢掉的动作会系统性压低 top-20 的分母。
  报告必须同时给提交率与丢动作归因；按提交率粗折算只能当旁证，不能当验收。
- **`aDPS × 时长` 只做保真度旁证**（差 >20% 要解释），不作为目标——它是伤害，且含外部团辅。
- 判据：在提交率达标（≥90%）的轴上，AI 的 `TotalPotency` ≥ top-20 均值；达不到就出差距拆解
  （GCD 数 / DoT 覆盖率 / 歌轴 / 爆发对齐）。
