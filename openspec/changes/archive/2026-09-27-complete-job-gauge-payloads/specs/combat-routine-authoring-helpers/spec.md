## ADDED Requirements

### Requirement: 量谱派生计数由宿主 helper 统一计算

量谱里"数一数有几个"这类量（诗人已持有的灵泉数、武士已集齐的印数、武僧已获得的兽形查克拉数）SHALL 由 `FrameQuery` 上的纯函数 helper 提供，SHALL NOT 让每个作者自己写一遍，也 SHALL NOT 占用帧上的 ABI 字段——派生量不是新事实。

这些 helper SHALL 是 `in` 泛型静态纯函数、SHALL NOT 分配、SHALL NOT 保留帧或其借用引用。宿主内部已有的同口径推导 SHALL 改为复用同一个 helper，使同一个量在仓里只有一处算法。

#### Scenario: 作者要数灵泉

- **WHEN** 一条时间轴条件或规则要判断玩家当前持有几个灵泉
- **THEN** 它调用 helper 得到计数，不再自己逐个槽位写三目表达式

#### Scenario: 同一个量不再有两种算法

- **WHEN** 审查者搜索"灵泉计数"的计算点
- **THEN** 只有 helper 一处，宿主内部原先手写的那份已改为调用它
