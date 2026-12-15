# 忍者 PvE 循环（7.58 国服）

适用 1–100 级国服 PvE，按有效等级和游戏就绪状态选招。循环键 `AEAssist.ACR.NinjaAI::ai.nin`，策略包位于 `Output/<配置>/ACR/NinjaAI/`（`NinjaAI.dll`）。忍气与风缠在时间轴 `jobGauge` 中分别使用 `ninki`（0–100）与 `kazematoi`（0–5）字段。

## 输出与爆发逻辑

- **单体与 AoE**：单体遵循「双刃旋 → 绝风 → 旋风刃 / 强甲破点突」，风缠在 ≤ 2 层（且非爆发窗口内）或 0 层时通过强甲破点突补 2 层（上限 5 层），其余时间打旋风刃消耗 1 层风缠获得 +100 威力。自身周围 5 码内可攻击目标 ≥ 3（或非首领/木桩小怪 ≥ 2）时切「血雨飞花 → 八卦无刃杀」。
- **结印与忍术（`Ten` / `Chi` / `Jin` → `Ninjutsu`）**：
  - 60 秒百雷铳/攻其不备就绪前 14 秒内提前结成「水遁之术」（天→地→人）挂上忍隐，供百雷铳立即触发；4 人本小怪残血收尾（开启 `dungeon-save-burst`）时跳过水遁改打火遁/雷遁收尾。
  - 「生杀予夺」期间无视结印充能消费：单体结成「冰晶乱流之术」（天→人），≥ 2 目标（目标中心 5 码圆）结成「劫火灭却之术」（地→天）。
  - 常规窗口优先防结印满层溢出与爆发期内打「雷遁之术」（触发月影雷兽爪/牙），多目标按自身中心圆（`Doton`，4 人本小怪经 `MotionStateTracker` 停稳 ≥ 1.5s 且怪群非临死 `!pack.IsDyingPack()`）或目标中心圆（`Katon`）动态切换。
- **天地人、分身与秘技忍气消费**：
  - 120 秒爆发轴对齐「介毒之术」（+5% 团队易伤、+40 忍气、赋予「秘技预备」）与「百雷铳」（+10% 个人增伤），接生杀予夺（冰晶乱流）→ 天地人（风魔手里剑 → 雷遁 → 水遁/土遁，四人本小怪停稳 ≥ 1.5s 且非临死方落土遁）→ 天理人道 → 命水（将忍隐转化为 +50 忍气与命水增伤）→ 是生灭法 / 六道轮回 → 梦幻三段 → 分身之术 → 残影镰鼬与月影雷兽牙。
  - 结印状态或天地人状态下严格禁止穿插能力技、减伤与手动命令，杜绝打断忍术或变兔子。
  - 忍气 ≥ 85、或 62 级起夺取/介毒之术即将就绪且忍气 > 60 时提前抢泄六道/虾蟆防 100 忍气溢出；多目标（通灵之术·大虾蟆 / 通灵之术·虾蟆仙）与单体（六道轮回 / 是生灭法）按目标中心 6 码命中数与命水加成动态择优。
  - 4 人本小怪开启 `dungeon-save-burst` 时，按怪群健康度与残血收尾门控（`DungeonTrashQuery`）保留介毒之术/夺取、天地人、命水、分身之术、百雷铳、生杀予夺与梦幻三段（高难/Boss/木桩自动放行）。
- **团辅与时间轴对齐（`NinjaPartyBurst` + `AcrTimelineView`）**：
  - 优先读取 `RaidBuffQuery.ActiveRemainingMs` 与 `AcrTimelineView` 的爆发窗/停手/终战信息：开场或团辅即将到来时短暂对齐介毒之术、百雷铳、生杀予夺与天地人；停手或终战前倾泻结印、月影雷兽、残影镰鼬与忍气资源。

## 防御、命令与设置

- **自动减伤与个人自保（`NinjaMitigation`）**：响应宿主识别的团队伤害时优先对 10 码内施法者施放「牵制」，否则开启「残影」；开启宿主「自动减伤」后低血量自动穿插「残影」（≤ 65%）和「浴血」（≤ 55% 且在近战范围内）。
- **标准化控制面命令（带 `CommandSpec`）**：
  - `mit.party.feint`（牵制）
  - `mit.self.shade_shift`（残影）
  - `util.true_north`（真北）
  - `util.anti_kb`（亲疏自行）
- **面板控件、预设与热键（`NinjaSettings`）**：
  - `countdown-pull`（默认开启，仅首领或木桩）：倒计时最后 3.5 秒内开始结印，最后 1.3 秒内释放水遁。取消倒计时且双方均未进战时，即使已结印也不再续印或释放水遁。
  - `auto-hide`（默认开启）：脱战非倒计时且结印充能 < 2 层时以 `AllowIdleOgcd` 施放隐遁刷满忍术。
  - `potion`（双数分钟爆发使用巧力药，默认关闭）
  - `auto-true-north`（自动真北身位补偿，默认开启）
  - `dungeon-save-burst`（副本道中保留爆发，默认开启）
  - **双预设隔离**：`preset.high_end`（关闭 `dungeon-save-burst`，开启 `countdown-pull`/`auto-hide`/`auto-true-north`）与 `preset.dungeon`（开启 `dungeon-save-burst`/`auto-hide`/`auto-true-north`，关闭 `potion`）；全部设置经 `SettingQuery` 安全读取（P-10），射程与可达性经 `TargetQuery.CanReach` 校验（P-11）。

## 多轴基准快照（`NinjaStrategyBenchmarkTests`）

| 场景 | rPPS | 团辅窗占比 | 百雷铳团辅对齐 | 天理人道团辅对齐 | 失败动作 |
|---|---:|---:|---:|---:|---:|
| `free`（390s reactive） | 待实测回填 | — | — | — | `0` |
| `lindwurm`（390s timeline） | 待实测回填 | — | — | — | `0` |
| `m1s`（515.9s timeline） | 待实测回填 | — | — | — | `0` |
| `m2s`（573.3s timeline） | 待实测回填 | — | — | — | `0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.NinjaAI/AEAssist.ACR.NinjaAI.csproj -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.NinjaCombatRunTests -class AEAssist4.CombatRoutine.Tests.NinjaStrategyBenchmarkTests
```

动作、威力与状态核对国服 7.58 客户端数据与官方 [忍者职业指南](https://na.finalfantasyxiv.com/jobguide/ninja/)；循环优先级参考 The Balance 7.x 忍者攻略。
