## RENAMED Requirements
- FROM: `### Requirement: Execution owns the combat frame phase`
- TO: `### Requirement: 每帧按固定全序运行一次完整决策管线`

## MODIFIED Requirements

### Requirement: 每帧按固定全序运行一次完整决策管线
战斗循环 SHALL 只有一个逐帧决策入口，且每帧 SHALL 按固定顺序运行同一套管线、只运行一次。顺序为：先处理作者交互输入，再发布本帧的 frame/event/attempt，随后求值 timeline 并把本帧待派发的作者绑定派发出去，最后执行一次决策——结算上一帧提交的 attempt → 从真实 GCD 时间线推导本帧执行窗口 → 运行生命周期回调 → 选择意图 → 提交。作者交互输入 SHALL 独立于帧发布处理：跳帧时输入仍被消费。

NamedCommand/NamedPlan dispatch、Plan、resolver 与宿主 utility 产生的候选 SHALL 只在对应 lane 的执行窗口开放时才可能提交；窗口关闭是正常等待，不是错误。timeline SHALL NOT 定义第二条决策入口、绕过执行窗口闸或直接提交动作。整条管线 SHALL 在单一所有权下串行：上一帧的决策尚未返回时再次进入逐帧入口 SHALL 直接返回，本帧不得产生重复的决策或提交。

#### Scenario: Frame 开始时已 pause
- **WHEN** 帧头观察到 pause
- **THEN** 本帧不进入意图选择与提交，但仍完成作者交互输入、帧发布与生命周期回调

#### Scenario: 同帧控制可见
- **WHEN** timeline activation 在 frame N 的 swap 发布 Damage Hold
- **THEN** frame N 后续 Plan/StrategyControl/resolver 阶段读取同一 snapshot version，且不存在平行时间线路径

#### Scenario: 替换改变授权义务
- **WHEN** replacement 把候选换成更敏感的实际动作
- **THEN** 最终闸口按替换后的当前控制与当前执行窗口重新判定，拒绝时不回退到先前候选，也不创建 `ActionAttempt`

#### Scenario: 新提交不消费当前事件
- **WHEN** activation 或 command 在 frame N 产生新的执行候选
- **THEN** 它不能消费 frame N 已冻结 batch 中用于既有 attempt correlation 的事件
