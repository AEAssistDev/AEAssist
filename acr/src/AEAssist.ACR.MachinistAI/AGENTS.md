# Machinist ACR — 机工士

1–100 级 PvE 单体与AoE ACR，package `AEAssist.ACR.MachinistAI`，rotation `ai.mch`。只运行手写基线，包不引用 Core。现有循环、边界与测试入口见 [机工士基线](../../docs/ai-acr/machinist-baseline.md)。

- `MachinistPackageEntry`：装配方向、动作目录、标准控件与生命周期。
- `MachinistActions`：以稳定键和基础动作 id 声明技能，使用宿主解析的等级替换和解锁状态；职业事实取职业包 `src/AEAssist4.JobPack.Machinist/` 的 `MachinistJobFacts`。
- `MachinistPolicy`：两条 resolver 读取玩家帧快照的连击，野火确认与倒计时整备按执行会话隔离；循环启动由宿主裁决。
- `MachinistOpener`：倒计时整备与归零首发，取消由宿主 plan 处理，第二次整备留给开怪五秒后的工具技。
- `MachinistAoe`：当前目标方向的 12 码扇形覆盖、自身毒菌 DoT 的刷新，以及自动弩与单体过热弹回转能力技的收益比较。
- `MachinistTargeting`：在框架预过滤候选上复用下一发 GCD 预测，扇形命中与毒菌时长的测量结果由选招和评分共用。
- `MachinistMitigation`：响应宿主的AoE减伤请求，按现有减伤覆盖和动作状态选择策动或武装解除。
- `MachinistSettings`：野火仅用于 Boss 与召唤电能的 schema。爆发和AoE开关从宿主战斗帧读取。
- `loc/`：内嵌的中文和英文控件标签。
