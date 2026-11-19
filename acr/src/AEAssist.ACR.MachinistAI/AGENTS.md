# Machinist ACR — 机工士

1–100 级 PvE 单体与群攻 ACR，package `AEAssist.ACR.MachinistAI`，rotation `ai.mch`。只运行手写基线，包不引用 Core。现有循环、边界与测试入口见 [机工士基线](../../docs/ai-acr/machinist-baseline.md)。

- `MachinistPackageEntry`：装配方向、动作目录、标准控件与生命周期。
- `MachinistActions`：以稳定键和基础动作 id 声明技能，使用宿主解析的等级替换和解锁状态；职业事实取职业包 `src/AEAssist4.JobPack.Machinist/` 的 `MachinistJobFacts`。
- `MachinistPolicy`：两条 resolver 与按执行会话隔离的连击／野火确认记忆；循环启动由宿主裁决，不重复检查进战状态，不跨帧保存借用快照。
- `MachinistOpener`：倒计时整备与归零首发，取消由宿主 plan 处理，第二次整备留给开怪五秒后的工具技。
- `MachinistAoe`：当前目标方向的 12 码扇形覆盖、自身毒菌 DoT 的刷新，以及自动弩与单体过热弹回转能力技的收益比较。
- `MachinistTargeting`：在框架预过滤候选上复用 GCD 策略，只读预估下一发群攻的扇形、直线与圆形收益；缓存评估视图并在出口释放借用引用。
- `MachinistSettings`：启用爆发、启用群攻开关的 schema。
- `loc/`：内嵌的中文和英文控件标签。
