# Machinist ACR — 机工士

1–100 级 PvE 单体 ACR，package `AEAssist.ACR.MachinistAI`，rotation `ai.mch`。只运行手写基线，包不引用 Core。现有循环、边界与测试入口见 [机工士单体基线](../../docs/ai-acr/machinist-baseline.md)。

- `MachinistPackageEntry`：装配方向、动作目录、标准控件与生命周期。
- `MachinistActions`：以稳定键和基础动作 id 声明技能，使用宿主解析的等级替换和解锁状态；职业事实取公共 AI 库的 `MachinistJobFacts`。
- `MachinistPolicy`：两条 resolver 与本场连击／野火的确认记忆；不跨帧保存借用快照。
- `MachinistSettings`：启用爆发开关的 schema。
- `loc/`：内嵌的中文和英文控件标签。
