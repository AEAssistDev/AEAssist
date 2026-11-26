> 回答什么问题 / 读者 / 不回答什么：回答「从定职责到进游戏验收」之间有哪些固定阶段、每个阶段的入口产物与退出判据、哪一段必须先做、哪些方向已经关闭；读者是改包、改训练器、接新职业的人；不回答具体公式（见 [valuation.md](valuation.md)）与命令背后的机制（见 [verification.md](verification.md)、[tuning.md](tuning.md)）。

> 本文写**当下**的形态：L1 闭式算术 + 显式策略数据（`SchedulePlan` 排班项 + `BardPolicyParameters` 标量），没有可训模型。只写阶段与判据，不引用行号；实现位置见各专题文档。
>
> 骨架是职业无关的，数值不是：三首歌、两条 DoT 都是诗人这一份实现的取值。机工、舞者这类没有歌也没有 DoT 的职业走同一套阶段，差异集中在「排班项怎么切、哪些分母不存在、硬项换成哪一条」——见「没有歌、没有 DoT 的职业怎么套」。

# 流程的形状

一句话：**先把「能学的只有一处」钉死，再把世界、外部事实、尺子依次做成可复现的，然后才训那唯一一处，最后用门禁与真机读数证明它没退化。** 顺序不能换——尺子是可训面的前置，可训面是数据的前置，数据是世界的前置。

| 阶段 | 入口产物 | 出口判据 | 现行出处 |
|---|---|---|---|
| S0 定职责 | 一条要新增/修改的判据 | 「判据归属」表里恰好一行、恰好一层 | [decision-path.md](decision-path.md) |
| S1 世界与事实 | 职业的量谱/动作/状态在模拟世界里成立 | 世界对账、探针行与时间轴字段都有测试；事实与代码对账 | [simulation-add-a-job.md](../../../docs/simulation-add-a-job.md)、[brd-facts-v1.md](../contracts/brd-facts-v1.md) |
| S2 外部事实 | FFLogs v2 缓存 | 数据管道五组断言全绿；清单缺失项带 `reason` | [DataPipeline/AGENTS.md](../../tools/AEAssist4.CombatRoutine.DataPipeline/AGENTS.md) |
| S3 尺子 | 场景分区 + 目标函数 + 门槛文件 | 同 seed 逐位一致；`Selection` 有可比基线 | [objective-v4.md](../contracts/objective-v4.md)、[evaluation.md](evaluation.md) |
| S4 训练 | 排班项与标量 | held-out `R` 中位 ≥ 1.0；报告哈希可复算 | [tuning.md](tuning.md) |
| S5 验收 | 一次改动 | 六道门全过；等价基线逐位相同 | [verification.md](verification.md) |
| S6 真机 | 一份 Release 构建 | 探针与裁决寄存器读数自洽 | `field-testing.md` |
| S7 版本升级 | 新客户端数据 | facts 重算 + 阈值按机械规则重钉 | [brd-fidelity-v1.md](../contracts/brd-fidelity-v1.md) |

三条贯穿全程的硬约束：

1. **事实形式只有三种**：代码事实（符号名 + 文件）、命令读数（现取，不落文档）、测试断言。写不进这三种的句子，删掉或改写成其中一种（[README.md](README.md)「事实形式」）。
2. **单一出处**：同一事实只在一处定义，别处给链接。门禁命令与取舍只以 `combat-routine-release-baseline.md` 的「CI」一节为准。
3. **口径变了历史读数就不可比**：目标函数、分母、门槛的定义是定义级的决定，改它等于把之前所有读数作废，必须与门槛文件同一次改。**v4 生效点（2026-11-26）**：分子从「威力 × 增伤」换成「威力 × 增伤 × 期望发动率」，v3 与 v2 的全部 objective 读数同时作废（见 [objective-v4.md](../contracts/objective-v4.md)、`negative-results.md`「S12」）。

# S0 定职责：先决定哪一部分能被训练

这一步不做完，后面每一步都会把「调参数」当成「改策略」。判据归属表（[decision-path.md](decision-path.md)「判据归属」）的规则是**一条判据只归一层**，归错的两种典型症状是「把确定性换成噪声」与「mask 藏在常量 0 里」。

- **可训面是策略数据，不是模型**：时机类的判据（开爆发、开歌、上 DoT）落成 `SchedulePlan` 的排班项与 `BardPolicyParameters` 的标量；数值来自公开攻略与实测读数，每轮由 V2 替换值而不是改代码分支。**排班项是本包的切法，不是流程的前提**：歌与 DoT 占掉其中大头，换一个没有这两样的职业要重切排班表，但「一条判据只归一层」这条规则不换（见「没有歌、没有 DoT 的职业怎么套」）。
- **L1 不可训**：收益是闭式算术（直伤 + DoT 差值 + 灵魂之声存量），候选域的门都是带明确读数来源的硬判据。生产侧没有可调参数集，训练器也没有 `--weights` / `train` / `bundle`。
- **玩家意图、产品行为、环境事实、协议**各有归属：关爆发/关 DoT/禁用名单、死亡期间保持开关、时间轴窗禁、每周期至多两发 oGCD。这些都不学。
- **安全层是改判，不是加价**：`BardSafetyPolicy` 命中时直接把选择换成它指定的动作。做成增益项会让它与爆发箭竞争，实测把大批 GCD 从 220 威力换成 100 威力（读数见 [decision-path.md](decision-path.md)「判据归属」）。
- **防御类零威力 oGCD 不训练**：威力为 0，L1 的算术永远选不中；由血量阈值与副本轴 `command` 节点两条来源改判。

出口：要新增的行为在归属表里落成**一行**，并指明它落在哪一层。落不进任何一格，说明缺的是一层或一条门，而不是一个参数。

# S1 世界与事实：先把「世界说什么」变成唯一源

AI 训练的 ACR 不读游戏，只读模拟世界。世界先得能被复现，读数才有意义。

- **新增职业**走 `simulation-add-a-job.md` 的步骤：新建职业包、实现 `IJobWorld`/`IJobClient`/`IJobPack`、事实与探针行、测试。验收硬项：世界对账、探针行、时间轴字段、`--ai-run` 读数不退化、全量测试通过。
- **职业事实只有一个源**：诗人包里的 `BardJobFacts`。机读形态是 `artifacts/codegen/facts.json`，`Generated/Facts.g.cs` 由 Codegen 写进包，**不手改**。
- 改动作表或量谱后的固定两步（顺序不能反）：

  ```powershell
  dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json
  dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
  ```

- `GeneratedFacts.FactsHash` 一变，`test/AEAssist4.Simulation/Profiles/` 下 profile 的 `facts.factsHash` 必须同步，否则每个用 profile 的路径都抛 `ProfileNotCalibratedException`（训练器的 `Profile.RequireDeployable` 把它变成「拒绝启动」而不是静默降级）。
- 公共 AI 工程以 `Private="false"` 被包引用：包目录**只放单个 DLL**，不复制宿主共享程序集。

出口：事实与代码对账的断言（`FactsReconciliationTests`）绿，且 Codegen `--verify` 逐字节相同。这两条一起红了，说明有人手改了生成物。

## 连击数据来源

所有职业的真机连击状态必须由宿主逐帧从游戏客户端内存读取。宿主通过 `IMemApiAction.ReadCombo()` 采样 `ActionManager.Instance()->Combo`，将上一段动作 ID 和剩余毫秒发布到 `frame.Player.Combo`。ACR 选段和判断连击过期时，必须以这份快照为唯一依据。执行历史与动作确认可用于诊断。

`null` 表示读数不可用，空快照表示游戏当前没有有效连击。读数不可用时，暂缓依赖连击状态的动作选择。离线模拟由模拟世界填充同一快照，动作的连击规则由职业包声明。

# S2 外部事实：数据管道只读，且必须能冻结

模拟世界是「我们以为的战斗」，FFLogs 是「真的战斗」。两者的差必须可复现，所以数据管道是离线只读的：纯 BCL、禁引世界与业务程序集、零联网（下载器在训练器的 `fflogs-v2-*` 命令里）。

顺序固定：`fflogs-v2-fetch` 拿缓存（唯一联网的一步，点数制配额，缓存命中就不发请求）→ `data ingest` 归一成参考序列 → `data reference` 冻结成 `manifest.json`。复核侧另起一条：`data axes` / `data buffs` / `data facts` 分别复核共识轴、队友 buff 相位与 DoT 全局时钟，`data audit` 冻结清单，`data score` 在清单与结果之上算 ratio of means 与单侧下界。

**凭据是每个人自己的本地文件，不进仓库。** `fflogs-v2-fetch` 的 `--credentials=<path>` 读 `{"clientId": "...", "clientSecret": "..."}`；本仓的本地约定路径是 `config/local/fflogs.json`（`.gitignore` 已忽略 `config/local/`，`git status` 里看不到它）。换机器或新同事必须自己在 <https://www.fflogs.com/api/clients/> 建一个 Web API client（client credentials 流，只有这种能读 buff / damage / gauge 事件），把两项写进该文件；也可以改用环境变量 `FFLOGS_CLIENT_ID` / `FFLOGS_CLIENT_SECRET`（不传 `--credentials` 时只认这两个环境变量）。没有凭据时 `data ingest` / `data reference` / `data axes` / `data audit` / `data score` 与 `eval scenario` 都能照常跑——它们只读已落盘的缓存；只有重新下载（`fflogs-v2-fetch`）需要凭据。

四条读数据时的纪律：

1. **`--generated-on=` 必须显式给**，禁读墙钟；`data axes` 只读人工轴，不覆盖 `Schedules/`。
2. **缺失必须带具体 `reason`**，不许补 0 或填默认值——伪造的 0 会变成一条看起来通过的读数。
3. **参考集那一行才决定诗人身份**：缓存记的是下载那次挑的人，可能不是榜上那位，必要时 `--actor=` 覆盖。
4. **阈值是量出来的，不是定的**：相对门槛取同副本 top-20 的均值 `R`，`n ≥ 10` 才出，单侧只判「不劣于均值」。

## 数据集丢了怎么重建

`artifacts/` 不进 git，所以「参考集没了」是常态，不是事故。重建**必须用原始榜单快照**，不要重新取榜：榜单每天都在变，重取会让你起来的那套基线悄悄变了。三处现成的快照足够把 20 份原样复原：

1. `artifacts/fflogs-heldout/_work/rankings-<enc>-raw.json`：每行带 `report.code`、`report.fightID`、玩家名与服务器——它就是当初取榜那次的原样；
2. `artifacts/fflogs-heldout/_work/selection.json` 的 `skipped[]`：`reason: "dev-report"` 的条目就是开发集报告的原名单（连 `pos` 都在）；
3. `artifacts/fflogs/<set>/reference-sequences.jsonl` 里每一行的 `reportId` / `fightId` / `bardActorId`（只要还剩一份，就有全部身份）。

拿着这三样逐份 `fflogs-v2-fetch --report= --fight= --actor=`，再 `data ingest` → `data reference --min-parses=20` 即可。三条坑：

- **同名诗人要按施法数定夺**：国服同一场里挂同一个角色名的号不止一个（小号、同名朋友）。缓存里 `subType` 是**职业名**（`Bard` / `Summoner` / `Unknown`），`type` 才是 `Player`；训练器已按这两种形状挑人（`FflogsBardActorPicker`），但真出现两个诗人时它会拒绝猜并列出候选——这时用 `events(dataType: Casts)` 数施法，取有输出的那个，再显式 `--actor=`。
- **`data ingest` 会用缓存里的 meta 时长重写 `durationMs`**：榜单时长与 meta 时长不是同一个数（实测同一批 20 份差约 750 ms/份，整集均值 400551 对 401303）。若要与旧存档逐位可比，必须在 `ingest` **之后**把 `durationMs` 改回榜单时长再 `data reference`；改在 `ingest` 之前会被覆盖掉。
- **`data ingest` 会把 `rank` / `aDPS` / `rDPS` 写成 0**：这三栏是榜单侧的读数，`ingest` 只从缓存归一动作序列。重建后要按 `report.code|fightID` 从 `rankings-<enc>-raw.json` 回填——`FflogsReplayTests` 的保真度分母就是 `aDPS × 时长`，不填会让每条 parse 的比值恒为 0（读数报 `fidelity ratio 0.00000`）。
- **重放提交率必须一起看**：`eval scenario` 每集会打一行 `scenario replay set=… submitted=… dropped=… skipped=… total=… rate=…`。`submitted + dropped + skipped == total` 恒成立，`rate < 90%` 时那一集的 `aiRatio` 不能直接读（objective-v2 §6）。

出口：`FactsDotClockTests` / `AxesConsensusTests` / `PartyBuffsTests` / `Top20AuditTests` / `Top20ScoreTests` 全绿，且清单与计分报告都带 SHA256。

### m2s 轴上的开发集（`reference-102-dev`）

`reference-102` 是留出集，任何 fit / select 都不许碰它，于是 m2s 这条轴此前**没有可调集的副本**（`solve response --axis=m2s` 直接报「held-out set」）。补法是另取一批**同轴不同人**的 parse：

- 取 `encounter(id:102)`、`className/specName: Bard`、`metric: dps` 的榜单前 3 页（300 条），**剔除任何已有 `reference-sequences.jsonl` 里出现过的 `report.code`**（开发集与封存集共占用 120 个 code），按榜单名次顺序取前 20 份；
- 每份按 `subType == "Bard"` 找诗人（国服 `subType` 是职业名），`fflogs-v2-fetch --actor=` 缓存，施法数 < 50 的丢弃换下一名；
- 写成 `artifacts/fflogs/reference-102-dev/_identity.jsonl`（含 `rank` / `aDPS` / `rDPS`）→ `data ingest` → `data reference --min-parses=20` → 按 `report.code|fightID` 回填 `rank` / `aDPS` / `rDPS`。

这一批落在榜单 **ranks 22–60**，是比 top-20 弱的一批人，所以它的 R **绝对值不可与 `reference-102` 直接比**（实测中位 1.0895 对 1.0787），只在**逐副本配对 Δ** 里有意义。三个轴各自的开发集现在是 `reference` / `reference-101` / `reference-102-dev`（`ScenarioConstants.SolvableSets`），`reference-102` 与 `heldout-*` 仍然是「只许看答案、不许调参」的那一档。

# S3 尺子：先有可比读数，再谈训练

这一阶段的目标是「同一份改动，两次读数能比」。缺了它，训练只会产出无法复算的分数。

- **目标函数**：`ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120_000`，`RatedPotency = Σ 威力 × 增伤倍率 × e`，`e = (1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))`——直伤取结算当帧的率、DoT 每跳取施加那一刻锁进快照的率；**不含信念 / DoT 速度**（它们留在 `TotalExpectedDamage` 诊断账），即每 120 秒的计权威力；`ActiveMs` 已扣被迫空转；**没有塑形项**。聚合只按场景权重平均，不再二次折算。v3（只含增伤）与 v2（原始威力）的读数都不可比（公式与差异见 [objective-v4](../contracts/objective-v4.md)，旧契约存档在 [objective-v3](../contracts/objective-v3.md)、[objective-v2](../contracts/objective-v2.md)）。
- **场景分区不可混**：`Training`（11 场轮换）、`Selection`（5 场固定，唯一跨代尺子）、`HeldOut`（`mix5..8`，**永不参与选优**）、`Death`。`Selection` 的权重是 `2 : 1 : 1 : 1` 加 `lindwurm` 的 `1.5`。
- **封存集一次性**：`artifacts/fflogs-heldout/heldout-*` 每一批只许被整个消费一次（那是「没见过的轴」的唯一来源）；测过一轮就作废，下一轮要按 `artifacts/fflogs-heldout/README.md` 与本文「数据集丢了怎么重建」重新取一批，同一批不许二次选优。消费记录写进 `artifacts/analysis/heldout-acceptance.md`，现值同样不落文档。
- **判决口径是逐副本配对 Δ + 符号检验**：同副本重跑恒为 0，单副本 / 单集的 level 差只作诊断；判决看同一批 parse 上两侧逐副本 `Δ = R_cand − R_base` 的中位与符号检验（`--paired`，20 副本起，`k` 为负条数、双侧精确 `p`）。接受 = 三集合计为正且合计符号检验支持、无任一集成立地为负、机制能一句话说清，几个 bp 的真收益也收。**不再有固定 0.3% 的接受 / 拒绝线**：0.3% 低于 20 副本中位半宽（实测 0.38%–1.66%），拿它当「某集劣化」的判决线会把真收益和噪声一起挡掉；它只保留「单集 / 单副本读数不足此值时不单独下结论」的效应量下限用途（见 [tuning.md](tuning.md) 的「0.3 % 实测怎么读」）。
- **评估永不扰动**：`--perturb` 不是命令行开关，只由训练侧的 `EpisodeOptions.PerturbSeed` 打开；命令行传它退出码 2。
- **队友统一**：全局 `SimulatedPartySpec.Default`，每 120 秒一个支援窗 ``5s, 25s)`，增伤 ×1.15；没有按副本改写的分支。
- **KPI 只做审计**：24 条代理 KPI 全部 `judge = none`，只出读数与置信区间。判红只剩两条与代理无关的安全硬项：`control-violations > 0`、`dot-uptime < 0.95`（该场没关 DoT 时）。
- **只读归因列不是判据**：`eval scenario` / `--paired` 报告里 `Replicas[].Attribution` 的逐动作 / 逐客观时间片拆账（`PolicyAttribution`，2026-11-23 S8 落地）与 24 条 KPI 同级，`judge = none`；逐副本 `Σ 逐动作 Δ = Σ 逐窗 Δ = 整场 ΔPotency` 只用于把整场差值定位到具体格，判决仍按上一条的整场配对 Δ + 符号检验，不拿单格 Δ 替代。见 `workflow.md:211`（换信息通道不换函数类、不作废基线）与 `negative-results.md`「S8」。
- **`eval` 默认不设门**：不给 `--fail-below` 时分数打完仍 exit 0。看到分数不等于过门，这一点在脚本里最容易错。

出口：同 seed 两次运行逐位一致；`Selection` 有一份可 diff 的基线；门槛文件落盘成 `brd-thresholds-v1` 并进 git。

# S4 策略数据：从"训模型"改成"写数据"

策略面是显式数据，没有可训模型：歌轴顺序、爆发窗头之后的开关排班与绝峰箭暂缓条件落成 `SchedulePlan` 的排班项（药水时点不在排班面，由起手期望判）；PP 攒层是**默认开启的职业机制**（`Decision/PitchPerfectHoldRule.cs`，接在 `GreedyCandidates.Collect`），不是可调旋钮；碎心箭充能保留、DoT 刷新提前量、九天偏移上限都带随时间变化的比较项，由收益算术直接算，不落成参数——参数表只留三个执行面容差（`SongCutWeaveLeadMs` / `BurstStepSkipGraceMs` / `SongCutRetryMs`）与一个可选排班项 `WindowTailDot`。何时 AoE、何时刷新第二条 DoT 由已有闭式算术回答。硬规则：V1 不新增 `if` 分支，攻略含糊的参数给搜索区间，不许猜；必须存在的机制直接默认开启，不做成开关。

```powershell
# 单副本重放：无指挥基线臂（报告 schema scenario-v1）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```

三条纪律：

1. **留出集必须显式传**：训练集是 `reference` + `reference-101`，留出集 `reference-102` 永不参与选优。
2. **删掉的判据不许凭记忆重写**：门的注释原文与实测读数在 `artifacts/analysis/gates-rationale.md`，参数与判据对照在 `artifacts/analysis/v1-policy-parameters.md`。
3. **一起改**：`BardAction` 序号（只追加、不重排）与驱动它的动作事实表。

出口：`eval scenario --allow-research` 的 held-out 中位 `R` ≥ 基线；策略数据落地后重测基线，历史 `R` 作废。

# S5 验收：六道门与一条等价基线

| 门 | 命令 / 判据 | 失败了说明 |
|---|---|---|
| 构建 | `dotnet build AEAssist4.sln -c Release` | 跨层引用或生成物断了 |
| 测试 | `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64` | 契约面、调度或场景退化 |
| 行为门 | `--ai-run` 六阶段全过（正常循环 / 关爆发 / 关 DoT / 禁用清单 / 热键定时抑制恢复 / 倒计时开怪） | 有阶段出不了手，或开怪前就开了爆发 |
| 恢复门 | `death-recovery` 全格通过，失败格退出码 1 | 死亡/复活后的相位恢复坏了 |
| 分配门 | Benchmark `B/frame`：超基线（相对 +20% 且绝对 +0.05）即退出 1 | 热路径多了分配 |

- 项目默认使用 `x64`，门禁命令也显式指定该平台。使用 `--no-build` 时，测试产物位于 `bin/x64/Release`。
- **宿主测试工程不在 `acr/AEAssist.ACR.sln` 里**：只构建 ACR 半边再对 `test/AEAssist4.CombatRoutine.Tests` 跑 `--no-build`，跑的是上一份 DLL——世界改过之后照样报全绿（2026-11-23 的 S1 换代与 C 归因两轮都踩过，见 `test/AEAssist4.CombatRoutine.Tests/AGENTS.md` 第 4b 条）。跑它之前必须单独 `dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`。
- **`--ai-run` 必须用 `Output/Release/` 的 DLL**：`Output/Debug/` 下的同名件可能是一份旧构建，跑它等于验一个没构建的版本。
- **等价基线**：`tools/bard-baseline.ps1` 冻结 18 份 trace（6 个轴 × 3 个起手）+ 1 份 `Selection` + 1 份 `--ai-run`，按 `manifest.json` 重放并逐 case diff。判据三条：轨迹逐位相同（分数按 3 位小数比）、聚合读数容差 `1e-4`、行为门全过。**任何一片让轨迹变了，就地回滚，不解释成改进。**
- **本机串跑用 `artifacts/gate-run.ps1`**：`-Tier quick|std|full` 三档，档位定义、耗时与「跳过 Benchmark 何时安全」只以 [combat-routine-release-baseline.md` 的「本机与 CI 的两处已知偏差」一节为准，本文不抄。要点是：`std` 跳过 Benchmark，而碰了执行面、候选域、`PlannerState` 或投影就必须 `full`。
- **本机两处已知偏差**（不是代码缺陷，不改 `gate.yml`）：testhost 起不来时直接跑 xunit v3 in-process runner（`test/<工程>/bin/x64/Release/<工程>.exe -noColor`）；`%TEMP%` 不可写时把 `$env:TEMP` / `$env:TMP` 指到 `.tmp\ae4test`。

出口：六道门全过，且等价基线 `-Diff` 为空。只过测试不过基线，等于默认「轨迹变了也没关系」。

# S6 真机：离线读数到此为止

真机只回答两件离线回答不了的事：**动作真的放出去了吗**、**现场那一刻它在想什么**。

三条读数通道别混用：调试接口（只读 RPC）给「现在这个值是多少」与上一次裁决；`WORLD` 探针给「刚才那几秒发生了什么」；Simulator 给「同一段战斗离线怎么复现」。

装前与测后各一遍清单（`field-testing.md`）：构建产物的时间戳晚于最后一次改源码、日志第二行起有初始化行与 `buildUtc`、没有 `World probe is not registered`、有 `ACR heartbeat`、`Log/debug-rpc.json` 出现、`tools/debug-rpc-preflight.ps1` 打印 `ALL OK`。测完先看 `/snapshot` 的 `failures`，再看 `verdicts.lastSubmitFailure.code`（想动但没动），最后用 `tools/probe-report.ps1` 与模拟器那份并排对照。

手边没有跑着的宿主时，`tools/debug-rpc-preflight.ps1 -SelfTest` 会临时起一个 `--combat-run` 模拟器当靶子（结束时还原 `%TEMP%\AEAssist4Sim\config.json`），能把发现文件、令牌、四个端点与错误码这一层先验掉；`ALL OK` 只证明端点面自洽，不替代上面那四项木桩。

出口：2–3 分钟木桩覆盖正常循环、断歌、切目标、出射程四类；日志里 `Framework update ... threw` 与 `OnUpdateFrame error` 均为 0。

# S7 版本升级：补丁不是重启，是重算

客户端补丁会改 action / status / item ID、replacement、冷却、充能、范围、等级同步与量谱。升级流程固定为：

1. 核对 `BardActions` 与 `SimulatedActionSpecs`，重跑 `facts-export` 与 Codegen，同步 profile 的 `factsHash`。
2. 重跑完整 Bard matrix（含 `--ai-run` 与 `death-recovery`）。
3. 重钉阈值——**两套规则别混**：
   - **棘轮（保真度）**：读数涨不改阈值；读数跌才按 `阈值 = floor(实测 − 2.0 pp, 0.1%)` 重钉，夹在 `[0.60, 0.99]`。
   - **认证**：`certification` 写死 99 / 95 / 95 / 100，四态 `PASS` / `FAIL` / `UNTESTED` / `NOT-APPLICABLE`；`UNTESTED` 使整场认证不成立，不能当通过。
4. 外部裁定的版本锚点一起重核：xivanalysis 的 `dawntrail` 分支提交 `f532855e635bdfb4211cec8128d582dadfdc6a75`（2026-09-25）与 [世界机制的外部核对表](../ffxiv-mechanics-crosscheck.md) 是同一棵树。
5. 想先看「版更第一小时」会发生什么，用 `tools/version-drill.ps1`：在一次性 worktree 里合成补丁（改一条威力、改一个 DoT 时长），走 facts 重算 → 保真度 → 相对门槛 → 出报告，live 树只多出一份 `artifacts/reports/version-drill/<tag>.md`，不碰 tracked 文件。2026-11-20 按当前执行面校准：`eval prices` / `eval utility` / `gate` 三条链已移除，演练的对应两段改成能力探测并按设计跳过，报告结论写「完成」。

出口：facts 哈希链（`facts.json` → `Facts.g.cs` → profile → 报告）自洽；阈值改动只有一条机械理由；认证八项没有 `UNTESTED`。

# 一次改动的循环

| 步 | 做什么 | 判据 |
|---|---|---|
| 1 | 在归属表定位：这条判据归哪一层 | 恰好一行、恰好一层 |
| 2 | 改代码；同时改 `BardAction` 序号与驱动它的动作事实表中的受影响者 | `BardAction` 只追加 |
| 3 | `artifacts/gate-run.ps1 -Tier quick` | 全绿 |
| 4 | 改决策面时补 `bard-baseline.ps1 -Diff` | 轨迹逐位相同 |
| 5 | 需要读数就现取：`eval --suite=selection`、`eval scenario --paired`、`fidelity`、`death-recovery` | 判决看逐副本配对 `Δ` 的中位与符号检验，单次 level 差只作诊断 |
| 6 | 碰了热路径跑 `-Tier full`；发布按 release-baseline 的门禁顺序跑 | Benchmark 逐档达标 |
| 7 | 同一次变更里改受影响的 `AGENTS.md` 与 `docs/` | 构建与测试绿 |

写进文档的读数必须带命令、日期、本机与场次；不写无出处的判断，不写演化史，不把同一读数抄两处。

# 已关闭的方向

负结果清单（[negative-results.md](negative-results.md)）的作用不是纪念，是**防止重开**。每组一句话就够：

| 方向 | 为什么不再试 |
|---|---|
| 权重与参数搜索（基因组、坐标搜索） | 搜到的是相位噪声，不是策略增益；生产侧没有可调参数集 |
| 终端价值与线性估值 | V 被时间特征吸收，解释得了状态水平、解释不了动作差——函数类上限 |
| 加长视界 / 全周期规划 | 亏损不在视界；拉长只烧算力，且下界近似误差放大到第一步 |
| 把「留 / 等」交给搜索 | 根因是窗内没得留、又没有周期承诺的通道；资格门是唯一挡住低资源乱交的东西 |
| 模型产物替代闭式估值 | 「已装载」不等于「已在用」；离线涨在线跌的签名是生产侧输入无界 |
| 反事实 DAgger | 样本里没有正例，逐轮退化；keep-best 只让落盘那版好一点 |
| 离线最优当前缀上界 | 离线最优序列的威力低于产线，连产线都追不上 |
| 资源门全量接进 L1 | 把「KPI 对齐」换成「少打」；只保留会白交存量的三类 |

判断该不该重开，看一条：**新证据是不是换了一个函数类或换了一条信息通道**。样本量、超参、视界长度、损失函数形状都不算新证据。

# 新职业怎么接

已抽到公共工程的直接引用，不要再抄一遍（[Trainer/AGENTS.md](../../tools/AEAssist4.BardAI.Trainer/AGENTS.md)「新职业复用边界」）：

| 复用 | 自备 |
|---|---|
| `CombatRoutine.Training` 的 `Host/`：执行宿主、100ms 帧推进、episode 分区与轨迹、配对统计、仓库根 | 包与 rotation 宿主（动作目录、resolver、plan 请求、状态投影） |
| `CombatRoutine.Training`：保真测量 / 严格匹配 / 施法 ledger / 认证 / CSV | 场景铺法与分区、KPI 与门槛、日志语料入口、CLI |
| `Contracts` 的 `Timeline/`：时间轴解析与通用查询 | 时间轴到职业语义的映射 |

`EpisodeSuite` / `LeadTimeAnalyzer` / `TrainingPerturbation` 直接依赖诗人状态，再往下抽只会把职业类型塞进公共层。新职业训练器**以本工程为模板复制命令与场景**，不追求一个能配置出任意职业的通用训练器。

没有歌、也不维持单体 DoT 的职业各阶段具体要换什么，见下一节。机工士已有 [单体手写基线](machinist-baseline.md)，其 AoE 技能毒菌冲击仍带 DoT。

# 没有歌、没有 DoT 的职业怎么套

机工、舞者的单体循环没有战歌，也不维护诗人式的常驻 DoT。**流程一个阶段都不少**，只替换与这两条机制有关的内容。机工的野火是按命中次数结算的窗口，单独验收。

**策略面之所以能共用一个出口，不是因为诗人有歌和 DoT，而是因为任何职业都有这两类决定。** 一类问「现在开不开一个持续窗口」，另一类问「存量满了要不要现在交出去」。歌是诗人的窗口，DoT 刷新与灵魂之声是诗人的存量。机工的量谱是热气、电能、过热标志与机器人计时（`MachinistGauge`），窗口落在过热与机器人上、存量落在电能与枪管上；舞者的量谱是灵光、羽翼、已完成步数、起舞标志与下一步（`DancerGauge`），窗口落在起舞上、存量落在灵光与羽翼上。排班项与参数集要自己切，`IPolicyProvider` 的接口形状与候选生成不动。

各阶段的具体差别：

| 阶段 | 必须改 | 可以原样用 |
|---|---|---|
| S0 定职责 | 排班项与参数集的切法（哪些时刻进 `SchedulePlan`、哪些数值进 `BardPolicyParameters`）；「安全层是改判」的那条要重新点出本职业的改判点 | 一条判据只归一层；收益算术不可训；玩家意图与协议不学 |
| S1 世界 | 新建职业包：写 `<Job>GaugeModel`——字段会不会随时间自己变决定 `TimeScope` 取 `None` 还是 `Timers`（今天只有诗人取 `Timers`）；实现 `IJobPack`/`IJobWorld`/`IJobClient`，由 `JobPackCatalog` 扫描注册；动作表作 `SimulatedActionSpec` 声明；Simulator 场景 | 世界机制与门禁结构；`Facts.g.cs` 只由 Codegen 生成 |
| S2 外部事实 | `JobProfile` 的 `JobStatusIds` / `JobActionIds` 两个 DTO 是诗人专属字段，必须改；`profiles/<job>.json` 新起一份 | `data ingest` / `data reference` / `data axes` / `data audit` 与职业无关；`--generated-on=` 显式、缺失带 `reason` |
| S3 尺子 | `FidelityProfile` 传空的 DoT 集合（全零分母），认证的 DoT 维度走 `NOT-APPLICABLE` 而不是删掉；`EpisodeScenario` 的 `DotBlocked` 换成本职业的对应锁；`Selection` 五场重排，**保住「一场自由 + 数场被锁」的结构**；KPI 的 Dot 段与「五条原则」按本职业的 xivanalysis 模块重取 | 目标函数形式、判定口径（配对 `Δ` + 符号检验）、评估永不扰动、队友统一、`eval` 默认不设门 |
| S4 策略数据 | 本职业的排班项与参数集；策略提供者的注入点 | 候选由约束集生成；`IPolicyProvider` 的接口形状；留出集永不参与选优 |
| S5 验收 | `--ai-run` 的 dot-off 阶段换成本职业的对应锁，凑不出就少一个阶段；`BardKpiGate` 的两条硬项换成同一性质的安全项 | 六道门的结构；`-p:Platform=x64`；等价基线逐位相同；`--combat-run` 下界 |
| S6/S7 | 只换探针要看的量 | 三条读数通道分工；facts 哈希链；棘轮的机械规则；认证四态 |

两条容易走偏的地方：

1. **硬项不能空着，也不能换个名字留着。** `dot-uptime ≥ 0.95` 之所以是硬项，是因为它非黑即白、不依赖代理指标。无 DoT 职业要重新找一条同性质的东西（机工：过热窗口内没打热消耗招、电能满层溢出；舞者：舞步被打断、灵光/羽翼满层浪费），而**不是**把 `dot-uptime` 删掉只留 `control-violations`。反过来，如果某个诗人的硬项在目标职业上找不到对应物，那它本来就该降级成 KPI（`judge = none`）——这判断必须在 S4 之前做完，训完再补硬项等于事后挑标准。
2. **五条原则的来源是诗人的裁定集，不是通用框架。** 判据优先级「五条原则 > xivanalysis 裁定 > 本仓实现」里，前四条的主要裁定来源是诗人那几份 xivanalysis 模块（`BuffWindows/BurstWindow.tsx`、`OGCDDowntime.ts`、`DoTs.tsx`、`RefulgentProcs.tsx` 等），第五条是本仓的外部控制。换职业要按目标职业的模块重取一遍，照搬会得到一套量不出来的指标。[evaluation.md](evaluation.md) 那张表是这一份职业的取值。

**门槛文件按职业一份，不复用。** `config/thresholds-<version>.json` 与 `config/fflogs-top20.json` 的 schema 名都带诗人前缀（`brd-thresholds-v1` / `brd-fflogs-top20-v1`），相对门槛的 `R` 也只在「同副本、同职业、n ≥ 10」时有意义。换职业是另起两份文件加一个 schema 名，不是把诗人的数字抄过去。

最短顺序：S1 的量谱与技能表 → S2 的 `JobProfile` → S3 的硬项与场景分区 → S4 的排班项与参数集。前三步任何一步没落地就去做数据，得到的分数解释不了。

# 命令速查

```powershell
dotnet build AEAssist4.sln -c Release                          # 1) 整体构建（ACR 包只由这一步产出）
dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64   # 2) 测试
dotnet Output/Release/Simulator/AEAssist4.Simulator.dll --ai-run            # 3) 六阶段行为门
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks   # 4) 分配门
openspec validate --all --strict                               # 5) 规格校验（本地手工）

dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research   # 单副本读数
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --all --generated-on=2026-11-13
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research --suite=reference --thresholds=config/thresholds-7.5.json
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search run --space=acr/config/search-space.json --generated-on=2026-11-19   # 自己和自己比（见 search.md）

powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Tag a0             # 采集等价基线
powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Diff -Against a0    # 对比
powershell -NoProfile -ExecutionPolicy Bypass -File .\artifacts\gate-run.ps1 -Tier std           # 本机门禁串跑
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1                # 真机装前自检
```

退出码统一是 0 达标 / 1 门禁未达标 / 2 用法或数据错误；`eval` 是这条例外的唯一一处——它默认恒返回 0，要门得显式给 `--fail-below`。
