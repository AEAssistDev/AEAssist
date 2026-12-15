# 吟游诗人 PvE 基线

适用 100 级 PvE。循环键 `AEAssist.ACR.BardAI::ai.bard`，策略包位于 `Output/<配置>/ACR/BardAI/`（`BardAI.dll`），职业事实集中在 `BardJobFacts`。采用基于 `PriorityChain` 与 `readonly ref struct BardContext` 的零堆分配纯优先级架构。

## 倒计时起手与开窗

- 倒计时期间（`PrePullOpenMs > 0`）由 `PrePullGuard` 拦截一切战歌、爆发与伤害能力技；仅在临近开怪最后 800ms 窗口内提交带 `PrePull` 标志的首发战技（优先 `狂风蚀箭`，禁用 DoT 或目标在黑名单时退回 `爆发射击`）。
- 进战后依据时间轴 `BurstWindows`（存在时严格服从 `Allowed`/`Forbidden`）或设置项 `burst_start_gcd`（默认 3G100）按顺序交出 `猛者强击 → 战斗之声 → 光明神的最终乐章 → 纷乱箭`，并在起手猛者后团辅即将落地（`BattleVoice` CD ≤ 3s）或双团辅剩余 ≥ 10s 时按 2000ms 防重交护栏使用爆发药，同时覆盖起手填充与整个满爆发窗口。
- 起手预拉的 `狂风蚀箭` 施加于开窗之前、快照里没有猛者，因此第一发 `伶牙俐齿` 落在猛者尾段（开窗后约 16s，窗口还剩 ~3.7s），把猛者倍率锁进新的 45s DoT；旧口径按固定 `DoT 剩余 ≤ 25s` 判快照，会漏掉这种"临近开窗才挂上"的 DoT，把续期拖到 40 秒后猛者已过期的窗外。

## 核心纯优先级循环

### GCD 优先级链（`BardGcdRules`）

1. **倒计时预拉守卫**：防止提前拉怪，尾窗提交 `PrePull` 首发射击。
2. **紧急 DoT 安全续期**：主/副目标双 DoT 在身且即将掉线（`<= max(iron_jaws_safety, 3s)`）、猛者最后 4 秒对齐高倍率快照（DoT 施加于本窗开窗之前，即 `DoT 剩余 < 45s − 20s + 猛者剩余`，且战斗剩余 ≥ 15s）或军神期间临期（≤ 3s）时，优先用 `伶牙俐齿` 强制续期；战斗剩余 < 8s 或停手 < 6s 时不再强制续期。
3. **临期预备抢救（`UrgentProcRescue`）**：`爆裂箭`、`纷乱箭`、`光明神的返场余音`、`共鸣箭` 剩余 ≤ 4.5s 时优先抢救兑现，杜绝过期浪费。
4. **纷乱箭强化（`BarrageEmpower`）**：置于终结技与绝峰箭之前以免 10s 窗超时；持有纷乱箭时，≥ 3 目标优先 `影噬箭`，否则打三段 `辉煌箭`。
5. **高威力爆发终结技（`BurstFinishers`）**：按 `3 尾音返场 → 爆裂箭 → 1~2 尾音返场 → 共鸣箭` 顺序兑现；爆发头（猛者 + 战斗之声 + 光明神）尚未落齐或无猛者且距下轮爆发 ≤ 7.5s 时短暂暂缓对齐，终战 ≤ 6s 或停手 ≤ 4.5s 时直接泄尽。
6. **绝峰箭（`ApexArrow`）**：灵魂之声满 100 防溢出（距爆发 ≤ 8s 或爆发头未落齐时短暂留窗；距爆发 ≥ 9s 时照常打出防溢出），或 ≥ 80 在贤者歌剩余 (18, 21] 秒且下轮爆发至少还有 50 秒时释放，也可对齐猛者尾段（< 8s）/ 团辅尾段（< 6s）；终战 < 8s 或停手 < 6s 提前打出，终战 < 3s 时 ≥ 40 灵魂之声直接收尾泄出；若猛者剩余 ≥ 8s（未满 100）或距爆发 < 12s 则暂缓。
7. **双目标 DoT 维护**：`狂风蚀箭 → 烈毒咬箭 → 伶牙俐齿`（≤ 4.5s 刷新），目标数 ≤ 2 时额外维护第二焦点目标 DoT；跳过快死目标（非 Boss 血量 ≤ 5% 或剩余寿命 < 12s）、时间轴停手前及 `DotBlacklist` 目标。
8. **AoE 与填充**：≥ 2 目标用 `影噬箭`（5y 圆）与 `百首龙牙箭`（12y 扇形），单体消费 `鹰眼` 触发 `辉煌箭`，保底填充 `爆发射击`。

### oGCD 优先级链（`BardOgcdRules`）

0. **防御与职能请求（`ogcd.defensive-request`）**：响应时间轴或命令下发的 `行吟`、`大地神的抒情恋歌`、`光阴神的礼赞凯歌`、`亲疏自行`（3s 窗口）。
1. **倒计时预拉守卫（`ogcd.pre-pull-guard`）**：倒计时期间（`PrePullOpenMs > 0`）返回 `StopLane`，禁止提交任何战歌、爆发或伤害能力技。
2. **自动打断（`ogcd.auto-interrupt`）**：开启 `auto-interrupt` 且未禁用 `伤头` 时，经 `InterruptQuery.TryInterrupt` 打断 25m 内可打断敌对读条。
3. **爆发药**：双团辅落地且剩余 ≥ 10s，或起手猛者已开（剩余 ≥ 16s）且 `战斗之声` CD ≤ 3s（起手 3800ms 顺插，兼具前移 `纷乱箭` 与全覆盖爆发窗效果）时自动饮用，内置 2000ms 防重交。
4. **切歌前完美音调泄栈**：放浪神临近切歌/到期（≤ 3s 或切点前 800ms）、Boss 即将不可选中（≤ 2.5s）、战斗倒数（≤ 2.5s）或收到强切命令时，≥ 1 层诗心先打 `完美音调` 再切歌。
5. **战歌硬 120s 循环**：`放浪神的小步舞曲（43s）→ 贤者的叙事谣（43s）→ 军神的赞美歌（34s）`，无歌立即起唱；战斗剩余 > 12s 且爆发已开或 ≤ 3s 将开时允许军神提前切入放浪神对齐爆发；首选歌在 CD 且当前歌 ≤ 1.5s 时回退其余可用战歌，保持零断档。
6. **爆发窗头对齐**：`猛者强击 → 战斗之声 → 光明神的最终乐章 → 纷乱箭`（停手 ≤ 3.5s 或终战 ≤ 2.5s 时跳过 `纷乱箭`），受框架爆发开关、限时抑制、时间轴 `BurstWindows` 与死亡恢复爆发锁约束。
7. **完美音调**：放浪神下满 3 层诗心立即泄出。
8. **九天连箭**：战歌激活期间卡 CD 使用（保持起手 1.3s + 16.3s 双九天进窗）；战斗剩余 > 5s 且爆发头待落齐时短暂避让，贤者期若 `碎心箭`/`死亡箭雨` 已满 3 层则先让路防 7.5s 暴击刷新溢出。
9. **侧风诱导箭**：卡 CD 使用（爆发未封锁、战斗剩余 > 8s 且爆发头未落齐或距下轮爆发 ≤ 10s 时暂缓对齐爆发）。
10. **碎心箭 / 死亡箭雨**：≥ 2 目标（5y 圆）切换 `死亡箭雨`；接近满层（3 层或 2 层且下层 ≤ 3s）立即防溢出、终战 ≤ 12s 或停手 ≤ 3s 倾泻；贤者期（剩余 > 3s）自由消费以吃满 7.5s 暴击刷新；军神期距爆发 ≤ 36s 且非溢出时攒层，待满爆发 / 团辅窗口开启（且爆发头落齐）后倾泻进高倍率增伤窗。

## 设置、控制、三大浮窗与时间轴联动

- **三大独立浮窗（`BardAiSettings` + `AcrStandardUiBuilder`）**：
  - **Popup 1（`hotkeys` 图标热键栏）**：5 个单技能热键（`mit.party.troubadour` 行吟、`util.anti_kb` 亲疏自行、`mit.party.natures_minne` 大地神、`util.cleanse.wardens_paean` 光阴神、`bard.potion` 手动爆发药）与 3 个复合宏热键（`bard.emergency_ceasefire` 紧急停火、`bard.cut_song` 强切下首歌、`bard.restore_defaults` 恢复默认控制）；并保留 `ai.burst.*` / `ai.dot.*` 兼容键盘热键。
  - **Popup 2（`controls` 无圆点胶囊开关栏）**：除框架开关外，提供 5 个带短标签开关——`dot`（`DoT`）、`auto_potion`（`爆发药`）、`auto_mitigation`（`自动减伤`）、`hold_apex`（`留绝峰`）、`auto-interrupt`（`自动打断`）。
  - **Popup 3（ACR 总览 + `BardDebugPanel`）**：含结构化更新日志 `Changelog`、分段设置（`opener`、`dungeon-save-burst`、`ban`、`lock_seconds`、`iron_jaws_safety`，`BurstShot` 不可禁用）、三套预设（`preset.restore` 恢复默认、`preset.high_end` 高难、`preset.dungeon` 四人本）以及可内嵌/弹出独立浮窗的 `BardDebugPanel`（战歌进度条、爆发状态/CD、灵魂之声/诗心/尾音、主副目标 DoT 计时、近期优先级轨迹与采集开关）。
- **时间轴联动与参数化命令（`BardTimelineState` / `BardAiCommands`）**：每帧按引用对比零分配同步 `ICombatTimeline.Current`，消费 `BurstWindows`、`DotBlacklist`、不可选中 `Segments`；提供带 `CommandSpec` 的命令 `bard.cut_song(target?)`、`bard.suppress_burst(seconds?)`、`bard.suppress_dot(seconds?)`、`bard.set_dot_mode(mode)`、`bard.hold_apex(hold)`、`bard.emergency_ceasefire`、`bard.restore_defaults`、`bard.potion`、`util.interrupt` 及防御命令。
- **实时命名事实（`OnUpdate` 零分配发布）**：每帧发布 `bard.active_song`（`"none"`/`"wm"`/`"mb"`/`"ap"`）、`bard.song_remaining_ms`、`bard.soul_voice`、`bard.repertoire`、`bard.in_burst` 供 C# 时间轴脚本 `TryGetFact` 读取。
- **死亡恢复（`BardRuntimeState`）**：死前已开爆发或部分爆发进入长 CD 时，复活后锁定爆发直至下一轮 120s 周期或新爆发窗开启。

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.BardCombatRunTests -class AEAssist4.CombatRoutine.Tests.BardPriorityRuleTests -class AEAssist4.CombatRoutine.Tests.BardStrategyBenchmarkTests
# 首次采集基线（干净检出无 baseline.json 时运行）
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-bard --acr-dir Output/Release/ACR --schedules-dir test/AEAssist4.Simulation/Schedules --fflogs-dir artifacts/fflogs --seeds 1,2,3,4,5 --json artifacts/bard-eval/baseline.json
# 回归门禁对比（存在 baseline.json 时运行）
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-bard --acr-dir Output/Release/ACR --schedules-dir test/AEAssist4.Simulation/Schedules --fflogs-dir artifacts/fflogs --seeds 1,2,3,4,5 --compare artifacts/bard-eval/baseline.json --fail-below-baseline
```
