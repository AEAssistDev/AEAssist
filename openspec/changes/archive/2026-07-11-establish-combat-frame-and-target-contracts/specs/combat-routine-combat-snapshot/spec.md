## ADDED Requirements

### Requirement: CombatFrame 是当前 Update 的只读不可变环境快照
宿主 SHALL 在内部完成 frame 构建和校验，并在每次 Update callback 提供完整只读环境快照。frame 及其集合只在当前 callback 内有效且期间 SHALL NOT 变化。宿主 MAY 使用双缓冲或固定容量值存储；package SHALL NOT 跨 Update 保留 frame 或集合引用，需要历史数据时 SHALL 自行复制所需标量值。公共 API SHALL NOT 暴露宿主类型、能力对象或可变集合，系统 SHALL NOT 提供通用 pre-publication augmenter、lease、version 或运行时过期校验。

#### Scenario: 当前 Update 消费 frame
- **WHEN** host 调用 resolver 或 Plan callback
- **THEN** callback 直接收到当前完整 `CombatFrame`，且 package 在 callback 返回前完成读取而不保留 frame 或集合引用

### Requirement: 稳定容量后的正常 Update 为零托管分配
预热和容量稳定后，正常 Update 的 frame 发布与读取 SHALL 产生 `0 B/update` 托管 GC allocation。严格只读语义 SHALL 通过 callback 生命周期及宿主固定容量存储保证，不得为此引入公共关联标识、lease、version 或运行时过期检查。

#### Scenario: 稳态 allocation profile
- **WHEN** benchmark 在预热和容量稳定后测量正常 Update 的发布与读取
- **THEN** 每次 Update 的托管 GC allocation 为 `0 B`

### Requirement: 公共 DTO、单位和缺失语义明确
公共 schema SHALL 定义 header、entity、player、party、status、gauge、action state、event 和 target memory 的只读值 DTO。坐标、距离和半径 SHALL 使用有限 `float` yalms，角度 SHALL 使用有限 radians，所有公共时间 SHALL 使用单调毫秒 `long` 且字段后缀统一为 `Ms`，缺失值 SHALL 使用 nullable/optional。`Availability` SHALL 只用于可能整体不可用的分区；普通字段 SHALL NOT 用 availability 包装。

#### Scenario: 整个 gauge 分区不可用
- **WHEN** 来源无法提供当前 gauge
- **THEN** gauge 分区报告不可用且无 payload，其他分区仍可发布

### Requirement: ObjectId 与 DataId 分别表示运行时和模板身份
所有可执行运行时实体引用 SHALL 使用 `ObjectId`，模板身份 SHALL 使用 `DataId`。系统 SHALL 依赖游戏运行时在当前相关 runtime session 内保证 `ObjectId` 唯一。相同 `ObjectId` 的单位暂时消失后重现 SHALL 视为同一单位；转阶段产生不同 `ObjectId` SHALL 视为新单位。territory 或相关 runtime session 切换 SHALL 使此前保存的全部 `ObjectId` 引用失效。

#### Scenario: Boss 消失后重现
- **WHEN** Boss 暂时从对象表消失并以相同 `ObjectId` 重现
- **THEN** 它仍解析为同一运行时单位

#### Scenario: 转阶段产生新单位
- **WHEN** 转阶段后的单位具有不同 `ObjectId`，即使 `DataId` 相同
- **THEN** 旧 `ObjectId` 不解析到新单位

### Requirement: 每帧只有一个 CombatEventBatch
每帧 SHALL 内嵌一个 `CombatEventBatch { WindowStartMs, WindowEndMs, Loss, Events }`。窗口 SHALL 从上一次 Update 的事件窗口结束处连续覆盖到本次 Update 采样截止点，不得出现宿主已知的空隙或重叠。batch SHALL 保留窗口内收到的全部事件；即使同一对象的最终状态与窗口开始时相同，也不得折叠中间事件。事件 SHALL 按 `(ObservedAtMs, SourceOrdinal, SourceSequence)` 稳定排序。只有来源身份完全相同的传输重复副本 MAY 去重；不同 source sequence 的事件 SHALL 分别保留。`Loss` SHALL 区分完整、部分丢失和整体不可用并携带原因。ACR、execution 和 timeline SHALL 消费同一批次，系统 SHALL NOT 提供旁路 package 事件回调或第二套事件框架。

#### Scenario: 来源丢失部分事件
- **WHEN** 来源报告序号缺口
- **THEN** batch 保留可排序事件并报告部分丢失

#### Scenario: 单位在两帧之间创建后消失
- **WHEN** 一个 `ObjectId` 在同一事件窗口中先创建后消失
- **THEN** batch 按发生顺序包含独立的 `ObjectCreated` 和 `ObjectDestroyed` 事件，即使本次 frame 的对象表中不存在该单位

#### Scenario: 相同事件类型连续发生
- **WHEN** 同一对象产生两条类型相同但 source sequence 不同的事件
- **THEN** batch 保留两条事件，不按对象和事件类型合并

### Requirement: 采样防止撕裂
每个可变来源 SHALL 使用原子批量读取、generation 校验或有界重试。重试耗尽 SHALL 使该整体分区不可用，SHALL NOT 发布混合 generation。

#### Scenario: 复制期间来源变化
- **WHEN** generation 在复制前后不同且重试耗尽
- **THEN** 对应分区不可用且不含混合值
