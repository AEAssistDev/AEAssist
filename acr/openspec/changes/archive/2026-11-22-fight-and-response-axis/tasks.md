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
- [x] R2.2 `BardAiRotationEntry.RefreshTimeline` 走 store：命中则 `policy.ReplaceSchedule(...)`，未命中保持出厂；`NoResponse` 信息级、`HashMismatch` 警告级，各只打一次。
      **阻塞点已解**：原顾虑是"生产侧应对轴目录没有权威来源"，R5 把窗口的权威来源定成了"副本轴同目录的 `responses/<id>.json`"，宿主 `EncounterTimelineLoader` 已经读它。剩下的只是送达通道——应对轴本体随快照进包（`TimelineSchedule.Response` + `WithResponse`，`TimelineResponseWindows.Bind` 贴窗时一并挂上；文件仍由宿主读，包不读文件）。包侧 `ApplyResponse` 用 `schedule.WithBurstWindows([])` 还原贴窗前的副本轴再验一次指纹，然后 `BardResponseMapper.TryMap` → `BardPolicy.ReplaceSchedule`（新链路：`BardScheduler.Replace` 换表并清跨帧进度 → `BardResolver.ReplaceSchedule` 作废帧缓存）。日志按轴去重：无应对轴信息级、指纹不符/翻不成警告级。测试：`BardTimelineWiringTests.RotationEntryAppliesTheResponseAxisSchedule`、`RotationEntryKeepsTheFactoryScheduleWhenTheResponseDoesNotMatch`、宿主 `EncounterTimelineLoaderTests.LoadsTheResponseAxisBesideTheSchedule` / `RejectsAResponseAxisSolvedForAnotherSchedule`。契约面基线已重生成（纯加法 4 行）；三轴与接线前逐位相同。
- [x] R2.3 训练器 `RoutineHost` / `ScenarioConstants` 的 `SchedulePlan` 来源改成同一个 store 接口，缺省 `Default`；这是 R3/R4 求解与验证要用的一条路径，先于 R2.2 做。
      **落地**：`Scenario/ResponsePlanSource.cs`（`ResponsePlanResolution(Plan, Parameters, Applied, Miss, Reason)` + `Resolve(schedule, responseJson, origin)`，走 `BardResponseReader` → `BardResponseStore` → `BardResponseMapper`）；`LandscapeSource` 新增 `ReadCopyAxis`（用**未贴窗**的 `schedule` 段重算哈希，贴窗后的快照必然 `HashMismatch`）与 `ResolvedPlan`；`ScenarioLandscape.ResponsePlan` 随 `Bind` 下传；`ScenarioRunner` 的优先级是「显式 plan/parameters → 命中应对轴 → 出厂」（`plan ?? (configured.Applied ? configured.Plan : null)`）。`ScenarioConstants.SharedResponseDirectory` 收口 `acr/config/responses`。测试 `Bard/ResponsePlanSourceTests.cs` 三条：随树 m2s 命中且指纹 == `ScheduleFingerprint.ProductionDefault`、m1s 副本轴对 m2s 应对轴落 `HashMismatch` 回出厂、无应对轴落 `NoResponse` 回出厂。
- [x] R2.5 行为不变核验。
      **基线订正**：`after-p21.json` 录于 `f849d9a9`（窗尾 DoT 重铺，三轴 +0.12 %）之前，R5 的「做完标志」当年拿它逐位比是当时的真实基线；之后又落了 `341d37bf`/`high tide` 等改动，逐位比同一份文件已不可能。R2.5 要核的是**接线本身不改行为**，所以基线取 R2 开始前的现行三轴读数（commit `e5c3765f` 的 run）。
      **读数**：接 R2.3 之后 `eval scenario --sets=reference,reference-101,reference-102 --copies=20` 的 `PolicyPotency` = 1 656 505 / 2 313 530 / 2 134 555、`Median` = 1.0313 / 1.0875 / 1.0787、`scheduleHash=e2e474d4…`、`profileHash=932750b7…`，与接线前**逐位相同**（`ReferencePotency` 1 601 160 / 2 094 550 / 1 985 885 也未变）。
- [x] **做完标志**：R2.5 逐位相同 + `HashMismatch` 有一条端到端测试（训练器侧 `ResponsePlanSourceTests.AStaleResponseFallsBackToTheProductionDefault` 吃真副本轴与真应对轴文件；生产入口侧 `BardTimelineWiringTests.RotationEntryKeepsTheFactoryScheduleWhenTheResponseDoesNotMatch`）。

## R3 求解器：窗口落位

- [x] R3.1 `acr/tools/AEAssist4.BardAI.Trainer/Solver/WindowPlacer.cs` + `ResponseSolveCommand.cs`：5 s 级偏移 × 若干周期候选，硬约束"整窗落在可打段内、不越过战斗时长、相邻窗不重叠"（`WindowPlacer.IsAttackable` 判四类不可打窗口）。第一条候选恒为轴的原有落位，于是"冠军至少不能比原轴差"是结构性的。
- [x] R3.2 评分走 `Search/AxisEvaluator.cs`（同一份装配、两份轴、逐副本相减），**目标函数是我方威力** `ΔPolicyPotency`——窗位一挪参考侧威力本来就会变，拿 Ratio 当目标等于让分母跟着候选动。预算与逐条读数写 `artifacts/search/response-<axis>.jsonl`。
- [x] R3.3 `--party=default|follow` 的**现状**：本条登记时只实现了 `default`；G3.3 已补上 `follow`（两侧对称铺自己那条轴的窗），`ProfileFingerprint` 因此升 `profile-v2`。G3.5 的判决见下。
- [x] R3.4 测试：`acr/test/AEAssist4.CombatRoutine.Fidelity/WindowPlacerTests.cs` 六条（原样落位恒在首位、窗长沿用轴、跨不可打段整条作废、越过时长作废、预算封顶、空轴无候选）→ 6/6。
- [x] **做完标志（部分）**：`solve response --axis=m1s --fit=reference-101 --select=reference-101 --copies=5 --budget=6 --shifts=0,5000,10000 --cycles=120000` 端到端跑通，逐条读数落在 `artifacts/search/response-m1s.jsonl`。
- [x] **R3.0（原阻塞项，已由 G3 关闭）**：`party-follow` 世界已经做出来了（G3.1–G3.4），而 `--party=follow` 下求解器的试读与 `default` **逐位相同**——支援窗只经 `DamageMultiplierFor` 乘进伤害，fitness 是原始威力，所以队友的 +15% 在目标函数里根本不存在。这不是"世界不够灵活"，是**尺子把这一项裁掉了**（G3.5，`acr/docs/ai-acr/negative-results.md`）。要动窗位先得换代目标函数（含队伍贡献的口径），不在本变更范围内。
- [x] **做完标志（判据改写）**：三个开发副本里 lindwurm / m1s 各跑过 `solve response`（窗位 +0.065 % p=0.7266、−0.213 % / −0.428 %），m2s 唯一开发集 `reference-102` 被封存、没有 fit 集；两轴全部 `written=no`。原判据要"产出三份候选窗口表"，G3.5 之后这个产物不该存在：A3「求解不劣于现状」以**不写文件、保持出厂应对轴**成立（无任一集成立地为负），故本项以不采纳收口，树里不新增生产 `responses/*.json`。

## R4 求解器：歌轴与窗头（复用 search）

- [x] R4.1 `SearchKnobs` 的现状：歌轴三切点（`SongCutLeadFirst/Second/Third`）、四个窗头槽位（`BurstHeadOffset*`）、绝峰两门槛（`ApexRagingRemainingMs/CooldownMs`）、两个排班容差（`SongCutWeaveLeadMs`/`BurstStepSkipGraceMs`）都能落进应对轴字段。
  **未开放**：`dotPhaseBlacklist`（应对轴里是窗口表，`search-space.json` 没有对应旋钮；解它等于解 DoT 黑名单区间，属另一类搜索）。
- [x] R4.2 `ChampionLoop.Run` 的 `start` 参数就是外部起点（`solve response` 传 `PolicyAssembly.Default`，`search run` 传 `--champion` 或出厂）：循环里 `champion = start`，每条 trial 的 Δ 都相对**当时的冠军**，所以日志第一行天然是"相对起点"的第一个读数。
- [x] R4.3 `solve response` 串起两段：① 窗位（`AxisEvaluator`）→ ② 装配（`PairedEvaluator` 的 `axisFile` 把世界钉在 ①的冠军轴上）。第二段默认开启（`--no-solve-assembly` 可关）；①一条都没过闸时**保留原轴的窗**继续跑 ②，因为这个世界挪窗只会与固定周期的队友增伤错位（R3.0）。写文件的判据是"两段各自成立"：`adopted = 窗位过闸 || 装配有接受项`；`--verify` 读的是**合并后**的"解出的轴 + 解出的装配"对"原轴 + 出厂装配"。
- [x] R4.4 测试：`acr/test/AEAssist4.CombatRoutine.Fidelity/ResponseSolveOptionTests.cs` 四条（拼错开关被拒、缺 `--generated-on` 被拒、封存集当 fit 被拒、`--no-solve-assembly` 不被当成未知开关）→ 与 `WindowPlacerTests` 六条一起 10/10。
- [x] **实测（m1s 轴，`--fit=reference-101 --select=reference-101 --copies=5 --threads=8 --budget=14 --shifts=0,5000,10000 --cycles=120000`）**：
  `solve trial shift=+0` fitMedian **−0.410%**（p=1，2 正 3 负，decisionChanges=5）→ reject；`shift=+5000` **−0.850%**（2 正 3 负）→ reject；`solve windows none … keeping the axis windows`；第二段 `accepted=0 evaluations=14 converged=no hash=e1b58607…`；`written=no`（两段都没有证据）。日志 `artifacts/search/response-m1s.jsonl`，stdout `artifacts/reports/solve-r4-m1s.log`。
  读法：R3.0 与"排班旋钮已饱和"这两条在同一个轴上同时出现，`solve response` 现在能**如实报空**，而不是把负收益写成文件。
- [x] **做完标志（判据改写）**：原判据要"三份应对轴文件进树 + `--verify` 三轴读数"。两段都没有接受项（窗位段 `solve windows none`、装配段 `accepted=0`），所以 `written=no` 是判决本身而不是缺步骤：A3/A4 的"不劣才写入"以**不写入**满足，出厂应对轴仍是 R5 迁移出来的那一份（歌轴/窗头与 `SchedulePlan.Default` 同值）。等目标函数换代后再让求解器写文件，见 R3.0。

## R5 副本轴瘦身（schema 3）

- [x] R5.1 **副本轴文件**不再带 `burstWindows`：`TimelineScheduleReader.Read(..., allowBurstWindows)` 默认拒绝该键并给迁移提示；`FightScheduleFile.CurrentSchemaVersion = 3`。
      **与设计的一处偏差（已定，写在这里备查）**：`TimelineSchedule.BurstWindows` **留在内存快照里**，由加载方 `TimelineResponseWindows.Bind` 从应对轴贴回（新增 `TimelineSchedule.WithBurstWindows`）。
      理由：包"不读文件"，`CombatTimeline`/`BardTimeline`/`BardStateProjector` 与 `ProfileFingerprint` 全都不用改，三轴读数才能逐位不变；代价是"文件分两档、内存一份"这条约定要写进契约文档。
- [x] R5.2 六份 shipped 轴（`lindwurm`/`m1s`/`m2s`/`m3s`/`m4s1`/`m4s2`）改成 schema 3，并在同目录 `responses/<id>.json` 落下应对轴（窗口取自迁移前的轴，排班取出厂 `SchedulePlan.Default`，`solver.name = migrated-from-schedule-schema-2`）。产出方式是临时的迁移测试（算 `BardResponseHash.Of` 后写文件，跑完删除）；三份工程（Trainer / Fidelity / AcrTests）的 csproj 补 `responses/*.json` 的复制规则。
- [x] R5.3 消费面：`FightScheduleFile.Load` / `LandscapeSource.FromFile` / `EncounterTimelineLoader.Load` 都按"同目录 `responses/<文件名>.json`"贴回；`BardSongCycle.TryCycleFromBurstWindows` 与 `BardTimeline.BurstAllowanceAt` 读仍是同一份内存快照，不改签名。
- [x] R5.4 文档与工具同步：`docs/contracts/fight-schedule.md`（schema 3 + 新增「两份文件」节）、`docs/combat-routine-timeline-format.md`（宿主文档 schema 3）、`docs/architecture.md`、`FflogsV2ScheduleDraft` 不再写 `burstWindows`、`ContractsSurface.txt` 重生成。
- [x] R5.5 测试：`FightScheduleFileTests`（schema 2/4 拒、副本轴里出现 `burstWindows` 拒、应对轴窗口贴回、指纹对不上整份拒）、`FflogsV2ScheduleDraftTests` 改 schema 3、宿主 `EncounterTimelineLoaderTests` 与模拟器 mock 升 schema 3；全绿：AcrTests 1312 / Fidelity 262 / 宿主 699。
- [x] **做完标志**：两半 `dotnet build` 0 警告 0 错误；三轴 `eval scenario --copies=20` 与 `after-p21.json` **逐位相同**（`Median` 1.0166953487151624 / 1.0776034560486218 / 1.070726553652932，`PolicyPotency` 1 632 455 / 2 302 730 / 2 125 265，`ReferencePotency` 1 601 160 / 2 094 550 / 1 985 885）。

## G3 队友跟着我们爆发（`party-follow`）

- [x] G3.1 `SimulatedSupportWindow`（绝对时刻表）+ `SimulatedPartySpec.SupportWindows`（可选，非空时周期字段不参与支援相位）；`SimulatedCombatWorld.PartySupportActive` 判表。
- [x] G3.2 `ProfileFingerprint` 升 `profile-v2`（`support-window-count` + 逐窗起止）⇒ 全部 `profileHash` 换代（出厂 `b1bdd216…` → `932750b7…`）；出厂剖面行为逐位不变（三轴 `ReferencePotency` / `PolicyPotency` / `Median` 与 `after-p21.json` 完全一致）。
- [x] G3.3 接线：`TrainingWorld.Create(party:)` / `ScenarioRunner.Run(party:)` / `PairedScenarioCommand.RunOne(party:)` / `AxisEvaluator.Evaluate(partyFollowsAxis:)`；`solve response --party=follow`（两侧对称铺自己那条轴的窗，默认 `default` 保持原读数）。
- [x] G3.4 测试：`SimulatedPartyModelTests.AnAbsoluteSupportWindowTableReplacesTheCycle`（表内开、表外关、周期窗不再生效）、`ProfileFingerprintTests.TheSupportWindowTableChangesTheFingerprint`（换窗/换顺序/换数量都换指纹、文本行名）。
- [x] G3.5 判决（写进 `acr/docs/ai-acr/negative-results.md`）：`--party=follow` 下求解器的试读与 `default` **逐位相同** —— 支援窗只乘伤害，而 fitness 是原始威力，所以"队友跟不跟着我们爆发"在目标函数里不可观测。**窗位优化到此为止，除非把目标换成含队伍贡献的口径。**

## R6 验收与记录

- [x] R6.1 三集 20 副本配对：现状 vs 全新应对轴。实际做法是**先跑求解器**（`solve response` 两段）看它能不能解出比现状更好的轴——结果 lindwurm `+0.065 %`（p=0.7266）、m1s `−0.213 %`/`−0.428 %`、装配段零接受、m2s 无 fit 集，**全部 `written=no`**；判据与理由写进 `acr/docs/ai-acr/negative-results.md` 的「应对轴求解器的首轮判决」。结论：现状窗位已对齐，窗位在当前世界（固定周期支援窗）里不是可优化量。
- [x] R6.2 `acr/docs/ai-acr/targets-and-timeline.md` 与 `acr/docs/ai-acr/README.md` 补"两份轴"的入口说明。
- [x] R6.4 副本切分式第二道闸（原 R3.4 的实质部分）：`PairedEvaluator.Evaluate(offset:)` / `AxisEvaluator.Evaluate(offset:)` / `ChampionLoop.Run(fitOffset:, selectOffset:)` / `solve response --fit-offset=` `--select-offset=`；**默认就切分**——不给 `--select` 时 select 集取自 fit 集、偏移 `+copies`，即 fit 看 rank 序前 N 份、select 看接着的 N 份，两批读数的副本互不重叠（重叠直接退出 2）。实测（`--copies=8`，两个偏移各自 `8` 份）：lindwurm fit 中位 `−0.030 %`（p=0.7266、3 正 5 负）、m1s `+0.025 %`（p=1、4 正 4 负）/`−0.493 %`（`shift=+5000`），**仍然没有窗位通过 fit 闸** ⇒ 与 R6.1 同结论，且这次不是"裁判兼职运动员"。**m2s 仍然跑不了**：它不是缺第二道闸，是唯一数据集 `reference-102` 被封存（`GuardSet` 硬拒），切分只能在已解锁的集上做——要给它开闸得另取一批 m2s 开发集。
- [x] R6.3 封存集一次性验收：复核结果——`artifacts/fflogs-heldout/` 只有 `heldout-101/102/104` 三批，均已在一轮验收里消费完（`artifacts/analysis/heldout-acceptance.md` 2026-11-19 段），没有未消费批次，故本项无新增读数；复核记录追加到该文件「2026-11-20 复核」段。

## 顺序与依赖

```
R1 ──▶ R2 ──▶ R3 ──▶ R4 ──▶ R5 ──▶ R6
      （R2 后行为必须逐位不变，是后面所有判决的基线）
```
