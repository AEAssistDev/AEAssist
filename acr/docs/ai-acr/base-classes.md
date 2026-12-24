# 基础职业 ACR（1–30 级）

独立 `BaseClassAI` 包在一个包内提供九个基础职业的 rotation，复用对应特职策略但按基础职业身份、无量谱、规则等级上限 30 运行；各特职包不新增 rotation、不改变原特职行为。

| 基础职业 | RotationId | 显示名 | 复用策略 | 动作目录 |
| --- | --- | --- | --- | --- |
| 剑术师（GLA） | `ai.gla` | Gladiator | PaladinAI | 等级 ≤30 的动作 + 药水 |
| 格斗家（PGL） | `ai.pgl` | Pugilist | MonkAI | 等级 ≤30 的动作 + 药水 |
| 斧术师（MRD） | `ai.mrd` | Marauder | WarriorAI | 等级 ≤30 的动作 + 药水 |
| 枪术师（LNC） | `ai.lnc` | Lancer | DragoonAI | 等级 ≤30 的动作 + 药水 |
| 弓箭手（ARC） | `ai.arc` | Archer | BardAI | 等级 ≤30 的动作 + 药水 |
| 幻术师（CNJ） | `ai.cnj` | Conjurer | WhiteMageAI | 等级 ≤30 的动作 + 药水 |
| 咒术师（THM） | `ai.thm` | Thaumaturge | BlackMageAI | 等级 ≤30 的动作 + 药水 |
| 秘术师（ACN） | `ai.acn` | Arcanist | SummonerAI | 等级 ≤30 的动作 + 药水 |
| 双剑士（ROG） | `ai.rog` | Rogue | NinjaAI | 等级 ≤30 的动作 + 药水 |

## 行为约束

- 基础职业 rotation 在回调边界把帧归一为对应特职身份（等级上限截到 30），优先透传匹配的真实量谱（格斗家/咒术师/秘术师由宿主按对应特职分区读取真实量谱），其余无量谱职业或离线无量谱环境下回退为特职策略所需的默认量谱（秘术师兜底默认视为宝石兽已在场，避免死循环补召）。
- 只保留 30 级前可用的动作目录条目（药水占位保留），不注册特职起手 plan、高等级命名命令或自动真北。
- 每个基础职业使用独立 UI 前缀、通用控件/热键窗格与调试面板，不暴露特职专属设置。
- 宿主存在基础职业专用 rotation 时，只把该 rotation 作为该基础职业的候选并只读写基础职业偏好键；没有专用 rotation 时才回退到特职映射，且只用于界面/偏好，不会在基础职业帧上执行特职 ACR 回调。
- 每个包的时间轴 API 导出首个 rotation 保持原文件名，其余 rotation 使用带 rotation id 后缀的文件名。
