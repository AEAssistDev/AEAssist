# 训练目标契约（objective v4）

离线评测与搜索的唯一标量目标为**每 120 秒的计权威力（`potency/120s`）**。

实现位置：
- 单场目标：`EpisodeResult.ObjectiveValue`（`acr/tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs:164`）
- 场景族聚合：`EpisodeSuite.Aggregate`（`acr/tools/AEAssist4.BardAI.Trainer/Episode/EpisodeSuite.cs:91-103`）
- 世界结算账：`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs`、`SimulatedCombatWorld.Effects.cs`、`SimulatedCombatWorld.Events.cs`

## 目标定义

```csharp
public double ObjectiveValue => RatedPotency / Math.Max(1, ActiveMs) * 120_000d;
```

```text
RatedPotency = Σ_每次伤害结算 ( potency × multiplier × e )
e            = (1 + criticalRate × (criticalMultiplier − 1)) × (1 + directHitRate × (directHitMultiplier − 1))
ActiveMs     = DurationMs − ForcedIdleMs
```

- **增伤倍率 `multiplier`**：
  - 直伤取结算当帧的 `DamageMultiplierFor(target)`（`SimulatedCombatWorld.Damage.cs:183`），含玩家 buff、目标易伤与队友支援窗（×1.15，仅在此乘一次）。
  - DoT 每跳取施加时刻锁入 `StatusRuntime.SnapshotMultiplier` 的快照值（`SimulatedCombatWorld.Effects.cs:283`）。
- **期望发动率系数 `e`**：
  - 直伤取结算当帧 `CurrentHitRates()`（`SimulatedCombatWorld.Damage.cs:223-243`，在 `DealDamage` `:333` 调用）：基准面板率加上当帧生效的条件增益（战斗之声 141 `+20%` 直击、军神的赞美歌 2218 `+3%` 直击、放浪神的小步舞曲 2216 `+2%` 暴击），钳位到 `[0, 1]`。
  - DoT 每跳取施加时刻经 `RuntimeFor` 锁入 `StatusRuntime` 的快照率与倍率（`SimulatedCombatWorld.Effects.cs:282-284`），由 `HandleDotTick` 传入 `DealDamage`（`SimulatedCombatWorld.Events.cs:367-369`）。
  - `TotalRatedPotency` 在 `DealDamage` 中累加（`SimulatedCombatWorld.Damage.cs:402-404`）。
- **分母 `ActiveMs`**：扣除时间轴 `untargetable`、`ActionLocked` 与死亡导致的 `ForcedIdleMs`。
- **场景族聚合**：按场景权重加权平均 `Σ (weight_i × objective_i) / Σ weight_i`。
- **无塑形项**：DoT 覆盖率、GCD 漏拍、团辅增量、归因拆账（`PolicyAttribution`）均不进入分子。

## 纳入与排除口径

| 项 | 是否进入 `RatedPotency` | 说明 |
|---|---|---|
| 增伤倍率（猛者、支援窗、药水、目标易伤等） | 是 | 衡量威力落窗质量 |
| 期望发动率系数 `e`（含战斗之声、放浪神、军神） | 是 | 按逐事件期望计算，对随机/节拍相位不敏感 |
| 实际暴击/直击掷骰结果 | 否 | 仅进入 `TotalDamageDealt` 与 `TotalAdjustedPotency` |
| 信念（Determination） | 否 | 整场常量倍率，仅进入 `TotalExpectedDamage` 与 `TotalDamageDealt` |
| DoT 速度倍率（Skill Speed） | 否 | 仅进入 `TotalExpectedDamage`、`TotalDamageDealt` 与 `TotalAdjustedPotency` |

- 世界侧 `e` 使用当帧面板的 `_hitRates.CriticalHitMultiplier` / `DirectHitMultiplier`。
- ACR 侧直伤定价 `BardRateModifiers.ExpectedFactorAt`（`acr/src/AEAssist.ACR.BardAI/Bard/BardRateModifiers.cs:80-89`）使用裸装常数（暴击 5% / ×1.4、直击 0% / ×1.25）；在裸装面板下与世界侧一致。

## 并行诊断账

世界与 `EpisodeResult` 同时保留以下只读诊断指标，不参与评分：
- 原始威力：`TotalPotency` / `DirectPotency` / `DotPotency`
- 增伤加权威力：`TotalWeightedPotency`（`SimulatedCombatWorld.Damage.cs:398`）/ `WeightedDirectPotency` / `WeightedDotPotency`
- 含信念与 DoT 速度的期望/实际伤害：`TotalExpectedDamage` / `TotalDamageDealt` / `TotalAdjustedPotency`

## 计算示例

10 秒内于队友支援窗（×1.15）打出 1 发 100 威力直伤，裸装面板（暴击 5% / ×1.4，直击 0%）：

```text
e              = 1 + 0.05 × (1.4 − 1) = 1.02
RatedPotency   = 100 × 1.15 × 1.02 = 117.3
ObjectiveValue = 117.3 / 10_000 × 120_000 = 1407.6 potency/120s
```
