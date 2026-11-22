# 指标统一为「带增伤的总威力」，并让起手只声明团辅落点

## 为什么

当前训练判据 `ObjectiveValue = TotalPotency / ActiveMs × 120_000` 读的是**不含任何增伤**的原始威力（`acr/tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs:173-185`，`Benchmark/FflogsReplay.cs:10` 写明「不含增伤/暴击/信念」）。而诗人在真机上的收益几乎全部来自乘区：

- 爆发药 1.10（30 秒）、猛者 1.15（20 秒）、光明神 `1+2%×尾声`（1.02–1.06）、三首战歌的 1–3%；
- 队伍支援窗 1.15（`[5s,25s)`，`test/AEAssist4.Simulation/SimulatedPartySpec.cs:77-86`）；
- DoT 在施加瞬间锁进快照的倍率（`SimulatedCombatWorld.Damage.cs:143-154`）。

后果不是「评分偏低」，而是**这套判据对乘区完全失明**：`eval --suite=phase` 里 `phase-2415`、`party-2000`、`party+2000` 三场目标值完全相同（24880），只有 `expected`/`damage`/`dotSnapshot` 变。于是「药在 2 GCD 内 / 30 秒后」「猛者在窗内 / 窗外」「DoT 快照 1.15 / 1.00」在训练里是同一个数。上一轮三项否证（窗头槽位、窗尾 DoT、PP 持层）全部建立在这个失明判据上，结论不可信。

同时，实机日志 `Log-2026112212.log` 显示两个结构性错位：

1. 猛者固定落在 1.55 秒（排班轴 `Raging@0` + 歌轴锚点 = 放浪神落地那一 GCD），而队伍窗从 5 秒开始 ⇒ 稳定浪费 3.45 秒；
2. 歌轴在 `remain ≤ 2800ms` 就提前切（`BardSongCycle` 段长 43 秒 + `CutLeadMs=2000` + `SongCutWeaveLeadMs=800`），切歌由 `BardScheduleArbiter.TryForce` **强交**、不走候选估值，于是切歌时手里的诗心层数（PP 库存）被直接丢弃（日志 42.93 秒 rep 0→1，44.10 秒切歌，44.17 秒 rep=0）。

## 变更内容

### P1 指标统一（承重）

- 世界新增**唯一**输出量 `TotalWeightedPotency`：每段直伤、每跳 DoT 都按结算那一刻的增伤倍率折算（直伤取 `DamageMultiplierFor`，DoT 取其快照），**不含**信念、暴击/直击、DoT 速度。
- `EpisodeResult.ObjectiveValue` 改用它；`AdjustedPotency` 删除，`DamageDealt`/`ExpectedDamage` 降为内部账（只服务保真门与测试），报告主行只剩一个判据。
- **研究侧同货币**：`Analysis/PriorityModel` 的期望伤害、`PriorityFidelity` 的比对口径、`ScenarioReading`、regret ledger、gene-miner、配对报告全部换成加权威力，避免又变回两套尺子。

### P2 切歌前兑现 PP（独立）

- 强交歌切前插一道依赖序：`repertoire ≥ 1` 且 PP 可用且本槽有空 → 本槽先交 PP、歌切留到下一槽；上限 1 个织入槽，不得越过复唱边界。这是纯损失修复，不改估值。

### P3 第一圈相位：队伍窗随起手、团辅只声明落点

- 队伍支援窗与队友爆发窗的起点 = 起手 GCD 数 `N × 2500ms`（2g→5.0、3g→7.5、4g→10.0），长度不变；策略侧两份硬编码 5000（`BardObservation.PartyBuffStartMs`、`PlanPartyProfile.BaselineSupportStartMs`）改为同源参数。
- 起手不再是一条手写动作序列，只声明「第 `N-1`、`N` 两个 GCD 的 4 个织入槽把团辅都交掉」（`MaxWeavesPerCycle = 2`）；交谁、谁先、落哪一拍由候选估值决定，锚点从「歌轴起点」改成「开打第一拍」。

### P4 窗尾刷 DoT 改成快照收益判据

- 记录每条 DoT 施加/刷新时的快照倍率（策略侧已可读 `PlanDotSnapshot.DamageMultiplierMilli`）。
- 判据：`新倍率 × 45 秒跳数` 是否高于 `旧倍率 × 剩余跳数`；有收益才刷，没有就不刷。不再按固定「窗尾强制刷一次」。

## Non-goals

- 不改伤害公式本身（不引入攻击力/武器伤害绝对值），不把暴击/直击从确定性累加器改成随机。
- 不重做队伍模型（仍是「3 倍 DPS + 固定倍率窗」的抽象），不逐职业/逐副本改相位；队伍账不进指标。
- 不引入神经网络、权重文件或在线搜索；搜索面仍是排班项与容差。
- 不为「让旧读数继续成立」保留双判据：旧基线（selection 22686.29、phase 24826.27、trace SHA `0DF45E6E…492B12`、priority-model `D84014FE…60CC5`）**全部作废并重新出**。
- 不改死亡恢复的行为面（`death-recovery-reanchor` 已收官），只跟随指标重读。

## 影响

- 所有历史读数失效：`acr/docs/ai-acr/*.md`、`negative-results.md` 的三项否证判决、`policy-values.md` 的选优集/参考集数字、训练器回归基线。
- 上一轮三项否证（T4.2 窗头槽位、T4.3 窗尾 DoT、T4.4 PP 持层）必须在 P1 之后重判；判决可以翻转。
- 生产侧行为改变：P2 改切歌路径，P3 改队伍窗相位与团辅落地方式，P4 改 DoT 刷新判据。四者都必须在实机日志上复核。
