## MODIFIED Requirements

### Requirement: Global configuration 仅保存宿主运行状态
`Configuration.CombatRoutine` SHALL 包含 enabled、selected rotation、reload location、diagnostic preference、safety permission，以及**宿主级用户偏好（爆发药按主属性选择的物品 id）**，不得包含 authoring、hotkey、timeline 或 StrategyControl 数据。爆发药偏好是**全局**的——它与具体 ACR 无关，因此 SHALL NOT 放进按 `(PackageId, RotationId)` 归属的 `host-preferences.json`。

#### Scenario: 保存全局配置
- **WHEN** CombatRoutine configuration 被持久化
- **THEN** 不包含 feature-owned state

#### Scenario: 用户在设置里选了一瓶爆发药
- **WHEN** 用户在主设置窗口为某个主属性选定物品
- **THEN** 该选择写进全局 `Configuration.CombatRoutine` 并立即落盘，不写进任何按 rotation 归属的文件

#### Scenario: 尚未选择任何爆发药
- **WHEN** 配置里没有任何已选的爆发药
- **THEN** 该状态是合法的默认状态，宿主对相关动作报"解析不出物品"，而不是填入一个默认药

## ADDED Requirements

### Requirement: 宿主设置窗口按属性列出可选爆发药
宿主 SHALL 提供设置窗口，为四种主属性（力量/敏捷/智力/意力）各提供一个可选爆发药的下拉。候选 SHALL 由物品表自身字段判定（消耗品分类、进食类动作、`ItemFood` 参数），SHALL NOT 是硬编码的物品 id 清单，SHALL 按物品品级降序排列，并 SHALL 在同一窗口内标出当前职业对应的属性。窗口 SHALL 注册进 `WindowSystem`——只置位 `IsOpen` 而不注册，Dalamud 的"打开设置"入口不会有任何可见结果。

#### Scenario: 打开设置窗口
- **WHEN** 用户通过 Dalamud 的插件设置入口打开设置窗口
- **THEN** 窗口被绘制，四种属性各显示一个下拉，当前职业对应的那一项被标注

#### Scenario: 物品表里没有可识别的爆发药
- **WHEN** 过滤结果为空
- **THEN** 窗口明确说明未找到，而不是显示空下拉或静默什么都不画

#### Scenario: 已选的物品不再存在于物品表
- **WHEN** 配置里的物品 id 在候选列表中找不到（版本变动或物品被移除）
- **THEN** 该属性的预览显示"已失效，请重新选择"，而不是留空让人以为没选过
