## Why

CombatRoutine 宿主与 ABI v4 架构稳固，但 ACR 作者侧存在系统性体验坏味道，根因都在 ABI 的注册模型：`Rotation.Create(IReadOnlyList<ResolverRegistration>, ResolverCallback)` 把"声明哪些 resolver"和"如何派发"拆成两套无编译期关联的字符串世界——作者必须手写一份 `Registry`（key 数据）加一份 `Resolve()` 字符串 `switch`，而 `Freeze()` 只校验 key 唯一/非空，**不校验每个 key 都有 handler**，改名即静默永远 `NoDecision`。同样的病让 Demo 里名为 `"request.iron-jaws"` 的 command 被声明却从未处理（`BardRotationEntry.cs:19`），让绑定名/mutation key/source key 在 5+ 处裸引用而不被校验，让 43 个动作 key 全是裸字符串而 `uint` ID 却是 `const`。叠加全目录零中文注释、`"$song"` 哨兵与 `"custom."` 前缀等无文档约定、每作者必抄的 setting reader 与帧扫描样板，使 Demo 作为参考实现严重失格，且只有 v4 markdown 指南而无图示版作者手册。需要借一次破坏性 ABI 升级根治注册模型，全量重构 Demo，并交付离线 HTML 作者指南。

## What Changes

- **BREAKING** 升级 Contracts ABI 至 v5：`Rotation.Create()` 改为无参，resolver、named command、plan step 改为**逐声明注册携带各自 handler 的 delegate-first 模型**；宿主按 key 直接查表派发，作者侧不再写字符串 `switch`，`Freeze()` 校验每个已声明 key 都附带非空 handler。
- **BREAKING** `PlanDefinition` 携带自己的 `PlanStepCallback`，消除 Demo 中 `"custom."` 前缀解析；`Commands` 改为逐 command 注册，消除"声明但未处理"静默 no-op。
- 收紧 `Freeze()` 跨引用校验：hotkey 引用的 binding 名、timeline action 引用的 binding/mutation/variable 名必须命中已声明集合（v4 只校验 binding→plan）。
- 新增 Contracts 内作者侧 helper 扩展（非破坏）：`FrameFind.Action/Status`、`ExecutionWindow.PreferWeave`、`SettingsSnapshot.Read<T>`、`HotkeyChord` 虚键常量，消除每作者必抄样板；`ActionCatalogKey` 提升为文档约定的主货币。
- **BREAKING** `AbiMajor=5`；宿主 `RotationManager` 的 ABI 主版本严格匹配门控自动拒绝所有 v4 包（仓库内仅 `AEAssist.ACR.Demo` 一个 ACR，无外部迁移负担），新增 `docs/combat-routine-abi-v4-to-v5-migration.md`。
- 全量重构 `AEAssist.ACR.Demo`：43 个 string key const 化、歌曲短名映射收敛到单一 helper、删除 `"$song"` 哨兵与死代码（`straight-shot`/`bloodletter`/`repelling-shot`/`quick-nock` 等未引用项）、修复未处理 command、统一 resolver 与 plan 的 `ActionIntent` 构造、按 `AGENTS.md` 规则 5 补齐简体中文注释。
- 交付 `docs/acr-guide.html`：单文件自包含 HTML（**内联 mermaid.min.js 完全离线**），含四组 Mermaid 图示——帧时序与回调管线、Plan 全状态机、Settings/Hotkey/Timeline 数据流、目标冻结与执行事件回环；正文以 v5 delegate-first API 重写所有示例。
- 同步更新三份 AGENTS.md（Contracts、Demo、Core）与顶层 `AGENTS.md` 中过时的 "Slot 调度器 + 队列 API" 描述。

## Capabilities

### New Capabilities
- `combat-routine-authoring-helpers`: 定义 Contracts 提供的纯扩展 helper（帧扫描、weave 偏好选择、typed setting 读取、热键虚键常量），消除每作者必抄样板。
- `acr-authoring-guide`: 定义离线自包含 HTML 作者指南必须覆盖的章节、四组必备 Mermaid 图示与内联脚本约定。

### Modified Capabilities
- `combat-routine-fluent-rotation`: `Rotation.Create()` 改无参 delegate-first 链式 builder；resolver/command/plan 改为逐声明携带 handler；`Freeze()` 校验每个已声明 key 附带非空 handler。
- `combat-routine-resolver-pipeline`: 宿主按 key 查表派发 resolver handler；作者侧不再写字符串 switch；未声明 key 的派发在 freeze 阶段被拒。
- `combat-routine-plans`: `PlanDefinition` 携带自己的 `PlanStepCallback`；消除对 step key 前缀约定（如 `"custom."`）的隐式依赖。
- `combat-routine-rotation-loading`: ABI 主版本升至 5；宿主拒绝 v4 包并记 `AbiMismatch`；`Freeze()` 跨引用校验扩展到 hotkey→binding 与 timeline action→binding/mutation/variable。
- `combat-routine-hotkeys`: 热键引用的 binding 名必须在 freeze 时命中已声明的 Plan binding / Command / PriorityRequestTemplate 集合。
- `combat-routine-trigger-timeline`: timeline action 引用的 named plan/command、mutation key、variable 名必须在 freeze 时命中已声明集合。
- `combat-routine-action-catalog`: `ActionCatalogKey` 作为目录主货币；文档约定 string key 必须以 `static readonly` 常量形式声明并被跨文件引用。
- `combat-routine-package-demo`: Demo 全量迁移到 v5；string key const 化、歌曲映射收敛、死代码删除、未处理 command 修复、简体中文注释覆盖关键决策。

## Impact

- **ABI 边界**：`src/AEAssist4.CombatRoutine.Contracts` 公开 `Rotation`/`RotationBuilder`/`PlanDefinition`/`Command` 等签名破坏性变更；`AbiMajor=5, AbiMinor=0`。v4 包在 v5 宿主下被 `RotationManager.TryCreateCandidate` 的 ABI 门控显式拒绝，记入失败诊断，不半加载、不崩溃。
- **Core 宿主**：`PackageRotationProxy` 的 resolver/command dispatch 由"调一个内嵌 switch 的大委托"改为"按 key 查 `Dictionary<string, Delegate>`"；`RotationManager.RegisterCallbacks` 与 `ValidateRegistrations` 适配新委托打包；`PackageInvocationRegistry` 的 lease/close 协议不变。`Freeze()` 增跨引用校验路径。
- **ACR.Demo**：13 个源文件绝大多数被改写；package/rotation identity、行为面与 Wotou Bard 功能对等保持不变。
- **测试**：`test/AEAssist4.CombatRoutine.Tests` 迁移到 v5 builder；新增 freeze 跨引用校验（hotkey→未知 binding、timeline→未知 mutation 等抛 `InvalidOperationException`）与"逐 key 注册缺 handler 即拒"用例。
- **文档**：新建 `docs/acr-guide.html`（含内联 mermaid.min.js，约 +2.8MB）与 `docs/combat-routine-abi-v4-to-v5-migration.md`；`docs/combat-routine-package-authoring.md` 与 `docs/combat-routine-demo-bard.md` 顶部加跳转并刷 v5 代码片段。
- **AGENTS.md**：Contracts 与 Demo 的 AGENTS.md 刷 v5；Core `AGENTS.md` 的过时 Slot 描述改为 lanes/plans/priority requests/named commands 实际模型。
- 不引入 Core/Dalamud/ImGui 新引用；不新增第二条动作提交路径；不改变 session 隔离、目标冻结、唯一提交与可回收重载等既有正确性约束。
