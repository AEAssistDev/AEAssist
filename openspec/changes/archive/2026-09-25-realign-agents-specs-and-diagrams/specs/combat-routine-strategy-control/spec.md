## REMOVED Requirements

### Requirement: Provenance 是固定大小宿主 token
**Reason**: 宿主签发的 provenance token 这套机制已整体删除。它的三个特征字段（origin flags、capabilities、policy version）在 `src/` 全仓零命中，token 本身也不再存在；原先由 token 承载的"这个 control 属于哪次加载、哪次执行、什么时候作废"已改由 control 自己携带的所属加载会话与执行纪元表达，宿主不再做签名式派生与合并。按规格判据，整换实现而观测行为不变的部分不属于规格，故整条删除。

**Migration**: 控制的归属与失效改看 `Control scope 与合并确定`（所携带的加载会话被替换时在下一 publication 失效，且不转移给新加载）与 `Control consumption 单调`（消费报告须同时匹配 owner session 与执行纪元，旧会话、旧纪元的报告被忽略）。原"policy version 变化则拒绝 candidate 且不 fallback"的校验不再存在——宿主没有 policy version 这个概念，也不再有对应的拒绝路径；依赖该拒绝行为的调用方无需迁移代码，因为该路径从未有生产调用点。

## MODIFIED Requirements

### Requirement: Control scope 与合并确定
control SHALL 由当前 rotation/timeline pipeline 创建，并携带会话内唯一的控制 ID、所属的循环加载会话、执行纪元、载荷结构版本、scope identity、priority、replacement key、creation sequence 与 deadline。replacement 全序 SHALL 为 scope rank `Activation` > `Phase` > `Encounter` > `Combat` > `TimelineSession`、priority 降序、creation sequence 降序、控制 ID 升序；同 family/key 取首项。跨 key 合并 SHALL 按 family ordinal、replacement key ordinal、上述 winner order 输入封闭 family reducer，输入集合顺序不得影响结果。

#### Scenario: Rotation session 被替换
- **WHEN** control 所属的循环加载会话不再是当前 rotation 的加载
- **THEN** control 在下一 publication 中失效且不得转移给新加载

#### Scenario: 同键竞争
- **WHEN** 输入集合迭代顺序变化
- **THEN** winner、合并值与 reason 完全相同

### Requirement: StrategyControlSnapshot 是宿主纯值
snapshot SHALL immutable 并绑定 frame、publication 版本与生效 scope，不得持久化或保留 callback、frame、session、package object 或 ALC。

#### Scenario: RotationSession replacement
- **WHEN** publication 版本变化
- **THEN** 旧 publication 的 control 在下一发布点失效
