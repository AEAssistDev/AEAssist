# 训练目标契约（objective v2）

> **已被 v3 → v4 取代**：当前训练判据是每 120 秒的计权威力（威力 × 增伤 × 期望发动率），见 [objective-v4.md](objective-v4.md)；v3 契约存档在 [objective-v3.md](objective-v3.md)。
> 本文保留为历史契约——v2 的读数、基线与 `--fail-below` 门限不可与 v3 / v4 互比。

训练器的目标、场景形状、选择集、队友支援窗口、观测布局与 mask 政策。实现位置：训练器
`EpisodeResult`（目标）、`EpisodeSuite.Aggregate`（聚合）、`test/AEAssist4.Simulation`（战斗世界与队伍账）、
`src/AEAssist.ACR.BardAI/Decision`（观测与 mask）。

## 1. 目标

```csharp
// 唯一目标：每 120 秒的原始总威力。
public double ObjectiveValue => TotalPotency / (double)Math.Max(1, ActiveMs) * 120_000d;
```

- **单位**：`potency/120s`，与 `SimulatedCombatWorld.TotalPotency` 和
  `config/fflogs-top20.json` 的 `potencyPer120s` 同一把尺。`TotalPotency` 是世界结算的原始
  直伤 + DoT 威力，**不含**增伤 / 暴击 / 直击 / 信念；与 ACT potency 同口径。
- `ActiveMs = DurationMs − ForcedIdleMs`：分母是这一场实际能打的时间，时间轴 `untargetable` /
  `ActionLocked` / 死亡段不摊薄这个率。
- 目标里没有塑形项：`ExpectedDamage` / `PartyBuffDamage` / DoT 覆盖率 / 漏拍仍采集，只进
  报告与 `train-log.csv` 的诊断列，不进目标。代理指标（KPI 24 条）全部降为诊断，判红只剩
  安全硬项。

### 聚合

```text
aggregate = Σ weight_i × ObjectiveValue_i / Σ weight_i
```

`ObjectiveValue` 本身已是每 120 秒威力这个率，`Aggregate` 只按场景权重平均，不再二次折算
（唯一实现在 `Episode/EpisodeSuite.cs` 的 `Aggregate`，`EpisodeEvaluation.EvaluateAll` 调用它；
训练族与选择集共用这一个函数）。

## 2. 一场 episode 的形状（RunShape）

一个 run shape 由四件事确定，报告里必须写全，否则读数不可比：

| 维度 | 取值 | 来源 |
|---|---|---|
| 起手 | `none`（默认，= 生产不声明 plan）/ `2g100` / `3g100` / `4g100`（离线对照臂） | `--opener=`，`BardAiRotationEntry.CreateOpenerPlans()` |
| 跑道 | `pull`（开打那一拍 GCD 就绪）/ `rolling`（GCD 刚打出去） | `--runway=`，`TrainingWorld.Create` |
| 时间轴 | `free` / `mixN` / `lindwurm`（+`killScale`） | `--schedule=`，`FightSchedules.Resolve` |
| 时长 | 时间轴长度 × killScale，未声明则 `--episode-ms` | `FightSchedules.DurationFor` |

生产口径 = **不声明起手 plan**（`--opener=none`）+ `--runway=pull`；`--opener=3g100` 只是离线对照臂（同一棵树上 selection 比默认低 287.89），**不是生产同款**。**训练器与 `--ai-run` 的跑道不同**
（`--ai-run` 的自由阶段铺"战斗中途"），两边读数不逐位相同，别拿一边核另一边。

## 3. 选择集（哪份权重算"这一代最好"）

**全局 best 只在固定选择集上评**（`EpisodeScenarios.Selection()`）：

```text
free + burst-locked + dot-locked + banned + lindwurm(killScale 1.00)
```

- 权重沿用场景自身（`2 : 1 : 1 : 1` + `lindwurm` 的 `1.5`），聚合方式与训练族**同一个函数**
  （`EpisodeSuite.Aggregate` 按权重平均每 120 秒威力这个率，`Episode/EpisodeSuite.cs`），所以选择分与这一代的
  fitness 同量纲、只差场景清单。
- 选择集**每代都不变**：`banned` 是固定的禁用名单（`empyreal-arrow` + `barrage`），
  不是 `Training(generation)` 里按代轮换的那份；轮换名单的 fitness 不能跨代比大小。
  `TrainCommand.Train` 每代只把这一代最好的那个候选放到选择集上评一次（5 场，不是 5×种群）。
- **候选 fitness 用 11 场训练族**（`EpisodeScenarios.Training`，`EpisodeScenarios.cs:79`）：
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
  （`SimulatedCombatWorld.Damage.cs:163`）乘进去。**不乘队友伤害**（`PartyDamageMultiplier`
  一个字不动）——否则同一份 15% 会被算两次（一次自己的伤害、一次队友的增量）。
- **不进威力账**：`TotalPotency` 是"不含增伤"的原始威力，所以 FFLogs 对照（§6）不被污染。
- **锚战斗开始**：真机的 15 秒倒计时里 `InCombat` 为 false，窗口只在战斗开始后累计，
  倒计时不吃掉第一个窗口。
- **对策略可见**（否则学不会"留技能"）：`BardState.PartyBuffActive` / `NextPartyBuffMs`，
  经第一层状态特征 22 / 23 进入决策（§5 的布局）。第二层仍看不到相位。
- 诊断账：`SimulatedCombatWorld.PotencyInSupportWindow`（窗口内的原始威力），只进报告。

## 5. 观测、布局与 mask 政策

### 布局

生产与训练都没有基因组：`BardPolicy` 只收结构性的 `BardPolicyOptions`；决策层没有位策略，策略出口是包外的 `IPolicyProvider`。**（v3 起训练器侧有 `Genome/StrategyGenome.cs`：31 维声明、15 维可搜，但它只是离线搜索维，生产包仍不装载任何模型——这一句对生产仍然成立。）**
388 维旧布局（`PolicyLayout`）与十维 `BardTuning` 的解码路径都不在代码中：
`ModeState` / `ActionFeature` / `Hold` 等偏移不是契约。

### mask 政策

候选集只由三件事决定：

```csharp
BardCatalog.TryDescribe(catalog, out entry, out rejection)   // 动作空间：canonical id + 事实表 + 非被取代
    && kernel.IsLegalIgnoringConstraints(state, action)      // 等级 / 复唱 / 射程 / 前提 / 织入槽 / 预拉
    && BardCandidateGate.Allows(state, action, scope)        // 约束集：硬禁令 + 裁剪 ledger
```

外加 `ResolveGcd` 的"没有可攻击目标就不出手"（`FrameQuery.HasAttackableTarget`）。
`IntentAllowed` 只剩两条：手动关爆发、手动关 DoT。

**候选域里的门只剩硬判据**：目录有效性、机制合法性、约束集硬禁令（玩家控制 / 定时抑制 / 复活 DoT 门 / 禁用名单）、
启发式裁剪（恢复期爆发锁、歌轴覆盖换歌，可由 `BardConstraintProfile` 单独关掉）、以及 AoE 覆盖数放大。
零威力动作与换歌时机的战术判断全部交给策略数据（V1 的排班项与标量）；旧的手写优先级门已随决策层空壳化删除：

- 分数是 `BardExpectedGain.Of`：直伤 `BardRewardModel.DirectRewardOf` + DoT 差值 + 灵魂之声存量 + 歌价值（含换歌清诗心）。
- 选择规则由 `IPolicyProvider` 的实现决定，架构里没有它的固定位置：默认 `Decision/GreedyPolicy.cs`
  的顺序是资源存续依赖偏序 → 软裁少者优先 → 最大 Gain → 目录序号小者。

改估值或改门都必须有 `trace` 读数，不能靠"把 mask 挪进估值里"。
## 6. FFLogs 指标（北极星）

- **指标 = 原始总威力 `TotalPotency`，不是伤害**。它与 ACT 的 potency 同口径，
  不含增伤/暴击/信念，因此 §4 的 +15% 不影响它。
- **参考序列是 cast-only 行，不含 `damage` 事件**，所以 top-20 的"总威力"由
  `reference-sequences.jsonl` 在**同一个世界**里重放得到（`fflogs-benchmark --axis=lindwurm`）。
- 报告字段：逐 parse 的 `TotalPotency`、top-20 均值与中位数、AI 的绝对值与比值、
  重放提交率（`submitted/delayed/dropped/skipped`）。
- **重放提交率 < 90% 时，`aiRatio` 不能直接读**：人类一侧被丢掉的动作会系统性压低 top-20 的分母。
  报告必须同时给提交率与丢动作归因；按提交率粗折算只能当旁证，不能当验收。
- **`aDPS × 时长` 只做保真度旁证**（差 >20% 要解释），不作为目标——它是伤害，且含外部团辅。
- 判据：在提交率达标（≥90%）的轴上，AI 的 `TotalPotency` ≥ top-20 均值；达不到就出差距拆解
  （GCD 数 / DoT 覆盖率 / 歌轴 / 爆发对齐）。
