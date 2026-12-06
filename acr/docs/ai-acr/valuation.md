# 闭式即时估值模型

估值唯一消费者为 `Decision/BardExpectedGain.Of`，计算单个候选动作在当前时刻的即时期望收益；排班覆盖的时机（歌轴切点、爆发窗头四件、绝峰暂缓）由 `SchedulePlan` 控制，估值仅作兜底与同刻并列裁决。

## 单位与玩家倍率 `M`

全部收益折算到同一伤害单位：`威力 × 增伤倍率 × 期望发动修正`（不含信念与等级曲线）。

```text
M = clamp(猛者(1.15) × 光明神(1 + 0.02 × 尾声层数) × 队伍支援窗(1.15) × 爆发药(1.10), 1.0, 2.0)
```

- 实现：`Valuation/BardDamageModel.CurrentMultiplier`。光明神层数 ≤ 0 或药水状态未读到时不乘。

## 总即时收益公式

```text
Gain(a, t) = DirectRewardOf(before, a, t)
           + DotDelta(before, after, t)
           + ResourceDelta(before, after, a, t)
           + BardSongValue.Delta(before, after)
           - ProcOverwriteCost(before, a)
```

- 任一项返回 `NaN`（快照倍率或暴击/直击率未知）时候选不可结算并剔除，**不猜测默认值**。
- 唯一例外：安全层当帧强制指定的动作（`BardConstraintScope.SafetyForced`，限主目标且 `kernel.Apply` 成功）在 `NaN` 时以 `Gain = 0` 保留并记 `BardDecisionAudit.UnknownGain`，供 `BardSafetyPolicy` 改判认领。

### 1. 直伤（`BardRewardModel.DirectRewardOf`）

```text
DirectRewardOf = 威力 × PotencyOf(档位) × HitsOf(段数) × M(t) × ExpectedFactorAt(t) × PartyFactor(t)
```

- `PotencyOf`（`BardPotencyScalings`）：PP 100/220/360、Shadowbite 200/300、Wide Volley 140/220、Radiant Encore 700/800/1100、Apex 按灵魂之声 140–700 线性缩放。
- `HitsOf`（`BardHitScalings`）：Barrage 下辉煌箭（及低级直线射击）为 3 段，其余动作 1 段。
- `ExpectedFactorAt`（`BardRateModifiers`）：`(1 + critRate × (critMult − 1)) × (1 + dhRate × (dhMult − 1))`。
- `PartyFactor`：`PlanPartyProfile.Baseline.PlayerDamageFactorAt`。零威力动作返回 0。

### 2. DoT 差值（`BardExpectedGain.DotDelta` / `RefreshSlotGain`）

- 仅对状态发生变化的 DoT 槽位求和，有效跳窗左开右闭 `[生效时刻, min(到期, 目标剩余寿命))`，跳相位固定 `k × 3000 ms`（`BardRewardModel.TickPhaseMs = 0`），目标寿命未知时按完整 45s 计。
- **单跳价值**：`tickPotency × snapshotMultiplier × ExpectedFactorOf(slot)`。
- **刷新边际口径（`RefreshSlotGain`）**：
  - 存量倍率差价项乘 `elapsedFraction = (DotFullTicks − remainingTicks) / DotFullTicks`，抑制满存量过早重拍；
  - 叠加剩余存续期延长项与 GCD 机会成本（基准填充 `burst-shot` 威力 220），并在旧 DoT 即将断档（剩余不足 1–2 槽）时计入 `ExpiryCost`（`CausticDropCostPotency` / `StormDropCostPotency` / `PairDropCostPotency`）。

### 3. 灵魂之声存量（`BardExpectedGain.ResourceDelta`）

- 仅作用于清空灵魂之声的绝峰箭（前提 SV ≥ 20）：扣除消耗存量 `bank = DirectRewardOf(绝峰箭)` 按单位效率折算的池值；当 `SV ≥ 80` 且此前无 `Blast Arrow Ready` 时，加上解锁的 `DirectRewardOf(爆裂箭)`。

### 4. 战歌增量（`Valuation/BardSongValue.Delta`）

```text
Delta = Of(afterSong, after) − Of(beforeSong, before) + SwitchStockDelta(beforeSong, afterSong, before)
SwitchStockDelta = −PitchPerfectPotency(repertoire) + MuseGrantPotency(beforeSong, afterSong, repertoire)
```

- `Of(song, state)` 为当前在唱歌曲的 `剩余判定拍数 × PerTick`（灵魂之声 `5 × 7 = 35` + 歌专属收益：WM 诗心边际档位、AP 4%/层加速折算、MB 7.5s 复唱缩减，乘判定率）。
- 歌未自然到期时换歌计入清仓损失 `−PitchPerfectPotency(repertoire)`（1/2/≥3 层 = 100/220/360），与 `Decision/ResourceDependency` 偏序一致；军神切贤者/放浪神补计 `MuseGrantPotency`。

### 5. 鹰眼顶掉代价（`BardExpectedGain.ProcOverwriteCost`）

- 当自身已持有 `Hawk's Eye (3861)` 时，施放会触发鹰眼的武器技能扣除期望顶掉损失：`(DirectRewardOf(辉煌箭) − DirectRewardOf(爆发射击)) × ProcPermille / 1000`（35% 触发时约 21 威力基础差）。仅计算顶掉概率，不惩罚握着鹰眼打其他无触发 GCD。

## 爆发窗与已声明近似

- **无开窗打分**：爆发窗头开关（RS / BV / RF / Barrage）直伤为 0，由 `SchedulePlan.BurstHead` 控制；外部时间轴声明禁爆发时在候选域硬过滤。
- **已知近似**：不含信念与等级曲线；`BardMechanics.GrantRepertoire` 在估值侧不单独建九天连箭 +1 诗心；估值层不单独模拟军神加速（执行层以宿主 GCD 剩余为准）；AoE 按以目标为圆心 5 码圆覆盖数放大；DoT 跳相位固定 3000ms 整点。
