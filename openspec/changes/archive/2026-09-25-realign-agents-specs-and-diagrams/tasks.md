## 1. 规格收口

- [x] 1.1 逐条核对 delta 里的反引号标识符，逐个在 `src/` 下 `grep`。✅ 由各 delta 作者自检 + 一次独立复核完成；剩余未命中全部可解释（RENAMED 的 FROM 旧名、路径片段、以及"必须不存在"的反证名）。
- [x] 1.2 核对 10 份"待核对"规格。✅ **3 份需要 delta，7 份确认无行为级漂移**。
  - 需 delta：`combat-routine-bard-parity`（`SlotAction` 在 `src/` 完全不存在，读者照着写会编不过）、`combat-routine-configuration`（封闭式"仅包含"漏了 `PotionChoices`，`Config/CombatRoutineSettings.cs:15`）、`combat-routine-priority-requests`（Contracts 里没有叫 `PriorityRequest` 的类型，真名是 `PriorityRequestTemplate`/`PriorityRequestDeclaration`，而规格那串字段其实描述的是宿主内部的 `PendingPriorityRequest`）。
  - 无需 delta：`action-catalog`、`job-gauges`、`target-memory`、`target-selection`、`preference-settings`、`acr-i18n`、`authoring-diagnostics` —— 逐条核实行为未变，差异属纯实现面（按判据本就不该进规格，本次不做顺手删改）。
  - 审计结论错了一条：它把 `bard-parity` 判为"轻微、无具体矛盾"，实际它带着与 `combat-routine-targeting` 同一个悬空名 `SlotAction`。
- [x] 1.3 两份新能力规格（`module-documentation`、`architecture-diagrams`）的每条 Requirement 都能在实施结果里找到交付物。✅ `module-documentation` 的门槛/点名/出处/同步四条 → 全部 21 份 `AGENTS.md`；`architecture-diagrams` 的离线自包含/图源产物分离/单一出处/三张必备图 → `docs/diagrams/` 与三份 HTML。
- [x] 1.4 `openspec validate 2026-09-25-realign-agents-specs-and-diagrams --strict`。✅ 输出 `is valid`。最终 **25 份 delta**。
- [x] 1.5 修正因 `REMOVED` 而失真的主规格 `## Purpose`。✅ 已改 3 份：`combat-routine-strategy-control`（删 "host-owned provenance"）、`combat-routine-acr-ui-host`（删 "UI modes"）、`combat-routine-utility-actions`（原写 "fixed, allowlisted"，allowlist 正是被删的那条，改为描述剩余行为）。openspec 明确要求 Purpose 直接改主规格文件，不走 delta。
- [x] 1.6 处理**跨变更冲突**。✅ 已查清，**不构成本变更的阻塞**：那一份 `2026-09-25-remove-session-id-and-strict-reload` 的 delta 内容**早已同步进主规格**，但它 ADDED 的 `### Requirement: 入口程序集以流方式加载` 与主规格现有同名 Requirement 冲突，**实测归档直接失败**（`archive_spec_update_failed`，`No files were changed`，已核实主规格逐字节未变）。它当前状态谁也归档不了，所以不会在本次之后把 pdb 回退与 ABI 版本写回旧值。已登记在 design.md 末尾，建议后续变更裁定是修它的 delta 还是整份废弃。
- [x] 1.7 `2026-09-25-separate-acr-authoring-kit` 也必须**先于本变更归档**：它也 MODIFIED 了 `Demo production code is concise elegant and readable`，而 MODIFIED 是整块替换。本变更的 delta 已把它的 `Kit/` 那句原样带进自己的块，所以先归档它再归档本变更不会丢内容，反序则它的那句会被本变更覆盖。⚠️ **未完成——归档时人工核对**这一条 Requirement 的最终文本包含 `Kit/` 分界那段。

> **实施中实测的三条 openspec 硬约束**（后续写 delta 时按此办）：
> 1. **`MODIFIED` 块不能改名或删除主规格已有的 scenario**——校验器按名字且计重数（`validator.js:474`，`findMissingCurrentScenarios`），改名/丢名会在归档时被直接拒绝。只能改正文。本变更中 `combat-routine-package-demo` 与 `combat-routine-scheduling` 各踩过一次。
> 2. `REMOVED` 块只校验 Requirement 名字，不要求 Scenario，但 `**Reason**` 与 `**Migration**` 都必须有。
> 3. 归档会重放 delta，所以**已同步进主规格的旧 delta 会让 ADDED 报 `already exists`**——一份 change 同步过但没归档，就再也归档不了（见任务 1.6）。

## 2. 死代码清理

- [x] 2.1 删除 `src/AEAssist4/Modules/CombatRoutine/Execution/CombatActionResult.cs`。✅ 已删（`git rm`）。全仓零引用确认：它是个 4 成员的 `internal enum`（`Succeeded`/`Waiting`/`Retry`/`Failed`），是旧动作结果分类的残留，已被 `ExecutionResult`/`ResolverResult` 取代。删后 `Execution/` 目录已空。
- [x] 2.2 删除 `src/AEAssist4/Modules/CombatRoutine/CombatRoutineModule.cs` 的私有方法 `DrawEnumCombo`（原 :341-359，零调用点）。✅ 已删。构建仍是 20 警告、0 错误，无新增警告。
- [x] 2.3 `dotnet test` 与改动前基线逐字一致。✅ 删死代码后 **327 通过 / 0 失败 / 0 跳过**；测试源码零改动。

## 2b. Update 管线缺陷（实施中发现的真 bug，已修）

- [x] 2b.1 `ServiceRegistrationGenerator` 增加"是否实现 `IFrameworkUpdate`"检测，并对这类 `[Service]` 类自动补 `TryAddEnumerable(IFrameworkUpdate, Impl)`。✅ 生成物已核对：7 个实现全部就位（`MemApiAction`/`MemApiParty`/`ModuleManager`/`FrameworkDispatcher`/`OverlayService`/`TimerManager`/`CombatRoutineFrameCoordinator`）。
- [x] 2b.2 只按接口注册的类改成"具体类型自注册 + 接口指向它"，使管线那条不转型即可拿到同一单例（第一版手工修法就是在这里撞上模拟器的 `ReplaceSingleton<IMemApiAction>` 而抛 `InvalidCastException`）。✅ 模拟器烟雾测试真实退出码 0。
- [x] 2b.3 删掉 `ServiceRegistrar.cs` 原有的两条手工映射，避免与生成物重复、每帧跑两次。
- [x] 2b.4 新增回归测试 `test/AEAssist4.CombatRoutine.Tests/UpdatePipelineTests.cs`。✅ 实测：撤掉修复时失败、加上后通过。
- [x] 2b.5 修正**四**处因该缺陷而写反的文档（`src/AEAssist4/AGENTS.md`、`Framework/Di/AGENTS.md`、`Framework/Services/AGENTS.md`、`Modules/CombatRoutine/AGENTS.md`）。最后一份是独立复核时才发现的，收尾时用 `grep "光有 \[Service\]\|一条标记是不够"` 全仓扫过、零残留。

## 2c. 实施中发现的另外三个真 bug（已修）

- [x] 2c.1 **生产上目标记忆永远是空的**：在 `MemApiCombatFrameSnapshotSource` 实现 `TryReadUserTargetObservation`——只上报目标**真变了**的那一帧（每帧上报就是规格明令禁止的"当前目标轮询"），首次观测只播种不上报（与 `MemApiAction.ReadActionSequence` 同一语义），分类复用同文件的 `GetCategory`。
  - 顺带查实：`IMemApiTarget` **在生产里零消费者**（`MemApiTarget` 212 行是死代码），所以规格说的"宿主程序设目标不得产生 observation"这条路今天不存在，无需污染标记；若将来启用 `SetTarget`，必须同时补 `Origin.Programmatic` 标记。
  - ⚠️ **无自动化测试**：要测需先有 `IGameObject`/`IPlayerCharacter` 假实现（仓库里没有）并让 `MockObjectTable.LocalPlayer` 可写，属独立测试基建投入。已如实记在 design.md。
- [x] 2c.2 **timeline 触发热键绑定 `PriorityRequest` 被静默丢弃**：`CombatRoutineService` 的 timeline 派发按物理热键同样的口径分流——`Binding.Kind == PriorityRequest` 时从 `Definition.PriorityRequests` 按 `SourceKey` 取模板走模板重载（与 `RotationUiService.cs:291-292` 的判定一致）。
  - 顺带更新了 `HotkeyInvocationTests.cs` 里一段描述旧行为的注释。
  - ⚠️ **无自动化测试**：服务层分流需要带 `RotationUi` 声明的 package 级 harness，当前测试基建没有。已如实记在 design.md。
- [x] 2c.3 **demo timeline 文件名与 `RotationId` 不符**：`git mv` 到 `Timelines/default/demo.bard.json`（改文件名而不是改 rotation id——`demo.bard` 这个身份牵着 i18n key 前缀等一串东西）；同步更新 `combat-routine-package-demo` 的 delta（新增 `Demo 提供外部 Timeline 示例` 的 MODIFIED，把"文件名必须与 `RotationId` 逐字相等、拼错只得到 `NotFound` 且不报错"写成显式要求）、`ACR.Demo/AGENTS.md`、`Timeline/AGENTS.md`。
  - ✅ **有回归测试且已证明有效**：`EncounterTimelineLoaderTests.DemoPackageTimelineFileMatchesItsRotationId`，用 `TestPackage.FromDemo()` 定位真实 demo 包调加载器。实测把文件改回 `bard.json` 该测试失败、改回来通过。

## 3. `docs/` 与架构图

- [x] 3.1 验证图渲染链路。✅ `npx -y @mermaid-js/mermaid-cli` → exit=0。**代价**：首次经 puppeteer 下载一份 Chromium（`~/.cache/puppeteer`，426MB），之后走缓存。`.mmd`/`.svg` 双入库正是为了这条链路不可用时仍有退路。
- [x] 3.2 写 `docs/diagrams/framework-architecture.mmd`（27 节点，4.4KB 源 / 63KB SVG）。✅ 节点逐个 grep 核实存在。
- [x] 3.3 写 `docs/diagrams/combat-routine-frame.mmd`（9 参与者 · 63 消息 · 7 个 alt/opt 分块，6.9KB 源 / 83KB SVG）。✅ **我逐条对了 `CombatRoutineService.ProcessFrame` 原文**：热键确在 `TryPublish` 之前（`:101-102`）、`SetPaused` 条件一致（`:134`）、设置变更确实就地回填不派发（`:158-159`）、`ExecuteFrame` 实参一致（`:163`）。旁路（跳帧/重入/暂停/无 ACR）齐全。
  - 关键细节画准了：**槽位 4 空置**（`UpdatePriorities.CombatRoutineHotkeys` 全仓无引用，`CombatRoutineHotkeys` 不是 `IFrameworkUpdate`，由 `CombatRoutineService.cs:93` 在管线内部调用）——热键是**内部阶段**不是**管线节点**。
  - **修正了我先前给错的一个锚点**：`RunLifecycle` 自带同款早返回（`CombatScheduler.cs:699-700`），所以暂停时 plan 初始化/边界检查/`rotation.OnUpdate` **都不执行**。准确说法是"结算、超时、窗口计算、包视图已发生；生命周期回调、意图选择、提交没跑"。相关文档已一并改正。
- [x] 3.4 写 `docs/diagrams/acr-architecture.mmd`（40 节点，5.6KB 源 / 76KB SVG）。✅
- [x] 3.5 渲染三张图为 `docs/diagrams/*.svg` 并入库。✅ 三份非空（63/83/76KB）。
- [x] 3.6 产出三份离线自包含 HTML。✅ 71/91/85KB。**用 puppeteer 开着请求拦截验证**：非 `file:`/`data:` 请求 0、失败请求 0、pageerror 0、console error 0；静态扫描无 `<link>`/`<script>`/`<img>`/`src=`/`@import`。
- [x] 3.7 重写 `docs/architecture.md`（83 → 123 行）。✅ 修掉全部已确证硬伤（服务数 17→16 并解释 17/16 的关系、删掉不存在的 `AddDalamudServices`、Mock 类名、补全 7 个 src + 3 个 test 工程、`Framework/` 子目录补 `Async/`/`Browsingway/`/`Extension/`/`Lifecycle/`）。
- [x] 3.8 ABI 版本号收敛到单一出处。✅ `grep -rn "ABI v[0-9]\|AbiMajor = [0-9]\|ABI：[0-9]" docs src --include=*.md --include=*.html` **只命中 `docs/combat-routine-release-baseline.md:5`**。
- [x] 3.9 消除重复。✅ 每帧管线图 → 唯一出处 `docs/diagrams/combat-routine-frame.mmd` + `docs/combat-routine-frame.html`；break-before-make 完整叙述 → `Modules/CombatRoutine/Rotation/AGENTS.md:18`；发布目录约束 → `release-baseline.md:25`；宿主运行前提 → `package-authoring.md:45`。其余各处均为一行指针。
- [x] 3.10 修正 `docs/acr-guide.html` 的内容性错误。✅ `HotkeyKeys` → `VirtualKeys`（`:175`、`:177`）、ABI 徽章与版本数字改指针、Plan 状态机节点 `Wait` → `Waited`（`:152`、`:154`）、每帧管线 mermaid 改指针。未迁移它的渲染器内联方式。
- [x] 3.11 **顺手修的额外硬伤**：`release-baseline.md:20` 的发布门禁 `openspec validate upgrade-demo-to-production-bard --strict` 已失效（该变更 2026-07-12 归档，实测报 `Unknown item`），改为 `openspec validate --all --strict`，实测可用。

## 4. `AGENTS.md`：CombatRoutine 子系统

- [x] 4.1 重写 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`（39 → 83 行，点名 **64 个顶层类型**）。✅ 补上整段缺席的 `Hosting/`、`Hotkeys/`、`Strategy/`。
- [x] 4.2 新建 `Scheduling/AGENTS.md`（12 文件 / 18 类型）。✅
- [x] 4.3 新建 `Rotation/AGENTS.md`（6 文件 / 17 类型）。✅ break-before-make 两段顺序与原因、stream 加载与 pdb 三种退回都写清了。
- [x] 4.4 新建 `Timeline/AGENTS.md`（4 文件 / 13 类型）。✅
- [x] 4.5 新建 `Authoring/AGENTS.md`（4 文件 / 31 类型）。✅
- [x] 4.6 补漏 `Targeting/AGENTS.md`（21 → 51 行，15 类型）。✅
- [x] 4.7 新建 `src/AEAssist4/Modules/AGENTS.md`。✅ 本层无 `.cs`，讲清注册/驱动/新增模块并指向两个子模块。
- [x] 4.8 父级以独立一节覆盖 `Hosting/`、`Hotkeys/`、`Strategy/`。✅（`Execution/` 已随任务 2.1 删除，无需覆盖。）

## 5. `AGENTS.md`：框架层与其余项目

- [x] 5.1 重写 `src/AEAssist4/AGENTS.md`。✅
- [x] 5.2 补漏 `Config/AGENTS.md`。✅
- [x] 5.3 修正 `Framework/Browsingway/AGENTS.md`。✅
- [x] 5.4 修正 `Framework/Services/AGENTS.md`。✅
- [x] 5.5 修正 `Framework/Di/AGENTS.md`。✅
- [x] 5.6 修正 `Framework/MemApi/AGENTS.md`（4 处注入表缺项 + `IMemApiTexture`/`MemApiTexture`）。✅
- [x] 5.7 扩写 `Framework/MemApiInterface/AGENTS.md`（11 → 80 行，43 类型）。✅ 顺带修掉一处：`GaugeData` 不是真实类型名，实际是 20 个 `<职业>GaugeData`。
- [x] 5.8 扩写 `Framework/Extension/AGENTS.md`（17 → 50 行）。✅
- [x] 5.9 扩写 `Framework/Windows/AGENTS.md`（16 → 73 行）。✅
- [x] 5.10 补漏 `Framework/Modules/AGENTS.md`（107 → 161 行）。✅ 据实写明 `LoadExternalModules` 那条路是死的。
- [x] 5.11 新建 `Framework/Async/AGENTS.md`（84 行）。✅
- [x] 5.12 新建 `Framework/Log/AGENTS.md`（59 行）。✅
- [x] 5.13 修正 `Modules/Home/AGENTS.md`。✅
- [x] 5.14 修正 `CombatRoutine.Contracts/AGENTS.md`。✅ 13 条编号约定语义未动。
- [x] 5.15 修正 `Loader/AGENTS.md`（17 → 16）。✅ 顺带修掉 `Plugin.cs:7` **代码注释里**的同一个旧数字。
- [x] 5.16 修正 `Overlay/AGENTS.md`、核对 `Analyzers/AGENTS.md`。✅ Analyzers 那份的生成器描述行已按 2b.1 的改动更新。
- [x] 5.17 补漏 `ACR.Demo/AGENTS.md` + 新建 `ACR.Demo/Kit/AGENTS.md`。✅ `Kit/` 的硬边界写成可核验的 `grep -r Bard .../Kit/` 为空（实测为空）。
- [x] 5.18 新建 `Browsingway.Renderer/AGENTS.md`（7 类型）。✅
- [x] 5.19 重写仓库根 `AGENTS.md`。✅ 修正 `AEAssist4.Analyzers` 的错误描述（实为 7 条诊断 AEAS0001–0007 + 3 个源生成器）、ABI 改指针、项目树补全、CA2007 约定与 `AGENTS.md` 体量门槛挂上。
- [x] 5.20 补漏 `Simulator/AGENTS.md` + `DalamudMock/AGENTS.md`（26 文件 / 28 类型）。✅
- [x] 5.21 扩写 `Tests/AGENTS.md`（13 → 130 行，38 个文件全点名）。✅
- [x] 5.22 扩写 `Benchmarks/AGENTS.md`（17 → 65 行，9 个 profile）。✅
- [x] 5.23 **顺手修的额外两处**：`Framework/AGENTS.md:21` 把 `ModuleOrder` 错列在 `Framework/Modules` 名下（实际在 `Config/ModuleOrder.cs`）；`Plugin.cs:7` 与 `DalamudServiceHost.cs:7` 的旧数字注释。

## 6. 验证

- [x] 6.1 `AGENTS.md` 声明核对。✅ 用脚本对每份 `AGENTS.md` 里点名的 `.cs`/`.json`/`.ini`/`.mmd`/`.svg` 文件逐个查存在性（正则加了负向先行断言，避免匹配到长路径的尾段）→ **零差异**。
- [x] 6.2 悬空标识符扫描。✅ 41 份文档抽出全部反引号 PascalCase 标识符逐个 grep。35 个未命中全部逐条判定为合法：MSBuild 属性（`Exe`/`SelfContained`/`ProjectReference`/`Content`）、BCL/Dalamud/ImGui 成员（`AggregateException`/`NoMouseInputs`/`ImRaii`/`GetGlyphRangesChineseFull`）、占位名（`MemApiXxx`/`AEASxxxx`）、目录名（`MemApiInterface`/`Scheduling`）、BossMod 的专有名（`NPCFinishDelay`）、以及"必须不存在"的历史类型（`IRotation`/`PackageResult`/`SettingsSnapshot` 等）。**其中两处是真错并已修**：`GaugeData`（不存在的类型名）、`GcdRemaining`（真名 `GcdRemainingMs`）。
- [x] 6.3 构建。✅ `dotnet build AEAssist4.sln -c Release --no-incremental` → **20 警告 / 0 错误**，与基线一致；`Benchmarks` 单独构建 0 警告 / 0 错误。
  **必须加 `--no-incremental`**：实测踩过——增量构建在源码没变时跳过整个编译，于是警告数报 0，看上去像"警告都清干净了"，其实是根本没编译。
  **`Benchmarks` 不在 `AEAssist4.sln` 里**（sln 共 9 个项目 + 1 个 `src` 解决方案文件夹），所以必须单独构建。
- [x] 6.4 `dotnet test`。✅ **329 通过 / 0 失败 / 0 跳过**（327 基线 + 2 条新回归测试：`UpdatePipelineTests`（任务 2b.4）与 `EncounterTimelineLoaderTests.DemoPackageTimelineFileMatchesItsRotationId`（任务 2c.3））。两条新测试都实测过"撤掉修复即失败"。
- [x] 6.5 模拟器烟雾。✅ `--bard-smoke` 真实退出码 0（用重定向取 `$?`，不用管道，否则拿到的是 `tail` 的退出码）。
- [x] 6.6 事实抽查。✅ 实施中反复抽查并当场修正了多处：`hostAbilities?.Dispose()` 的 `:217`→`:213`、`RunLifecycle` 早返回（纠正了 3 处文档与 1 处我给错的锚点）、`17 属性 / 16 参数`、`GaugeData`、`GcdRemaining`、`ModuleOrder` 位置、`Plugin.cs`/`DalamudServiceHost.cs` 的旧数字注释、以及四处因 2b 修复而写反的 `[Service]` 规则。子 Agent 报告中**三次审计误报**被挡下（`NamedCommandResult` 存在、`RotationContext` 根本不存在、6/7 个 Plan 转换名是真的）。
- [x] 6.7 断网打开三份 HTML。✅ 由 3.6 的请求拦截验证覆盖（外部请求 0）。
