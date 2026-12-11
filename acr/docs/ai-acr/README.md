# ACR 职业循环文档索引

`acr/src/` 下各 PvE 职业包均采用轻量化、零堆分配的纯优先级架构，依托 `AEAssist4.ACR.Common` 共享查询与 `PriorityChain` 原语实现。行为契约见 `../../openspec/specs/`，发布门禁见 `../combat-routine-release-baseline.md`。

## 各职业基线与复盘

| 文档 | 职责 |
|---|---|
| [strategy-optimization-playbook.md](strategy-optimization-playbook.md) | 跨职业纯优先级策略优化方法论、核心 API 杠杆与多轴 A/B 消融实验手册 |
| [bard-baseline.md](bard-baseline.md) | 吟游诗人 100 级 PvE 纯优先级循环、战歌 43/43/34 轴、爆发对齐、时间轴联动与死亡恢复 |
| [machinist-baseline.md](machinist-baseline.md) | 机工士 1–100 级 PvE 单体/AoE 循环、工具优先级与野火超荷对齐 |
| [warrior-baseline.md](warrior-baseline.md) | 战士 PvE 循环、兽魂倾泻、仇恨与减伤 |
| [white-mage-baseline.md](white-mage-baseline.md) | 白魔法师 PvE 治疗、驱散、团减与输出 |
| [pictomancer-baseline.md](pictomancer-baseline.md) | 绘灵法师 PvE 循环与画作调度 |
| [negative-results.md](negative-results.md) | 诗人规划/估值/离线搜索体系退场复盘与已确认机制硬边界 |
