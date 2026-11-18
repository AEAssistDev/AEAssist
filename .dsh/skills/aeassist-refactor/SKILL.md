---
name: aeassist-refactor
description: 对 AEAssist4 的 C# 代码做「删减 + 工程规范重构」时使用——引用/可达性统计找死代码，保真抽取真复用成员，不动点迭代删除，同步文档网与 AGENTS.md，精简注释，最后跑完整构建与发布门禁。适用于单个 ACR 包、训练器或全仓一视同仁的删减。
---

# AEAssist4 C# 删减重构指导

用途：把「只保留目前有用的代码」变成可复核、可回滚、行为读数不变的一次改动。**判据不是引用数，是「这条链路是否还接在生产/门禁上」**；每一步以 `dotnet build AEAssist4.sln` 零错误为最终 oracle。

先读 [AGENTS.md](../../../AGENTS.md) 与 [`docs/conventions/comments-and-i18n.md`](../../../docs/conventions/comments-and-i18n.md)，两者是硬约束。改动前建 goal + todo，把「删减口径」问清楚（见第 0 步）。

## 0. 先定口径（不要自己猜）

向用户确认两件事，得到明确答案再动手：

- **删减力度**：保守（只删零引用）/ 激进（连负结果研究链、只读探针、历史对照实现一起删，只留生产链路与发布门禁）。
- **范围**：只动目标包 / 全仓一视同仁（含测试代码，允许删未被断言引用的测试辅助类）。

历史读数、已关闭方向的实验实现、命令墓碑都属于「不再有用」；**文档里的历史归档只保留结论与读数，标清「实现已下线」**，不要把文档删掉。

## 1. 建立基线

```powershell
git status --short
dotnet build AEAssist4.sln -c Debug --nologo -v:q
dotnet build AEAssist4.sln -c Release -p:Platform=x64
```

记下当前 warning（区分既有 warning 与改动新引入的）、`--ai-run` 六阶段读数、`eval scenario` 的 held-out R、`eval kpi` 的 `gate rows=...`。**行为读数不变是比「编译过」更强的验收**。门禁命令与阈值只以 [`docs/combat-routine-release-baseline.md`](../../../docs/combat-routine-release-baseline.md) 的「CI」一节为准，不要凭记忆。

## 2. 三层扫描（从粗到细，各司其职）

工具在本技能的 `scripts/` 下；都是从 [`.dsh/codemap/index.json`](../../../.dsh/codemap/index.json)（MCP `mcp__codemap__codemap op=index force=true` 重建）取符号表、去注释/字符串后按标识符建图，**词法级、保守**：同名类型连到所有声明处，宁可多留。

| 层 | 脚本 | 回答什么 |
|---|---|---|
| 类型级 | `refs_stat.py` | 每个类型在全仓被引用几次，分 DEAD / ISLAND / LIVE |
| 文件级 | `roots_for_scope.py` + `reach.py` | 从根出发做传递闭包，范围内不可达文件 = 删除候选 |
| 成员级 | `member_dead.py` | 方法/字段/属性是否全仓只出现声明一次（`own<=1 且 outside<=0`） |

`roots_for_scope.py` 的根 = 「范围内声明的类型被范围外 `.cs` 提到」∪ 显式 `--extra` 根文件。库/CLI 没有单一 `Main`，必须把**反射入口**列进 extra：

- `IRoutinePackage` / `IDalamudPlugin` / `CoreEntry` / `*PackageEntry` / `*RotationEntry`
- `[Service]` / `[Module]` / `IFrameworkUpdate` 实现、源生成器注册目标
- `AssemblyInfo.cs`（`InternalsVisibleTo`）、扩展方法宿主（见第 5 条坑）
- 分析器 / 生成器（编译器按特性加载，没有代码引用）

`reach.py --scope <前缀> --roots-file <roots.txt>` 的输出里，带「范围外引用」箭头的候选说明还有别的工程在用，**先处理那些引用方**再删。

### 三类假阳性，删前必须逐条排除

1. **同名标识符碰撞**：`Count` / `Group` / `Outcome` / `Distribution` / `struct` 这类嵌套类型或常见词，会让闭包把研究文件误判成 KEEP。用「打印引用行 + 源码行」的脚本核对，不要只看计数。
2. **只出现一次的扩展方法宿主**：`internal static class EpisodePolicyOptions` 提供 `ToPolicyOptions(this EpisodeOptions ...)`，类型名只在声明处出现一次，词法统计判 DEAD，删掉后 6 处 `CS1061`。**删「只出现一次的类型」前必须查它是不是扩展方法宿主 / 反射入口。**
3. **扩展方法按「成员名」调用，类型名全仓零命中**：这是第 2 条的加强版、全仓扫描最容易漏的一类。`public static class PlanConstraintKinds` 声明 `IsObligationKind(this PlanConstraintKind)` 等 3 个扩展方法，全仓**没有任何一处写出 `PlanConstraintKinds` 这个类型名**（调用都写成 `kind.IsObligationKind()`），所以「按被删类型名扫全仓代码引用 = 0」的终检照样通过，删掉后 `PlannerState.cs:703` 与 3 个测试点报 `CS1061`。**删一批文件前，对每个待删文件用 `git show HEAD:<path>` 抽出它声明的方法/属性/扩展方法名，再按 `.成员名(` / `成员名(` 扫存活代码**（脚本 `scripts/find_ext_hosts.py` 的思路）；只对类型名做可达性分析一定会漏这一类。删后第一次 `dotnet build` 是抓它的最后一道网，别跳过。
4. **字符串 / 反射 / 源生成器引用**：按类型名加载 ACR 包、`nameof(...)`、csproj 的 `LogicalName`、JSON 里的类型名，都不在标识符图里。

### 区分「真复用」与「整条研究链」

对 KEEP 的研究文件，列出它声明的全部类型和来自生产目录的引用行，逐个判：

- **真复用**：生产调用点确实调它（如 `Pi0Bootstrap.Summarize`、`Pi0Candidates.TryGameId`、`Pi0Constants.ProcSeed/StepMs`、`LearnedPolicyConstants.TrainSets`、`GreedyActionTally`、`PrefixCostCommand.DefaultDataRoot`）。这类成员要**保真抽取**到第 4 步。
- **假阳性**：只有同名嵌套类型碰撞、或只被待删测试互相引用 → 随整目录删。

注意生产只用常量组里的一两个字段（例：`Pi0Constants` 有 20 个常量，生产只用 `ProcSeed` 和 `StepMs`），不要整类搬过去。

## 3. 定删除清单

一次生成、逐条校验：删除集 = 文件级候选 ∪ 明确的整条下线子系统目录 ∪ 依赖它们的测试 − 保护集（入口、`AssemblyInfo.cs`、新抽取文件）。

**两个名字骗人的测试**：先核对每个拟删测试到底在测什么。`LearnedCrnTests` 测 `SimulatedCombatWorld` 的 CRN、`LearnedFactAlignmentTests` 测 DataPipeline 的对齐——名字带 Learned 但都是生产门禁，**保留**。反过来，名字像生产的测试若只引用研究类型，也要删。

删除脚本要逐条校验路径（在允许前缀内、无 `..`、是 `.cs`、存在、不在保护集），删完 `rmdir` 空目录。默认 glob 的 csproj 不需要改 `Compile Include/Remove`。

## 4. 保真抽取真复用成员（删目录之前做）

把第 2 步认定的真复用成员搬到生产目录，语义正确的英文名，一类一文件，最小中文注释：

- **常量/配置**：合并到一个 `*Constants.cs`，只搬生产真正用到的字段，值逐字照抄。
- **确定性 RNG 与 bootstrap**：**逐位照搬**，不要「顺手去重」。本仓有两套口径，用途不同不要合并：`Kpi/Thresholds/BardDeterministicRandom.cs`（FNV-1a 种子 + SplitMix64 出数，配 `BardBootstrap.Resamples = 10_000`）是阈值 bootstrap 的随机源；`Scenario/DeterministicRandom.cs`（SplitMix64 播种 + xorshift64*）是场景扰动的随机源。换任何一个都会改 `eval scenario` 的 held-out R。
- **只被生产用一部分的类型**：删掉多余参数与分支（例 `Pi0ViolationMonitor` 的 `Func<BardAction,bool>? blocked` 生产恒传 null → 抽成无参 `SubmissionViolationMonitor`）；但保留供门禁对账的字段（如恒 0 的 `Violations`）。
- **改名调用点**：删掉指向将消失命名空间的 `using`，改所有调用点。改完用脚本扫一遍 dangling `using`，应为 0。

抽取后先 `dotnet build`，通过再删文件。

## 5. 不动点迭代

```
删候选 → mcp__codemap__codemap op=index force=true → 重跑 reach.py / member_dead.py → 新孤儿
```

父节点被删后，原本被判 KEEP 的假阳性会自然浮出（例：删掉 `PickSecondaryTarget` 后 `BardTarget.IsAttackable` 才变成真死代码）。**迭代到候选为 0（或只剩明确保护的入口/扩展方法宿主）**，每轮都构建。删错随时 `git checkout -- <path>` 或 `git show HEAD:<path>` 找回。

## 6. 同步文档网（红了只有一种解释：代码改了文档没改）

五张网在 `test/AEAssist4.CombatRoutine.Tests/DocsNets/`：

| 网 | 判据 | 删代码后要做什么 |
|---|---|---|
| `DocReferenceTests` | `` `<path>.<ext>:<line>` `` 引用文件存在、行号不越界；软项（CI 用 `DOC_REFERENCE_SOFT=1` 转硬）要求标识符落在标称行 ±15 行内 | 删文件后扫 docs/openspec 里指向已删文件名的引用；**散文提及不算硬引用**，但引用了已删命令/类型名的现役文档要改 |
| `TermGlossaryTests` | 禁用旧用词清单在 `docs/conventions/comments-and-i18n.md` | 不动术语表 |
| `SpecLanguageTests` | `openspec/specs/` 散文汉字占比 ≥0.6、Purpose ≥50 字符 | 一般不触发 |
| `AgentsTypeInventoryTests` | **只扫 `src/` 下自带 `AGENTS.md` 的目录**，要求该目录 `.cs` 里每个顶层类型名在 `AGENTS.md` 正文出现 | 删 `src/` 下类型必须同步该目录 `AGENTS.md`；删 `tools/` 下文件不触发 |
| `DirectoryNavigationTests` | 只要求 `test/AEAssist4.CombatRoutine.Tests` 每个含直属 `.cs` 的子目录被最近祖先 `AGENTS.md` 点名；有扫描面自检下限，别删断言 | 删空测试子目录后从 AGENTS.md 目录表移除对应行 |

另外必查：目标工程的 `AGENTS.md` 目录表（删掉的目录行、已下线命令描述）、`docs/ai-acr/README.md` 索引、`negative-results.md` / `oracle.md` / `prefix-replay.md` / `window-hold-plan.md` 里指向已删实现的句子、`readings.md` 里记录的 `Program.cs` 行数、文档里提到的改名前后类型名（如 `TwoLayerRoutineHost` → `RoutineHost`、`TwoLayerReplicaRunner` → `ScenarioRunner`、`eval two-layer` → `eval scenario`）。

**历史归档文档不删**，加一句「该方向已关闭，命令与实现均已下线」即可；`readings.md` 里明确标为「历史读数、命令已删」的记录保留不改。

字节级精确替换脚本（保留 CRLF/BOM、可重跑、已应用的跳过）比 `edit` 更适合批量文档同步；PowerShell 混反引号/`|`/`$`/中文/引号极易被截断，**多步脚本先 `write` 成 `.py` 再一行调用**。

## 7. 按工程规范重构

- **命名**：名不副实的英文标识符改成更准确的英文名（例 `GenomeLoader` 其实只装 `--proc-script` 运气脚本 → `ProcScriptLoader`），同步所有调用点与测试；**不碰 `CombatRoutine.Contracts` 的 public ABI**。
- **一类一文件**：同文件第二个顶层类型拆出去（例 `BenchmarkProcScriptMode`）。
- **精简注释**（依据 `docs/conventions/comments-and-i18n.md`）：
  - 删阶段码、计划号、轮次、日期、用户原话、迁移史、自评、实验读数流水账；保留「为什么」而非「做了什么」。
  - 每个 public/internal 顶层类型至少一行中文注释；注释口语化中文。
  - 注释/命名**不改逻辑与字符串字面量**；`AEAS0001` 禁中文字面量，中文文案走 `App.Loc(...)` 且调用点后跟一行中文注释。
  - 删掉引用已删成员的注释，别留下悬空 `<see cref>`。
- **格式**：CRLF、4 空格、无 BOM、文件末尾换行（`.editorconfig`）；`edit`/`write` 后抽查 CRLF 计数。

## 8. 验证（全部跑完才算完）

```powershell
dotnet build AEAssist4.sln -c Debug --nologo -v:q
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build AEAssist4.sln -c Experimental -p:Platform=x64   # CI 最后一步
```

本机 `dotnet test` 起不来 testhost（`System.ComponentModel.Win32Exception (5): 拒绝访问。`），绕法：先把 `$env:TEMP`/`$env:TMP` 指到 `.tmp\ae4test`，再直接跑 exe：

```powershell
$env:DOC_REFERENCE_SOFT="1"
test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.exe -noColor
test/AEAssist4.CombatRoutine.Fidelity/bin/x64/Release/AEAssist4.CombatRoutine.Fidelity.exe -noColor
test/AEAssist4.Analyzers.Tests/bin/x64/Release/AEAssist4.Analyzers.Tests.exe -noColor
dotnet Output/Release/Simulator/AEAssist4.Simulator.dll --ai-run
```

`2>&1 | Select-Object -Last N` 会把 stderr 的 `NativeCommandError` 变成假 `[exit code: 1]`，**重定向到文件再取 `$LASTEXITCODE`**。

再跑 CI 的命令链（`facts-export` → Codegen `--verify` → `eval kpi --allow-research --suite=reference --thresholds=... --json=...` → `Summarize-Gate.ps1` → Benchmarks → `fidelity` → `eval scenario` → `death-recovery`）。注意：

- `Summarize-Gate.ps1` 用环境变量 `GATE_KPI` / `GATE_OUT` / `GATE_NO_FAIL` 调用（`.github/workflows/gate.yml` 用 `[scriptblock]::Create(...)`），直接 `-File` 会因 `$Out` 为空报错。
- `fidelity --fight=lindwurm` 必须带 `--generated-on=YYYY-MM-DD`，否则 exit 2。
- `eval kpi` 只读、exit 恒 0，读数 `gate rows=180 pass=6 below-mean=0 regression=0 skip=174` 要一致；不要改回 `--suite=selection`、不要加 `--fail-on-regression`。

**行为读数对账**：`--ai-run` 六阶段 potency、`eval scenario` 的 held-out 中位 R、`eval --suite=selection` 的 `aggregate objective`、`scenario` 子命令打出的决策 B/frame，都要与基线一致或在门禁内。读数变了说明抽取没保真，回去查 RNG / 常量 / 分支。

## 9. 教训（都踩过）

- 引用数低 ≠ 死代码：嵌套 DTO、扩展方法宿主、反射入口都只出现一次却必须保留；**编译器是最终 oracle**。扩展方法按成员名调用，类型名可以全仓零命中（见第 2 节第 3 条），删前必须按成员名反查一次。
- 整条研究链常与生产共用几个常量/工具，直接删整目录会 `CS0246` / `CS1061` 一片；**先抽取再删**。
- 两套同名 RNG/bootstrap 口径不可合并，会静默改行为读数。
- 删 `src/` 下类型不同步 `AGENTS.md` 会挂 `AgentsTypeInventoryTests`；删空测试子目录不同步目录表会挂 `DirectoryNavigationTests`。
- 文档里的 `路径:行号` 硬引用要单独扫；散文提及不会红但会误导读者。
- **冻结行号**：docs 里以 `` `<path>.cs:NN` `` 引用的文件（本仓 45 个），注释精简时总行数必须不变（只做同行文字替换或整份跳过），否则 `DocReferenceTests` 硬项行号越界、软项标识符 ±15 行落空。扫描器要同时收 `` `File.cs:NN` `` 裸文件名与同行裸 `` `:NN` ``。
- PowerShell here-string 内联 Python 会被引号解析破坏（`print("==",tag,"==")` → `print(==,tag,==)`），多行脚本一律先写文件。
- `.dsh/codemap/index.json` 的 `files` 是 dict（path → 信息），不是 list。
- 别把「历史归档」文档当死文档删：负结果结论是下一次不再踩坑的唯一依据。

## 10. 全仓并行：多子 Agent 分工

全仓一视同仁时按「前缀互不重叠」切成 5–8 个 SCOPE，每个子 Agent 只改自己的前缀，主 Agent 统一收尾：

- **先提交**已完成的部分（用户明确要求「先把本地的东西提交了」再并行），工作树干净后再派发。
- 共享简报写死硬禁令：**禁 build/test**（并发互踩 `Output/`/`obj/`/`bin/`）、**禁 `mcp__codemap__codemap op=index`**（并发写索引）、**禁任何 git 写操作**、禁改 `docs/`/`openspec/`/`.github/`/根级/`*.csproj`、禁新建 `.cs`；只允许改 SCOPE 内 `AGENTS.md`。
- **主次分明**：主任务是精简注释，删文件只允许 1 个 Agent 做（其余只报告不删）；带 `[Fact]`/`[Theory]`/断言特性的方法一律不删（xUnit 反射发现，词法统计会把它们全判成死码）。给出每 SCOPE 的冻结文件清单、严口径命中、成员死码候选、已确认假阳性。
- **术语门禁预警**：`TermGlossaryTests` 扫 `docs|src|test|openspec|.github` 的 `.cs`/`.md` 注释，改写注释时别写下禁用词；纯删除不会引入违规，`tools/` 不在扫描面。
- 每个 Agent 用 `.tmp/refactor/agentN/` 放临时脚本；汇报固定格式（SCOPE / DELETED / MODIFIED / KEPT-BUT-SUSPICIOUS / CROSS-SCOPE DANGLING REFS / SELF-CHECK）。**给「控制规模、务必收尾」的硬话**：大 SCOPE 首跑容易跑到一半失败且不留收尾消息。
- 主 Agent 收尾必做：①全仓 `dotnet build`（抓扩展方法漏网）②`verify_after.py` 式六项只读核查（删除/引用/cref/冻结行号/编码/文档散文）③禁用词新增行扫描 ④完整 Release 门禁 ⑤一次提交。

## 附录：一次实战的规模（2026-11-10）

`tools/AEAssist4.BardAI.Trainer`：459 类型 / 325 文件 → 删 185 文件（约 45%），新增 7 个生产命名文件，重写 `Program.cs`（557 → 199 行）；删后 Release 全链路门禁、1612 + 228 + 44 测试、六阶段 `--ai-run`、`eval scenario` R=1.0415、`death-recovery` 46 格、`eval kpi` 读数全部与基线一致。`src/AEAssist.ACR.BardAI`：78 文件全部可达，成员级删 11 + 不动点再删 1，达 0 死成员。

第二阶段全仓（`a265ce77` 之后，7 个子 Agent 并行）：`src/AEAssist4.CombatRoutine.Ai/Planning/` 删 24 个模型/MLP/认证死岛文件（4114 行），恢复 1 个扩展方法宿主 `PlanConstraintKinds.cs`（编译期 `CS1061` 才暴露）；7 个 SCOPE 共改约 300 个 `.cs` 的注释（删阶段码/日期/轮次/用户原话/迁移史/自评/读数流水账），`docs/contracts/planner-v1.md` 加一句「模型链已下线」。〇 文件误删、〇 逻辑改动、45 个冻结文件行数不变、禁用词新增命中 0。
