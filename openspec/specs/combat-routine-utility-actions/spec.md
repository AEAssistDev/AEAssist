# combat-routine-utility-actions Specification

## Purpose


规定冲刺、药水与道具怎么参与正常的生产执行，以及倒计时动作怎么表达成 Plan 的步骤。它划的是"哪些由宿主代发、哪些必须由作者自己在 plan 里排一步"这条界线。
## Requirements

### Requirement: 倒计时动作是一个 Plan 步骤

倒计时动作 SHALL 由显式 Plan 的 Wait 与 Execute 步骤表达。utility API SHALL NOT 预先插入、也 SHALL NOT 排队带偏移的动作。**作者侧的爆发药同样 SHALL 表达成一个普通 Plan 步骤（引用作者自己的 catalog key），SHALL NOT 走宿主代发的 utility 通道**。

#### Scenario: 倒计时达到阈值
- **WHEN** Wait 的条件第一次满足
- **THEN** Plan 推进到对应的 utility Execute 步骤

#### Scenario: 起手序列里插一瓶药
- **WHEN** 起手 plan 在某个 GCD 之后排了一步吃药
- **THEN** 该步骤引用作者自己的 potion catalog key，实际物品由宿主按用户配置解析，plan 不携带物品 id
