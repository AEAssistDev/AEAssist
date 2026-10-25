# combat-routine-authoring-diagnostics Specification

## Purpose

定义面向选中 rotation 的诊断：让 ACR 作者在不影响调度的前提下查看注册项、生命周期事件与最近的运行期结果。

## Requirements

### Requirement: 作者侧诊断快照可用
系统 SHALL 在生产诊断快照中提供作者侧分区，其中包含当前选中 rotation 的 `ControlPanel`、`Hotkeys`、`Host Preferences`、`Private Settings`、`strategy`、`timeline`、`Standard UI`、resolver 决策、动态 Plan 转换、优先级请求、锁定目标、最终校验阻塞项，以及已提交/已确认的执行历史。每个分区 SHALL 使用 profile 固定的 ring 容量，写满时丢弃最旧的记录并增加丢弃计数。记录 SHALL 包含解释决策、以及把当前会话的生命周期事件关联起来所需的取值，包括稳定的持有者身份、宿主内部的包会话 key、宿主签发的调用/请求/激活/步骤/attempt ID、resolver/lane/catalog key、锁定的 `ObjectId` 或有限位置、原因/码、修订号、序列/时间与计数；未注册或未发布的分区 SHALL 显示 `Unavailable(NotPublished)`。为保持发布有界且不可变、生命周期确定，它 SHALL NOT 保留 `CombatFrame`、异常、委托、可变请求/队列、宿主对象、程序集或 ALC。

#### Scenario: 时间轴未发布
- **WHEN** 选中的 rotation 没有活动的时间轴绑定
- **THEN** 诊断的时间轴分区显示 `Unavailable`，执行与作者侧其余分区仍然可用

#### Scenario: 诗人 resolver 有意不决策
- **WHEN** 某个 resolver 因所需的量谱事实不可用而返回 `NoDecision`
- **THEN** 诊断指出该次 resolver 调用与封闭的「事实不可用」原因，且不保留量谱载荷

#### Scenario: 锁定目标未通过最终校验
- **WHEN** 先前已解析出的目标在提交前消失
- **THEN** 诊断把 resolver/请求/plan 身份、锁定的 `ObjectId`、校验阻塞项与「未产生 attempt」的结果关联起来

#### Scenario: 分区容量耗尽
- **WHEN** 作者侧分区的新记录超过 profile 容量
- **THEN** 丢弃最旧的记录、保留最新的记录，并增加该分区的丢弃计数

### Requirement: 生命周期事件可观测
系统 SHALL 保留生产执行与策略/时间轴已定义的生命周期事件，并累积记录以下事件：作者侧注册表的发布与关闭、catalog/sampler generation 的发布、快照的发布、resolver 的调用/结果/停用、Plan 的激活/步骤/重试/跳过/中止、优先级请求的接受/选中/替换/取消/过期、热键边沿与重复清除、锁定目标的解析、最终校验、attempt 的已提交/已确认/终态、writer 转换与恢复。记录 SHALL 在不新建执行 ledger 的前提下保留稳定的关联身份与来源，且 SHALL NOT 改变调度、时间轴、输入、持久化或动作结果。

#### Scenario: 已提交动作获得确认
- **WHEN** 已提交的 attempt 收到兼容的确认
- **THEN** 诊断依次显示 `Submitted` 与 `Confirmed`，且两次的 attempt 身份相同

#### Scenario: 优先级请求被替换
- **WHEN** 一条带替换键的诗人请求取代了待处理的请求
- **THEN** 诊断把旧请求记为 `Replaced`、把新请求记为 `Accepted`，两者同属一个会话，且不暴露队列内容

#### Scenario: 重复的完成报告
- **WHEN** 已 `Completed` 的 control 再次收到报告
- **THEN** 状态与计数不变，并记录一条有界的重复终态原因

#### Scenario: rotation 重载时关闭作者侧特性
- **WHEN** 活动的 RotationSession 被替换
- **THEN** 诊断记录 revoke/drain/request 与 plan 的取消/sampler 更换/ID 清理，同时保留有界的生命周期历史

### Requirement: 诊断失败不破坏调度
系统 SHALL 隔离诊断的采集、格式化、存储与渲染，使它们不改变 resolver 顺序、scheduler 执行、Plan 或优先级请求状态、锁定目标校验、策略/时间轴结果、注册表或 catalog 的发布、输入派发、迁移或存储提交。失败仅更新对应分区的失败状态；写不出一条诊断这件事 SHALL NOT 触发重试、取消、确认或提交动作。

#### Scenario: 诊断容量耗尽
- **WHEN** 事件数量超过快照缓冲的容量
- **THEN** 旧值按既定策略丢弃或覆盖，执行继续运行

#### Scenario: 校验诊断 writer 失败
- **WHEN** 格式化一条诗人目标阻塞项时失败
- **THEN** 该动作保持被拦截，不选中任何兜底动作，且只有对应的诊断分区报告失败

#### Scenario: 回调抛出
- **WHEN** 通过 InvocationLease 调用的包回调抛出
- **THEN** 在 catch 内立即映射成封闭的原因/取值，在 finally 中释放 lease，诊断不保留异常或回调 cell

#### Scenario: 作者侧诊断格式化失败
- **WHEN** writer 或热键记录无法格式化
- **THEN** 作者侧分区标记 failure，而执行、时间轴、特性结果与存储状态不变

### Requirement: 包生命周期诊断只包含宿主纯值
系统 SHALL 用有界的宿主自有记录描述 manifest 校验、候选、发布、调用、关闭与卸载的结果。记录 SHALL 只包含稳定的身份、宿主内部的包会话 key、阶段、原因、时间与计数，且 SHALL NOT 保留异常、委托、包取值、反射对象、程序集或 ALC。

#### Scenario: 候选准备失败
- **WHEN** 一次重载过程中某个候选失败
- **THEN** 诊断记录失败所处的阶段与原因，并记录该失败目录在新快照中没有发布

### Requirement: 调用异常在边界内完成映射
唯一的调用注册表 SHALL 在回调边界内把异常映射成宿主纯值结果。注册表、lease、发布记录与诊断 SHALL NOT 保留异常、包的字符串、返回的载荷，也不保留回调委托的额外副本。

#### Scenario: 包自定义的异常
- **WHEN** 某个回调抛出包自己定义的异常
- **THEN** 对外结果只包含一个宿主原因，且该会话在撤销之后仍然可以卸载

### Requirement: 关闭诊断反映协作状态
关闭诊断 SHALL 记录请求、撤销、延迟、最外层 lease 的释放与卸载请求。它们 SHALL NOT 把协作式等待解读成强制超时，或仅因为调用了 `Unload` 就声称某个 ALC 已被回收。

#### Scenario: 可重入关闭
- **WHEN** 某个回调关闭它自己的会话
- **THEN** 诊断记录 deferral，并在最外层调用返回之后只记录一次清理

### Requirement: 卸载测试报告可观测结果
卸载测试 SHALL 报告稳定的身份、宿主内部的包会话 key、弱引用类别与宿主基线计数，且不解引用弱引用目标。回收尝试的次数 SHALL 由测试配置提供。

#### Scenario: 回调 cell 未被回收
- **WHEN** 在配置的回收尝试次数之后弱引用仍然存活
- **THEN** 测试失败并给出会话、类别与宿主计数，且不存储目标对象

### Requirement: 聚合诊断组合各提供方的快照
聚合服务 SHALL 在生产的 CombatRoutine 诊断视图中读取包/会话、runtime、执行、策略/时间轴、作者侧、UI 与卸载提供方的当前不可变快照，并按分区返回宿主纯值。聚合层 SHALL NOT 创建全局序列、correlation envelope、跨提供方的 ledger 或包 DTO；单一提供方故障 SHALL 只使对应分区变为 `Unavailable`。

#### Scenario: UI 打开选中 rotation 的诊断
- **WHEN** 用户查看当前 rotation 的生产诊断视图
- **THEN** 视图显示各提供方当前的分区、各自的版本与丢弃计数，且不触发包回调

#### Scenario: 提供方故障
- **WHEN** 策略提供方抛出或不可用
- **THEN** 仅策略/时间轴分区标记为 `Unavailable`，其他分区与执行继续运行
