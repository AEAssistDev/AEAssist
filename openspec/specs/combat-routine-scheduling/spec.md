# combat-routine-scheduling Specification

## Purpose


定义唯一的生产执行管线，以及它每帧的确定性调度行为。它要说清的是"一帧里谁按什么次序被调用、每一步在什么条件下被跳过"，让读的人能据此判断某一帧为什么出招、为什么没出招。
## Requirements

### Requirement: 每帧按固定全序运行一次完整决策管线
战斗循环 SHALL 只有一个逐帧决策入口，且每帧 SHALL 按固定顺序运行同一套管线、只运行一次。顺序为：先处理作者交互输入，再发布本帧的帧/事件/attempt，随后求值时间轴并把本帧待派发的作者绑定派发出去，最后执行一次决策——结算上一帧提交的 attempt → 从真实 GCD 时间轴推导本帧执行窗口 → 运行生命周期回调 → 选择意图 → 提交。作者交互输入 SHALL 独立于帧发布处理：跳帧时输入仍被消费。

NamedCommand/NamedPlan 派发、Plan、resolver 与宿主 utility 产生的候选 SHALL 只在对应 lane 的执行窗口开放时才可能提交；窗口关闭是正常等待，不是错误。时间轴 SHALL NOT 定义第二条决策入口、绕过执行窗口闸或直接提交动作。整条管线 SHALL 在单一所有权下串行：上一帧的决策尚未返回时再次进入逐帧入口 SHALL 直接返回，本帧不得产生重复的决策或提交。

#### Scenario: 帧开始时已暂停
- **WHEN** 帧头观察到暂停
- **THEN** 本帧不进入意图选择与提交，但仍完成作者交互输入、帧发布与生命周期回调

#### Scenario: 同帧控制可见
- **WHEN** 时间轴激活项在第 N 帧的 swap 中发布 Damage Hold
- **THEN** 第 N 帧后续的 Plan/resolver 阶段读取同一快照版本，且不存在平行的时间轴路径

#### Scenario: 替换改变授权义务
- **WHEN** 替换把候选换成更敏感的实际动作
- **THEN** 最终闸口按替换后的当前控制与当前执行窗口重新判定，拒绝时不回退到先前候选，也不创建 `ActionAttempt`

#### Scenario: 新提交不消费当前事件
- **WHEN** 激活项或命令在第 N 帧产生新的执行候选
- **THEN** 它不能消费第 N 帧已冻结批次中用于既有 attempt 关联的事件

### Requirement: 执行工作有界且只有单一归属
触发器、激活项、控制项、待处理的命令/plan、每个激活项的 action、条件 AST、时间轴变量与诊断 SHALL 具有宿主配置的有限容量。容量在 prepare 时检查，按稳定顺序拒绝最新的项，并返回封闭的 `CapacityExceeded(partition)`。

#### Scenario: 激活项容量耗尽
- **WHEN** 稳定排序后的合格激活项超过每帧或会话容量
- **THEN** 较晚的项被确定性地拒绝，且其他执行工作不变

### Requirement: 执行窗口关闭时跳过新的动作决策
宿主 SHALL 根据动画锁、GCD 排队窗口、读条、已提交动作的 reservation、延迟、安全余量和从 GCD 时间轴推导的插容量（每插锁预算）计算 `CanSubmitGcd` 与 `CanSubmitOgcd`。当两者均为 false 时，系统 SHALL 跳过 Plan Execute、Always/GCD/oGCD resolver、目标选择和新提交，但 SHALL 继续帧/事件、`Submitted` 关联、时间轴观察、控制项和诊断。窗口关闭 SHALL 是正常等待，SHALL NOT 返回 `ErrorCode` 或记录 warning。系统 SHALL NOT 仅因动画锁大于零暂停整个战斗循环。

#### Scenario: 动画锁期间没有开放执行窗口
- **WHEN** 当前 `CanSubmitGcd` 和 `CanSubmitOgcd` 均为 false
- **THEN** 该次 Update 不调用动作决策回调，但仍发布帧/事件并处理 `Submitted` 确认

#### Scenario: GCD 排队窗口在动画锁结束前开放
- **WHEN** `CanSubmitGcd` 为 true 且 `CanSubmitOgcd` 为 false
- **THEN** 系统只运行可产生 GCD 的决策路径，不运行 oGCD 路径

#### Scenario: 时间推导容量耗尽
- **WHEN** 短 GCD 窗口的物理可容纳插数已被确认插满（或窗口剩余时间容不下新插的锁预算）
- **THEN** `CanSubmitOgcd` 为 false，oGCD 决策路径跳过，且 GCD 排队段与 oGCD lane 不存在重叠的开放区间

### Requirement: 每帧最多提交一个动作
Plan、resolver 与 Sprint/Potion/Item SHALL 共用调度器唯一的提交闸。每帧 SHALL 最多调用一次游戏动作请求；提交前 SHALL 用当前实时宿主状态最终校验锁定目标、距离、视线、动作状态和对应的 GCD/oGCD 窗口。解析、校验或请求返回 false SHALL 产生固定失败码、终止本帧的新动作执行，且 SHALL NOT 回退、自动重试或创建 `ActionAttempt`。

#### Scenario: 最终实时校验失败
- **WHEN** resolver 的候选在回调后目标已不可用
- **THEN** 本帧以固定错误码终止且不提交、不重选目标、不创建 attempt

#### Scenario: Plan 已提交动作
- **WHEN** 活动中的 Plan 在本帧成功调用游戏动作请求
- **THEN** 本帧 resolver 和 utility 不得再提交第二个请求

### Requirement: 生命周期事件与执行事件恰好投递一次
一次游戏动作请求返回 true 后，宿主 SHALL 创建唯一 attempt 并按状态机投递 `Submitted`，随后仅可恰好一次进入 `Confirmed`、`Rejected`、`TimedOut` 或 `Cancelled` 终态。活动中的 RotationSession SHALL 按执行顺序接收 attempt 转换、Plan 终态、具名请求终态与适用的生命周期纯值事件；接受请求 SHALL NOT 等同确认。stop、会话替换或持有者关闭 SHALL 取消仍为 `Submitted` 的 attempt；晚到事件 SHALL NOT 改写终态。

#### Scenario: 动作在下一帧被确认
- **WHEN** 第 N 帧提交且第 N+1 帧收到确认
- **THEN** 同一 attempt 先产生 `Submitted`，再产生 `Confirmed`

#### Scenario: 已提交的 attempt 超时
- **WHEN** 截止时刻到达且没有兼容的终态事件
- **THEN** attempt 恰好一次进入 `TimedOut` 并向当前会话投递该事件

### Requirement: attempt 关联组合受支持的事件来源
宿主 SHALL 只使用帧中唯一 `CombatEventBatch` 将 `Submitted` attempt 与请求回执、动作效果、读条、取消和拒绝等受支持事件源关联。关联 SHALL 同时校验执行 epoch、实际 action、锁定目标、时间窗口及可用来源身份；证据不足或互相冲突 SHALL 保持 `Submitted` 直到截止时刻，而非猜测确认。已终态的 attempt SHALL 忽略晚到或重复事件。

#### Scenario: 回执与效果共同确认
- **WHEN** 请求回执与动作效果均匹配同一 `Submitted` attempt
- **THEN** 宿主只产生一次 `Confirmed` 转换

#### Scenario: 旧 epoch 收到晚到效果
- **WHEN** stop 后新 epoch 的批次收到旧 attempt 的效果事件
- **THEN** 该事件不得确认或改变任何新 epoch 的 attempt

### Requirement: 提交失败会终止当前帧
任一候选在进入目标解析或最终提交阶段后失败，调度器 SHALL 停止本帧剩余的 Plan、resolver 与 utility 新动作路径，同时继续诊断与既有 `Submitted` 关联。下一次 Update 可由包基于新帧重新决策，但宿主 SHALL NOT 保存失败候选作为阻塞项或重试工作。

#### Scenario: MemApi 拒绝请求
- **WHEN** 游戏动作请求返回 false
- **THEN** 本帧剩余动作决策停止且下一帧不存在宿主自动重试

### Requirement: 单管线切换是原子的
仓库 SHALL 在一个契约版本内把所有消费者切换至该执行管线。Feature flag、adapter、双写、兼容队列，以及 Slot 与执行两套混用的模式 SHALL NOT 存在。

#### Scenario: 检查遗留 API
- **WHEN** 检查公开契约与仓库引用
- **THEN** 不存在 Slot、Sequence、强制/高优先/utility 队列或替代 pump
