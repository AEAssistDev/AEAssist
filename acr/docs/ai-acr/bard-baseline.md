# 吟游诗人 PvE 基线

适用 100 级 PvE。循环键 `AEAssist.ACR.BardAI::ai.bard`，包与职业包位于 `Output/<配置>/ACR/BardAI/`（`BardAI.dll`、`BardAI.jobpack.dll`），职业事实集中在 `BardJobFacts`。采用基于 `PriorityChain` 与 `readonly ref struct BardContext` 的零堆分配纯优先级架构。

## 倒计时起手与开窗

- 倒计时期间（`PrePullOpenMs > 0`）由 `PrePullGuard` 拦截一切战歌、爆发与伤害能力技；仅在临近开怪最后 800ms 窗口内提交带 `PrePull` 标志的首发战技（优先 `狂风蚀箭`，禁用 DoT 或目标在黑名单时退回 `爆发射击`）。
- 进战后依据时间轴 `BurstWindows`（存在时严格服从 `Allowed`/`Forbidden`）或设置项 `burst_start_gcd`（默认 3G100）按顺序交出 `猛者强击 → 战斗之声 → 光明神的最终乐章 → 纷乱箭`，并在双团辅落地后按 2000ms 防重交护栏使用爆发药。

## 核心纯优先级循环

### GCD 优先级链（`BardGcdRules`）

1. **倒计时预拉守卫**：防止提前拉怪，尾窗提交 `PrePull` 首发射击。
2. **紧急 DoT 安全续期**：双 DoT 在身且即将掉线（`<= max(iron_jaws_safety, 3s)`）、猛者最后 3 秒对齐高倍率快照（剩余 ≤ 25s）或军神期间临期时，优先用 `伶牙俐齿` 强制续期。
3. **高威力爆发终结技**：`光明神的返场余音`、`爆裂箭`、`共鸣箭` 优先在爆发窗内或临期（≤ 5s）时立即兑现。
4. **绝峰箭**：灵魂之声满 100 防溢出，或 ≥ 80 且猛者剩余 < 8s 时施放；若猛者剩余 ≥ 8s（未满 100）或猛者将在 12s 内就绪则暂缓，确保 `爆裂箭` 落入猛者窗。
5. **纷乱箭强化**：持有纷乱箭时，≥ 3 目标优先 `影噬箭`，否则打三段 `辉煌箭`。
6. **双目标 DoT 维护**：`狂风蚀箭 → 烈毒咬箭 → 伶牙俐齿`（≤ 4.5s 刷新），目标数 ≤ 2 时额外维护第二焦点目标 DoT；跳过快死目标（非 Boss 血量 ≤ 5% 或剩余寿命 < 12s）、时间轴停手前及 `DotBlacklist` 目标。
7. **AoE 与填充**：≥ 2 目标用 `影噬箭`（5y 圆）与 `百首龙牙箭`（12y 扇形），单体消费 `鹰眼` 触发 `辉煌箭`，保底填充 `爆发射击`。

### oGCD 优先级链（`BardOgcdRules`）

1. **防御与职能请求**：响应时间轴或命令下发的 `行吟`、`大地神的抒情恋歌`、`光阴神的礼赞凯歌`、`亲疏自行`（3s 窗口）。
2. **爆发药**：双团辅剩余 ≥ 10s 时自动饮用，内置 2000ms 防重交。
3. **切歌前完美音调泄栈**：放浪神临近切歌/到期（≤ 3s 或切点前 800ms）或 Boss 即将不可选中时，≥ 1 层诗心先打 `完美音调` 再切歌。
4. **战歌硬 120s 循环**：`放浪神的小步舞曲（43s）→ 贤者的叙事谣（43s）→ 军神的赞美歌（34s）`，无歌立即起唱，首选歌在 CD 且当前歌即将断档时自动回退其余可用战歌，保持零断歌。
5. **爆发窗头对齐**：`猛者强击 → 战斗之声 → 光明神的最终乐章 → 纷乱箭`，受框架爆发开关、限时抑制、时间轴 `BurstWindows` 与死亡恢复爆发锁约束。
6. **完美音调**：放浪神下满 3 层诗心立即泄出。
7. **九天连箭**：战歌激活期间卡 CD 使用。
8. **侧风诱导箭**：卡 CD 使用（临近 5s 内即将开猛者时短暂等待对齐）。
9. **碎心箭 / 死亡箭雨**：≥ 2 目标（5y 圆）切换 `死亡箭雨`；满层防溢出、爆发期内倾泻、远离爆发窗卡 CD 消费。

## 设置、控制、三大浮窗与时间轴联动

- **三大独立浮窗（`BardAiSettings` + `AcrStandardUiBuilder`）**：
  - **Popup 1（`hotkeys` 图标热键栏）**：5 个单技能热键（`mit.party.troubadour` 行吟、`util.anti_kb` 亲疏自行、`mit.party.natures_minne` 大地神、`util.cleanse.wardens_paean` 光阴神、`bard.potion` 手动爆发药）与 3 个复合宏热键（`bard.emergency_ceasefire` 紧急停火、`bard.cut_song` 强切下首歌、`bard.restore_defaults` 恢复默认控制）；并保留 `ai.burst.*` / `ai.dot.*` 兼容键盘热键。
  - **Popup 2（`controls` 无圆点胶囊开关栏）**：除框架开关外，提供 4 个带短标签开关——`dot`（`DoT`）、`auto_potion`（`爆发药`）、`auto_mitigation`（`自动减伤`）、`hold_apex`（`留绝峰`）。
  - **Popup 3（ACR 总览 + `BardDebugPanel`）**：含结构化更新日志 `Changelog`、分段设置（`opener`、`burst_start_gcd`、`ban`、`lock_seconds`、`iron_jaws_safety`，`BurstShot` 不可禁用）以及可内嵌/弹出独立浮窗的 `BardDebugPanel`（战歌进度条、爆发状态/CD、灵魂之声/诗心/尾音、主副目标 DoT 计时、近期优先级轨迹与采集开关）。
- **时间轴联动与参数化命令（`BardTimelineState` / `BardAiCommands`）**：每帧按引用对比零分配同步 `ICombatTimeline.Current`，消费 `BurstWindows`、`DotBlacklist`、不可选中 `Segments`；提供带 `CommandSpec` 的命令 `bard.cut_song(target?)`、`bard.suppress_burst(seconds?)`、`bard.suppress_dot(seconds?)`、`bard.set_dot_mode(mode)`、`bard.hold_apex(hold)`、`bard.emergency_ceasefire`、`bard.restore_defaults`、`bard.potion` 及防御命令。
- **实时命名事实（`OnUpdate` 零分配发布）**：每帧发布 `bard.active_song`（`"none"`/`"wm"`/`"mb"`/`"ap"`）、`bard.song_remaining_ms`、`bard.soul_voice`、`bard.repertoire`、`bard.in_burst` 供 C# 时间轴脚本 `TryGetFact` 读取。
- **死亡恢复（`BardRuntimeState`）**：死前已开爆发或部分爆发进入长 CD 时，复活后锁定爆发直至下一轮 120s 周期或新爆发窗开启。

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.Bard.BardCombatRunTests
```
