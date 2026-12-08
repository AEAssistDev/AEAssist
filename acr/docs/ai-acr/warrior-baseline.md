# 战士 PvE 循环

适用 1–100 级 PvE，按有效等级和游戏就绪状态选招。循环键 `AEAssist.ACR.WarriorAI::ai.war`，包与职业包位于 `Output/<配置>/ACR/WarriorAI/`（`WarriorAI.dll`、`WarriorAI.jobpack.dll`）。兽魂在时间轴 `jobGauge` 中使用 `beast` 字段。

## 输出与爆发逻辑

- **单体与 AoE**：单体优先暴风斩积兽魂，按 GCD 时长在战场风暴临期时切暴风碎（若原初的解放就绪且可续期则优先借其延长 10s）。自身周围 5 码内的可攻击敌人都计入命中，达到 3 个（小怪场景达到 2 个）时切超压斧 / 秘银暴风。首领战中同时覆盖首领和至少两个其他目标时优先使用范围兽魂技。其余情况按命中数和威力比较单体与范围兽魂技，群山隆起沿用威力比较。
- **兽魂与战嚎**：按下一段连击收益防兽魂溢出；解放前若战嚎将满充能则先泄一次兽魂。开场可先交满充能战嚎，原初的混沌留到战场风暴生效。
- **团辅对齐（`WarriorPartyBurst`）**：通过自身团辅与目标易伤/暴击易伤识别实际爆发窗，猛攻、战嚎与兽魂尽量打进窗内；对 Boss 或木桩且队伍含团辅职业时，可在双数分钟预计窗前最多留 15s 的混沌、蛮荒崩裂与尽毁（防溢出与触发临期优先）。猛攻与蛮荒崩裂仅在近战范围内自动使用，超出近战范围以飞斧过渡。

## 防御、拉怪与设置

- **自动减伤与守护**：宿主的「自动减伤」统一控制自身减伤（含死斗）、死刑减伤与 AoE 团减（优先覆盖施法者的雪仇，其次摆脱）；**自动开启盾姿（守护）由宿主统一管理**。
- **原初的勇猛**：开启「自动减伤」且 ≥ 76 级时，对 30 码内存活队员在死刑点名时提前施放，或常规战斗中优先自保后保护血量最低且 ≤ 50% 的队友（已有武猛/血气/直觉/死斗覆盖时跳过；与直觉/血气共用 25s 复唱）。
- **面板控件与热键（`WarriorSettings`）**：
  - `auto-pull`（自动拉怪并维持一仇，迷宫道中，默认关闭）：迷宫非 Boss/木桩/禁打目标阶段，超压斧/秘银暴风拉近处怪、飞斧拉远处怪、挑衅补离开 AoE 的漏怪（含队友被打但未入本地敌人列表的小怪），倒计时期间暂停。
  - `countdown-pull`（倒计时飞斧开怪，默认关闭）：在宿主预拉窗口最后 500ms 内对 Boss 或木桩提交飞斧。
  - `potion`（双数分钟爆发力量药，默认关闭）：取宿主力量药配置，在首轮或双数分钟原初解放期间使用。
  - 热键 `shirk-other-tank`（默认 `Ctrl+Alt+T`）：退避给另一名坦克。

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64 --filter FullyQualifiedName~WarriorCombatRunTests
```

动作、威力与状态核对国服客户端与官方 [战士职业指南](https://na.finalfantasyxiv.com/jobguide/warrior/)；循环优先级参考 The Balance 战士攻略。
