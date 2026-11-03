# AEAssist4.BardAI.Fidelity — 事件级保真度（B0.5 桩，B6 落地）

B6 的重放工程：把日志动作重放进模拟世界、逐事件对账，回答「世界与日志差在哪」。B0.5 只有两条门禁：**Data 的引用边界**与 **Codegen `--verify` 空输入 smoke**；没有重放逻辑。`net10.0-windows`、`Platforms=x64`，xunit v3（版本与 `AEAssist4.CombatRoutine.Tests` 一致）。

## 目录

- 直属 `DataBoundaryTests.cs`：两条边界断言——`AEAssist4.BardAI.Data` 的程序集引用 ⊆ BCL 白名单；csproj 源码无 ProjectReference、`Compile Include` 只指向自己目录。另断言入口类型公开。
- 直属 `CodegenVerifyTests.cs`：`Codegen --verify` 的空输入 → 0、生成物缺失/手改 → 1。
- 直属 `FactsReconciliationTests.cs`：`GeneratedFacts` 与 `SimulatedActionSpecs.BardDefaults` 全字段对账、`BardJobFacts` 常量相等。
- 直属 `FactsDotClockTests.cs`：日志事实的 DoT 全局时钟证据。
- 直属 `AxesConsensusTests.cs`：C1/C2 机器共识轴——可选中状态机、逐秒投票与低置信度、1 秒洞合并、人工轴 ±1000 ms 配对、两跑逐字节相同、`brd-axes-v1` 字段形状。
- 直属 `PartyBuffsTests.cs`：C3 队友 buff 相位——队友 / 自己 / 未知源归类、缺 `removebuff` 的战斗结束收口、nearest-rank 分位、两跑逐字节相同、`brd-party-buffs-v1` 字段形状。不读真实缓存，不重复轴测试。
- 直属 `DirectWorldReplayTests.cs`：重放器的**排队重试语义**三条——踩在 GCD 中间记录的一发 oGCD 要等**动画锁**而不是等 GCD 转好（`AnOgcdRecordedInsideAGcdWindowIsNotMadeToWaitForTheGcd`，断言落在 1 600–2 000 ms）、GCD 自己仍要等 GCD 转好（`AGcdRecordedBeforeTheGcdIsUpStillWaits`）、动画锁没有一起放宽（`TheAnimationLockStillBlocksAnOgcdEvenWithTheRelaxedWait`，`QueuedMs > 0` 且不早于 1 600 ms）。变异读数：把等待量改回两条 lane 共用的 `max(剩余 GCD, 复唱)`，前两条同时红。这三条钉的是一条**曾经吃掉 8 个百分点 recall** 的规则，而症状只是"晚了半秒"、在报告里只表现成"没在 100 ms 内对上"。
- 直属 `AddTargetTests.cs`：小怪落点单目标 DoT 动作（7406/7407/3560）落点测试，不设开关时不挪动，防止为匹配把 add 合并为 boss。
- 直属 `SecondTargetTests.cs`：第二敌对落点路由精确性（只认 `boss2`），换算表只给第二落点用，不设开关时不挪动，防串目标。
- 直属 `TargetClassificationTests.cs`：参考序列 target 分类（`FflogsSequenceImporter.ClassifyTarget`）及 null 回退。
- 直属 `FflogsOfflineReadTests.cs`：`fflogs-v2-*` 的离线读缓存路径，缓存命中时不读凭据、未命中退出码 2。
- 直属 `FidelityCastLedgerTests.cs`：计划 §4.1 的行级 cast 对账表守恒、行级证据挂载与两跑逐字节确定性。
- 直属 `FidelityCertificationTests.cs`：R1.4 认证门自身判据（四态推导、UNTESTED 非通过、分母为 0 不补 0）。
- 直属 `FidelityCertificationBuilderTests.cs`：R1.4 认证项换算规则与真实分母核验（防偷换分母）。
- 直属 `FidelityStrictMatcherTests.cs`：R1.4 严格外部认证匹配器（动作/目标/类型一对一配对、双向报遗漏、禁止逐 parse 搜索时间偏移）。
- 直属 `FidelityGateTests.cs`：B6 对齐器与门的单元测试——DoT 窗口 ±1 跳容差与失败归因、add 窗口排除、buff 刷新不切段与 cast 锚点、阈值文件校验、identity / shift300 控制组、两次测量报告逐字节相同。它引用 Trainer（测量与报告实现），合成数据集只写临时目录。**`TheReaderCollectsEverySelfAppliedStatusTheWorldModelsNotJustBattleVoice`** 钉日志侧读取器的范围：技能表建模的每个自身状态（125/128/2692/2964/3861/3862/3863 + 三首歌）都要真的产出区间，不能被判成 `unmodelled` 只计数——`IsModelledBuff` 改回硬编码 4 个时它报 `Expected: [128, 141, 3861] / Actual: [141]`。
  直伤那一半在同一个文件里另有四条：`TheDamageReaderKeepsDirectHitsAndAutoAttacksOnSeparateTracks`（直伤留在原始 `guid` 空间、DoT 伤害仍归 DoT、自动攻击走独立通道）、`ADirectHitIsMatchedOnItsCastAnchorNotOnTheDamageTimestamp`（**锚到 cast 而不是 `damage.timestamp`**；同一夹具传空锚点必须判成没对上）、`AnActionTheWorldDoesNotModelIsNamedInsteadOfCountedAgainstIt`（`Unmapped` 是**逐事件列表**不是计数，按动作汇总的是 `UnmappedByAction`）、`OneWorldHitCannotBeReusedToMatchSeveralLogHits`（贪心配对一条世界事件只配一次）。变异读数：`AnchorOf(...)` 换成 `entry.AtMs` ⇒ 第二条红；`IsAutoAttack` 短路 ⇒ 第三条红；`IsDot` 只认状态 id 不认 `1_000_000 + statusId` ⇒ 第三条红。
- 直属 `Top20ScoreTests.cs`：R0.3 计分尺子的合成样本门禁——手算 ratio of means、完全相等的样本不给优效、重复种子不增加有效样本、种子梯子缩不小按 report 聚类的区间、门判在聚类下界而不是点估计、未取整阈值拒绝 0.979999、KPI 按方向取上下界且 `referenceRelative` 容差在同一次重采样上重算、Holm 单调且 `--primary-fight` 跳过校正、缺一侧的行落排除而不是补值、环境哈希不符让 `paired-identity` 失败、无误差证书只发 in-model、两次运行 `settingsHash` 相同、单侧下界不是两侧下端的改名、命令用法错误与必守门失败退出码。
- 直属 `Top20AuditTests.cs`：R0.1/R0.2 冻结清单的合成语料门禁——完整 parse 建行与 10 条必守门、缺 `events.jsonl` 落排除而不是补 0、稀疏 `combatantinfo` 让 substats 保持 `unknown` 且带 reason、重复缓存按动作序列身份选对副本、同 report 多场共用一份分组与划分、两跑逐字节相同且从不读 `.token.json`、`--out` 落进语料 / 未知 `--set` / 缺 `--source-commit` / schedule 与常量不符四种失败面。
- 直属 `Top20BoundaryTests.cs`：R0.4 任务边界的文档—工程对账——「源码 owner 矩阵」逐工程与 `<Compile Include>` 反解结果相等，「共享源码树不是工程」断言 `AEAssist.ACR.Shared` 下没有 `.csproj`/`.props`/`.targets`，「逐符号删除清单」每个符号在 `src` 下真有声明且类别与阶段在冻结集合内——**证据格写了「已删（阶段）」的行反过来要求 `src` 下找不到声明**（只改文档不删代码、删了代码不改文档，两边都会红），「必测项证据」只能四态且引用的证据文件真实存在、R1–R6 的行不许写成 PASS 或 NOT-APPLICABLE，「未决决策」每行带阶段、证据来源与已定/进行中/未决。
- 直属 `Top20EnvironmentTests.cs`：R1.3 逐 parse 环境事件证据折成不可变 `EnvironmentSpec` 的语义测试。

## 直属类型

`AddTargetTests`、`AxesConsensusTests`、`CodegenVerifyTests`、`DataBoundaryTests`、`DirectWorldReplayTests`、`FactsDotClockTests`、`FactsReconciliationTests`、`FflogsOfflineReadTests`、`FidelityCastLedgerTests`、`FidelityCertificationBuilderTests`、`FidelityCertificationTests`、`FidelityGateTests`、`FidelityStrictMatcherTests`、`PartyBuffsTests`、`SecondTargetTests`、`TargetClassificationTests`、`Top20AuditTests`、`Top20BoundaryTests`、`Top20EnvironmentTests`、`Top20ScoreTests`。

## 引用

- `test/AEAssist4.Simulation`：B6 重放的对象（B0.5 不调用）。
- `tools/AEAssist4.BardAI.Data`：被边界测试断言的那个程序集。
- `src/AEAssist4.BardAI.Codegen`：只为在进程内调 `Program.Main(["--verify", ...])`；不是数据边界的一部分。
- `tools/AEAssist4.BardAI.Trainer`：B6 的测量/对齐/报告实现；测试直接调它的纯函数与 `BuildReport`（`InternalsVisibleTo`）。
- `src/AEAssist.ACR.BardAI`：只以 `Aliases=bardai` 引用，避开与世界同名的 `AEAssist.ACR.Shared` 生成类型。

## 本地约定

- 测试只碰 `TemporaryDirectory` 风格的临时目录；不读真缓存、不写 `artifacts/`。
- `Codegen --verify` 的输入目录由测试自己建；默认目录 `artifacts/codegen` 是否存在不影响测试。
- B6 的重放断言在这一层：`FidelityGateTests` 用合成数据集跑 `FidelityFightRunner`（不读真实 artifacts），并把报告 JSON 两跑对比。

## 验证

```powershell
dotnet build test/AEAssist4.BardAI.Fidelity
test/AEAssist4.BardAI.Fidelity/bin/x64/Debug/AEAssist4.BardAI.Fidelity.exe -noColor
```

CI 用 `dotnet test test/AEAssist4.BardAI.Fidelity -c Release -p:Platform=x64`；本机 vstest testhost 不可用时用上面的 in-process runner（TMP/TEMP 指到工作区）。
