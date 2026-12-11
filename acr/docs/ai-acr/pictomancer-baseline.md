# 绘灵法师 PvE ACR

`PictomancerAI` 的旋转标识为 `AEAssist.ACR.PictomancerAI::ai.pct`，按有效等级覆盖 1–100 级。将 `Output/<配置>/ACR/PictomancerAI/` 整个目录交给 AEAssist4，宿主扫描后按职业选择。设置中的「倒计时预读彩虹点滴」默认启用。

- 脱战时可在无目标的情况下补画动物、武器和风景。选中可攻击的敌人后，完成准备即可起手。若队友已开怪，优先打出第一发。倒计时依照起手计划处理空画布并预读彩虹点滴。脱战彩绘实测瞬发，公共复唱 1.5 秒。
- 满级优先把五层绘灵幻景用在减色魔法、天星棱光与彗星之黑，接瞬发彩虹和重锤三连。动物构想与肖像在团辅、充能上限和肖像覆盖之间调度。
- 平时按以太色调接续红绿蓝或青黄紫，按充能和下次团辅补画。通过黑白颜料、已预备的重锤和即刻咏唱维持移动输出。
- 启用宿主目标选择器后，副本战斗中按下一发范围魔法或能力技的预期总威力选择施法对象，圆形按目标周围五米计算，彩虹点滴及两种肖像按玩家朝向的 25×4 雅尔姆直线计算。评分计入副目标威力衰减、碰撞箱、射程与副本排除规则，收益相同时保留当前目标。独立选择的施法对象不会切换硬目标。
- 群体填充按可用的圆形覆盖与技能解锁等级选择。关闭群攻会停用带溅射的技能，单体调色魔法继续循环。
- 开启宿主「自动减伤」后，对可达的团伤读条来源使用昏乱。已有坦培拉涂层且附近有队友时可直接转为油性坦培拉涂层。无法使用昏乱时先上个人盾，达到有效等级 88 且赶得上下一个插槽时再转团盾。
- `PictomancerAI.jobpack.dll` 提供 `palette`、`paint`、`canvasFlags` 和 `creatureFlags` 时间轴字段。减色混合与色调反转在国服可显示为零秒，ACR 按状态是否存在判断。

机制与威力以国服 EXD 和实机为准。满级爆发结构参考 [The Balance 绘灵起手](https://www.thebalanceffxiv.com/jobs/casters/pictomancer/openers/) 和 [Icy Veins 7.55 循环](https://www.icy-veins.com/ffxiv/pictomancer-pve-dps-rotation-openers-abilities)。画布与状态机制另对照 [官方职业指南](https://na.finalfantasyxiv.com/jobguide/pictomancer/)。

## 验证

绘灵回归用例经宿主装载实际 ACR 和职业包，覆盖空画布倒计时、星空爆发、两分钟循环、等级同步和群攻开关。副本夹具验证了范围魔法与能力技可独立选择主目标，以及排除标记会否决有误伤风险的选点。模拟假设角色在星空艺术空间内。木桩结果适用于持续可攻击的单体场景。副本停机、移动和团队开辅时点会改变技能排序。

2026-12-07 在国服 100 级木人上，以约 2.45 秒基础 GCD 验证了从空画布起手的 15 秒倒计时。两轮星空相隔 121.63 秒，每轮均在星空增伤消失前收到第九个 GCD 的动作确认。首轮使用莫古力激流，第二轮将马蒂恩惩罚留进星空。测试期间用 DalamudMCP 暂停 RotationSolver，并在结束时确认木人仇恨已清空。

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.PictomancerCombatRunTests -class AEAssist4.CombatRoutine.Tests.PictomancerStrategyBenchmarkTests
```

## 纯优先级策略优化与 `eval-acr` 基线（2026-12-11）

- **时间轴前瞻与团辅感知**：通过 `ICombatRoutinePackageHost` 接入 `ICombatTimeline`，使用 `AcrTimelineView` 按引用对比零分配刷新。遵守副本 `BurstWindows`（临近允许爆发窗时顺延 `StarryMuse` 并同步对齐蓄能阈值）；临近停手（`NextDowntimeInMs <= 10s`）不开启整轮星空；临近终战（`FightRemainingMs <= 12s`）跳过无法兑现的彩绘并倾泻瞬发高威（`Comet`、`Hammer`、`Holy`、肖像与构想）。同步接入 `RaidBuffQuery.ActiveRemainingMs(..., excludePlayerSource: true)`，在队友高增伤团辅期间优先兑现 `Comet`、肖像与 `Living Muse`。
- **临期预备抢救与充能防溢出**：将 `Star Prism`（`PrismReady <= 4.5s`）与 `Rainbow Drip`（`RainbowReady <= 4.5s`）设为高优先级抢救规则以维持 `ExpiredProcs == 0`；扩大 `Living Muse` 防溢出彩绘窗口与即将满层能力技优先级，在不浪费星空覆盖的前提下消解充能溢出；在 Lv86+ 充分消耗不挤占下轮星空的第二层 `Hammer Muse` 充能（`starryCd > 30s && WillCap`），将 `StarryAvgGcds` 稳定提升至 8.6–9.0 GCD。
- **2+ / 3+ 目标顺劈收益边界**：在 `AoeDisabled == false` 下，对 2 目标顺劈在颜料富余时启用 `Holy in White`（570p + 35% 溅射 = 769.5p），在 3+ 目标下于幻景加速期间也让 `Holy in White` 优于普通范围减色。

### 6 场景 × 3 种子对比（`eval-acr --job pct --seeds 1,2,3`）

| 指标 | 优化前基线 | 优化后最终 | 变化 |
|---|---:|---:|---:|
| Mean rPPS | `353.86` | `378.12` | `+24.26 (+6.86%)` |
| Mean Contribution | `157444.8` | `169918.3` | `+12473.5 (+7.92%)` |
| Support Window Share | `32.21%` | `32.25%` | `+0.04pp` |
| StarryAvgGcds | `7.82` | `8.88` | `+1.06` |
| ExpiredProcs | `0.00` | `0.00` | `0.00` |
| FailedActions | `0` | `0` | `0` |

| Scenario | Mode | Baseline rPPS / Contrib | Final rPPS / Contrib | StarryAvgGcds | Failed |
|---|---|---:|---:|---:|---:|
| free-390 | reactive | `327.09 / 142556` | `356.88 / 155081` | `9.0` | `0` |
| lindwurm | timeline | `337.12 / 142556` | `369.93 / 155940` | `9.0` | `0` |
| m1s | timeline | `317.51 / 182862` | `345.47 / 198428` | `9.0` | `0` |
| m2s | timeline | `319.77 / 193221` | `344.67 / 207866` | `8.6` | `0` |
| m3s | timeline | `307.78 / 215731` | `334.67 / 234041` | `8.7` | `0` |
| aoe-3target | reactive | `513.92 / 67741` | `517.11 / 68154` | `9.0` | `0` |
