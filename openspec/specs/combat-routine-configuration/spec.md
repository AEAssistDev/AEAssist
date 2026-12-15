# combat-routine-configuration Specification

## Purpose


规定宿主的运行时配置、各功能自有的持久化、原子存储与迁移边界。要回答的是"这份数据归谁"、"什么时候算真的存住了"、"旧版本留下的数据怎么安全地搬到新形状"这三件事各自的边界在哪。

## Requirements

### Requirement: 全局配置仅保存宿主运行状态
`Configuration.CombatRoutine` SHALL 包含总开关、选中的 rotation、重载目录、诊断偏好、安全许可，以及宿主级用户偏好，不得包含 authoring、热键或 timeline 数据。爆发药物品和内丹血量阈值是全局偏好，SHALL NOT 放进按 `(PackageId, RotationId)` 归属的 `host-preferences.json`。内丹血量阈值在主界面「技能」页配置，默认 30%，设为 0 关闭。

#### Scenario: 保存全局配置
- **WHEN** CombatRoutine 配置被持久化
- **THEN** 不包含各功能自有的状态

#### Scenario: 用户在设置里选了一瓶爆发药
- **WHEN** 用户在主设置窗口为某个主属性选定物品
- **THEN** 该选择写进全局 `Configuration.CombatRoutine` 并立即落盘，不写进任何按 rotation 归属的文件

#### Scenario: 尚未选择任何爆发药
- **WHEN** 配置里没有任何已选的爆发药
- **THEN** 该状态是合法的默认状态，宿主对相关动作报"解析不出物品"，而不是填入一个默认药

### Requirement: 框架调度共通技能
启用战斗调度时，宿主 SHALL 独立于当前 ACR 决定共通技能，再走统一动作提交和确认流程。内丹仅在 PvE 战斗中由可使用内丹的近战或远程物理输出职业对自己施放。玩家必须存活，血量已知且不高于全局阈值，技能已解锁且可用。读条、动画锁和调度停手时不得提交。GCD 转动时使用常规能力技插槽，GCD 空闲时可自疗，无需选中敌对目标。

自动醒梦（`LucidDreaming`）调度 SHALL 显式排除黑魔法师（`JobId.BlackMage`），避免在灵极冰回蓝或火阶段空蓝转换期被宿主误插多余的醒梦能力技。

当开启自动康复（`AutoCleanse`）且帧快照世界提示（`ShouldCleansePlayers`）或小队状态表明存在可驱散的有害状态时，宿主 SHALL 在可执行窗口内由治疗职业按统一提交流程调度 `Esuna`。

当开启自动平 A 管理（`AutoAutos`）时，宿主 SHALL 在开怪倒计时期间阻止提前自动平 A，并在外部提示进入反伤或热病类禁打模式时暂停自动平 A。

#### Scenario: 黑魔法师低蓝时不触发自动醒梦
- **WHEN** 玩家职业为 `JobId.BlackMage`，战斗中当前 MP 低于醒梦阈值且自动醒梦阈值为开启状态
- **THEN** 宿主共通技能决策不选择也不提交 `LucidDreaming`

#### Scenario: 开启自动康复时为可驱散队友施放康复
- **WHEN** 玩家为治疗职业且开启 `AutoCleanse`，当前帧存在可驱散目标且满足执行窗口与无停手约束
- **THEN** 宿主调度 `Esuna` 经过标准冻结、实时校验与提交链路执行

#### Scenario: 开启自动平 A 管理时在倒计时或禁打机制期间抑制平 A
- **WHEN** 玩家开启 `AutoAutos`，当前处于开怪倒计时中或处于反伤/热病停手抑制期
- **THEN** 宿主抑制自动攻击开启，避免提前开怪或触发反伤致死

### Requirement: 四个业务文件各有独立的 owner
宿主 SHALL 拥有 `host-preferences.json`、`acr-private-settings.json`、`rotation-control-panel.json`、`rotation-hotkeys.json` 这四个业务文件（见 `RotationUiStore` 的文件名常量）。条目 SHALL 以 `(PackageId, RotationId)` 与 definition key 标识。时间轴变量的声明写在每份 timeline JSON 自己的 `variables` 数组里，不进这四个文件。

#### Scenario: Timeline 与 authoring 同时保存
- **WHEN** 两类数据同时变化
- **THEN** 各自 payload 和 revision 独立

### Requirement: AtomicJsonStore 为共享基础设施
四个文件 MAY 复用同一个 `AtomicJsonStore<T>`。envelope SHALL 只包含 `formatVersion`、单调递增的 `revision` 与带类型的 `payload`。不得加入 payload hash、migration ledger、fingerprint 或 evidence 字段。

#### Scenario: Envelope 包含未知字段
- **WHEN** 加载器读取不符合当前 envelope schema 的文件
- **THEN** 该文件无效，并尝试回退到备份

### Requirement: Store 异步单飞并原子替换
每个文件 SHALL 只有一个活跃的写入方；新的候选合并成最新 revision。写入方 SHALL 使用同目录下的临时文件、flush、原子替换与单一备份。启动时按 main、backup、defaults 恢复；I/O 失败不得改变已发布的内存状态。

#### Scenario: 替换之前崩溃
- **WHEN** 临时文件已写入，但主文件还没替换
- **THEN** 重启后继续使用有效的主文件

### Requirement: Migration 是纯函数
每个 format version migration SHALL 是无 I/O、无回调、无全局 mutation 的 `old payload -> new payload` 纯函数。迁移链任一步失败 SHALL 放弃该文件并尝试 backup 或 defaults。旧文件导入 SHALL 只读取允许字段且不得写回旧文件。

#### Scenario: Migration 重复执行
- **WHEN** 相同旧 payload 再次加载
- **THEN** 产生逐字段相同的新 payload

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

### Requirement: 宿主战斗稳定性与机制协同配置
`Configuration.CombatRoutine` SHALL 支持持久化以下全局开关与阈值配置，提供安全默认值与中英双语本地化文案，并在设置界面可供玩家显式调整：
- 读条被打断防抖窗口时长（`CastSettleHoldMs`，默认 `500ms`，设为 `0` 可关闭）。
- 无效目标与重复复活自动打断开关（`CancelCastOnDeadTarget`，默认开启或按安全默认值持久化）。
- 宿主自动康复开关（`AutoCleanse`，默认关闭或按安全默认值持久化）与宿主自动平 A 管理开关（`AutoAutos`，默认关闭）。

#### Scenario: 调整并持久化稳定性配置
- **WHEN** 用户在宿主设置面板修改 `CastSettleHoldMs`、`CancelCastOnDeadTarget`、`AutoCleanse` 或 `AutoAutos`
- **THEN** 配置写入全局 `Configuration.CombatRoutine` 并在后续帧立即生效，同时遵循全部本地化键约定（`AEAS0001` 无源码中文字符）
