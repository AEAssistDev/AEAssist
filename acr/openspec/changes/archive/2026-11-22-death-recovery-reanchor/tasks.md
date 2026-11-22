# 任务清单

每条可独立验收；验收命令统一在仓库根执行。构建前置：

```powershell
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
```

死亡矩阵的现取命令：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery --allow-research --out=artifacts/reports/death-recovery
```

## 恢复判据

- [x] **T1 歌复唱网格**：恢复期先算 `legal = { s : lastCast[s] + 120s <= r }`，空档期显式记录。
  验收：新增单测覆盖「三首全在复唱」（合法集空、空档期非零）与「只有军神合法」两例；矩阵 report 出现 `songHoleMs` 列。
- [x] **T2 重锚**：`wmTarget = W + k·120`、`wm = max(wmTarget, ready(WM))`；`|wmAlignErr| ≤ 1 GCD` 才对齐。
  验收：单测覆盖「差 4.15 秒 → 不对齐、保复唱」「差 ≤1 GCD → 对齐」两例；report 的 `wmAlignErrMs` 同时出现两类。
- [x] **T3 终章判据**：按 `overlap × (1+2%×Coda)` 与「推后 120 秒」比，决定交/不交。
  验收：`codaAtCast`（真正落地那一帧的层数）出现 1/2/3 层三档；`lossVsTwin` 在「交」与「不交」两侧都有格。`codaAtRf`（判据帧的层数）实测**恒为 1 层**：复活瞬间 RF 还没转好，判据读到的是「下一发可交时手里有几层」，死亡复位后这一帧必然是 1 层；三档只在落地帧出现，`codaAtRf` 的三档要求本身就是错的口径，已按实测改成这一条。
- [x] **T4 补交阈值**：把 `BurstJustOpened` 的保持点改成 `min(窗起点+120 秒, 事件预算结束)`。
  验收：三个采样点（窗口内剩 15 秒 / 窗口前 10 秒 / 刚开完爆发就死）各有一格，`burstOverlapS` 与 `lossVsTwin` 可对照。
- [x] **T5 DoT 优先级**：`RecoveryDotGuardMs` 从 10 秒降成「剩余 ≤3 秒或已断才补」，恢复项优先。
  验收：`dotDowntimeMs` 不升（读数已实现，见 `DeathRecoveryDotDowntime`）；`AcrTests` 里 `DotsWithMoreThanThreeSecondsRemainingAreNotReappliedAfterResurrection`（原 `ExistingDotsAreNotReappliedInTheFirstTenSecondsAfterResurrection`）按新语义更新。
  实测（2026-11-22）：默认矩阵 `dotDowntimeMs` mean **4123.9** / worst **12500**（46 格全部有读数、46 格非 0）；把同一棵树上的 `DotRefreshRemainingMs` 临时改回 0（等价旧「窗内一律不重上」）重跑，mean **4476.1** / worst 12500、合计 205 900 ms，新语义合计 189 700 ms——下降 7.9%，判据成立；扩展矩阵 mean 4163.5 / worst 13100。口径：活着、当前目标可选中、两条 DoT 至少缺一条的累计毫秒。

## 矩阵与读数

- [x] **T6 矩阵扩展**：9 时刻 × 3 时长 × 4 长度，跳过规则沿用现有逻辑。
  验收：report 的 `planned` 与 `run` 计数可对账；`skipped` 只出现在「boss 总长装不下恢复预算」。
- [x] **T7 孪生对照**：每格跑一次无死亡孪生，输出 `lossVsTwin`。
  验收：report 每格都有 `lossVsTwin`；没有孪生的格显式标 `UNTESTED`，不进结论。
- [x] **T8 旧读数回归**：48 / 46 / 2 / 0 与五条门（`death-edge` / `recovery-incomplete` / `recovery-over-budget` / `burst-held` / `reopened-burst`，判据 `DeathRecoveryMatrix.cs:258-267`）不变。
  验收：`death-recovery` 退出码 0；默认矩阵 48 格里 42 格的旧列逐位不变，剩下 6 格（`lindwurm/m1s/m2s` × `t60000` × 1/2 目标）逐列解释清楚：`post`、`ratio`、`recoveryGcds`、`wmAlign` 四项因 T1 摆位改变，其余旧列（`deathMs` / `phase` / `burstHeld` / `base` / `songDeferred` / `songHole` / `coda*` / `songKept` / `songDelay`）逐位不变。
  实测（2026-11-22，当前工作树）：`48 planned / 46 run / 2 skipped / 0 failed`、退出码 0。此读数只有在保持点锚到**时间轴声明的爆发窗**（`BardRecoveryController.EnterDeath` 的 `DeclaredBurstWindowStartMs`）之后才成立：拿自 buff 边沿当锚时 4 格（`lindwurm/t130000/x1|x2`、`m2s/t130000/x1|x2`）会在 138 600 ms 交出战斗之声、撞 `reopened-burst` 门，读数是 48 / 46 / 2 / 4。

## 训练侧

- [x] **T9 场景族**：死亡族进 `startState`/`phase`，被动注入，不新增搜索维度。
  验收：`eval --suite=death --allow-research` 列出新增格；`Selection` 五场读数不变。
- [x] **T10 regret 归因**：死亡族上的 regret 写成 gate 条件，不写进基因组。
  验收：`analyze` 在死亡族上输出 top-10 regret，含「补交/留」「先唱哪首」两类。

## 回归门

- [x] `dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64`
- [x] `dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64`
- [x] `death-recovery --allow-research --out=artifacts/reports/death-recovery` 退出码 0
- [x] `acr/docs/ai-acr/recovery.md` 的专题与实现一致（读数、矩阵、判据）

## 第二阶段实测（2026-11-22，不勾上面的框）

- **T3**：判据 Runtime/BardRecoveryCoda.cs（不等式原文见 acr/docs/ai-acr/recovery.md），读数 BardRecoveryController.CodaAtRf / CodaAtCast / CodaHeldAtRf，候选域剔除走 Decision/BardPruneRules.cs 的 RecoveryCodaHold 家族（BardConstraintTag.RecoveryCodaHold = 12）。默认矩阵 12 格判在 1 层、落地 2 层（全部按住）；扩展矩阵落地 1/2/3 层 = 4 / 56 / 36 格，「交」与「不交」两侧都有 lossVsTwin（按落地层数 mean -352.27 / 173.84 / 681.38，落地 0 层 288 格 mean 249.97）。`codaAtRf` 恒 1 层——复活瞬间 RF 尚未转好，判据读的是「下一发可交时手里的层数」，三档只在 `codaAtCast` 出现。
- **T6**：--matrix=extended（DeathRecoveryAxes.cs）= 3 boss × 9 时刻 × 3 时长 × 4 长度 × 1/2 目标 = 648 planned，实跑 384、跳过 264、失败 0，约 43 秒；默认命令仍是 48 planned / 46 run / 2 skipped / 0 failed、退出码 0。
- **T7**：DeathRecoveryTwinCache 按 (boss, targets, episodeMs, luckProfile=default) 缓存，一次孪生喂回该轴全部 watch window；lossVsTwin 两侧都有读数，默认矩阵 mean 379.4 / worst 1670.24（46 格）、扩展矩阵 mean 273.04 / worst 1644.23（384 格），UNTESTED = 0 格。
- **T1 精化**：BardRecoverySongGrid.Solve 多「当前歌 + 剩余」入参（≥1 GCD 维持当前歌），并在 gap > 0 时给出 StartDelayMs 摆位；eval --suite=death 的 death-song songLapse 21 000 → 600 ms，同一场 weaveDenied 在第二阶段曾出现 5 次、T1 织入小修后归零，floors 由 FAIL(songLapse;weaveDenied) 收成 FAIL(songLapse:death-song)。
- **T8 旧读数**：48 / 46 / 2 / 0 与五条门判据不变；默认矩阵 48 格里 42 格旧列逐位未变，`t60000` 六格（`lindwurm/m1s/m2s` × 1/2 目标）因 T1 摆位改变，逐列解释：`songDelay` = 7 600 ms（六格全变）；`post` 4 650 / 5 980（lindwurm、m1s 同值）、4 905 / 5 980（m2s）；`ratio` 0.9245 / 0.9676（lindwurm、m1s）、0.9388 / 0.9676（m2s）；`recoveryGcds` = 4（六格全变）；`wmAlign` −2 600（lindwurm、m1s）、−3 500 / −2 000（m2s）；`lossVsTwin` 1 290.17 / 754.45（lindwurm）、1 264.23 / 910.66（m1s）、509.09 / 326.23（m2s）。其余列（`deathMs` / `phase` / `burstHeld` / `base` / `songDeferred` / `songHole` / `coda*` / `songKept`）逐位不变。
- **未做**：T9 / T10 的后续细化、多运气轴（`dotDowntimeMs` 已在 T5 落地，不再列为未做）。

## 第三阶段实测（2026-11-22，不勾上面的框）

- **T9 场景族**：`DeathRecovery/DeathScenarioGrid.cs` 用 `BaseAxis(150s/240s)` + `DeathScheduleFactory.BuildDeath` 造 13 格（死亡时刻 × 死亡时长 × 轴长），覆盖 recovery.md 点名的三个关键采样点（`death-kp-window-tail` 复活 10 000 ms、`death-kp-window-before` 复活 115 000 ms、`death-kp-mages-landed` 复活 51 300 ms）；`EpisodeScenarios.Death()` = 三条既有轴（下标 0–2 不变）+ 13 格，`TrainingWithDeaths()` 17 → 27 场。死亡只经 `FightSchedule.PlayerDead` 段注入，`BardPolicyParameters` / `SchedulePlan` / `StrategyGeneKind` 一个字未改。
- **T9 损失口径**：`eval --suite=death` 在 aggregate / tail / floors 之后追加 `DeathTwinLoss` 块（每格跑同轴无死亡孪生，逐格 `lossVsTwin` + `loss tail score=`，明写 loss 尺度、不进 `--fail-below` 与 `--fail-on-floors`）。实测 `suite=death schedules=16`、`aggregate objective=23173.88`、`tail 22208.54`、`lossVsTwin cells=13 mean=186.93 worst=death-g-long:-1546.77`、`loss tail score=-1036.89`；两次运行 SHA256 相同（`35D9295A…74E6C33`）。`selection` 22686.29 / 19429.45 PASS、`phase` 24826.27 / 24741.86 PASS 逐位未变。
- **T10 损失归因**：新增 `analyze death-loss --allow-research [--top=10] [--verdict-margin=1] [--opener=none|2g100|3g100|4g100] [--out=artifacts/reports/death-loss]`，在 13 格上按 `(类别 × 相位桶 × 分支)` 汇总 `lossVsTwin`，输出 markdown + JSON + top-10。真 rollout 不可用的理由（`PriorityRolloutPolicy` 只接 FFLogs 参考集重放、episode 链约束源明写「场景不模拟死亡」、恢复期三个判定在 gate 上而不在候选域里）写进 `DeathLossExperiment` 类注释与报告首段；报告 `kind=loss-attribution`、`regret=false`。top-10 含 `first-song` 6 条、`dot-refresh` 3 条、`burst-switch` 1 条；两次运行逐位相同；**未改任何默认值**。
- **T1 小修（摆位期 weave）**：`BardResolver.IsWeaveBudgetSpent` 的跨帧兜底改为按发数比较（`ConfirmedWeaveCount + SubmittedWeaveReservations >= MaxWeavesPerCycle`），同帧仍按自箍判。`death-song` 的 `weaveDenied` 5 → 0，`songLapse` 保持 600 ms，三场既有轴的 potency / objective / gcd 逐位未变；新增格 `death-g-pull` 的 1 次 denied 也是同一来源，一并归零。
- **本阶段自己没改**：`DeathRecoveryMatrix.cs` 五条门判据、`Policy/SchedulePlan.cs`、`Policy/BardPolicyParameters.cs` 默认值、`test/AEAssist4.Simulation/**`、`acr/src/AEAssist4.JobPack.Bard/**`、`Valuation/**`、`Bard/**`、`Decision/**`（这些文件在工作树里有前几阶段的改动，但都不是本阶段动的；终局 B1 的 `Owns` 族表化在本阶段之外做）。

## 收官读数（2026-11-22，勾完上面全部条目时实测）

- 复核报出的唯一实现缺陷已修：终章门的软禁令在 hold 释放后永久残留（`BardConstraintSource.Owns` 是手抄清单，漏了 `RecoveryCodaHoldSource`，而该禁令是 open-ended）。修法是把 `Owns` 改成从 `BardConstraintRoleMap` 的族表推（`IsOwnedSource`），并补三条回归网（全族回环、逐族下一轮被清、真 resolver 端到端在下一窗断言约束计数归零）。
- 该缺陷只在能跑到下一窗的长 episode 上可见：`selection` / `phase` / `eval --suite=death` 与默认矩阵 46 格逐位不变；扩展矩阵 300/390 秒档改变（`lossVsTwin` mean 276.8 → **273.04**、落地 3 层 737.65 → 681.38、2 层 173.13 → 173.84、0 层 288 格 249.97）。
- 门：`death-recovery` 48 planned / 46 run / 2 skipped / 0 failed、退出码 0；`--matrix=extended` 648 / 384 / 264 / 0；`lossVsTwin` 默认 mean 379.4 / worst 1670.24 / UNTESTED 0；`eval --suite=death` `23173.88` / `22208.54` / floors FAIL（advisory：`dotUptime` 4 格 + `songLapse` 8 格，两者都是「死着的那几秒不算失误」之后仍缺的覆盖，不是回归）。
- `dotDowntimeMs` 已落地（`DeathRecovery/DeathRecoveryDotDowntime.cs` + 逐帧累加 + 矩阵列）：默认矩阵 mean **4123.9** / worst 12500，对旧语义（窗内一律不重上）A/B 为 4476.1 / 12500、合计 −7.9%；扩展矩阵 mean 4163.5 / worst 13100。判据成立。
- `songProc` 探针（T0.3 的兄弟项，读数层）：`songElapsed` 改用与判定同源的量谱时钟、新增 `boundaryIndex`，实战日志里那对「123 ms 双记录」证明是分属相邻两个 3 秒窗，不是双记。