## MODIFIED Requirements

### Requirement: 框架调度共通技能
启用战斗调度时，宿主 SHALL 独立于当前 ACR 决定共通技能，再走统一动作提交和确认流程。内丹仅在 PvE 战斗中由可使用内丹的近战或远程物理输出职业对自己施放。玩家必须存活，血量已知且不高于全局阈值，技能已解锁且可用。读条、动画锁和调度停手时不得提交。GCD 转动时使用常规能力技插槽，GCD 空闲时可自疗，无需选中敌对目标。

自动醒梦（`LucidDreaming`）调度 SHALL 显式排除黑魔法师（`JobId.BlackMage`），避免在灵极冰回蓝或火阶段空蓝转换期被宿主误插多余的醒梦能力技。

当开启自动康复（`AutoCleanse`）且帧快照世界提示（`ShouldCleansePlayers`）或小队状态表明存在可驱散的有害状态时，宿主 SHALL 在可执行窗口内由治疗职业按统一提交流程调度 `Esuna`。

当开启自动平 A 管理（`AutoAutos`）时，宿主 SHALL 在开怪倒计时期间阻止提前自动平 A，并在外部提示进入反伤或热病类禁打模式时暂停自动平 A。

#### Scenario: 保存全局配置
- **WHEN** CombatRoutine 配置被持久化
- **THEN** 不包含各功能自有的状态

#### Scenario: 用户在设置里选了一瓶爆发药
- **WHEN** 用户在主设置窗口为某个主属性选定物品
- **THEN** 该选择写进全局 `Configuration.CombatRoutine` 并立即落盘，不写进任何按 rotation 归属的文件

#### Scenario: 尚未选择任何爆发药
- **WHEN** 配置里没有任何已选的爆发药
- **THEN** 该状态是合法的默认状态，宿主对相关动作报"解析不出物品"，而不是填入一个默认药

#### Scenario: 黑魔法师低蓝时不触发自动醒梦
- **WHEN** 玩家职业为 `JobId.BlackMage`，战斗中当前 MP 低于醒梦阈值且自动醒梦阈值为开启状态
- **THEN** 宿主共通技能决策不选择也不提交 `LucidDreaming`

#### Scenario: 开启自动康复时为可驱散队友施放康复
- **WHEN** 玩家为治疗职业且开启 `AutoCleanse`，当前帧存在可驱散目标且满足执行窗口与无停手约束
- **THEN** 宿主调度 `Esuna` 经过标准冻结、实时校验与提交链路执行

#### Scenario: 开启自动平 A 管理时在倒计时或禁打机制期间抑制平 A
- **WHEN** 玩家开启 `AutoAutos`，当前处于开怪倒计时中或处于反伤/热病停手抑制期
- **THEN** 宿主抑制自动攻击开启，避免提前开怪或触发反伤致死

## ADDED Requirements

### Requirement: 宿主战斗稳定性与机制协同配置
`Configuration.CombatRoutine` SHALL 支持持久化以下全局开关与阈值配置，提供安全默认值与中英双语本地化文案，并在设置界面可供玩家显式调整：
- 读条被打断防抖窗口时长（`CastSettleHoldMs`，默认 `500ms`，设为 `0` 可关闭）。
- 无效目标与重复复活自动打断开关（`CancelCastOnDeadTarget`，默认开启或按安全默认值持久化）。
- 宿主自动康复开关（`AutoCleanse`，默认关闭或按安全默认值持久化）与宿主自动平 A 管理开关（`AutoAutos`，默认关闭）。

#### Scenario: 调整并持久化稳定性配置
- **WHEN** 用户在宿主设置面板修改 `CastSettleHoldMs`、`CancelCastOnDeadTarget`、`AutoCleanse` 或 `AutoAutos`
- **THEN** 配置写入全局 `Configuration.CombatRoutine` 并在后续帧立即生效，同时遵循全部本地化键约定（`AEAS0001` 无源码中文字符）
