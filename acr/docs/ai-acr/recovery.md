# 死亡与复活恢复

死亡/复活状态机由 `Runtime/BardRecoveryController.cs` 实现（rotation 生命期跨帧对象），每帧在 `BardResolver.Refresh` 中调用 `UpdateDeathState` 推进；纯值辅助分布在 `BardBurstPhase.cs`、`BardDeathSnapshot.cs`、`BardRecoveryBurstHold.cs`、`BardRecoveryCoda.cs`、`BardRecoverySongGrid.cs`、`BardRecoverySongPlan.cs`。

死亡清空自身 buff、战歌与量谱（灵魂之声 / 诗心 / 尾声归零），但目标 DoT 与技能复唱继续走表。恢复控制器不直接选招，仅产出五类恢复门与只读诊断读数。

## 状态机与硬规则

```text
存活 → IsDead 上升沿（EnterDeath）
       → 用上一存活帧记录 BardDeathSnapshot 与死前爆发相位，冻结爆发窗锚点
       → 清空计划/缓存；死亡期 GCD/oGCD 两条车道均返回 NoDecision
     → IsDead 下降沿（EnterResurrection）
       → 计算歌复唱网格摆位（BardRecoverySongGrid.Solve）
       → 重算爆发补交/保持门（BardRecoveryBurstHold.ShouldHold）
       → 开启 10s 复活 DoT 门与尾声门监控
       → 当「歌在唱（或按循环推迟）且全部存活焦点双 DoT 就绪」时标记恢复完成
       → 超过 120s 恢复预算（RecoveryBudgetMs）则终止恢复计数（RecoveryGcds = -1）
```

关键边界：
1. **死前状态采样**：死亡当帧的 buff/量谱已被世界清空，相位分类必须读上一存活帧（`_lastLiveState`）；无上一帧时按 `BurstNotYet` 处理。
2. **复活 DoT 门**：复活后 `RecoveryDotGuardMs = 10_000ms` 内，仅允许补缺失或剩余 `<= DotRefreshRemainingMs (3000ms)` 的 DoT，剩余 > 3s 的已有 DoT 在约束层屏蔽。
3. **排班拦截与域过滤同源**：`BurstSwitchesHeld` 为真时，既经 `CollectHeldBurstSwitches` 从候选域剔除三件开关（`RagingStrikes` / `BattleVoice` / `RadiantFinale`，不含 `Barrage`），也在 `BardResolver` 收到 `BardScheduleArbiter.TryForce` 结果后拦截提交且不记 `NoteSubmitted`。
4. **恢复网格与歌轴余量独立**：`BardRecoverySongGrid.Solve` 固定按 `BardSongCycle.LayoutFor(cycleMs)`（`slack = 0`）计算段长。

## 死前爆发相位与补交保持门

`ClassifyBurstPhase` 将死亡时刻分为三类（`JustOpenedWindowMs = 5000ms`，`BurstSoonMs = 10000ms`）：

| 相位 | 判定条件 | 恢复行为 |
|---|---|---|
| `BurstJustOpened` | 死前存在爆发 buff，或距窗起点 `<= 5000ms` | 复活帧由 `BardRecoveryBurstHold.ShouldHold` 判定保持或补交 |
| `BurstNotYet` | 无爆发 buff，且三件爆发开关至少两件冷却 `<= 10000ms` | 当前窗开启时正常开窗 |
| `BurstPassed` | 其余情况 | 回归常规循环 |

### 窗起点锚定与 `BardRecoveryBurstHold.ShouldHold`

- **锚点优先级**：优先取时间轴声明并包含死亡时刻的 `Allowed` 爆发窗起点（`DeclaredBurstWindowStartMs`），无声明时回退 `BardSessionMemory.BurstWindowStartMs`（死亡期冻结）。
- 窗终点 `windowEndMs = windowStartMs + PartyBuffDurationMs (20s)`，释放点 `releaseAtMs = windowStartMs + 120s`。
- **保持判据**（仅 `BurstJustOpened` 生效）：
  - 若复活时刻仍在窗内（`nowMs < windowEndMs`）：`remainingMs < elapsedMs`（剩余可覆盖短于已流逝）时保持至 `releaseAtMs`，否则立即补交。
  - 若窗已结束：下一窗 `<= 5000ms` 内到来则不保持；否则仅在 `releaseAtMs - nowMs <= RecoveryBudgetMs (120s)` 时保持。

## 恢复期终章门（`Runtime/BardRecoveryCoda.cs`）

复活将尾声清零，而光明神（RF）复唱 110s、持续 30s、倍率 `m(c) = 1 + 0.02 × c`（0 层按 1 层 1.02 计）。恢复期首次观察到 RF 就绪时，`TrackCoda` 执行一次判定：

```text
overlap(now) = clamp(min(windowEndMs, now + 30000) - now, 0, 30000)
castGain(c)  = overlap(now) × 0.02 × max(1, c)
waitGain     = 30000 × 0.02 × 3 = 1800

ShouldHold ⟺ c < 3
          && nextWindowStartMs - now <= 120000
          && (c <= 0 || castGain(c) < waitGain)
```

- 按住期间经 `CollectCodaHold` 写入软禁令（来源 `BardConstraintRoleMap.RecoveryCodaHoldSource`，每帧 `ContributeMerged` 按族表 `IsOwnedSource` 清理，解除当帧即失效）。
- 释放条件：`CodaCount >= 3`、到达 `nextWindowStartMs` 或超过 120s 恢复预算。
- 诊断区分 `CodaAtRf`（首次判定帧层数）、`CodaHeldAtRf`（是否曾按住）与 `CodaAtCast`（实际放开/落地层数）。

## 歌复唱网格摆位（`Runtime/BardRecoverySongGrid.cs`）

复活帧按各歌复唱视图计算 `BardRecoverySongPlan`：

1. **维持当前歌**：若复活帧已有歌在唱且剩余 `>= AlignToleranceMs (2500ms)`，设 `KeptSong = true` 并屏蔽另外两首歌直至该歌剩 `<= 2500ms`。
2. **无合法歌**：三首均在冷却时置 `NoLegalSong = true` 并记 `SongHoleMs = earliestReadyMs - nowMs`，之后每帧重算直至有歌就绪。
3. **目标网格与首曲选择**：
   - `wmTargetMs`：从最近团辅窗头起每 120s 一格，取首个 `>= max(nowMs, wmReadyAtMs)` 的格点。
   - 枚举全部已就绪歌曲，计算沿固定循环到达放浪神的时刻 `wmAt(s)`，选 `|wmAt(s) - wmTargetMs|` 最小者；若全部偏差 > `2500ms`，回退取满足 `wmAt(s) <= wmTargetMs` 的最大者（避免 WM 漂过窗后）。
4. **推迟起唱防空档**：若第一首唱完后下一首未就绪（`gapMs > 0`），计算 `startDelayMs = nextReadyAtMs - (nowMs + SongDurationMs)`；落在 `(0, MaxStartDelayMs (60000ms)]` 内时将三首歌均屏蔽至 `resurrectedAt + startDelayMs`，使自然结束无缝衔接下一首。
5. **重锚**：当放浪神实际起唱时记录 `WmAlignErrMs = state.NowMs - wmTargetMs`；若 `|WmAlignErrMs| <= 2500ms`，经 `TryTakeCycleAnchor` 通知 `BardScheduler.AlignCycleAnchor` 将爆发锚点重锚至当帧。

## 离线验证：恢复矩阵、死亡场景族与损失归因

死亡作为被动场景输入注入，不作为策略基因。所有对照损失均以同轴无死亡孪生为基准：`lossVsTwin = twin.ObjectiveValue - death.ObjectiveValue`。

### 1. 恢复诊断矩阵（`DeathRecovery/DeathRecoveryMatrix.cs`）

```powershell
# 默认矩阵（3 boss × 8 死亡时刻 × 1/2 目标 = 48 格，--opener=3g100 固定对照臂）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --out=artifacts/reports/death-recovery

# 扩展矩阵（3 boss × 9 死亡时刻 × 3 死亡时长 × 4 长度 × 1/2 目标 = 648 格）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --matrix=extended --out=artifacts/reports/death-recovery-extended
```

- **默认轴**（`DeathRecoveryAxes.cs`）：`lindwurm` / `m1s` / `m2s`；死亡时刻 `0 / 30 / 60 / 100 / 120 / 130 / 180 / 300s`；默认死亡时长 `8s`。
- **扩展轴**：死亡时刻 `6 / 15 / 25 / 47 / 55 / 95 / 115 / 125 / 135s`；死亡时长 `8 / 15 / 25s`；长度 `120 / 175 / 300 / 390s`。
- **跳过规则**：有效长度 `< deathAtMs + deathWindowMs + 120_000ms` 的格标 `skipped`（不算失败）。
- **五条硬门**（任一格失败返回退出码 1）：
  1. `death-edge`：`DeathCount == 1 && ResurrectionCount == 1`；
  2. `recovery-incomplete`：复活后 120s 内完成恢复（`recoveryElapsedMs >= 0`）；
  3. `recovery-over-budget`：`recoveryElapsedMs <= 120_000`；
  4. `burst-held`：结束时爆发保持门已释放；
  5. `reopened-burst`：`BurstJustOpened` 相位下复活后 10s 内不得重开爆发开关（`reopenedBurst == 0`）。
- **诊断列**（不进门禁）：30s `post/baseline` 比值、`recoveryGcds`、`songDeferred`、`songHoleMs`、`wmAlignErrMs`、`dotDowntimeMs`（存活且目标可选中时至少缺一条 DoT 的累计毫秒）、`burstOverlapS`、`codaAtRf` / `codaHeld` / `codaAtCast`、`keptSongMs`、`songDelayMs`、`twin` / `lossVsTwin`（孪生失败记 `UNTESTED`）。
- 孪生按 `(boss, targets, episodeMs)` 缓存（`DeathRecoveryTwinCache`），一次运行覆尽该轴全部观察窗。

### 2. 死亡场景族（`DeathRecovery/DeathScenarioGrid.cs`）

`eval --suite=death --allow-research` 运行 16 场：3 条固定死亡轴（`death-burst` / `death-song` / `death-empty`）+ 13 格网格（含 3 个权重 `1.5` 的关键采样点 `death-kp-window-tail` / `death-kp-window-before` / `death-kp-mages-landed` 与 10 个权重 `1.0` 的网格格）。后 13 格附同轴孪生，额外输出 `lossVsTwin` 与 `loss tail score`（advisory，不改变 `aggregate objective` 或退出码）。

### 3. 损失归因（`Analysis/DeathLossCommand.cs`）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze death-loss --allow-research `
  --top=10 --verdict-margin=1 --opener=none --out=artifacts/reports/death-loss
```

在 13 格死亡网格上按 `(决策类别 × BardBurstPhase × 分支)` 聚合 `lossVsTwin` 组均值（类别：`burst-switch` / `first-song` / `dot-refresh`），输出 `report.md`、`report.json` 与控制台 top 表。此为组均值损失归因（非 rollout regret），只读且不修改任何策略默认值。
