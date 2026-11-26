# 训练目标契约（objective v3）

> **历史存档，已被 v4 取代**：v4 起分子含期望发动率，**v3 的基线全部作废**（selection 25802.17、
> phase 28762.64 等读数不能再与现行判据比较）。现行契约见 [objective-v4.md](objective-v4.md)。

训练器判好坏只用一个数：**每 120 秒的加权威力**。本文写清这个数的分子、分母、聚合方式，
以及为什么把信念、暴击/直击、DoT 速度剔出去。实现位置：`EpisodeResult`（目标）、
`EpisodeSuite.Aggregate`（聚合）、`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs`（结算账）。

## 1. 唯一目标

```csharp
// 唯一目标：每 120 秒的加权威力。
public double ObjectiveValue => WeightedPotency / (double)Math.Max(1, ActiveMs) * 120_000d;
```

```text
WeightedPotency = Σ_每次伤害结算 ( 本次威力 × 本次增伤倍率 )
```

- **直伤的倍率**是结算当帧的 `DamageMultiplierFor(target)`（`SimulatedCombatWorld.Damage.cs:163`）：
  玩家身上的增伤、目标易伤、队伍支援窗的 +15% 都在里面。
- **DoT 每跳的倍率**是施加那一刻锁进 `StatusRuntime.SnapshotMultiplier` 的值；刷新时重拍快照。
  两者是同一个函数的结果，支援窗只在 `DamageMultiplierFor` 里乘一次——直伤与 DoT 快照共用这个
  入口，所以同一份 15% 不会被算两遍。
- **分母** `ActiveMs = DurationMs − ForcedIdleMs`：时间轴 `untargetable` / `ActionLocked` / 死亡段
  不摊薄这个率。
- **单位**：`potency/120s`。场景族内部（selection、phase、训练族）可比；**与 v2 不可比**（§3）。
- 目标里没有塑形项：DoT 覆盖率、GCD 漏拍、团辅增量只进报告，不进分子。
- **只读归因账同样不进分子**：`eval scenario` / `--paired` 报告里 `Replicas[].Attribution` 的逐动作 / 逐客观时间片拆账（`PolicyAttribution`），是同一份世界结算原始威力按两种互斥穷尽划分的观测列，`judge = none`、不进 `ObjectiveValue`、不替代整场配对 Δ、不进符号检验。它只让「损失落在哪一格」可见，不改变任何决策与读数（见 `negative-results.md`「S8」）。

## 2. 剔除项（为什么不算）

| 剔除 | 理由 |
|---|---|
| 信念（Determination） | 面板属性常数：同一场里每次结算都乘同一个倍率，不改变"打哪一发、何时打"的排序，只把整个读数按同一比例放大。 |
| 暴击/直击（实际或期望） | 本环境的暴击/直击是确定性累加器节拍，换一个 GCD 就让后面所有判定整体错位，能凭空刷出 6~8% 的假收益；换成期望值虽然对相位不敏感，却又把"这一发是不是押在爆发窗里"的信号一起抹掉。策略该学的是把大威力塞进增伤窗，不是押下一发暴击。 |
| DoT 速度（技能速度） | 面板属性已经以"GCD 更短、跳更密"的形式体现在事件数里；再乘进每跳就是重复计入。 |

这些量仍然留在世界账上（`TotalAdjustedPotency`、`TotalExpectedDamage`、`TotalDamageDealt`），
只做诊断与保真门（`Analysis/PriorityFidelity`），不进评分、不进报告主行。

## 3. 保留的原始口径，以及与 v2 为什么不可比

`TotalPotency` / `DirectPotency` / `DotPotency`（不含任何增伤的原始威力）仍然保留：ACT/FFLogs
对照与死亡恢复窗的基线读它（见 `objective-v2.md` §6），但报告主行不再报它。

v2 的分子是原始威力，v3 的分子是加权威力。同一个计划在两代尺子上的关系近似是

```text
v3 ≈ v2 × (1 + 0.15 × 窗口内威力占比)
```

所以 v2 下完全相同的读数在 v3 下可能分成几档（phase 族的party 窗口平移就是这种情形）。
**旧基线整体作废**：selection 的 22686.29、phase 的 24826.27、旧的 trace SHA 与旧
`--fail-below` 门限都不能直接搬到 v3 上比较，换尺子必须重取。

## 4. 一行示例

10 秒里只打出一发 100 威力直伤，且落在支援窗里：

```text
WeightedPotency = 100 × 1.15 = 115
ObjectiveValue  = 115 / 10_000 × 120_000 = 1380
```

同一发落在窗外则是 `100 / 10_000 × 120_000 = 1200`。报告主行只报加权威力：
`potency=`、`direct=`、`dot=` 都是加权威力，`damage=` / `expected=` / `adjusted=` 已从主行移除。
