# AEAssist4.CombatRoutine.Fidelity — 事件级保真度

重放工程：把日志动作重放进模拟世界、逐事件对账，回答「世界与日志差在哪」；另含 **Data 的引用边界**、**Codegen `--verify` smoke** 与数据管道门禁。

保留为独立工程的原因：它是唯一的逐事件重放门禁（CI 独立一步），删除等于放弃“世界能不能代表日志”的证据；测量/对齐/认证实现已抽到 `AEAssist4.CombatRoutine.Training`，本工程只留诗人场景、配置与断言。

## 目录

- 直属 `DataBoundaryTests.cs`：两条边界断言——`AEAssist4.CombatRoutine.DataPipeline` 的程序集引用 ⊆ BCL 白名单；csproj 源码无 ProjectReference、`Compile Include` 只指向自己目录。另断言入口类型公开。
- 直属 `CodegenVerifyTests.cs`：`Codegen --verify` 的空输入 → 0、生成物缺失/手改 → 1。
- 直属 `FactsReconciliationTests.cs`：`GeneratedFacts` 与 `SimulatedActionSpecs.BardDefaults` 全字段对账、`BardJobFacts` 常量相等。
- 直属 `FactsDotClockTests.cs`：日志事实的 DoT 全局时钟证据。
- 直属 `AxesConsensusTests.cs`：机器共识轴——可选中状态机、逐秒投票与低置信度、1 秒洞合并、人工轴 ±1000 ms 配对、两跑逐字节相同、`brd-axes-v1` 字段形状。
- 直属 `PartyBuffsTests.cs`：队友 buff 相位——队友 / 自己 / 未知源归类、缺 `removebuff` 的战斗结束收口、nearest-rank 分位、两跑逐字节相同、`brd-party-buffs-v1` 字段形状。不读真实缓存，不重复轴测试。
- 直属 `DirectWorldReplayTests.cs`：重放器的**排队重试语义**三条——踩在 GCD 中间记录的一发 oGCD 要等**动画锁**而不是等 GCD 转好（`AnOgcdRecordedInsideAGcdWindowIsNotMadeToWaitForTheGcd`，断言落在 1 600–2 000 ms）、GCD 自己仍要等 GCD 转好（`AGcdRecordedBeforeTheGcdIsUpStillWaits`）、动画锁没有一起放宽（`TheAnimationLockStillBlocksAnOgcdEvenWithTheRelaxedWait`，`QueuedMs > 0` 且不早于 1 600 ms）。变异读数：把等待量改回两条 lane 共用的 `max(剩余 GCD, 复唱)`，前两条同时红。这三条钉的是一条**会吃掉 8 个百分点 recall** 的规则，而症状只是"晚了半秒"、在报告里只表现成"没在 100 ms 内对上"。
- 直属 `AddTargetTests.cs`：小怪落点单目标 DoT 动作（7406/7407/3560）落点测试，不设开关时不挪动，防止为匹配把 add 合并为 boss。
- 直属 `SecondTargetTests.cs`：第二敌对落点路由精确性（只认 `boss2`），换算表只给第二落点用，不设开关时不挪动，防串目标。
- 直属 `TargetClassificationTests.cs`：参考序列 target 分类（`FflogsSequenceImporter.ClassifyTarget`）及 null 回退。
- 直属 `FflogsOfflineReadTests.cs`：`fflogs-v2-*` 的离线读缓存路径，缓存命中时不读凭据、未命中退出码 2。
- 直属 `FidelityCastLedgerTests.cs`：行级 cast 对账表守恒、行级证据挂载与两跑逐字节确定性。
- 直属 `FidelityCertificationTests.cs`：认证门自身判据（四态推导、UNTESTED 非通过、分母为 0 不补 0）。
- 直属 `FidelityCertificationBuilderTests.cs`：认证项换算规则与真实分母核验（防偷换分母）。
- 直属 `FidelityStrictMatcherTests.cs`：严格外部认证匹配器（动作/目标/类型一对一配对、双向报遗漏、禁止逐 parse 搜索时间偏移）。
- 直属 `FidelityGateTests.cs`：对齐器与门的单元测试——DoT 窗口 ±1 跳容差与失败归因、add 窗口排除、buff 刷新不切段与 cast 锚点、阈值文件校验、identity / shift300 控制组、两次测量报告逐字节相同。测量与对齐实现来自 `AEAssist4.CombatRoutine.Training`，日志读取与重放入口来自 Trainer；合成数据集只写临时目录。**`TheReaderCollectsEverySelfAppliedStatusTheWorldModelsNotJustBattleVoice`** 钉日志侧读取器的范围：技能表建模的每个自身状态（125/128/2692/2964/3861/3862/3863 + 三首歌）都要真的产出区间，不能被判成 `unmodelled` 只计数——`IsModelledBuff` 改回硬编码 4 个时它报 `Expected: [128, 141, 3861] / Actual: [141]`。
  直伤那一半在同一个文件里另有四条：`TheDamageReaderKeepsDirectHitsAndAutoAttacksOnSeparateTracks`（直伤留在原始 `guid` 空间、DoT 伤害仍归 DoT、自动攻击走独立通道）、`ADirectHitIsMatchedOnItsCastAnchorNotOnTheDamageTimestamp`（**锚到 cast 而不是 `damage.timestamp`**；同一夹具传空锚点必须判成没对上）、`AnActionTheWorldDoesNotModelIsNamedInsteadOfCountedAgainstIt`（`Unmapped` 是**逐事件列表**不是计数，按动作汇总的是 `UnmappedByAction`）、`OneWorldHitCannotBeReusedToMatchSeveralLogHits`（贪心配对一条世界事件只配一次）。变异读数：`AnchorOf(...)` 换成 `entry.AtMs` ⇒ 第二条红；`IsAutoAttack` 短路 ⇒ 第三条红；`IsDot` 只认状态 id 不认 `1_000_000 + statusId` ⇒ 第三条红。
- 直属 `Top20ScoreTests.cs`：计分尺子的合成样本门禁——手算 ratio of means、完全相等的样本不给优效、重复种子不增加有效样本、种子梯子缩不小按 report 聚类的区间、门判在聚类下界而不是点估计、未取整阈值拒绝 0.979999、KPI 按方向取上下界且 `referenceRelative` 容差在同一次重采样上重算、Holm 单调且 `--primary-fight` 跳过校正、缺一侧的行落排除而不是补值、环境哈希不符让 `paired-identity` 失败、无误差证书只发 in-model、两次运行 `settingsHash` 相同、单侧下界不是两侧下端的改名、命令用法错误与必守门失败退出码。
- 直属 `Top20AuditTests.cs`：冻结清单的合成语料门禁——完整 parse 建行与 10 条必守门、缺 `events.jsonl` 落排除而不是补 0、稀疏 `combatantinfo` 让 substats 保持 `unknown` 且带 reason、重复缓存按动作序列身份选对副本、同 report 多场共用一份分组与划分、两跑逐字节相同且从不读 `.token.json`、`--out` 落进语料 / 未知 `--set` / 缺 `--source-commit` / schedule 与常量不符四种失败面。
- 直属 `AiSharedBoundaryTests.cs`：ACR 边际——旧 `src/AEAssist.ACR.Shared` 树不存在；AI 只有 `Planning/` 且程序集名 `AEAssist4.CombatRoutine.Ai`；两个包的程序集名/输出目录是 `BardAI`/`MachinistAI`、宿主程序集走 `ProjectReference` 且 `Private="false"`；ACR 的 csproj 不出现宿主 dll 的 `<Reference>`/`HintPath` 与跨目录 `<Compile Include>`；宿主工程不引用 `acr/`（方向断言）。
- 直属 `Top20EnvironmentTests.cs`：逐 parse 环境事件证据折成不可变 `EnvironmentSpec` 的语义测试。

## 直属类型

`AddTargetTests`、`AiSharedBoundaryTests`、`AxesConsensusTests`、`CodegenVerifyTests`、`DataBoundaryTests`、`DirectWorldReplayTests`、`FactsDotClockTests`、`FactsReconciliationTests`、`FflogsOfflineReadTests`、`FidelityCastLedgerTests`、`FidelityCertificationBuilderTests`、`FidelityCertificationTests`、`FidelityGateTests`、`FidelityStrictMatcherTests`、`PartyBuffsTests`、`SecondTargetTests`、`TargetClassificationTests`、`Top20AuditTests`、`Top20EnvironmentTests`、`Top20ScoreTests`。

## 引用

- `test/AEAssist4.Simulation`：重放的对象。
- `tools/AEAssist4.CombatRoutine.DataPipeline`：被边界测试断言的那个程序集。
- `tools/AEAssist4.JobFacts.Codegen`：只为在进程内调 `Program.Main(["--verify", ...])`；不是数据边界的一部分。
- `tools/AEAssist4.CombatRoutine.Training`：通用保真测量/对齐/认证实现；本工程只放诗人场景与断言。
- `tools/AEAssist4.BardAI.Trainer`：诗人侧日志读取、重放与报告入口。
- `src/AEAssist.ACR.BardAI`：诗人包的动作目录与调优先验；职业事实在宿主的 `AEAssist4.CombatRoutine.JobFacts`，世界与包共享同一份类型。

## 职业 id

`Scenarios/brd-ids.json` 是测试用的职业 id 表，由 `JobIds.cs` 从输出目录加载；测试只引用语义名。换职业时换 JSON 与场景类，不改测量实现。

## 本地约定

- 测试只碰 `TemporaryDirectory` 风格的临时目录；不读真缓存、不写 `artifacts/`。
- `Codegen --verify` 的输入目录由测试自己建；默认目录 `artifacts/codegen` 是否存在不影响测试。
- 重放断言在这一层：`FidelityGateTests` 用合成数据集跑 `FidelityFightRunner`（不读真实 artifacts），并把报告 JSON 两跑对比。

## 验证

```powershell
dotnet build test/AEAssist4.CombatRoutine.Fidelity
test/AEAssist4.CombatRoutine.Fidelity/bin/x64/Debug/AEAssist4.CombatRoutine.Fidelity.exe -noColor
```

CI 用 `dotnet test test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64`；本机 vstest testhost 不可用时用上面的 in-process runner（TMP/TEMP 指到工作区）。

