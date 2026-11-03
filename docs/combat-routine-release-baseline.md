# CombatRoutine 发布与客户端基线

## 支持范围

- **Contracts 契约面**：没有 ABI 版本号，宿主也不做版本校验。兼容性由"宿主永远提供自己那一份 Contracts"（`PackageAssemblyLoadContext.cs:49`）、共享源码 + 编译期与契约面基线快照 `ContractsSurface.txt` 保证；破坏性改动在同一次提交里改完仓内全部调用点。
- ACR 信任模型：仓库和发布流程控制的受信任内部 DLL；不是第三方分发、安全沙箱、签名或 capability 系统。
- ACR identity：仓库现行的包是 package `AEAssist.ACR.BardAI`、rotation `ai.bard`；手写 Demo/Demo2 两个包已删除。
- 游戏客户端：Dawntrail 7.3，等级同步 1-100，动作数据按 2026-07-12 客户端数据核对。
- 运行环境：Windows 10+ x64、.NET 10、当前项目支持的 XIVLauncherCN/Dalamud dev API。

客户端基线只说明当前 catalog 和 acceptance fixture 的验证对象。游戏补丁可能改变 action/status/item ID、replacement、冷却、charge、范围、等级同步或 gauge；补丁升级必须核对 `BardActions` 并重跑完整 Bard matrix。

## 发布门禁

```powershell
# 1) 先整体构建，且必须在第 2 步与三条模拟器命令之前：ACR 包只由这一步产出
#    （落点 Output/ACR/AEAssist.ACR.BardAI/，与 -c 无关），
#    模拟器只从 Output/ACR/ 发现包——单独 build Simulator 不会带上它们。
dotnet build AEAssist4.sln -c Release

# 2) 测试。**必须带 -p:Platform=x64**：bin/ 下同时存在 bin/Release 与 bin/x64/Release，
#    不加这个参数（尤其配 --no-build 时）会静默读到另一份旧 DLL。
dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64

# 3) 三条模拟器命令。都需要 OpenGL 窗口，都依赖第 1 步产出的 ACR 包；
#    无显示的机器上见下方 --combat-run 的无头替代测试。
dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke
dotnet run --project test/AEAssist4.Simulator -c Release -- --combat-smoke
dotnet run --project test/AEAssist4.Simulator -c Release -- --combat-run     # 120 秒模拟时间的连续推演 + 一组不变量

# 4) 性能门禁（超基线阈值即 exit 1；同样依赖第 1 步）
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks

# 5) 规格校验（需要 openspec CLI）
openspec validate --all --strict

# 6) 分析器与源生成器的 behavioral 测试。与第 2 条不是同一个工程、没有引用关系
#    （net10.0、不引 Dalamud dev DLL、在内存里搭编译），所以第 2 条不会带上它。
dotnet test test/AEAssist4.Analyzers.Tests -c Release -p:Platform=x64

# 7) 实验构建配置。X0 已把 `src/AEAssist.ACR.BardAI/Experimental/`（plan 层）整目录删除；
#    配置本身保留，这一步证明 `-c Experimental` 仍能构建（0 error）。
dotnet build AEAssist4.sln -c Experimental
```

第 1、2、4、6、7 条在 CI（`.github/workflows/gate.yml`）里；第 3、5 条留在本地手工门禁，原因见「CI」。

**包与宿主的配置要一致**：ACR 落点与 `-c` 无关（`Output/ACR/` 共用），宿主各自在 `Output/Debug/` 与 `Output/Release/`。只重建 Debug、游戏里跑的却是 Release 宿主时，Core 还是旧契约、ACR 已按新契约编译——典型症状是列表里少了某个包（它的 IL 引用了宿主 Contracts 里已不存在的成员，加载期 `InvalidDefinition`），其他界面仍显示旧行为。改过 Contracts/ACR 之后按游戏实际加载的配置重建（当前 dev 配置是 `Output/Release/AEAssist4/AEAssist4.Loader.dll`）。

**契约改了要重新加载插件**，不是只点「重载 ACR」：Core 与 Contracts 只在插件加载时装配；只重载 ACR 时旧 Core 仍握着旧契约，新 ACR 会整目录记 `PrepareFailed`。Loader 每次 Core 加载都从磁盘重新读 Contracts（`CoreBridge.cs:137-160`），但运行中的 Loader 不会自我更新，升级后要重启游戏。

第 4 条**是门禁而不是报告**：拿 `test/AEAssist4.CombatRoutine.Benchmarks/Assets/benchmark-baseline.json` 里的 `B/frame` 逐档比对，任一档超过"相对 +20% 或绝对 +0.05 B/frame"（两条同时满足才算超）即 exit 1；基线文件缺失同样 exit 1。**只比分配、不比耗时**——同机重跑的 mean 能在 30% 幅度上摆动。有意的分配变化用 `--update-baseline` 显式重写基线并一起提交。

`replan high-pressure frames` 这一档**不参与该门禁**（`Program.cs` 的 `SpeedBoundProfile`）：它每次搜索跑多少节点由计算时钟决定，机器越快分配越多，拿它当阈值等于用机器速度当门禁。它仍被测量并单独报告高压帧 p99/max 与无方案率。

`--combat-run` 是三条模拟器命令里唯一跑**连续模拟时间**的那条。计数类断言钉的是**下界**（手写包删除后跑道换成 AI 包；它的决策面在并行调整，精确阈值归 `--ai-run` 与 `AiBardCombatRunTests`）：GCD ≥48 发 / oGCD ≥24 发 / 动作种 ≥15 / 两条 lane 各 ≥6 / ≥8 种 / 合计 ≥70 发（**只在跑道铺的 100 级成立**）。精确观测值逐字进账单。逐发类断言逐对比相邻两发 GCD 的间隔，判据是没有一格 GCD 白白过去，产物是 `Output/<Config>/Simulator/combat-run-trace.csv`。这组数是**推演形状**的函数，形状只由 `CombatRunCheck.EvaluationsPerStep`（`CombatRunCheck.cs:72`，= 一步里生产管线被推几次，目前 2）定义；窗口路径与无头测试都只经 `CombatRunCheck.ObserveAndAdvance`（`CombatRunCheck.cs:242`）推演，所以读数与窗口循环的 update:render 比值无关。改动世界行为时重跑一遍并把观测值抄回 `CombatRunCheck.Verify`。

形状的关系是**单向**的：每步**少于**两次求值会改它（一次时同一段推演读 GCD 47 发 / 合计 75 发），**两次及以上读数饱和**（三次与两次逐字相同）——计数基线证明不了步形状没被改。挡它的是两道闸：`ObserveAndAdvance` 入口的 `FrameCount` 对账（`CombatRunCheck.cs:251-257`，**窗口那份宿主对象 xUnit 看不见，只有这道闸拦得住"窗口又在每帧钩子里补推一次"**），以及无头测试对整场总数的等式断言（1200 步 × `EvaluationsPerStep`）。

**`--combat-run` 的断言有一条无头等价测试**（`SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow`，`test/AEAssist4.CombatRoutine.Tests/Bard/SimulatorBardScenarioTests.cs:260`）：不建窗口、不碰 OpenGL，自己起真的 Core 容器（`CoreEntry.Initialize` + `SimulatorEnvironment.Apply`）推满同一段 1200 步 × 100ms，断言仍是 `CombatRunCheck.Verify()` 那一份，另加"整场共推了 `1200 × EvaluationsPerStep` 次"的等式（`SimulatorBardScenarioTests.cs:325-331`）。无显示的机器上以它为准——第 2 步的 `dotnet test` 已经跑过它。窗口形式只在能起 OpenGL 时跑。

三条模拟器命令**通过时 stdout 与 stderr 都是空的**（判定走退出码），所以还要看日志（`Output/<Config>/Simulator/Log/Log-*.log` 里 `Framework update ... threw` 与 `OnUpdateFrame error` 都应为 0）；失败时把原因写进 stderr 并以非零退出码结束。**`--combat-run` 的每帧异常走渲染那条路**：`update` 相位的触发在这个模式下不推了，生产链的异常由 `OnRenderFrame` 的 catch 接住并（因为它隐含 smoke）重抛，所以日志里要找 `OnRenderFrame error`。

**三条命令都依赖第 1 步产出的 ACR 包，缺包时三条都非零退出并点名缺什么**：`--combat-smoke` 报 `package 'AEAssist.ACR.BardAI' is not loaded from '<路径>'`（附 `Loaded: <none>` 与加载记录）；`--combat-run` 在 `CombatRunCheck.RequirePreconditions`（`CombatRunCheck.cs:316`）报"先 build ACR 包（`AEAssist.ACR.BardAI`）"；`--bard-smoke` 在 `BardSmokeCheck.RequireLoadedPackages`（`BardSmokeCheck.cs:31`，由 `SimulatorWindow.OnLoad` 在 `Attach` 之后调一次）报同一件事。**判据是加载状态（`RotationManagerSnapshot.LoadedRotations`），不是提交了几个动作**——包在、某个场景本来就无事可做是合法结果。这条前置**只在起手验一次，不进每帧**：全量重载的快照语义是三种（完整旧 / **空** / 完整新，见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`），而 `CombatReload` 场景自己会触发一次重载，每帧判会撞上那个合法的"空"窗口并误报缺包。无头钉子：`test/AEAssist4.CombatRoutine.Tests/BardSmokeCheckTests.cs`。

还必须运行 production ACR E2E、重复 reload/unload 和弱引用/root-count suite（第 2 步的 `ProductionAcceptanceTests` 与 `PackageSessionTests` 已经覆盖）。可选 Chat、TTS、Dalamud command 或 vnavmesh integration 不能替代任何核心门禁。

发布目录约束（本节是唯一出处，其余文档指向这里）：成品只能是 `Output/ACR/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.dll` 这一个目录，带自己的必要私有依赖。每个包只能出现在以自己名字命名的那个目录里，不得把包的副本塞进别的 ACR 目录。那个目录不得私带 `AEAssist4.CombatRoutine.Contracts.dll`；Contracts 必须从默认加载上下文共享唯一类型身份。

重载是严格 break-before-make：候选失败时撤掉候选产生的全部东西，那一轮该目录就是缺席，不保留旧 publication（两段关闭/读取的顺序见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`）。容量超限、声明冲突、Simulator smoke、性能 profile 或回收测试失败均阻止发布。

## 动画锁实测（2026-10-25，真机木桩）

判据来自 `WORLD lock` 探针：每次 `WORLD use` 之后记一次 `peak`（这一发期间 `ActionManager.AnimationLock` 的最大读数）与 `spanMs`（锁非零的跨度）。样本 `Output/Release/AEAssist4/Log/Log-2026102501.log`，195 秒、347 次提交、20 条动作：

| 动作 | 次数 | peak 中位 | span 中位 |
|---|---:|---:|---:|
| 爆发射击 | 119 | 591 | 643 |
| 碎心箭 | 61 | 592 | 656 |
| 辉煌箭 | 47 | 590 | 644 |
| 完美音调 | 34 | 591 | 650 |
| 九天连箭 | 31 | 590 | 654 |
| 伶牙俐齿 | 12 | 591 | 646 |
| 绝峰箭 | 10 | 592 | 658 |
| 其他 13 条（歌 / 爆发 / proc） | 33 | 590–593 | 644–713 |

**结论：20 条动作的动画锁全部落在 582–593 ms**，与 `Simulation` 的 `DefaultAnimationLockMs = 600` 和调度器的 `WeaveLockBudgetMs = 600` 一致——**按动作分表不会改变任何判定**。真机上"双插"的实际节奏也从同一份日志量过：GCD 之后第一发 oGCD 的中位延迟 **139 ms**、第二发 **666 ms**（≈ GCD 的 1/4 与 1/2），不是"等到锁清零才动"。

因此**没有**引入按动作的锁表，也没有放开"锁清零才排 oGCD"那道门（`CombatScheduler.CalculateWindow`）：放开只会让意图在 `CombatRoutineService.ValidateLive` 的 `IsReady` 上被拒（那里同样把锁算进"不就绪"），而模拟世界的 `TryUseAction` 根本没有原生 action queue，真机行为在离线跑道上验证不了。要真正利用原生队列，得先给世界加一个"锁定期间的排队槽 + 到时执行"，那是另一件事。

## CI

门禁的自动化版本是 `.github/workflows/gate.yml`（GitHub Actions，唯一的 job 名 `gate`）。**本节是 CI 故事的唯一出处**；那份 YAML 顶部的注释与本节的取舍一致。

**在 CI 里的是上面第 1、2、4、6、7 条，外加 A7 的 KPI 只读、B0.5 的 Codegen / Fidelity 两个步骤与规划器的跨层门禁和退出码门禁**，命令**逐字照抄**（要改判定口径就三处一起改：本节、YAML、本地）：

| 门禁第几条 | 步骤名 |
|---|---|
| runner 前置检查（`Verify Dalamud dev assemblies`，缺 DLL 就点名路径红） | `Verify Dalamud dev assemblies` |
| 第 1 条 构建 | `Build` |
| B5 facts 导出（`facts-export --out=artifacts/codegen/facts.json`） | `Facts export` |
| B0.5 Codegen verify（带 `--in` / `--out`，校验提交的 `Facts.g.cs`） | `Codegen verify` |
| A7 KPI 只读（`eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`） | `KPI read-only` |
| 第 2 条 测试（含 `-p:Platform=x64`，排除两条既有红） | `Test` |
| B0.5 Fidelity 边界与 Codegen smoke | `Fidelity` |
| 规划器内核跨层门禁（契约/三态/约束/标签/oracle gap/执行反馈） | `Planner` |
| 规划器执行回路的退出码门禁（`replan --frames 200 --require-coverage`） | `Planner execution loop` |
| ACR 端到端验收（`--ai-run`：倒计时预拉 + 六阶段行为） | `AI run` |
| 第 4 条 benchmark 阈值 | `Benchmark gate` |
| 第 6 条 分析器测试 | `Analyzer tests` |
| 第 7 条 实验配置构建 | `Build experimental configuration` |

各步骤之间 fail-fast：前一条红了后面不跑。**实验配置构建必须排最后**：ACR 落点与 `-c` 无关，先跑 Experimental 会把 Release 包覆盖成实验版。**KPI 只读必须排在 Test 之前**：Test 里有两条既有红，fail-fast 之后 KPI 步骤就不可达了；它只依赖 `Build` 的产物。**Facts export 与 Codegen verify 紧跟 Build**（两者都只依赖构建产物；Codegen verify 读 Facts export 写出的 `facts.json`，所以顺序不能反）；**Fidelity 与 Planner 紧跟 Test**（都是独立测试工程，与 `CombatRoutine.Tests` 无引用关系）；**Planner execution loop 紧跟 Planner**（它跑的 CLI 产物由 `Build` 产出——`Planner` 只跑 `dotnet test`，不构建 CLI；排在这里只是因为两者同属规划器门禁、且它同样只读、不写 `artifacts/`）。

**B0.5 的两个脚手架步骤**：`Codegen verify` 跑 `dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=src/AEAssist.ACR.Shared/Generated/Facts.g.cs`（OutputPath 与 `-c` 无关，直接用 `Build` 的产物），校验提交的 `Facts.g.cs` 逐字节等于从 `facts.json` 重新生成的结果。**不带 `--in` / `--out` 的写法不等于 CI 这一步**：它的默认值（`FactsCodegen.cs` 的 `DefaultInput` / `DefaultOutput`）恰好等于上面那组 flag，所以行为一样，但"命令逐字照抄"这条要求写实际命令。空输入门是**脚手架阶段**的产物（B5 之前没有真实输入，`--verify` 只打印 `nothing to verify` 并退出 0），B5 之后不会走到。`Fidelity` 跑 `dotnet test test/AEAssist4.BardAI.Fidelity -c Release -p:Platform=x64`，断言 `AEAssist4.BardAI.Data` 的程序集引用 ⊆ BCL 白名单、csproj 无 ProjectReference / 无外部 `Compile Include`，并跑 Codegen 的空输入 smoke。

**A7 的 KPI 门现在只读**：`eval kpi --allow-research --suite=reference --thresholds=config/thresholds-7.5.json --json=artifacts/reports/kpi/ci.json`，逐行打印 `PASS` / `BELOW-MEAN` / `REGRESSION` / `SKIP` / `MISSING`，汇总行记 `gate rows=… pass=… below-mean=… regression=… skip=… no-reference=… missing=… mode=read-only`，退出码恒 0。判定界是 `R` 的 95 % CI：比 `R` 差但仍在 CI 内只报 `BELOW-MEAN`，超出 CI 才是 `REGRESSION`。**门跑的是 C4 的三副本参考集**：`--suite=reference` 与门槛文件的 `fights[].fight` 同名（`lindwurm` / `m1s` / `m2s`，各 `n=20`），所以三条副本都吃到自己的相对门槛、`no-reference=0`；硬项 `control-violations > 0`、`dot-uptime < 0.95`（该场没关 DoT 时）逐副本各判一行。**不要改回 `--suite=selection`**：那个套件里只有 `lindwurm` 一场同名，其余是合成场景，会退回旧口径的 `no-reference` 打满、m1s/m2s 一个数都不判。**也不要加 `--fail-on-regression`**：B6 已在 2026-10-26 按重定条款通过（见 [brd-fidelity-v1.md](contracts/brd-fidelity-v1.md)），但三条副本上共有 **17 条 `REGRESSION`**（lindwurm 8：burst-window-actions、own-buff-align-share、idle-free/empyreal-arrow、idle-free/sidewinder、idle-aligned/armys-paeon、idle-aligned/battle-voice、dot-clip/caustic、dot-clip/storm；m1s 5：burst-window-actions、own-buff-align-share、idle-aligned/armys-paeon、dot-clip/caustic、dot-clip/storm；m2s 4：burst-window-actions、own-buff-align-share、dot-clip/caustic、dot-clip/storm），是 D 阶段要修的 KPI 缺口；加了会让 CI 常红。判红时点因此**推迟到 D8 这 17 条清零**，届时在**同一次改动**里同步本节与 YAML。判红项只含硬项（`control-violations > 0`、`dot-uptime < 0.95` 且该场没关 DoT）与相对门槛；两条既有调度红测试不在本门内。合成场景（`free` / `burst-locked` / `dot-locked` / `banned`）仍只打 `no-reference`、硬项照判，但它们不在 `reference` 套件里。

**`AI run` 是 ACR 唯一的端到端验收，2026-11-03 才进的门禁**：跑 `dotnet Output/Release/Simulator/AEAssist4.Simulator.dll --ai-run`（无头、约 2 秒），判六个阶段——自由场、关爆发、关 DoT、禁用两个能力技、定时爆发、倒计时开怪。它此前长期不在任何门禁里，于是带病运行了很久：查到那条缺陷时，规划器在倒计时还剩 **14.9 秒**就把 25 秒的爆发 buff 开掉，整段加成窗落在开怪之前。动作合法、也确实放出去了，所以从"有没有出手"的读数上完全看不出来，只有这条端到端验收会问"开怪之前出手了吗"。**必须用 `Output/Release/` 的 DLL**：`Output/Debug/Simulator/` 下的同名件可能是一份旧构建，跑它等于验一个没构建的版本。它排在 `Benchmark gate` 之前——两者互不依赖，但端到端失败比 benchmark 失败更该先看到，且它只花 2 秒。
**Test 的 `--filter` 只排除两条既有红**：`PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety` 与 `DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements`（计划 D8/A7 明确不计入验收）。排除只为让门禁能绿；本地仍按全量跑。

**第 2 条这一步里还骑着五张文档/规格网**：Test 步骤的 `--filter` 不碰它们，所以全量测试会连下面五条一起判：

| 网 | 判什么 | 红了意味着 |
|---|---|---|
| `DocReferenceTests` | 文档里的 `文件:行号` 引用是否还对得上 | 改代码之后文档没跟着改 |
| `TermGlossaryTests` | 裁掉的旧用词与客户端专名（清单在 `docs/conventions/comments-and-i18n.md`） | 写进了被裁掉的用词 |
| `SpecLanguageTests` | spec 是中文写的、形状没被打断、题材不越界、**Purpose 够长** | spec 在退化 |
| `AgentsTypeInventoryTests` | 带 `AGENTS.md` 的目录点名自己的全部顶层类型 | 目录文档漏了类型 |
| `DirectoryNavigationTests` | 含直属 `.cs` 的子目录被最近祖先的 `AGENTS.md` 点名 | 目录表漏了子目录 |

`TermGlossaryTests` 本来就是硬的；`DocReferenceTests` 的软项（标识符落在标称行 ±15 行内）因 Test 步骤带 `DOC_REFERENCE_SOFT: "1"` 也按硬项判。它红了只有一种解释——**代码改了、文档没改**。

十二个 `run` 步骤（runner 前置检查 / 构建 / Facts export / Codegen verify / KPI 只读 / 测试 / Fidelity / Planner / Planner execution loop / benchmark / 分析器测试 / 实验配置构建）都显式写 `shell: powershell`（Windows PowerShell 5.1，不是 `pwsh`）：Actions 在 Windows 上的默认 shell 是 PowerShell 7，自建 Windows 机器上不保证装了它。

**规划器门禁的门槛口径在文档里，不在测试里**：`Planner` 步骤跑 `dotnet test test/AEAssist4.Planner.Tests -c Release -p:Platform=x64`；`Planner execution loop` 步骤另跑 `dotnet Output/Tools/Planner.Cli/AEAssist4.Planner.Cli.dll replan --frames 200 --require-coverage`——它判的是**退出码契约**，不是任何数值门槛：单元测试证明不了"非零退出码"，而 `--require-coverage` 是让这次运行**必须**同时执行过暂定方案与证完方案，否则退出 1（否则 `--frames 5` 那种短程运行照样 0，覆盖声明就没有对象）。该命令只读：`replan` 里没有任何落盘调用，`sealed-run.json` 只由 `sealed` 写。数值门槛（单决策预算、gap 上限、教师差距、风险包络）冻结在 [contracts/planner-acceptance-v1.md](contracts/planner-acceptance-v1.md) §3，未冻结的一律写 `未冻结` 并在测试里显式 `Skip`——**不得**用退出码 0 冒充通过，也**不得**用测量结果倒填门槛。

**没有进 CI 的是第 3 条与第 5 条**：

- 第 3 条要起 OpenGL 窗口（Simulator 是 OpenTK 窗口程序），判定标准是"stdout 与 stderr 都是空的，再去日志里找某两行"，不是自动化的 pass/fail 信号。无头等价物已经在第 2 步里跑到：`SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow`（`test/AEAssist4.CombatRoutine.Tests/Bard/SimulatorBardScenarioTests.cs:260`）与 `BardSmokeCheckTests`。窗口形式只在能起 OpenGL 的机器上手工跑。
- 第 5 条 `openspec validate` 依赖一个**不是本仓库依赖**的 CLI（没有 `.config/dotnet-tools.json`、也没有根 `package.json`），runner 上装不到可复现的版本。它最容易静默退化的一条规则已经进了 CI：`MIN_PURPOSE_LENGTH = 50`（`Purpose` 短于 50 字符即报 `⚠ overview: Purpose section is too brief`）由 `SpecLanguageTests.EveryPurposeSaysWhatTheCapabilityIsFor` 用同一门槛断言。剩下的规则（delta 形状、`.openspec.yaml` 元数据、Requirement 文本 >500 字符的提示）只在本地跑。

**runner 前置条件**：`runs-on` 是自建 runner 标签 `[self-hosted, windows, x64, dalamud-dev]`——装过 XIVLauncherCN、`%AppData%\XIVLauncherCN\addon\Hooks\dev\` 里有那套 dev DLL 的 Windows x64 机器。`Verify Dalamud dev assemblies` 步骤先查这个目录，缺了就点名路径红掉，而不是让构建报一句看不懂的 MSB3245。没有这种 runner 时不会有任何 runner 接单（job 停在排队状态），所以它不会变成一条永远红的流水线。

托管 runner 走不通，是因为硬依赖的路径**指向 XIVLauncherCN 的 dev DLL 目录**。该路径现在只在 `Directory.Build.props` 的 `DalamudDevPath` 定义一次：8 个工程的 HintPath 都读它，Loader 另用 `DalamudLibPath` / `DALAMUD_HOME`（`Dalamud.CN.NET.Sdk` 的约定）。托管 runner 要么预置同样的目录，要么在命令行覆盖 `DalamudDevPath`；当前 CI 仍依赖自建 runner。

**CI 盖不到的一件事**：第 4 条的基线是本机测出来的 `B/frame` 绝对值。换一台 CPU 或运行时版本不同的 runner，稳态档那几十字节的固定开销可能整片对不上。真在 runner 上红了，先排除这一条再当代码回归查。

**本机（开发机）与 CI 的两处已知偏差**：这两条都**不是**代码缺陷，改的是"怎么在这台机器上跑同一条命令"，`gate.yml` 一个字都不动。

1. **`dotnet test` 在这台机器上起不来 testhost。** 五个测试工程（`net10.0-windows`、`Microsoft.NET.Test.Sdk` 18.0.1 + `xunit.v3` 3.2.2 + `xunit.runner.visualstudio` 3.1.5）全都在 testhost 启动时崩 `System.ComponentModel.Win32Exception (5): 拒绝访问。`，栈是 `ProcessManager.OpenProcess` → `Process.EnsureWatchingForExit` → `PlatformAbstractions.ProcessHelper.SetExitCallback`——VSTest 要 `OpenProcess` 监视被拉起的进程，本机安全策略拒了这一步。**绕法是绕过 testhost，不是改代码**：直接跑 xunit v3 的 in-process runner，`test/<工程>/bin/x64/Release/<工程>.exe -automated -noColor`，同一批用例跑得完、exit code 语义相同。`--filter` 的"排除两条既有红"在那边用 `-method- '<全限定名>'` 表达（**注意**：这两个方法所在的类是 `AEAssist4.CombatRoutine.Tests.PriorityRequestTests` / `...DetachedSettlementClockTests`，命名空间里**没有** `.Scheduling` 段——目录不参与命名空间）。
2. **`%TEMP%`（`C:\Users\<user>\AppData\Local\Temp`）对测试进程不可写。** 症状是 `Directory.CreateDirectory` 抛 `UnauthorizedAccessException: Access to the path '...\AEAssist4.Tests\<guid>' is denied.`，一次红 146 条，而同一身份下 PowerShell 手工建同一路径却成功。跑测试前把 `$env:TEMP` / `$env:TMP` 指到仓内目录（如 `.tmp\ae4test`）即可，146 条全绿。

带这两处绕法的本地串跑脚本是 `artifacts/gate-run.ps1`；**它不替代 CI**，只是让本机能复现同一组判定。它的步骤集合与上表**逐项相同**（十一项：Build / Facts+Codegen / KPI read-only / Test / Fidelity / Planner / Planner execution loop / AI run / Benchmark gate / Analyzer tests），差别只在**怎么排**：

**串行是 253 秒，而其中只有 Benchmark 那一步在判数值基线**（135 秒，占一半以上），其余十项都是"改了 A 会不会碰坏 B"的免疫检查。把它们排成一列，等于让最慢的一步决定每次改动的反馈周期。脚本因此按依赖关系并行，并分三档：

| 档 | 跑什么 | 实测 | 什么时候用 |
|---|---|---|---|
| `-Tier quick` | Build + 六个并行项 | **70 秒** | 改一处逻辑 |
| `-Tier std` | quick 的全部 + `Planner execution loop` + `AI run`，**跳过 Benchmark** | **72 秒** | 日常提交（默认） |
| `-Tier full` | 十一项全跑 | 约 150 秒 | 发布前，或碰了下面四个文件时 |

第一组并行的六项是 `Facts+Codegen`（合成一个进程顺序跑，因为后者读前者写出的 `facts.json`）、`KPI read-only`、`Test`、`Fidelity`、`Planner`、`Analyzer tests`。它们互不依赖，各自是独立进程、只读 `Build` 的产物、写各自的输出路径。第二组两项 `Planner execution loop` 与 `AI run` 同理。

**跳过 Benchmark 是有条件安全的，不是降低验收强度**：那条基线的量（每帧分配 `B/frame` 与高压帧 p99）只有在碰了 `PlanDeadlineSearch` / `PlannerState` / `BardPlannerBridge` / `PlanFeatures` 时才可能变，而那三处的**行为**判据在 `Planner` 套件与 `Planner execution loop` 里另有覆盖（逐位读数、`lastExpanded`、`stopReason`）。门槛值一个字没动，只是不在这条路径上每次都重测一遍。改了这四个文件就必须 `-Tier full`。

并行实现有一个坑值得记下来：第一版用 `Start-Job` + `Receive-Job`，每个 job 的日志都是**零字节**——`Receive-Job` 接的是 job 自己 PowerShell 会话的流，而会话里起的 `dotnet` 是外部进程，输出没被接住。第二版改用 `System.Diagnostics.Process` 直连，又发现**无参 `WaitForExit()` 会等到重定向流关闭**，而流句柄是整个进程组共享的，于是先退出的子进程一直等到最后一个退出，秒列全是同一个数（Fidelity / Planner / Analyzers 都记 63 秒，实际分别是 1 / 44 / 3 秒）。现在用 `.ExitTime - .StartTime` 记时长。

**这份 CI 尚未在真实 runner 上验证**：第 1、2、4、6、7 条只在本地实测过 exit 0。不要在任何地方把"runner 上能过"写成已验证。
