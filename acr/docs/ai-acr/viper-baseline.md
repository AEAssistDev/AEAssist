# 蝰蛇剑士（VPR，7.58 国服）PvE 循环

适用 1–100 级 PvE，按有效等级、游戏就绪状态与量谱状态选招。循环键 `AEAssist.ACR.ViperAI::ai.vpr`，策略包位于 `Output/<配置>/ACR/ViperAI/`（`ViperAI.dll`）。量谱在时间轴 `jobGauge` 中公开 `rattlingCoil`、`serpentOffering`、`anguineTribute`、`dreadCombo` 与 `serpentCombo` 五个字段。

## 技能与量谱建模（`AEAssist4.Jobs.Viper`）

- **状态与倍率**：
  - `猛袭`（3668，+10% 伤害倍率，40s）由 `猛袭利齿` / `猛袭利牙` / `猛袭盘蛇` / `猛袭盘蝰` 施加与续期。
  - `疾速`（3669，-15% GCD/咏唱/自动攻击间隔，40s）经 `JobWorldTiming` 生效，由 `疾速利齿` / `疾速利牙` / `疾速盘蛇` / `疾速盘蝰` 施加与续期。
- **动态连击与锐牙循环**：
  - 单体 1-2-3：`咬噬尖齿` / `穿裂尖齿`（消耗并交替赋予 `咬噬锐牙` 3672 / `穿裂锐牙` 3772，+100 威力）→ `猛袭利齿` / `疾速利齿` → `侧击獠齿` / `侧裂獠齿` / `背击獠齿` / `背裂獠齿`（按 `3645`–`3648` 四段锐牙循环 +100 威力、+10 `灵力值` 并触发 `蛇尾击`）。
  - 群体 1-2-3：`咬噬尖牙` / `穿裂尖牙` → `猛袭利牙` / `疾速利牙` → `乱击獠牙` / `乱裂獠牙`（`3649` / `3650` +40 威力、+10 `灵力值` 并触发 `蛇尾闪`）。
  - 双刃充能连击：`强碎灵蛇` / `强碎灵蝰`（共享 40s 2 层复唱组 15 并附带 GCD，+1 `飞蛇之魂`）→ `猛袭盘蛇` / `疾速盘蛇`（或 `猛袭盘蝰` / `疾速盘蝰`），每段优先双插 `双牙连击` + `双牙乱击`（或 `双牙连闪` + `双牙乱闪`）。
  - 祖灵爆发：`蛇灵气`（120s，+1 `飞蛇之魂` 与 `祖灵降临预备` 3671）与 `祖灵降临`（50 灵力值或预备状态）→ `祖灵之牙一式`–`四式` 交替穿插 `祖灵之蛇一式`–`四式`（100 级）→ `祖灵大蛇牙`（96 级）。
  - 远程资源：`飞蛇之尾`（消耗 1 层 `飞蛇之魂`，92 级起依次触发 `飞蛇连尾击` → `飞蛇乱尾击`）与 `飞蛇之牙` 保底衔接。

## 输出与爆发策略（`AEAssist.ACR.ViperAI`）

- **追击与 GCD 排队**：战斗中仅在 GCD 仍在转动且宿主允许插入能力技时，才为双牙、蛇尾和祖灵传承追击让路。插槽不足或 GCD 已转好时，即使追击仍显示可用，也继续选择下一发战技。
- **单/群与近战边缘（5 码）兜底**：自身周围 5 码内存在 ≥ 3 个可攻击目标时切换 AoE 循环；当目标超出 3 码近战但仍处于 5 码范围内（如双目标走位分散阶段）时，自动切 5 码 `咬噬/穿裂尖牙` 与 `强碎灵蝰` 维持 `猛袭`、`疾速` 与灵力获取，完全脱离 5 码后使用 `飞蛇之尾` / `飞蛇之牙`。
- **团辅与时间轴对齐（`ViperPartyBurst` + `AcrTimelineView`）**：
  - 优先读取 `RaidBuffQuery.ActiveRemainingMs` 识别队友团辅与目标易伤；存在 `ICombatTimeline` 爆发窗时对齐开窗与停手窗口；无时间轴时在 `5s–25s` 的 120s 团辅周期内倾泻 `蛇灵气`、双 `祖灵降临`、`强碎灵蛇` 与 `飞蛇之尾`。
  - 存在团辅队友或时间轴爆发窗时，窗口外仅在防溢出（灵力 `>= 80`、充能/层数将满或 `蛇灵气` 冷却 `> 35s` 且灵力 `>= 60`）时消耗资源，以在两分钟团辅中打出完整双祖灵爆发。
  - 停手前与终战前（`<= 10s`）按 `AcrTimelineView` 优先泄掉 `祖灵降临`、`飞蛇之尾` 与 `强碎灵蛇`。

## 控制面命令、减伤与 UI

- **标准化命名命令（含 `CommandSpec`）**：
  - `mit.party.feint`：对 10 码内当前目标施放 `牵制`（7549）。
  - `util.true_north`：施放 `真北`（7546）。
  - `util.anti_kb`：施放 `亲疏自行`（7548）。
- **自动减伤**：`ViperMitigation` 响应宿主团伤请求，在未覆盖且目标位于 10 码内时自动施放 `牵制`；低血量且开启自动减伤时自动使用 `浴血`。
- **设置与调试面板（`ViperSettings` / `ViperDebugPanel`）**：提供 `countdown-pull`（默认关闭；开启后，倒计时最后 0.5 秒内仅对射程内的首领或木桩使用 `飞蛇之牙`，无倒计时时只有宿主「主动攻击」开启才会开怪）、`potion`（双数分钟灵巧爆发药）、`Ctrl+Alt+N` 真北热键，以及独立调试面板 `vpr.debug`（灵力值/飞蛇之魂进度条、猛袭/疾速、祖灵降临/蛇灵气与决策轨迹）。

## 离线基准快照（`ViperStrategyBenchmarkTests`, seed=1）

| 场景 | rPPS | Support Window Share | `ReawakenInSupp` | `猛袭` 覆盖率 | `疾速` 覆盖率 | Failed Actions |
|---|---:|---:|---:|---:|---:|---:|
| `free` (390s reactive) | `471.31` | `26.94%` | `46.67%` | `99.74%` | `100.00%` | `0` |
| `lindwurm` (390s timeline) | `478.57` | `30.28%` | `58.18%` | `100.00%` | `100.00%` | `0` |
| `m1s` (515.9s timeline) | `480.59` | `26.37%` | `46.43%` | `99.70%` | `98.99%` | `0` |
| `m2s` (573.3s 2-target) | `236.93` | `10.73%` | `0.00%` | `80.84%` | `87.67%` | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.ViperAI/AEAssist.ACR.ViperAI.csproj -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.ViperCombatRunTests -class AEAssist4.CombatRoutine.Tests.ViperStrategyBenchmarkTests
```
