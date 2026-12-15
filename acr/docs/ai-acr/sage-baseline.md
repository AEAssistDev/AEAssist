# 贤者 PvE 基线

适用 1–100 级 PvE，按客户端解锁与同步等级计算伤害与减伤收益。循环键 `AEAssist.ACR.SageAI::ai.sge`，策略包位于 `Output/<配置>/ACR/SageAI/`（`SageAI.dll`）。

## 模块分工

| 职责 | 实现 |
|---|---|
| 包入口与时间轴 | `SagePackageEntry` 实现 `ICombatRoutinePackageHost`，将宿主 `ICombatTimeline` 注入 `SagePolicy` 并在 `OnEnter` / `OnUpdate` 零分配刷新 `AcrTimelineView`；注册 8 条带 `CommandSpec` 的命名命令与 `SageDebugPanel` |
| 职业事实与模拟钩子 | `SageActionTable` 声明 7.58 国服 1–100 级动作、威力、DoT 与状态；`SageGaugeModel` 维护蛇胆（20 秒充能）/蛇刺/均衡与 4 项自定义时间轴字段；`SageSimulationHooks` 结算均衡变招、蛇胆/蛇刺消耗、根素回复、拯救与活化 |
| 输出与时机 | `SageDamage` 以 `PriorityChain` + `readonly ref struct` 零分配求值：结合 `AcrTimelineView`（终战/停手/爆发窗/DoT 黑名单）、`RaidBuffQuery`（2m 团辅对齐）、`DungeonTrashQuery`（4 人本残血小怪波次保留 `心神风息`、`魂灵风息` 与低余量 DoT）、`TargetQuery.CanReach`（原生可达性校验）、`发炎III` 充能防溢出与团辅双层蓄能、`心神风息` 60 秒对齐、`魂灵风息` 120 秒调度、`均衡注药III`/`均衡失衡` 维护及移动 `箭毒II` |
| 治疗、心关与减伤 | `SageHealing` 接入 `HealerStatusQuery`（`均衡诊断`/`均衡预后` 施放前防顶学者鼓舞与未到期均衡盾；优先急救 `死而不僵`，`行尸走肉` 期间暂缓核心单奶/死刑单保），分级处理紧急/群体/单体治疗、蛇胆 3 豆或 2 豆临溢出且 `MP <= 90%` 优先 `灵橡清汁` 回蓝 + `根素` 充能（残血停手保留）、能力技织入窗自动 `心关` 挂给存活坦克，以及多段分摊/团伤机制回调 |
| 驱散 | `SageCleanse` 以 `康复` 驱散射程内队员可净化减益状态 |
| 玩家控制 | `SageSettings` 提供 `heal`（自动治疗）、`esuna`（自动康复）、`auto_kardia`（自动心关）与 `dungeon-save-burst`（道中留爆发，默认开）开关、4 组减伤热键及 `preset.high_end` / `preset.dungeon` 双预设；全部设置通过 `SettingQuery.ReadBoolOrDefault` 零分配安全读取 |

- **决策优先级（`SagePolicy`）**：紧急治疗能力技窗口让渡 → 紧急治疗 GCD → `康复` 驱散 → 常规治疗 GCD → 输出 GCD（`eukrasian-dyskrasia-finish` → `eukrasian-dosis-finish` → `phlegma-burst-or-cap` → `pneuma-burst` → `eukrasia-aoe-dot` → `eukrasia-dot-primary` → `eukrasia-dot-secondary` → `toxikon-aoe-or-dump` → `dyskrasia-aoe` → `pneuma-filler` → `dosis-filler` → `toxikon-movement` → `eukrasia-movement-dot` → `dyskrasia-movement`）→ 空闲 oGCD（`AllowIdleOgcd`）；oGCD lane 优先治疗/减伤与蛇胆防溢出，空余插槽交 `心神风息`。
- **时间轴字段**：蛇胆/蛇刺/均衡在 `jobGauge` 中公开 `addersgall`（0–3）、`addersting`（0–3）、`eukrasia`（0–1）、`addersgallTimerMs`（0–20000，满蛇胆时为 0）。
- **控制命令**：`mit.party.kerachole`、`mit.party.holos`、`mit.party.panhaima`、`mit.party.philosophia`、`mit.ally.taurochole`、`mit.ally.haima`、`mit.ally.krasis`、`util.anti_kb`。

## 离线无头基准快照（`seed=1`，Debug 模拟世界）

| 场景 | 模式 | rPPS | Contribution | Support Share | Dot Uptime | Phlegma In Support | Psyche In Support | Addersgall Overcap | Failed |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `free` (390s) | reactive | `207.57` | `62790` | `28.81%` | `98.46%` | `7/11` | `4/7` | `2500ms` | `0` |
| `lindwurm` (390s) | timeline | `204.25` | `60090` | `27.81%` | `97.53%` | `5/11` | `4/4` | `2500ms` | `0` |
| `m1s` (515.9s) | timeline | `194.61` | `77810` | `28.67%` | `98.17%` | `9/14` | `5/5` | `2500ms` | `0` |
| `m2s` (573.3s, 2T) | timeline | `200.80` | `86290` | `18.79%` | `95.74%` | `4/15` | `3/5` | `2200ms` | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.SageAI/AEAssist.ACR.SageAI.csproj -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.SageCombatRunTests -class AEAssist4.CombatRoutine.Tests.SageStrategyBenchmarkTests
```

技能 ID、等级、咏唱/复唱、充能层数、射程与状态 ID 均核对自国服 7.58 Lumina 数据（`SGE.json`、`role-actions.json`、`statuses.json` 及 `Action` / `Trait` / `Status` 表）。
