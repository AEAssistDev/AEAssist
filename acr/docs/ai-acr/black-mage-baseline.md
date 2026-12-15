# 黑魔法师 PvE ACR（7.58 国服口径）

`BlackMageAI` 的旋转标识为 `AEAssist.ACR.BlackMageAI::ai.blm`，按有效等级覆盖 1–100 级。将 `Output/<配置>/ACR/BlackMageAI/` 整个目录交给 AEAssist4，宿主扫描后按职业选择。设置中的「倒计时预读爆炎」默认启用。

- 无倒计时且双方均未进战时，选中敌人不会主动开怪。目标已进战时由常规循环跟进。
- 倒计时开怪依据帧上实际咏唱时长在零秒前预读 `爆炎`（低等级回退 `火炎`/`冰结`），入战进入星极火 III 并生成 `云砧`。
- 满级单体遵循星极火 III / 灵极冰 III 永久状态循环：`炽炎` 积攒 6 层星极魂 → `耀星` → `悖论`（触发 `火苗`）→ 瞬发 `绝望` → `冰封` → `冰澈` → `悖论` → `火苗`/`爆炎`；通过 `魔泉`（84 级后 100 秒冷却）直接回满魔力并补齐 3 层灵极心、`悖论` 与 `云砧` 续打第二轮星极火爆发。
- `通晓` 随 30 秒天语计时与 `详述` 累积，满层前及时消耗 `异言`（2+ 目标改打 `秽浊`）并在队友高增伤团辅与终战窗口集中倾泻；`黑魔纹`（2 层充能、15% 加速）与 `三连咏唱`（2 层充能）围绕开场、团辅窗、停手前止损及移动瞬发调度，`即刻咏唱` 补充移动与星极火双插窗口。
- `云砧` 触发的 `高闪雷` / `高震雷` 遵守时间轴 `DotBlacklist` 与目标存活/停手剩余时间门禁，临近续期或即将被转冰/魔泉覆盖时无损刷新。
- 群体循环在 2 目标顺劈启用 `核爆` + `耀星` + `秽浊` + `高震雷`；3+ 目标使用 `高冰冻` → `玄冰` → `高烈炎` → 双 `核爆` → `耀星`。启用宿主目标选择器时，按 5 雅尔姆圆形预期总威力自动挑选最密集群落，并遵守排除标记。
- 开启宿主「自动减伤」后，优先对可达施法源施放 `昏乱`（98 级后 15 秒），冷却或不可达时回退自身 `魔罩`。同时注册标准化命令 `mit.party.addle`、`mit.self.manaward` 与 `util.anti_kb`（`沉稳咏唱`）及对应 `CommandSpec` 和热键。
- 内置 `BlackMageJobDefinition` 提供 `polyglot`、`umbralIce`、`astralFire`、`umbralHearts`、`astralSoul` 与 `paradox` 时间轴字段及探针输出。

## 策略机制与时间轴感知

- **时间轴前瞻与团辅感知**：通过 `ICombatRoutinePackageHost` 接入 `ICombatTimeline` 与 `AcrTimelineView`，按引用对比零分配刷新。遵守副本 `BurstWindows`、停手窗口与终战窗口（`FightRemainingMs <= 12s`）；`NextDowntimeInMs <= 10s` 时保留 `黑魔纹`，无目标停机期间自动转冰并使用 `灵极魂` 补满灵极冰 III、灵极心与魔力。同步接入 `RaidBuffQuery.ActiveRemainingMs(..., excludePlayerSource: true)`，在队友团辅期间倾泻 `异言`/`秽浊`、对齐 `黑魔纹` 与 `三连咏唱`。
- **Idle oGCD 魔泉接管**：当星极火耗尽魔力（`< 800`）且 `魔泉` 就绪时，经 `ResolverLane.Always`（`AllowIdleOgcd`）与转冰守卫确保不误切 `冰封` 丢失星极火。
- **公共原语复用与异常保护**：`BlackMagePolicy` 复用 `MotionStateTracker` 追踪连续静止停稳（四人本小怪 `黑魔纹` 需停稳 `>= 1500ms`）与战斗内失目标防抖（`>= 1500ms` 后才转冰）；统一使用 `SettingQuery.ReadBoolOrDefault`、`DungeonTrashQuery.IsDungeonTrash` 与 `TargetQuery.CanReach`。针对异常低蓝星极火状态（`< 800 MP` 且魔泉冷却）保护 `火苗` 不被低蓝消耗，并立即回转 `冰封` 恢复魔力。
- **双模式预设（`4.3.0`）**：通过 `AddMutation` + `AddPreset` 提供 `preset.high_end`（开启 `countdown-pull` 与 `auto-umbral-soul`，关闭 `dungeon-save-burst` 以在高难环境无条件倾泻爆发与 DoT）与 `preset.dungeon`（全开 `countdown-pull`、`auto-umbral-soul` 与 `dungeon-save-burst` 迷宫便利开关）。

## 基准观测快照（`BlackMageStrategyBenchmarkTests`，Seed 1）

| Scenario | Mode | rPPS | Support Window Share | FlareStarCount | PolyglotOvercapMs | Failed |
|---|---|---:|---:|---:|---:|---:|
| free-390 | reactive | `371.09` | `22.20%` | `11` | `0` | `0` |
| lindwurm | timeline | `375.13` | `25.16%` | `10` | `0` | `0` |
| m1s | timeline | `374.58` | `21.70%` | `15` | `0` | `0` |
| m2s | timeline | `344.92` | `15.40%` | `15` | `1000` | `0` |
| m3s | timeline | `371.51` | `20.63%` | `18` | `0` | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.BlackMageAI/AEAssist.ACR.BlackMageAI.csproj -c Debug -p:Platform=x64
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr-dir Output/Debug/ACR --acr BlackMageAI --schedules-dir test/AEAssist4.Simulation/Schedules
```
