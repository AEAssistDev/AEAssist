## MODIFIED Requirements

### Requirement: 外部 Timeline 数据加载
宿主 SHALL 从**插件配置目录**下的 `Timelines/{territoryId}/*.json` 加载外部 timeline 数据，场景目录不存在时回退 `Timelines/default/`。时间轴数据 SHALL 归主工程所有，SHALL NOT 位于 ACR 包目录内，也 SHALL NOT 随包分发——它由专门的编辑器产出。

每份 JSON SHALL 在顶层声明 `acrId`（值等于目标 rotation 的 `RotationId.Value`）与 `schemaVersion`；顶层 `acrId` 缺失或 schema 版本不受支持 SHALL 被拒绝。宿主 SHALL 按 **场景 → `acrId` → 用户选择** 的顺序挑一份：扫场景目录、只读每份 JSON 的顶层身份字段、留下 `acrId` 匹配的作为候选并按显示名排序；候选为空则本场景无 timeline，候选一份则用它，候选多份则用用户在本会话里的临时选择、没有临时选择就取排在最前的那份。**文件名 SHALL NOT 参与识别**（显示名只是给用户看的标签与临时选择的键）。

宿主 SHALL 在加载时校验所有 trigger action 与 condition 引用命中当前 Rotation 声明的声明名单：mutation key 命中 `RotationUi` 的 `Mutations`、plan 名命中已声明的 `PlanBinding`、command 名命中已声明的 `Command`、hotkey key 命中 `RotationUi` 的 `Hotkeys`、**`action` 条件引用的 catalog 键命中该 Rotation 的 `ActionCatalog`**；variable 名 SHALL 命中该 timeline 自身 `variables` 列表声明的名字。`action` 条件可能嵌在 `not`/`all`/`any` 构成的树里，校验 SHALL 走完整棵树。未命中 SHALL 拒绝该 timeline 并回退。territory 变化、rotation 变化或用户的临时选择变化时 SHALL 重新加载匹配的 timeline。

**加载失败 SHALL 留下可见的诊断**：宿主 SHALL 对非 `Loaded` 的结局记录一条含结局、诊断与文件路径的警告，并 SHALL NOT 丢弃运行时 `Publish` 的返回值。候选发现阶段对读不出身份字段的文件 MAY 静默跳过（那是每次扫目录都会发生的事，逐条告警会刷屏），但在真正加载该文件时 SHALL 给出具体诊断。

#### Scenario: 进入特定 Boss 战
- **WHEN** 玩家进入 territoryId=1122 且当前 rotation 为 `demo.bard`
- **THEN** 宿主扫描 `Timelines/1122/`，留下顶层 `acrId == "demo.bard"` 的文件作为候选

#### Scenario: 无匹配 timeline 时回退
- **WHEN** territoryId=1122 没有对应目录且 `default/` 存在
- **THEN** 宿主在 `Timelines/default/` 下找候选

#### Scenario: 文件名与 rotation 不一致
- **WHEN** 一份 JSON 的 `acrId` 是当前 rotation，但文件名与该 rotation id 毫无关系
- **THEN** 它照常被列为候选并被加载——识别依据是 `acrId`，不是文件名

#### Scenario: 同一个场景有多份候选
- **WHEN** `Timelines/1122/` 下有两份 `acrId` 都等于当前 rotation 的 JSON
- **THEN** 两份都是候选，宿主默认取排序最前的那份，用户可以临时换成另一份

#### Scenario: 用户的临时选择不落盘
- **WHEN** 用户选了一份候选，之后重载 rotation 或换到别的 rotation
- **THEN** 临时选择失效，回到自动取排序最前的那份

#### Scenario: timeline 引用未声明的 mutation
- **WHEN** 外部 JSON 包含 `SettingMutationAction("unknown.key")` 但当前 Rotation 未声明该 mutation
- **THEN** 宿主拒绝该 timeline，记录诊断，回退到 default 或无 timeline

#### Scenario: timeline 的 action 条件引用未声明的动作
- **WHEN** 外部 JSON 的条件里写了 `TimelineActionCondition`，其 action key 不在当前 Rotation 的 catalog 中（无论是在顶层还是嵌在 `all`/`any`/`not` 里）
- **THEN** 宿主在加载期拒绝该 timeline 并记录诊断，而不是让它在运行期静默永不触发

#### Scenario: 文件写坏或引用写错
- **WHEN** 候选文件 JSON 非法、schema 版本不支持、或引用校验失败
- **THEN** 宿主记录一条含结局与文件路径的警告，本场景退回无 timeline，职业循环照常运行

#### Scenario: JSON 声明不支持的 schemaVersion
- **WHEN** 外部 JSON 顶层 `schemaVersion` 为不受支持的取值
- **THEN** 宿主以非法 JSON 拒绝该 timeline，回退到 default 或无 timeline

#### Scenario: ACR 包里不再有时间轴数据
- **WHEN** 检查任一个 ACR 包目录
- **THEN** 其中没有 `Timelines/` 目录，时间轴数据只存在于插件配置目录下
