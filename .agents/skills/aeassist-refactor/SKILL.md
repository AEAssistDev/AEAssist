---
name: aeassist-refactor
description: 对 AEAssist4 的 C# 代码做「删减 + 工程规范重构」时使用——引用/可达性统计找死代码，保真抽取真复用成员，不动点迭代删除，同步文档与 AGENTS.md，精简注释，最后跑完整构建、文档链检查与发布门禁。适用于单个 ACR 包、工具工程或全仓一视同仁的删减。
---

# AEAssist4 C# 删减重构指导

用途：把「只保留目前有用的代码」变成可复核、可回滚、行为读数不变的一次改动。**判据不是引用数，是「这条链路是否还接在生产/门禁上」**；每一步以 `dotnet build AEAssist4.sln -p:Platform=x64` 与 `dotnet build acr/AEAssist.ACR.sln -p:Platform=x64` 零错误为最终 oracle。

先读 [AGENTS.md](../../../AGENTS.md) 与 [`docs/conventions/comments-and-i18n.md`](../../../docs/conventions/comments-and-i18n.md)，两者是硬约束。改动前明确「删减口径」（见第 0 步）。

## 0. 先定口径（不要自己猜）

向用户确认两件事，得到明确答案再动手：

- **删减力度**：保守（只删零引用）/ 激进（连已关闭实验链、只读探针、历史对照实现一起删，只留生产链路与发布门禁）。
- **范围**：只动目标工程/包 / 全仓一视同仁（含测试代码，允许删未被断言引用的测试辅助类）。

**文档里的历史归档只保留结论与读数，标清「实现已下线」**，不要把复盘文档删掉（见 [`acr/docs/ai-acr/README.md`](../../../acr/docs/ai-acr/README.md)）。

## 1. 建立基线

```powershell
git status --short
dotnet build AEAssist4.sln -c Debug -p:Platform=x64 --nologo -v:q
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
```

记下当前 warning（区分既有 warning 与改动新引入的），以及相关门禁读数（`eval-acr` / `eval-bard` 基准、测试通过数、`Benchmarks` 分配读数）。**行为读数不变是比「编译过」更强的验收**。门禁命令与阈值只以 [`docs/combat-routine-release-baseline.md`](../../../docs/combat-routine-release-baseline.md) 与 [`acr/docs/combat-routine-release-baseline.md`](../../../acr/docs/combat-routine-release-baseline.md) 为准。

## 2. 三层扫描（从粗到细，各司其职）

通用扫描脚本在本技能的 `scripts/` 下；均从 [`.agents/cache/codemap/index.json`](../../cache/codemap/index.json)（codemap MCP `op=index force=true` 或 `node .agents/scripts/codemap.mjs index --force` 重建）取符号表、去注释/字符串后按标识符建图，**词法级、保守**：同名类型连到所有声明处，宁可多留。

| 层 | 脚本 | 回答什么 |
|---|---|---|
| 类型级 | `refs_stat.py` | 每个类型在全仓被引用几次，分 DEAD / ISLAND / LIVE |
| 文件级 | `roots_for_scope.py` + `reach.py` | 从根出发做传递闭包，范围内不可达文件 = 删除候选 |
| 成员级 | `member_dead.py` | 方法/字段/属性是否全仓只出现声明一次（`own<=1 且 outside<=0`） |
| 测试/全仓 | `test_orphans.py` / `whole_repo.py` | 发现测试工程孤立辅助文件，或按工程做全仓可达性与死成员扫描 |

`roots_for_scope.py` 的根 = 「范围内声明的类型被范围外 `.cs` 提到」∪ 显式 `--extra` 根文件。库/CLI 没有单一 `Main`，必须把**反射入口**列进 extra：

- `IRoutinePackage` / `IDalamudPlugin` / `CoreEntry` / `IJobPack` / `*PackageEntry` / `*RotationEntry`
- `[Service]` / `[Module]` / `IFrameworkUpdate` 实现、源生成器注册目标
- `AssemblyInfo.cs`（`InternalsVisibleTo`）、扩展方法宿主（见下条假阳性）
- 分析器 / 生成器（编译器按特性加载，没有代码引用）

`reach.py --scope <前缀> --roots-file <roots.txt>` 的输出里，带「范围外引用」箭头的候选说明还有别的工程在用，**先处理那些引用方**再删。

### 四类假阳性，删前必须逐条排除

1. **同名标识符碰撞**：`Count` / `Group` / `Outcome` / `Distribution` / `struct` 这类嵌套类型或常见词，会让闭包把死代码误判成 KEEP。核对引用行与声明源码，不要只看计数。
2. **只出现一次的扩展方法宿主**：静态扩展类类型名若只在声明处出现一次，词法统计会判 DEAD。**删「只出现一次的类型」前必须查它是不是扩展方法宿主或反射入口。**
3. **扩展方法按「成员名」调用，类型名全仓零命中**：扩展方法只通过实例语法 `x.Method()` 调用，所以按被删类型名扫全仓引用会误判为 0。**删一批文件前，抽出待删类型声明的扩展方法/静态成员名，用 `git grep` 按 `.成员名(` / `成员名(` 扫存活代码**；删后第一次 `dotnet build ... -p:Platform=x64` 是抓它的最后一道网，别跳过。
4. **字符串 / 反射 / 源生成器引用**：按类型名加载 ACR 包、`nameof(...)`、csproj 的 `LogicalName`、JSON 里的类型名，都不在标识符图里。

### 区分「真复用」与「整条下线链」

对 KEEP 的待删域文件，列出它声明的全部类型和来自生产目录的引用行，逐个判：

- **真复用**：生产调用点确实调它。这类成员要在删目录之前**保真抽取**到生产目录。
- **假阳性**：只有同名嵌套类型碰撞、或只被待删测试互相引用 → 随整目录删。

只抽生产真正用到的常量/字段与函数，不要把整坨研究类搬进生产目录。

## 3. 定删除清单

一次生成、逐条校验：删除集 = 文件级候选 ∪ 明确的整条下线子系统目录 ∪ 依赖它们的测试 − 保护集（入口、`AssemblyInfo.cs`、新抽取文件）。

先核对每个拟删测试到底在测什么：名字相似的测试若测的是生产世界或数据对齐契约（属于生产门禁）必须**保留**；反之，只测待删实现的测试一并删。

删除脚本要逐条校验路径（在允许前缀内、无 `..`、是 `.cs`、存在、不在保护集），删完清理空目录。默认 glob 的 `.csproj` 不需要改 `Compile Include/Remove`。

## 4. 保真抽取真复用成员（删目录之前做）

把第 2 步认定的真复用成员搬到生产目录，语义正确的英文名，一类一文件，最小中文注释：

- **常量/配置**：只搬生产真正用到的字段，值逐字照抄。
- **确定性 RNG 与数值算法**：**逐位照搬**，不要「顺手去重」两个不同用途的随机源，避免静默改变模拟或评测读数。
- **只被生产用一部分的类型**：删掉多余参数与分支，同时保留门禁对账需要的字段。
- **清理 `using` 与调用点**：删掉指向将消失命名空间的 `using`，更新所有调用点；改完用 `git grep` 确认无悬空引用。

抽取后先 `dotnet build ... -p:Platform=x64`，通过再删文件。

## 5. 不动点迭代

```powershell
# 删候选 → 重建 codemap 索引 → 重跑 reach.py / member_dead.py → 发现新孤儿
node .agents/scripts/codemap.mjs index --force
```

父节点被删后，原本被判 KEEP 的假阳性会自然浮出。**迭代到候选为 0（或只剩明确保护的入口/扩展方法宿主）**，每轮都构建。删错随时 `git checkout -- <path>` 或 `git show HEAD:<path>` 找回。

## 6. 同步文档与 `AGENTS.md`（没有机械网，改完自己扫）

必查：目标工程的 `AGENTS.md` 目录与直属类型表、[`acr/docs/ai-acr/README.md`](../../../acr/docs/ai-acr/README.md)、[`docs/README.md`](../../../docs/README.md) 以及受影响规格/基线文档。

改完用 `git grep` 扫一遍被删的类型名、文件路径与命令：活树里不该再有指向它们的条目。然后跑链检查脚本校验体积预算与禁止 `.cs:行号` 约束：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
```

**历史归档文档不删**，加一句「实现已下线」即可。PowerShell 混反引号/`|`/`$`/中文/引号极易被截断，**批量替换脚本先写 `.py` 文件再一行调用**。

## 7. 按工程规范重构

- **命名**：名不副实的英文标识符改成更准确的英文名，同步所有调用点与测试；**不碰 `CombatRoutine.Contracts` / `JobPack.Contracts` 的 public ABI**。
- **一类一文件**：同文件第二个无关顶层类型拆出去（紧密相关的纯值/枚举/消息除外）。
- **精简注释**（依据 [`docs/conventions/comments-and-i18n.md`](../../../docs/conventions/comments-and-i18n.md)）：
  - 删阶段码、计划号、轮次、日期、用户原话、迁移史、自评、实验读数流水账；保留「为什么」而非「做了什么」。
  - 每个顶层类型至少一行中文注释；注释口语化中文。
  - 注释/命名**不改逻辑与字符串字面量**；`AEAS0001` 禁中文字面量，中文文案走 `App.Loc(...)` 且调用点附中文注释。
  - 删掉引用已删成员的注释，别留下悬空 `<see cref>`。
  - 可用 `scripts/scan_tight.py`、`scripts/check_banned.py`、`scripts/verify_code_unchanged.py`、`scripts/verify_strings_unchanged.py` 自检纯注释重构是否保真且无新增禁用词。
- **格式**：CRLF、4 空格、无 BOM、文件末尾换行（`.editorconfig`）。

## 8. 验证（全部跑完才算完）

```powershell
# 日常按改动增量验：
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1
# 删减重构收尾门禁（等价于 gate-run.ps1 -Tier full -Subset all + check-agents-chains.ps1）：
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/skills/aeassist-refactor/scripts/final_gate.ps1
```

本机 `dotnet test` 起不来 testhost（`Win32Exception (5)`）、沙箱直接启 `.exe` 报 `0xC0000142`；跑单个套件一律用 `dotnet <测试工程>/bin/x64/Release/<程序集>.dll -automated -noColor`（详见 `verify.ps1` 与 `tools/gate/gate-run.ps1`）。若涉及职业策略或热路径改动，追加跑：

- 策略对比：`dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr --job <job> ...` 或 `eval-bard ...`
- 文档链检查：`powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1`

**行为读数对账**：策略评估输出与零分配基准读数都要与基线一致或在门禁内；读数变化说明抽取没保真，回去查 RNG / 常量 / 分支。

## 9. 教训（都踩过）

- 引用数低 ≠ 死代码：嵌套 DTO、扩展方法宿主、反射入口都只出现一次却必须保留；**编译器是最终 oracle**。扩展方法按成员名调用，类型名可以全仓零命中（见第 2 节第 3 条），删前必须按成员名反查一次。
- 整条研究链常与生产共用几个常量/工具，直接删整目录会 `CS0246` / `CS1061` 一片；**先抽取再删**。
- 两套用途不同的 RNG/数值口径不可合并，会静默改行为读数。
- 删 `src/` 下类型或测试子目录，不同步 `AGENTS.md` 与目录表不会报错，只能自己扫一遍。
- 文档里的 `.cs:行号` 硬引用会被 `docs/conventions/check-agents-chains.ps1` 拦截；`AGENTS.md` 与 `docs/` 只写符号引用。
- PowerShell here-string 内联 Python 容易被引号解析破坏，多行脚本一律先写文件再执行。
- `.agents/cache/codemap/index.json` 的 `files` 是 dict（path → 信息），不是 list。
- 别把「历史归档」文档当死文档删：负结果结论是下一次不再踩坑的唯一依据。

## 10. 全仓并行：多子 Agent 分工

全仓一视同仁时按「前缀互不重叠」切成 5–8 个 SCOPE，每个子 Agent 只改自己的前缀，主 Agent 统一收尾：

- **工作树干净再派发**，按目录前缀切分所有权，严禁跨前缀编辑。
- 共享简报写死硬禁令：**禁 build/test**（并发互踩 `Output/`/`obj/`/`bin/`）、**禁 codemap `op=index`**（并发写索引）、**禁任何 git 写操作**、禁改 `docs/`/`openspec/`/`.github/`/根级/`*.csproj`、禁新建 `.cs`；只允许改 SCOPE 内 `AGENTS.md` 与所属 `.cs`。
- **主次分明**：主任务是精简注释，删文件只允许 1 个 Agent 做（其余只报告不删）；带 `[Fact]`/`[Theory]`/断言特性的方法一律不删（xUnit 反射发现，词法统计会把它们全判成死码）。
- **术语表预警**：禁用词清单在 `docs/conventions/comments-and-i18n.md`，改写注释时用 `scripts/check_banned.py` 核对，别把裁掉的旧用词写回来。
- 每个 Agent 用 `.tmp/refactor/agentN/` 放临时脚本；汇报固定格式（SCOPE / DELETED / MODIFIED / KEPT-BUT-SUSPICIOUS / CROSS-SCOPE DANGLING REFS / SELF-CHECK）。
- 主 Agent 收尾必做：①`scripts/final_gate.ps1`（全仓 Release 门禁 + `docs/conventions/check-agents-chains.ps1`）②`scripts/check_banned.py` 与 `scripts/verify_code_unchanged.py` / `verify_strings_unchanged.py` 核查。
