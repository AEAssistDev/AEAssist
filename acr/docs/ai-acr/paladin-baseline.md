# 骑士 PvE 循环

适用 1–100 级 PvE，按有效等级、7.58 国服动作表与游戏就绪状态选招。循环键 `AEAssist.ACR.PaladinAI::ai.pld`，策略包位于 `Output/<配置>/ACR/PaladinAI/`（`PaladinAI.dll`）。忠义值在时间轴 `jobGauge` 中使用 `oath` 字段（槽位 0，值域 `0..100`）。

## 输出与爆发逻辑

- **单体与 AoE**：单体沿「先锋剑 → 暴乱剑 → 王权剑（60 级前战女神之怒）」积攒资源，76 级起王权剑连击付与「神圣魔法效果提高」与「赎罪剑预备」，依次衔接「赎罪剑 → 祈告剑 → 葬送剑」与瞬发「圣灵」（4 级后连击、赎罪三段与偿赎剑持续恢复魔力）。自身 5 码内达 3 个可攻击目标（76 级前或非首领小怪达 2 个）切「全蚀斩 → 日珥斩」，并在多目标时按命中数对比「圣环」与「圣灵」威力。
- **战逃反应与绝对统治爆发窗（60s / 120s）**：
  - 起手在第二拍暴乱剑后开启「战逃反应」（+25% 伤害，20s），随后立即衔接「绝对统治 / 安魂祈祷」（60s 复唱，4 层安魂与悔罪预备）。
  - 90–100 级爆发期内按「悔罪 → 信念之剑 → 真理之剑 → 英勇之剑」倾泻 4 层安魂，100 级解锁并立刻插入「荣耀之剑」（1000 威力能力技）；54 级以上优先将「沥血剑」（700 威力）打进战逃反应。
  - 神圣魔法效果提高与安魂祈祷并存时，优先适用并消耗神圣魔法效果提高而不扣减安魂层数；进入下一轮战逃反应前若不覆盖王权剑/日珥斩预备，优先保留高威力「葬送剑」与「神圣魔法效果提高」进爆发。
- **能力技与时间轴对齐（`PaladinPartyBurst` + `AcrTimelineView`）**：
  - 「偿赎剑 / 深奥之灵」与「厄运流转」在战逃临近（`<= gcdMs`）时短暂等待以落入 25% 增伤窗；「调停」（2 层充能）在战逃反应或团辅窗内倾泻，其余时间保留充能并在临近溢出（`2 * gcdMs`）或停手前泄出一层防停转。
  - 借助 `AcrTimelineView` 感知终战（`<= 3 * gcdMs`）与停手窗口（`<= 2 * gcdMs`），停手前避免白开战逃/绝对统治并抢救临期预备技能。
- 移动中且无法贴身时，远程回退使用「投盾」而非读条的「圣灵」；宿主通用主动攻击兜底在移动中同样跳过有咏唱时间的动作，不会选到会被打断的起手。

## 防御、拉怪与设置

- 开启「自动减伤」后，战斗中自身周围 5 码内至少有 4 只血量各自 ≥ 40% 的小怪时优先开铁壁，铁壁冷却时用雪仇，两者等对方效果结束再补。按小怪碰撞体判定，无需选中目标或等待读条。附近有小怪但达标数不足时，半血兜底也会保留铁壁，短减照常判断。进入 Boss 战或检测到存活的敌对 Boss 已进战时，沿用原有减伤逻辑。
- **自动减伤与钢铁信念**：接入统一 `TankMitigationQuery` / `TankMitigationPlanner` Boss 读条感知分层减伤。宿主的「自动减伤」统一控制自身常规自保（神圣领域、圣盾阵/盾阵、壁垒、极致防御/预警、铁壁；常规兜底在 Boss 死刑读条较早时暂留圣盾阵与长减，无 Boss 威胁且忠义 ≥ 95 时自动泄圣盾阵防溢出）、死刑分层减伤（Boss/高伤死刑提前开铁壁/极致防御/壁垒并设 `IsPreparation`，临近命中再叠加圣盾阵）与 AoE 团减（近身优先雪仇，高威胁或多段分摊再叠圣光幕帘）；**自动开启盾姿（钢铁信念）由宿主统一管理**。
- **干预与保护**：开启「自动减伤」且 ≥ 62 级时，对 30 码内存活队友在死刑点名时（经统一坦克无敌覆盖与干预/保护状态检查确认未受保护后）提前施放「干预」，或常规战斗中优先自保后保护血量最低且 ≤ 50% 的队友；同时暴露 `mit.ally.intervention` 与 `mit.ally.cover` 标准命令。
- **标准控制面命令（均附 `CommandSpec`）**：`ShirkOtherTank`、`mit.party.reprisal`、`mit.party.divine_veil`、`mit.party.passage_of_arms`、`mit.self.rampart`、`mit.self.sentinel`、`mit.self.sheltron`、`mit.self.bulwark`、`mit.self.hallowed_ground`、`mit.ally.intervention`、`mit.ally.cover`、`util.anti_kb`。
- **面板控件与热键（`PaladinSettings`）**：
  - `auto-pull`（自动拉怪并维持一仇，迷宫道中，默认关闭；不受宿主「主动攻击」开关影响）：迷宫非 Boss/木桩/禁打目标阶段，全蚀斩/日珥斩拉近处怪、投盾拉远处怪、挑衅补漏怪。
  - `countdown-pull`（倒计时远程开怪，默认关闭）：在宿主预拉窗口内对 Boss 或木桩预读圣灵（≤ 1500ms）或低等级投盾（≤ 500ms）。
  - `potion`（双数分钟爆发力量药，默认关闭）：在首轮或双数分钟战逃反应期间自动饮用力量药。
  - 热键 `shirk-other-tank`（默认 `Ctrl+Alt+T`）：退避给另一名坦克。

## 离线基准快照（`free` 390s 无头模拟，seed=1）

| 指标 | 当前实测 |
|---|---:|
| `rPPS` | `393.96` |
| Support Window Share | `29.61%` |
| `BladesInSupp` | `20/35` |
| `InterveneInSupp` | `8/14` (`57.1%`) |
| Failed Actions | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.PaladinAI/AEAssist.ACR.PaladinAI.csproj -c Debug -p:Platform=x64
```

接入解决方案后可执行：

```powershell
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.PaladinCombatRunTests -class AEAssist4.CombatRoutine.Tests.PaladinStrategyBenchmarkTests
```

动作、威力与状态核对国服 7.58 客户端数据与官方骑士技能体系。
