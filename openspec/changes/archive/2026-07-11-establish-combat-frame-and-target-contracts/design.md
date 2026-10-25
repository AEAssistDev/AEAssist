## 背景

战斗决策需要一份当前 Update 内部一致的只读环境输入；采样、目标记忆和选择不能再依赖决策期间的宿主查询。

## 目标 / 非目标

**目标：**

- 发布不可变 `CombatFrame`，明确 DTO、单位和缺失语义。
- 统一运行时 `ObjectId` 与模板 `DataId` 身份。
- 提供简单的事件批次、目标记忆、解析、选择和几何契约。

**非目标：**

- 规定 scheduler 顺序或 action execution 生命周期。
- 提供通用 frame 扩展框架。
- 保留隐式目标、auto-target 或 fallback。

## 决策

### 1. 宿主内部构建并原子发布

宿主在同步采样边界内批量读取来源，构建完整 frame，校验后在当前 Update callback 内发布。构建对象不公开，不提供 `ICombatFramePrePublicationAugmenter`；后续派生数据若属于 frame，由宿主在同一内部构建流程中生成。消费者在 callback 内只能看到完整 frame。

### 2. Frame 是当前 Update 的只读不可变环境快照

`CombatFrame` 及其集合只在当前 Update callback 内有效，消费者观察到的内容在该 callback 内不可变。package 不得跨 Update 保留 frame 或集合引用；需要历史数据时自行复制所需标量值。为同时满足严格只读视图和零分配，宿主 MAY 使用双缓冲或固定容量值存储，但不引入 lease、version 或运行时过期校验。公共 API 不暴露 Dalamud、FFXIVClientStructs、MemApi 实现、指针、delegate、service 或可变集合。

### 3. DTO 与 Availability

坐标、距离和半径使用有限 `float` yalms；角度使用有限 radians；所有公共时间使用单调毫秒 `long`，字段后缀统一为 `Ms`；可选值使用 nullable/optional。`Availability` 只用于可能整体不可用的分区，例如 entities、party、statuses、gauge、action state 和 events；普通字段不用 availability 包装。

核心 DTO 为 `CombatFrameHeader`、`EntitySnapshot`、`PlayerSnapshot`、`PartyMemberSnapshot`、`StatusSnapshot`、`GaugeSnapshot`、`ActionStateSnapshot` 和 `TargetMemoryEntry`。实体 DTO 使用 `ObjectId` 表示运行时单位身份，使用 `DataId` 表示模板身份。

### 4. 单一 CombatEventBatch

每帧只有一个内嵌 `CombatEventBatch { WindowStartMs, WindowEndMs, Loss, Events }`。它收集上一次 Update 事件窗口结束后，到本次 Update 采样截止前发生的全部事件。事件按 `(ObservedAtMs, SourceOrdinal, SourceSequence)` 稳定排序；只去除来源标识完全相同的传输重复副本，不按对象、事件类型或最终状态合并。一个单位在窗口内创建后又消失，必须依次保留 `ObjectCreated` 和 `ObjectDestroyed` 两条事件。`Loss` 只区分完整、部分丢失和整体不可用并给出原因。ACR、execution 和 timeline 读取同一批次，不提供旁路 package 事件回调或第二套事件框架。

### 5. 防撕裂采样

可变来源使用原子批量读取、generation 前后校验或有界重试。重试耗尽时将该整体分区标为不可用，不发布混合 generation。

### 6. 标识与目标记忆

所有运行时实体引用使用 `ObjectId`，模板匹配使用 `DataId`。游戏运行时保证当前相关 runtime session 内 `ObjectId` 唯一：Boss 暂时消失后以相同 `ObjectId` 重现视为同一单位，转阶段产生不同 `ObjectId` 时视为新单位。记忆按 hostile、party member、friendly 保存最后一次用户选择的 `ObjectId`、分类、观测时间和领地；party member 同时更新 party 与 friendly，清除选择不改记忆。记忆不维护 validity、recovery window 或状态机。解析时只在当前 frame 中校验同 `ObjectId`、分类、领地和 party membership；territory 或相关 runtime session 切换时使全部保存的 `ObjectId` 引用失效。解析是动作执行流程的一步，失败返回统一 `ActionExecutionResult.Error(ErrorCode)`，不改写记忆或寻找替代项。

### 7. 显式目标与统一动作错误

`ActionTarget` 只含 `Self`、三类最后选择、`PartySlot`、`ObjectId` 和 `Location`。`ResolvedActionTarget` 只冻结 `ObjectId` 或位置，不携带来源 frame 身份。目标解析不定义独立失败类型；解析失败与后续最终验证失败都使用稳定、固定、非本地化的 `ErrorCode`，例如 `TargetMissing`、`TargetUnavailable`、`SourceUnavailable`、`InvalidTarget`。公共结果不得携带任意动态错误字符串，宿主可按 code 本地化显示文本。不同 `ObjectId` 永不自动替代。

### 8. 选择与几何

selector 只读当前 frame，使用显式过滤器和稳定排序，最终以 `ObjectId` 决胜。世界坐标以 X/Z 为水平面、Y 为高度，单位 yalms；朝向归一化到 `[-pi, pi)`。圆、扇形、矩形包含边界；非法数值返回 `GeometryInvalid`。

## 风险 / 权衡

- 双缓冲或固定容量存储要求消费者遵守 callback 生命周期，但可在预热和容量稳定后实现正常 Update 发布与读取 `0 B/update` 托管 GC allocation。
- 简化记忆不会自动恢复短暂缺失实体；下一帧解析成功即可再次使用同一记录，无需状态机。

## 迁移计划

1. 建立 DTO、采样和原子发布。
2. 实现事件批次、`ObjectId` 目标记忆与解析。
3. 实现纯选择和几何，迁移调用方并删除旧 API。
4. 运行测试、构建和 strict validate。
