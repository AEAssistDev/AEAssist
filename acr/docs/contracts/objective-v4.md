# 训练目标契约（objective v4）

> **v4 起分子含期望发动率；v3 的基线全部作废。** v3 的分子是「威力 × 增伤倍率」，
> v4 在每一笔上再乘「本次结算的期望发动率系数」。同一个计划在两代尺子上的读数不可直接比较，
> `--fail-below` 门限也不能互套。v3 契约原样留档（[objective-v3.md](objective-v3.md)），只作历史。

训练器判好坏只用一个数：**每 120 秒的计权威力**。本文写清这个数的分子、分母、聚合方式，
以及发动率从哪一拍取、信念与 DoT 速度为什么不进来。实现位置：`EpisodeResult`（目标）、
`EpisodeSuite.Aggregate`（聚合）、`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs`（结算账）。

## 1. 唯一目标

```csharp
// EpisodeResult.ObjectiveValue（EpisodeResult.cs:164）
public double ObjectiveValue => RatedPotency / Math.Max(1, ActiveMs) * 120_000d;
```

```text
RatedPotency = Σ_每次伤害结算 ( 本次威力 × 本次增伤倍率 × 本次期望发动率系数 )
e            = (1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))
```

- **增伤倍率**与 v3 完全同一个来源：直伤取结算当帧的 `DamageMultiplierFor(target)`
  （`SimulatedCombatWorld.Damage.cs:181`），DoT 每跳取施加那一刻锁进
  `StatusRuntime.SnapshotMultiplier` 的值；队伍支援窗的 +15% 只在 `DamageMultiplierFor` 里乘一次。
- **`e` 取哪一拍**：直伤取**结算当帧**的率——`DealDamage` 先调 `CurrentHitRates()`
  （`SimulatedCombatWorld.Damage.cs:309`；实现 :221-241），把基准面板率加上当帧成立的状态增益
  （战斗之声 141 +20% 直击、军神 2218 +3% 直击、放浪神 2216 +2% 暴击），再钳到 `[0,1]`；
  DoT 每跳取**施加那一刻**锁进 `StatusRuntime` 的快照率——`RuntimeFor` 用
  `CurrentHitRates()` 拍快照（`SimulatedCombatWorld.Effects.cs:252-265`），`HandleDotTick` 把这组数
  原样传给 `DealDamage`（`SimulatedCombatWorld.Events.cs:364-367`）。世界侧不另取当前值。
- **结算累加点**：`TotalWeightedPotency += potency * multiplier;`（`SimulatedCombatWorld.Damage.cs:374`）
  之后另起一笔 `TotalRatedPotency += potency * multiplier * (1 + criticalRate × (criticalMultiplier − 1))
  × (1 + directHitRate × (directHitMultiplier − 1));`（:378-380）。旧账原值不动。
- **分母** `ActiveMs = DurationMs − ForcedIdleMs`：时间轴 `untargetable` / `ActionLocked` / 死亡段
  不摊薄这个率。`× 120_000` 与 v2/v3 相同。
- **单位**：`potency/120s`。场景族内部（selection、phase、训练族）可比；**与 v3/v2 不可比**（§4）。
- 目标里没有塑形项：DoT 覆盖率、GCD 漏拍、团辅增量只进报告，不进分子。
- **只读归因账同样不进分子**：`eval scenario` / `--paired` 报告里 `Replicas[].Attribution` 的逐动作 /
  逐客观时间片拆账（`PolicyAttribution`）仍是 `judge = none`（见 `negative-results.md`「S8」）。

## 2. 含什么、不含什么

| 项 | 进不进分子 | 理由 |
|---|---|---|
| 增伤（猛者、队伍支援窗、药水、目标易伤） | **进** | 与 v3 相同：它决定「大威力有没有塞进窗里」。 |
| 期望发动率（暴击/直击的率，含战斗之声、放浪神、军神） | **进** | 这些 buff 的收益就是让同一发威力按更高倍率结算；不进分子等于把它们的策略价值记成 0。 |
| 实际掷骰（这一下真暴击/真直击） | 不进 | 确定性累加器节拍会让换一个 GCD 就把后面所有判定整体错位，凭空刷出 6~8% 的假收益。`e` 是逐事件的期望，对相位不敏感。 |
| 信念（Determination） | 不进 | 面板常数：同一场每次结算乘同一个倍率，不改变「打哪一发、何时打」的排序。 |
| DoT 速度（技能速度） | 不进 | 面板属性已经以「GCD 更短、跳更密」的形式体现在事件数里；再乘进每跳就是重复计入。 |

信念与 DoT 速度仍留在 `TotalExpectedDamage` 的诊断账里（逐事件
`威力 × 增伤 × 信念 × e [× DoT 速度]`），`TotalAdjustedPotency`（实际暴击/直击调整后、不含增伤）
也不动。两者都只作诊断与保真门（`Analysis/PriorityFidelity`），不进评分。

`e` 的倍率取**世界面板**的当帧值（`_hitRates.CriticalHitMultiplier` /
`DirectHitMultiplier`），不是 ACR 侧的裸装常数。ACR 的
`BardRateModifiers.ExpectedFactorAt`（`BardRateModifiers.cs:78-88`）用固定的
`(1 + 暴击率 × 0.4) × (1 + 直击率 × 0.25)` 给直伤定价，那是裸装面板（暴击 ×1.4、直击 ×1.25）下的
同形口径；面板暴击更高时世界侧的倍率更大，以世界为准。两边在裸装面板上逐位同形。

## 3. 保留的旧口径

`TotalPotency` / `DirectPotency` / `DotPotency`（原始威力）与
`TotalWeightedPotency` / `WeightedDirectPotency` / `WeightedDotPotency`（v3 加权威力）都保留原值：
前者服务 ACT/FFLogs 对照与死亡恢复窗基线，后者服务历史对照与诊断。报告主行同时给两本账：
`rated=`（v4 分子）与 `potency=` / `direct=` / `dot=`（v3 旧口径）。

## 4. 与 v3 为什么不可比

v3 的分子是加权威力，v4 的分子是计权威力。逐事件看是 `v4 = v3 × e`，但 `e` 随事件变化
（DoT 快照里有没有爆发、直伤落在哪个 buff 窗），所以整场比值不是常数。v4/v3 的实测比值：

| 套件 | v3 基线 | v4 基线 | 比值 |
|---|---:|---:|---:|
| `eval --suite=selection` aggregate | 25802.17 | 26845.96 | 1.0405 |
| `eval --suite=phase` aggregate | 28762.64 | 30039.42 | 1.0444 |

**旧基线整体作废**：v3 的 selection 25802.17、phase 28762.64、`tail score`、旧的 trace SHA 与旧
`--fail-below` 门限都不能直接搬到 v4 上比较，换尺子必须重取。更早的 v2 读数（selection 22686.29、
phase 24826.27）同样作废。

## 5. 一行示例

10 秒里只打出一发 100 威力直伤，落在支援窗里，裸装面板（暴击 5% / ×1.4、直击 0）：

```text
e               = 1 + 0.05 × 0.4 = 1.02
RatedPotency    = 100 × 1.15 × 1.02 = 117.3
ObjectiveValue  = 117.3 / 10_000 × 120_000 = 1407.6
```

同一发落在窗外则是 `100 × 1.02 / 10_000 × 120_000 = 1224`。v3 下这两行分别是 1380 与 1200
（`potency=` 仍报这两个旧数）。
