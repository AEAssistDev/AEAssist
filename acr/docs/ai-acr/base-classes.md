# 基础职业 ACR（1–30 级）

每个战斗基础职业在对应特职策略包内提供一个独立 rotation，复用特职优先级规则，但按基础职业身份、无量谱、规则等级上限 30 运行：

| 基础职业 | 特职包 | RotationId | 显示名 | 动作目录 |
| --- | --- | --- | --- | --- |
| 剑术师（GLA） | PaladinAI | `ai.gla` | Gladiator | `PaladinActionTable.ForLevel(30)` |
| 格斗家（PGL） | MonkAI | `ai.pgl` | Pugilist | `MonkActionTable.ForLevel(30)` |
| 斧术师（MRD） | WarriorAI | `ai.mrd` | Marauder | `WarriorActionTable.ForLevel(30)` |
| 枪术师（LNC） | DragoonAI | `ai.lnc` | Lancer | `DragoonActionTable.ForLevel(30)` |
| 弓箭手（ARC） | BardAI | `ai.arc` | Archer | `BardActionTable.ForLevel(30)` |
| 幻术师（CNJ） | WhiteMageAI | `ai.cnj` | Conjurer | `WhiteMageActionTable.ForLevel(30)` |
| 咒术师（THM） | BlackMageAI | `ai.thm` | Thaumaturge | `BlackMageActionTable.ForLevel(30)` |
| 秘术师（ACN） | SummonerAI | `ai.acn` | Arcanist | `SummonerActionTable.ForLevel(30)` |
| 双剑士（ROG） | NinjaAI | `ai.rog` | Rogue | `NinjaActionTable.ForLevel(30)` |

## 行为约束

- 策略按 `expectedJob`、`allowMissingGauge`、`maxRuleLevel` 参数化；基础职业的 `maxRuleLevel` 固定为 30，即使帧等级更高也只按 ≤30 级规则选招。
- 基础职业没有游戏内特职量谱，策略使用默认量谱；低等级规则由动作可用性、等级门槛与状态判断约束。
- 每个基础职业使用独立 UI 前缀（如 `ai.gla`、`ai.cnj`）和最少热键/命令，不注册 30 级前不可用的高等级技能命令，不启用自动真北。
- 宿主存在基础职业专用 rotation 时，只把该 rotation 作为该基础职业的候选并只读写基础职业偏好键；没有专用 rotation 时才回退到特职映射，且只用于界面/偏好，不会在基础职业帧上执行特职 ACR 回调。
- 每个包的时间轴 API 导出首个 rotation 保持原文件名，其余 rotation 使用带 rotation id 后缀的文件名。
