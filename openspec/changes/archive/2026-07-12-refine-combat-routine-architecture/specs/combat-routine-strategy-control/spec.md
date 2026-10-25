## MODIFIED Requirements

### Requirement: Control scope 与合并确定
control SHALL 由当前 rotation/timeline pipeline 创建，并包含宿主 ID、owner `SessionId`、epoch、payload version、scope identity、priority、replacement key、creation sequence 与 deadline。replacement 全序 SHALL 为 scope rank `Activation>Phase>Encounter>Combat>TimelineSession`、priority 降序、creation sequence 降序、host control ID ordinal 升序；同 family/key 取首项。跨 key 合并 SHALL 按 family ordinal、replacement key ordinal、上述 winner order 输入封闭 family reducer，输入集合顺序不得影响结果。

#### Scenario: Rotation session 被替换
- **WHEN** control owner 的 SessionId 不再是当前 rotation session
- **THEN** control 在下一 publication 中失效且不得转移给新 session

#### Scenario: 同键竞争
- **WHEN** 输入集合迭代顺序变化
- **THEN** winner、合并值与 reason 完全相同

### Requirement: Control consumption 单调
完成型 control SHALL 从 Pending 进入 Accepted、Deferred 或 terminal；terminal 仅为 Completed、Rejected、Expired、Cancelled，且不可改变。replacement SHALL 使被替换的 pending control 进入 Cancelled；消费报告 SHALL 同时匹配 control ID、owner session、execution epoch 与当前 sequence，旧 sequence、旧 session 和冲突 terminal SHALL 被忽略并记录封闭 reason。

#### Scenario: replacement 替换 pending control
- **WHEN** 同 family/key 的新 winner 成功发布
- **THEN** 旧 pending control 恰好一次进入 Cancelled，新 control 保持 Pending

#### Scenario: 过期后完成
- **WHEN** Expired control 收到 Completed 报告
- **THEN** 保留 Expired 且不改变消费计数
