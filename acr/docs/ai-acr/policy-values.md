# 策略面：排班项与执行容差

生产策略数据仅由两处构成：`acr/src/AEAssist.ACR.BardAI/Policy/SchedulePlan.cs`（排班项）与 `BardPolicyParameters.cs`（执行面容差），默认值经 `BardPolicyOptions.Schedule` / `.Parameters` 注入，由 `BardScheduler` / `BardScheduleArbiter` 只读消费。

- `Decision/PitchPerfectHoldRule.cs` 为默认生效、无开关的职业机制（按档位曲线、`MaxRepertoireFor`、`SongProcIntervalMs`、目标可打判定），不属策略数据，不进入指纹。
- 用户设置项（`burst` / `dot` / `opener` / `iron_jaws_safety`）、估值常数（`FillerGcdPotency = 220`、`RefreshDeadlineMs = 3000`）与药水判定（`BardPotionRule`）均不在策略数据面内。

## `SchedulePlan.Default` 排班项

| 项 | 默认值 | 含义与生效条件 | 推导依据 | 变动影响面 |
|---|---|---|---|---|
| `SongAxis[0]` | `3559`（放浪神），`CutLeadMs = 2000` | 第 1 首，唱 43s 切出 | `GeneratedFacts.SongDurationMs = 45000`，`BardSongCycle.LeadMs = 2000`；有效切点 `2000 + 800 = 2800ms` 覆盖末次 3s 诗心判定 | 诗心判定次数、`pitch-perfect` 次数、`own-buff-align-share` |
| `SongAxis[1]` | `114`（贤者），`CutLeadMs = 2000` | 第 2 首，唱 43s 切出 | 同上 | 同上 |
| `SongAxis[2]` | `116`（军神），`CutLeadMs = 11000` | 第 3 首，唱 34s 切出 | 由 `SchedulePlan.SongAxisFor(DefaultCycleSlackMs)` 经 `BardSongCycle.CutLeadMs` 推导：`45000 − (120000 + slack − 86000) = 11000 − slack` | `abc-uptime`、加速段长度、`SongCycleSlackMs`、歌轴相位 |
| 歌轴周期与余量 | `DefaultCycleSlackMs = 0`（允许 `[0, 5000]`），合计 120s | 切歌按绝对网格 `锚点 + 本首偏移` 推进，晚到一格只压缩本段，不累积相位漂移；超时 > `SongGridResyncMs (5000ms)` 重对齐 | `BardSongCycle.CycleMs = 120000`；余量全落在军神段，同时为切歌让位给 PP 的每圈预算上界（`SongCutDeferCostMs = 600ms`，余量 0 时自动关闭让位） | 改变三段长度、让位预算与 `ScheduleFingerprint`；不影响 120s 爆发网格 |
| `BurstHead[0]` | `101`（猛者），`GcdOffset = 0`，`WeaveSlot = 0` | 锚点当拍第 1 织入格 | `DueAt = 锚点 + (Offset + defer) × 2500 + WeaveSlot × 600`；时间轴声明爆发窗时锚点取窗头，否则取 `开打第一拍 + max(0, PartyWindowStartMs − 2500) + k × 120000` | `first-use-offset`、`own-buff-align-share` |
| `BurstHead[1]` | `118`（战斗之声），`GcdOffset = 1`，`WeaveSlot = 0` | 锚点后第 2 拍第 1 格 | 同偏移同槽按表序先于光明神交出；两件团辅不与猛者争抢首拍 | `burst-overlap-gcds`、`party-align-share` |
| `BurstHead[2]` | `25785`（光明神），`GcdOffset = 1`，`WeaveSlot = 0` | 锚点后第 2 拍第 2 格（与战斗之声同拍） | 有时间轴窗时受保序门约束：猛者未交出前不先交光明神（`IsRadiantFinaleGatedByRagingStrikes`），防止返场余音落出猛者窗 | `own-buff-align-share`、`burst-overlap-gcds` |
| `BurstHead[3]` | `107`（纷乱箭），`GcdOffset = 3`，`WeaveSlot = 0` | 锚点后第 4 拍 | 0 威力强化技，为窗头三件团辅让出前两拍织入槽 | `burst-window-actions`、`refulgent-proc-waste` |
| `BurstHead` 备用槽 | `GcdOffsetWhenHeadUnweavable = null` | 窗头不可织入时（有时间轴窗且 `WeaveSlotsAvailable <= 0`）整体退 1 槽（`_burstHeadDefer = 1`），可选配置退让前备用偏移 | 排班能力字段，默认不启用（`null`） | 窗头对齐时机 |
| `ApexHold` | `16496`（绝峰箭），`RagingRemainingAtLeastMs = 8000`，`RagingCooldownBelowMs = 12000` | 猛者剩余 ≥ 8s 或猛者冷却 < 12s 时暂缓绝峰箭，使「绝峰 + 爆裂」两发（5s）压入猛者窗；备用阈值默认 `null` | 对称时间带（`8000 + 12000 = 20000ms` 猛者窗长），跨 GCD 速度与歌相位稳定 | `own-buff-align-share`、`burst-window-actions`、灵魂之声溢出风险 |
| `BurstHeadHold` | `[3560]`（伶牙俐齿） | 本圈存在爆发窗且 `BurstHead` 未交齐前扣留伶牙俐齿，避免在团辅落地前锁定低倍率 DoT 快照 | `BardSafetyPolicy` 命中强制续期时自动豁免（`BardPruneRules` 放行并计 `LastPruneExemptions`） | DoT 快照倍率分布、`dotUptime` |
| `WindowTailDot` | `null`（关闭） | 可选 `WindowTailDotStep(ActionId, TailLeadMs, RefreshWithinMs)`：猛者剩余 ∈ `(0, TailLeadMs]` 且任一目标 DoT 剩余 ≤ `RefreshWithinMs` 时于 GCD 车道强制交出 | 仅在非 `null` 时生效并写入指纹条件行 | DoT 窗尾快照覆盖 |

## `BardPolicyParameters.Default` 执行面容差

`SchedulePlan` 描述「何时交何动作」，`BardPolicyParameters` 描述「织入提前量与不可交时的重试/搁置窗口」。两者分离使策略变动与执行容差变动在归因中正交。

| 标量 | 默认值 | 含义 | 约束与影响 |
|---|---|---|---|
| `SongCutWeaveLeadMs` | `800` | 切歌提前织入余量（ms），抵消宿主提交延迟 | 仅影响触发判定（`NowMs + lead >= gridTargetMs`），推进网格锚点仍用未平移的 `gridTargetMs`；过小易推至下一 GCD 边界造成断歌 |
| `BurstStepSkipGraceMs` | `5000` | 爆发排班项到期不合法时的最大搁置时长（ms，= 2 GCD） | 复唱差 ≤ 5s 时实际搁置钳位在 `[WeaveLockBudgetMs (600), BurstStepSkipGraceMs]`，允许同 GCD 第二格补交；无充能件在 `TryDueBurst` 中静默让位不占格 |
| `SongCutRetryMs` | `1000` | 切歌被判非法（如复唱未就绪）时的重问间隔（ms） | 须为正且短于单 GCD；`0` 会反复触发按段计数并越过 `noteSkipped` 地板，过大则放大歌轴相位漂移 |

## 指纹与可追溯性

离线报告携带两份 SHA-256（小写十六进制）指纹：

1. **`ScheduleFingerprint.Of(plan, parameters)`**（`Policy/ScheduleFingerprint.cs`）：覆盖 `SchedulePlan` 与 `BardPolicyParameters` 全部可调面，规范文本以 `schedule-v2\n` 开头，不变文化格式，每项一行：
   - 固定输出：`song <id> <cutLeadMs>`、`burst <id> <offset> <fallback|->[ weave <slot>]`、`apex <id> <rem> <cd> <remFallback|-> <cdFallback|->`、`song-cut-weave-lead`、`burst-step-skip-grace`、`song-cut-retry`、`head-hold <id>`。
   - 条件输出：`WeaveSlot == 0` 时不附加 ` weave <slot>`；`WindowTailDot == null` 时不输出 `window-tail-dot` 行。
   - 当前出厂指纹 `ScheduleFingerprint.ProductionDefault` = `3e0ddf32fcf9602ff7c7419dea6da950b66ceaee28872bdc21e9a4153951e606`（由 `ScheduleFingerprintTests` 校验）。
2. **`ProfileFingerprint.Of(SimulatedPartySpec)`**（`test/AEAssist4.Simulation/ProfileFingerprint.cs`）：覆盖队伍剖面九字段（`profile-v1`）。

指纹不包含动作表与估值算术（分别由 `formulaHash` 与包版本覆盖）。报告落点：
- `eval scenario`：报告 JSON 顶层含 `ScheduleHash` / `ProfileHash` / 容差字段，控制台打印 `scenario policy scheduleHash=… profileHash=…`。
- `eval kpi`：JSON 顶层 `policy` 块与控制台 `kpi policy scheduleHash=… profileHash=…`。
- 两份读数不一致时，先比对 `ScheduleFingerprint.CanonicalText` 与 `ProfileFingerprint.CanonicalText` 的行差。
