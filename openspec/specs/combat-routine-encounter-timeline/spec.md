# combat-routine-encounter-timeline Specification

## Purpose

规定外部 encounter 时间轴的数据格式、宿主的加载与校验流程、按 encounter 的绑定，以及热键触发动作。

## Requirements

### Requirement: 外部时间轴数据加载
宿主 SHALL 从 `Timelines/` 加载 schema v4 外部时间轴数据。`Timelines/` SHALL 按仓库分目录（`Timelines/<repo>/`，官方仓库固定 `_baseline`，规范见 `docs/contracts/timeline-repository-v1.md`），每个仓库内支持三种布局：
1. 双文件职业轴：`<repo>/jobs/{territoryId}/{acrId}/*.job.json`（回退 `<repo>/jobs/default/{acrId}/`），按 `encounterId` 关联**同仓库**的 `<repo>/encounters/{territoryId}/*.encounter.json`（回退 `encounters/default/`），找不到再回退官方 `_baseline/` 与旧式扁平布局，并校验 `encounterHash`；
2. 单文件统一轴：`<repo>/{territoryId}/*.json`（回退 `<repo>/default/`；扁平布局含 `Timelines/{territoryId}/*.json`）；
3. 独立副本轴：`<repo>/encounters/{territoryId}/*.encounter.json`（回退 `encounters/default/`）。

宿主 SHALL 只加载带合法 `timeline-repo.json` 的仓库；`_baseline` 目录名 SHALL 仅限 `official: true` 且清单 `id == "_baseline"` 的官方仓库，第三方声明该 id 或占用该目录名 SHALL 整仓拒绝。候选显示名 SHALL 在跨仓库时唯一（第三方为 `<文件名>@<仓库id>`），官方候选 SHALL 排在最前。

时间轴数据 SHALL 归主工程所有，SHALL NOT 位于 ACR 包目录内，也 SHALL NOT 随包分发。

每份文档 SHALL 在顶层声明 `schemaVersion: 4`（拒绝 v3 及更早版本）；职业/统一文档 SHALL 在顶层声明 `acrId`（值等于目标 rotation 的 `RotationId.Value`），且由 `root`、`schedule`、`burstPlan`/`mitigationPlan`/`jobResponse`/`rules`/`scripts` 至少一个组成；`schedule` 按 `docs/contracts/fight-schedule.md` 的 schema 4 校验。宿主 SHALL 按 **场景 → `acrId` → 用户选择** 的顺序挑一份：扫场景目录、只读每份 JSON 的顶层身份字段、留下 `acrId` 匹配的作为候选并按显示名排序；候选为空则本场景没有时间轴，候选一份则用它，候选多份则用用户在本会话里的临时选择、没有临时选择就取排在最前的那份。**文件名 SHALL NOT 参与识别**（显示名只是给用户看的标签与临时选择的键）。

若文档声明了 `scripts[]` 相对 `.cs` 路径，宿主 SHALL 在加载期校验路径位于当前时间轴目录内（拒绝 `..` 路径穿越与绝对路径），经 `TimelineScriptCompiler` + `TimelineScriptSecurityAnalyzer` 编译并校验安全性（禁用 `unsafe`、指针、`DllImport`、`System.IO` / `System.Net` / `System.Reflection` / `System.Threading` / `System.Diagnostics.Process` 等黑名单 API），按源码/契约/Roslyn/安全规则 SHA-256 哈希在 `Timelines/.cache/{hash}.dll` 缓存，并通过 `LoadFromStream` 装入可回收 `TimelineScriptLoadContext`。

宿主 SHALL 在加载时校验所有触发动作与条件引用都命中当前 Rotation 声明的声明名单：mutation 的 key 命中 `RotationUi` 的 `Mutations`、command 名命中已声明的 `Command`、热键 key 命中 `RotationUi` 的 `Hotkeys`、**`action` 条件引用的 catalog 键命中该 Rotation 的 `ActionCatalog`**、`fact` 条件命中 `Rotation.Facts`；变量名 SHALL 命中该时间轴自身 `variables` 列表声明的名字。**外部数据 SHALL NOT 命名 plan**——没有 plan 名的声明名单，也不存在按名字请求 plan 的动作。`action` 条件可能嵌在 `not`/`all`/`any` 构成的树里，校验 SHALL 走完整棵树。未命中 SHALL 拒绝该时间轴并回退。场景变化、rotation 变化、用户临时选择变化或卸载时 SHALL 重新加载并 `Dispose()` 旧脚本上下文。

**加载失败 SHALL 留下可见的诊断**：宿主 SHALL 对非 `Loaded` 的结局记录一条含结局、诊断与文件路径的警告，并 SHALL NOT 丢弃运行时 `Publish` 的返回值。候选发现阶段对读不出身份字段的文件 MAY 静默跳过（那是每次扫目录都会发生的事，逐条告警会刷屏），但在真正加载该文件时 SHALL 给出具体诊断。

#### Scenario: 进入特定 Boss 战
- **WHEN** 玩家进入 territoryId=1122 且当前 rotation 为 `ai.bard`
- **THEN** 宿主扫描 `Timelines/1122/`，留下顶层 `acrId == "ai.bard"` 的文件作为候选

#### Scenario: 没有匹配的时间轴时回退
- **WHEN** territoryId=1122 没有对应目录且 `default/` 存在
- **THEN** 宿主在 `Timelines/default/` 下找候选

#### Scenario: 文件名与 rotation 不一致
- **WHEN** 一份 JSON 的 `acrId` 是当前 rotation，但文件名与该 rotation id 毫无关系
- **THEN** 它照常被列为候选并被加载——识别依据是 `acrId`，不是文件名

#### Scenario: 同一个场景有多份候选
- **WHEN** `Timelines/<repo>/1122/` 下有两份 `acrId` 都等于当前 rotation 的 JSON
- **THEN** 两份都是候选，宿主默认取排序最前的那份，用户可以临时换成另一份

#### Scenario: 第三方仓库引用官方副本轴
- **WHEN** `Timelines/my-repo/jobs/1122/ai.bard/m9s.job.json` 声明的 `encounterId` 只存在于 `Timelines/_baseline/encounters/1122/`
- **THEN** 同仓库找不到时回退官方 `_baseline`，职业轴正常加载

#### Scenario: 第三方仓库冒用官方目录
- **WHEN** `Timelines/_baseline/timeline-repo.json` 声明 `official: false`
- **THEN** 该仓库不被加载，宿主记一条告警，官方位置保持不可被第三方覆盖

#### Scenario: 用户的临时选择不落盘
- **WHEN** 用户选了一份候选，之后重载 rotation 或换到别的 rotation
- **THEN** 临时选择失效，回到自动取排序最前的那份

#### Scenario: 时间轴引用未声明的 mutation
- **WHEN** 外部 JSON 包含 `SettingMutationAction("unknown.key")` 但当前 Rotation 未声明该 mutation
- **THEN** 宿主拒绝该时间轴，记录诊断，回退到 `default/` 或没有时间轴

#### Scenario: 时间轴的动作条件引用未声明的动作
- **WHEN** 外部 JSON 的条件里写了 `TimelineActionCondition`，它的动作 key 不在当前 Rotation 的 catalog 中（无论是在顶层还是嵌在 `all`/`any`/`not` 里）
- **THEN** 宿主在加载期拒绝该时间轴并记录诊断，而不是让它在运行期静默永不触发

#### Scenario: 引用未声明的脚本路径穿越或危险 API
- **WHEN** `scripts[]` 包含 `../outside.cs`，或脚本源码使用了 `System.IO.File` / `unsafe` / `Task.Run` / `DllImport`
- **THEN** 宿主在加载期拒绝该时间轴并记录诊断，不加载不安全程序集，职业循环照常运行

#### Scenario: JSON 声明不支持的 schemaVersion
- **WHEN** 外部 JSON 顶层 `schemaVersion` 为不受支持的取值
- **THEN** 宿主以非法 JSON 拒绝该时间轴，回退到 `default/` 或没有时间轴

#### Scenario: 文档只有 schedule 段
- **WHEN** 外部 JSON 含合法 `schedule` 但省略 `root`
- **THEN** 宿主加载 schedule 环境数据，触发器树为空、不派发任何触发器，职业循环照常运行

#### Scenario: schedule 发布给 ACR
- **WHEN** 当前生效的时间轴文档带有合法 `schedule`
- **THEN** 宿主 SHALL 把同一份不可变 `TimelineSchedule` 暴露为 `ICombatTimeline.Current`，ACR SHALL 能读到窗口、`lengthMs`（`FightEndMs`）、目标表与 DoT 黑名单
- **AND** 换 rotation、场景或用户选择后，ACR 下一帧读到的 SHALL 是新快照；没有 `schedule` 时 `Current` SHALL 为 null

#### Scenario: 文档既没有 root 也没有 schedule
- **WHEN** 外部 JSON 同时缺少 `root` 与 `schedule`
- **THEN** 宿主以非法 JSON 拒绝该时间轴，回退到 `default/` 或没有时间轴

#### Scenario: ACR 包里不再有时间轴数据
- **WHEN** 检查任一个 ACR 包目录
- **THEN** 其中没有 `Timelines/` 目录；时间轴数据只存在于运行根的 `Timelines/<repo>/` 下（旧安装兼容读取插件配置目录的 `Timelines/`）

#### Scenario: 时间轴想直接触发 plan
- **WHEN** 一份外部 JSON 试图声明"请求某个命名 plan"
- **THEN** 它没有可用的动作形式：加载期无法解析而被拒绝，退出机制是写一个已声明的 mutation（偏好），由 ACR 自行决定是否请求 plan

### Requirement: 时间轴热键触发动作
Contracts SHALL 提供 `HotkeyInvocationAction(string HotkeyKey)` 这一触发动作。加载期 SHALL 校验 `HotkeyKey` 命中 `RotationUi` 的 `Hotkeys` 已声明的热键 key 集合，未命中 SHALL 拒绝该时间轴并回退。执行时 SHALL 取该热键已声明的绑定，走与物理热键相同的派发路径（`BindingDispatcher`），SHALL NOT 检查热键的 `Conditions`、启用状态或 `CombatOnly`——时间轴触发视为强制执行。运行期查不到对应热键 key 时 SHALL 安全跳过该次派发，SHALL NOT 抛异常或中断本帧。

#### Scenario: 时间轴触发热键绑定
- **WHEN** 时间轴走到携带 `HotkeyInvocationAction("hotkey.potion")` 的动作节点
- **THEN** 宿主通过 `BindingDispatcher` 派发该热键的绑定（Command/Mutation/PriorityRequest），效果等同于物理热键按下

#### Scenario: 引用未声明的热键
- **WHEN** 时间轴动作引用 `"hotkey.unknown"`，但 Rotation 未声明该热键
- **THEN** 该时间轴在加载期被拒绝，回退到 `default/` 或没有时间轴

#### Scenario: 运行期热键查找缺失
- **WHEN** 时间轴的热键动作在运行期找不到对应的已声明热键 key
- **THEN** 宿主用默认绑定安全跳过该次派发，不抛空引用异常、不中断本帧

### Requirement: 时间轴动作支持批量
一个动作节点 SHALL 可携带多个 `TimelineTriggerAction`，在一次推进里按声明顺序全部入队。批量动作的典型组合包括：多个 `SettingMutationAction`（批量设置偏好与 QT）+ `HotkeyInvocationAction`（触发一个热键行为）。**按名字请求 plan 的动作不存在**：外部想影响 plan 激活，只能写偏好，由 ACR 读偏好后自行决定。

#### Scenario: 一起批量设置多个 QT 并触发 plan
- **WHEN** 一个动作节点携带 `[Setting("burst.on"), Setting("songs.on"), Hotkey("hotkey.opener")]`
- **THEN** 这些动作在同一次推进里全部入队，下一帧同时生效：设置写入偏好，热键按它自己的绑定派发

#### Scenario: 写偏好影响 ACR 的 plan 决策
- **WHEN** 一个动作节点只写入表示"要打恢复流程"的已声明 mutation
- **THEN** ACR 在后续决策里读到该偏好，并由自己的 resolver/生命周期逻辑决定是否请求对应 plan
