> 归档（非现行）：保留决策与读数出处，不作为当前依据。

# 诗人细节大改计划（2026-10-25）

触发：真机反馈的四个问题——歌轴空档、双插只打一发、直伤没吃到爆发 buff、局部细节。前一轮的 P3~P5 计划仍有效；本文件只覆盖**细节层**，不改 top-20 的验收口径。

## 0. 现状与已落地

- **双插容量已修（C1）**：`CombatScheduler.CalculateWindow` 把"本周期总容量"和"从此刻起还能插几发"分开；`ExecutionWindowGates` 改用 `CanSubmitOgcd`。旧实现第一发之后必判 0，真机 439 拍里只有 1 拍 `weave=1+0/2`；修复后 `ogcd-loss` 的 `Recovered` 不再是 0，三轴 oGCD 提交数 +20%，objective +1.2~1.8%。
- **歌轴切点已改成配置前的常量版（C3 的前半）**：`BardSongSchedule` 43 / 43 / 34，搜索在剩余到 `CutLeadMs` 时提前切下一首；切歌不再等 45 秒自然到期。
- **直伤 buff 覆盖率已可测**：`EpisodeResult` 新增 `buffDmg` / `empyreal` / `heartbreak`，`eval` 摘要直接打印；真机日志侧先用脚本对 `WORLD use` + 三段 buff 窗口算。
- **起手语义需要重做（C2）**：用户明确 `3g100` = 100 级时**在第三个 GCD 内开 buff**，不是现在这种把一套固定步骤硬编码成 `3g100`。

## 0.1 2026-10-25 真机复测后的三件事（本轮）

真机日志 `Output/Release/AEAssist4/Log/Log-2026102500.log`（00:28–00:33，木桩，435 秒）：

- 起手 3G100 的第一发九天落在开怪后 **12.7 秒**；top-20（`artifacts/fflogs/reference-101`，20 份 top-aDPS）第一发九天的中位数是 **8.9 秒**（8.2–9.3，17/20 在三件爆发之后、返场余音之前）。
- 军神期间伶牙俐齿落地时两条 DoT 只剩 **1.0 秒**（贤者 2.9 秒，放浪神按快照窗提前刷）；实战一次延迟/掉帧就会断。
- `Ai/weights.json` 仍是 388 维 Learned 回退臂（`--policy=learned`）与训练器的参数，默认 `Model` 臂的动作排序不读它——**保留**。
- 两个手写 ACR（`AEAssist.ACR.Demo` / `AEAssist.ACR.Demo2`）删除；测试矩阵缩到 BardAI + 契约/调度/模拟器/模拟世界。

### C5：起手第一个九天提前（已完成）

根因两条：

1. **插槽时序**：100 级四套起手里 `battle-voice` 与 `radiant-finale` 都写 `WeaveTiming.SecondHalf`。第一发（战斗之声）在 GCD 后半段落地，600 ms 动画锁之后本 GCD 只剩不到一个插槽预算，调度器按"从此刻起还能插几发"判 0 → 光明神 `window-blocked` → plan 步骤 1 秒预算耗尽 → `Skip`。
2. **九天排在返场余音后面**：返场余音要等光明神（3863），光明神被吞就整段连坐；策略在等资源期间插了两拍 GCD（真机是 refulgent + resonant），第一发九天被推到 12.7 秒。

改法（`src/AEAssist.ACR.Shared/BardOpeners.cs`）：

- 同一个 GCD 的两发 oGCD：第一发 `Asap`、第二发 `SecondHalf`；
- 100 级四套起手都改成 **填充一拍 → 九天 → 返场余音** 的顺序（top-20 的形状），九天不再依赖光明神。
- 预期：第一发九天落在填充 GCD 的第一个插槽（真机无药跑道 ~7.9 秒；训练器那条带成功药水的跑道因为药水动画锁慢一格，`BardAiOpenerCadenceTests` 量到 10.8 秒，仍在返场余音之前）。

威力期望（opener 窗口内，放浪神）：

| 项 | 威力 |
|---|---:|
| 九天本体 | 260 |
| × 猛者 1.15 × 战斗之声（直击 +20% ≈ +5%）× 光明神 1 尾声（+2%） | ≈ 1.23 |
| 诗心 +1（放浪神 = 一层完美音调，oGCD 100 / 边际 100–140 威力） | 100–140 |
| 合计 | **≈ 420–460**（模型口径再乘队友支援 1.15 ⇒ ≈ 480–530） |

一发九天晚 4.8 秒的代价主要不在它自己，而在**相位**：15 秒复唱整段后移，第二发从 22.9 秒（仍在猛者 / 战斗之声 / 光明神窗内）变成 27.7 秒（窗外），约丢 110 威力；诗心与灵魂之声也晚到，诗心还会顶到 3 层上限后溢出。

### C6：军神期间的 DoT 冗余（已完成）

真机：军神里伶牙俐齿落地时 caustic/storm 都只剩 1.0 秒；贤者 2.9 秒。原因是模型按完美执行推演（军神的诗心加速不建模），刷新会被排到"最后一拍"。

改法（`BardSequenceSearch.ArmysPaeonDotRisk`）：军神期间、第一槽打完两条 DoT 里较短那条 < 5 秒时，给该分支扣 150 威力——刚好压过"填充 220 − 伶牙俐齿 100 = 120"的差价，又远小于返场余音这类 700+ 的爆发 GCD，所以只改写"现在刷还是下一拍刷"。刷新点从 ~1 秒剩余提前到 ~7 秒剩余（约 2 个 GCD 冗余）；快死目标与缺 DoT 的分支不计这笔风险。

### C7：删除两个手写 ACR（已完成）

- 删除 `src/AEAssist.ACR.Demo` / `src/AEAssist.ACR.Demo2` 与解决方案引用；`AEAssist.ACR.Shared` 的起手数据现在只服务 BardAI。
- 依赖两个包的测试一并删除；宿主侧（ALC 生命周期、调度、模拟器、模拟世界）的测试迁到 BardAI。
- `Ai/weights.json` 保留（见 §0.1）。

## 0.2 2026-10-25 第二次真机复测后的三件事（本轮）

真机日志 `Output/Release/AEAssist4/Log/Log-2026102501.log`（01:25–01:29，木桩，约 195 秒）：

- **完美音调 17 发，15 发是 1–2 层就打了**（rep 读数：2/1/1/1/1/1/1/2/2/1/1/1/1/1/1/1/1）。三层才 360、
  两层 220、一层 100，**每层 100/120/140 边际递增**，所以早放永远亏。
- **绝峰箭 4 发：90 / 80 / 40 / 50 灵魂之声**。80 那发正常（拿到爆破箭），40 / 50 两发是负收益
  （见下面的每点灵魂之声表）。
- **伶牙俐齿 152 937 ms（三件 buff 都在）刷过一次，169 841 ms（猛者只剩 0.1 秒、BV/RF 已掉）
  又刷了一次**，两条 DoT 还剩 28 秒——第二次是往更低的快照里重拍，纯亏。

### C8：完美音调攒满三层（已完成）

改法：`BardSequenceSearch.PitchPerfectDue` 作为候选资格（档③ 纯伤害 oGCD）。

- 三层（放浪神上限 3）立刻放；不满层时只有"放浪神剩余不足以再攒到三层"才放
  （`剩余 ≤ 还差的跳数 × 3 秒 + 一格 GCD`）。切歌会清空诗心，这是唯一的放行条件。
- 满层之后必须马上放：满层再落一层是白丢（`BardRollout.RepertoireOverflowPotency` = 140，
  再加那 5 点灵魂之声的 35）。
- 期望：每发从 100/220 抬到 360（+140…+260）。150 秒 free 实测完美音调 **10 发**（全部由这道门放行，
  即满层），军神 / 放浪神的层唱不了完美音调，不受影响。

### C9：绝峰箭按"每点灵魂之声"的档位放（已完成）

改法：`BardSequenceSearch.ApexArrowDue` 作为候选资格（GCD 候选）。

| 灵魂之声 | 绝峰箭 | 占几格 | 对 220 填充的净增量 | 每点灵魂之声 |
|---:|---:|---:|---:|---:|
| 20 | 140 | 1 | **−80** | −4.0 |
| 40 | 280 | 1 | +60 | 1.5 |
| 80 | 560 + 爆破箭 700 | 2 | **+820** | **10.3** |
| 100 | 700 + 爆破箭 700 | 2 | +960 | 9.6 |

- 判据：满 100 立刻放；80–99 只在**爆发窗 5 秒内打开**时压着（窗里多拿 ~290 威力，比"再攒
  20 点"的 140 值钱）；80 以下不进候选。
- "接受一点溢出"这笔期望由量谱自己记：满 100 时每落一层扣
  `BardRollout.SoulVoiceOverflowPotency` = 35，所以"窗在 20 秒外还压着"要自己证明划算
  （7 层 × 35 = 245 < 290 才等）。
- 同一笔账也进 `SettleGaugeTick` 的诗心溢出（放浪神满层 140 + 35、军神满层只 35），
  以及 150 秒 free 的完美音调 / 绝峰箭计数（10 / 2+2）。

### C10：伶牙俐齿收进刷新窗口（已完成）

根因：搜索的终端存量按"叶子上的剩余跳数"计（`TerminalStock`），所以刷新顺手把尾巴往后推
在账上永远白赚一截。真机那两次就是这么被推出来的。

试过一条更"聪明"的路（按 DoT 终点剪，刷新不前移终点）：结果是"重新上 DoT"比"刷新"多拿一整段
尾巴——150 秒 free 里伶牙俐齿从 4 次掉到 **0 次**（`BurstWindowUtilizationTests.IronJawsIsARefreshNotASpam`
直接抓到）。所以改成**候选资格**，估值一个字不改：

- `BardSequenceSearch.IronJawsDue`：两条 DoT 都在场，且（较短那条 ≤
  `BardValuation.DefaultDotRefreshWindowMs` = 8 000）或（此刻倍率 / 身上快照 >
  `BardDotValuation.RefreshRatioThreshold` = 1.216，从"100 + 675 × (1 − M_old/M) > 220"解出来的那个数）。
- 降级刷新（倍率比 < 1）**永远不放行**——169 841 ms 那发被这条挡掉。
- 缺一条 DoT 时伶牙俐齿不进候选（它是 `RefreshOnly`，缺的那条归烈毒咬箭 / 狂风蚀箭）。
- 离线复现（`run --seed=1 --episode-ms=400000`）：门关掉时最后两次伶牙俐齿相隔 **19.0 秒**
  （351 500 → 370 500，即还剩 26 秒就刷）；门打开后全部 ≥ 31.8 秒，potency 不变（65 555）、
  objective −0.19%。回归钉在 `BurstWindowUtilizationTests.IronJawsRefreshesArePacedByTheDotWindow`（≥ 20 秒）。

## 0.3 2026-10-25 第三次真机复测（本轮）

- **动画锁**（问题 1）：`WORLD lock` 探针在 195 秒、347 次提交上量了 20 条动作——peak 全在
  **582–593 ms**，span 630–713 ms（表在 `docs/combat-routine-release-baseline.md` 的"动画锁实测"）。
  所以"固定的 600ms"不是估的，按动作分表也不会变。**没有**改那道门，理由与"要改得先做什么"见 C13。
- **放浪神切歌前的完美音调**（问题 2）：出现"1 个 GCD 前 2 层打出去，切歌前又补 1 层"。
- **军神补 DoT 与爆发末尾补 DoT 仍然极限**（问题 3、4）：要一个用户可调的"伶牙俐齿安全冗余"。

### C11：完美音调按**切歌点**算截止（已完成）

旧判据是"还差几层 × 3 秒 + 一格 GCD"，它把"5.5 秒后切歌、下一跳 3 秒后到"判成来不及 → 2 层就交；
3 秒后那一层又攒回来，切歌前再补一发 1 层。新判据两条：

- 满层立刻交；
- 不满层时**截止时刻 = 切歌点**（`SongRemainingMs − BardSongSchedule.CutLeadMs(放浪神)`，即剩余 2 秒就该切），
  下一跳诗心（`BardRollout.MsToNextDotTick`，按真实相位）早于截止就等它，否则现在交。

于是每个放浪神周期最多一次不满层的交，不会再出现"2 层 → 1 层"两发。150 秒 free：完美音调 **8 发**，
objective 43 930 → **43 991**。

### C12：`伶牙俐齿安全冗余（秒）`（已完成，默认 2 秒）

新设置项 `iron_jaws_safety`（Slider 0–5 秒，步长 0.5，默认 2），读进 `BardPolicy.IronJawsSafetyMs`。
触发时**不再让束搜索投票**——`EnsureSequenceDecision` 直接把 GCD 改判成伶牙俐齿（判据
`BardSequenceSearch.IronJawsMustRefresh`），这是"必须补"与"可以补"的区别：

1. **爆发窗收尾**：三件 buff（猛者 / 战斗之声 / 光明神的最终乐章）里**最后掉的那件** ≤ 安全冗余，
   且身上那份 DoT 快照还**低于**此刻倍率（本轮已经在窗里拍过就不补，同倍率重拍是纯亏）；
2. **军神期间**：双 DoT 里较短的那条 ≤ 安全冗余（军神的诗心加速不建模，模型上的 2 秒在真机会断档）。

缺一条 DoT 时不强制（伶牙俐齿是 `RefreshOnly`，缺的那条归烈毒咬箭 / 狂风蚀箭）；填 0 = 关掉这条强制。
旧的 `ArmysPaeonDotRisk`（军神 5 秒 -150）保留：它是"让搜索提前一拍"的软项，与这条硬门互补。

### C13：动画锁（先量，未改）

量出来的事实（见 baseline 文档的表）与两条否决理由：

- 20 条动作 peak 582–593 ms → 按动作分表**不会改变任何判定**；`DefaultAnimationLockMs = 600` 与
  `WeaveLockBudgetMs = 600` 都是对的。同一份日志里 GCD 之后第一发 oGCD 的中位延迟 139 ms、
  第二发 666 ms，也不是"等锁清零才动"。
- 放开"锁清零才排 oGCD"会让意图在 `CombatRoutineService.ValidateLive` 的 `IsReady` 上被拒（同一把锁），
  而**模拟世界的 `TryUseAction` 没有原生 action queue**：试过一版"锁尾 250ms 允许排一发"，`--ai-run`
  与全部 pin 立刻漂（起手 plan 每步被世界拒一次、重试吃光步骤预算，`CounterfactualLabelTests` 直接
  拿到 0 个决策点），已回退。
- 要做成，得先给 `SimulatedCombatWorld` 加"锁定期间的排队槽 + 到时执行"（真机原生队列约 500 ms），
  再让 `IMemApiAction` 报一个"这个环境有没有队列"的能力位。那是下一件事，不是改一个常数。
## 1. 工作包

### C1：调度器双插容量（已完成，待真机复测）

- `CombatScheduler.CalculateWindow`：
  - `weavesThatFit` 保持"从此刻起"；
  - `RemainingWeaveCapacity = min(weavesThatFit, policyMax − used)`；
  - `AllowedWeaves = used + Remaining`（展示/旧读数）；
  - `CanSubmitOgcd = OgcdQueueOpen && Remaining > 0`；
  - `SubmittedGcd` 的下一帧先按 0 算，等动画锁真的起来再重算。
- `ExecutionWindowGates.Allows`：常规决策走 `CanSubmitOgcd`；plan 步骤只判 `WeavesThatFit > 0`（序列布局自己声明容量）。
- 测试：`CombatSchedulerTests` 66/66。`EpisodeRunnerTests` 的学习臂历史锚点（24672/25213/22061）随行为上移，改成"三条迁移路径逐位相同"，不再钉旧数字。
- 真机复测：`WORLD tick` 的 `weave=1+0/2` 应明显增加；九天覆盖应从 83% 往 95% 走。
- 已知遗留（2026-10-25）：`DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements`（117 100 → 133 100）与 `PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety`（1 → 2）在 C1 之后红；两条都在纯调度器夹具上，与 BardAI 无关，已在 HEAD 复现。是 C1 的"第二插槽"语义扩张了窗口，还是夹具该跟着迁移，留给 C1 的作者定夺。

### C2：起手 = `G` 内开 buff（重构，最大一块）

**定义**：`Gg{level}` 只描述"buff 窗在**第 G 个 GCD 内**打开"，不描述一串写死的步骤。`3g100` = 100 级、第三个 GCD 内开 Raging/BV/RF。

- 新纯值 `OpenerSpec`：
  - `Level`（100/90/80/70）；
  - `G`（1/2/3/5，默认 3）；
  - `Potion`（无 / 开场药 / 倒计时药）；
  - `Fr`（是否用"快开"变体；只在 100 级有效）。
- `BardOpeners` 从"手写数组"改为**按 G 生成**：
  1. 倒计时预铺：`stormbite`（1.5s）+ `wanderers-minuet`；
  2. GCD 1..G−1：`caustic-bite` / `burst-shot`（按 DoT 与 GCD 数选）；
  3. **第 G 个 GCD**：GCD 本身 + 该 GCD 的两个 weave 槽放 Raging → BV → RF（三件按等级裁剪；三件放不下时 RF 落到 G+1 的第一个 weave，仍记作"G 内开窗"，报告里标 `rfOnNextGcd=true`）；
  4. G 之后：`radiant-encore`（100 级）、`heartbreak-shot`、`empyreal-arrow`；Heartbreak 必须在三件爆发之后。
- 级别裁剪：70 无 RF/Encore；80 无 RF/Encore；90 有 RF 无 Encore。低等级不生成不存在步骤，不用 `Skip` 掩盖。
- 迁移：
  - 设置里的短名保留（`1g100`/`2g100`/`3g100`/`5g70`/`fr100`），映射到 `OpenerSpec`；未知值拒绝。
  - 删除 `OneG100Sequence`/`TwoG100Sequence`/`ThreeG7080`/`FiveG70` 的手写体，只留一个生成器 + 测试。
- 验收：
  - 对每个 G，第一发 Raging 落在 `[G 的 GCD 开始, G+2.5s)`；G 之前 0 次 Raging/BV/RF；
  - 100 级 3G 的 Heartbreak 在 RF 之后、且在 buff 窗口内；
  - 学习臂/模型臂都能用同一份 `OpenerSpec`，不再有"改起手就破锚点"的问题（锚点测试改成形状断言，不再钉死数值）。
- 风险：起手改动会让所有历史 A/B 数字失效；这是**有意的基线迁移**，一次性重写 `--ai-run` 与三轴基线。

### C3：歌轴时长用户配置（小数秒）

- 新值 `BardSongCutPlan`：
  - `WanderersSeconds` / `MagesSeconds` / `ArmysSeconds`，`double`，默认 **43.0 / 43.0 / 34.0**；
  - 允许 1 位小数，范围 **30.0–45.0**；
  - 校验 `sum == 120.0`（容差 0.05）；不满足时 UI 拒绝保存并提示"三首合计必须 120.0 秒"，不自动改用户的数；
  - 运行时转成毫秒并夹取；`CutLeadMs = 45.0 − 目标秒数`（例如 42.7 → 2.3 秒），不再有单独的 lead 常量。
- 设置面：
  - `BardAiSettings` 加三个 `double` 控件，`Step = 0.1`，显示 `43.0 秒`；
  - `zh-CN.json` / `en.json` 同步文案；保存走 typed schema，读取失败抛 `SettingAccessException`，不回退；
  - `BardPolicy` / `BardSequenceSearch` 从 `BardAiRotationEntry.Create` 拿同一份不可变 `BardSongCutPlan`（不读文件、不读时钟）。
- 默认值不变；用户改成 43.0/42.7/34.3 时切歌点立刻按新值走，120 秒周期仍闭合。
- 测试：
  - 小数解析/校验（42.7、43.05、29.9、合计 119.9/120.1）；
  - `CutLeadMs` 与目标时长互逆；
  - 设置 round-trip；
  - 模拟一场 150 秒，歌起点间隔 = 配置值 ± 1 帧。

### C4：指标与验收（支撑 C1~C3）

- **九天覆盖** = `empyreal casts / (activeMs / 15s + 1)`；目标 **≥95%**（真机 83%，修双插后应上升）。
- **碎心溢出**：世界侧加 charge ledger（3 层 / 15s，Mage's proc 重置），统计 `FullChargeMs`；目标 **15 分钟内 ≤15 秒**。
- **侧风溢出**：60s 单层，目标 ≤60 秒/15 分钟。
- **直伤 buff 覆盖**：GCD + 伤害 oGCD 落在 Raging/BV/RF 窗内的比例；真机基线 25.2%，碎心 16%。先报数，再定目标（不拍脑袋定 80%）。
- **歌轴空档**：相邻歌起点间隔与配置的差、切歌处无歌毫秒；目标 0 空档。
- 真机日志审计脚本固定到 `artifacts/reports/real-machine/`；每次真机测试后重跑。

## 2. 顺序

1. C1 真机复测（只验证，不再改口径）。
2. C3（配置面小、收益明确，先让用户能调歌轴）。
3. C2（起手生成器，最大；一次性迁移基线）。
4. C4 指标接进 C1~C3 的验收。

## 3. 不做什么

- 不为旧锚点保留双插前的行为；C1 是有意的基线迁移。
- 不把歌轴配置做成"随便填、运行时自动凑 120"——合计不合就拒绝保存，避免静默改用户的数。
- 不恢复手写 `3g100` 数组；所有 G 共用一份生成器。
- 不为了 buff 覆盖把 Heartbreak 无脑推迟到窗口末尾；按 G 内 buff 顺序排，再用 C4 读数验证。
- **不把 `TerminalStock` 改成"按 DoT 终点剪"**（C10 试过）：刷新的尾巴不再白赚，但"重新上 DoT"
  与"刷新"之间会偏向前者——150 秒 free 里伶牙俐齿 **4 → 0 次**，DoT 全靠烈毒咬箭/狂风蚀箭重铺。
  刷新时机用候选资格挡（`IronJawsDue`），终端存量的口径不动。
- **不把完美音调/绝峰箭的"该不该交"写进 `ImmediateDamage`**：那会把"攒满"变成一次性的估值改写，
  每个槽都要它自己证明；用候选资格（`PitchPerfectDue` / `ApexArrowDue`）表达更省、更好钉测试。
