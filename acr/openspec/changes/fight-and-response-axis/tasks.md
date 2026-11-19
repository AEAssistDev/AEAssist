# 任务：副本轴 / 应对轴分离

> 每项都写清"做完的标志"。判据口径见 `acr/docs/ai-acr/tuning.md`（配对 Δ + 符号检验，无固定 0.3 % 线）。

## R1 应对轴契约（不碰运行时）

- [x] R1.1 `src/AEAssist4.CombatRoutine.Contracts/Timeline/BardResponse.cs`：`sealed class BardResponse` + 值类型 `BardResponseWindow`、`BardResponseSongStep`、`BardResponseBurstHeadStep`、`BardResponseApexHold`、`BardResponseDotBlackout`、`BardResponseParameters`、`BardResponseSolver`，全部只读属性，构造时复制列表。（提交 `e77cd65c`）
- [x] R1.2 `BardResponseReader`：严格解析 JSON；`schemaVersion != 1` 报错、未知字段报错、窗口越界/重叠/乱序报错、`scheduleHash` 必填、歌名闭集。（`BardResponseReader.cs`）
- [x] R1.3 `BardResponseHash.Of(TimelineSchedule)`：规范化文本 + SHA-256 前 8 字节（16 字符十六进制）。**只覆盖 `schedule` 段、不含副本 id**——运行时拿到的快照里没有 id，内容相同就该用同一份应对轴，id 只做文件索引。
- [x] R1.4 测试：`test/AEAssist4.CombatRoutine.Tests/Contracts/BardResponseTests.cs` 七条（好文件解析、未知字段、版本错、窗口重叠、窗口越界、缺哈希、哈希随内容变）；契约面基线 `ContractsSurface.txt` 已重生成（+104 行，纯加法）。
- [x] **做完标志**：`BardResponseTests` 7/7、`ContractsSurface` 3/3 全绿；`SchedulePlan` 一行未改。

## R2 运行时接线（行为逐位不变）

- [x] R2.1 `acr/src/AEAssist.ACR.BardAI/Policy/BardResponseStore.cs`：按**副本轴内容哈希**索引（不是 id），`TryResolve(TimelineSchedule?, out BardResponse?, out BardResponseMiss)`；`BardResponseMiss` = `None / NoSchedule / NoResponse / HashMismatch / Duplicate`；`FromDirectory` 读 `*.json`，坏文件不抛、记进 `errors`（一份写坏的应对轴不该让包起不来）。
- [x] R2.1b `acr/src/AEAssist.ACR.BardAI/Policy/BardResponseMapper.cs`：kebab 动作名闭集 → `SchedulePlan` + `BardPolicyParameters`；任一项翻译不了就整份失败（半份应对轴会让歌轴与窗头错位）。不翻译爆发窗口（窗口是 `BardTimeline` 的输入，留给 R5）。
- [x] R2.1c 测试 `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/BardResponseStoreTests.cs` 六条：按内容命中/改一个窗口即 `HashMismatch`、`NoSchedule`/`NoResponse` 各自原因、同哈希两份互相作废、**应对轴翻出来的排班与 `SchedulePlan.Default` 逐项相同**、未知动作名整份失败、目录加载跳过坏文件并记账。
- [ ] R2.2 `BardAiRotationEntry.RefreshTimeline` 走 store：命中则 `policy.ReplaceSchedule(...)`，未命中保持出厂；`NoResponse` 信息级、`HashMismatch` 警告级，各只打一次。**阻塞点**：生产侧应对轴目录还没有权威来源（包内路径约定未定），且 R5 之前窗口仍在副本轴上，此时接线只会让"排班来自文件、窗口来自时间轴"两份来源并存。
- [ ] R2.3 训练器 `RoutineHost` / `ScenarioConstants` 的 `SchedulePlan` 来源改成同一个 store 接口，缺省 `Default`；这是 R3/R4 求解与验证要用的一条路径，先于 R2.2 做。
- [ ] R2.5 行为不变核验：接入空 store 后三轴 `eval scenario` 与 `artifacts/reports/scenario/after-p21.json` 逐位相同。
- [ ] **做完标志**：R2.5 逐位相同 + `HashMismatch` 有一条端到端测试。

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
