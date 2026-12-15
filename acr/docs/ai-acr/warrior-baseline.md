# 战士 PvE 循环

适用 1–100 级 PvE，按有效等级和游戏就绪状态选招。循环键 `AEAssist.ACR.WarriorAI::ai.war`，策略包位于 `Output/<配置>/ACR/WarriorAI/`（`WarriorAI.dll`）。兽魂在时间轴 `jobGauge` 中使用 `beast` 字段。

## 输出与爆发逻辑

- **单体与 AoE**：单体优先暴风斩积兽魂，按 GCD 时长在战场风暴临期（约 5 个 GCD 内）切暴风碎（若原初的解放就绪且剩余时长足以支撑完整爆发循环则延后由解放延长 10s；终战前无需续期时直接打暴风斩）。自身周围 5 码内的可攻击敌人都计入命中，达到 3 个（小怪场景达到 2 个）时切超压斧 / 秘银暴风。首领战中同时覆盖首领和至少两个其他目标时优先使用范围兽魂技。其余情况按命中数和威力比较单体与范围兽魂技，群山隆起沿用威力比较。
- **兽魂与战嚎**：按下一段连击收益防兽魂溢出；解放前或战嚎已满层且兽魂 > 50 时先泄一次兽魂。开场可先交满充能战嚎，原初的混沌留到战场风暴生效。
- **团辅与时间轴对齐（`WarriorPartyBurst` + `AcrTimelineView`）**：
  - 优先读取 `RaidBuffQuery.ActiveRemainingMs` 识别队友团辅与目标易伤；无显式状态时，若 `ICombatTimeline` 声明了爆发窗（`AcrTimelineView.CurrentAllowedBurstEndMs` / `NextAllowedBurstInMs`），优先对齐时间轴爆发窗（标准轴开窗前 5s 处短暂停留）；无时间轴且处于自身双数分钟原初解放窗口（`9s–25s`）时持续倾泻。
  - 猛攻在团辅外提前 2 个 GCD（`NearChargeCap(..., 2 * gcdMs)`）泄 1 层防满层溢出，团辅期全数倾泻；战嚎在团辅期与防溢出时释放。
  - 借助 `AcrTimelineView` 感知终战与停手窗口：终战前（`<= 3 * gcdMs`）倾泻猛攻、战嚎、混沌与兽魂并跳过无意义的暴风碎续期；常规停手前（`<= 2 * gcdMs`）仅抢救临期预备（崩裂/尽毁/怒震/混沌）与将溢出的猛攻充能，保留兽魂至停手后爆发。
  - 猛攻与蛮荒崩裂仅在近战范围内自动使用，超出近战范围以飞斧过渡。

## 防御、拉怪与设置

- **拉怪停稳与小怪互斥减伤链（`MotionStateTracker` + `TankMitigationPlanner`）**：`WarriorPackageEntry` 在 `OnEnter` 重置、`OnUpdate` 追踪移动/静止与失目标时长；开启「自动减伤」后，在四人本非 Boss 战中需停稳（连续静止 `>= 1000ms`）且自身周围 5 码内至少有 4 只血量各自 ≥ 40% 的小怪时，按「复仇/戮罪 → 铁壁 → 亲疏自行 → 战栗 → 雪仇」互斥轮转，任意减伤生效或 1500ms 回包窗口内不叠交，死斗无敌期间也不开小怪减伤；移动途中暂缓交大减。附近有小怪但达标数不足时，半血兜底也会保留铁壁，短减照常判断。进入 Boss 战或检测到存活的敌对 Boss 已进战时，沿用 Boss 减伤逻辑。
- **自动打断与标准命令（`InterruptQuery`）**：开启 `auto-interrupt`（默认开启）时，oGCD 窗口在好友/小怪减伤之后、仇恨与输出能力技之前扫描近战可及且准入的敌方读条，自动施放「插言」；同步暴露 `util.interrupt` 命名命令及 `CommandSpec`。
- **四人本残血留爆发（`DungeonTrashQuery`）**：开启 `dungeon-save-burst`（默认开启）时，四人本非 Boss 小怪进入残血收尾阶段（`IsDyingPack()`）自动保留「原初的解放 / 狂暴」以及非临近溢出充能的「战嚎」与「猛攻」（Boss、木桩与高难副本自动放行，零回归）。
- **移动防误突进**：私有开关 `hold-onslaught-moving`（默认开启）在角色移动期间暂缓自动「猛攻」及非临期「蛮荒崩裂」（临期或终战/停手窗口仍正常抢救）。
- **自动减伤与守护**：宿主的「自动减伤」统一控制自身血量兜底（含死斗、泰然自若、直觉/血气、战栗、铁壁、复仇/戮罪）、死刑减伤与 AoE 团减，并接入共通 `TankMitigationQuery` / `TankMitigationPlanner`：**自动开启盾姿（守护）由宿主统一管理**。
  - **死刑分层减伤**：重死刑或 Boss 读条先开长减（铁壁 / 复仇·戮罪 / 战栗，`IsPreparation`）并在 `<= 2.4s` 临近命中时补原初的血气/直觉；临近命中且尚无覆盖时先开短减并支持补长减，无减伤可用且血量 ≤ 55% 时以死斗兜底。
  - **团减与摆脱保护**：近身优先雪仇，远距或高威胁/多段分摊叠放摆脱；存在生效中的自身减伤（血气/直觉/复仇/戮罪/战栗）或检测到 Boss 定向死刑即将来袭时跳过摆脱以免误解除。
  - **血量自保与 Boss 读条感知**：常规血量兜底检测到 Boss 定向死刑读条且尚早于短窗时暂留血气/直觉（血量 ≤ 40% 仍立刻救急），并在 Boss 读条威胁期间保留铁壁/复仇给死刑窗口，同时以近期使用保护避免连续倾泻多个长减。
- **原初的勇猛**：开启「自动减伤」且 ≥ 76 级时，对 30 码内存活队员在死刑点名时提前施放（识别全坦克无敌、武猛与血气/直觉覆盖），或常规战斗中优先自保后保护血量最低且 ≤ 50% 的队友（与直觉/血气共用 25s 复唱）。
- **标准控制面命令（均附 `CommandSpec`）**：`ShirkOtherTank`、`mit.party.reprisal`、`mit.party.shake_it_off`、`mit.self.rampart`、`mit.self.vengeance`、`mit.self.bloodwhetting`、`mit.self.thrill`、`mit.self.holmgang`、`mit.ally.nascent_flash`、`util.anti_kb`、`util.interrupt`。
- **面板控件、私有设置、双预设与热键（`WarriorSettings`）**：
  - `auto-pull`（自动拉怪并维持一仇，迷宫道中，默认关闭；不受宿主「主动攻击」开关影响）：迷宫非 Boss/木桩/禁打目标阶段，超压斧/秘银暴风拉近处怪、飞斧拉远处怪、挑衅补离开 AoE 的漏怪（含队友被打但未入本地敌人列表的小怪），倒计时期间暂停。
  - `countdown-pull`（倒计时飞斧开怪，默认关闭）：在宿主预拉窗口最后 500ms 内对 Boss 或木桩提交飞斧。
  - `potion`（双数分钟爆发力量药，默认关闭）：取宿主力量药配置，在首轮或双数分钟原初解放期间使用。
  - `auto-interrupt`（自动打断可打断读条，默认开启，入 `controls` 浮层）。
  - `dungeon-save-burst`（四人本残血波次保留爆发，默认开启，入 `controls` 浮层）。
  - 私有开关（不入 `controls` 浮层）：`hold-onslaught-moving`（默认开启）。
  - 双预设：`preset.high_end`（`auto-pull=false, dungeon-save-burst=false, auto-interrupt=true, hold-onslaught-moving=true`）与 `preset.dungeon`（`auto-pull=true, dungeon-save-burst=true, auto-interrupt=true, potion=false`）。
  - 热键 `shirk-other-tank`（默认 `Ctrl+Alt+T`）：退避给另一名坦克（`hotkeys` 浮层仅此 1 项）。

## 多轴基准快照（`eval-acr --job war --seeds 1,2,3`）

| 指标 | 当前基线 |
|---|---:|
| Mean rPPS | `367.01` |
| Mean Contribution | `161685.0` |
| Support Window Share | `26.64%` |
| `IcInSuppPct` | `45.65%` |
| `OnslaughtInSuppPct` | `65.37%` |
| `RendWrathInSuppPct` | `46.53%` |
| `SurgeUptimePct` | `98.32%` |
| Failed Actions | `0` |

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.WarriorCombatRunTests -class AEAssist4.CombatRoutine.Tests.WarriorStrategyBenchmarkTests
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr --job war --acr-dir Output/Release/ACR --schedules-dir test/AEAssist4.Simulation/Schedules --seeds 1,2,3
```

动作、威力与状态核对国服客户端与官方 [战士职业指南](https://na.finalfantasyxiv.com/jobguide/warrior/)；循环优先级参考 The Balance 战士攻略。
