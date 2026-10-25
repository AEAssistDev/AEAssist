## ADDED Requirements

### Requirement: 代码路径返回的 intent 由宿主按默认策略包装
command callback 返回的 `ActionIntent` SHALL 由宿主包装成一条 `PriorityClass.Forced` 的 priority request 再进入调度，SHALL NOT 直接提交动作。包装携带的来源 SHALL 是触发它的 binding 名（hotkey key 或 button key），TTL 与打断策略 SHALL 取宿主默认值并由宿主封闭——作者 SHALL NOT 在 callback 的返回值里覆盖它们。该请求 SHALL 通过与声明式模板**完全相同**的仲裁、目标解析与冻结、execution-window 检查、reservation 与 live validation 路径进入唯一提交 gate，SHALL NOT 构成第二条提交路径，也 SHALL NOT 因来源是代码而绕过任何安全检查。

包装失败（动作键不在当前 frozen catalog、目标非法或不可解析、会话已过期、请求池已满）SHALL 以稳定 reason 反映在该次派发的结果里，SHALL NOT 抛异常打断宿主。

#### Scenario: 代码算出的目标进入正常解析
- **WHEN** a command callback returns `Execute` with an intent whose target is an object id computed from the current frame
- **THEN** 宿主以 forced 请求包装它，目标按普通请求解析与冻结，随后受窗口与 live validation 约束

#### Scenario: 动作键未声明
- **WHEN** a command callback returns an intent whose action key is not in the current frozen action catalog
- **THEN** 该次派发以 `UnknownAction` 稳定 reason 被拒绝，调度器状态不变

#### Scenario: 会话在派发前被替换
- **WHEN** the owning session is replaced before the wrapped request is eligible
- **THEN** 该请求终态化为过期，不迁移到替换后的会话
