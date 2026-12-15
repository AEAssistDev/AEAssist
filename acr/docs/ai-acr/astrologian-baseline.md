# 占星术士 PvE 基线

适用 1–100 级 PvE，按国服 7.58 客户端数据与同步等级计算伤害、治疗与发卡收益。循环键 `AEAssist.ACR.AstrologianAI::ai.ast`，策略包位于 `Output/<配置>/ACR/AstrologianAI/`（`AstrologianAI.dll`）。

## 模块分工

| 职责 | 实现 |
|---|---|
| 包入口与时间轴 | `AstrologianPackageEntry` 实现 `ICombatRoutinePackageHost`，注册 7 个标准化减伤/防击退命令和 1 个手动引爆命令，均带 `CommandSpec`，注入 `ICombatTimeline` 并在 `OnEnter` / `OnUpdate` 零分配刷新 `AcrTimelineView` |
| 职业事实与模拟 | `AstrologianActionTable` 声明 1–100 级动作、升级链、射程、DoT 与状态；`AstrologianGaugeModel` 维护 `card1` / `card2` / `card3` / `crownCard` / `activeDraw`；`AstrologianSimulationHooks` 结算星极/灵极抽卡轮转、出卡 I/II/III、大小王冠卡、光速缩减咏唱与地星成熟威力；`AstrologianJobWorld` 声明占卜全队 +6% 增伤与太阳神之衡/战争神之枪增益 |
| 输出与发卡 | `AstrologianDamage` 以 `PriorityChain` + `readonly ref struct` 零分配求值：覆盖焚灼（主目标 + 双目标 + 移动续期 + 黑名单/停手/终战感知）、中重力（3+ 目标）、落陷凶星、占卜（开场 4.5s 对齐）+ 神谕、太阳神之衡/王冠之领主入占卜与团辅对齐、战争神之枪 1 分钟窗口发放、光速（爆发双插/移动/防溢出）与地星蓄力引爆 |
| 治疗与减伤 | `AstrologianHealing` 按血线、`HealerStatusQuery`（死而不僵优先抢救 / 行尸走肉暂缓单奶）、位置覆盖与减伤请求调度先天禀赋、天星交错、小宇宙、王冠之贵妇、天星冲日、天宫图、地星、命运之轮、擢升、太阳星座、中间学派与大宇宙；`Mitigation` 回调按分摊/连续分摊与落点时间调度团减 |
| 驱散与调试 | `AstrologianCleanse` 以康复优先驱散低血量可净化减益；`AstrologianSettings` 与 `AstrologianDebugPanel` 声明 `heal` / `esuna` / `divination_star` / `dungeon-save-burst` 开关、`preset.high_end` / `preset.dungeon` 双预设、热键与调试面板 |

- **决策优先级（`AstrologianPolicy`）**：`ChannelGuard`（命运之轮状态 848 引导期间 `StopLane` 全面停手）→ 死而不僵最高优先急救（`HasWalkingDead` 抢救，`HasLivingDead` 暂缓单奶）→ 紧急治疗 GCD → 康复驱散 → 常规治疗 GCD → 输出 GCD（`dot-primary` → `dot-secondary` → `gravity` → `filler` → `dot-movement`）→ 空闲 oGCD（`AllowIdleOgcd`）；oGCD lane 优先治疗/减伤能力技，空余插槽执行 `divination` → `lightspeed` → `oracle` → `play-offensive-card` → `lord-of-crowns` → `stellar-detonation` → `draw` → `earthly-star`。
- **标准化控制面命令**：`mit.party.collective_unconscious`、`mit.party.neutral_sect`、`mit.party.macrocosmos`、`mit.party.earthly_star`、`mit.ally.exaltation`、`mit.ally.celestial_intersection`、`util.anti_kb`（均附完整 `CommandSpec`）。
- **4 人本小怪经济（`DungeonTrashQuery` + `MotionStateTracker`）**：默认开启「道中留爆发」（`dungeon-save-burst`），4 人本非 Boss 小怪波次进入残血收尾（`IsDyingPack()`）时保留占卜、光速、地星与低余量焚灼（单目标 `<= 25%` 或群体平均 `<= 30%`）；高难、团本、Boss 与木桩自动放行。设置读取全量经 `SettingQuery.ReadBoolOrDefault` 安全回退（P-10），并配备 `preset.high_end` 与 `preset.dungeon` 双预设。
- **地星**：所有放置均以射程内当前敌人的脚下为落点，无有效目标时跳过。「占卜地星」（`divination_star`）默认关闭。关闭时，目标为小怪须等玩家经 `MotionStateTracker`（`IsSettled(frame, 1_000)`）与连续静止计时确认站稳（1.5 秒）后才可放置，再次移动则重新计时。小怪移动或切换目标不重置计时，首领、高难、木桩与占卜联动预放不受限制。普通模式下治疗和输出仅可在巨星阶段自动引爆，急救和终战也不例外。开启后仅在允许爆发时，争取在预计占卜前 10 秒预放，常规起手约倒数 5.5 秒，无倒计时则在战斗中尽早放置。预放失败不推迟占卜。绑定期间不主动引爆，地星在放置约 20 秒后自然爆炸。AI 热键「引爆地星」（`ast.detonate_star`，默认 Ctrl+Alt+5）可在小地星和巨星两个阶段主动引爆，倒计时及脱战时也可使用，场上没有地星时无动作。
- **时间轴字段**：占星量谱在 `jobGauge` 中使用 `card1`、`card2`、`card3`、`crownCard`（`0..8`）与 `activeDraw`（`0=Astral, 1=Umbral`）。

## 无头回归门禁（`AstrologianStrategyBenchmarkTests`）

| 场景 | 焚灼覆盖率 | rPPS 下限 | 占卜/神谕/红王冠对齐 | 失败动作 / 过期神谕 |
|---|---:|---:|---:|---:|
| `free` (390s, reactive) | `>= 98%` | `>= 165.0` | `>= 95%` | `0 / 0` |
| `lindwurm` (390s, timeline) | `>= 90%` | `>= 165.0` | 神谕 `>= 95%` | `0 / 0` |
| `m1s` (515.9s, timeline) | `>= 96%` | `>= 160.0` | 神谕 `>= 95%` | `0 / 0` |
| `m2s` (573.3s, timeline, 双目标) | `>= 90%` | `>= 170.0` | 正向 `PartyBuffDamage` | `0 / 0` |

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.AstrologianAI/AEAssist.ACR.AstrologianAI.csproj -c Debug -p:Platform=x64
```

技能 ID、状态与等级按国服 7.58 客户端数据核对。
