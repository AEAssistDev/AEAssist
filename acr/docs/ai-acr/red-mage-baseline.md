# 赤魔法师 PvE ACR

`RedMageAI` 的旋转标识为 `AEAssist.ACR.RedMageAI::ai.rdm`，按有效等级覆盖国服 7.58 版本 1–100 级。请配套更新宿主和 `Output/<配置>/ACR/RedMageAI/`，宿主扫描后按职业选择。「倒计时开怪」和「自定义起手」默认启用。

- 无倒计时且双方均未进战时，选中敌人不会主动开怪。目标已进战时由常规循环跟进。
- 100 级同时开启自定义起手、爆发与 AoE 时，建议倒计时至少 15 秒。剩余 15 秒使用「促进」，剩余 10 秒取消「促进」并保留「显贵冲击预备」，剩余约 4.5 秒预读「赤暴雷」。固定序列执行期间常规循环暂停补位，超出近战距离时跳过「交剑」，计划结束后恢复常规循环。
- 关闭自定义起手时按实际咏唱时间预读「赤暴风」，低等级按可用魔法降级。
- 核心循环围绕「连续咏唱」织入长读条魔法（激荡/赤火炎/赤飞石 -> 赤暴雷/赤暴风），保持黑白魔元差值小于 30 以避免失衡半减；三目标及以上切换「赤震雷/赤烈风 -> 冲击」群体循环。
- 爆发调度对齐 120 秒「鼓励」（7.58 自身魔法伤害提高 10%、队员伤害提高 5%）与 110 秒「魔元化」（3 档「魔法剑术」免魔元并延长近战连击射程至 25 米），同步打出 Lv92「荆棘环绕」、Lv100「光芒四射」、Lv96「显贵冲击」，并将「短兵相接」与「交剑」充能池对齐至爆发窗且防止满层溢出；「飞刺」（25s）与「六分反击」（35s）卡冷却施放。
- 魔元连击与收尾连击优先顺序为：`魔回刺 -> 魔交击斩 -> 魔连攻`（群体 3+ 目标为 `魔划圆斩·一段 -> 二段 -> 三段`）`-> 赤核爆/赤神圣`（优先补齐较低一侧魔元以必定触发赤火炎/赤飞石预备）`-> 焦热 -> 决断`。
- 启用宿主目标选择器后，副本战斗中按圆形 5m（冲击/散碎/赤核爆/赤神圣/焦热/显贵冲击/荆棘环绕/光芒四射）、圆形 6m（六分反击）、扇形 8m（魔划圆斩三连）及直线 25×4m（决断）计算预期总威力，计入 55% 副目标衰减与排除标记规则。
- 统一控制面注册标准命令 `mit.party.addle`（昏乱）、`mit.party.magick_barrier`（抗死）与 `util.anti_kb`（沉稳咏唱）；开启宿主「自动减伤」后，优先对可达施法源施放「昏乱」，不可达或已有昏乱覆盖时按需切换团队「抗死」。
- 可选辅助治疗开关 `heal`（默认关闭）与滑块 `heal-threshold`（默认 `40%`，范围 `1–100%`）：开启后，在战斗中未处于魔元近战/收尾连击且满足站桩或连续/即刻咏唱条件时，对自身或可达队友中血量最低且低于阈值的目标施放「赤治疗」。
- 私有防误位移开关 `hold-displacement-moving`（默认开启，不入浮层）：开启且处于移动状态时，常规循环与起手锁住带强制位移的「短兵相接」与「移转」，而原地能力技「交剑」仍照常释放。
- 双模式预设：`preset.high_end`（开启倒计时开怪与自定义起手、开启移动防位移、关闭道中留爆发与自动赤治疗）与 `preset.dungeon`（关闭倒计时自定义起手、开启道中留爆发 `dungeon-save-burst` 与移动防位移），并在 4 人本残血收尾保留「鼓励」「魔元化」「荆棘环绕」「光芒四射」「促进」「即刻咏唱」与近战连击。
- 内置 `RedMageJobDefinition` 提供 `whiteMana`、`blackMana` 与 `manaStacks` 三个量谱字段与探针追踪，供时间轴条件与独立调试面板 `rdm.debug` 读取。

## 策略机制与时间轴感知

- **时间轴前瞻与团辅感知**：通过 `ICombatRoutinePackageHost` 接入 `ICombatTimeline`，使用 `AcrTimelineView` 按引用对比零分配刷新。遵守副本 `BurstWindows`；临近停手（`NextDowntimeInMs <= 10s`）不开启整轮爆发；临近终战（`FightRemainingMs <= 12s`）倾泻瞬发高威与未完连击。同步接入 `RaidBuffQuery.ActiveRemainingMs(..., excludePlayerSource: true)`，在队友高增伤团辅期间倾泻充能能力技，并在同队双赤魔场景避让队友「鼓励」。
- **前瞻移动瞬发与防卡顿**：`PickOgcd` 在 GCD 复唱期间通过 `forecast: true` 前瞻已有瞬发 GCD（连续咏唱、即刻、促进、显贵冲击、收尾连击、近战连击与进近战窗口），手持可用瞬发时不抢交「促进」「即刻咏唱」；站定施放「即刻咏唱」前前瞻确认下一发确需读条。近战与短程能力技统一经 `TargetQuery.CanReach` 校验原生可达性（P-11），设置读取统一走 `SettingQuery`（P-10）。
- **零分配热路径与安全门禁**：`RedMagePolicy`、`RedMageTargeting`、`RedMageMitigation` 与 `RedMageCommands` 热路径零堆分配；全包通过 `AEAS0001`、`AEAS0010`、`AEAS0011` 与 `CA2007` 编译期检查，中文文案与 `loc/zh-CN.json`、`loc/en.json` 完全对称。

## 模拟器无头基准快照（`seed=1`）

| Scenario | Mode | rPPS | SupportBuffShare | EmboldenCount | ExpiredProcs | Failed |
|---|---|---:|---:|---:|---:|---:|
| free-390 | reactive | `334.06` | `26.76%` | `4` | `0` | `0` |
| lindwurm | timeline | `347.94` | `29.53%` | `4` | `0` | `0` |
| m1s | timeline | `324.81` | `28.45%` | `5` | `0` | `0` |
| m2s | timeline | `281.23` | `17.32%` | `5` | `0` | `0` |
| m3s | timeline | `311.15` | `25.88%` | `5` | `0` | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.RedMageAI/AEAssist.ACR.RedMageAI.csproj -c Debug -p:Platform=x64
dotnet build acr/src/AEAssist.ACR.RedMageAI/AEAssist.ACR.RedMageAI.csproj -c Release -p:Platform=x64
```
