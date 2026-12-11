# 龙骑士 PvE ACR（国服 7.58）

适用 1–100 级 PvE，按有效等级与游戏实时就绪状态选招。循环键 `AEAssist.ACR.DragoonAI::ai.drg`，包与职业包位于 `Output/<配置>/ACR/DragoonAI/`（`DragoonAI.dll`、`DragoonAI.jobpack.dll`）。量谱在时间轴 `jobGauge` 中暴露 `eyeCount`、`firstmindsFocus`、`lifeActive` 与 `lifeRemainingMs` 四个字段。

## 输出与爆发逻辑

- **单体五段双循环与群体直线**：
  - 单体根据 `龙枪`（30s，+10% 增伤）与 `樱花怒放/樱花缭乱` DoT（24s）剩余时长自动交替执行两套 5 段连击：`精准刺/龙眼雷电 → 螺旋击 → 樱花缭乱 → 龙尾大回旋 → 云蒸龙变` 与 `龙眼雷电 → 前冲刺 → 苍穹刺 → 龙牙龙爪 → 云蒸龙变`。`云蒸龙变` 赋予 `龙眼` 预备状态并将下次 `精准刺` 替换为 `龙眼雷电`（每发提供 1 层 `天龙眼`）。
  - 群体在开启群攻且 10×4 米直线命中至少 3 个目标时切换 `死天枪/龙眼苍穹 → 音速刺 → 山境酷刑`。远离 3 米近战范围时，若主目标在 10 米内且 `龙枪` 临期（≤ 5s），以 `死天枪/龙眼苍穹 → 音速刺` 续期 `龙枪`，否则以 `贯穿尖` 过渡。
- **爆发窗口与能力技对齐**：
  - 起手在 `开膛枪/螺旋击` 施加 `龙枪` 后开启 `猛枪`（60s，+10% 增伤）与 `战斗连祷`（120s，全队 +10% 暴击率），并在 `猛枪` 内释放 `武神枪`（60s）激活 `苍天龙血`（20s，+15% 自身伤害）与 `死者之岸预备`。
  - `苍天龙血` 期间依优先级倾泻 `渡星冲`（100 级，由 `坠星冲` 触发）、`死者之岸`、`坠星冲`；`龙炎冲` 对齐 `战斗连祷/猛枪` 并追击 `龙炎升`；`高跳/跳跃` 保持 30s 冷却并在爆发前短暂对齐，随后消耗 `幻象冲预备` 打出 `幻象冲`。
  - `天龙点睛` 在 `天龙眼 = 2` 时于爆发期、临近终战/停手或下一发 `龙眼雷电/龙眼苍穹` 即将溢出前消耗。
  - `龙剑`（88 级起 2 层充能）优先覆盖 `苍穹刺`、`云蒸龙变` 与 `山境酷刑`，接近满层溢出或终战前放宽至其余连击终结技。
- **时间轴与团辅感知（`AcrTimelineView` + `RaidBuffQuery`）**：
  - 通过 `ICombatRoutinePackageHost` 接入 `ICombatTimeline`，以 `AcrTimelineView` 零分配感知 `BurstWindows`（2 分钟爆发窗前 35s 内顺延 `战斗连祷`、前 30s 内顺延 `猛枪/武神枪`）、不可选中停手窗（停手前 ≤ 10s 不开长爆发、≤ 4.5s 抢救临期预备）、`DotBlacklist` 与终战止损（< 12s 跳过 DoT 挂毒并倾泻资源）。
- **AOE 选敌（`DragoonTargeting`）**：
  - 启用宿主目标选择器且场上存在多目标时，按 `10×4` / `15×4` 米直线矩形与 `5` 米圆形溅射（计入副目标衰减）选择总威力最高的范围目标；仅 2 目标时保留单体 GCD 连击，仅对直线/圆形范围能力技独立选点。

## 减伤、控制面与设置

- **自动减伤与标准化命令（`DragoonMitigation` / `DragoonCommands`）**：
  - 响应宿主团伤请求，对 10 米内施法者施放 `牵制`（`mit.party.feint`），施放前检查目标是否已被其他 `牵制` 覆盖至伤害落地。
  - 注册带 `CommandSpec` 的标准化命名命令：`mit.party.feint`（牵制）、`util.true_north`（真北）、`util.anti_kb`（亲疏自行）。
- **面板控件与调试面板（`DragoonSettings` / `DragoonDebugPanel`）**：
  - `countdown-pull`（默认启用）：倒计时最后 0.5 秒内自动对首领或木桩使用 `精准刺` / `贯穿尖` 开怪。
  - `potion`（默认关闭）：双数分钟 `战斗连祷` 爆发窗口内使用宿主配置的力量爆发药。
  - 独立调试面板 `drg.debug` 展示 `天龙眼`、`苍天龙血`、`龙枪`、`猛枪`、`战斗连祷`、`武神枪`、五项预备状态与最近 24 条决策轨迹。

## 多场景基准快照（`DragoonStrategyBenchmarkTests`，seed=1）

| Scenario | Mode | rPPS | Support Share | PartyBuffDamage | PowerSurge Uptime | ExpiredProcs | Failed |
|---|---|---:|---:|---:|---:|---:|---:|
| `free` (390s) | reactive | `451.46` | `33.15%` | `5967.4` | `100.00%` | `0` | `0` |
| `lindwurm` (390s) | timeline | `456.40` | `34.03%` | `5967.4` | `100.00%` | `0` | `0` |
| `m1s` (515.9s) | timeline | `446.15` | `32.03%` | `7421.9` | `100.00%` | `0` | `0` |
| `m2s` (573.3s) | timeline | `267.26` | `24.34%` | `5967.4` | `82.05%` | `0` | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist4.JobPack.Dragoon/AEAssist4.JobPack.Dragoon.csproj -c Debug -p:Platform=x64
dotnet build acr/src/AEAssist.ACR.DragoonAI/AEAssist.ACR.DragoonAI.csproj -c Debug -p:Platform=x64
```

动作、威力与状态核对国服 7.58 数据与官方 [龙骑士职业指南](https://na.finalfantasyxiv.com/jobguide/dragoon/)。
