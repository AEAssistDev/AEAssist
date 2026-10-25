## 上下文

时间线消费既有帧、事件、会话和执行契约，只负责产生策略控制、NamedCommand、NamedPlan 与变量变更。

## 决策

### 固定大小 provenance

宿主签发不可由包构造的 token：`SessionId`、`ExecutionEpoch`、`OriginFlags`、`Capabilities`、`PolicyVersion`。派生结果合并 flags 与 capabilities，并在提交前校验 session、epoch 和 policy version。token 不包含 MAC、digest 或祖先链。

### 简化 trigger

trigger mode 仅为 `OnRise`、`WhileTrue`、`OnEvent`；重复策略仅为 `OncePerScope` 或 `Cooldown`。scope 使用既有 TimelineSession、Combat、Encounter、Phase 和 Activation identity，不提供 conjunction、BoundedTime 或独立 reentry 模型。

### 原子 activation

prepare 基于同一版本验证全部 action 并构造 candidate。commit 重新验证版本后原子发布完整结果；失败时保持旧状态，成功后的下游失败不回滚。

### 变量 ownership

`TimelineValueV1` 是封闭纯值 union，时间值为单调 `long` 毫秒并使用 `Ms` 后缀。`Entity` 保存 `ObjectId`，依赖当前 territory 和相关 runtime session，只能瞬态使用；territory 或相关 runtime session 切换时失效，持久化只接受其余可持久化类型。文件仍为 `timeline-variables.json`，数据 schema 和迁移由本 change 拥有，底层可复用后续提供的 `AtomicJsonStore`。

## 验证

覆盖 trigger、scope reset、原子发布、变量迁移恢复、pause/stop、热重载和 execution 集成。发布前直接运行当前 build 与相关 tests。
