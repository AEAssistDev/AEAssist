## 1. Frame 契约与采样

- [x] 1.1 实现不可变公共 DTO、单位、nullability 和分区 `Availability`；用反射测试禁止宿主类型、能力对象和可变集合泄漏。
- [x] 1.2 实现运行时 `ObjectId` 与模板 `DataId` 身份，测试相同 `ObjectId` 消失重现仍为同一单位、不同 `ObjectId` 永不替代。
- [x] 1.3 实现防撕裂批量采样、宿主内部构建和当前 Update callback 内发布；测试消费者只看到完整只读环境快照。
- [x] 1.4 使用双缓冲或固定容量值存储实现稳定容量后的正常 Update 发布与读取 `0 B/update` 托管 GC allocation；测试 package 不跨 Update 保留 frame/集合引用，历史需求只复制标量值，且不引入 lease/version/运行时过期校验。

## 2. 事件批次

- [x] 2.1 实现内嵌的唯一 `CombatEventBatch`，连续覆盖相邻 Update 之间的毫秒事件窗口，按 `(ObservedAtMs, SourceOrdinal, SourceSequence)` 稳定排序，并只去除来源身份完全相同的传输重复副本。
- [x] 2.2 测试空批次、传输重复、相同类型不同 sequence、部分丢失、整体不可用和窗口边界；测试单位在同一窗口内创建后消失时保留有序的 `ObjectCreated` 与 `ObjectDestroyed` 两条事件，并确认不存在旁路 package 事件回调或第二套事件框架。

## 3. 目标记忆与解析

- [x] 3.1 实现 hostile/party/friendly 最后选择记录，仅保存 `ObjectId`、分类、时间和领地；territory 或相关 runtime session 切换时使全部记录失效。
- [x] 3.2 解析时按当前 frame 校验 `ObjectId`、分类、领地和 party membership；测试暂时缺失时失败、同 `ObjectId` 重现后恢复、不同 `ObjectId` 不替代，且失败不改记忆、不回退。
- [x] 3.3 实现不含 `Dynamic` 的封闭 `ActionTarget` 和 `ResolvedActionTarget`；解析失败返回统一 `ActionExecutionResult.Error(ErrorCode)`，不实现独立目标失败类型或任意动态错误字符串。
- [x] 3.4 测试 `PartySlot` 冻结解析时 occupant 的 `ObjectId`，提交前按当前宿主对象表验证存在和可用，后续验证不重新解析或重新选择。

## 4. 选择、几何与迁移

- [x] 4.1 实现只读 frame 的确定性 selector 和稳定决胜规则。
- [x] 4.2 实现统一坐标、距离、圆/扇形/矩形与非法输入规则，并覆盖边界测试。
- [x] 4.3 删除 `TargetType`、current/target-target、auto-target、fallback、`ActionTarget.Dynamic`、独立目标失败模型和旧 MemApi-backed selector，迁移 Core、Demo、Simulator。
- [x] 4.4 运行相关测试、`dotnet build AEAssist4.sln` 和 `openspec validate establish-combat-frame-and-target-contracts --strict`。
