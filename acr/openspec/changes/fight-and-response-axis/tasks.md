# 任务：副本轴 / 应对轴分离

> 每项都写清"做完的标志"。判据口径见 `acr/docs/ai-acr/tuning.md`（配对 Δ + 符号检验，无固定 0.3 % 线）。

## R1 应对轴契约（不碰运行时）

- [ ] R1.1 `src/AEAssist4.CombatRoutine.Contracts/Timeline/BardResponse.cs`：`sealed class BardResponse` + 嵌套值类型（`BardResponseBurstWindow`、`BardResponseSongStep`、`BardResponseBurstHeadStep`、`BardResponseApexHold`、`BardResponseParameters`、`BardResponseSolver`），全部只读属性，构造时复制列表。
- [ ] R1.2 `BardResponseReader`：严格解析 JSON；`schemaVersion != 1` 报错、未知字段报错、`burstWindows` 越界或重叠报错、`scheduleHash` 必填。
- [ ] R1.3 `BardResponseHash.Of(TimelineSchedule)`：对 `id + schedule 段` 的规范化 JSON 取 SHA-256 前 16 字节的十六进制，供求解器写入与运行时比对。
- [ ] R1.4 测试：`BardResponseReaderTests` 五条（好文件、版本错、未知字段、窗口越界、缺哈希）；`BardResponseHashTests` 一条（改长度则哈希变、改顺序不变）。
- [ ] **做完标志**：`dotnet test acr/AEAssist4.CombatRoutine.Fidelity --filter BardResponse` 全绿；`SchedulePlan` 一行未改。

## R2 运行时接线（行为逐位不变）

- [ ] R2.1 `acr/src/AEAssist.ACR.BardAI/Policy/BardResponseStore.cs`：按 `fightId` 索引，`TryGet(TimelineSchedule, out BardResponse, out BardResponseMissReason)`；`MissReason` = `NoFile / HashMismatch / ParseError`。
- [ ] R2.2 `BardAiRotationEntry.RefreshTimeline` 走 store：命中则 `ToSchedulePlan(response)`，未命中 `SchedulePlan.Default`；`NoFile` 打信息级、`HashMismatch` 打警告级，各只打一次。
- [ ] R2.3 训练器 `RoutineHost` / `ScenarioConstants` 的 `SchedulePlan` 来源改成同一个 store 的接口，缺省仍是 `Default`。
- [ ] R2.4 测试：`ResponseStoreWiringTests` 三条（命中用应对轴、缺文件退回 Default 且行为与旧版逐位相同、哈希不匹配拒绝并告警）。
- [ ] **做完标志**：三轴 `eval scenario` 结果与 `artifacts/reports/scenario/after-p21.json` 逐位相同（因为此时还没有任何应对轴文件）。

## R3 求解器：窗口落位

- [ ] R3.1 `acr/tools/AEAssist4.BardAI.Trainer/Solver/ResponseSolveCommand.cs` + `WindowPlacer.cs`：5 s 粗网格候选、约束"整窗在可攻击段内、相邻起点间隔在 `MinBurstCycleMs..MaxBurstCycleMs`"。
- [ ] R3.2 评分用现有 `PairedEvaluator`；每候选产出 `(startMs 列表, potencyPer120s, 决策哈希)`；预算与耗时写 `artifacts/search/response-<fight>.jsonl`。
- [ ] R3.3 `--party=default|follow` 开关，缺省 `default`；`follow` 只作上界参考，不参与写入。
- [ ] R3.4 测试：`WindowPlacerTests` 三条（不可选中段内不落窗、间隔越界被剔、空目标段被剔）。
- [ ] **做完标志**：三个开发副本各跑一次，产出三份候选窗口表；报告里能读到"现状窗口 vs 解出的窗口"与配对 Δ。

## R4 求解器：歌轴与窗头（复用 search）

- [ ] R4.1 把 `SearchKnobs` 扩成可挂"应对轴字段"的形式：新增 `SongCutLeadFirst/Second/Third`（已有）、`BurstHeadOffset*`（已有）、`DotPhaseBlacklist` 开关、`ApexHold` 两门槛（已有）。
- [ ] R4.2 `ChampionLoop` 接受外部给的起点（现状是 `SchedulePlan.Default`），起点评测结果写进日志第一行。
- [ ] R4.3 `solve response` 串起 R3 + R4：窗口落位 → 坐标下降 → 写 `acr/config/responses/<id>.json`。
- [ ] **做完标志**：三份应对轴文件进树；`--verify` 报告三轴读数；A3 判据（合计 ≥ 0 且无集成立地为负）给出明确判决，判不采纳就写进 `negative-results.md` 且不留文件。

## R5 副本轴瘦身（schema 3）

- [ ] R5.1 `TimelineSchedule` 删 `BurstWindows`；`TimelineScheduleReader` 支持 schema 3 并对 schema 2 给迁移提示、对"schema 3 里仍有 burstWindows"报错。
- [ ] R5.2 `test/AEAssist4.Simulation/Schedules/*.json` 三份文件改成 schema 3（`burstWindows` 移到 `acr/config/responses/`）。
- [ ] R5.3 `BardSongCycle.TryCycleFromBurstWindows` 的入参换成应对轴窗口；`BardTimeline.BurstAllowanceAt` 数据源同步。
- [ ] R5.4 `acr/tools/AEAssist4.Timeline.Validator` 与 `docs/contracts/fight-schedule.md` 同步；`FflogsV2ScheduleDraft` 不再写 `burstWindows`。
- [ ] R5.5 测试：`TimelineSchemaTests`（schema 2 报迁移、schema 3 通过、旧字段位置报错）+ `DocsNets` 文档网全绿。
- [ ] **做完标志**：全仓 `dotnet build AEAssist4.sln` 与 `acr/AEAssist.ACR.sln` 0 警告 0 错误；三轴 `eval scenario` 仍与 `after-p21.json` 逐位相同（迁移不改行为）。

## R6 验收与记录

- [ ] R6.1 三集 20 副本配对：现状 vs 全新应对轴，逐集 Δ + 符号检验；结果写 `acr/docs/ai-acr/negative-results.md`（采纳或否都写）。
- [ ] R6.2 `acr/docs/ai-acr/targets-and-timeline.md` 与 `acr/docs/ai-acr/README.md` 补"两份轴"的入口说明。
- [ ] R6.3 封存集一次性验收（若还有未消费的封存集批次）；结论追加到 `artifacts/analysis/heldout-acceptance.md`。

## 顺序与依赖

```
R1 ──▶ R2 ──▶ R3 ──▶ R4 ──▶ R5 ──▶ R6
      （R2 后行为必须逐位不变，是后面所有判决的基线）
```
