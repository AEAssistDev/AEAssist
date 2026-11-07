# CombatRoutine Training

离线训练与保真测量的公共库：只放与职业无关的口径与算法，职业 id 由 `FidelityProfile` 注入。被 `AEAssist4.BardAI.Trainer` 与 `AEAssist4.CombatRoutine.Fidelity` 引用。

## 目录

- `FidelityProfile.cs` — 职业事实：DoT 状态、自动攻击 id、认证 buff 集合。
- `FidelityEvents.cs` — 日志事件与窗口记录（cast / DoT 窗口 / 跳 / 伤害 / 死亡 / buff 区间 / proc 归因）。
- `FidelityReplayFacts.cs` — 重放共用口径：状态 guid 偏移、滞留队列原因。
- `FidelityMeasurement.cs` — 日志与世界的事件级对齐（cast / DoT 窗口 / 全局跳 / buff 区间）。
- `FidelityStrictMatcher.cs` — 严格一对一认证匹配器（precision / recall 分开）。
- `FidelityCastLedger.cs` — 原始 cast 证据（目标 actor、包号、源行号）。
- `FidelityCertification.cs` — 认证门判据与四态结果。
- `CsvTable.cs` — 训练日志的 CSV 表读写。
- `WeightsJson.cs` — 策略权重与元数据的 JSON 读写。

## 约定

- 不写死任何职业 id；测量入口读 `FidelityMeasurement.Profile`，由职业适配层在启动时设置。
- 时间一律用战斗毫秒；容差是常量，改动要同步报告契约。
- 纯函数优先；不读文件、不读世界，输入由调用方构造。

```powershell
dotnet build tools/AEAssist4.CombatRoutine.Training -c Debug -p:Platform=x64
```
