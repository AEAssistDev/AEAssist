# 观察契约（observation v1）

`AEAssist.ACR.BardAI` 通过 `BardObservation`（`acr/src/AEAssist.ACR.BardAI/Runtime/BardObservation.cs`）将一帧 `ICombatFrame` 投影为纯值事实（`BardState` 与按动作下标索引的 `BardActionView`）。**只读帧、不保留帧引用**，同一时刻两条执行通道复用同一份缓存；字段语义由 `ObservationSchemaVersion` 标识。

## 公开成员

| 成员 | 类型 | 含义 |
|---|---|---|
| `ObservationSchemaVersion` | `const int = 1` | 观察层字段语义版本（仅语义变更时递增） |
| `State` | `BardState` | 本帧状态事实（量谱、DoT、buff、proc、威胁、时间轴目标、窗口） |
| `View(action)` | `ref readonly BardActionView` | 指定 `BardAction` 的可用性、冷却余量、充能数、最大充能与射程 |
| `Timeline` | `BardTimeline` | 目标表来源，需在 `Refresh` 前由策略投影（默认 `BardTimeline.Empty`） |
| `PartyWindowStartMs` | `long` | 120s 周期内队友支援窗口起点（毫秒，默认 `5_000`，钳位至 `[0, MaxPartyWindowStartMs]`） |
| `PendingActions` | `int` | 执行历史中尚未终态结算的 `Submitted` 尝试数（按 `AttemptId` 折叠去重） |
| `PendingUnknown` | `bool` | `ExecutionHistory.CutoffMs > 0` 时为真，表示 `PendingActions` 仅是下界 |
| `FreshnessMs` | `long` | 距上一帧的 `SampledAtMs` 间隔（毫秒）；首帧或时间倒退时为 `0` |
| `State.PartyBuffActive` | `bool` | 周期支援窗相位与真实观察到的队友团辅（`RaidBuffQuery.ActiveRemainingMs(..., excludePlayerSource: true) > 0`）的并集 |
| `State.NextPartyBuffMs` | `long` | 距下一次进入支援窗的毫秒数；`PartyBuffActive` 为真时恒为 `0` |

## 不变量

1. **同刻幂等**：`Refresh` 遇到相同 `Header.SampledAtMs` 直接返回，不重建 `State`、不更新 `FreshnessMs`。
2. **单一帧时基**：不读取墙钟。`FreshnessMs` 是相邻两帧 `SampledAtMs` 之差；帧时间倒退时自动重锚 `_firstSeenMs` 并清空战斗边沿状态。
3. **在途计数折叠**：`PendingActions` 按 `AttemptId` 排除已出现非 `Submitted` 终态的记录，且同一 `AttemptId` 的多条 `Submitted` 只计一次；截断时以 `PendingUnknown = true` 显式标注。
4. **重置清空**：`Reset()` 将 `PendingActions=0`、`PendingUnknown=false`、`FreshnessMs=0`、清空 `_state` / `_views` / HP 样本与锚定时间戳。`ResumeAt(fightElapsedMs, nowMs)` 仅用于离线分叉续跑重锚。
5. **不扩展 `CombatFrame` ABI**：全部观察事实均由既有 `ICombatFrame` 字段投影。
6. **支援窗相位常量同源**：`PartyBuffCycleMs`（`120_000`）、`DefaultPartyBuffStartMs`（`5_000`）、`PartyBuffDurationMs`（`20_000`）与 `SimulatedPartySpec.Default` 对齐；`PartyWindowStartMs` 为实例状态，避免多世界并行互相污染。
7. **控制判据唯一**：爆发关闭状态由 `BardControl.BurstBlocked`（`acr/src/AEAssist.ACR.BardAI/Runtime/BardControl.cs:47`）统一表达；机制 profile 哈希由轨迹层（`trajectory-v1.md`）记录，不在观察层承载。

## 目标表与时间轴

- 观察层维护 `CurrentTarget`、`FocusTargetA`、`FocusTargetB`、`FocusTargetCount` 及 `HostileCount`（目标附近 6 yalms 敌对数）。每个 `BardTarget` 含 `ObjectId`、`DataId`、角色、存活区间、HP%、可选中状态与剩余可选中时长、DoT 黑名单、预计寿命及两条 DoT 余量。
- 目标寿命由 `TargetLifeEstimator` 结合时间轴 `despawnMs` 与 10 秒/4 秒双窗口 HP 采样保守外推；DoT 黑名单为硬屏蔽。
- `BardState.TimelineElapsedMs` 以战斗开始为 `t = 0`（优先取 `Encounter.CombatElapsedMs`，否则以进战斗边沿重锚），与观察层 `ElapsedMs` 分离。
- 跨帧 DoT 快照倍率通过 `SetDotSnapshotMultipliers(caustic, storm)` 注入当前帧。

## 覆盖测试

- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/DecisionObservationTests.cs`
- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/BardObservationContractTests.cs`
- `test/AEAssist4.CombatRoutine.Tests/Scheduling/PauseLinearizationTests.cs`
