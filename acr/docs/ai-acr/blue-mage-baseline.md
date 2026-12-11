# 青魔法师（7.58 国服 Lv 1–80 设限职业）PvE ACR

`BlueMageAI` 的旋转标识为 `AEAssist.ACR.BlueMageAI::ai.blu`，覆盖设限职业青魔法师 1–80 级 PvE 循环。将 `Output/<配置>/ACR/BlueMageAI/` 整个目录（含 `BlueMageAI.dll`、`BlueMageAI.jobpack.dll`、`AEAssist4.ACR.Common.dll` 与时间轴 API 文档）交给 AEAssist4，宿主扫描后按职业装载。

> **青魔无量谱约束**：游戏侧青魔法师没有职业量谱槽位（`JobGaugePayload.HasSlotForKind` 对 `JobGaugeKind.BlueMage` 恒为 `false`）。`BlueMageJobClient.TryReadGauge` 恒返回 `false`，`BlueMageGaugeModel.GetPayload()` 恒返回 `default`，帧内 `frame.JobGauge` 为 `null` 且不影响常规帧发布与决策。

## 动态 24 格青魔书兼容

青魔法师可从 125 个青魔法中自由挑选最多 24 个激活技能进入「有效技能」栏位。`BlueMagePolicy` 在每一条选招、前瞻与连携前均通过 `FrameQuery.Action` 校验 `Availability.Available && IsUnlocked == true && IsUsable == true`：

- 未放入 24 格有效栏位的技能（`IsUnlocked == false` 或 `Availability.Unavailable`）会被自动跳过，零误报、零卡顿；
- 依赖前置增伤的连携（如 `口笛` / `哔哩哔哩` → `渔叉三段`，`怒发冲冠` → `魔法吐息` / `必灭之炎` / `苦闷之歌`）会先确认对应高收益技能已装载且即将就绪，再开启前置增益。

## 策略机制与时间轴感知

- **月之笛爆发窗口（15s 狂战士化 + 15s 副作用）**：开关 `moon_flute`（默认开启）且 `!frame.BurstDisabled` 时，在 `月下彼岸花`、`咕噜咕噜`、`终有一死`、`鬼宿脚` 等 120 秒大爆发齐备且距离停手 > 15 秒 / 终战 > 18 秒时开启 `月之笛`（+50% 伤害）。窗内优先倾泻 `破防`/`惊奇光`、`口笛+哔哩哔哩+渔叉三段`、`马特拉魔术`（8 段）、`断罪飞翔` / `加强信音`、`斗灵弹`、`月下彼岸花`、`咕噜咕噜`、`终有一死`、`轰雷`、`冰雪乱舞`、`正义飞踢`/`类星体`、`地火喷发`、`穿甲散弹` 4 连，并以 `鬼宿脚` 收尾进入 15 秒副作用窗。
- **怒发冲冠快照 DoT 与黑名单**：在 `月之笛` 外优先使用 `怒发冲冠`（+50%）快照 `魔法吐息`（120p/60s）与 `必灭之炎`（40p/永久）；`苦闷之歌`（50p/30s）仅在未触发 `月下彼岸花`（75p/60s 出血）覆写风险时补挂；遵守 `AcrTimelineView.IsDotBlacklisted`、停手窗（`NextDowntimeInMs`）与终战止损（`FightRemainingMs`）。
- **群体与控制连携**：3+ 目标且开启群攻时，若附近存在 `冻结` 状态非木桩敌人且 `超振动` 就绪，立即打出群体即死；常规群怪循环按 `寒冰咆哮` → `水力吸引` → `冰焰` → `哔哩哔哩` 填充，并通过 `BlueMageTargeting` 评估圆形、扇形与直线矩形期望总威力选点。
- **治疗、驱散与统一减伤控制面**：支持 `heal` 与 `cleanse` 开关，按 `以太复制：治疗`、血线与人数调度 `天使的点心`、`白风`、`绒绒治疗`、`哥布防御`、`蜕皮` 驱散及 `即刻咏唱` + `天使低语` 复活。注册 5 项标准命令（均附 `CommandSpec`）：`mit.party.addle`（昏乱）、`mit.party.gobskin`（哥布防御）、`mit.self.diamondback`（超硬化）、`util.cleanse.exuviation`（蜕皮）、`util.anti_kb`（沉稳咏唱），并接入 `BlueMageMitigation` 自动减伤回调。
- **独立调试面板**：`BlueMageDebugPanel` 继承 `PriorityDebugPanelBase`，实时展示 `月之笛`（狂战士化剩余/副作用状态）、`月下彼岸花` 冷却、`穿甲散弹` 充能、`断罪飞翔` 层数、MP 进度条与最近 24 条决策轨迹。

## 验证命令

```powershell
dotnet build acr/src/AEAssist4.JobPack.BlueMage/AEAssist4.JobPack.BlueMage.csproj -c Debug -p:Platform=x64
dotnet build acr/src/AEAssist.ACR.BlueMageAI/AEAssist.ACR.BlueMageAI.csproj -c Debug -p:Platform=x64
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr-dir Output/Debug/ACR/BlueMageAI --job blu
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.BlueMageCombatRunTests -class AEAssist4.CombatRoutine.Tests.BlueMageStrategyBenchmarkTests
```
