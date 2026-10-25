# 2026-10-26 — BardAI 结构与遗留项收敛（已归档）

> 归档（非现行）：保留决策与执行记录，不作为当前依据。S1–S8 全部完成；现行参考见
> [docs/ai-acr/](../../ai-acr/README.md)、[negative-results.md](../../ai-acr/negative-results.md) 与 `openspec/specs/`。

> 状态：**S1–S8 全部执行完毕**（2026-10-25/26；S7 的结论是"不采纳、保持先验"），§7 是执行记录与读数。
> 本文件记录"计划承诺的结构"与代码的差异、对应切片与门，不重复 2026-10-25 计划的推理与读数——
> 那些仍是 [归档记录](2026-10-25-bard-ai-refactor-and-learning.md) 的职责。

> 回答什么问题 / 读者 / 不回答什么：回答"计划里承诺的目录、类型、删除项现在到哪一步了，接下来按什么顺序补"；
> 读者是接手 BardAI 的人；不回答行为契约（`openspec/specs/`）、估值公式（[valuation.md](../../ai-acr/valuation.md)）、
> 发布门禁（`docs/combat-routine-release-baseline.md`）。

## 0. 一页结论

审计（§1）在 `50a6d87` 上做了 6 条判断；S1–S5 之后的状态：

1. ~~**结构差异是 §3.1 那一刀没执行**~~ → **已执行（S5）**：`Ai/` 43 个文件分到 `Runtime/` 16、
   `Decision/` 4、`Search/` 5、`Valuation/` 13、`Diagnostics/` 4，`Ai/` 下没有直属 `.cs`
   （S3b 删掉 `BardTerminalValue` 后是 42；S6a 新增 `BardPolicyOptions` 后 `Runtime/` 17、`Ai/` 43）。
2. ~~**五个目标类型从未创建**~~ → **已定性**：`BardScorer` / `BardFrameFacts` / `BardWindowScheduler` /
   `BardSongValue` / `BardWindowValue` / `IBardDiagnostics` **决定不建**，理由逐条在 §1.2。
3. ~~**"A/B 臂只进 `Experimental/`"只执行了一半**~~ → **已收口（S2/S3/S3b）**：`BardPlanInput` 移入
   `Experimental/`，`TerminalResourceValue` 家族删除，`Greedy` 臂与 `BardTerminalValue` 整条臂删除
   （Release DLL 搜不到 `BardLookaheadMode` / `SelectByObjectiveDamage` / `BardTerminalValue`）。
4. ~~**§3.4 的"删"清单有 5 项没做**~~ → **已完成（S2/S3/S3b）**：资源终端值家族、`BardPlanInput`、
   6 个无引用成员、`Greedy` 臂、`BardTerminalValue` 全部处理（V 的复评读数：−3.01 %，见 §7）。
5. **T0（训练器最小整理）已完成**：`BardPolicyOptions` + `BardPolicy.Create`（S6a，`new BardPolicy` 全仓
   0 处）、`eval --fail-below` + 训练日志 CSV 序列化（S6b）、`Program.cs` 按命令域拆进 `Commands/`
   （S6c：1 871 → 283 非空行，10 个文件各 ≤400）。`openspec` capability 已补（S8）；真训练已跑（S7），
   结论是**不采纳**（训练族 +0.22 % / 尺子 −0.1 % / 留出轴 −0.9 %）。
6. **执行记录表自相矛盾** → **已修**（旧计划归档时改正）。
7. 结构门全绿且余量变大：最大文件 **775 / ≤800**、`BardPolicy` **323 / ≤400**、注释 **32.74 % / ≤35 %**、
   包内非空 **7 355 / ≤7 500**；b5 等价 18+1 逐位一致。

---

## 1. 审计：计划承诺 vs 当前代码

口径：`2026-10-25` 计划的 §3.1 / §3.4 / §3.7；代码读数取审计基线 `50a6d87`（本机实测）。
**§1.1–§1.8 是当时的审计记录**；被 S2–S5 处理掉的项已在对应小节标注现状。

### 1.1 目标树 vs 实际树

| 计划 §3.1 | 实际 | 差距 |
|---|---|---|
| `Ai/Runtime/`（编排 / 一帧事实 / 跨帧 / 恢复 / 开窗调度） | 平铺 `Ai/` | 无子目录 |
| `Ai/Decision/`（候选判据 / 双焦点 / 安全层 / 评分器） | 平铺 `Ai/` | 无子目录；评分器未建 |
| `Ai/Search/`（束搜索 / rollout / oGCD 承诺） | 平铺 `Ai/` | 无子目录 |
| `Ai/Valuation/`（职业数据 / 伤害 / DoT / 歌 / 窗 / 参数集） | 平铺 `Ai/` | 无子目录 |
| `Ai/Diagnostics/`（空对象实现 + 训练器实现） | 平铺 `Ai/` | 无子目录；只有接缝没有空对象 |
| `Experimental/` | `Experimental/`（5 文件 / 370 非空行） | 已落地，但覆盖面不全（§1.4） |

规模现状（**S6a 之后**，不含 `obj/`）：**发布包 47 个 `.cs`**（`Ai/` 43 + 包根 4）、**非空 7 355**、
注释 **2 408（32.74 %）**、最大文件 `BardRollout` **775**、`BardPolicy` **323**；`Experimental/` 另有 6 个
文件 / 393 非空行。审计时（`50a6d87`）是 49 个文件 / 8 165 非空行——S2（−251）、S4（−290）与
S3b（−251）删掉 878 行死代码，S5 只搬家（0 行变化），S6a 加回 68 行（`BardPolicyOptions` 34 +
`BardPolicy` +31 + 调用点 +3）。

### 1.2 从未创建的类型

| 计划类型 | 计划职责 | 现状 | 处置建议 |
|---|---|---|---|
| `BardFrameFacts` | 一帧只读事实（State / Views / Timeline / Control / Tuning） | 由 `BardObservation` + `BardState` 承担；没有类型把"一帧事实"收成一个参数，`BardDecisionLoop` / `BardResolver` 各收 2–4 个对象 | **不做**：把它包成一层只读结构只会给每次调用加一次拷贝或一个 `ref` 生命周期，收益是"参数少一个"，代价是所有签名重排。在计划里写"不做"及理由，不留悬空项 |
| `BardScorer` | 把"选谁"从 `BardPolicy` 拆出 | 未建；`BardDecisionLoop.Select` 现在只有一次调用（`Greedy` 臂已随 S3 删除） | **不做**（A5 的结论：单通道 + 单实现 = 纯间接）。S3 删掉第二条臂之后，这个判断成立 |
| `BardWindowScheduler` | 开窗迟滞 + 预测 | `BardDecisionLoop.EnsureWindowStart` + `BardWindowPlanner` | **不做**：重命名收益为零，`EnsureWindowStart` 已经是"迟滞"的唯一点 |
| `BardSongValue` | 歌覆盖 + 计算式歌轴 | `BardSongCoverage` + `BardSongSchedule` | **不做**：两个名字各自准确（覆盖 vs 切歌时刻），合并名反而丢信息 |
| `BardWindowValue` | 队友窗 + 开窗打分 | `BardWindowPlanner` + `BardWindowSchedule` | **不做**，同上 |
| `IBardDiagnostics` | 空对象实现 = 生产零开销 | 只有 `IBardOgcdCommitObserver` 一个窄接缝 | **改计划**：诊断面留在包内（`BardDiagnostics` 是 trace 的产出面），只把**训练器专用**的报告留在 `tools/`（T3 已做）。不建"空对象全量接口" |

> 结论：这 6 项里 1 项要**做**（删第二臂），5 项要**在计划里改成"不做 + 理由"**。
> 把它们留在 §3.1 的树里当"目标态"，就会一直产生"结构和计划不一样"的印象。

### 1.3 命名偏差（不是缺陷，但计划没认账）

| 计划名 | 实际名 | 说明 |
|---|---|---|
| `BardSequenceSearch` 保留 | 同名 + `BardSequenceValuation` + `BardOgcdOptions` + `BardRolloutRules` | T4 拆分产物，计划没回写 |
| `BardValuation` 并入 Tuning | `BardValuation` 仍是独立结构（夹具 + 旧 388 解码器） | 计划 §3.2 A1 未执行；`BardValuation.FromTuning` 只读 `DotRefreshWindowMs` |
| `BardOgcdCommitment` 在 `Search/` | 在 `Ai/`，默认 Off | 见 §1.6 |
| `BardSearchRequest` | 同名（T6） | 与计划一致 |

### 1.4 `Experimental/` 隔离的泄漏面（决定 2 未执行完）

| 泄漏项 | 证据 | 计划原文 |
|---|---|---|
| `Greedy` 前瞻臂 | **已删除（S3）**：`BardLookaheadMode`、`SelectByObjectiveDamage`、`--lookahead=greedy` 全删，Release DLL 搜不到 | §3.4「`BardGreedyScorer` → 移 `Experimental/`」 |
| `BardTerminalValue` + `BardTerminalValueMode` | **已删除（S3b）**：`eval --terminal-value=auto` = 28 723.04（**−3.01 %**），`lindwurm dot 98.7 % → 90.6 %`、`potency 76 175 → 66 750`；两条门都不达标 ⇒ 整臂 + 训练器 `fit-terminal-value` 一起删 | §3.4「先移 `Experimental/`，P2 修完后重评，过了再转正」——复评已做，结论是删 |
| `BardPlanInput` | **已移入 `Experimental/`（S2）**：23 行，引用只有 `Experimental/BardPlanLayer.cs`，发布路径 0 引用 | §3.4「plan 层移 `Experimental/`」——输入结构漏了 |
| `TerminalResourceValue` / `ProcValue` / `RecastValue` | **已删除（S2）**：实现 + 三行转发 + 只服务它们的四个常量一起删 | §3.4「生产无人调用，只有测试在调 → **删**」 |

`BardRolloutProbe` / `RootRolloutProbe`（1 个委托 + 1 个属性）也是训练器专用，但它是 3 行、且
`fit-terminal-value` 直接依赖；建议**保留并写明是训练接缝**，不按泄漏处理。

### 1.5 无引用 public 成员（§3.4 末行）

**已全部删除（S2）**：`BardControl.BurstSuppressRemainingMs` / `DotSuppressRemainingMs` /
`BurstDisabledBySetting` / `DotDisabledBySetting`、`BardSequenceDecision.HasDecision`、
`BardPolicy.RecoveryActive`。删除前全仓引用是"仅自身文件"与 0；删后测试 1330 → 1322。

### 1.6 承诺通道（B1d 的结论没有落地）

**已删除（S4）**：`BardOgcdCommitment`（115 行）+ `OgcdCommitmentCounters` + `BardResolver` 的
pending 三字段 + 训练器 `--ogcd-commit` 全部删除。B1d 的读数是"30 次承诺 / 24 次兑现 / 6 次被压过，
但 planned/recovered/replaced/lost 与关闭时逐位相同 → 冗余通道"；删除后 `ogcd-loss` 的
2/1/0/1、6/3/2/1、6/4/1/1 与删除前逐位相同。ADR 在 [negative-results.md](../../ai-acr/negative-results.md) §4。

### 1.7 训练器与契约

| 项 | 计划 | 现状 |
|---|---|---|
| `BardPolicyOptions` + 单点工厂 | §3.7 T0，把 18 处装配点收成 1 个 | **已存在（S6a）**：`Ai/Runtime/BardPolicyOptions.cs` + `BardPolicy.Create`，构造函数私有；`new BardPolicy` 全仓 **0 处**（实际 50 个构造点，含 2 处目标类型 `new(...)`，编译期由 CS1729 抓出） |
| `Program.cs` 拆分 | §3.7「命令按域移到 `Commands/`」 | **已做（S6c）**：`Program.cs` 1 871 → **283** 非空行（只剩 `Main` / 分发 / `Help`）；`Commands/` 10 个文件（`EvalCommand` / `BenchmarkCommand` / `DiagnosticCommands` / `EpisodeCommands` / `TrainCommand` / `EpisodeEvaluation` / `GenomeLoader` / `CliOptions` / `CliOptionParsing` / `Stats`），最大 349 行 |
| `--fail-below` | §3.7「`eval` 加可选退出码」 | **已做（S6b）**：`Program.FailBelowExitCode`（纯函数，严格小于 → 1，相等通过）+ `ReportFailBelow`；只有 `eval` 收，其它子命令抛（exit 2）；不给仍恒 0 |
| CSV 序列化 | §3.7「用序列化而非字符串拼」 | **已做（S6b）**：`Export/CsvTable`（列名 + 行，RFC 4180，行少一列当场抛）；27 个列名集中在 `Program.TrainLogColumns`；`train` 每代续写、中途被杀不丢曲线 |
| 逐动作 id 硬编码 | §3.7「从 `BardActions` 反查」 | **已做（S7b）**：`BardEpisodeRunner.IsDirectDamageId` 改成按 catalog 反查（有基础威力、且不带歌 / 爆发开关 / 防御标签），`EmpyrealArrow` / `HeartbreakShot` 的计数也按 canonical id 查；`BardDirectDamageCatalogTests` 把结果集合钉在那 16 个 id 上 |
| `openspec/specs/combat-routine-ai-bard` | §5.2「建议新增 5 条可验收契约」 | **已建（S8）**：6 条 Requirement / 15 个 Scenario，散文汉字占比 0.934，`openspec validate --strict` 通过 |

### 1.8 计划与文档自身的失实断言

| 位置 | 问题 |
|---|---|
| 旧计划 §10「A1 其余 / A4 完整 / A2–A6 \| 待开始」 | 与本文件后面 T3–T7 的完成记录矛盾 |
| 旧计划 §10 结构门行「8 044 … 此后不增长」 | T5 8 098、T6 8 166；应改成"≤8 200 天花板，逐片记账" |
| 旧计划 §3.4 仍把 `BardScorer` 当交付物 | 交接项已写"决定不做"，两处口径不一致 |
| 旧计划 §10 证据口径行开头缺字（"rtifacts/"、"2 的 manifest"） | 编辑事故，读不成句 |
| `docs/ai-acr/decision-path.md:11,36` | 把 `BardPolicyOptions` 当"唯一装配入口 / 默认值集中处"，**类型不存在** |
| `src/AEAssist.ACR.BardAI/AGENTS.md:57` | 点名 `Ai/BardActionView.cs`，**该文件不存在**（类型在 `BardState.cs`） |
| `docs/ai-acr/decision-path.md:34` | "仍待删：`BardObservation.ExpectedPotency` 的旧措辞"——代码注释仍写"由权重学"、"这张表是唯一的战术判据"（权重已删） |
| `Ai/BardObservation.cs`（`PartyBuffPhase` 上方） | `/// </summary>` 重复两行 |
| 旧计划 §1.6「测试 ≈ 480 KB」 | 现 **566 KB / 45 文件**（删 Learned 后又长回了训练器实验测试） |

### 1.9 仍然成立的部分（不要重做）

- 等价体系：`tools/bard-baseline.ps1` + `b1`–`b5` 冻结，`-Diff -Against b5` 18/18 + `eval-selection 29 614.02`。
- 单通道 `Model + Beam`；`BardTuning` 10 维已全部接进决策（T1）；R5/R7 的负结果（T7）。
- 诊断实现已在训练器（T3）；大文件已拆到 ≤800（T4）；双焦点仲裁（T5）；`BardSearchRequest`（T6）。
- 文档：`docs/ai-acr/` 10 份、`openspec` 其他 capability、发布门禁 CI 均未受影响。

---

## 2. 后续切片

每片独立提交、独立回滚。**除 S7 外全部要求 b5 逐位等价**（`tools/bard-baseline.ps1 -Diff -Against b5`，
18 组 trace + `eval-selection`）。S1 先做，因为它决定后面几片的"目标形状"。

| 片 | 内容 | 门 | 成本 | 回退 |
|---|---|---|---|---|
| **S1 计划对齐** ✅ | 把 §1.2 的"不做"写进 `decision-path.md`；修 §1.8 的失实断言；旧计划归档并加移交横幅 | 文档网 9/9；无代码改动 | 0.5 | 纯文档 |
| **S2 删死件** ✅ | 删资源终端值家族（5 个方法 + 2 个辅助）、`BardPlanInput`（移入 `Experimental/`）、6 个无引用成员、只服务它们的 4 个常量；删 8 例单测 | b5 18+1；8 165 → 7 914 | 0.5 | `git revert` 单片 |
| **S3 隔离补全** ✅ | 删 `Greedy` 臂（枚举 / 属性 / `SelectByObjectiveDamage` / 训练器 8 处载体 + `--lookahead` 墓碑）；`BardDiagnostics` 三个记账方法去掉恒真参数 | b5 18+1；7 914 → 7 828；Release DLL 搜不到三处符号 | 1.0 | 单片 revert |
| **S3b 删 `BardTerminalValue`** ✅ | 复评：`--terminal-value=auto` = 28 723.04（**−3.01 %**）、`lindwurm dot 98.7 % → 90.6 %`；两条门都不达标 ⇒ 整臂 + 训练器 `fit-terminal-value` / `TerminalValueSamples` / `BardRolloutProbe` 一起删，`--terminal-value` / `--lambda` 墓碑化 | b5 18+1；7 538 → 7 287；Release DLL 搜不到四个符号 | 0.5 | 单片 revert |
| **S4 承诺裁决** ✅ | 删 `BardOgcdCommitment` + pending 三字段 + 计数 + `--ogcd-commit` 墓碑；`ogcd-loss` 报告加一行说明；17 例单测删除 | b5 18+1；7 828 → 7 538；`ogcd-loss` 读数逐位不变 | 0.5 | revert |
| **S5 目录落地** ✅ | 43 个 `.cs` 按 §3 `git mv` 到 5 个子目录；`AGENTS.md` 18 KB → **7.0 KB**（链路 27.6 → 16.9 KB）；11 处路径引用同步 | b5 18+1（0 行代码变化）；文档网绿；`check-agents-chains` 0 超预算 | 1.0 | 单片 revert（纯 `git mv`） |
| **S6a 装配收口** ✅ | `BardPolicyOptions` + `BardPolicy.Create`（三重重载，构造函数私有）；`src/` 1 + `tools/` 13 + `test/` 36 个构造点全部改走工厂；训练器 5 处重复装配收成 `EpisodeOptions.ToPolicyOptions` 一处映射 | 三构建 0 error；b5 18+1 逐位一致；`death-recovery` 48 格与 `ogcd-loss` 报告与新构建**逐位相同**；测试 1304 / 2 既有红；结构 47 / 7 355 | 1.0 | 单片 revert |
| **S6b 门与日志** ✅ | `eval --fail-below=<score>`（严格小于 → 退出码 1，opt-in）；训练日志 CSV 改成 `Export/CsvTable`（列名 + 行，RFC 4180；少一列当场抛） | 三构建 0 error；`eval` 读数不变（29 614.02）；b5 18+1；测试 1304 → **1307**（+3）；`train` 2 代小跑 CSV 逐行 27 段 | 0.5 | 单片 revert |
| **S6c 命令拆分** ✅ | `Program.cs`（1 871 非空行）按域拆到 `Commands/`：每个命令一个 `internal static` 类，`Program` 只留 `Main` / `Help` / 分发；`CliOptions` + 取值解析、episode 评估、权重装载、统计各归一处 | 三构建 0 error；b5 18+1；`--help` **逐字节相同**；`ogcd-loss` 报告归一路径后逐字节相同；行多重集比对 **旧行 0 条无对应**（纯搬家） | 0.5 | 单片 revert |
| **S7b 口径反查** ✅ | `BardEpisodeRunner.IsDirectDamageId` 的手写 16 个 id 改成按 `BardActions` 反查；`EmpyrealArrow` / `HeartbreakShot` 计数改查 canonical id；新增守卫测试 | 构建 0 error；b5 18+1；测试 1307 → **1310**；`eval-selection` 29 614.02 | 0.2 | 单片 revert |
| **S7 W10 真训练** ✅（不采纳） | 10 维坐标搜索（目标 = 训练族 aggregate，`Selection` 只当尺子）× 2 轮 × 64 个候选；配对比较 + 留出轴 | 训练族 **+0.22 %**（28 996.38 → 29 060.07）；尺子 **−0.1 %**；留出轴 `mix7` **−0.9 %** > 0.5 % 门 ⇒ 保持先验 | 机器 1 h | 不采纳即保留先验 |
| **S8 契约与数据** ✅ | `openspec/specs/combat-routine-ai-bard/spec.md`（6 条可验收断言 / 15 Scenario）；`songCycleMs` 的 FFLogs `buff-coverage` 读数；`readings.md` 换本轮读数 | 规格语言测试 4/4；`openspec validate --strict`；文档网绿 | 1.0 | 纯文档 |

**顺序理由**：先把包里的"开发面"清掉 → 再移动一次到位（锚点只重钉一轮）→ 训练器 → 训练。
S6 与 S3b 互不依赖；S7 必须等 S2–S4（基因组的消费者）稳定之后再跑。
---

## 3. `Ai/` 43 个文件的分类表（S5 已按此落地；S3b 删 1 个、S6a 加 1 个）

规则：按**职责**分组，不按"谁引用谁"；命名空间不变（仓库约定：目录不参与命名空间）；
同文件多类型不拆（`BardState` 带 `BardActionView`、`BardPolicyMode` 带开关枚举）。

### `Runtime/`（17）— 一帧事实、跨帧记忆、恢复、执行、编排

`BardPolicy`（装配 / 转发）、`BardPolicyOptions`（S6a：唯一装配入口的值）、`BardResolver`（+`BardResolverConfig`）、
`BardDecisionLoop`（+`BardDecisionConfig`）、
`BardSessionMemory`、`BardRecoveryController`（+`BardRecoveryEdge`）、`BardObservation`、`BardState`（+`BardActionView`）、
`BardControl`、`BardTimeline`、`BardTimelineWindow`（+`BardTimelineFlags`）、`BardTimelineAdapter`、`BardAiPlans`、
`BardBurstPhase`、`BardDeathSnapshot`、`BardTarget`、`TargetLifeEstimator`

### `Decision/`（4）— 候选判据、仲裁、安全层、开关枚举

`BardCandidateGate`、`BardTargetArbiter`、`BardSafetyPolicy`、`BardPolicyMode`（只剩 `BardWindowPlan` / `BardSongPlan`；
`Greedy` 随 S3、`BardTerminalValueMode` 随 S3b 删除）

### `Search/`（5）— 束搜索、rollout、oGCD 集合与请求

`BardSequenceSearch`（+`BardSequenceDecision`）、`BardRollout`、`BardRolloutRules`、`BardOgcdOptions`（+`LeafContext`）、
`BardSearchRequest`（+`BardSearchSettings`）

### `Valuation/`（13）— 职业数据、伤害 / DoT / 歌 / 窗、参数集

`BardDamageModel`、`BardDotValuation`、`BardSequenceValuation`、`BardValuation`、`BardSongCoverage`、`BardSongSchedule`、
`BardWindowPlanner`、`BardWindowSchedule`、`BardTuning`（`BardTerminalValue` 已随 S3b 删除），
职业数据四件：`BardAction`、`BardActionDef`（+`BardActionTag`）、`BardActions`、`BardStatusIds`

### `Diagnostics/`（4）— 只读诊断面与训练接缝

`BardDiagnostics`、`BardOgcdCommitObserver`、`BardIntent`、`BardCandidateScore`

### 已删除 / 已移出

`BardPlanInput`（移入 `Experimental/`，S2）；`BardOgcdCommitment`（S4 删除）；`BardLookaheadMode` / `SelectByObjectiveDamage`（S3 删除）。

> **S5 已完成**：`Ai/` 下只剩这 5 个子目录，43 个 `.cs` 的 `git mv` 是 0 行内容变化；`Experimental/` 位置不变。
> **之后**：S3b 删掉 `BardTerminalValue`（`Valuation/` 14 → 13），S6a 新增 `BardPolicyOptions`（`Runtime/` 16 → 17）。

---

## 4. 验收门

沿用 2026-10-25 计划 §6.2，新增两条、收紧一条：

| 门 | 命令 | 判据 |
|---|---|---|
| 等价（默认路径） | `tools/bard-baseline.ps1 -Diff -Against b5` | 18 组 trace + `eval-selection 29 614.02` 逐位一致 |
| 构建 | `dotnet build AEAssist4.sln` / `-c Experimental` | 0 error |
| **发布面（新增）** | `findstr` / metadata dump 扫 Release DLL | 不含 `BardPlanLayer` / `BardGcdArbitration` / `BardLookaheadMode` / `SelectByObjectiveDamage` / `BardOgcdCommitment` / `BardTerminalValue`；`BardSequenceSearch` 在（对照） |
| 单测 | `CombatRoutine.Tests` + `Analyzers.Tests` | 仅两条既有红（`DetachedSettlementClock` / `PriorityRequest`） |
| 文档网 | `DOC_REFERENCE_SOFT=1` | 4/4；`file:line` 全命中，移动/改名后的锚优先写符号名 |
| 结构门（沿用重定值） | §1.1 的四个读数 | 单文件 ≤800（现 775）、`BardPolicy` ≤400（现 323）、注释 ≤35 %（现 32.74 %）、包内非空 ≤**7 500**（现 7 355；S6a 后重定，留 145 行余量） |
| 训练器读数 | `eval --suite=selection` / `death-recovery` / `ogcd-loss` | S6 前后逐位一致（S6a：48 格 death-recovery 与 ogcd-loss 报告除 `--out` 路径外逐字节相同）；S4 已删承诺计数（报表加说明，`planned/recovered/replaced/lost` 逐位不变） |
| **S7 训练（收紧）** | 见 [tuning.md](../../ai-acr/tuning.md) | `Selection` 不劣于 −0.3 %；配对 seed 95 % 下界 > 0；留出轴（`mix5..8`/`m2s`）劣化 ≤0.5 %；`dotUptime ≥ 95 %`；`ControlViolations = 0` |

---

## 5. 不做什么

- **不建** `BardFrameFacts` / `BardScorer` / `BardWindowScheduler` / `BardSongValue` / `BardWindowValue` / `IBardDiagnostics`
  （§1.2 的逐条理由）；不再把"目标类型名"当验收项，改为"职责归属"表。
- **不恢复** `Greedy` 臂、`BardOgcdCommitment`、`TerminalResourceValue` 家族（都有读数证明无效）。
- **不重写**训练器（只做 T0 的"18 → 1 装配点"与"门可选"）。
- **不为凑行数**合并语义不同的类型（`BardDamageModel` / `BardDotValuation` 保持分开）。
- **不在同一片里**既移动文件又改语句（S5 只允许 `git mv` + 文档）。

---

## 6. 成本与顺序

| 片 | 人日 | 机器时间 | 依赖 |
|---|---:|---|---|
| S1 计划对齐 | 0.5 | 文档网 ~10 s | — |
| S2 删死件 | 0.5 | 等价门 ~8 min | S1 |
| S3 隔离补全 | 1.0 | 等价门 + 实验构建 ~15 min | S2 |
| S4 承诺裁决 | 0.5 | 等价门 + `ogcd-loss` ~10 min | S2 |
| S5 目录落地 | 1.0 | 等价门 + 三构建 ~20 min | S2–S4 |
| S6a 装配收口 | 1.0 | 等价门 + 读数组 ~25 min | S1 |
| S6b 门与日志 | 0.5 | 读数复核 ~10 min | S6a |
| S6c 命令拆分 | 0.5 | 三构建 + 等价门 ~25 min | S6b |
| S7 W10 训练 | 1.0 | 1–3 h | S2–S4（消费者稳定） |
| S8 契约与数据 | 1.0 | — | S7 |

合计 **≈ 7.5 人日 + 机器 1–3 h**。若只做"让结构对上计划"，最小集是 **S1 + S2 + S3 + S5 = 3 人日**；
若要顺手把包压到 ≈7 600 行，加 S4。

## 附：本文件的读数口径

- 规模：`Ai/` + 包根 + `Experimental/` 逐文件去空行；注释行按去空白后以 `//` / `///` / `/*` / `*` 开头计。
- 引用计数：`Select-String -SimpleMatch` 扫 `src/` / `tools/` / `test/` 的 `.cs`（排除 `obj/`、`bin/`）。
- 类型存在性：`BardFrameFacts` / `BardScorer` / `BardWindowScheduler` / `BardSongValue` / `BardWindowValue` /
  `IBardDiagnostics` 在 `src/` `tools/` `test/` 的 `.cs` 里 **0 命中**（`BardSongValue` 只有
  一个同名测试文件，测的是 `BardSongCoverage`）；`BardPolicyOptions` 曾是同一张清单的最后一项，
  S6a 之后它是 `Ai/Runtime/BardPolicyOptions.cs` 的真类型。
---

## 7. 执行记录（2026-10-25/26）

每片一个提交；代码由子 Agent 执行，主 Agent 只做复核（审 diff + 跑四条门）。

| 片 | 提交 | 关键读数 / 证据 |
|---|---|---|
| S1 计划对齐 | `8b07839` | 旧计划归档（横幅 + §10 两处自相矛盾与缺损行修好）、指针统一、6 处失实断言修复（`BardPolicyOptions`、`Ai/BardActionView.cs`、`ExpectedPotency` 措辞、重复 `</summary>`）；文档网 9/9 |
| S2 删死件 | `5bb1341` | 包 **8 165 → 7 914**（−251）、49 → 48 文件；删 8 例单测（1330 → 1322）；三构建 0 error；b5 18/18 + 29 614.02 |
| S3 删 `Greedy` 臂 | `3e36208` | 包 **7 914 → 7 828**（−86）；Release DLL 搜不到 `BardLookaheadMode` / `SelectByObjectiveDamage` / `Greedy`；`--lookahead=greedy` 抛 `NotSupportedException`、`beam` 仍 29 614.02；测试 1322 / 2 |
| S4 删承诺通道 | `1799524` | 包 **7 828 → 7 538**（−290）、`BardPolicy` 323；删 17 例单测（1322 → 1305）；`ogcd-loss` 2/1/0/1、6/3/2/1、6/4/1/1 与删除前逐位相同；`--ogcd-commit=on` 抛 |
| S5 目录落地 | 本提交 | 43 个 `.cs` 纯 `git mv`（`git diff -M` **0 行**）；`Ai/` 下直属 `.cs` = 0；`AGENTS.md` 16 956 → **7 159 B**，链路 27.6 → 16.9 KB；11 处路径引用同步；b5 18/18 |
| S3b 删 `BardTerminalValue` | 本提交 | 复评 `--terminal-value=auto` = **28 723.04（−3.01 %）**、`lindwurm dot 98.7 % → 90.6 %`、`potency 76 175 → 66 750`；整臂 + 训练器两个文件 + 探针删除（包 **7 538 → 7 287**，−251）；测试 1305 → 1304；`--terminal-value` / `fit-terminal-value` / `--lambda` 三条墓碑 |
| S6a 装配收口 | `95d8600` | 新 `Ai/Runtime/BardPolicyOptions.cs`（46 行）+ `BardPolicy.Create` 三重重载，构造函数私有；50 个构造点（`src/` 1、`tools/` 13、`test/` 36）全部改走工厂，`new BardPolicy` **0 处**；训练器 5 处重复装配收成 `EpisodeOptions.ToPolicyOptions`（`Episode/EpisodePolicyOptions.cs`）；包 **7 287 → 7 355**（+68）、`BardPolicy` 292 → 323、47 文件；**等价证据**：b5 18/18 + `eval-selection 29 614.02` 逐位一致，`death-recovery` 48 格与 `ogcd-loss` 报告除 `--out` 路径外**逐字节相同**（旧构建从 `artifacts/tmp/trainer-before` 跑，与源码树解耦） |
| S6b 门与日志 | `49fd82b` | `eval --fail-below`：`fail-below=30000` → aggregate 29 614.02 + 一行原因 + **exit 1**；`20000` → exit 0；`trace --fail-below=1` → exit 2；不设门仍 exit 0。CSV：`Export/CsvTable`（114 行）+ `TrainCommand.TrainLogColumns`（27 列名）；`train` 2 代小跑逐行切分 **27 / 27 / 27**，`--ruler=off` 行尾五个空字段。b5 18+1 一致；测试 1304 → **1307**（`TrainLogCsvTests` 3 例）；`readings.md` / `verification.md` / `tuning.md` 里"eval 恒返回 0"三处同步成"默认不设门" |
| S6c 命令拆分 | `2774715` | `Program.cs` 1 871 → **283** 非空行；`Commands/` 10 个文件（346 / 349 / 303 / 169 / 140 / 111 / 107 / 96 / 45 / 26 非空行，全部 ≤400）；`--help` 16 472 B **逐字节相同**；`eval-selection` 29 614.02、`ogcd-loss` 报告归一路径后**逐字节相同**；重复元素比对（归一可见性与 9 个新类型前缀）：**旧行 0 条失去对应**，新增 40 行全是 10 个文件头与类注释；`Program.LoadWeights` 的 3 处外部调用与 5 处注释/文档散文同步到 `GenomeLoader.LoadWeights` |
| S8 契约与数据 | `b5677fc` | 新 `openspec/specs/combat-routine-ai-bard/spec.md`（6 Requirement / 15 Scenario，散文汉字 2 228 / 拉丁 157 = **0.934**，`openspec validate --strict` 通过）；`readings.md` 新增本轮读数（`eval-selection` 29 614.02 + 逐场表；`songCycleMs` 三轴各 n = 60：参考 120 879 ms vs 我们 120.2 / 120.9 / 120.7 秒，R10 的 117–123 秒门全过；`songOnBurst` 1.0 / 1.0）；顺手修 `decision-path.md` 编排顺序与 `targets-and-timeline.md` 的已删 V |
| S7 坐标搜索（不采纳） | `a36b4f5` | 64 个候选、8 并行、每候选 42–55 秒：训练族 28 996.38 → **29 060.07（+0.22 %）**，接受 `PartyBuffWeight` 2.5 / `DotRefreshRatio` 1.10；尺子 `Selection` **29 603.55（−0.1 %）**、worst −0.3 %（burst-locked）；留出轴 mean 0.0 % 但 **`mix7` −0.9 %** 越 −0.5 % 门 ⇒ **保持 `BardTuning.Prior`**；`dotUptime` 98.4–100 %、`ControlViolations = 0`。ADR 在 [negative-results.md](../../ai-acr/negative-results.md) §12，候选基因组 `artifacts/bard-ai/s7-genome.json`（gitignored） |
| S7b 口径反查 | `528318d` | `IsDirectDamageId` 从 16 个手写 id 改成 `BardActions` 反查（基础威力 > 0 且不带歌 / 爆发开关 / 防御标签），`EmpyrealArrow` / `HeartbreakShot` 计数改查 canonical id；新增 `BardDirectDamageCatalogTests`（3 例）把结果集合钉在那 16 个 id；b5 18/18 逐位一致、`eval-selection` 29 614.02 不变、测试 1307 → **1310** |

**每片都过四条门**：`dotnet build AEAssist4.sln`（+ `-c Experimental`）、`-Diff -Against b5`（18 trace + `eval-selection 29 614.02`）、`CombatRoutine.Tests`（只剩两条既有红）、文档网（硬模式）。

**结构与读数（S7b 之后；与 S6a 相同，S6b/S6c/S7/S7b 都没动发布包）**：`Ai/` = `Runtime/` 17 + `Decision/` 4 + `Search/` 5 + `Valuation/` 13 + `Diagnostics/` 4；
发布包 47 个 `.cs` / **7 355** 非空行 / 注释 **32.74 %** / 最大文件 775 / `BardPolicy` **323**；`Experimental/` 6 文件 / 393 行。

**留下的**：

- **默认基因组保持先验**（S7 不采纳，理由见 [negative-results.md](../../ai-acr/negative-results.md) §12）。
- W10 之后若再训练，必须先换搜索目标或换尺子（同一把尺子上 +0.2 % 不算收益）。
- 本轮已把 §1.7 的全部审计项收口；没有其它已知缺口。
