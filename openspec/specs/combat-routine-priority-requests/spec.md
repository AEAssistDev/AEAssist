# combat-routine-priority-requests Specification

## Purpose


规定由宿主调度的有界优先请求、确定性的仲裁、生命周期安全，以及不可变的请求结果。它要说清同一帧里多个请求按什么全序比较、过期与抢占怎么处理、以及请求为什么不能跨会话重放。
## Requirements

### Requirement: 强制工作由有界的优先请求表示
Contracts SHALL 定义纯值的优先请求声明：`PriorityRequestTemplate`，并以 `PriorityRequestDeclaration` 作为声明侧命名的别名。一条声明 SHALL 携带 `ActionCatalogKey`、`ActionLane`、`PriorityClass`、一个数值形式的优先级、一个显式 `ActionTarget`、`WeaveTiming`、有限的 TTL、可选的 replacement key、封闭的中断策略，以及 `ConfirmPolicy`。宿主签发的 `RequestId`、所属会话、创建时间与到期时间由宿主在接受请求时附加，并且只能通过提交结果与有界的 `PriorityRequestHistory` 观察到。请求 SHALL 进入宿主调度器，且 SHALL NOT 暴露或篡改它的队列、weave 计数、attempt、槽位或游戏动作 API。

#### Scenario: 诗人热键请求一次应急动作
- **WHEN** 一个符合条件的诗人热键派发一条合法的高优先级请求
- **THEN** 调度器返回结构化的 accepted 结果，并让该请求走常规执行窗口与 submission gate 的评估

#### Scenario: 请求携带未知的动作键
- **WHEN** 一条请求引用了当前已冻结的动作 catalog 里不存在的条目
- **THEN** 它以稳定的 reason 被拒绝，且调度器状态不变

### Requirement: 请求仲裁是确定性的，且不绕过安全检查
调度器 SHALL 按 lane、优先级降序、创建序号升序与请求身份升序仲裁符合条件的请求。胜出的请求 SHALL 仍然经过当前会话与 epoch 的检查、目标解析与锁定、execution-window 检查，并经唯一的动作提交路径做最终的 live 校验。Forced SHALL 只表示调度器的先后次序；它 SHALL NOT 绕过解锁、冷却、距离、目标、窗口、预留、暂停、停止或每次 Update 的提交上限。

#### Scenario: 强制请求的目标非法
- **WHEN** 优先级最高的强制请求解析到一个不存在的实体
- **THEN** 不产生任何游戏请求，且该请求收到稳定的校验结果

#### Scenario: 两条请求的优先级相同
- **WHEN** 同一 lane 内两条符合条件的请求优先级相同
- **THEN** 创建序号更早的那条胜出，与集合的迭代顺序无关

### Requirement: 替换、取消与到期都保证会话安全
非空的 replacement key SHALL 只原子替换属于同一会话、同一个 key 的 pending 请求。取消 SHALL 要求提供请求身份与所属会话。TTL 到期、取消、替换、会话关闭、epoch 变化、stop 或不兼容的发布 SHALL 恰好一次地永久移除其资格并记录结构化结果；任何请求 SHALL NOT 迁移到替换后的会话，也不得在恢复后被重放。

#### Scenario: 重复的歌曲请求替换自身
- **WHEN** 同一个诗人会话用相同的 replacement key 提交一条新的 pending 请求
- **THEN** 旧请求变成 `Replaced`，只有新请求仍具资格

#### Scenario: rotation 重载时仍有 pending 请求
- **WHEN** 发布替换关闭了旧会话
- **THEN** 它的全部 pending 请求都进入终态，且没有任何一条在新会话下执行

### Requirement: 优先请求的结果是不可变的宿主值
提交 SHALL 返回 `Accepted`、`Rejected` 或 `Unavailable`，并附带宿主签发的请求身份与稳定的封闭 reason。随后的有界历史 SHALL 以不可变值的形式给出 pending、selected、expired、cancelled、replaced、validation-blocked、submitted 与终态 attempt 这些结果，并且 SHALL NOT 保留委托、异常、不是冻结值的目标，或可变的调度器对象。

#### Scenario: 已接受的请求在窗口打开之前到期
- **WHEN** 在所需的执行窗口仍然关闭时，它的 TTL 到期
- **THEN** 历史记录 `Expired`，不创建 attempt，且该动作之后也不会被提交

### Requirement: 代码路径返回的 intent 由宿主按默认策略包装
command 回调返回的 `ActionIntent` SHALL 由宿主包装成一条 `PriorityClass.Forced` 的优先请求再进入调度，SHALL NOT 直接提交动作。包装携带的来源 SHALL 是触发它的 binding 名（hotkey key 或 button key），TTL 与打断策略 SHALL 取宿主默认值并由宿主封闭——作者 SHALL NOT 在回调的返回值里覆盖它们。该请求 SHALL 通过与声明式模板**完全相同**的仲裁、目标解析与锁定、execution-window 检查、reservation 与 live validation 路径进入唯一提交 gate，SHALL NOT 构成第二条提交路径，也 SHALL NOT 因来源是代码而绕过任何安全检查。

包装失败（动作键不在当前已冻结的 catalog、目标非法或不可解析、会话已过期、请求池已满）SHALL 以稳定 reason 反映在该次派发的结果里，SHALL NOT 抛异常打断宿主。

#### Scenario: 代码算出的目标进入正常解析
- **WHEN** command 回调返回 `Execute`，其 intent 的目标是由当前帧算出的对象 id
- **THEN** 宿主以 forced 请求包装它，目标按普通请求解析与锁定，随后受窗口与 live validation 约束

#### Scenario: 动作键未声明
- **WHEN** command 回调返回的 intent，其动作键不在当前已冻结的动作 catalog 里
- **THEN** 该次派发以 `UnknownAction` 稳定 reason 被拒绝，调度器状态不变

#### Scenario: 会话在派发前被替换
- **WHEN** 被包装的请求还没获得资格时，所属的会话就被替换
- **THEN** 该请求终态化为过期，不迁移到替换后的会话
