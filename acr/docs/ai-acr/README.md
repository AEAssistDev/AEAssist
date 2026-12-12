# ACR 职业循环文档索引

`acr/src/` 下各 PvE 策略包均采用轻量化、零堆分配的纯优先级架构，依托 `AEAssist4.ACR.Common` 共享查询与 `PriorityChain` 原语实现。行为契约见 `../../openspec/specs/`，发布门禁见 `../combat-routine-release-baseline.md`。

内丹和醒梦由宿主「共通技能」页的 HP、MP 阈值统一控制，设为 0 可分别关闭。职业循环可以读取技能状态，不会自行施放这两项技能。「自动减伤」开关不控制内丹。

## 各职业基线与复盘

[国服 7.58 循环核对](rotation-review-7.58.md) 汇总 23 个职业的攻略版本、循环修正和离线验证范围。

| 文档 | 职责 |
|---|---|
| [strategy-optimization-playbook.md](strategy-optimization-playbook.md) | 跨职业纯优先级策略优化方法论、核心 API 杠杆与多轴 A/B 消融实验手册 |
| [bard-baseline.md](bard-baseline.md) | 吟游诗人 100 级 PvE 纯优先级循环、战歌 43/43/34 轴、爆发对齐、时间轴联动与死亡恢复 |
| [machinist-baseline.md](machinist-baseline.md) | 机工士 1–100 级 PvE 单体/AoE 循环、工具优先级与野火超荷对齐 |
| [dancer-baseline.md](dancer-baseline.md) | 舞者 1–100 级 PvE 舞伴/标准舞步/技巧舞步爆发循环 |
| [monk-baseline.md](monk-baseline.md) | 武僧 1–100 级 PvE 功力/必杀技/红莲桃园爆发循环 |
| [dragoon-baseline.md](dragoon-baseline.md) | 龙骑士 1–100 级 PvE 连击、红龙血与双爆发窗口对齐 |
| [ninja-baseline.md](ninja-baseline.md) | 忍者 1–100 级 PvE 结印忍术、天地人、忍气与百雷铳爆发循环 |
| [samurai-baseline.md](samurai-baseline.md) | 武士 1–100 级 PvE 闪剑气、明镜雪月花与彼岸花循环 |
| [reaper-baseline.md](reaper-baseline.md) | 钐镰客 1–100 级 PvE 死之烙印、夜游魂与双附体爆发循环 |
| [viper-baseline.md](viper-baseline.md) | 蝰蛇剑士 1–100 级 PvE 双刀身法、祖灵降临与蛇魂爆发循环 |
| [warrior-baseline.md](warrior-baseline.md) | 战士 PvE 循环、兽魂倾泻、仇恨与减伤 |
| [paladin-baseline.md](paladin-baseline.md) | 骑士 PvE 循环、忠义/安魂圣灵、仇恨与减伤 |
| [dark-knight-baseline.md](dark-knight-baseline.md) | 暗黑骑士 PvE 循环、暗血/暗影、仇恨与减伤 |
| [gunbreaker-baseline.md](gunbreaker-baseline.md) | 绝枪战士 PvE 循环、晶壤子弹、续剑与减伤 |
| [white-mage-baseline.md](white-mage-baseline.md) | 白魔法师 PvE 治疗、驱散、团减与输出 |
| [scholar-baseline.md](scholar-baseline.md) | 学者 PvE 治疗、以太/妖精量谱、连环计与输出 |
| [astrologian-baseline.md](astrologian-baseline.md) | 占星术士 PvE 治疗、奥秘卡抽发、团辅与输出 |
| [sage-baseline.md](sage-baseline.md) | 贤者 PvE 治疗、蛇胆/均衡、团减与输出 |
| [pictomancer-baseline.md](pictomancer-baseline.md) | 绘灵法师 PvE 循环与画作调度 |
| [black-mage-baseline.md](black-mage-baseline.md) | 黑魔法师 1–100 级 PvE 冰火循环、耀星与黑魔纹调度 |
| [summoner-baseline.md](summoner-baseline.md) | 召唤师 1–100 级 PvE 亚灵神与三蛮神循环 |
| [red-mage-baseline.md](red-mage-baseline.md) | 赤魔法师 1–100 级 PvE 连续咏唱与魔元近战连击 |
| [blue-mage-baseline.md](blue-mage-baseline.md) | 青魔法师 1–80 级动态装配技能池、月笛爆发与以太复制策略 |
| [beastmaster-baseline.md](beastmaster-baseline.md) | 驯兽师 1–50 级兽笛召唤、兽心技协作与技力管理 |
| [negative-results.md](negative-results.md) | 诗人规划/估值/离线搜索体系退场复盘与已确认机制硬边界 |
