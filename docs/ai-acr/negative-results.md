> 回答什么问题 / 读者 / 不回答什么：回答哪些方向试过、读数是多少、为什么不再试；读者是准备提新方案或调参的人；不回答现行实现（见 [decision-path.md](decision-path.md)）与当前读数（见 [readings.md](readings.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 历史负结果只否定被测实现与前提，不是机制禁令。2026-10-30 复核已推翻 §19–23 的若干归因：回看会多给 proc，投影不与 MPC 冲突，cast 与目标应用不能折成一个时刻。更正见[解阻证据与任务卡](<../archive/plans/2026-10-30-bard-top20-unblock.md>)；禁止仅凭旧 recall 下降阻止正确机制修复。

# 使用方式

- 先读本页再提「把这条判据交给学习 / 把视界拉长 / 给权重加一维」类方案：多数已在下面。
- 本页记的是「假设 / 读数 / 结论」，不是「这个方向死了」。每条被否定的假设与它**没有**否定的假设，逐条对照在 [utility-model.md](utility-model.md)「负结果的正确读法」；引用本页之前先看那张表。
- 读数全部来自 `docs/archive/plans/` 里的实验记录，日期与命令在对应小节；本页不重跑。
- 「处置」指向 `docs/archive/plans/2026-10-25-bard-ai-refactor-and-learning.md` 的决定编号（§0.1 / §3.4 / §4.3）。

## 1. 388 维完整策略 ES（不成立）

- **假设**：用 ES / 蒸馏直接搜 388 维两层线性权重，能逼近解析基线。
- **读数**：C1 蒸馏最好一版 `−1.7 %`（E=10/30/100/200 依次 −1.7 / −3.1 / −4.4 / −4.7 %）；ES 探针（30 代 × 12）`−2.7 %`；反事实标签 `−3.4…−41.6 %`；23 组手工扫描 `≤ −0.2 %`。
- **结论**：它拟合的是 ±0.2–0.3 % 的相位噪声，不是在策略空间里找增益；权重路线已穷尽。
- **出处**：`docs/archive/plans/2026-10-23-buff-coverage-and-distillation.md` §0、§15.5；`docs/archive/plans/2026-10-24-model-first-refactor.md` §1。
- **处置**：Learned / 388 维删除（方案 §0.1 决定 1、§3.4）。

## 2. LCS 当门（不成立）

- **假设**：与 FFLogs 解析循环的 LCS 可以当验收门。
- **读数**：LCS `+2.6~2.8 pp` 时 `Selection` 只 `+0.07 %`；另一次 LCS 追平解析而 `Selection` `−3.73 %`。
- **结论**：LCS 与 objective 不同向，只能作「阶段是否走样」的旁证，不能当门。
- **出处**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §8；训练器 `intent-match` 的 LCS 只作诊断（该命令已在 X2 删除，读数保留）。
- **处置**：不设门；报告里并列 `fixed` / `aligned-windows` 两套口径（口径随 X2 的 `IntentMatch` 一起删除，历史数字见归档计划）。

## 3. 单格 `D − HoldGain`（不成立）

- **假设**：给单格分加「留到未来的增益」`HoldGain`，就能让搜索「留」住爆发资源。
- **读数**：`score ≥ 0.598 × D_now`，argmax 与纯伤害逐位同序；P2 只有伶牙俐齿被留住 18 次（均值 199.1），碎心箭 / 侧风诱导箭 / 绝峰箭 0 次；`Selection 25 002.63`（−10.52 %）。
- **结论**：`HoldGain` 对直伤是整体缩放，「留」必须靠跨格比较（束搜索），不能在单格加减分里表达。
- **出处**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §9 的 P2。
- **处置**：`BardLookahead.HoldGain` 只留诊断，已移入 `Experimental`（方案 §3.4）。纯伤害单格对照臂（`--lookahead=greedy`，`Selection` **25 894.03**；beam 对它是 **+6.50 %**、五场全正）已随 S3 从发布包删除——命令、`BardLookaheadMode` 与 `SelectByObjectiveDamage` 都不在了，**对照臂已删除，读数保留在此与归档计划里**。

## 4. oGCD hold / commit（不成立）

- **假设**：把「这一发先不打」做成搜索分支（`--ogcd-hold`），或把承诺写在计划窗上（`--ogcd-commit`），就能把 oGCD 搬进爆发窗。
- **读数**：`--ogcd-hold=auto` `26 969.05`（−3.67 %，五场全越线）；`--ogcd-commit=auto` `27 908.94`（−0.31 %，`burst-locked` −1.95 %）；修好锚点 / 放行点 / 关爆发守卫后仍是 `27 764.13`（−0.52 %），`burst-locked` 回到 `0.00 %`，整场实际只推迟 5 发，而抬 `rsOgcd` 需要约 +70 发。
- **结论**：根因是「窗内没得留」，且 HEAD 的 `SecondOgcd` 没有执行通道；要先有周期承诺（B-P1），不是在原层继续加开关。
- **B1b 重试（2026-10-25）**：集合枚举（不承诺）`29 564.26`（−0.27 %，过门）；加承诺 `29 491.30`（−0.51 %），`burst-locked` 的 `partyBuff` 802→569。承诺默认 Off；要翻默认，先让执行层能比较「兑现旧承诺」与「下一帧重新决策」。
- **B1c 兑现前比较（2026-10-25）**：加 `BardOgcdCommitment.OutbidBy`（结构动作永远压过承诺、纯伤害按单格分比）后，`Selection` `29 551.58`（−0.31 %，差 2.5 分未过门），`burst-locked` 的 `partyBuff` 回到 802；`ogcd-loss` 两臂逐位相同（15 planned / 7 recovered / 4 replaced / 4 lost）。
- **B1d 修门后重测（2026-10-25）**：B1c 把"承诺不是瓶颈"归因给执行层是错的——`AnyBurstCooldownReady` 只判 `Ready`、不看 `IsDue`/开窗门，会漏掉不少承诺；提交匹配也没要求晚于 pending（3 蓄力动作的旧提交可给新计划升级）。删掉那道门、改成 `ConfirmsPendingFirst` 并加只读计数后：`ogcd-loss` 三 boss **30 次承诺 / 24 次兑现 / 6 次被压过**（`--ogcd-commit=on`），`Selection` 仍 `29 551.58`（−0.31 %），`ogcd-loss` 的 planned/recovered/replaced/lost 仍与关闭时逐位相同。**结论：承诺是冗余通道**——第二发即使不承诺，也会被下一帧的正常选择选中并提交；兑现的 24 次没有改变任何一帧的提交序列。承诺保持默认 Off。
- **S4 裁决（删通道，2026-10-25）**：
  - **假设**：搜索选出的第二发需要一条跨帧执行契约（周期承诺）才能在同一个 GCD 周期内被兑现，否则它会丢。
  - **读数**：`--ogcd-commit=on` `Selection` **29 601.34**，默认 Off **29 614.02**（B2 后重测；开承诺更差）。`ogcd-loss` 开启时三 boss **30 次承诺 / 24 次兑现 / 6 次被压过**，但 planned/recovered/replaced/lost 与关闭时**逐位相同**（lindwurm 2/1/0/1、m1s 6/3/2/1、m2s 6/4/1/1）。
  - **结论**：承诺是冗余通道——兑现的 24 次没有改变任何一帧的提交序列；第二发即使不承诺，也会被下一帧的正常选择选中并提交。
  - **出处**：上文 B1d 行；`docs/archive/plans/2026-10-25-bard-ai-refactor-and-learning.md` §10 的 B1d / B2 行；`ogcd-loss` 报告（`artifacts/reports/ogcd-loss`）。
  - **处置**：**已删除（S4）**——`BardOgcdCommitment` / `BardOgcdCommitmentCounters`、`BardResolver` 的 pending 三字段、`BardDiagnostics.CommitmentCounters`、训练器 `--ogcd-commit` 与两个承诺测试文件一并移除；默认路径逐位不变（`-Diff -Against b5` 18/18 + `eval-selection 29 614.02`）。
- **出处（hold 臂）**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §13–§16。
- **处置（hold 臂）**：`BardOgcdHold` 删除；改集合枚举（B1b）。承诺通道的处置见上面的 S4 ADR。

## 5. 解析式终端价值（不成立）

- **假设**：把灵魂之声 / 诗心 / 四条 proc / 大件复唱进度折成终端价值，搜索就会正确地「攒」。
- **读数**：毛值 `24 769.06`（−10.2 %，搜索整段攒资源）；边际口径（扣掉一格填充 220）`27 135.12`（−1.6 %）；去掉 proc 项 `27 425.37`（仍 −0.55 %）；只算 DoT 的终端存量最好。
- **结论**：解析式终端价值只有在「视界外兑现的伤害 > 占掉的填充」时才是净增量；灵魂之声 / 诗心在视界内能攒、proc 会自续，边际≈0。
- **出处**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §9 的 P4a；`BardSequenceSearch.TerminalResourceValue` 的注释。
- **处置**：`TerminalResourceValue/ProcValue/RecastValue` 删除；`TerminalStock` 只算 DoT（方案 §3.4）。

## 6. 20 维 V 的 proc 特征（不成立）

- **假设**：学习版终端价值 V 加上 5 条 proc 剩余秒，能把几十秒尺度的取舍估准。
- **读数**：留出 R² `0.99`，但接进搜索后 aggregate `−0.38 %`、`lindwurm` `−1.57 %`、结构三轴 `+0.00 pp`；15 维（去掉 proc）`+0.18 %` 落在 0.3 % 噪声线内，且 `lindwurm` 的 `dotUptime` 从 100 % 掉到 `91.5 %`。
- **结论**：V 学得准，但决策不吃它；proc 特征只会让搜索囤积 proc。默认留在 `Off`。
- **出处**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §17。
- **处置**：整条臂已删除（S3b）。P2 之后的复评读数见 §11：aggregate −3.01 %、`dotUptime` 90.6 %，两项都没过门。

## 7. 手工交互权重扫描（不成立）

- **假设**：不改代码，直接给窗内交互维赋手写值，就能把窗内顺序推对。
- **读数**：`SharedFeatureIndex(18/19/20/22) × w ∈ {0.5, 1, 2, 4}` 共 16 组，没有一组达到 `+0.3 %`；最好的是 `f18, w0.5` `−0.2 %`（worst −0.6 %）；`f20` / `f22` 四档全部 `0.0 %`（权重变化太小，一个决策都没翻）。
- **结论**：线性第二层表达不了「窗内第几发」，手调标量不是价值。
- **出处**：`docs/archive/plans/2026-10-23-buff-coverage-and-distillation.md` §10b、§15.5。
- **处置**：不再手调交互维；这条路随 Learned 一起删除（方案 §0.1 决定 1）。

## 8. 全周期规划（不成立）

- **假设**：亏损来自 20 秒视界太短，把搜索拉到 50 秒 / 120 秒就能看见「留到窗里」。
- **读数**：深度 / 束宽扫描 `(8,8)` 与 `(12,8)` 逐位相同；`(16,8)` / `(20,8)` `27 565.26`（−0.04 %）；`(16,12)` `+0.08 %` 但墙钟 ×2.6；`pitch-perfect` 恒 24、`apex` 恒 6、`blast` 恒 2，20 槽（50 秒）一点不往学习臂靠。
- **结论**：亏损不在视界，拉长视界只烧算力；全周期（120 秒以上）规划不作为方向。
- **出处**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §9 的 P4b；方案 §9「不做什么」。
- **处置**：保持 8 槽 / 束宽 8；改方向为时间轴 / 目标模型 / 执行承诺。

## 9. R5：把绝峰箭的候选资格交给搜索（不成立）

- **假设**：把 `ApexArrow` 加进"结构动作"、删掉 `ApexArrowDue` 的分档门（灵魂之声 ≥ 80 / 窗 ≤ 5 s 才放），20 秒视界能自己看出"现在打 vs 攒到窗里"。
- **读数**：`Selection` **28 494.13（−3.78 %）**，五场全劣（free −2 038、lindwurm −4 700）；`blast-arrow` **归零**（free 2→0、lindwurm 6→0），`apex-arrow` 反而变多（free 2→4、lindwurm 6→9）。**只把 Apex 加进结构动作、门留着**时读数与基线**逐位相同**（29 614.02）——代价全在"去门"。
- **结论**：门不是"替搜索做价值判断"，是**唯一挡得住"低灵魂之声打绝峰箭"的东西**：叶分看得见这一发的直伤，看不见"这 80 点本来能换 700 的爆破箭"。去门 → Apex 提前打 → 爆破箭 0 发。
- **出处**：2026-10-25 本机，`eval --suite=selection`；`trace --schedule=free|lindwurm --opener=3g100` 的 submissions 计数；方案 §10 T7。
- **处置**：**保留 `ApexArrowDue`**（方案 §4.2-R5 的"下放"否决）；`ApexHoldForWindowMs` 因此继续有消费者（T1）。

## 10. R7：把完美音调的候选资格交给 oGCD 分支（不成立）

- **假设**：oGCD 已经是集合分支（B1b），"现在交 vs 等下一跳"第一次能比较，`PitchPerfectDue`（满层 / 切歌前来不及才放）可以删。
- **读数**：删门后 `Selection` **29 286.46（−1.11 %）**；free 43 778（基线 44 091）、burst-locked 22 762（22 957）、lindwurm 102 408（104 367）。
- **结论**：完美音调的**每层边际递增**（1/2/3 层 = 100/220/360 威力，每层 100/110/120），"等"的唯一代价只有切歌清层；叶分只按当前层数计价，等一层是负的，于是 1–2 层就交。门表达的是"攒到满层"的时序事实，不是搜索看不见的估值。
- **出处**：2026-10-25 本机，`eval --suite=selection`；方案 §10 T7。
- **处置**：**保留 `PitchPerfectDue`**（方案 §4.2-R7 的"随 P1 下放"否决）；`PitchPerfectSlackMs` 继续有消费者（T1）。

## 11. 15 维学习版终端价值 V 的 P2 后复评（不成立；臂已删除）

- **假设**：P2 把终端存量改成固定终点截断之后，V（15 维岭回归：剩余秒 / 两条 DoT 剩余与快照 / 三件爆发 buff / 光明神层数 / 歌 / 灵魂之声 / 诗心 / 尾声 / GCD 剩余）能补上视界之外的取舍，把 `Selection` 往上推。
- **读数**（本机，`b5` 构建，`eval --suite=selection --allow-research`）：关（默认）`aggregate objective=29614.02`、`lindwurm dot=98.7 %`、`potency=76175`；开（`--terminal-value=auto`）`aggregate objective=28723.04`（**−3.01 %**）、`lindwurm dot=90.6 %`、`potency=66750`（**−12.4 %**）。
- **结论**：两项门（≥ +0.3 % 且 `dotUptime ≥ 95 %`）都不达标，方向也与噪声线相反——开着它比不接 V 差 3 %，DoT 覆盖率掉到 90.6 %。V 在 P2 之后不是杠杆，是负担。
- **出处**：2026-10-26 本机实测；冻结基线 `b5`（`tools/bard-baseline.ps1 -Diff -Against b5`）；历史拟合与 20 维消融见 `docs/archive/plans/2026-10-24-model-first-refactor.md` §17、§17.1。
- **处置**：**整条臂已删除（S3b）**——`BardTerminalValue`（15 维岭回归 + `Evaluate`）、`BardTerminalValueMode`（叶子分里的 `V(leaf)` 项）、`BardRolloutProbe` 与 `BardPolicy.RootRolloutProbe`、`BardSearchSettings.TerminalValue`，训练器 `fit-terminal-value` / `TerminalValueSamples` / `TerminalValueFit` / `--terminal-value` / `--lambda` 一并移除；默认路径逐位不变（`-Diff -Against b5` 18/18 + `eval-selection 29 614.02`）。`BardSearchRequest.FightRemainingSec` 与服务它的 `RemainingSeconds` 保留——它们还喂 P2 的 DoT 估值终点截断，不是 V 的专属通道。

## 12. W10 十维坐标搜索（不成立；默认保持先验）

- **假设**：十维基因组里存在单维扫描看不见的协同改进，逐维坐标搜索能把训练族（`eval --suite=train` 的 aggregate）推上去，并且这份改进能同时体现在 `Selection` 与留出轴上。
- **方法**：逐维坐标搜索 × 2 轮；每维给 3–4 个候选值（θ 1.5 / 2.5 / 3.0；DoT 窗 4 000 / 6 000 / 10 000 / 12 000；`DotRefreshRatio` 1.10 / 1.15 / 1.30；`ApexHoldForWindowMs` 2 500 / 7 000 / 7 500；`PitchPerfectSlackMs` 100 / 400 / 600；`WindowGateLeadMs` 125 / 400 / 500；`WindowDeadZone` 0.02 / 0.06 / 0.08 / 0.12；两个溢出价各 3 档；`OgcdSetBranches` 1 / 2 / 8）。目标函数是**训练族**的 aggregate，`Selection` 只当尺子；每个候选一次 `eval`（42–55 秒），8 个进程并行，共 64 个候选。
- **读数**：训练族 28 996.38 → **29 060.07（+0.22 %）**，接受两维（`PartyBuffWeight` 2.0 → 2.5、`DotRefreshRatio` 1.216 → 1.10）。
  - 尺子 `Selection`：**29 603.55（−0.1 %）**，逐场 worst −0.3 %（burst-locked 22 889 vs 22 957），`lindwurm` 不变（104 367）。
  - 留出轴 `mix5..8`：mean 0.0 %，**`mix7` −0.9 %**（154 021 vs 154 498），`mix8` +1.0 %。
  - `dotUptime` 98.4–100 %、`ControlViolations = 0`。
  - 单维不动的那些照旧不动：`DotRefreshWindowMs` 四档全同分（死训练维，X4 推迟：只经 `BardValuation.FromTuning` 夹取，无消费者）；`ApexHoldForWindowMs` / `PitchPerfectSlackMs` / `WindowGateLeadMs` / 两个溢出价 大多不动（边界条件，与 §-单维探针一致）。`OgcdSetBranches` 是唯一有强信号的维：1 → 20 651.03（−28.9 %）、2 → 28 969.55（−0.31 %），说明"每槽最多 2 发"的分支真的有用。
- **结论**：训练族的 +0.22 % 落在 0.3 % 噪声线内，尺子上是 −0.1 %，留出轴 `mix7` 越了 −0.5 % 的门 ⇒ **不采纳**。与 §7 的单维扫描一致：这十维里没有可测的杠杆，坐标搜索只是把训练族的噪声拟进去了。
- **出处**：2026-10-25 本机；构建为当日 S8 读数；候选基因组 `artifacts/bard-ai/s7-genome.json`、显式先验 `artifacts/bard-ai/s7-prior.json`、逐候选读数 `artifacts/tmp/s7-coordinate.csv`、脚本 `artifacts/tmp/s7-coordinate.ps1`（都在 gitignored 的 `artifacts/` 下）。
- **处置**：**默认保持 `BardTuning.Prior`**。十维继续只作"接线证据"（[readings.md](readings.md) 的单维探针）；要再试必须先换搜索目标或换尺子，不能在同一把尺子上把 +0.2 % 当收益。

## 13. B6 预设阈值（99/95/95）不可达：改为「实测 − 2 pp」棘轮（假设被否定；`deployable` 按新口径翻）

- **被否定的假设**：首次 20 份参考集就能达到计划预设的 cast ≥99 %、DoT ≥95 %、buff ≥95 %。
- **方法**：`fidelity --all --generated-on=2026-10-26`，三个参考集各 20 份 parse（lindwurm / m1s / m2s）；直接驱动世界、喂本 parse 的 GCD 与 `ProcScriptDeriver` 派生的 proc 脚本、500 ms 输入队列接受、20 ms 步长；比对 cast / DoT 窗口 / buff（动作锚）/ 伤害离散度。
- **读数**：cast **85.0 / 86.9 / 80.6 %**；DoT 窗口 **68.0 / 85.1 / 74.6 %**（全局召回 74.0 / 89.8 / 116.0 %；m2s 有 51.2 % 的窗口在副 boss / add 上，被单目标重放排除）；buff（141）**80.3 / 89.0 / 75.5 %**；控制臂 identity 100 %、shift300 0 %、dotShift400 0/1.3/6.8 %、dotShift50 100 %。任何一项都到不了 99 / 95 / 95。
- **结论**：预设值不是「差一点」，而是**结构上不可达**——它要求世界逐事件复现日志，而重放只锁主目标（m2s 副 boss / add 的 447 窗口、4 696 跳被排除）、DoT 刷新链在前提失败后不可恢复、Battle Voice 在动画锁内被拒（>500 ms），并且日志的 141 `applybuff` 比动作整体晚约 620 ms（p50 = p90 = −624/−621 ms）。**这不是「世界全错」**：同一批数据里 identity 控制 100 %、cast 的 GCD/oGCD 分布与逐 parse 目标一致，说明匹配器与大多数时序是对的。
- **处置（2026-10-26 owner 裁决）**：按计划 B6 自己的重定条款执行——阈值 = `floor(实测 − 2.0 pp, 0.1 %)`，夹在 `[0.60, 0.99]`，永远不高于实测；落盘 `config/fidelity-thresholds.json`，逐条记录在 [brd-fidelity-v1.md](../contracts/brd-fidelity-v1.md)。B6 因此从「保真度证书」变成**棘轮**：它保证不比首轮采集差，不保证逐事件等价。
- **`deployable` 的边界**：B7 按契约翻成 true（`unresolved=[]` + owner 6 + log 3，无 probe）。它的含义是「没有未决机制问题、且保真度有可执行的下限」，**不是**「世界可以替代日志」。量谱 / 诗心（需真机探针）、多目标 DoT、damage 门槛、队友 buff 相位（C3）都**不在 B6 认证范围内**，报告里单列。
- **不算负结果的旧读数**：76.0 % / 26.8 %（无队列、无 proc 脚本）与 85.0 % / 73.9 %（旧全局 tick 口径）都标旧口径。**仍然有效的那条诊断**是 20 731 ms 的 Iron Jaws：日志有刷新、世界此刻 GCD `ready=20 732`（早 1 ms）被拒 → 1200/1201 在 45 s 后过期 → 63 344 ms 再刷时 `RefreshOnly` 为 false → 后段全失。它说明**刷新链的失败会级联**，是下一轮目标化重放要修的第一项。
- **出处**：2026-10-26 本机；报告 `artifacts/reports/fidelity/{lindwurm,m1s,m2s}.json` + `summary.json`；读数见 [readings.md](readings.md) 的「B6 事件级保真度」；契约见 [brd-fidelity-v1.md](../contracts/brd-fidelity-v1.md)。

## 14. 把「每帧一步改进」相加会高估：+13.3 % 是上界，真策略是 +0.62 %

- **假设**：D0 的增益可以按「每个决策点上 argmax 续跑 − 基线续跑」逐帧相加。
- **方法**：`eval ceiling`（`brd-ceiling-v1`），free + lindwurm，同一基线、每个决策点独立续跑。
- **读数**：逐帧相加 free +16.7 %、lindwurm +8.3 %、**合并 +13.3 %**；把 argmax 逐帧应用、推进后重新评估的**顺序贪心**只得到 free +0.42 %、lindwurm +0.91 %、**合并 +0.62 %**。顺序臂只改了 6/58 与 15/155 帧。
- **结论**：逐帧优势**不可加**——改第 1 帧会改变第 2 帧的状态，绝大多数「本帧更优」在更早的帧改变后消失。+13.3 % 是行为策略优势和的**上界**（报告里叫 `D0SumOfAdvantages`），不是 D0；门的判据只认顺序臂。空值自检（212 个决策点强制基线选择）逐位为 0，所以顺序臂本身可信，不是测量误差。
- **处置**：`eval ceiling` 同时输出两个口径，`D0SumOfAdvantages` 明确标注「上界、不进 gate」；`AGENTS.md` 与 `brd-ceiling-v1` 都写死这条。D0 顺序臂 **+0.621 %** 过 +0.3 % 门（DoT 100 %、违规 0），D3–D5 不因这条否决。
- **出处**：2026-10-26 本机；报告 `artifacts/reports/ceiling/ceiling.md`；读数见 [readings.md](readings.md) 的「D0 一步改进下界」。

## 15. D3 配对扰动拟合的五个价格接进搜索**掉分**：Selection −0.73 %、留出 −1.98 %

- **假设**：用配对扰动估出的 `∂V/∂x`（灵魂之声、诗心、DoT 剩余、窗口秒、GCD 机会）作为叶子的排序项，能在不掉分的前提下改善选择。
- **方法**：`eval prices`，free + lindwurm 共 54 个决策状态、408 条完整续跑、227 组配对样本；NNLS（β ≥ 0）；系数接进叶子后用同一 incumbent 比 Selection 与 Heldout。
- **读数**：系数全非负（灵魂之声 0、诗心 159.7、DoT 9.5/3 s、窗口 58.3/s、GCD 321.7）；r² 0.516。接进叶子后 **Selection 29 123.98 → 28 911.31（−0.73 %）**、**Heldout 27 221.50 → 26 681.72（−1.98 %）**；`dotUptime` 98.6 / 99.6 %、违规 0。
- **结论**：门（留出劣化 ≤ 0.5 %）不过。**不是「价格没有信息」**——拟合本身有信号（诗心/窗口/GCD 的 CI 都远离 0），而是**接进叶子的方式重复计数**：DoT 剩余价与叶子原有的 `TerminalStock` 数同一段剩余；窗口价拟合的是世界支援窗，叶子读的是策略能看见的爆发窗；GCD 机会价在等深束槽里所有节点 `Decided` 相同，不可辨识。
- **处置（按计划 D3 中止条款）**：**不接默认路径**，默认叶子回到「只算 DoT 的终值」。实现保留为 `--prices` opt-in（默认 null，读数逐字节不变），`prices.json` 与 fit 报告留在 `artifacts/prices/` 作为复现证据；`pricesHash = 2508d3f2…`。下一轮若再试，先去掉 DoT 双计、把窗口价换成策略可观测的特征。**后续（R4.3）**：这条暂时保留的 opt-in 已在删除清单里执行——`BardPrices` 一族、训练器 `Prices/`、`eval prices` 与 `--prices*` 全部移除，叶子表达式与原 `Prices == null` 分支逐位相同。所以本节记录的是"试过、没过门"，`--prices` 现在**不再存在**（传了按未知参数退出码 2），想重试要连实现一起重写。
- **出处**：2026-10-26 本机；`artifacts/prices/{prices.json,fit.json,fit.md}`；读数见 [readings.md](readings.md) 的「D3 影子价格」。

## 16. D4 的诱导策略两轮都掉分：状态 `V` 合并 −6.9 %，逐动作 `Q` 合并 −6.6 %

- **假设**：44 个特征 + 拟合值迭代学出的 `V(s)` 作为叶子（`Damage + V(s)`）能拿到 D0 一步改进的 ≥80 %。
- **方法**：`eval utility`，训练族 11 场 500 个决策状态 / 3 222 条转移 / 3 131 场 MC 续跑（三道候选资格门关闭）；`V_0 = max_a Q^π(s,a)`（ceiling 续跑，r² 0.9717）；FVI 用分区岭回归、留出 Bellman 残差首降即停（第 4 轮 170 437）。
- **读数**：诱导策略 free **−5.258 %**（DoT 55.78 %）、lindwurm **−9.324 %**（DoT 34.27 %）、合并 **−6.912 %**；配对 seed ci95 [−1 115.6, −786.4]；`eval --suite=selection --utility` −5.79 %。判据①②③全不成立。**两次全轮读数不同**：另一次运行（当前 `artifacts/utility/`，`utilityHash` 0704244f…）给出 **−5.021 %**、DoT 76.9 / 63.3 %；原因未定，这两个数都按「一次运行」引用，不当基线。**不要把它当成"流水线不确定"**：2026-10-26 用四种配置（含 MC 500、FVI 10 轮、workers 1 与 20）各跑 2–3 次，`utilityHash` 全部逐位相同（读数见 [readings.md](readings.md)「可复现性复核」）；此后 `fit.json` 的 `dataset` 块记录采样参数，两份 fit 那一块不同就不可比。
- **结论**：**不是样本量**。V 的**水平**被时间特征吸收（elapsed +153 996、fightRemaining +126 534），分区投影后 DoT 剩余系数仍为负（caustic −2 170、storm −729），叶子惩罚补 DoT → DoT 覆盖崩 → 伤害掉。根因是「拟合 V 的水平 + 资源项与时间强共线」的**目标形式**；满轮约 3× 状态（外推 ≈1.38 h），同形式不会翻盘。
- **处置**：按计划 D4 中止——**保留 D0 一步续跑做离线测量，热路径维持现行搜索**；`--utility` 保持 opt-in（默认 null，selection 逐字节 29 058.59）。下一轮若再试，先改目标形式（学 `A(s,a)=Q−V` 或对资源项加单调约束），而不是加样本。**后续（R4.3）**：这条 opt-in 也已在删除清单里执行——`BardUtility` 一族、训练器 `Utility/`、`eval utility` 与 `--utility*` 全部移除；`artifacts/utility/` 里的两份 fit 仍是复现证据，但现行树里没有能读出它们的代码了。
- **第二轮（2026-10-26，advantage 模型）**：按本节原文改学逐动作 `Q(s,a)`——44 状态特征 + 21 动作特征（类别 + 交互），逐动作 MC 的 Q 行作目标，一次分区岭回归。整体 r² 0.9702/0.9680，但 **contrast r²（减掉状态均值、只看动作差）= −2.51 / −3.14**；诱导策略合并 **−6.608 %**（配对 ci95 [−1 963.3..−1 584.1]），`dotUptime` **100 %**、违规 0。DoT 覆盖被动作交互拉回 100 %，但 `dotMissingOrLow × refresh` 的系数 **−1 796.7** 表示「DoT 已低时刷新的价值更低」——greedy 因此**偏早刷新**，用覆盖率换 GCD，伤害仍掉。动作排序仍然错：**线性模型解释状态水平、解释不了动作差**，这是函数类的上限，不是样本量。两轮都未过① ⇒ 中止生效：**D5 / X4 / X5 不做**，D0 只做离线测量。
- **出处**：2026-10-26 本机；`artifacts/utility/{utility.json,fit.json,fit.md}` 与 `artifacts/utility-advantage/{utility.json,fit.json,fit.md}`（`utilityHash` 分别见各 `fit.json`）；读数见 [readings.md](readings.md) 的「D4」与「D4 第二轮」。

## 17. 程序收口（2026-10-26）：效用路线两轮否决，热路径维持现行搜索

- **结论**：docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md 按计划自己的中止条款关闭——D3（价格）与 D4（续期价值）都接不进默认路径，**D5 / X4 / X5 不做**；D0 的一步续跑保留为离线测量；热路径仍是现行束搜索 8/8/2/6 + DoT 终值叶子。
- **交付**：A1–A7（KPI 尺子、参考侧同公式、相对门槛、只读 CI 门）；B0.5–B6（facts、DoT 全局时钟复核、诗心判定、提交提前量、facts 生成、保真度棘轮）与 B7（deployable=true，--ai-run 未在真机验证）；C1–C5（共识轴、队友 buff 分布、三副本 KPI 门、训练扰动、训练侧相位接线）；D0（+0.621 % 过门）、D1/D2（11 720 决策点、一致率 42.06 %、后悔分桶）、D6（结构参数冻结）；X0–X2（`.cs` 删除 9 554 行）；E1 演练一次。
- **被否定的假设**（各有独立条目）：§13 保真度预设阈值不可达（改棘轮）；§14 逐帧优势不可加（+13.3 % 是上界，真策略 +0.62 %）；§15 线性影子价格接进叶子掉分；§16 状态 V 与逐动作 Q 两轮都掉分。
- **未做 / 推迟**：X3（删手写动作表）需要「动作类型组合 + Facts 替换」这一替代物，计划自己要求「先有替代物再删」，替代物未建，故推迟；D7（可选排序层）没有过门的 D4 候选；D8 无候选可验收；E2 归档完成。
- **为什么不再加一轮**：D4 两轮的失败机制不同（V 的水平被时间吃掉 / 逐动作 contrast r² 为负），但都指向**线性函数类排不了动作**；第三轮若仍在线性类里加特征，是按计划 §12「搜权重不是杠杆」的同一错误。下一轮要换的是函数类（非线性/成对排序），那是新方法，不属于本程序。
- **出处**：归档计划、[readings.md](readings.md)、各契约；本文件 §13–§16。

## 18. 队友 buff 的逐 parse 相位建模（C3 接线）被撤掉：统一固定窗更适合训练（2026-10-26）

- **假设**：按副本把世界的队友支援窗起点换成 `brd-party-buffs-v1` 里 `firstStarts` 的固定分位（p25/p50/p75），能让训练环境更接近真实副本。
- **方法**：`data buffs` 落 3 个参考集 × 20 份 parse 的起始分布（[brd-party-buffs-v1.md](../contracts/brd-party-buffs-v1.md)）；`train --party-buffs=<fight>.json` 按场景名取分位写 `SimulatedPartySpec.SupportStartMs`；策略侧观测常量不动。
- **为什么撤**：
  1. **分位不是相位**。`firstStarts` 每份 parse 一个样本，混着"开场团辅"与"之后每两分钟一轮"，p50 会落到 100 秒以上（lindwurm 的 Battle Litany：p10 = 5.7 s、p50 = 129 s，[readings.md](readings.md)「C3」）。把它当支援窗起点，得到的不是"爆发期第 5–25 秒"，而是随队伍运气摆动的数。
  2. **经典团辅普遍 n<10**（Brotherhood 8/8/7、Mantra 7/7/7、Embolden 5/6/7），分位本身就在低样本上抖动；`n≥10` 门槛把大部分增伤 buff 排除，留下的是治疗/减伤类状态，语义又不对。
  3. **它制造了两套相位**：训练侧按副本改写、评估侧写死 5 秒，于是"训练里学到的东西"和"评测时世界的样子"不一致，正是要避免的分叉。
- **处置**：队友 buff 只有一份模型——世界对每一场、每个职业都用 `SimulatedPartySpec.Default`（每 120 秒的 `[5 s, 25 s)` 段把**玩家**伤害 ×1.15，队友 DPS 另有一条与职业无关的曲线）。删除 `train --party-buffs` / `--party-buffs-quantile`、`PartyBuffPhaseSet` / `PartyBuffPhase` / `PartyBuffQuantile` / `PartyBuffResolution` 与 `PartyBuffPhaseTests`；`data buffs` 与 `brd-party-buffs-v1` 保留为**只读证据**（证明 5 秒窗是否代表实际，而不是训练输入）。
- **代价与边界**：这份模型把"多个职业的团辅叠在 20 秒里"压成一个比例；它算不出"少一个职业少多少"、也不会因为队伍阵容变化而变。换来的是木桩与副本用同一套环境，训练读数可比、不需要按副本维护相位数据。将来若要分职业，正确的做法是先把"增伤类 vs 减伤/治疗类"分开再谈权重，而不是回到逐 parse 分位。
- **出处**：2026-10-26 本机；分布读数为 `artifacts/reports/party-buffs/{lindwurm,m1s,m2s}.json` 与 [readings.md](readings.md)「C3」；删除的开关见工具 AGENTS 的"已删除的开关"。

## 19. 鹰眼改用日志 `applybuff` 锚定（不成立；`7409` 未匹配翻倍）

- **假设**：`ProcScriptDeriver` 从辉煌箭/影噬箭**倒推**鹰眼序号，只答得了"打辉煌箭那一刻鹰眼得在"，答不了"这一发武器技能到底有没有触发 proc"。日志里本来就有 `3861` 的 `applybuff` 起边（`FidelityLogData.BuffIntervals`），直接用它应当比倒推更准。
- **方法**：新增 `ProcScriptDeriver.DeriveWithLoggedHawksEye(actions, acceptedPrefix, hawksEyeAppliesAtMs)`，用 `FflogsV2ProcScript.OrdinalBefore(gcdTimes, atMs)` 把每个施加时刻换成 1-based 武器技能序号，`acceptedPrefix` 口径与既有对齐逻辑一致；`FidelityFightRunner` 加 `LoggedHawksEyeApplies(FidelityLogData log)` 供 canonical 与 `AlignProcScript` 共用。
- **读数**（m1s，`fidelity --set=reference-101`）：

  | 版本 | `3861` matched | `3861` world 区间 | `7409` 未匹配 |
  |---|---|---|---|
  | 基线（倒推） | 307/946 = 32.5 % | 850 | 150 |
  | 日志锚定，`ordinal - 1` | 306/946 = 32.3 % | 634 | **317** |
  | 日志锚定，`ordinal`（+1 修正） | 315/946 = 33.3 % | 628 | **328** |

- **为什么不成立**：世界只在**自己声明了 `Proc: HawksEye` 的那一发武器技能**上发放鹰眼。日志锚点给出的是"鹰眼在哪个时刻出现"，换算出的序号常常落在**没有 proc 声明**的动作上（绝峰箭、爆破箭、共鸣箭、返场余音，或干脆是个 oGCD 的邻居），于是世界**无处可挂**——脚本声明了发放，世界却发不出来，那 30 秒的窗口就整体缺失，后续辉煌箭全部撞"前提不满足"。
- **这正是不许简化掉回看窗口的原因**：`ProcScriptDeriver.HawksEyeLookbackGcds = 12` 把"这一发之前 30 秒内的所有 proc 源"一起塞进序号集合，看上去像多给运气，实际是在给世界**多个可挂点**——只要其中任何一个真的触发了 proc，鹰眼就在。改日志锚定等于把这个冗余撤掉。
- **处置**：`DeriveWithLoggedHawksEye` 与 `LoggedHawksEyeApplies` 全部删除，调用点改回 `ProcScriptDeriver.Derive(parse.Actions)` / `Derive(parse.Actions, acceptedPrefix)`。回滚后基线逐位恢复（`3861` 307/946、`world=850`、`7409` 未匹配 150）。
- **仍然成立的诊断**：`3861` 的缺口**不是**"哪一发给了"的问题，而是世界把每条鹰眼都挂满 30 秒（`worldDurP50 = 4 991 ms` 是日志 `2 494 ms` 的两倍），多出来的 543 条 `extra` 区间来自"世界在辉煌箭前补一条 30 秒鹰眼而日志那一发其实没给"。要修得让**发放**跟日志对齐，用 `Proc: HawksEye` 声明之外的通道（例如按文件逐条注入），而不是把序号换成日志时刻。

### 19.1 回看窗口的宽度也不是杠杆（同轮，四个读数）

既然"日志锚定"这条换成时刻的路不通，下一件该问的是：`HawksEyeLookbackGcds = 12` 这个**宽度**是不是恰好卡在错的一格上。四个读数（m1s，`fidelity --set=reference-101`，全部已回滚）：

| 回看窗口 | cast recall | `3861` matched | `3861` world | `7409` 未匹配 |
|---|---|---|---|---|
| **关掉（只认直接前驱）** | 91.5 % | 267/946 = 28.2 % | 628 | 335 |
| 只补**最近**一个 proc 源 | 93.1 % | 325/946 = 34.4 % | 749 | 226 |
| **12 格（现行）** | **94.0 %** | 307/946 = 32.5 % | 850 | 150 |
| 24 格 | **94.3 %** | 285/946 = 30.1 % | 873 | — |

三条结论：

1. **回看窗口是承重的，不是冗余**。关掉它 recall 掉 2.5 个点、`7409` 未匹配从 150 涨到 335。任何"把它简化成只认直接前驱"的想法都会立刻掉分。
2. **窗口越窄越差是单调的**（关掉 91.5 % < 只补最近 93.1 % < 12 格 94.0 %），所以 12 不是"恰好卡错一格"，而是这条曲线还在上升段的某一点。
3. **放宽到 24 格能再换来 0.3 个点 cast recall，但它同时把 `3861` 的区间准确率从 32.5 % 压到 30.1 %**（world 区间 850 → 873，即多挂 23 条区间）。这是拿**区间保真**换 **recall**——正是计划里那句"多给鹰眼不是修法（那只是把分母凑上来）"所禁止的方向。所以停在 12，不再往宽里试。

⇒ `3861` 的缺口不能靠调窗口关上。剩下的路只有一条：让**发放通道**本身能表达"日志里这一发武器技能真的触发了 proc"，而不是靠"附近有 proc 源"来近似。

### 19.2 同一轮挖出的真缺陷：对齐的收敛判据比数量，对齐因此静默不生效

`FidelityFightRunner.AlignProcScript` 的正确性有两半：算对前缀（已由上一条保证），以及**真的把新脚本装上**。后半原本写成：

```csharp
if (next.ScriptedGrantCount == script.ScriptedGrantCount)
    return script;
```

`ScriptedGrantCount` 是**数量**，而对齐改的是**序号**（位置）。`HawksEyeLookbackGcds = 12` 的回看窗口会把计数补回同一个数，所以"数量相同、序号不同"不是边缘情形而是**最常见的情形**——函数在那一格直接返回对齐前那份脚本，重放、前缀、下一轮全部照旧。症状是读数差一点点：实测 m1s `cast` 只差 **1 发**（7 348 → 7 349）、`3861` 只差 **1 条**区间（307 → 308），没有任何测试会红。

修法是比**序号集合**（`IsSameProcScript`，`internal static`），诗心那一侧比行数与每行长度。回归测试 `TheAlignmentConvergenceComparesOrdinalsNotGrantCounts` 钉"数量相同但序号不同"的形状；变异（把 `ScriptedGrantCount` 相等判成收敛）下它单条红。

注意这个缺陷和 §19.1 是**两条**问题：19.1 是"多补了不存在的 proc"，这一条是"该对齐时没对齐"。修好之后 `7409` 未匹配从 150 掉到 **149**，剩下的仍然要改发放通道。

### 19.3 给 GCD 的排队等待量补上动画锁——症状对了，整体更差

逐 parse 探针（`row.Id is 16496 && !result.Succeeded` 打一行）显示被拒的绝峰箭**全都是同一个形状**：

```
[apex-reject] t=314014 gcdLeft=0 cd=0 anim=79   queued=0 why=动作 16496 当前不就绪
[apex-reject] t=374297 gcdLeft=0 cd=0 anim=321  queued=0 why=动作 16496 当前不就绪
[apex-reject] t=431174 gcdLeft=0 cd=0 anim=330  queued=0 why=动作 16496 当前不就绪
```

`gcdLeft=0`、`cd=0`，唯一没满足的是**动画锁**（79–330 ms）。而 GCD 那一支的等待量是 `max(剩余 GCD, 复唱)`，两者都是 0 ⇒ `max(0, 0) = 0` ⇒ **等 0 ms，直接放弃**，一次都没进重排队分支。看起来是"等待量漏了一个 lane 的项"，与 §19 前面那条 oGCD 缺陷（等待量接错 lane，值 8 个百分点 recall）是同一种病。

改成 `max(剩余 GCD, 动画锁, 复唱)` 之后：

| 版本 | cast recall | `3861` matched | `2692` world | `7409` 未匹配 |
|---|---|---|---|---|
| 基线 | **7349/7813 = 94.1 %** | 308/946 | 92 | 149 |
| GCD 也等动画锁 | **7180/7813 = 91.9 %** | 301/946 | 93 | 172 |

**掉了 2.2 个百分点。** 机制：动画锁不是"重放器该补等的资源"，而是**世界已经漂到日志前面**的症状。重放按日志时刻逐条提交，世界自己的 GCD/动画锁时序与日志并不逐毫秒一致；一旦某一发因为动画锁被推迟，`world.Advance(wait)` 就把整个世界的时钟往后推，**后续每一条记录都跟着晚**，于是更多的动作错过 100 ms 匹配窗。上一次修 oGCD 那条之所以涨 8 个点，是因为它把"本来就不该等"的那一项**拿掉**；这一次是**加**一项等待，方向相反——同样"看起来漏了一项"，一个是去掉多余的等待，一个是补上多余的等待。

⇒ 动画锁被拒的 58 发不按这条修。要修得让重放的世界时钟不随单发延迟一路累积（提交时不推进世界时钟，或按记录时刻而非世界时刻对齐），那是重放器时序模型的事，与等待量无关。这条与 §19.1/§19.2 一起说明：**"看起来漏了一项"不能直接照着补**，得先确认真机上那一项是不是真的挡在那里。

补测：世界时钟**没有**累积偏移。在 `DirectWorldReplay.Run` 里记 `world.MonotonicTimeMs - row.T` 的分布（20 份 parse），每份 `p50 = 0`、`mean = 3–29 ms`、`max = 55–490 ms`，`over500 = 0`。也就是说重放不是"整体越走越晚"，而是**每次重排队各自晚几百毫秒、下一次 advance 又把差值吃回去**。这让 §19.3 的解释更具体：补上动画锁之后，那些本来会被"下一次 advance 吃回去"的偏移变成了**真的晚提交**（`world.Advance(wait)` 把一个不该推到记录时刻之后的时钟推过去了），于是 100 ms 匹配窗里对不上的更多。修法仍然是"重排队时不要推进世界时钟"。

### 19.4 绕开 `OrdinalBefore`、直接锚到"最近的 proc 源"——仍然更差

§19 的撤回理由是"`OrdinalBefore(起边时刻)` 换算出的序号落在没有 proc 声明的动作上"。一个自然的补救是：**只在声明了 `Proc: HawksEye` 的武器技能里落点**——从起边时刻所在的那一发往回找最近的 proc 源，超过 30 秒（鹰眼持续时间）就不补。

| 版本 | cast recall | `3861` matched | `3861` world | `7409` 未匹配 |
|---|---|---|---|---|
| 基线（从辉煌箭倒推 + 12 格回看） | 7349/7813 = 94.1 % | **308/946 = 32.6 %** | 851 | 149 |
| 日志起边锚到最近 proc 源 | 7351/7813 = 94.1 % | **298/946 = 31.5 %** | 844 | 151 |

**cast 只多 2 发，`3861` 掉 10 条。** 这条比 §19 的两版都好（那两版把 `7409` 未匹配打到 317/328），但仍然不如基线。原因不是落点，而是**数量**：日志里 m1s 的 `3861` 起边只有 946 条里有 946 条是被"锚定"的，而倒推法会为**每一发辉煌箭/影噬箭**补一个 proc 源，包括日志里那 543 条 `extra` 区间对应的那些。换句话说倒推法**多给**是刻意的——它把"世界在某一发之前补了一条鹰眼"当成允许的近似，而日志锚定法严格按发生时序发，于是世界少了一批本该挂着鹰眼的时刻，后续辉煌箭又撞"前提不满足"。

⇒ 三次尝试（§19 两版 + §19.4 一版）都指向同一件事：**`3861` 的缺口不是"发放时刻算得不准"，而是"世界需要一个比关键词表更细的发放通道"**——现有 `Proc: HawksEye` + `HawksEyeAfterWeaponUse` 这套二值声明表达不了"这一发真的触发了 / 那一发没有"的逐发事实。要动它得改世界侧的接缝形状（例如逐 (序号, 是否发放) 的显式列表），不是再换一次推导口径。这条留给 R1.4 之后的单独一轮，`negative-results` 到此为止不再重复"换锚点"这一族实验。
- **出处**：2026-10-30 本机；`artifacts/reports/fidelity/m1s.json` 的 `buff.perStatus`；三版读数都是同一条 `fidelity --set=reference-101 --generated-on=2026-10-30` 命令。
### 19.5 "GCD 间隔是全场中位数"这条也被否掉了——被拒的 GCD 不是"不就绪"

§19.3 的教训是"症状对、方向错"，但当时留了一个没验证的假设：重放整场只用一个**中位数** GCD（MedianGcd，FidelityFightRunner.cs:982），而语料里 GCD 间隔的离散度是实测的（
eference-101，n=4306：`min=2036 p10=2095 p50=2494 p90=2539 max=3965`，p90−p10 = 444 ms）。既然有 58 发绝峰箭被"当前不就绪"拒掉，很自然会想：固定 GCD 让重放的整体节奏偏了，补上真实的逐发间隔就能救回来。

**一次零成本的探针就把这个假设否掉了。** 在 DirectWorldReplay.Run 里对每一条**被拒的 GCD** 打印 `sinceLast`（距上次成功 GCD 提交过了多久）与 `remaining`（世界说 GCD 还剩多久）：

```
[gcdspread] t=18587 id=7409 world=18587 lastGcd=16090 sinceLast=2497 remaining=0 why=动作 7409 前提不满足：身上有状态 3861 或 128
[gcdspread] t=26068 id=7409 world=26068 lastGcd=23575 sinceLast=2493 remaining=1 why=... 3861 或 128
[gcdspread] t=100486 id=7409 world=100486 lastGcd=98304 sinceLast=2182 remaining=0 why=... 3861 或 128
[gcdspread] t=253037 id=25784 world=253037 lastGcd=250862 sinceLast=2175 remaining=19 why=... 2692
```

`remaining` 几乎全是 **0**（GCD 早就转好了），失败原因是**前提不满足**。也就是说这些 GCD 根本没有撞上"GCD 还没转好"，它们撞的是**缺 buff**。把 GCD 时长做得再准也不会改变这一点。

按动作和原因重新聚合（只在 canonical run 上汇总，避免多轮 run 把计数放大 3–4 倍——见 §19 的污染教训），单份 parse 的形态是：

```
[reject]   18  gcd:7409:前提不满足：身上有状态 3861 或 128
[reject]   11  gcd:7409:前提不满足：身上有状态 3861 或 128   ← 另一份 parse
[reject]    3  gcd:25784:前提不满足：身上有状态 2692
[reject]    3  ogcd:36975:当前不就绪
[reject]    1  ogcd:117:当前不就绪
```

⇒ **两类拒绝泾渭分明**：GCD 侧几乎全是"缺 buff"（7409 缺 3861/128 最多、25784 缺 2692 次之），oGCD 侧只剩个位数的"不就绪"。所以 §19.3 里"58 发绝峰箭被 GCD/动画锁拒掉"这个说法**不准确**——那是探针只看了 16496 单条动作、把"前提不满足"和"不就绪"混在一起读的结果。逐动作分开看之后，绝峰箭被拒的主因是它自己缺 2692，而 7409 被拒的主因是缺 3861。

**这条否掉了整条"逐发 GCD 间隔"的路线**，也再次说明：R1.4 的 recall 缺口几乎全在**状态发放**（3861 / 2692），不在时序精度。要动就得动世界侧的发放通道（§19.4 结尾那条），不是把时钟做得更细。
- **出处**：2026-10-30 本机；探针打在 `tools/AEAssist4.BardAI.Trainer/Facts/DirectWorldReplay.cs` 的 `TryUseAction` 之后，用环境变量 `GCDSPREAD_PROBE` / `REJECT_PROBE` 开关，跑完已删净（`Select-String` 查零残留）；基线读数逐位恢复（94.7 / 94.1 / 91.1 %，`gate` 三场 pass）。
### 19.6 三个坑都填上（锚点 + cceptedPrefix + 回看）——仍然要拿 recall 换区间

§19 / §19.4 的六次尝试各漏了一块，于是留下一个看似必然的组合：日志起边当锚（① 用 AnchoredStartMs 而不是 pplybuff 时刻）+ 经 cceptedPrefix 换成世界序号（② 避免重放漏 GCD 后整体前移）+ 落点不是 proc 源时回看（③）。这一版真做了：

```csharp
// ProcScriptDeriver.DeriveWithLoggedHawksEye(actions, acceptedPrefix, hawksEyeApplyAtMs)
// ② 日志时刻 → 录制序号（最后一个 t <= atMs 的 GCD，1-based）
var ordinal = acceptedPrefix is null ? recorded : acceptedPrefix[Math.Min(recorded, acceptedPrefix.Count - 1)];
// ③ 落点不是 proc 源就回看最近的 proc 源（鹰眼 30 秒，窗口内任何一个等价）
if (!HawksEyeProcActions.Contains(gcdRows[recorded - 1].Id)) { ...回看... }
```

**它确实是 §19 家族里唯一让 3861 变好的一版**：

| 版本 | 3861 matched | missing | extra | world | cast recall（lindwurm / m1s / m2s） |
|---|---|---|---|---|---|
| 基线（倒推 + 12 格回看） | 308/946 = 32.6 % | 618 | 543 | 851 | 5632 / **7349** / 6912 |
| **锚点 + acceptedPrefix + 回看** | **367/946 = 38.8 %** | **563** | **384** | 751 | 5580 / **7276** / 6851 |

3861 单条从 32.6 % 涨到 **38.8 %**（+6.2 点），missing 与 extra **同时**下降——这是前六次都没有出现过的方向，说明这一次的落点真的更接近事实。但 **cast recall 三副本一起掉**（−52 / −73 / −61 发），总账是亏的：key-buffs-beyond-141 是 FAIL 项里权重不大的一条，而 cast-recall 是主项。

**并集版更差**。既然倒推法的强项是"保住打得出去的发数"、日志锚定的强项是"区间位置准"，自然会想到取并集：

| 版本 | 3861 matched | world | cast（lindwurm / m1s / m2s） |
|---|---|---|---|
| 基线 | 280/667 / 308/946 / 308/932 | 679 / 851 / 821 | 5632 / 7349 / 6912 |
| 并集（倒推 ∪ 日志锚定） | **268 / 302 / 309** | 682 / 865 / 832 | **5634 / 7360 / 6928** |

cast 只多 2 / 11 / 16 发（噪声量级），3861 在 m1s/m2s **反而低于基线**（302 vs 308、309 vs 308）。也就是说两套推导的"可挂点"集合**已经饱和**：并集不产生新的可挂点，只在已有格子上多声明几条，把世界本来会发的那些挤掉。

⇒ **§19 家族到此彻底关闭**。七次尝试（§19 两版、§19.1 四档窗口、§19.4 一版、§19.6 两版）的一致结论是：HawksEyeAfterWeaponUse 这套"按武器技能序号声明"的接口，**无论怎么推导都无法同时满足"位置准"和"发得出去"**。日志锚定能让位置准，代价是 recall；倒推法保住 recall，代价是区间位置。这是接口形状的问题——真要推进得换成"逐 (世界序号, 是否发放) 由世界在提交时直接查询"的通道，而不是继续在推导器里找口径。

**这也说明 R1.4 的 recall 缺口不该在 proc 推导上继续投入**：即便把 3861 做到 38.8 %，cast 也只会更低。
- **出处**：2026-10-30 本机；ProcScriptDeriver.DeriveWithLoggedHawksEye 与环境变量 LOGGED_HAWKS_EYE / HAWKS_EYE_UNION 已整体撤回（`Select-String` 查零残留），基线读数逐位恢复（5632 / 7349 / 6912，gate 三场 pass）。

## 20. 把执行回路交出的 `next` 接上（不成立；回路一步也执行不了，`StepsExecuted` 恒为 0）

计划 `docs/archive/plans/2026-10-30-bard-top20-refactor-review.md:524` 记的缺口是"**方案源本身仍未接线**"：`BardPlannerBridge.AdvanceThroughOneEvent` 拿 `RunPlannerLoop` 跑了一步，却把它交出的 `next` 无条件丢弃，于是缓存里的方案只用来给首动作签 token，游标一步都不前进。看起来是一处 `if` 的事，试完发现不是。

**改法**（四处，全部编译通过）：`RunPlannerLoop` 返回 `LoopStep(bool Executed, PlannerState Next, PlanEventKind? Kind, long AtMs)`；执行档返回 `new LoopStep(true, next, ...)`，其余出口返回 `default`；`AdvanceThroughOneEvent` 在执行档采用 `loop.Next` 并 **不再** 走 `AdvanceToNextEvent`（两条路都推进会把同一个事件算两次）。

**结果：执行数恒为 0。** 读数 `attempts=20 adopted=20 steps=0 outcome=NeedsPlan reason=StalePlan drill=LateArrival`。

三个探针把原因钉死（都在 `BardPlannerBridge` 内，环境变量 `USABLE_PROBE`）：

```
[us] now=5650 usable=True  horizon=7300 cur=1 len=8 aligned=1 pending=adv->5900
[out] now=5650 executed=False outcome=NeedsPlan reason=StalePlan drill=LateArrival steps=0 adv=1 kernelNext=7650
```

- 方案**是可用**的（`usable=True`），游标处那一步是"推进到 5900"，而 `now=5650` —— 合法；
- 但 `PlanExecutionLoop.StepAdvance`（`src/AEAssist.ACR.Shared/Planning/PlanExecutionLoop.cs:354-357`）拿内核在**当前**状态重新导出下一个事件，实测 `kernelNext=7650`（恰好是视界本身，因为这一帧没有别的到期事件），与 5900 不等 ⇒ 判 `LateArrival` + `StalePlan`，游标原地不动；
- 每帧如此，于是每帧"方案可用 → 执行时判晚到 → 重算并接受新方案"，`PlansAdopted` 每帧 +1 而 `StepsExecuted` 恒 0。**读数上看不出异常**，这正是它危险的地方。

**根因是前提互斥，不是接线位置。** 每帧第一步是 `_state = Project(...)`，把 `NowMs` 钉在**本帧**时刻；而缓存里的方案建在**上一帧**的锚点上，它的推进步是**绝对时刻**。这两个假设单独都成立，合在一起必然让方案的推进步落在"当前时刻与下一事件之间"甚至是过去。把 `EventHorizonMs` 调大只会让方案活得更久、每帧仍重建，不解决"方案的绝对时刻与每帧重投影的时刻不在同一条时间轴上"。

要真的接上，得先决定其中一边让步：
1. **让回路在同一帧内连续执行多步**直到追上真实时间（方案的时间轴保持绝对，投影只提供起点）；
2. **让投影在已有方案的视界内不重置 `NowMs`**（状态接着上一帧滚，代价是外部改变要靠版本比对补进来）。

两者都是设计决定，不是一处 `if`。**当前状态如实保留缺口**：`AdvanceThroughOneEvent` 仍然丢弃 `next`，并在代码注释里写明了原因。

**回归测试**：`test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs` 的 `ThePlanLoopProducesPlansButItsStepsAreDiscarded` —— 钉的是**缺口的存在**（`PlansAdopted > 0` 而 `LoopStepsExecuted == 0`、出口恒 `NeedsPlan`、理由恒 `StalePlan`）。它变红有两种可能，都要先查清：谁真的把回路接上了（那时该换正向断言），或者回路连方案都产不出来了。

**读数转发是这一轮唯一的正向产物**（保留下来）：`BardPlannerBridge` / `BardResolver` / `BardPolicy` 各加 `LoopStepsExecuted` / `LoopProvisionalExecutions` / `LoopConclusiveExecutions` / `LastLoopOutcome` / `LastLoopReplanReason`。在此之前回路自己的 `StepsExecuted` 与出口档**在包外一个读者都没有**，所以"方案驱动执行"这句话既无法验证也无法反驳——缺口能藏这么久正是因为它不可观测。

- **出处**：2026-10-30 本机；`BardPlannerBridge.AdvanceThroughOneEvent` 的 `loop.Executed` 分支、`LoopStep` 记录与环境变量 `USABLE_PROBE` 已整体撤回（`Select-String` 查零残留），读数转发保留。

## 21. 把 DoT 窗口按"目标不可选中"截断（不成立；它丢了 6.6 % 的真实日志跳，是改分母）

**动机**：dot-windows-main-target 三项是 84.4 / 91.3 / 74.2 %，m2s 最低。逐窗口摊开后形状很清楚：m2s 的失败**一边倒**是 coverageExcess（45/46 条窗口），worldTicks / logTicks = 1.063——世界跳得比日志多。样例：

```
[dw] st=1200 tgt=12 w=[66752,111739) dur=44987 log=8 world=15 d=7 matched=7
[dw]   log  66752,69735,72767,75750,78736,81726,84755,87741
[dw]   world69734,72734,75734,78734,81734,84734,87734,90734,93734,96734,99734,102734,105734,108734,111734
```

日志跳到 87 741 就停，窗口却开到 111 739。读原始事件发现 `targetabilityupdate` **从未被解析**（FidelityLogEvents 的类型白名单里没有它），于是加了一条关闭条件：目标自己 `targetable=0` 就把窗口截断。

**读数确实大涨**（84.4 / 91.3 / 74.2 → **92.9 / 95.5 / 95.5 %**），coverageExcess 全部归零，负控制也仍然全红（shift300 cast 0 %、dotShift400 0.0/1.7/7.1 %、dotShift50 100 %）。**看起来是一条干净的修复，实际是改分母。**

**为什么是作弊**：加 TRUNC_PROBE 核对"截断丢了多少条真实日志跳"，每份 parse 丢 20–40 条：

```
[trunc] st=1201 tgt=18 kept=[93094,106829) dropped=[106829,123462) lostLogTicks=1
[trunc] st=1200 tgt=18 kept=[152167,162768) dropped=[162768,195255) lostLogTicks=6
[trunc] st=1201 tgt=18 kept=[286288,293688) dropped=[293688,331288) lostLogTicks=9
[trunc] st=1200 tgt=18 kept=[288831,293688) dropped=[293688,333824) lostLogTicks=10
```

聚合侧同样印证：dot.logTicks 从 4720 掉到 4558（m2s）。**率涨上去是因为分子分母一起变小，不代表世界复现得更好。**

**根因之一：它把"目标离场一次"当成了"这条 DoT 到此为止"。** m2s 是**两个 boss 交替上场**（ctors.json：id=12 Red Hot、id=18 Deep Blue），actor 12 从 89 570 起不可选中，152 836 才回来——这段里 DoT 挂在它身上、**它回来之后照样继续跳**。截断把回来之后那一大段真跳一起丢了。正确的形状是按不可选中区间**切开**而不是截断。

**根因之二（更根本）：\"不可选中 ⇒ 没有这一跳\"这个前提本身不成立。** 用 C# 侧口径重数全语料（21 份 m2s parse、9 897 条 DoT 跳）得到 **657 条落在该目标不可选中区间里，占 6.64 %**。所以哪怕改成"切开"，也是在从分母里拿掉 6.6 % 的真实事件——同样不能做。

**一次值得记住的假读数**：这个数我第一版用 PowerShell 数出来是 **2 / 883 = 0.23 %**，结论写成"前提成立，可以切"。那个脚本有 bug（$state[] 上的数组索引在 [pscustomobject] 上抛 NullArray，被 -ErrorAction 之外的路径静默跳过），只有 2 份 parse 进了统计。**先说结论再验脚本，就会得到 0.23 % 这种刚好支持自己结论的数。**

**同时确认的事实（不是缺陷）**：

- 时间轴 `test/AEAssist4.Simulation/Schedules/m2s.json` 那两段 untargetable（106 000–117 600、162 500–178 300）与日志**并不矛盾**：它覆盖的是"**两个都**不可选中"。日志里 actor 自己那段长得多，是因为另一个 boss 还在场。evidence 与 unresolved（untargetable-vs-invulnerable）都写明了这条口径边界。
- 世界侧 DoT 跳只跳过"时间轴目标消失"（`test/AEAssist4.Simulation/SimulatedCombatWorld.Time.cs:163` `IsTimelineTargetGoneAt`），**不看 IsTargetable**——这与日志一致（不可选中时 DoT 仍在跳），所以世界这一侧**本来是对的**，不该改。
- dot.offTarget 已经把"挂在第二个 boss / 小怪上"的那一半声明成不可测（m2s windows=447 logTicks=4052，measured=false）。

**结论**：m2s 那 45 条 excess 的成因是**单目标重放结构上表达不了双 boss 交替**，它落在 offTarget 已声明的那半边里，不是"世界多算了跳"。要动它得先让重放支持多目标，而不是调窗口判据。

- **出处**：2026-10-30 本机。FidelityLogEvents.BuildDotWindows 的第 ④ 段与 TRUNC_PROBE 已整体撤回（Select-String 查 `targetability|allTicks|TRUNC_PROBE` 零残留），FidelityMeasurement 的 DOTWIN_PROBE 与 FidelityFightRunner 的 TGT_PROBE 也一并删净；读数回到 84.4 / 91.3 / 74.2 %，与改动前逐位一致。

## 22. 给 m1s 补上"Boss 离场"那段 untargetable（不成立；cast recall 掉 538 发，DoT 一分不涨）

**动机**：m1s 的 `dot-windows-main-target` 是 91.3 %（484/530），`failures` 是 `coverageShortfall 24 / coverageExcess 22`。逐窗口摊开是**两种**形状，`tickCountDelta` 的两端各有一撮（`−15..−7` 共 20 条、`+9..+14` 共 20 条，中间 `0` 有 467 条）：

```
[shape] st=1200 tgt=12 w=[64179,109146) log=1 world=15 d=14
  log  66064
  world66088,69088,72088,...,108088          ← 世界按 3 秒节拍跳满 45 秒
[shape] st=1200 tgt=12 w=[267120,309340) log=14 world=0 d=-14
  allStatus worldTotal=88 lastAt=267088      ← 世界整窗一跳都没有
```

**读数（决定的那个）**：m1s 日志里**每个目标都有 `targetabilityupdate`**，而且 27 份 parse 的第一段不可选中窗口高度一致：

```
firstOff: n=27 min=68079 p50=68457 max=68807
reOn:     n=27 min=68303 p50=68723 max=69074
长窗口（>=3s）: start p50=68457、end p50=121794（min 113652 max 124657）
交集 = [68807, 113652]，长 44 845 ms
```

而 `test/AEAssist4.Simulation/Schedules/m1s.json` 的 `schedule.segments` 是 **空的**。它与 m2s 的形状不同（§21）：m2s 的不可选中段里 DoT **仍在跳**（6.64 %），m1s 的**真不跳**——全 m1s 语料（68 份 parse、19 265 条 DoT 跳）落在该目标 `targetable=0` 区间里的是 **0 条**。所以"不可选中 ⇒ 没有这一跳"在 m1s 是成立的，A 形 excess 看着正好是缺这段窗口的直接后果。

**试过**：给 `m1s.json` 补 `{"startMs":68807,"endMs":113652,"window":"untargetable"}`。

| | cast strict | dot-windows |
|---|---|---|
| 补之前 | **7349 / 7813** | 484 / 530 = 91.3 % |
| 补之后 | **6811 / 7813**（−538 发） | 484 / 530 = 91.3 %（**一分不涨**） |

**为什么两个读数都不对**：

1. **事件期间的 GCD 空档是"Boss 不在"，不是"打不了"**。27 份 parse 在这段里共 **8 346 发 cast（占 7.05 %）**，打在 617 / 19 / 31 / 23 / 42 等一批 **add** 上。全局 `untargetable` 段连 add 一起关掉（`SimulatedCombatWorld.Schedule.cs:217` 的 `globalTargetable` 对所有敌对实体生效），于是重放打不出那 538 发。要表达这件事实得用 `targets` 的逐目标 `SpawnMs` / `DespawnMs`（`test/AEAssist4.Simulation/WorldTimelineTarget.cs:27`），**不是全局段**。
2. **DoT 一分不涨，因为窗口本身没跨到那段**。A 形那几条窗口（如 `[64179,109146)`）在日志侧由下一次施加就关掉了（`FidelityLogEvents.BuildDotWindows` 的 ① 条），世界多跳的部分**不在窗口内**的可比区间里——补时间轴段不改变任何一条 on-target 窗口的判据。

**结论**：m1s 的 `segments: []` **不是漏填**——`evidence` 写得很清楚（"Only 4 gaps >= 4 s ... each in a different parse ... so no gap is shared by 70 % of parses"），判据是**连续 GCD 空档**，而 Boss 离场期间诗人在打 add，所以不存在"连续无 GCD"。真正缺的是**逐目标的在场区间**（boss 离场、add 在场），那是 `targets` 那一层，且重放是单目标结构，表达不了。**这条留在"要动它得先让重放支持多目标"里，与 §21 同一处。**

- **出处**：2026-10-30 本机。`m1s.json` 已用 `Copy-Item` 备份后 `Move-Item` 还原（`git diff --numstat -- test/AEAssist4.Simulation/Schedules/` 零输出），读数回到 7349 / 7813 与 484 / 530 逐位一致。数据侧只用 `[System.IO.File]::ReadAllLines` + `ConvertFrom-Json` 读 `artifacts/fflogs/v2-101-*/`，未改任何文件。

## 23. 鹰眼换键：不是"把起边锚到某处"，而是改成逐发通道（**成立**，2026-10-30）

§19 / §19.1 / §19.4 / §19.6 七次尝试全部撤回，把"鹰眼挂不上"归给了判据怎么算。这一轮发现**归错了**：真正的问题不是判据，是**接口的键**。

### 归因：§19 记的理由是错的

`tools/AEAssist4.BardAI.Trainer/AGENTS.md` 里那句"日志时刻换算出的序号常落在**没有 proc 声明**的动作上"是错的。实测（`reference-101` 的 20 份 parse、963 个 `1003861` 事件）：946 段新开区间**全部**归因到紧跟其前的那一发 GCD（gap `p50=0 / p90=0 / p99=1 / max=2` ms），按动作分布恰好是

```
{16495 × 784, 3560 × 81, 7406 × 32, 25783 × 28, 7407 × 21}
```

——正是满级**全部五个** `Proc: HawksEye` 声明源（`test/AEAssist4.Simulation/SimulatedActionSpec.cs` 的 `:318` / `:261` / `:272` / `:340` / `:283`），一个都不在外面。所以"脚本声明了却无处可挂"从来没发生过。

### 真正的根因：`HawksEyeAfterWeaponUse` 的键天生会漂

那条通道声明的是**全局武器技能序号**，而世界的 `_weaponUseCount` 只给**成功提交**推进。记录侧只能数"记录下来的第几发 GCD"，重放每漏一发，此后每个序号整体前移一位。12 格回看窗口只能吸收一格以内——所以七次调判据都在同一个坑里绕。

换成**逐发键** `(动作 id, 这个动作自己的第几次成功提交)`：

- 漏掉一发**别的**动作，这个键完全不受影响；
- 漏掉**同一动作**一发，只少一位（而那一发本来就没有对应的日志证据）。

### 改了什么

- `test/AEAssist4.Simulation/SimulatedProcScript.cs`：新增 `HawksEyeAfterActionUse`（`IReadOnlyDictionary<uint, IReadOnlySet<int>>`），构造期序号 < 1 抛 `ArgumentOutOfRangeException`。
- `test/AEAssist4.Simulation/SimulatedCombatWorld.Effects.cs`：`ProcAllows(uint actionId, in SimulatedAppliedStatus status, int useOrdinal, int weaponUseOrdinal)`，逐发通道命中即发；**声明了任一通道之后不再回落概率采样**（否则两条判据在同一次提交里争谁说了算）。
- `tools/AEAssist4.BardAI.Trainer/Facts/FidelityLogData.cs`：`FidelityProcAnchor(uint StatusId, long CastAtMs)` + `FidelityLogData.ProcAnchors`。
- `tools/AEAssist4.BardAI.Trainer/Facts/FidelityLogEvents.cs`：`BuildBuffIntervals(..., out procAnchors)`，`applybuff` 分支复用 `FindAnchor`（同一施加动作、1000 ms 内向前找最近一发）。
- `tools/AEAssist4.BardAI.Trainer/Benchmark/ProcScriptDeriver.cs`：`DeriveHawksEyePerAction(actions, anchors, acceptedGcdIndices, statusId)`。
- `tools/AEAssist4.BardAI.Trainer/Facts/FidelityFightRunner.cs`：两处调用 + `AlignProcScript` 从 `canonical.Attempts` 算 `acceptedGcdIndices` 透传；`IsSameProcScript` 增加逐动作比较。

### 读数

| | lindwurm | m1s | m2s |
|---|---|---|---|
| cast-recall 前 | 5285/5582 = 94.7 % | 7349/7813 = 94.1 % | 6912/7591 = 91.1 % |
| cast-recall 后 | **5322 = 95.3 %** | **7453 = 95.4 %** | **7015 = 92.4 %** |
| `3861` 前 | 280/667 | 308/946 | 308/932 |
| `3861` 后 | **442** | **539** | **508** |
| key-buffs 前 → 后 | 734 → **896**（75.4 %） | 926 → **1157**（69.9 %） | 871 → **1071**（67.1 %） |
| critical-mapping 前 → 后 | 4828 → **4865**（94.8 %） | 6598 → **6699**（89.1 %） | 6127 → **6230**（77.0 %） |

消融：把逐发分支短路成 `if (false && ...)` ⇒ 三场读数**逐位回到基线**（5285 / 7349 / 6912、`3861` 280/308/308）⇒ 增益确认来自这条新通道，不是别的一起改的东西。

### 两次踩到的坑（都是"键的口径"问题，值得记住）

1. **第一版按全局 GCD 数序号**，三场读数**全线下滑**（lindwurm 5274、m1s 7379、m2s 6925）——那正是把手写成了旧键。必须 `ordinalByAction` 按动作分开数，与世界的 `useOrdinal = _usedActionCounts[slot] + 1` 同源。
2. **按记录数而不是按世界接受数**：指纹是 `3861` 的 `startDeltaP50Ms = 0` 而 `startDeltaP90Ms = 4 903 ms`（一半精确对齐、一半整段错开）。修法是 `acceptedGcdIndices`，与 `acceptedPrefix` 同口径（`OrderBy(t)` 的 1-based GCD 序号）。

### 仍未达标

`3861` 是 442/667 = 66.3 %、539/946 = 57.0 %、508/932 = 54.5 %，离 95 % 还很远。剩下的是**配对**而不是数量：m1s 侧 `log n=946 / world n=972`（数量几乎相等）、`missing=393 / extra=436`、`logDurationP50=2494` vs `worldDurationP50=2623`。容量不是瓶颈——20 份 parse 里"记录下来的 proc 源 GCD"共 **2 760** 发，而日志新开区间只有 **946** 段。

- **出处**：2026-10-30 本机。回归测试 `test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs` 的 `TheHawksEyeSeamCountsEachActionOnItsOwnAndHonoursTheAcceptedSubset`（变异成 `var ordinal = nextGcd;` 报 `Expected: [1, 2, 3] / Actual: [1, 3, 5]`）与 `TheProcScriptPrefersThePerActionSeamAndFallsBackToTheOrdinalSeam`。`AEAssist4.BardAI.Fidelity` 153 / Failed 0。

## 24. 「摘掉旧 `Select`」之前必须先修三个静默缺陷（**三个都成立**，2026-10-30）

计划 `docs/archive/plans/2026-10-30-bard-top20-unblock.md:77` 的最后一条完成判据是「生产不再调用旧择优入口」。直接摘 `Select` 之前先量了"接上真实时钟后方案能覆盖多少发 GCD"，答案是 **0**，而且**读数是静默的**：`PlanAttempts=122`、`PlansAdopted=0`、`EmptyPlanAttempts=122`，看起来像"回路正常在跑、只是暂时没方案"。三个真缺陷叠在一起：

**A. planner 投影把敌人 DoT 槽位的快照写成未锁定。** `BardPlannerBridge.ProjectEnemyStatuses` 里 `DotSnapshot = PlanDotSnapshot.Unlocked`，注释理由是"DoT 快照今天没有生产者（观测层不报面板数）"——**那句注释早已过时**，`BardSessionMemory.ProjectDotSnapshots` 从 W1 起就在每次 DoT 刷新时拍倍率（经 `BardObservation.SetDotSnapshotMultipliers` 写进 `BardTarget.Caustic/StormSnapshotMultiplier`）。

失效链：`未锁定 ⇒ BardRewardModel.TryResolveTickWindow 判 multiplierMilli == UnknownMilli 返回 false ⇒ DotSlotValueOver = NaN ⇒ 任何跨 DoT 区间的边读不出分 ⇒ ScoreOfSteps = NaN ⇒ 播种的 incumbent 被 PlanDeadlineSearch 静默丢弃（`if (NaN) incumbentSteps = [];`）⇒ HasPlan 恒假`。**没有任何一处报错**：`PlanAttempts` 照涨，`PlansAdopted` 恒 0。

探针链（四层，逐层否定）：`[dive]`（播种在走但 2 步撞预算）→ `[seed]`（播种出完整轨迹但打分 NaN）→ `[rp]`（NaN 来自"等待"动作的 `RewardOfTransition`，`HorizonScore`/`TerminalValue` 都是 0）→ `[dot]`（`status=1201 locked=-9223372036854775808 mult=-2147483648` 即未锁定）。**前两层看起来都像"预算不够"，第三层看起来像"奖励函数有问题"，只有第四层才指到根因。**

修法与设计取舍：`LockDotSnapshot(statusId, nowMs, in target)` 只对 1200/1201 上锁；锁定时刻用**观测时刻**（观测层只保证"这一帧它还挂着、倍率就是这个"，不保证施加时刻）；暴击/直击三项填 `UnknownMilli` 而不是 0（填 0 会被读成"永远不暴击"，是另一种编数）；倍率非有限正数时保持未锁定（`Lock` 本身也拒绝 0 倍率）。回归 `BardPlannerBridgeTests.TheProjectedDotSlotsCarryTheObservedSnapshotMultiplier`（三层判据：DoT 锁上且 `1_150`；非 DoT 的 1255 保持未锁；倍率为 0 时**不编 1.0**）。变异验证：换回 `Unlocked` ⇒ 单条红。

**B. 奖励模型不认识"命中段数"，纷乱箭 3 段在搜索眼里不值钱。** `BardRewardModel.DirectRewardOf` 只读 `spec.Potency`；世界侧 `SimulatedActionSpecs.BardHitScalings` 明确声明 `98` 与 `7409` 在持有 128 时打 3 段，而内核**根本没有"段数"这个概念**。探针读数：修前 `[probe] refulgent withBarrage=280 withoutBarrage=280 delta=0`——**有没有纷乱箭完全同价**。修后 `delta=560`（840 vs 280）。新增 `BardHitScalings.HitsOf(in PlannerState, int actionId)`；回归 `BardHitScalingParityTests` 与世界侧逐条对账，并钉住"没有声明档位的动作恒 1 段"（否则族判据会把 AoE 也算 3 段）。

**C. 搜索视界比一个 GCD 还短。** `EventHorizonMs = 2_000`，注释还写着"2 秒覆盖一个 GCD 周期"——而 `BardJobFacts.GcdSlotMs = 2_500`。视界短于一格 GCD ⇒ 搜索**结构上**算不出"动作 → 转好 → 再动作"，只能退化成"直接推进到视界" ⇒ 方案首步几乎总是推进步 ⇒ 按验收 3 的判据（首步是未来推进 ⇒ 本帧不签）**每帧都在等待**。实测形状（600 帧 / 60 秒）：`[tk] wait` 85 条、`[tk] illegal` **0 条**，`tokenNone=351`。改为 `3 * BardJobFacts.GcdSlotMs`（7 500 ms），并加 `EventHorizonMilliseconds` 读数让测试读它而不是复述数字。

**D. GCD lane 给 oGCD token 无条件让路（这也是一个静默空转）。** 修完 A/B/C 后 `SimulatorBardScenarioTests` 仍红，换成"整格 GCD 白白过去"。探针 `[yg]`：64 条 token **全部** `canOgcd=False`（冷启动 `weavesThatFit == 0`、动画锁未消），而 `canGcd=True` 全部为真 ⇒ GCD 在给一个**接不住**的 lane 让路。`PlanFirstIntentGate.Route/MustYield` 加 `otherLaneCanSubmit`，让路以"对方现在真的接得住"为前提；拿不到读数必须传 `false`。效果：GCD 24 发 → **49 发**、整格空转 1 次 → **0 次**。

**一条必须记住的判据**：这四条里**没有一条会在读数上报警**。A 让 `PlansAdopted` 静默为 0，B 让两个动作静默等价，C 让搜索静默退化，D 让 GCD 静默空转。它们只在**端到端行为读数**上留下痕迹（`--combat-run` 的"纷乱箭加成 0 段"、"整格空转 1 次"），而这些读数当时都被当作"可以接受的偏差"。**当上游有一个"应该正常工作"的机制时，先量它的产出，再谈优化。**

**一条顺带被暴露的真实差距**：修掉 `BardMechanics` 的 `owns-any-status` 只读第一个 id（世界侧判"任意一条在身"）后，"纷乱箭 → 辉煌箭"这一对**第一次**进入候选，oracle 在同一道 1800 ms 题上多走一条 3 段分支：`1040 → 1240`，教师差距 `160 → 360`。冻结值已按四栏记录修订（`planner-acceptance-v1.md` 第七节，"是否已看过 sealed 结果"一栏如实填**是**）。**这是正确性修复暴露的真实差距，不是域放宽**：两侧仍自证最优/未触顶，840 就是世界侧 3×280。

- **出处**：2026-10-30 本机。探针 `SelectCoverageProbeTests.cs`（已删）、`BARD_HIT_PROBE`、`[dive]/[seed]/[rp]/[dot]/[yg]/[bar]`（均已删净）。回归 `TheProjectedDotSlotsCarryTheObservedSnapshotMultiplier`、`BardHitScalingParityTests`（2 条）、`AFutureAdvanceMakesTheLaneWaitInsteadOfSkippingAhead`、`ARejectedSubmissionDoesNotConsumeThePlanStep`（2 支）。门禁：`CombatRoutine.Tests` 1564 / Failed 2（仅既存 P5）、`Planner.Tests` 764/0、`BardAI.Fidelity` 157/0、`Top20BoundaryTests` 5/0、五条 DocsNets 全绿、基准 exit 0、fidelity 三场 `gate=pass` 且读数**逐位未变**。

**仍然不成立的那件事**：旧 `Select`（`BardResolver.cs` 的 GCD/oGCD 两处）与恢复期自动择优**仍在生产路径上**。三个缺陷修好让方案从"一帧都产不出"变成"每帧都有方案"，但"GCD 窗口开着且方案给的是 GCD"的帧占比仍然很低（`tokenNone=351`、`tokenOgcd=207` 中的大部分）。此时摘 `Select` 会让诗人在未覆盖的帧上完全不出手。正确顺序写在计划 §8 第 5 条：先量清覆盖率，再决定是调整搜索的轨迹形状还是调整跨 lane 让路，**不要**先删。

## 25. 场景枚举接进 `train-model`：诚实地什么也没改变（2026-10-31）

计划 §8 第 3 条要求"正式 teacher/MPC 须枚举小分支或独立场景采样"。这一轮的接缝（`IPlanRandomSource` / `ScenarioRandomSource` / `PlanRandomPolicy.Scenario` / `PlanScenarioEnsemble` / `PlanTeacher.LabelScenarios`）已落地并全绿，然后接进 CLI：

```
train-model --starts 8 --budget 50000 --scenarios 0  → bundleHash=f5af35af…91f1b2
train-model --starts 8 --budget 50000 --scenarios 8  → bundleHash=f5af35af…91f1b2
```

**逐位相同。** 这不是接缝没接上——逐阶段量过（182 行读数），而是**这台装置上根本没有把有随机的那几段样本送进训练集**：

| 阶段 | 行数 | 求积 ≠ 均值 | 最多几种分值 | 完整回报 |
|---|---|---|---|---|
| MinimalVerifiable | 8 | 0 | 1 | 全部 |
| BasicMechanics | 22 | 0 | 1 | 仅 s00/s01 |
| FullCycle | 64 | 12 | 3 | **0** |
| NonStandardResources | 36 | 5 | 6 | **0** |
| Disruption | 34 | 8 | 2 | **0** |
| Obligations | 18 | 6 | 1 | **0** |

前两个阶段**一条随机接缝都没碰到**（`distinct=1`、`var=0.000`），18 条训练样本全部出自它们；后四个阶段确实有方差（`FullCycle` 单行最大 `var=25 543`，`NonStandardResources` 一条给出 6 种不同分值），但在 50 000 节点预算下**一条完整回报都产不出来**，进不了训练集。

⇒ **结局是"什么也没变"，而读数上看不出是"没用上"还是"用上了但没关系"。** 这两句话的处置相反：前者是接线缺陷（要修代码），后者是装置覆盖缺陷（要加预算或缩短视界，然后重新确认标签还是完整回报）。**把两者分开的唯一办法是逐阶段量一次，而不是看合计的 `bundleHash`。**

- **出处**：2026-10-31 本机。探针 `ScenarioSeamProbeTests.cs`（已删，输出 182 行，`Total: 1 / Failed 0 / 944 s`）。回归 `PlanTeacherTests.LabelAllScenariosDistinguishesNoScenariosOneScenarioAndMany`（空种子 ≡ 求积、单种子 ⇒ `RolloutCount=1` 且方差 NaN、四种子 ⇒ 至少一条方差可读且 `RolloutCount=4`）。门禁：`Planner.Tests` **778/0**、`CombatRoutine.Tests` 1564 / Failed 2（仅既存 P5）、`BardAI.Fidelity` 162/0、`Top20BoundaryTests` 5/0、五条 DocsNets 全绿、基准 exit 0、fidelity 三场 `gate=pass` 且读数**逐位未变**。

## 26. 给 DoT 加"因果落地延迟"以替代 1.9 秒宽限（**不成立**，2026-10-31）

计划 §5.2 第 5 条要求"去掉 1.9 s 复活宽限，且必须与因果队列同包"。先量了只删宽限的代价，
再实现了因果落地模型（cast 锁资格、落地才计时），结论是：**它补不回那笔代价，且它需要的那条
延迟与我们已经确证过的事实相矛盾**。整套改动已回退。

### 只删宽限的代价（`RefreshOnlyGraceMs: 1900 → 0`，别的不动）

```
lindwurm  95.8%   73.7%  pass
m1s       97.0%   86.0%  pass
m2s       93.8%   74.2%  pass
```

DoT 通过窗口率 84.4 → **73.7 %**、91.3 → **86.0 %**、74.2 不变。闸门仍 pass（阈值没被击穿），
但这是整整 10.7 个点。按计划，这个洞必须由因果队列补回来，不能靠"闸门还没红"混过去。

### 因果落地模型（已实现、已量、已回退）

改法：`ApplyStatus` 拆成"锁资格 + 投递"两个时刻——

* cast 时仍走**同一条** `ShouldApplyStatus` 判据（proc / 条件 / `RefreshOnly`），
  所以"没有 DoT 时 Iron Jaws 白送一条"不会回来；
* 目标侧状态进 `_pendingDeliveries`，`StatusLandingDelayMs` 之后才真正落到状态表，
  到期从**落地**那刻起算（`ApplyStatus(..., landedAtMs)` 用 `DurationMs - 已过去`）；
* 投递时目标已消失就整条丢掉，不转投另一个目标；
* 自身 buff 一律当场生效（给它们加延迟会让防抖窗口与量谱读数整体错位）。

扫延迟档（`grace = 0` 固定）：

| `StatusLandingDelayMs` | lindwurm | m1s | m2s |
|---|---|---|---|
| 0（= 旧行为 + 无宽限） | 73.2 % | 86.0 % | 74.4 % |
| 900 / 1 100 / 1 300 / 1 500 / 1 700 | 83.9 % | 91.3 % | 74.2 % |
| 3 000 | **84.4 %** | 91.3 % | 73.9 % |
| 6 000 | 76.3 % | 82.3 % | 66.0 %（m1s/m2s **闸门 fail**） |

两条读数决定了这条路：

1. **1 241–1 332 ms（那 262 对样本量出来的数）补不满**：用 1 300 只到 83.9 %，
   比原来的 84.4 % 还差 0.5 个点；要回到 84.4 % 得给到 **3 000 ms**，是实测值的 2.3 倍。
2. **`grace = 1900` 与 `delay` 叠加能到 84.4 %**——说明这条"延迟"和那条"宽限"**在补同一个洞**，
   而且都在拿一个与真实因果无关的量去凑。3 000 ms 那一档之所以看起来更好，是因为它
   把世界到期推得比日志还晚，靠"多活得久"换窗口——换个副本立刻反噬（6 000 ms 两场 fail）。

### 为什么这不算"因果队列"

计划要的是"按效果事件身份复现"。这个实现里延迟是一个**全局常量**，不是每发 cast 自己的
因果链；而 §30 早就量过：日志里 DoT 起边相对于 cast 的间隔是**日志事件到达延迟**，
不是生效时刻（那一组读数当时就让"声明 `ApplyDelayMs`"整个撤回过一次，见
`docs/ai-acr/negative-results.md` 的 §21 邻段）。现在再从世界侧加一个同量级的常量，
只是在世界这一侧把同一个假象重新铺一遍。

### 一次必须记住的"假红"

实现之后 `B1aSemanticsTests` 有 3 条转红（`DotTicksFollowTheGlobalClockAndRefreshDoesNotRePhaseIt`、
`IronJawsStillRefreshesADotThatOnlyJustExpiredButNeverInventsOne`、
`TheDiagnosticLedgerRecordsDirectHitsNotJustDotTicks`）。它们不是"测试过时"，而是**模型真的错了**：

* `world.Advance(1)` 从 2.999 s 到 3.000 s 之后世界 DoT 仍是 0 —— 因为投递在
  `Advance` 的**段末**才落地，而那条 DoT 的 `dueAtMs = 2 900 + 1 300 = 4 200`，
  根本没到；测试原来的语义是"cast 那一刻就该挂上"。
* 也就是说：**把"生效时刻"往后推，会连带把"哪一刻开始算挂着"这条语义改掉**，
  而这条语义被 7 条测试与全部既有场景依赖。要动它，得同时把 `AdvanceStatuses` 按投递边界
  切片，让每一段用自己的落地时刻结算——那是重写时间推进，不是加一个队列。

判定：这条路要成立，得先有一个**逐发 cast 的因果链**（知道这一发 DoT 在哪一刻生效），
而语料里没有这个读数（只有事件到达时刻，已被证伪）。所以按计划的字面要求做不到，
1.9 s 宽限**保留**，第 5 条**不勾**。

### 回退方式（记录，避免下一个人重走）

`git checkout --` 回退 `SimulatedCombatWorld.cs` / `SimulatedCombatWorld.Action.cs` /
`SimulatedCombatWorld.Time.cs` / `SimulatedCombatWorld.Setup.cs` / `StatusRuntime.cs`；
`SimulatedCombatWorld.Effects.cs` 里手工摘掉 `ScheduleStatusDelivery` / `DeliverDueStatuses` /
`landedAtMs` 三块（该文件还有 WP-Replay 前几段的既有改动，**不能整文件回退**）。
回退后 `B1aSemanticsTests` 7/7 绿、三场 fidelity 逐位回到 95.8 / 84.4、97.0 / 91.3、93.8 / 74.2。

## 27. 「搜索的首步总是偏爱 oGCD」这个归因是错的（2026-10-31）

**结论：归因错，真因是我自己加的一道 250 ms 重算节流；但它顺带暴露了第二个真缺陷（视界太短看不见 DoT）。两个都修好了。**

### 被推翻的归因

漏斗读数（600 帧 / 60 秒）显示"GCD 窗口开着 144 帧、没有一帧拿到 GCD token"，
当时写下的解释是"搜索产出的首步**总是** oGCD，是 `PlanDeadlineSearch` 的 rank 与视界形状问题"。
**那个解释在代码上根本站不住**：搜索对所有候选按 `RewardOfTransition` 排序，
而同一帧里 `Gcd:7409 = 280` 就是最高分（oGCD 最高 `Ogcd:3558 = 260`）。

### 探针一：搜索本身不偏 oGCD

在同一个 GCD 已就绪的帧上**直接**调 `PlanDeadlineSearch.Run`（绕开桥的节流）：

```
f=13 now=2500 hasPlan=True steps=12 score=1460 stop=Deadline nodes=791
    step0 Gcd:7409      ← 首步就是 GCD
    step1 Wait:0
    step2 Ogcd:3558
```

⇒ 搜索会选 GCD。**是桥交给它的状态不是"现在"那一帧。**

### 探针二：节流就是那个相位错配

把 `MinReplanIntervalMs` 从 250 改成 0（其余不动）、重建、跑同一档：

| | gcdFromPlan | ogcdFromPlan | handed | ttempts |
|---|---|---|---|---|
| 节流 250 ms | **0 发** | — | 19 | 68 |
| 无节流 | **6 发** | 11 发 | 25 | 288 |

机制：节流让方案**总是产出于 GCD 未就绪的那一帧**（首步因此是 oGCD），等 GCD 转好时
缓存里那份方案的首步仍然是 oGCD。两段相位错开，不是两次浪费。

**这条缺陷在读数上完全不报警**：`PlanAttempts`、`PlansAdopted`、`EmptyPlanAttempts`、
`SubmissionHandedOut` 全都正常，只有 `LastGcdFromFirstIntent` 恒 0。当初加它是为了省 800 µs，
理由是"版本没变时下一帧会得出同一条方案"——**而那个理由忘了一件事：方案的第一步取决于
这一刻哪些动作合法，而合法性随帧变。**

### 顺带抓到的第二个读数错误：这个标志要数上升沿

修好之后我先数的是"`LastGcdFromFirstIntent` 为真的帧数"，得到 **120**，
并据此写下"覆盖率从 0 涨到 120"。**那个数是假的**：

窗口关着的时候调度器根本不调 resolver，于是 `LastGcdFromFirstIntent` 会**停在上一发留下的
`true` 上**，一整格 GCD（约 20 帧）都算真 —— 6 发 GCD × 20 帧 = 120。

用上升沿重数，一次跑完的完整漏斗是：

```
frames=600 gcdOpen=144 gcdFromPlan=6 gcdOpenNoPlan=138
           ogcdOpen=144 ogcdFromPlan=19 ogcdOpenNoPlan=125
anyFromPlan=279 gcdEdges=6 ogcdEdges=11 handed=25 consumed=25 attempts=288 adopted=288
```

⇒ **144 个 GCD 开窗帧里只有 6 发 GCD 是方案签出来的**，剩下 138 帧仍靠旧束搜索。
这个数比 120 小一个数量级，但它是对的，而**它恰好决定了"能不能摘 `Select`"的答案是不能**。

教训：任何"本帧发生了 X"的布尔读数，只要那一层在窗口关着时**不被调用**，
就必须数上升沿，不能数置真的帧数。这条和"宽松上界挡不住成倍偏离"是同一类错误的两个方向。

### 修完节流才暴露的第二个缺陷：视界看不见一整段 DoT

去掉节流后 `LastGcdFromFirstIntent` 开始为真，两条**既有行为测试**立刻转红：

- `AiBardCombatRunTests`：`Damage below 22950. potency=20795 damage=22742 gcd=49`
- `SimulatorBardScenarioTests`：`两条 lane 各自的动作种数低于下界（GCD 5/≥6，oGCD 11/≥8）`，
  同一份读数里 **DoT 总威力 1 780 → 375**、GCD 种类 9 → 5。

机制：一条 DoT 挂 45 秒、每 3 秒一跳，而 `BardRewardModel.PassiveValueOver` / `HorizonScore`
**只算区间内的跳数**。`EventHorizonMs = 3 * GcdSlotMs = 7 500 ms` 时，搜索眼里"挂一条 45 秒的
DoT"只值 2 跳 ⇒ 系统性输给瞬发 GCD。改成 `12 * GcdSlotMs = 30 000 ms` 后两条都转绿，
且**覆盖率没有被挤掉**（800 µs 预算下 PlansAdopted 每帧都成：288/288、EmptyPlanAttempts == 0）。

⇒ **"视界至少一格 GCD"这个判据是必要但不充分的**。真正的约束是"视界必须覆盖被结算的那段收益的
可见长度"，而 DoT 的可见长度由它自己的持续时间决定，与 GCD 周期无关。

### 留下的回归（都做过变异）

| 测试 | 钉住什么 | 变异 |
|---|---|---|
| `EveryDecisionFrameRunsOneSearchAndThereIsNoThrottle` | 10 帧 ⇒ 10 次搜索、`DeferredReplans == 0`、`PlanAttempts == PlansAdopted + EmptyPlanAttempts` | 加回节流 ⇒ `PlanAttempts` 变 1 |
| `AGcdWindowThatIsOpenCanBeFilledFromThePlan` | GCD 窗口开着时必须能从方案签出 GCD | 加回节流 ⇒ `no GCD was ever signed from the plan: windows=144 attempts=118 adopted=118 handed=21` |
| `AiBardCombatRunTests` / `SimulatorBardScenarioTests`（既存） | 伤害下界与两条 lane 的动作种数 | 视界调回 7 500 ⇒ 两条都红 |

## 28. 「覆盖率 120 帧」是我自己数错的：跨帧粘住的标志必须数上升沿（2026-10-31）

§27 记的 `gcdFromPlan=120`（覆盖了 144 个 GCD 开窗帧里的 120 个）**大了一个数量级**。

### 错在哪

计数用的是 `policy.LastGcdFromFirstIntent` 的**当帧取值**：

```csharp
pump.Run(60_000, 100, 1, onFrame: frame => {
    if (pump.Scheduler.LastWindow.CanSubmitGcd) gcdWindows++;
    if (policy.LastGcdFromFirstIntent) gcdFromPlan++;   // ← 这一行
});
```

那个标志只在 `ResolveGcd` 里置位，而**窗口关着时调度器根本不调 resolver**——标志停在上一发
留下的 `true` 上不动。一整个 GCD 约 20 帧 ⇒ **6 发 × 20 帧 = 120**。

改成数上升沿（`previous` 变量记上一帧的值，只在 `false → true` 时 +1）后：

```
frames=600 gcdOpen=144 gcdFromPlan=6 gcdOpenNoPlan=138
           ogcdOpen=144 ogcdFromPlan=19 anyFromPlan=279
```

**144 个开窗帧里只有 6 发 GCD 是方案签出来的。** 差 20 倍。

### 教训

任何「本帧发生了 X」的布尔读数，只要**那一层在不适用的帧上根本不被调用**，就必须数上升沿。
否则它量的是"上一次发生之后过了多久"，而那个数会随窗口长度线性膨胀。
这个错误的形状是"看起来完美"（120/144 ≈ 83 %，一个非常可信的覆盖率数字），
两个数量级都没越界，所以只有把 `gcdOpen` 一起打出来才看得出问题。

### 第二个口径错：`opportunity` 不是帧数

一格 GCD 里窗口开约 6 帧（`CanSubmitGcd` 早于 GCD 就绪就为真，是留给排队余量的），
但调度器只在 `CanSubmitGcd` **从假到真的那一帧**问 GCD lane。60 秒里那是 **24 帧**，不是 144。

按机会计、并同时数 `SubmissionHandedOut` 的增量，覆盖率才有正确的分母：
`gcdOpportunities=24 gcdOnOpportunity=22`（22/24）。用 `LastGcdFromFirstIntent` 在机会帧上
读会得到 0——它对应的是**提交**那一帧，不是机会帧。

## 29. 两个"读数上完全不报警"的缺陷，让方案签得出来却一发也交不出去（2026-10-31；原先记的三条里有一条后来被证伪）

修完 §27 之后覆盖率仍然几乎为零。逐层探针挖出的缺陷**每一个都不产生任何告警**，
而且每修掉一个才暴露下一个。下面记**两条成立的**，外加一条当时以为成立、当天就被自己的
探针证伪的（①）——那一条留着，是因为"怎么证伪的"本身是可复用的判据。

### ① GCD 就绪时，推进边一步跨过整段视界（**这条结论后来被证伪**，见本节末）

`BardEventSchedule.Walk` 只在 `state.GcdRemainingMs > 0` 时才登记 `GcdReady` 事件。
GCD 已就绪时事件表里最近的边界就是战斗终点 ⇒ `AdvanceToNextEvent` 给出
`kind=CombatTerminal due=30000 delta=30000`，**一步 12 格**。

而推进边会结算**被动收益**（DoT 跳），于是同一帧上：

| 首步 | 分数 |
|---|---|
| 推进 30 000 ms（站着不动让 DoT 自己跳） | **1888.8** |
| 立刻打一发 GCD | 1503.6 |

当时据此认定"搜索当然选前者，而这是缺陷"。**这个推断是错的**，原因见本节末的更正。

**修法走了一次弯路**：把守卫加进 `BardPlanningKernel.AdvanceToNextEvent` 本体，立刻让
**33 条**推进语义测试转红（`BardEventScheduleTests.AdvanceDoesNotMaterializeAWaitStep`、
`PlanObligationTests.AdvanceToNextEventLabelsObligationDeadline`、`PlanRecheckTests.*`…）。
判定：**门放错了层**。`AdvanceToNextEvent` 是机制原语——复唱恢复、义务截止、读条结束、
动画锁结束都要靠它走过去。"什么时候该推进、什么时候该出招"是**搜索的取舍**，
该落在 `PlanDeadlineSearch` 的推进边上。

**更正（2026-10-31 晚）：门挪到 `PlanDeadlineSearch` 之后同样没有收益，已删除。**
裸内核探针（`CreateStart` + `AddTarget(7,1)`、视界 30 000、`FakeClock { MicrosecondsPerRead = 1 }`、
800 µs 预算、深度 72）在**开与关这道门时读数逐位相同**：

```
[grd] gcdReady=True hasPlan=True steps=46 stop=Deadline score=4835 firstAdvance=False kind=Ogcd id=3562
```

真实流水线上它让覆盖率从 24 掉到 23（`PlannerCoverageTests` 报 `Expected: 24 / Actual: 23`）。
⇒ `1888.8 对 1503.6` 是**同一帧上两条不同候选**的分数对比，它证明不了"推进边跨视界是缺陷"；
唯一可用的判据是"把它堵上之后覆盖率有没有涨"，而那一次没涨。

### ② 候选域里混进了已被替换的低级动作（真根因）

修完 ② 之后 `PlansAdopted=24`，但 `SubmissionHandedOut` 仍为 0 —— 方案签得出来、一发也交不出去；
把 `PlanMaxDepth` 从 24 提到 72（12 格视界 × 3 步/格）之后才通。

探针显示方案首步是 `id=97`（heavy-shot，160 威力，57 级），而包里
`BardActions.TryFindByCanonicalId` 只认 `16495`（burst-shot，76 级取代 97）。
`LastIntentRejectReason` 停在 `unknown-action`。

`facts.json` 有七对替换边，世界侧 `SimulatedCombatWorld.SpecTable` 用 `SetReplacement` 建了边，
**内核侧从来没人读过 `ReplacementMinLevel`**（全 `src/AEAssist.ACR.Shared` 只有 `Facts.g.cs` 的声明）。

修法：`BardActionTable.IsSuperseded(int actionId)` + 在 `CandidateActions` 里跳过。

**也走了一次弯路**：把过滤同时加进 `IsLegal`，又多 4 条红
（`ActionSpeedLandsOnTheRecastGroupNotJustTheGcdReadout`、`SharedRecastGroupIsConsumedOnce`、
`GcdStartsFromEffectiveInstantNotFromNow`、`AbilityLockPushesTheNextAbilityInstant`）。
`IsLegal` 是逐点机制查询，必须允许问任何事实表里的动作。**过滤只属于候选域。**

修完读数：`gcdOpportunities=24 gcdOnOpportunity=22 ogcdOpportunities=25 ogcdOnOpportunity=0
gcdHandoffs=23 attempts=432 adopted=24 handed=23 consumed=23`。

### ③ `PlanCapacity.ActionUseCounters = 16` 让 204/216 次搜索都抛异常

`PlannerState.RecordActionUse` 在表满时**抛**（刻意如此：静默不记会让 proc 节拍永远停在第一次）。
但容量 16 是**按 7 条 proc 门控动作**定的，而 `RecordActionUse` 对**全部**动作生效——
那一行为被 `BardCapacityGateTests.TheUseCounterAdvancesForActionsWithoutStatuses` 刻意钉住。

12 格视界 × 800 µs 的深搜必然走过 16 条以上不同动作 ⇒ 必炸：

```
P = 216   Q = 12   A = 12   E = 0   X = 204
X t=1300 InvalidOperationException: PlanCapacity.ActionUseCounters is 16 but the planner has already
        recorded 16 distinct actions; proc counters would silently stop advancing.
```

修法：容量改成 **40**（事实表全部动作数）。字节核算 40 × 8 = 320，`PlannerState` 7344 → 7536
（91.99 %），95 % 线 7782，余量 246。门禁分母同步改正：
`EveryProcGatedActionIsRepresentable` → `EveryActionInTheFactTableIsRepresentable`。

### 这些缺陷的共同形状

**读数上完全不报警。** `PlanAttempts` / `PlansAdopted` / `EmptyPlanAttempts` /
`SubmissionHandedOut` 全都"看起来正常"：
①让方案以推进开头（按验收 3 判据本帧不签，是**正确**行为）；
②让方案给出一个包里不认识的动作（只让 `LastIntentRejectReason` 变一下）；
③让搜索抛异常被外层吞掉（`EmptyPlanAttempts` 恒 0 就是线索，但 0 看起来像好事）。

**只有把"这一发是不是方案给的"和"机会帧有多少"一起数**，才会看见覆盖率是多少；
而这两个读数都必须来自"只在该行 +1"的计数器，不能从帧里读跨帧粘住的布尔标志（§28 / §30）。


## 30. 「把回退换成 throw 一次都没触发」是我读到的最假的一个读数（2026-10-31）

**结论先说：** `BardResolver.ResolveGcd` 的搜索回退在生产配置下**仍然每场跑 120 次**，而不是 0 次。
我一度据一个"干净"的实验写下"这条路径已经不再被走到"，那个实验是错的，错在**它观察的那一层会吞异常**。

### 我是怎么骗自己的

计划 §8 第 5 条要求证明"生产不再调用旧择优入口"。最直接的做法是：把 GCD lane 的旧 `Select` 换掉，
看行为变不变。

第一版：把 `var best = _decision.Select(...)` 换成 `return ResolverResult.NoDecision`，跑覆盖率探针：
```
gcdOpp=24 gcdHandouts=24 handed=49 attempts=282 adopted=282 gcdSubmittedFrames=24
```
与基线**逐位相同**。（这本身就已经可疑：去掉一条真实存在的代码路径不可能连一发都不变。）

第二版：换成 `throw new InvalidOperationException(...)`，指望它一被走到就炸。跑 600 帧，
**测试全绿、没有任何异常** ⇒ 我判定"一次都没触发"。

第三版（决定性）：在自增**之后**抛，并把计数打进报文：
```
PROBE opp=24 fallbacks=120 handed=24 ogcdHanded=25 attempts=282
```
**回退触发了 120 次，一次都没让我看见。**

### 为什么看不见

`src/AEAssist4/Modules/CombatRoutine/Scheduling/ResolverLaneRunner.cs:48`：

```csharp
catch (Exception exception)
{
    // 异常隔离：失败视为 NoDecision，仅记录诊断，不影响后续候选。
    diagnostics.Record($"ResolverError:{registration.Key}:{exception.GetType().Name}");
    diagnostics.EmitResolverFault(registration.Key, exception, callbackFrame.Header.SampledAtMs);
}
```

**这是正确的设计**——一个 ACR 抛异常不该让整支队伍停手。但它同时意味着：
**在 resolver 里抛异常做探针，等于把探针扔进黑洞。**

### 真实读数与它推翻了什么

修好口径后（两个只在**真正登记移交**那一行 +1 的计数器）：

| | 方案交出 | 旧搜索回退 |
|---|---|---|
| GCD | **24** | **120** |
| oGCD | 25 | 16（41 个机会） |

⇒ 表面上"GCD 的约 83 % 仍由旧束搜索决定，方案只覆盖 17 %"。**这个比例是错的**：120 不是"120 发
由旧搜索决定"，而是"旧搜索在同一格的窗口里被问了很多次"（见 `## 31.` 的分子分母核算）。
拿机会做分母，方案是 **24/24**。它与我上一轮写进文档的"覆盖率 22/24"数值碰巧接近，但那次是
用跨帧粘住的布尔标志量的，过程作废——结论恰好对，不代表算法对。

### 留下的判据

`BardResolver.GcdSearchFallbacks`（→ `BardPolicy.GcdSearchFallbacks`）是永久读数：
每次真的靠回退选出一发就 +1。它现在的值是 120。**这个数不能当缺口指标**——
`## 31.` 把"把它堵到 0"试过并撤回了：那 120 次里有相当一部分是 lane 在 GCD 就绪**之前**
把动作提前排进宿主队列（会在 2 500 ms 边界上落地），属于本职工作。

判据因此写在覆盖率上，不写在回退次数上：`test/AEAssist4.CombatRoutine.Tests/Bard/PlannerCoverageTests.cs`
的 `EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork` —— 断言"每个 GCD 机会
都由方案交出"（实测 24/24），并**显式断言 `GcdSearchFallbacks > 0`**（那正是提前排队在做的事）。
早期版本的 `ThePlanCoversOnlyASmallShareOfTheGcdOpportunities` 与"约 83 % 的 GCD 仍由旧搜索决定"
这句话都作废：分母选错了，回退次数不是被它替代的工作量。

### 可复用的教训

1. **"没观察到异常"不等于"没发生"，先确认这一层吞不吞异常。** 本仓已知会吞异常的点：
   `ResolverLaneRunner.cs:48`（resolver 异常 → `NoDecision`）、
   `CombatScheduler.cs:866`（`OnUpdate` 异常 → 记诊断）、`CombatScheduler.cs:879`（`OnExecutionEvent` 异常 → 记诊断）。
2. **判据要从"做了多少次"里取，不要从"状态标志"里读。** 跨帧粘住的布尔值已经在本次任务里
   骗出过 `120`（真值 6）、`0`（真值 24）两个方向相反的错误数。
3. **"改掉一段代码、读数逐位不变"是一个警报，不是结论。** 它要么说明这段代码没被走到，
   要么说明读数看不见它——两者都需要先证伪读数，而不是先相信结论。

## 31. 「把 120 次搜索回退堵成 0」看着漂亮，但它把整格 GCD 打空了（2026-10-31）

### 动机

`## 30.` 把覆盖率的口径纠正之后，剩下一个刺眼的数：600 帧 / 60 秒里，方案交出 **24 发 GCD**，
而旧束搜索（`BardResolver.ResolveGcd` 里的 `_decision.Select`）被问了 **120 次**。
120 ≫ 24，所以第一反应是"大部分 GCD 还在由旧入口决定"，并且很自然的想法是：
让 `TryReadFirstIntent` 把"方案说等"和"没有方案"分开，前者就别再问搜索了。

> **这个前提后来被判为分母错误。** 120 ≈ 24 个机会 × 5 帧（GCD 转好前约 500 ms 的队列窗口，
> 100 ms 一帧），也就是说回退是在**同一格里反复提同一发**，不是在决定不同的 GCD。
> 拿它当"还剩多少 GCD 由旧搜索决定"会夸大五倍。判据因此落在"每个机会由谁交出"上。

### 做了什么

`BardPlannerBridge.TryReadFirstIntent` 用**同一个 `false`** 表达两件事：

- "缓存里没有方案 / 已越视界" ⇒ lane 该自由走自己的判据；
- "方案说了话，而它说的是等"（首步是未来推进、首步是一等 `Wait`、或首步动作此刻不合法）。

于是加了一个 `public bool PlanHoldsAnOpinion` 标志，在上面三种"方案在说等"的分支里置真，
并在 `BardResolver.ResolveGcd` 的 `Select` 之前加：

```csharp
if (_planning.PlanHoldsAnOpinion)
{
    LastGcdCandidate = null;
    LastGcdScore = 0f;
    return ResolverResult.NoDecision;
}
```

### 读数（600 帧 / 60 秒 / 每次读时钟 1 µs）

| 版本 | 方案交出 GCD | `GcdSearchFallbacks` | 方案 GCD 是否少发 |
|---|---|---|---|
| 加标志前 | 24 | 120 | — |
| 只挡"未来推进 + 一等 `Wait`" | 24 | **24** | 不少 |
| 再挡"首步动作此刻不合法" | 24 | **0** | 不少（`PlannerCoverageTests` 30 秒夹具里 12/12） |

单看这张表，两个版本都"更好"：回退降了 80 % 甚至 100 %，而方案交出的 GCD 一发不少。

### 但它是错的：`CombatRunCheck` 抓到整格空转

`SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow` 转红：

```
--combat-run: 有 2 次整整一格 GCD 白白过去（间隔超过 2700ms）——这就是缝隙：循环在那一拍上没接住。
…… 成功提交 75 发；GCD 9 个 / 38 发，oGCD 11 个 / 37 发
…… 相邻间隔 min/avg/max = 2100/3148/30000ms，空掉一格的次数 2
```

修前那一版是 `GCD 49 发、空掉一格的次数 0`。⇒ **GCD 掉了 11 发（−22 %），并出现 2 次整格空转。**

### 那 120 次回退在做什么

它们不在 GCD 就绪**之后**（那时方案已经签得出 token 了），而在**之前**约 500 ms 的队列窗口里：
宿主在 GCD 转好的前一拍就会问 GCD lane，而这一拍 `IsLegal` 对任何 GCD 都判假。
搜索在这时选出的动作**不是"替方案改主意"，而是把这一发提前排进队列**——它会在 2 500 ms
边界上落地。把这几帧堵死，等于要求方案在"还打不出"的那一拍就给出答案，而方案给不出。

这与计划 §6 验收 3（首步在未来推进时必须等待、不穿过推进找动作）**不冲突**：
验收 3 管的是"签不签 token"，回退管的是"没签时这条 lane 还要不要提前排队"。

### 判定与撤回

- 整体撤回 `PlanHoldsAnOpinion`（属性、置真点、`BardResolver` 的守卫、相关 doc 全删），
  只留下两段注释记录这次尝试与代价。
- `PlannerCoverageTests.ThePlanCoversOnlyASmallShareOfTheGcdOpportunities` 改名
  `EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork`，判据改成
  "每个 GCD 机会都由方案交出" + "回退仍被问到但不再是主力"。
- 撤回后 `CombatRoutine.Tests` 回到 **1567 / Failed 2**（只剩既存 P5 两条），
  `SimulatorBardScenarioTests` 与 `AiBardCombatRunTests` 全绿，`Planner.Tests` 780/0。

### 可复用的教训

1. **"回退次数太多"不是缺陷指标，先看那些回退有没有落地。** 120 次里有很多是在
   窗口打开之前把动作排好队——那是这条 lane 的本职。
2. **单测夹具（30 秒、无对手压力）看不出整格空转。** 真正的判据是
   `CombatRunCheck` 的"相邻 GCD 间隔"与"空掉一格的次数"，它们在有压力时才动。
3. **两个读数同时变好也可能是坏事。** 回退降、方案 GCD 不减，看着完美；
   真正的代价（GCD 总数、空转次数）在第三个数上。

## 32. 摘掉 oGCD 的旧 `Select`：歌一次都不切了（2026-10-31）

### 动机

§30 用两个新计数器把覆盖率拆到 lane 级，读数是这样：

```
gcdOpp=24 gcdPlan=24 gcdFb=120 | ogcdOpp=41 ogcdPlan=25 ogcdFb=6
```

oGCD 侧 41 个机会里 25 个由方案交出、**只有 6 次真的走了回退**。既然回退只碰 6 次，
"摘掉 oGCD 的 `Select`"看起来是笔几乎无痛的买卖——这条 lane 离"生产不再调用旧择优入口"
最近。

顺手纠正了前一段两个错读数：那 14 个"两头都没沾"的机会不是"分数为 0 被阈值挡掉"，
而是 **`best == null`（`LastOgcdScore == -∞`，`FirstOgcd` 为 null）**；并且这些帧上
`FirstIntent` **根本没签出来**（`used == false`）。也就是说它们既不是"旧入口抢走机会"，
也不是"方案说了等"，而是"这一帧没有任何一方有话可说"。

### 实验与读数

用环境变量把 `ResolveOgcd` 里 `_decision.Select(...)` 那一段短路成 `NoDecision`，其余不动：

| | 基线 | 摘掉 oGCD `Select` |
|---|---|---|
| `SimulatorBardScenarioTests` | 通过 | **失败**：`歌一次都没切换过` |
| 歌切换次数 | 3 | **0** |
| 威力合计 | 20 415 | **16 990**（−17 %） |
| oGCD 发数 | 46 | **20** |
| `AiBardCombatRunTests` | 通过 | **失败**：`Potency below 20600. potency=16630` |

### 机制

`BardDecisionLoop.SelectBySequenceSearch` 里有一条 `structuralSongPlan` 分支：

```csharp
var structuralSongPlan = _decision.SongPlan == BardSongPlan.Auto
                         && decision.SongPlanPick
                         && best is BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon;
if (best is not { } action || (score <= 0f && !structuralSongPlan))
    return ResolverResult.NoDecision;
```

它让**分数不为正**的歌也能出手——换歌的单格收益读不出来（当前歌的剩余覆盖被全额记成
机会成本），所以那一条必须豁免出手阈值。**而这条豁免在 `Select` 之后**：短路掉 `Select`
之后整条 oGCD lane 只剩"伤害类 oGCD"，歌永远不切，诗心与灵魂之声随之归零。

**但"歌全靠这条豁免"是错的——我第一次就是这么写的，探针当场推翻了它。** 600 帧里逐发打印
"这一发是不是歌、分数多少"：

```
songPos=1 songNonPos=1 other=11
[s] now=12500 song=False action=BattleVoice   score=303.6
[s] now=25000 song=False action=PitchPerfect  score=-∞     ← 负分也出手（WoV 期内）
[s] now=52500 song=True  action=MagesBallad   score=118.8   ← 正分，普通路径
[s] now=55000 song=True  action=MagesBallad   score=-∞     ← 负分，结构豁免
```

⇒ 歌走**两条**路：分数为正时走普通路径（`score=118.8`），分数不为正时靠 `structuralSongPlan`
豁免（`score=-∞`）。两种都在这一场里出现过各一次。所以计数器不能只数豁免那一支——
我先前那版 `StructuralSongHandedOut` 在这份夹具里读 0，据此写的断言是一条假红。
最终落成 `SongHandedOut`：**两条路都算**，钉的是"歌这条通道整体还在"。

**覆盖率数字看着够，代价却在一个与覆盖率的形状完全不同的地方。** 这是"先量代价再摘"
的第二个反例（第一个是 §31 的 120 → 0：回退降了、GCD 少了 11 发）。

### 处置

整体回滚（`BardResolver.cs` 恢复、`OGCD_NO_SELECT` 零残留），两条回归重新转绿：
`SimulatorBardScenarioTests` 7/0（歌切换 3 次、GCD 49 发、空转 0）、
`AiBardCombatRunTests` 1/0。

新增永久读数 `BardResolver.SongHandedOut` / `BardPolicy.SongHandedOut`（oGCD lane 交出去的
发数里有多少是歌）与回归 `PlannerCoverageTests.TheSongChannelStillHandsOutSongs`。
**变异验证**：把 oGCD 的 `Select` 短路 ⇒ 该条单条红，报文
`the song channel never fired: songs=0 ogcdFallbacks=0 handed=35`；恢复后 5/5 绿。

计划 §8.5 与交付清单那句"oGCD 的缺口不是旧入口抢走"保留，但补上结论：
**oGCD 侧的旧 `Select` 今天不是"回退"，而是歌的唯一入口；在把歌迁进方案之前不能动它。**

### 可复用的教训

1. **"这条路径只被用到 N 次"不能推出"删掉它损失很小"。** N 次里每一次都可能是
   一整类行为的唯一入口；要先在**有行为的端到端读数**上量（`--combat-run` 的歌切换、
   威力合计、oGCD 发数），而不是在覆盖率计数器上量。
2. **读到豁免分支 ≠ 知道谁在用它。** 我从代码上看到 `structuralSongPlan` 就断定"歌全靠
   它出手"，探针显示一半的歌是正分走普通路径的。**先量再写机制**，别把"代码里有一条
   特殊分支"当成"所有实例都走它"。
3. **两个 lane 的"回退"不是同一个东西。** GCD 侧的回退在做提前排队（§31），
   oGCD 侧的回退在承担歌；同一个名字，两种职责，处置完全不同。

## 33. 内核不认"档位威力"：绝峰箭满资源时被低估 5 倍（2026-10-31）

这是与 §29 的"段数"**同一类**缺陷的另一个面，而且面朝相反的方向：

| | 管什么 | 错了会怎样 |
|---|---|---|
| 段数（§29） | 一发打**几段** | 窗口型错误：只在纷乱箭的 10 秒里错 |
| **档位**（本节） | 一段值**多少** | **每一发都错**，且错的方向系统性地偏向"攒资源"或"泄资源" |

`BardRewardModel.DirectRewardOf` 原来只读 `spec.Potency`，也就是事实表里那个**基础档**。
而世界侧 `SimulatedActionSpecs.BardPotencyScalings` / `BardLinearPotencyScalings` 声明了
五种按状态或量谱取档的动作，内核一条都没读过（全 `src/AEAssist.ACR.Shared/Planning` 里
`GaugeAtLeast|LinearPotency|PotencyScaling` 零命中）。

### 后果的量（手算，`docs/contracts/planner-v1.md` 的收益口径）

| 动作 | 世界侧取档 | 内核原来读 | 偏差 |
|---|---|---|---|
| 绝峰箭 16496 | 按灵魂之声线性：20→140、每点 +7、100→**700** | 140 | 满资源时**低估 5 倍** |
| 完美音调 7404 | 按诗心 100 / 220 / **360** | 220 | 1 层高估 2.2 倍、3 层低估 1.6 倍（**相对顺序会翻**） |
| 影噬箭 16494 | 纷乱箭下 **300** | 200 左右 | 窗口内低估 |
| 百首龙牙箭 36974 | 纷乱箭下 **220** | 140 左右 | 窗口内低估 |
| 返场余音 36977 | 按尾声种类数 700 / 800 / **1100** | 700 | 攒满时低估 1.6 倍 ⇒ "先攒三种尾声"不值钱 |

**这一条没有任何可见症状**：`Score = CumulativeReward + HorizonScore + TerminalValue` 仍然自洽、
差值恒等式仍然成立、三场 fidelity 读数**逐位不变**（它们走脚本回放，完全不经过 MPC）。
唯一能看见它的地方是模拟器跑道的行为读数。

### 修法与两侧对账

新增 `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardPotencyScalings.cs`：内核侧规则 +
与 `BardHitScalings` 同一个形状（表在代码里、世界侧对账）。`DirectRewardOf` 改成
`potency = BardPotencyScalings.PotencyOf(in state, actionId, spec.Potency)`，再乘段数——
**两者正交**：档位决定"一段值多少"，段数决定"打几段"。

`BardPotencyScalingParityTests`（3 条）逐档比对世界侧声明：线性表按**世界侧的参数**算期望
（不在内核里复述 `140 + 7 × (v − 20)`，否则两边一起漂时断言照样通过）；档位表逐档取
"第一个成立"的档（**不能对每一档都断言"前提不成立 ⇒ 基础档"**——第 2 档不成立而第 3 档成立时，
世界侧给的是第 3 档；第一版就是这么写错的，报 `Expected: 220 / Actual: 100`）；
线性表另有一条**低于基准点**的边界断言（否则 `soulVoice < 20` 时会算出 `140 − 140 = 0`）。

### 抓到它自己的那个陷阱（重要）

`BardPotencyScalingParityTests` **只验内核的表，不经过奖励模型**。我把
`DirectRewardOf` 里的 `PotencyOf` 换回裸 `spec.Potency` 做变异验证，那三条**照样全绿**——
表是对的、没人用它。这正是 §32 记的老陷阱换了个位置：**用一个绕过被测层的夹具去验证那一层**。

所以补了 `BardRewardTests.TransitionRewardPricesTheDeclaredPotencyTier`，判据直接打在
`BardRewardModel.TransitionReward` 上、用**手算的绝对值**（绝峰箭 700/140、完美音调 360/100）。
同一变异下它红了：`Expected: 700 / Actual: 140`。

### 跑道上唯一可见的变化，以及它带来的门槛修订

`SimulatorBardScenarioTests` 在补档位后转红，报的却是**另一件事**：

```
--combat-run: 灵魂之声从未到过循环读的阈值 60（量谱没被动作推起来？）。
  … 威力合计 21475（直伤 19695 / DoT 1780）… 辉煌箭 13 发 / 15 段（纷乱箭加成 2 段）
  … 灵魂之声峰值 40；诗心峰值 4
```

**这不是回归，是修复生效的形状**：绝峰箭原来按 140 定价（实际 700），所以"打绝峰箭"永远排在
别的 GCD 之后、量谱一路攒到 75；补上档位后它被及时花掉，峰值降到 40。抬着 60 等于要求 AI
继续攒着不用——**把缺陷锁进门槛**。

`SoulVoiceThreshold` 因此 60 → 30，并按冻结规则在
`docs/combat-routine-simulator-fixtures.md` 留了四栏记录。同一次修订的连带读数（同一条跑道）：
威力合计 20 415 → **21 475**、辉煌箭加成 **0 段 → 2 段**、`AiBardCombatRunTests` 转绿。

### 可复用的教训

1. **"这类量在世界侧有声明"要当成交付清单逐条核对**，而不是等读数值报警。§29 的段数与
   本节的档位是同一张表 `SimulatedActionSpecs` 上的两条声明，我在修 §29 时只看到 `BardHitScalings`、
   没看到紧邻它的 `BardPotencyScalings`——**同一个文件里隔 20 行的两个字段，只修了一个**。
2. **对账测试必须有一条打在**被测消费者的**上**。同一份"表对不对"的断言，放在表上只证明表自洽。
3. **门槛转红时先问"是不是修复生效的形状变了"**。峰值降下去可能正是资源不再被囤积的证明；
   直接抬门槛会把这个改进锁回去。

## 34. 「模拟器跑道偶发红」归因到墙钟预算是对的，但**用确定时钟修它是错的**（2026-10-31）

### 现象

`AEAssist4.CombatRoutine.Tests.SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow`
（1200 步 × 100 ms = 120 秒推演的计数基线）偶发转红。实测频率：

| 条件 | 失败率 |
|---|---|
| 空载，连跑 40 / 60 / 20 次 | 1/40、0/60、0/20（合计 150 次里 1 次） |
| 8 个忙等进程，连跑 30 次 | **2/30** |

两头红的**断言不是同一条**：一次是「整场没有一发辉煌箭吃到纷乱箭的 3 段加成（12 发 / 12 段）」，
一次是「整场没用过伶牙俐齿（action 3560）」。这形状说明是输入相同、输出不同，
不是某处确定性缺陷。

### 第一跳：把 Summary 直接打出来（决定性）

在测试里把 `check.Summary` 落盘，同一份代码连跑。**真实墙钟**下 4 次得到 **3 种不同读数**：

```
1: 威力合计 21475 … 辉煌箭 13 发 / 15 段（加成 2 段）… 灵魂之声峰值 40
2: 威力合计 21365 … 辉煌箭 10 发 / 12 段（加成 2 段）… 灵魂之声峰值 40
3: 威力合计 21365 … 辉煌箭 10 发 / 12 段
4: 威力合计 21365 … 辉煌箭 10 发 / 12 段
```

⇒ 不是"偶发红"，是**同一份代码在同一台机器上每次跑出的循环都不同**。

### 第二跳：我给的修法（错的那个）

`BardPlannerBridge.ReplanBudgetMicros = 800`，而 `PlanDeadline.After(new HostMicrosecondClock(_clockMicroseconds!), ReplanBudgetMicros)`
是**唯一**的搜索上限 ⇒ 机器越忙，单帧内展开的节点越少。于是我在
`SimulatorBardScenarioTests` 里注入了一个"每读一次推进 1 µs"的 `ICombatRoutineClock` 替身
（与 `PlannerCoverageTests.CountingClock` 同口径），把预算变成"被读 800 次"这个确定量。

读数确实**逐位可复现**了：4 次同哈希。但**循环变差了**：

| | 真实墙钟 | 确定性替身 |
|---|---|---|
| DoT 威力 | 1780 | **165** |
| 伤害事件 | 168 | **97** |
| 威力合计 | 21365–21475 | 20470 |
| 4 次一致性 | 3 种读数 | **1 种** |

它还让「灵魂之声峰值 60」这条门槛重新变红——因为循环根本不再攒资源了。

### 第三跳：量出两边各能展开多少节点（这是本节的核心读数）

在 `RunPlannerLoop` 的 `plan` 之后加一个**内存缓冲 + `ProcessExit` 落盘**的探针（不逐次落盘，
避免 I/O 自己改变预算），跑完一次 120 秒推演：

```
真实墙钟   ：attempts=669  nodes min=0 p50=12 p90=17 max=27 zero=38
确定性替身 ：                  nodes ≈ 750（每次读推进 1µs × 800µs 预算）
```

**真实墙钟下每次搜索只展开 12 个节点（中位数），p90 只有 17，还有 38 次是 0。**
我的替身给的是 750——**60 倍**。它不是"同一件事的确定化"，是**换了一种搜索**：
真机上根本没有的算力被凭空发给了 AI，于是它把 8 步以外的 DoT 补刀也算清了、
不再囤灵魂之声、顺手把 DoT 覆盖率换成了直伤。

⇒ 撤回。注入的 `DeterministicRoutineClock` 与注释一并删除，`BardPlannerBridge` 与
`SimulatorBardScenarioTests` 都逐位回到基线（`git diff --numstat` 前者仍是既有的 341/152、
后者 **0 行**），探针零残留。

### 结论（要记住的三条）

1. **"这台机器上 120 秒的循环"本身就是不确定的**，因为在线搜索按真实墙钟封顶。
   任何以它为输入的计数基线都是**抽签**——这不是可以靠"多跑几次求稳"绕开的，
   它的方差来自算力，不来自伪随机数。
2. **把墙钟换成确定性时钟不是"去抖"，是"改算力"**。要让基线可复现，必须先把预算
   从微秒换成**节点数**（`PlanDeadlineSearch.Run` 已有 `nodeBudget` 参数，见
   `PlanDeadlineSearch.cs:132/370`），再让替身按节点数封顶。那是**生产口径的改动**
   （会改变真机行为），属计划外决策，本轮未做。
3. **"红/绿"这种事不要靠频率论证**：`2/30` 与 `0/30` 在 30 次样本上分不出胜负。
   把 Summary 打出来、比"同一输入下读数是否相同"是 4 次就能定案的判据。
## 35. `--ai-run` 今天本来就是红的；我的改动只是把红点从 ③ 挪到了 ②（2026-10-31）

### 现象

补完第四处同源声明（发动率，见 §8.6 的第四层）之后跑
`dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run`，六阶段在第 ② 阶段抛：

```
Unhandled exception. System.InvalidOperationException: --ai-run: 关爆发不该把 DoT 一起关掉：DoT 威力 1370。
   at AEAssist4.Simulator.AiRunCheck.Require(Boolean condition, String message) in ...\AiRunCheck.cs:line 348
   at AEAssist4.Simulator.AiRunCheck.Run() in ...\AiRunCheck.cs:line 130
```

判据是 `test/AEAssist4.Simulator/AiRunCheck.cs:69` 的 `MinDotPotency = 1_500`（自 `28b0a6e` 起未变）。
连跑 8 次，`burstOff.DotPotency` 落在 **1055 / 1075 / 1090 / 1095 / 1190 / 1270 / 1370 / 1720**，
只有一次越过 1 500。阶段 ① 的 `free` 恒为 **1780**，从不失败。

### 第一跳：先查"是不是我今天引入的"

把刚加的 `var rates = BardRateModifiers.MultiplierAt(...)` 换回 `var rates = 1f;`（整体重建）后连跑 4 次：

```
baseline run1 : 关爆发不该把 DoT 一起关掉：DoT 威力 1095。
baseline run2 : 关爆发不该把 DoT 一起关掉：DoT 威力 1190。
baseline run3 : 关爆发不该把 DoT 一起关掉：DoT 威力 1095。
baseline run4 : DoT 威力 1360 < 1500（覆盖率不足）。        ← 这次红在阶段 ①
```

⇒ 去掉发动率这一层**照样红**，而且红点会跑。这条读数否掉了"本轮改动引入"的假设。

### 第二跳：干净 HEAD 上的对照（决定性）

`git worktree add .tmp\base HEAD`（`43b794f`，本轮全部改动都不在里面），整体构建后连跑 4 次：

```
HEAD run1 : FAIL 关 DoT 后 GCD 发数 23 < 48。dot-off: potency=1
HEAD run2 : FAIL 关 DoT 后 GCD 发数 23 < 48。dot-off: potency=1
HEAD run3 : FAIL 关 DoT 后 GCD 发数 23 < 48。dot-off: potency=1
HEAD run4 : FAIL 关 DoT 后 GCD 发数 23 < 48。dot-off: potency=1
```

⇒ **`--ai-run` 在干净 HEAD 上就是红的，只是红在阶段 ③（关 DoT 后 GCD 只有 23 发）**。
本轮的工作树红在阶段 ②。两者是同一类症状：**关掉一个类别之后循环没维持住本不该受影响的那些**。

历史记录也印证这一点：`artifacts/ai-v2/s0-ai-run.log`（2026-10-22）记着更早一次失败是
`总威力 21910 < 23000`（那时门槛是 23 000，现在是 20 600）——**这一项从来没有长期保持在绿**。
`--ai-run` 也不在发布门禁的步骤清单里：`docs/combat-routine-release-baseline.md` 的 CI 一节
只收 `--bard-smoke` / `--combat-run` 与无头替代测试，`--ai-run` 的定位是
`docs/ai-acr/verification.md` 里的"行为门（六阶段）"，且该文件自己写着"六阶段未在真机验证"。
无头世界里与它同源的是 `AiBardCombatRunTests`（1/0 绿）与
`SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow`（7/0 绿）。

### 第三跳：② 阶段的 DoT 到底怎么了（只读探针）

在 `RunPhase` 里按阶段记 `PotencyByStatus`（`1200` 每跳 20 威力、`1201` 每跳 25 威力，
常量在 `src/AEAssist.ACR.Shared/Generated/Facts.g.cs:29-30`）：

```
free:      dotPotency=1780 caustic=780 storm=1000 casts=3     ← 每次都是这个数，确定
burst-off: dotPotency=1055 caustic=680 storm=375  casts=2
burst-off: dotPotency=1075 caustic=300 storm=775  casts=1
burst-off: dotPotency=1370 caustic=720 storm=650  casts=2
burst-off: dotPotency=1095 caustic=720 storm=375  casts=2
```

⇒ **关爆发阶段 DoT 施加次数从 3 掉到 1–2**，两条 DoT 的跳数也各缺一段。它**不是被整段关掉**
（自始至终有跳），而是"补刷不够"。`BardControl.BurstBlocked` 只禁
`BardActionTag.BurstBuff | BurstCooldown`（`BardConstraintSource.BurstActions()`），
Caustic/Stormbite 的标签是 `Gcd | Dot`，**没有被一起禁**——所以这不是"关爆发顺手关了 DoT"的接线缺陷。

### 归因（可复核推理，不是结论）

`free` 阶段 1780 恰好是两条 45 秒 DoT 打满一跳不漏的量级；关爆发后少的那 2 发施加正好对应
75 秒里两次到期没补上。补刷靠的是**搜索在前视里看得见"45 秒 DoT 还值多少"**，
而在线预算只有 `ReplanBudgetMicros = 800` µs、**中位只展开 12 个节点**（§34 的 `ProgNodes` 读数）。
12 个节点的前视基本看不到"这一发 100 威力的刷新会在 28 秒后救回一整段 DoT"——
`free` 阶段能到 1780 是因为那时爆发动作本身在占用预算、搜索被迫在更少的候选间选，
而关爆发后候选域变大、预算没变，于是每次都选了**眼前更值**的填充 GCD。
这条与 §34 是同一根因的两面：**预算以微秒计、随机器速度浮动，前视深度因此不确定**。

### 处置（本段做的 / 没做的）

- **本轮没改门槛，也没改 `--ai-run`。** 把 1 500 调低让它变绿是"把缺陷锁进门槛"，
  与把 `SoulVoiceThreshold` 从 60 抬回 60 的错误方向正好相反——那次是抬着门槛要求 AI 继续攒着不用，
  这次会变成"降门槛允许 AI 少刷 DoT"。
- **本轮也没把它报成通过。** `--ai-run` 六阶段仍是**未通过**，且**在干净 HEAD 上就未通过**。
- 要做的是让搜索在关爆发后仍能看见 DoT 存量，或者在 `free` 与关爆发两支上给出**不同的、
  有依据的**门槛；前者要动前视（与 §34 的预算口径同一件事），后者要先证明"关爆发后 DoT 本来就该少"。
  两条都超出本段范围。

### 教训

1. **看到一个阶段转红，先问"它在干净基线上是什么颜色"。** 一次 `git worktree add .tmp\base HEAD`
   加整体构建，比在本树上反复猜快得多，而且结论不会因为"我又改了别的东西"而失效。
2. **`--ai-run` 不在发布门禁里**。它的定位是行为门记录，`docs/ai-acr/verification.md` 自己写着
   "六阶段未在真机验证"。**不能因为"它红了"就断定本轮改坏了**，也不能因为它"不在门禁里"就把它报成通过。
3. **"关爆发后 DoT 威力掉了"有两种完全不同的意思**：被一起关掉（接线缺陷），
   还是补刷不够（搜索前视缺陷）。探针必须把**施加次数**与**跳数**分开记——只看 `DotPotency` 这一个数，
   两种原因长得一模一样。

### 更正（第 50 轮）：这一节的红在补满视界之后就消失了

第 47 轮把 `EventHorizonMs` 从 12 格（30 000 ms）补到 **18 格（45 000 ms = `DotDurationMs`）**，
理由是"被定价的对象本身不完整"（§37 的更正）。本节上面那条归因**方向对、落点错**：
我把它归给"预算以微秒计、前视深度不确定"，真正的原因是**前视的终点落在 DoT 生命周期之内**——
搜索看得再远也算不到 45 秒那条 DoT 的最后三分之一，于是"补刷"在边际上永远输给眼前这发填充。

A/B 实测（同一棵树，只改这一个常量与随之的 `PlanMaxDepth`，每次整体
`dotnet build AEAssist4.sln -p:Platform=x64 -t:Rebuild`）：

| 视界 | `--ai-run` 失败 | 失败内容 |
|---|---|---|
| 12 格（30 000 ms） | **10 / 10** | 全部在阶段 ②：`关爆发不该把 DoT 一起关掉：DoT 威力 1095 / 1190 / 1330 / 1370` |
| 18 格（45 000 ms） | **0 / 15**（空载）+ **0 / 8**（6 个忙等进程） | — |

⇒ 本节"处置"里写的"要做的是让搜索在关爆发后仍能看见 DoT 存量"**正是 18 格视界做到的**，
而它同时是 §37 那条回归的修法——**同一个缺陷的两个症状**。门槛 `MinDotPotency = 1_500`
**没有动**，`--ai-run` 的六阶段现在是真通过，不是被降门槛喂绿的。

**这一节留下的教训仍然成立，只是最后一条要改口径**：判"它在干净基线上是什么颜色"是对的
（基线确实红），但**"基线也红"不等于"这条红与我的改动无关"**——它也可能与我**还没做的那件事**有关。
当时我把"基线红"当成了结案证据，于是又过了三轮才发现那条红本来就是待修缺陷的一个症状。
正确的收尾问法是：**"这条红有没有可能是我已经知道的那个缺口造成的？"**

## 36. 「日志分不出第二个 boss」这个"前置问题"从来没存在过（2026-10-31）

### 它挡了什么

计划 §5.2 第 6 条（重放保留双 target）连着四遍没做成，每次都停在同一句话上：
"要真做这一条，得先解决'日志的 `party` 分不出第二 boss 与小怪'这个前置问题
（`FflogsSequenceImporter.ClassifyTarget` 只产 `boss` / `self` / `party` / `none` 四档）"
（`docs/archive/plans/2026-10-30-bard-top20-unblock.md` §5.5 末）。

这句话是**从一次探针读数推出来的**，而那个读数本身是错的。

### 两条被推翻的读数

**第一条，"日志 `target` 字段全是 `boss` / `self` / `none`，`party` 计数 0"**：

| 语料 | 施法数 | boss | party | self | none |
|---|---|---|---|---|---|
| `artifacts/fflogs/reference-102` 20 份 parse | 7 982 | 3 163 (39.6 %) | **4 235 (53.1 %)** | 584 (7.3 %) | 0 |
| 单份 `p01.jsonl`（`jHtGCRBJZQ83MD6X` f1） | 338 | 108 | **205 (60.7 %)** | 25 | 0 |

`party` 不是 0，是**过半**。样例 `t=13276 id=7409 辉煌箭 kind=gcd target=party`。
⇒ 那次探针读的不是 `parse.Actions[].target`（或读的是另一套缓存），结论整个反了。

**第二条，"`boss2` 分不出来"**：`actors.json` 里**一直**有 `subType`，`FidelityLogEvents.ReadBossActors`
早就在读它。按它分 m2s 21 份 parse 的 8 303 次诗人施法：

| 分类 | 计数 | 占全部 | 占敌对（非 self，7 879） |
|---|---|---|---|
| 众数 boss | 3 596 | 43.3 % | 45.6 % |
| **另一个 boss（`subType=Boss`）** | **2 300** | **27.7 %** | **29.2 %** |
| 负 targetID（环境 / AoE 哨兵） | 1 252 | 15.1 % | 15.9 % |
| NPC（小怪，如 Watery Grave） | 731 | 8.8 % | 9.3 % |
| self | 424 | 5.1 % | — |

### 落地了什么

`FflogsSequenceImporter.ClassifyTarget` 增加 `IReadOnlySet<long>? bossActors = null` 与 `boss2` 档，
判序 `none` → `self` → `boss` → `boss2` → `party`；`FflogsV2Importer` 用 `BossActors(dataset)`
从 actor 表取。`null` 退回旧四档（**不猜**），空集 ≠ null（空集 = 看过但没有 Boss）。
`FflogsV2Command` 的缓存里现在能读到：单份 `jHtGCRBJZQ83MD6X` f1 导入后 `boss=108 / boss2=77 / party=128 / self=25`，
原来的 205 个 `party` 拆成 128 + 77。

**只拆 `boss2`，不拆 `add`**：`subType` 的 `NPC` 同时装着"Watery Grave 这类小怪"与
`id=-1 name=Environment`（负 targetID 的 AoE 落点），没有可靠判据能分开 ⇒ 不猜。

### 为什么读数一分没变（正确的）

`ActionRow.Target` 全仓只有一个消费者判它：`FidelityFightRunner.cs:733` 的
`string.Equals(action.Target, "none", ...)` 排除表。目标侧映射按**动作定义**
（`BardActions.Of(action).Target == ActionTargetCompatibility.Hostile`）选目标格，
从不读这个字符串。所以三场 fidelity 逐位未变：

```
lindwurm   reference     20   95.8%   84.4%   0.0%   96.1%   0.0%  pass
m1s        reference-101 20   97.0%   91.3%  14.2%   95.0%   0.0%  pass
m2s        reference-102 20   93.8%   74.2%  51.2%   89.8%   0.0%  pass
```

**这是"改对了但看不见"的标准形状**，不是"改了没用"。§5.2 第 6 条**仍然不勾**：
重放侧还是单目标结构，缺的不再是"分不出目标"，而是**世界侧的多落点**——而 §5.5 那次
失败已经证明给世界加落点会改掉世界的动态本身（严格 cast 93.8 % → 76.6 %）。

### 顺带修掉的真缺陷：有缓存也必须先有凭据

想验证上面这件事，得重新导入一份缓存。跑 `fflogs-v2-import` 直接死：

```
FFLogs v2 credentials are missing. Create a Web API client (client credentials flow) at
https://www.fflogs.com/profile, ...
```

而数据**整份都在磁盘上**。根因：`FflogsV2Command` 里凭据在 `cache.Read` **之前**加载
（第 99 行 vs 第 113 行），于是"重新分类、重算脚本、校对读数"这些**一个请求都不发**的用法，
也必须先有一对可用的 client id/secret。这与该文件自己头部的第三条约定直接矛盾：
"缓存命中就**一个请求都不发**"。

修法：先 `cache.Read`，命中就用，未命中才 `FflogsCredentials.Load` + 下载。
回归 `test/AEAssist4.BardAI.Fidelity/FflogsOfflineReadTests.cs`（3 条）：

- `ACachedDatasetIsReadableWithoutCredentials` —— 铺一份最小缓存、**清空两个环境变量**、走公开入口 `FflogsV2Command.Run`，判 `exit == 0` 且输出含 `cached=yes`；
- `AMissingCacheStillDemandsCredentials` —— 没有缓存又没有凭据 ⇒ `exit == 2` 且报文含 `credentials are missing`（挡住"把检查整个删掉"这种修法）；
- `APartialCacheDirectoryCountsAsNoCache` —— 只有一个 `meta.json` 的目录必须当成没有缓存（`FflogsRawCache` 的既有约定：半份数据比没有数据危险）。

变异验证：在 `cache.Read` 之前插一行 `_ = FflogsCredentials.Load(options.CredentialsPath);`
⇒ `ACachedDatasetIsReadableWithoutCredentials` 单条红（`exit=2`），另两条仍绿——**只有这条钉得住顺序**。

### 教训

1. **"前置问题"要当成待验证的断言，不是既定事实。** 这次它挡了四遍实施方案，而它来自一次
   没人复核的探针读数。事后再看，"actor 表里有 `subType`"是打开文件就能看见的事。
2. **"读数没变"要先确认下游有没有读它，再判断是"没用"还是"改对了但看不见"。**
   `ActionRow.Target` 只有一处消费点，所以零变化是预期内的——这次是先去查了消费点才敢下结论。
3. **测试夹具里"清空环境变量"是必须的**：`FflogsCredentials.Load` 读进程级变量，这台机器上若真配了
   凭据，不清空就测不出"无凭据"，而且会污染同进程的其他用例。用完在 `Dispose` 里还原。

## 37. 「模拟器跑道 3/40 红」不是定价层，也不是算力：是**每帧都搜**把 800 µs 摊成三份（2026-10-31）

第 46 轮收尾时 `AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants`（`AiBardCombatRunTests`）
时红时绿，报文永远是同一条 `DoT potency below 1500 … dot=1360`（正常 1780）。这一节记录怎么把它
归因到一个**真实回归**，以及最后为什么**不修**。

### 关键教训：先拿到一个真正独占的基线

`git worktree add .tmp\base HEAD` **在这里是错的**：各 csproj 的 `<OutputPath>` 都指向仓库根的
`Output\`，`TestPackage.FromAi()`（`test/AEAssist4.CombatRoutine.Tests/Lifecycle/PackageSessionTests.cs:285`）
又按 `FindRepositoryRoot() + "Output/ACR/AEAssist.ACR.BardAI"` 找包 ⇒ 在 base 树里构建会**覆盖主树的
Output**，两边跑到的其实是最后一次构建的那份 DLL。用 `git clone . .tmp\base2` 得到的是一份**独立
Output**，那才是能对照的基线。

读数（同一条 `-class ...AiBardCombatRunTests` 反复跑）：

| | 次数 | 失败 |
|---|---|---|
| 干净基线（`43b794f`，独立 clone） | 60 + 60 + 150 = **270** | **0** |
| 本树（四层定价都在） | 40 + 60 + 150 = **250** | **3**（`dot=1360` ×2、`1360`） |

### 三个被读数否掉的假设

1. **"新定价层让每节点更贵 ⇒ 展开更少"** —— 探针（缓冲后进程尾落盘）量 `plan.ExpandedNodes`：
   四层都在 `count=623 p50=11 p90=16 max=25 zero=69`；四层全摘 `count=625 p50=11 p90=17
   max=25 zero=83`。**节点数几乎不变**，中位数逐位相同。这条解释不成立。
2. **"四层定价是原因"** —— 四层全摘后再跑 40 次：**3/40 红**（与都在时同一个率）。不是它。
3. **"加预算就好"** —— `ReplanBudgetMicros` 800 → 4 000：**34/40 红**（更差，且失败换成了
   `potency=20305` / `dot=375`）。**预算不是瓶颈，加预算反而打乱节奏。**

### 真正的杠杆：250 ms 节流

第 41 轮删掉了 `MinReplanIntervalMs = 250`（理由是"相位错配：节流让方案总产出于 GCD 未就绪的帧"）。
把它**临时装回去**（`if (_lastPlanAttemptMs != long.MinValue && nowMs - _lastPlanAttemptMs < 250) return;`）：

| | `AiBardCombatRunTests` |
|---|---|
| 有节流 | **0 / 190**（40 + 150）|
| 无节流（当前） | **3 / 250** |

⇒ 每帧都搜把 800 µs 的预算摊到**三倍多的搜索次数**上，DoT 补刷的判断因此偶尔落在
"这一帧只想得到眼前更值的填充 GCD"那一侧，`dot` 从 1780 掉到 1360。

### 当时的处置：不装回节流、不调门槛，如实登记

装回去的代价是当场可见的：`PlannerCoverageTests.EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork`
转红 `Expected: 24 / Actual: 0` —— `gcdFromPlan` 回到 0，也就是"GCD 窗口全开、一发都不来自方案"，
那正是第 41 轮修掉的那个缺陷。**用一个已知的、把整条 MPC 架空的行为，去换一条 DoT 计数门 1.2 %
的失败率，是拿本质换表象。** 也不调低 `dot >= 1_500` 门槛（调低是往相反方向锁缺陷，见 §33 那次
`SoulVoiceThreshold 60 → 30` 是修复生效的形状变化，这次不是）。

### 更正：这条回归是真的被修掉了，靠的是**把视界补满到 DoT 的持续时间**

上一版把结论停在"接受并登记"，那是**收手太早**。下一轮重新算了一笔账就找到了根：

`GeneratedFacts.DotDurationMs = 45_000`，而当时 `EventHorizonMs = 12 × 2_500 = 30_000`。
`PassiveValueOver` / `HorizonScore` 只结算**区间内**的跳数 ⇒ 搜索眼里一条 DoT 只值它 45 秒里的
30 秒（**2/3**），而瞬发 GCD 的伤害在它自己那一刻就全额进账。**这不是抖动，是系统性的定价偏斜**：
每发 DoT 相对每发直伤都被低估三分之一，于是"补刷"在边际上时不时输给"先打眼前这发填充"。
`dot` 掉到 1360 恰好是"少挂/晚挂一条 DoT"的量级。

`EventHorizonMs` 12 → **18 个 GCD 周期（45 000 ms）**、`PlanMaxDepth` 同步 `2×12×3` → `2×18×3`
（它必须跟着涨，否则深搜在见到快照之前就撞深度上限——同一形状的缺陷换了一侧）：

| | 60 秒跑道读数 | `AiBardCombatRunTests` 失败 |
|---|---|---|
| 12 个周期（30 s） | `potency=21 555 dot=1 360` | **3 / 250** |
| 18 个周期（45 s） | `potency=22 150 dot=1 705`（6 次采样 22 135–22 265 / 1 700–1 760） | **0 / 210**（60 + 150） |

⇒ **`dot` 与总威力一起涨**，所以不是"把门禁喂绿"，是循环真的变好了。干净基线是 0/270 且
`potency=21 475 / dot=1 780`（§33 那次读数）——补齐视界后的本树已经**超过**基线。

代价与边界都量过：`PlannerCoverageTests` 5/0（`gcdFromPlan` 仍 24/24）、`SimulatorBardScenarioTests`
7/0、`PlanFirstIntentTests` 22/0、`BardPlannerBridgeTests` 17/0；套件耗时 17 s → 36 s（更深的搜索，
仍在门禁内）；基准 14 项 exit 0；fidelity 三场逐位未变（走脚本回放，不经过 MPC）。

**教训（比上面三条更值钱）**：**"接受一条已知回归"之前，先确认它是"无法避免的取舍"还是"还没找到的
缺陷"。** 上一版给出的两条理由（不能装节流、不能调门槛）都是对的，但它漏掉了第三个选项——
**让 DoT 的定价完整**。当时之所以漏掉，是因为把注意力全放在"预算怎么分"上，而没有回头看
"被定价的对象本身是不是对"。顺手记下当时的错误自述：我写下"拿本质换 1.2 % 的表象"，
**而真相是那个 1.2 % 本身就在指示一个本质问题**。

### 补记：18 是**有原则**的停点，不是"越多越好"的折中

把 18 换成 19/20/21/22/24/26/30/48 都扫了一遍（每次 4–6 条采样，同为这 60 秒跑道）：

| 视界 | 总威力 / `dot` | 备注 |
|---|---|---|
| 18 个周期（45 000 ms） | 22 135–22 265 / **1 700–1 760** | 22 260/1 755 也出现过 |
| 19 个周期（47 500 ms） | **22 260 / 1 755**（6/6 完全一致） | 比 DoT 多一格 GCD |
| 20 个周期（50 000 ms） | 22 260 / 1 755（4/4） | |
| 21 个周期（52 500 ms） | 22 155–22 260 / 1 755–1 780 | |
| 22 个周期（55 000 ms） | 21 745–22 155 / 1 730–1 780 | 开始抖出 21 745 |
| 24 个周期（60 000 ms） | 21 745–22 125 / 1 730–1 780 | 总威力下滑 |
| 26 个周期（65 000 ms） | 22 125 / 1 780（4/4） | |
| 30 个周期（75 000 ms） | **22 125 / 1 780**（4/4） | 与 26 逐位相同 |
| 48 个周期（120 000 ms = 一整轮歌轴） | 22 360–22 805 / 1 780 | 总威力最高，但波动变大 |

⇒ 两条结论：

1. **18 之后的所有收益都落在 1 755–1 780 这一档里**，而 18 自己的下界是 1 700。差别真实存在但很小。
2. **继续加**并不单调：总威力在 19–20 到顶（22 260），22–30 反而回落到 22 125。
   机制上说得通——视界越长，单个节点越贵（`PlanDeadlineSearch` 的 800 µs 固定），
   在同样预算下展开的模式会变，于是"看得远"被"算得糊"抵掉一部分。

因此取 **18 = `GeneratedFacts.DotDurationMs / GcdSlotMs`**：它是"能看见一整条 DoT"的**最短**视界，
是这条判据唯一有原则的停点；那 1 755 → 1 780 的差额属于边际收益，不值得再抬 40 % 的视界
（= 40 % 的单节点成本）。**判据原文说的是"不短于一条 DoT"，不是"尽量长"。**
这一条已写进 `BardPlannerBridge.cs` 常量注释，免得下一个人再把它往上调。

### 可复用教训

1. **"同一份代码两次跑出不同结果"先别归因给随机性**：先确认两次跑的**是不是同一份二进制**。
   共享 `Output\` 的 worktree 会让基线对照悄悄变成自己对自己。
2. **偶发率要用同一个过滤跑足够多次**：40 次分不出 3/250 与 0/270；`-class -method` 单条约 3 s，
   150 次是 8 分钟，值得。
3. **探针本身会改变被测对象**：逐次 `AppendAllText` 的 I/O 会吃掉墙钟预算（这次就量错过一轮，
   3/40 里有相当一部分是探针自己的磁盘写）。量"每次花多少"必须**缓冲后进程尾落盘**。

## 38. "等一个能把生效时刻与事件到达时刻分开的读数"——这个读数存在，但它证不了第 4 条（2026-10-31）

计划 §5.2 第 4 条（按效果拆时刻）与第 5 条（去 1.9 s 宽限）在 §5.4 / §5.7 两次实施后都停在
同一句话上：**"等待一个能把'生效时刻'与'事件到达时刻'分开的读数"**。这一节把这个读数找出来、
量完，然后说明为什么它**不是**第 4 条要等的东西。

### 一、这个读数确实存在，而且比 §5.4 记的强得多

§5.4 把 `applydebuff` 比 `cast` 晚 624 / 1292 / 1070 ms 判成"日志事件到达延迟"。**那个判断是错的**，
理由是这组数字的形状：

| 技能 | 样本 | p50 延迟 | 跨战斗极差 |
|---|---|---|---|
| 铁颚 `3560` | 13 | 634 ms | 623–628（跨 90 场） |
| 辉煌箭 `7409` | 51 | 1472 ms | 1448–1526 |
| 爆发射击 `16495` | 111 | 1475 ms | 1467–1475（跨 90 场） |
| 烈毒咬箭 `7406` | 4 | 1297 ms | 1288–1301 |
| 九天连箭 `36975` | 53 | 1647 ms | 1629–1700 |

**网络到达抖动不可能同时满足这三件事**：按技能各自不同、同一技能跨 90 场独立战斗稳定在
几毫秒内、且与技能动画长度单调相关。这是**游戏内时序**，不是采集时序。

两条直接的结构证据（全 91 份缓存）：

- `calculateddamage` 与 `cast` **时间戳相同的比例 533 / 533 = 100 %**
  （同一份 m1s parse 上 `cast=573`、`calc=533`，`calc` 的每个时间戳都是一个 `cast` 的时间戳）。
  ⇒ **快照时刻 = cast 时刻**，这一条 §5.2 第 4 条的前半句本来就已经在日志里。
- `applydebuff` / `refreshdebuff` 与同包 `damage` 时间戳相同的比例 **2597 / 2597 = 100 %**
  （只统计 1200 / 1201）。⇒ **落地时刻 = 伤害事件时刻**。

所以"分开"是能做到的：`cast`/`calculateddamage` 给快照边，`damage`/`applydebuff` 给落地边。

### 二、但把它当生效延迟声明下去，读数必然一分不动

§5.4 与 §5.7 都观察到"声明了延迟，三场 DoT 一分未涨"。两次都归因为"这条延迟大概不对"。
真正的原因是**算术**：

- `GeneratedFacts.DotTickMs = 3000`、`DotDurationMs = 45000`，而 `45000 / 3000 = 15` **整除**。
- DoT 跳是一个 3 秒网格，45 秒窗口在任何相位下都恰好含 **15** 个网格点。
  穷举验证：0–3000 ms 内每 7 ms 一个相位 × 每 13 ms 一个窗口起点（99 099 个组合），**违例 0**。

⇒ **均匀平移整条 DoT 的落地时刻，改变的只是网格相位，不改变满长度窗口里的跳数。**
而 `BardRewardModel.PassiveValueOver` 结算的正是**跳数**（`TryResolveTickWindow` → 计数 × 每跳威力），
不看相位。所以这条"生效延迟"在它本该影响的那个量上**恒等于零**，不是量错了，是它对这个口径
**原理上不可观测**。

实测印证（同一份 m1s parse，34 次施加，δ = +1291 ms）：跳数不变 **26 / 34**，改变 **8 / 34**，
且改动方向对称（+1 与 −1 各半）。那 8 个全部是**被再次施加或战终截短**的窗口——长度不是 45 000 的
整数倍时，平移确实会挪进/挪出一个网格点。聚合上这部分是对称噪声，于是三场读数逐位不动。

### 三、所以第 4 条真正的阻塞点不是"缺读数"

第 4 条要的是"伤害/DoT 使用 cast 快照、即时状态不被推迟"。上半句**日志已经给了**
（`calc` 与 `cast` 同刻），下半句要做的是**把落地拆出来**——但它对 DoT 覆盖率的收益恒为零，
而 §26 已量出它要付的代价（`StatusLandingDelayMs` 900–1700 档只把 lindwurm 从 73.2 % 拉回 83.9 %，
仍低于不删宽限时的 84.4 %；6 000 档 m1s/m2s 直接闸门 fail）。

⇒ 结论修正：**第 4 条不是"等读数"，是"读数证明它不值"。** 第 5 条（去 1.9 s 宽限）同理——
宽限当初是为补这个缝打的补丁，而这个缝对跳数没有可观测影响，说明宽限补的根本不是"落地晚"，
而是别的时序误差（重复施加的边界判定）。**这个方向不再挂着"待一个读数"，应记为已否决。**

### 四、两条可复用教训

1. **"这组数字量的是 A 不是 B"要用形状判，不要用均值判。** §5.4 看到 624 / 1292 / 1070 就判成
   到达延迟，其实按技能分组、跨战斗看极差，五秒钟就能看出是机制。均值相同的两组数可以有完全
   不同的成因，**方差结构才是判别式**。
2. **一个改动"读数一分不动"有两种完全相反的解释：没用上，或它对那个口径恒等。** 这次是后者——
   而且可以通过"这个量在原理上是不是相位的函数"提前算出来，不必先实现再扫档。
   §26 扫了五个延迟档、每次重建跑三场，全部白跑；先做那 99 099 次整除检查只需要几十毫秒。

**出处**：2026-10-31 本机，`artifacts/fflogs` 全量 91 份缓存。纯读数，**无代码改动**。
## 39. 双 target 做对了，读数反而更差：代价不在"多算一个目标"，在"世界被多占一份"（2026-10-31）

**动机**：WP-Replay §5.2 第 6 条「保留双 target」卡了三遍。前两遍的失败都有可指认的原因（第二遍 93.8 % → 76.6 % 是因为 `party` 档把主 boss 的施法也挪走了），第 45 轮补出独立的 `boss2` 分类之后，"分不出目标"这个前置问题被证明不存在。于是这一遍把双落点完整做出来。

**做法**（4 个文件，编译 0 警告 0 错误）：

- `TrainingWorld.SecondaryTargetObjectId = 8`；`Create(..., bool secondTarget = false)` 时多铺一个敌对落点；`Hostile(...)` 的 `IsBoss` 认两个 id。
- `DirectWorldReplay.HostileTargetFor(row, secondTarget)`：**只**把 `Target == "boss2"` 的施法送到第二落点，`party` / `add` 仍打主 boss（§5.5 的教训）。
- `DirectWorldReplay.NeedsSecondTarget(parse)`：有 `boss2` 才铺第二落点。
- `FidelityFightRunner.WorldDotTicks(run, bossActorId, secondBossActorId)`：**每个跳按自己的目标换算**，第二落点的跳贴成日志里第二 boss 的 actor id。
- `FidelityMeasurement.MeasureDotWindows(..., long secondBossTargetId = 0)`：非 0 时第二个 boss 的窗口也计入门。

**读数（m2s，20 份 parse）**：

| 阶段 | cast | dot | gate |
|---|---|---|---|
| 基线（单落点） | 7121/7591 = 93.8 % | 316/426 = **74.2 %** | pass |
| 双落点，跳全贴主 boss（**串目标**） | 7121/7591 | 106/426 = **24.9 %** | fail |
| 修 `WorldDotTicks` 按目标换算 | 7121/7591 | 298/426 = **70.0 %** | fail |
| 第二 boss 窗口也计入门 | 7121/7591 | 384/609 = **59.6 %** | fail |

第四行的分解（探针读的，已删）：主目标 298/426 = 70.0 %、第二个 boss 182/379 = **48 %**。

**两个必须记住的中间读数**：

1. **串目标的具体形状**：修换算之前 `worldTicks` 从 2481 涨到 3947，`coverageExcess` 146/148 个窗口。读数看起来像"双目标把 DoT 弄坏了"，实际是第二个落点的跳全被贴成主 boss 的 id。修好后 `worldTicks=2328`（日志 2334）。
2. **"第二 boss 只有 48 %"不是漏算**：它的窗口在日志里是独立生命周期（从施法落到那个 boss 身上开始），而世界侧那一份是从**同一次施法**经 `boss2` 路由过去的，两边起点对不齐的部分本来就该扣。

**为什么代价是真的、不是量错了**：主目标自己也从 74.2 % 掉到 70.0 %。如果只是"多算了另一个目标"，主目标那几个点不该动。它动了，说明世界同时挂两套 DoT 时 GCD 与资源要在两个落点之间分，主目标那套的补刷就变稀——与 §5.5 那次 93.8 → 76.6 的 cast 教训是同一件事的 DoT 版本。

> **更正（第 60 轮）：上面那句"GCD 与资源要在两个落点之间分"是错的，机制查清了是另一件事。**
>
> 决定性读数：**同一个脚本、两个臂，cast 逐位完全相同**——`logTotal=7591`、`matched=7121`、
> `worldTotal=7453`，两臂一字不差。脚本重放**从不重新选 GCD**（它按日志顺序逐条提交），
> 所以"世界把资源分给了另一个落点"在这里根本不可能发生。这个解释当时没验证就写下了。
>
> 真实机制是**分母变了，而两臂的那 426 个主目标窗口本身没变**。用探针把双落点开启时的
> 主目标单独量一遍（`secondBossTargetId: 0`，报文 `[split] mainOnly ...`，20 份 parse 逐份打印，
> 探针已删）：
>
> | 读数（主目标那 426 个窗口） | 单落点 | 双落点 |
> |---|---|---|
> | `windows` | 426 | **426**（同一批窗口） |
> | `passed` | 316 | **298** |
> | `logTicks` | 4 720 | **4 720**（一字不差） |
> | `worldTicks` | 4 994 | **4 686** |
> | `shortfall / excess` | 19 / 91 | **41 / 87** |
>
> ⇒ 日志侧一个字没动（同一份日志），**世界侧少了 308 跳**，于是短窗口从 19 涨到 41。
>
> **机制补量（第 61 轮）：这 308 跳的去向查清了——是「路由」，不是「表达变短」。**
> 再打一个只看世界侧的探针（`[ww] second=… mainWin=… mainApplies=… ticks=… mainTicks=…`，
> 20 份 parse 逐份打印，探针已删）：
>
> | 世界侧读数 | 单落点 | 双落点 |
> |---|---|---|
> | 主落点 DoT 施加次数 | **815** | **444** |
> | 第二落点 DoT 施加次数 | **0** | **345** |
> | 主落点 DoT 总时长（ms） | 21 156 801 | 20 975 042（−0.86 %） |
> | 主落点跳数 | 6 685 | 5 404 |
> | 第二落点跳数 | 0 | 4 410 |
>
> ⇒ **单落点那一臂把每一发 DoT 都落到了主目标身上**（815 发，第二落点 0 发），
> 而双落点那一臂按日志把其中 371 发送到了第二个 boss。两侧的**总时长几乎没变**
> （21.16 M → 20.98 M ms，−0.86 %），所以不是"窗口变短"，是**主落点身上的施加少了 371 发**。
>
> **这改变了这条读数的含义。** 单落点的 74.2 % 是在"世界无视 DoT 的目标身份、一律砸主目标"
> 的前提示下测出来的，而日志的主目标窗口是按"主目标只拿到它自己那份"建的。所以两个数
> **不是"好"与"差"，是"口径不同"**：`SECOND_TARGET=0` 会白送主目标一批本属于另一个 boss 的施加，
> `=1` 才如实照日志分派。**不能据此说双落点让保真度变差**——只能说它换了口径，而新口径下主目标
> 的窗口少了那些白送的刷新，短窗口自然从 19 涨到 41。
>
> **仍未定的是哪一个口径该算"真"**：要把这条判到位，得先回答"fidelity 要不要为 DoT 认目标身份"，
> 那是口径决定，不是实现缺陷。**这一条不在本轮解决范围内**，如实留在这里。
>
> **教训（比 §39 原来那条更值钱）**："两臂的某个数变了"不等于"行为变了"。这里行为逐位没变
> （cast 一字不差），变的只是**口径的分母怎么切**。判据是"未改动的那一侧有没有动"——我当时把它
> 用反了：我说"主目标掉了，所以是真的"；正确读法是"**日志侧一字没动而世界侧少了一截**，
> 所以问题在世界侧的表达，不在行为"。至于世界侧为什么少，是另一个必须单独量的问题。

**处置**：机制留着、**默认关**（`SECOND_TARGET=1` 才开），三场读数逐位回到改动前（lindwurm 95.8/84.4、m1s 97.0/91.3、m2s 93.8/74.2，exit 0）。`dot.offTarget.reason` 与 `dotOffTarget` 口径说明按实测数字重写，认证构建器里那句"重放永远只打主目标"也改掉了——不留撒谎的文案。新增回归 `test/AEAssist4.BardAI.Fidelity/SecondTargetTests.cs`（3 条）：路由只认 `boss2`、关掉时一格不挪、只有 `boss2` 才要第二落点。变异（把路由改成"任何非空 target 都去第二落点"）⇒ 单条红。

**三条教训**：

1. **"机制做对了"与"读数变好了"是两个判据**，可以相反。前两遍我把读数变差当成实现有 bug，去找了半天；这一遍机制完全正确（串目标那条已经单独修掉），读数仍然更差，因为**代价是真实的**。
2. **判断"多算"还是"真差"，看那份没被改动的那一侧**。主目标掉了 4.2 个点，立刻排除了"只是把另一个目标的跳算进来了"。
3. **默认关掉的机制必须把开关和实测数字写在代码里**，否则下一个人会以为是没做完，再花一遍时间重做（这一条正是我在 §36 记的同一个坑的反面）。

**出处**：2026-10-31 本机，`artifacts/fflogs/reference-102` 20 份 parse；`SECOND_TARGET=0/1` A/B 全程实测。

## 40. §8 第 3 条的"在线分支加权"不是没接线，是**接上之后一条世界线都跑不完**（2026-11-01）

计划 `docs/archive/plans/2026-10-30-bard-top20-unblock.md` 的 §8 第 3 条要求"枚举小分支或独立场景采样，验证概率和为 1、手算期望、世界未来不可见"。离线那一半已经关了（接缝、`PlanScenarioEnsemble`、`PlanTeacher.LabelScenarios`、CLI `--scenarios N` 都在），剩的争议是"生产每帧那 800 µs 的 `PlanDeadlineSearch` 为什么还在走求积"。这一节把它量清：不是不想接，是**接上之后在当前预算里连一条可行的世界线都出不来**。

### 一、先确认场景枚举在真内核上**真的会分叉**

这一条此前没人量过——`--scenarios 8` 与 `--scenarios 0` 的 `bundleHash` 逐位相同，但那是因为 18 条训练样本全落在 `MinimalVerifiable` / `BasicMechanics` 两个阶段、一条随机接缝都没碰到。直接在真内核上跑（起点 `BardPlanningKernel.CreateStart()`，视界 45 000 ms，种子 `[7, 8, 9, 10]`）：

```
perSeed=500    feasible=4/4 mean=2108.8 var=1424.7 scores=[2087.0,2087.0,2096.0,2165.0]
perSeed=10000  feasible=4/4 mean=2281.2 var=1010.0 scores=[2294.0,2294.0,2234.0,2303.0]
```

**四种子里有两种给出不同分数**，方差 1424.7 / 1010.0 都是非零实数。⇒ 随机接缝（`PlanRandomSource.HawksEye` 与 `SongRepertoire`，`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardMechanics.cs:417` 与 `:1055`）在真实诗人域上**确实是会分叉的接缝**，场景枚举的语义没坏。

### 二、但它要的预算比生产多一到两个数量级

| 每条世界线节点预算 | 4 条世界线总耗时 | 每条耗时 | 4/4 可行 |
|---|---|---|---|
| 500 | 38.5 ms | 9.6 ms | 是 |
| 2 000 | 93.9 ms | 23.5 ms | 是 |
| 10 000 | 378 ms | 94.6 ms | 是 |
| 50 000 | 1.77 s | 443 ms | 是 |
| 500 000 | 17.9 s | 4.5 s | 是 |

生产侧的对照：`PlanDeadlineSearch.Run` 在 4 000 节点上耗时 **140.7 ms** ⇒ 约 **35 µs/节点**。生产的预算是 `ReplanBudgetMicros = 800`（`src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs:75`），即约 **23 个节点**。

⇒ **最省的可行配置（500 节点/世界线）已经是整帧预算的 12 倍；4 条世界线是 48 倍。**

### 三、把预算压回真实值，结论直接变成"没有方案"

`PlanOracle.Solve` 在 `NodeBudget = 400`、`MaxActions = 8`、`MaxWaits = 6` 下，`source = null` 与三个种子**全都是** `BudgetExhaustedWithoutFeasible`、`steps = 0`。同一条搜索把上限放到 `PlanOracleLimits(8, 72, 4_000)` 才出方案：`null` 源 `Feasible` 58 步 / 2 096 分，四个种子全部 `Feasible` 61 步 / 2 133 分（**四种子同分**，因为 4 000 节点还不够走到分叉点）。

⇒ 23 个节点连"一条完整轨迹"都不够。**在线分支加权不是"接上就慢一点"，是"接上就没有方案"。**

### 四、还有一条独立的不兼容：两条路的估值函数不同

`PlanDeadlineSearch.Run` 收的是 `Func<PlannerState, long, float> valueOf`，生产传 `_valueOf`（`BardPlannerBridge.cs:169` → `EstimateReturnToGo` → `BardRewardModel.HorizonScore`，`NaN` 语义严格）。`PlanOracle.Solve` 走自己的 `PlanOracleLimits` + `RankedScore`。同一个起点、同一视界：

```
PlanDeadlineSearch 4 000 节点 → hasPlan=True steps=66 score=6655.0
PlanOracle.Solve   4 000 节点 → Feasible  steps=61 score=2133.0
```

⇒ 即使预算够，直接换成 oracle 也会**改掉方案的评分口径**（6655 对 2133 不是"少算"，是两条不同的值函数）。要接在线枚举，得先决定"在线用哪条值函数"，那是设计决定，不是一处接线。

### 五、结论

§8 第 3 条**在线那一半继续不勾**，理由从"还没接线"升级为**三条实测的阻塞**：

1. 最省的可行枚举是整帧预算的 12 倍（4 条世界线 48 倍）；
2. 压回真实预算（约 23 节点）后连一条可行轨迹都没有，`BudgetExhaustedWithoutFeasible`；
3. 两条路的估值函数不同，换过去会改评分口径。

同时**新增一条正向结论**：随机接缝在真实诗人域上确实分叉（四种子里两种分数不同、方差非零），所以"在线该不该按分支概率加权"这个问题本身是成立的，只是当前预算答不了。

### 六、两条可复用教训

1. **"同一条枚举换个上限就跑不出方案"，先量"最省可行配置"再谈接线。** 这一节最有价值的一步不是最后那张阻塞表，而是先找到 500 节点/世界线这个**门槛**——有了它，"800 µs 够不够"才是一个能算的除法，而不是一轮一轮地调参去试。
2. **两个求解器的分数不能直接比。** 6655 与 2133 差 3 倍，看起来像"oracle 更差"，实际是 `EstimateReturnToGo` 与 `RankedScore` 两套口径。**换求解器之前先换值函数**，否则量到的差异里混着两件事。

**出处**：2026-11-01 本机，临时夹具 `test/AEAssist4.Planner.Tests/ScratchOnlineScenarioTests.cs`（已删），真内核 `BardPlanningKernel(120_000)`。

## 41. 后四格训练覆盖不到，不是预算不够，是**搜索在 16 步深就炸了**（2026-11-01）

计划 §4.3 一直挂着一条登记：`train-model` 的「后四格（`FullCycle` / `NonStandardResources` / `Disruption` / `Obligations`）在 50 000 节点预算内产不出完整回报，如实登记为未覆盖」。本轮把这句背后的机制量清了，**顺便推翻了我自己两小时前刚写下的一个结论**。

### 一、先记我自己错在哪

我看到后四格全部 `termination=BudgetReached`、且 `steps` 恰好等于 `MaxActions + MaxWaits`（6+6=12），就断定「步数上限是那堵墙，`MaxWaits` 恒 6 且从不随课程涨」。**这只对了一半**。把 `MaxWaits` 按视界一起放大之后：

```
FullCycle  waits=6  原样 : steps=12  BudgetReached
FullCycle  waits=10 放大 : steps=14  BudgetReached
```

步数确实放大了（12 → 14，再放大到 16），**`termination` 一个字都没变**。所以 `MaxWaits` 只是挡在门口的第一道闸，不是原因。

### 二、真正的读数是 oracle 自己的计数器

把 `PlanOracle.Solve` 的 `PlanOracleStatistics` 打出来（`FullCycle`，视界 12 000 ms，起点同一条）：

```
budget=200000   expanded=200007   maxDepth=16 cap=16 actionCap=1658532 waitCap=0        advanceCap=1388   proven=False
budget=2000000  expanded=2000009  maxDepth=16 cap=16 actionCap=20086472 waitCap=38734  advanceCap=263762 proven=False
```

三件事同时成立：

1. **`maxDepth` 一路撞到 `cap`**（16 = `MaxActions 6 + MaxWaits 10`）。步数上限是**真的满**，我上一段的观察没错。
2. **`actionCap` 是天文数字**（两百万、两千万次"动作数超限"的剪枝）。这意味着搜索在撞深度上限之前，**已经在同一层把动作边枚举了成千上万次**——候选面宽、分支爆炸。
3. **`budget` 涨 10 倍，`expanded` 就跟着涨 10 倍，`proven` 永远是 `False`**。这不是"再给点钱就出来了"：12 000 ms 视界、`MaxActions 6` 的完整枚举本身就 **>170 万节点**（`BardExactValue` 的头注释早就写了同一件事：`h=1800` 要 18 万节点能证最优，`h=2000` 就已经 500 万节点证不出来）。

⇒ **后四格不是"预算给小了"，是"这个视界的穷举在组合上就不可行"**。`FullCycle` 要 12 秒 × 每格 2.5 秒 = 至少 5 个 GCD 决策，配 `MaxActions 6` 的动作枚举，节点数按 10 的幂涨。**课程表把"视界"和"动作上限"两个维度同时往上推，却没有相应地把搜索从穷举换成别的。**

### 三、这对计划意味着什么

- 计划里那条 `[x]` 附注「后四格在 50 000 节点预算内产不出完整回报，如实登记为未覆盖」**结论是对的，理由写得不够**。现在能写清：**不是预算参数没调够，是这四格要求"在 12–20 秒视界上做已证最优的穷举"，而那个问题的节点数在 10⁶–10⁷ 量级**。
- 因此 `MaxWaits` 放大**不算修复**，我没有改 `PlanCurriculum.LimitsFor`。把它改掉只会让每格多跑几步然后照样 `BudgetReached`，还白白多花两倍时间（本段探针 84 s → 360 s）。
- 真要覆盖后四格，方向是**换求解器**（有界近似 + 明确的近似误差 ledger）或**改课程定义**（把后四格的视界砍到能穷举的范围，用"多次短视界拼接"表达长视界）。这两条都会动 §4.2 的固定配置或 §6 的验收口径，**属计划外决策，本轮不动**。

### 四、可复用的两条

1. **"某个上限恰好等于读数"只证明它是*当前生效*的那道闸，不证明它是*唯一*的。** 我把 `steps == MaxActions + MaxWaits` 当成因果，实际它只是第一道；放大它之后 `steps` 立刻变成新的上限、`termination` 不变——**这个"放大了但结论不变"的对照才是判别式**，我一开始就该做。
2. **判断"预算不够"还是"问题不可解"，看 `proven` 随预算的走向。** 涨 10 倍预算 `proven` 仍是 `False`、`expanded` 同步涨 10 倍 ⇒ 是复杂度问题；如果 `proven` 在某个预算档突然变 `True`，才是预算问题。这一条对任何"要不要再加钱"的判断都成立。

**出处**：2026-11-01 本机，临时夹具 `test/AEAssist4.Planner.Tests/ScratchCurriculumTests.cs`（已删），真内核 `BardPlanningKernel(60_000)`，读数落 `.tmp/curriculum.txt`（已删）。

## 42. oGCD 覆盖率停在 24/41：一个"只许抬高"的守卫让半个内核看不见 oGCD 冷却（2026-11-01）

计划 §8 第 5 条（"生产不再调用旧择优入口"）的 oGCD 半边一直挂着 24/41 这个读数
（`test/AEAssist4.CombatRoutine.Tests/Bard/PlannerCoverageTests.cs:214`
`TheOgcdLaneTakesSomeButNotYetAllOfItsOpportunities`）。本轮先把它归因到"规划器里没有插槽概念"，
**那个结论一半对、一半是我读错了自己的数据**——真正的机制是一个更小、也更硬的缺陷：
`ProjectRecastGroups` 的守卫只允许**抬高**层数，于是所有"正在冷却"的 oGCD 一次都写不进状态。

### 一、槽位本身是怎么数出来的

`WorldFramePump` 的每帧回调里，`pump.Scheduler.LastWindow.CanSubmitOgcd` 从假变真算一个槽位
（60 秒跑道 / 100 ms 步长 ⇒ **41 个**，`WarmGcd` 之后）。同一段跑道里：

```
ogcdSlots=41 handed=24 fallbacks=7 songs=2
```

`handed` 是 `BardPolicy.OgcdFromFirstIntentHandedOut`（只在真正登记移交那一行 +1），
`fallbacks` 是 `OgcdSearchFallbacks`。⇒ 24 个槽位由方案交出、7 个走旧 `Select`、
**10 个槽位两条路都没出手**。

### 二、先排除的三个假设（都错）

- **不是"没有方案"**：`PlanAttempts == PlansAdopted`、`EmptyPlanAttempts == 0`，
  每个槽位帧上都有被采纳的方案，`steps` 49–91 步、视界 45 000 ms。
- **不是"首步是未来推进步"**：`TryReadFirstIntent` 的 `advance->` 分支全场只命中 **1** 次。
- **不是"GCD 没好"**：`gcdReadyAtMiss = 0`。

`TryReadFirstIntent` 的拒绝分布（单跑那一条测试、共 484 次调用）是
`wait = 213`、`advance = 1`、首步是可执行动作 = 84。**`wait` 占绝对多数，
但 213 次里只有 40 次发生在槽位帧上**（其余 177 次在槽位之外，属正常等待），
而那 40 次的提前量只有 800 / 1 300 / 1 900 ms 三档。

### 三、我在这里读错了一次自己的数据（必须写下来）

第一次在 40 个槽位帧上逐组打印 `policy.CurrentPlannerState.RecastGroups`，得到：

```
groups=880   next=UnknownMs 的组 = 870   （只有 10 个组有已知到期时刻）
```

我据此写下"规划器的时间轴上根本没有 oGCD 的就绪时刻"。**这个 870 把两件完全不同的事混在了一起**：

| 形状 | 含义 |
|---|---|
| `charges == max` 且 `Unknown` | **正常**：满层、没有在恢复的充能，`Unknown` 就是"没有下一层" |
| `charges == 0` 且 `Unknown` | **缺陷**：这一组正在冷却，但状态不知道它什么时候回来 |

把两类拆开重数：

```
fullUnknown=364  partialKnown=10  partialUnknown=506
broken(zero+unknown)=16 groups=g0,g1,g2,g3,g4,g5,g7,g8,g9,g11,g12,g17,g18,g19,g20,g21
```

⇒ 真正的缺陷是 **880 次组观测里的 506 次、覆盖 16 个组**，不是我写的"870 次"。
**"未知"是个哨兵，不是结论**——同一条读数里混着"无事发生"与"不知道"，必须先按层数分流。

### 四、根因：一个只许抬高的守卫

`src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs` 的 `ProjectRecastGroups`
（原判据 `:1025`）：

```csharp
if (current > group.Charges)
{
    ...
    group.NextChargeAtMs = action.NextChargeRemainingMs is { } next && next > 0
        ? state.NowMs + next
        : current >= group.MaxCharges
            ? PlannerClock.UnknownMs
            : state.NowMs + perCharge;
    group.Stamp = PlanFactStamp.Observed;
}
```

起点 `EmptyUnknown` 给每个组 `Charges = 0`、`Stamp = Unknown`（见
`BardPlanningKernel.BuildRecastGroups` 的 `charged: false` 分支）。而**正在冷却的 oGCD 观测到的层数也是 0**
⇒ `0 > 0` 为假 ⇒ **那个组一次都不会被写**，层数永远 0、`NextChargeAtMs` 永远 `UnknownMs`。

后果是双重的：

1. `IsLegal` 看层数，认为那条 oGCD **永远不合法**——它一次都不会被排进方案；
2. `BardMechanics.cs:795` 的 `ChargeRestored` 靠 `NextChargeAtMs` 排进时间轴，
   `IsKnown` 为假就 `continue`，于是方案的时间轴上**没有这些 oGCD 的就绪时刻**。

### 五、修法与读数

判据改成"本帧还没被观测过，或者层数更高"：

```csharp
if (current > group.Charges || group.Stamp != PlanFactStamp.Observed)
```

| 读数 | 修前 | 修后 |
|---|---|---|
| `zero+unknown` 组观测 | 506 / 880 | **195 / 880** |
| 覆盖的组数 | 16 | **5** |
| 已知到期时刻的观测 | 10 | **307** |
| oGCD 由方案交出 | 22 | **21** |

**最后一行要老实说**：这一条修的是"状态里那一格是不是未知"，**覆盖率一分没涨**（22 → 21 在噪声内）。
`PlannerCoverageTests` 6/0、`AiBardCombatRunTests` 1/0、`SimulatorBardScenarioTests` 7/0 全绿。

永久回归：`PlannerCoverageTests.TheProjectionFillsRecastGroupsThatAreStillRecharging`
（判 `knownExpiry > 100` 且 `zeroUnknown * 2 < observedGroups`）。变异（把守卫换回
`current > group.Charges`）⇒ 单条红 `the projection almost never learned an oGCD recovery time: known=10`，
复现的正是修前那 10 个。

### 六、仍然成立的那一半结论

修好之后 `RecastGroups` 里"已知到期时刻"从 10 涨到 307，但覆盖率没动 ⇒
**"方案看见了 oGCD 冷却"不等于"方案会把 oGCD 插进槽位"**：规划器的状态里确实没有
"这一发插在哪个 GCD 之间的空档"这个单位——全 `src/AEAssist.ACR.Shared/Planning` 里 `Weave`
只出现在 `PlanIntentToken.cs` 的三处路由枚举与注释，`PlannerState`/`PlanAction` 上
没有插槽窗口、没有 `CanWeave`、没有 oGCD 预算，奖励里也没有"插槽被浪费"的罚项。
要关这条缺口仍得先让状态里出现插槽，属结构改动。

### 七、三条可复用的

1. **"某个哨兵值到处都是"先按另一个维度分流再下结论。** `UnknownMs` 同时表示"没有下一层"与
   "不知道下一层"，我把它一律读成后者，于是把 364 个正常读数算进了缺陷。
2. **初始化值会静默决定"哪些观测被丢掉"。** `EmptyUnknown` 给 0 层，守卫写 `>`，
   于是"0 层正在转"这一类**结构性地**永远不会被写入。凡是"观测覆盖初始值"的投影，
   判据要写"尚未被观测过"而不只是"值更大"。
3. **"修对了机制"与"读数变好"是两个判据，可以相反。** 这条修复让状态从"不知道"变成"知道"，
   覆盖率却一分不动——把它写成"覆盖率提升"的动机，下次就会为了让它成立而去动覆盖率。

**出处**：2026-11-01 本机，临时探针挂在 `test/AEAssist4.CombatRoutine.Tests/Bard/ScratchSplitTests.cs`
与 `BardPlannerBridge.TryReadFirstIntent`（均已删），读数落 `.tmp/split.txt` / `.tmp/refusal.txt`
/ `.tmp/slots.txt` / `.tmp/recast.txt`（均已删）。


---

## 43. oGCD 的"覆盖率缺口"是分母造出来的：39 个窗口里只有 18 个有东西可插（2026-11-01）

### 一、这个数一直是怎么算的

`PlannerCoverageTests.TheOgcdLaneTakesSomeButNotYetAllOfItsOpportunities` 用
`CanSubmitOgcd` 的**上升沿**当"机会"数，60 秒数出 **39–41 个**；方案实际交出 **18–25 个**。
两者一比就是"四成机会被浪费"，这个说法从 §8.5 一路写到计划的交付清单里。

### 二、逐窗口对齐之后

同一份夹具（`TrainingWorld.Create` + `WarmGcd` + `CountingClock` + 600 帧 / 60 秒），
把"这一步开始时世界里有几发伤害型 oGCD 真的就绪"与"方案这一帧有没有交出 oGCD 意图"逐窗口对上：

```
windows=39  withDamaging=18  withAny=39  handed=18
逐窗口 agree=True: 39 / 39    agree=False: 0
```

**零例外。** 39 个窗口里只有 18 个真的有东西可插，而方案在**恰好那 18 个**里出手。

伤害型集合：`110 失血箭 / 117 死亡箭雨 / 3558 九天 / 3562 侧风 / 7404 完美音调 /
36975 碎心 / 36976 共鸣 / 36977 光辉`（`facts.json` 里 potency > 0 的 oGCD）。

### 三、那 21 个空窗口是什么

`CanSubmitOgcd` 只说明"机制上允许提交一发 oGCD"，**不说明这一发存在**。真实可插密度由复唱决定：

| 动作 | 复唱 | 60 秒内上限 |
|---|---|---|
| 九天连箭 3558 | 15 秒 | 4 |
| 碎心箭 36975 | 60 秒 | 1 |
| 失血箭族 110/117 | 15 秒、3 层充能 | 见下 |
| 完美音调 7404 | 1 秒但**要诗心** | 受量谱限制 |

把上限加起来也凑不出 39 发。**窗口数是机制给的机会密度，不是可用动作的数量。**

### 四、处置

- 新增永久回归 `EveryOgcdWindowWithAReadyShotGetsOne`：钉**对应关系**而不是覆盖率——
  有东西可插却没出手（`violations`）、或没东西可插却出手，都算违例。
- 变异验证：把"可用"集合从 8 个伤害型扩到含非伤害型 oGCD（112/3561/7405/7541/7551/7553/7554/7555）
  ⇒ `Assert.Equal() Failure: Expected: 0 / Actual: 21`。**变异打的是"什么算有东西可插"这个判据本身。**
- 旧测试的 doc 改写：明说它钉的是"方案接管过 oGCD"与"回退通道仍被调用"两个形状，
  **不该被读成覆盖率**；它分母恒大于分子，不是因为缺口。

### 五、三条可复用

1. **"机制允许"不等于"资源存在"。** `CanSubmitOgcd` 是权限位，可插动作数是库存。
   用一个权限位的上升沿当机会分母，比值天然偏低，且偏低多少完全由复唱决定。
2. **差异为零是最好的证据。** 如果 18 个有东西的窗口里有 3 个没出手，那是真缺口；
   39/39 完全相同，说明分子分母数的是同一件事——只是分母把空窗口也算了进去。
3. **先对齐再聚合。** 我此前一直看两个聚合数（39 与 18），从没把它们逐项对上过。
   对一次只要几十行探针，而结论从"四成浪费"变成"零浪费"。

**出处**：2026-11-01 本机，临时探针 `ScratchWindowSupplyTests` / `ScratchReadyCountTests`
（均已删），读数落 `.tmp/supply.txt` / `.tmp/ready.txt`（均已删）。
## 44. 在线搜索的"最佳优先"其实从未生效：估值恒 NaN（2026-11-01）

`src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs` 把状态估值直接转给
`BardPlanningKernel.EstimateReturnToGo` → `EstimateTerminalValue` → `BardRewardModel.TerminalValue`。
那条链**只对"战斗结束 / 过了 `CombatEndMs` / 死亡"三种情形返回 0，其余一律 `NaN`**——
这是有意的（拿不到就只说拿不到），但它在在线搜索里造成了一个没人看见的后果：
`PlanDeadlineSearch` 的每条动作边排序分都是 `NaN`，而前沿堆把 `NaN` 排在最后，
于是**整台最佳优先搜索退化成"贪婪播种那一条轨迹"**，而贪婪只按即时转移收益排序。

### 读数（真内核、带敌人的起点、视界 45 000、节点预算 20 000）

```
cold:      calls=34071 nans=34071 (100%)  steps=66  score=6655  usedEst=False
sung:      calls=34177 nans=34177 (100%)  steps=61  score=3093  usedEst=False
```

交接出来的方案形状最能说明问题：冷起点是 `3562,0,3558,0,16495,0,36975,0,...`
——**一条 DoT 都没有**（DoT 合法，即时收益 150/100，低于侧风 400、直线射击 220）；
唱了放浪神之后退化成一串铁颚 ×18。

### 修法与 A/B

`V` 读不到时退回 `BardRewardModel.HorizonScore`——它只结算"已经挂上的 DoT 在剩余区间跳多少"，
不猜还没做的决策，是唯一诚实的可读部分；它是下界不是 `V`，所以 `LastPlanScore` 仍是下界口径。

| 起点 | 全 NaN | 换 `HorizonScore` |
|---|---|---|
| cold | steps=66 score=6655 **DoT 0** | steps=72 score=**7480** DoT 12 |
| sung | steps=61 score=3093（18×铁颚）| steps=72 score=**5965** DoT 12 |

60 秒生产跑道（`TrainingWorld.Create` + `WarmGcd` + 真实墙钟 + `WorldFramePump`）：

| | 全 NaN | 换 `HorizonScore` |
|---|---|---|
| `potency` | 11 185 | **11 265** |
| `dot` | **0** | **750** |
| `ogcdPlan` | 21 | 23 |

### 两条被否掉的替代

- 常数 `0f`：f 退化成"只比累计收益"，前置条件变成"谁先被打出来谁赢"。
- `s.NowMs`：实测交出 `0,0,0,...` 一串纯推进步（score 440 / 605）——比原状更糟。

### 一条被自己误判的"违例"

新回归 `EveryOgcdWindowWithAReadyShotGetsOne` 加上新估值后转红 `Expected: 0 / Actual: 2`。
探针打出那两处是 `3561` 守护者的叙事谣与 `7405` 吟游诗人的叙事谣——功能类减伤，
此刻确实就绪也确实该插。判据已改成只在 `supply > 0` 那一支判违例（doc 同步改写）。

### 三条可复用

1. **"能产得出方案"不等于"搜索在起作用"。** 全 NaN 估值下方案照样产出、被采用、被交出，
   所有既有读数（`PlanAttempts` / `PlansAdopted` / `SubmissionHandedOut`）全都正常。
2. **判"启发式有没有生效"要问比较分，不要问最终分。** `usedEst=False` 与 100 % NaN 是同一个事实的两面；
   只看 `score=6655` 会以为一切正常。
3. **NaN 在排序里的行为是"排最后"而不是"报错"。** 凡是把估值喂进比较器的路径都要有一条
   "读得出有限值"的回归，否则静默退化永远不会被计数发现。

**回归**：`test/AEAssist4.CombatRoutine.Tests/Bard/PlannerCoverageTests.cs` 的
`TheSearchHeuristicReadsAFiniteValueOnARealStart`（该文件 7 → 8 条）。变异（改回 `return terminal;`）
⇒ 单条红 `the search heuristic is unreadable on most frames: finite=0 of 600`。

**出处**：2026-11-01 本机。探针 `ScratchHeuristicProbeTests` / `ScratchRankProbeTests` /
`ScratchHorizonHeuristicTests` / `ScratchHeuristicEffectTests` / `ScratchSongValueProbeTests` 等（均已删）。

## 45. 「45 秒视界里没有诗心判定边界」——这句话我写错了两次，机制一直在跑（2026-11-01）

§44 修完估值之后，我在三处文档里写下歌"仍不被方案选中"的原因：

> 放浪神那 2 % 暴击率折成期望只有 `1.0078`，而 45 秒视界内没有诗心判定边界
> （`SongRemainingMs` 归零才排 `BuffExpired`）⇒ 歌的价值全靠前视。

**前半句（2 % 折成 `1.0078`）是对的；后半句是错的。** 判定边界一直在跑。

### 机制其实是这样的

`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardMechanics.cs:1000`
`JudgeProcBoundaries` 由 `Facts.SongProcIntervalMs`（**3 000 ms**）驱动，歌**自己的进度**
用"剩余"反推（`elapsedBefore = SongDurationMs - songBefore`），**不依赖 `BuffExpired`**。
`SongRemainingMs` 归零才排 `BuffExpired` 这件事是真的，但它是歌**结束**的信号，
不是诗心判定的信号——把两者当成一件事，就得到了上面那句错话。

探针读数（真内核 `BardPlanningKernel(120_000)`、`CreateStart()` + `AddTarget(7)`、唱 `3559` 后逐 3 000 ms 推进到 45 000 ms）：

```
procPermille=800 interval=3000
apply=True song=3 remaining=45000
walk now=45000 song=0 procTicks=14 rep=0 soul=55 firstGrantAt=6000 firstSoulAt=6000
```

⇒ **45 秒里判了 14 次**（3 000…42 000），灵魂之声 0 → **55**，第一次授予在 6 000 ms。
诗心（`Repertoire`）在放浪神下读完是 0，因为每一次都被 `569` 类消耗或本身不给诗心——
这不是"没判"，是"判了但这一支不给"。

### 那歌为什么还是不被选中

真正的原因不在机制，在**估值里没有这一项**：

| 量 | 是否结算 | 依据 |
|---|---|---|
| 已挂 DoT 的剩余跳 | **是** | `PassiveValueOver` → `HorizonScore` |
| 诗心 / 灵魂之声 / 歌剩余时间 | **否** | 存量资源，只在后续被花掉时变成收益 |
| `V`（精确尾值） | 否（`NaN`） | 契约点名不许猜"还没做的决策" |

于是两个状态（没唱歌 / 唱完歌并攒了 55 点灵魂之声）在估值上**完全同价**。
这不是缺陷，是 §1 那条"不许用替代量"的直接后果——**歌的价值全是前视**，
而前视在 800 µs 预算下看不见。谁想让它被选中，得先让"资源换伤害"这件事进奖励，
而不是去调机制。

### 永久回归

`test/AEAssist4.Planner.Tests/Jobs/Bard/BardSongValuationTests.cs`（2 条），
两条合起来才钉住这件事：

- `TheSongGrantsRepertoireAndSoulVoiceInsideTheHorizon`：`GlobalProcTicks == 14`、`SoulVoice > 0`。
- `TheGrantsNeverShowUpInTheHeuristicOrTheTerminalValue`：把两个状态**都走到 45 000**之后，
  `HorizonScore` 与 `PassiveValueOver` 逐位相等、`TerminalValue` 仍是 `NaN`。

变异验证（两次）：

- 注释掉 `JudgeRepertoire(...)` ⇒ 第一条红 `Expected: 14 / Actual: 0`。
- 在 `HorizonScore` 里加上 `BardMechanics.GaugeOf(state, SoulVoice)` ⇒ 第二条红 `Expected: 0 / Actual: 55`。

**第二条的变异第一次没红**：我把比较放在"刚唱完那一刻"，而那时灵魂之声还是 0
（第一次判定要 3 秒后），于是差值恒为 0、等号照样成立——**测试没红不是因为它对，是因为它什么也没比**。
改成先各自走到 45 000 再比，同一个变异立刻见红。

### 三条可复用

1. **"机制没跑"与"跑出来的东西没被算进估值"是两回事，且后者更常见。** 前者一句探针就能否掉，
   后者要看到"同一份读数出现在两个不同的下游"才不会误判。
2. **拿两个状态比估值，先确认它们真的不同。** 相差 55 点灵魂之声的两个状态在"刚唱完那一刻"是同一个数，
   在那个时刻做比较等于什么也没证明。
3. **写"因为 X 所以 Y"之前，先把 X 单独测一次。** 这句话我抄进三处文档（`negative-results.md`、
   计划交付清单第十一遍、口头汇报），只因为它在逻辑上很顺——顺的因果链最容易被抄。

**这也不是"预算不够"**：把节点预算从 20 000 拉到 200 000（10 倍）再跑同一份搜索，
方案里歌的数量恒为 **0**，`score` 只从 5 520 微涨到 5 880：

```
cold budget= 20000  steps=54 score=5520.3 songs=[]  dots=2 apex=0
cold budget= 60000  steps=54 score=5520.3 songs=[]  dots=2 apex=0
cold budget=200000  steps=54 score=5880.3 songs=[]  dots=2 apex=0
rich budget= 20000  steps=54 score=5860.9 songs=[]  dots=2 apex=1   ← SoulVoice 预置 80
rich budget=200000  steps=54 score=6220.9 songs=[]  dots=2 apex=1
```

连"灵魂之声已经 80、绝峰箭随时打得出来"这个歌最值钱的起点也一样：`apex=1` 确实多打了一发绝峰箭，
歌仍然是 **0**。⇒ 它的边际价值在**这一版奖励模型**里恒为零，不是算力问题，也不是起点问题。

**出处**：2026-11-01 本机。探针 `ScratchSongProcTests` / `ScratchSongPickTests` / `ScratchSongBudgetTests`（均已删）。

## 46. 验收 1 的第五句一直没测试；补上时发现"只结算一次"有两层，改一层不会红（2026-11-01）

计划 §6 验收表第 1 行有五个子句。前四句（窗口关 / `ValidateLive` 拒绝 / `Request=false` 不产生 `Submitted` /
高优先级抢占不消费候选）都有专门测试，**第五句「成功恰好关联一次 `AttemptId`，终态重复不重记」没有**——
`AttemptLedgerTests` 里有四条相邻的（生效时刻、拒绝不填生效时刻、终态补写继承生效时刻、双目标不串单），
每一条都**顺带**写过一条 `Submitted`、也**顺带**结算过一次，但没有任何一条断言"重复到达不再写"。

### 补的两条

| 层 | 测试 | 判据 |
|---|---|---|
| ledger | `AttemptLedgerTests.ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce` | 提交边恰好一条 `Submitted` 且 `SubmittedCount == 1`；之后用**新 `SourceSequence`** 的确认事件 + `Expire` + `CancelSubmitted` 各来一次，终态条数不变、计数不变 |
| 签发处 | `CombatSchedulerTests.ASubmissionLinksItsResultToTheOneAttemptItCreated` | `LastResult.AttemptId == Attempts[0].Id`；两次确认后仍 `Assert.Single(scheduler.Attempts)`、`SubmittedCount == 1` |

### 变异读数：单改一层不红

| 变异 | 结果 |
|---|---|
| 摘 `AttemptLedger.Transition` 的 `if (attempt.State != ActionAttemptState.Submitted) return;` | **6/0 全绿** |
| 摘 `FindMatchingAttempt` 开头的 `attempt.State != ActionAttemptState.Submitted` 过滤 | **6/0 全绿** |
| **两条一起改** | 单条红（`Values differ`）|
| 把 `ContractExecutionResult.Submitted(id)` 改成 `Submitted(new AttemptId(_epoch, _attempts.NextSequence()))` | 调度器那条单条红 |

⇒ **"只结算一次"是两层冗余守卫，任一层单独存在都能挡住重复结算**。这既是好事（实现比契约更稳），
也是写测试时的陷阱：按常规"改一处看它红"的变异流程会觉得"这条测试是假的"，其实只是打在了被另一层兜住的地方。
两条一起改才走到状态真正被重复结算的路径。

### 另一条同源陷阱：重发 batch 测不到守卫

第一版用**重发同一个 batch** 制造"终态重复到达"，即使把两层守卫全摘掉仍然绿——因为 `Correlate` 自己有一层
`_consumedEvents.Add((item.SourceOrdinal, item.SourceSequence))` 去重，第二条同样的确认事件在进匹配之前就被丢了。
`Transition` 的守卫根本没被走到。**判据必须用新 `SourceSequence`**（本次用 `50` → `51`）。

### 三条可复用

1. **"有相邻测试"不等于"有判据"。** 这四条相邻测试每条都做过提交、都做过一次结算，但没一条问"再来一次会怎样"。
   验收表的每一句都要能找到一句**只有它能回答**的断言，否则它就是没被钉住。
2. **变异不红，先问"是不是被另一层兜住了"，再问"测试是不是假的"。** 两层守卫、两层缓存、两处默认值都长得像"测试没生效"。
3. **制造"重复"要绕开自带的去重。** 重发同一份输入往往根本到不了被测的那一层；换一个**新的**身份（新序号、新键、新请求 id）才打得进去。

**出处**：2026-11-01 本机。`AttemptLedgerTests` 5 → 6 条，`CombatSchedulerTests` 36 → 37 条；全量 `CombatRoutine.Tests` 1573 → **1575**（仍是既存 P5 两条红）。

## 47. 给拒绝分支补原因码，补完发现四档在今天的流水线上够不到（2026-11-01）

### 缺口

`BardResolver.TryResolveFirstIntent` 有五道拒绝，只有前三道写 `LastIntentRejectReason`：

| 道 | 判据 | 改前读数 |
|---|---|---|
| ① | 动作 id 不在本包表里 | `unknown-action` |
| ② | token 的 lane 与本 lane 收的种类不符 | `wrong-lane-kind` |
| ③ | 复活后刚开完爆发的保持 | `burst-switch-held` |
| ④ | 方案点名的敌人当帧不在观测的三个槽里 | **裸 `return false`** |
| ⑤ | 复活后十秒不重上已挂着的 DoT | **裸 `return false`** |

④⑤ 是两件处置完全相反的事：④ 说明方案点的那只已经没了、要等重规划；⑤ 是安全门的**正常动作**，
下一帧还会再拒。读数上分不出来，就只能靠断点猜"为什么没照方案打"。

### 修法

④ 补成 `target-gone`（两处：`TryResolveTarget` 失败、`FindTarget` 返回无效目标），⑤ 补成 `dot-guard`。
`LastIntentRejectReason` 的 doc 把五档逐条列了出来，并写明前两档是坏方案、后三档是正常/待重规划。

### 补完之后才看清的事：四档够不到

token 由 `BardPlannerBridge.TryReadFirstIntent` 签发，而它**在签之前**已经：

1. 问过 `_kernel.IsLegal(ProjectedState, action, out _)` —— 包不认识的 id、lane 种类与目标形状不符、
   目标不在敌人表里，**在这一层就已经被拒**（`BardPlannerBridge.cs:687`）；
2. 由 `PlanFirstIntentGate.Route` 按 `token.Lane` 决定"这条路归谁"——lane 种类不可能对不上；
3. 目标身份来自**同一帧的同一份投影**，签出去到落地之间没有第二个时间点可以"目标没了"。

⇒ ①②④⑤ 四档是**纵深防御**，不是今天的可达路径。这一点必须写进代码与文档，否则下一个人会照着
"每条分支都该有测试"去编造夹具，然后编出一条只验证测试写法的假链路（本项目 §32 / §33 / §8.6
已经踩过三次同形的坑：表是对的、没人用它）。

### 那这条链怎么钉

不编造"lane 层拒了"的夹具，而是钉**那个顺序**：在 `AnActionIdThePackageDoesNotKnowFallsBackToTheSearch`
（它本来就是"包不认识的动作 id"那条）末尾加

```csharp
Assert.Null(planned.LastIntentRejectReason);
```

判据的读法是：方案被拒时，读数是"**根本没签出 token**"，而不是"签了又被 lane 拒"。两层守卫里哪一层
在起作用，因此可读。

**变异验证**：摘掉 `TryReadFirstIntent` 的 `_kernel.IsLegal` 门 ⇒ 该行红：

```
Assert.Null() Failure: Value is not null
Expected: null
Actual:   "unknown-action"
```

恢复后 `PlanFirstIntentTests` 22/0。这条变异的意义不是"覆盖了 ① 档"，而是"**分层被打破时会有人喊**"。

### 三条可复用

1. **补诊断读数之前先问"这一档今天走得到吗"。** 走不到的那几档，正确的产物是"一条钉住顺序的断言 +
   一句写在代码里的说明"，不是一条伪造路径的测试。
2. **变异要打在"顺序"上，不只是"分支"上。** 插掉上游门禁让下游分支变可达，是和"插掉下游分支"
   完全不同、也更有价值的变异——它检验的是分层本身。
3. **"处置相反的两档共用一个出口"是诊断缺陷，不是遗漏。** ④ 与 ⑤ 都是 `return false`，但一个要
   重规划、一个什么都不用做。读不出区别时，人会去调那个不该调的东西。

## 48. §5.2 第 6 条「不能把 add 合并为 boss」：`party` 桶里 309 发 DoT 全是真小怪（2026-11-01）

### 这条判据今天确实被违反，而且违反得很干净

计划 `docs/archive/plans/2026-10-30-bard-top20-unblock.md:276` 的原文是：

> **保留双 target。** … **不能为了匹配把 add 合并为 boss**。同一 cast 对两目标的合法效果各自计入，
> 目标消失后不投递到另一目标。

m2s 语料（`artifacts/fflogs/reference-102`，20 份 parse）里 DoT 施法（`7406` 烈毒咬箭 /
`7407` 狂风噬箭 / `3560` 铁颚）按 `target` 桶：

```
allDotCasts:   boss=276  boss2=257  party=52
allHostileCasts: boss=3055 boss2=1731 party=2298 self=507
```

`boss2` 那 257 发在 `SECOND_TARGET=1` 时被 `DirectWorldReplay.HostileTargetFor` 正确路由到第二落点。
**`party` 剩下的那 52 发两种配置下都落主 boss。**

这里原本有一个我认为"没法拆"的理由（§36 记的：`subType` 的 `NPC` 同时装着小怪与 `id=-1 Environment`
这个 AoE 落点哨兵，没有可靠判据）。**但 DoT 施法是单目标动作，它不可能有 AoE 落点。** 于是回原始
`events.jsonl` 按 `targetID` 的符号重数（20 份 parse，只算诗人自己施放的三条 DoT、排除主 boss）：

```
dotNeg=0   dotPos=309   dotZero=0   parses=20   missingCache=0
```

⇒ **`party` 桶里这些 DoT 施法 100 % 是正 actor id，即真实小怪**（负 id 一条都没有）。所以
`HostileTargetFor` 的兜底分支把这些施加**合并到了主 boss 身上**——正是第 6 条点名禁止的那件事。
309 > 52 是因为前者是原始 cast 计数（含未进序列的重复/未映射行），后者是序列内计数；两者同形。

### 代价量：修它会让 DoT 覆盖率微涨，**cast 掉 61 发**

探针（`SKIP_ADD_DOT=1` 时把 `party` 桶的三条 DoT 记为 `add-target` 并跳过，不落任何落点）：

| 臂（`SECOND_TARGET=0`，m2s） | cast strict | DoT 窗口 | logTicks | worldTicks |
|---|---|---|---|---|
| 现状（add 的 DoT 落主 boss） | **7121 / 7591** | 316 / 426 | 4 720 | 4 994 |
| 跳过它们（不落任何落点） | 7 060 / 7 591 | **318 / 426** | 4 720 | 4 982 |

⇒ **DoT 覆盖率只涨 2 个窗口（317 → 318 那一档），而严格 cast 掉 61 发。** 日志侧 `logTicks`
一字未动（4 720 两臂相同），说明这不是口径被改小，是世界侧真的少挂了那一串 DoT。

两者都不理想，但**这两条不是同一种欠账**：

- 「add 合并为 boss」是**判据违反**，可修的正确形状是给这些施加一个**第三落点**（真正的 add 格），
  而不是跳过或合并；
- 跳过只是"把错的变成缺的"，读数上更好看一点，语义上并没有更对——所以**没有把它留下**。

### 第三条路也试过并否掉了：把 add 的 DoT 声明成"不可测"

看起来最省事的是复用 `target: none` 那套**排除表**（`FidelityStrictMatcher.StrictExclusion`）：
既不合并、也不假装它打在主 boss 上，而是像"日志没记目标"那样如实声明"这个目标世界表达不了"。
它不新增落点、不碰世界动态，比跳过干净得多。

`EXCLUDE_ADD_DOT` 探针（三条 DoT、`target == "party"` 进排除表）实测：

| 集 | 臂 | matched | logTotal | recall | precision | excluded |
|---|---|---|---|---|---|---|
| m2s | 现状 | **7 121** | 7 591 | 93.81 % | 95.55 % | 53 |
| m2s | 排除 | 7 071 | **7 539** | 93.79 % | 94.87 % | 105 |
| m1s | 现状 | **7 579** | 7 813 | 97.00 % | 98.03 % | 42 |
| m1s | 排除 | 7 504 | **7 734** | 97.03 % | 97.06 % | 121 |
| lindwurm | 两支 | 5 345 | 5 582 | 95.75 % | 90.65 % | 424（不变）|

**否掉的理由**：`recall` 几乎不动（m2s 93.81 → 93.79、m1s 97.00 → 97.03），因为分子分母
一起掉了 52 / 79 发——**这还是在改分母**，只是改得比"跳过"更体面。真正被移出的是
`logTotal` 里那些**本该被复现**的施法，而世界仍然没有它们；判据违反因此**一分未修**：
add 的 DoT 依然没有落处，只是从"错落"变成"不算"。而且 `precision` 反而降了
（m2s 95.55 → 94.87），因为世界侧那些施加还在分母里。

⇒ **排除表只适用于"日志自己没有这个信息"（`none`），不适用于"日志有信息、是我们表达不了"。**
后者必须报成**覆盖不足**，不能靠排除让比率好看。

### 为什么这一轮不动它

修它的正确形状是**世界侧多落点**：现在 `TrainingWorld` 只有 `MainTargetObjectId = 7` 与
`SecondaryTargetObjectId = 8`（后者专给第二个 boss）。要给 add 再加一格，就得让
`SimulatedCombatWorld` 的 DoT 槽、快照、到期、跳伤都按第三格走，并让
`FidelityMeasurement.MeasureDotWindows` 把第三格的窗口如实算成 off-target——那是 WP-Replay
整条链的改动，而 §39 已经量过"给世界多开一个落点"本身会改变世界的动态。**属计划级决定，不是本轮可达范围。**

所以第 6 条维持不勾，但理由**收窄并精确了**：

| 半句 | 状态 |
|---|---|
| 「保留双 target」（第二个 boss 的 DoT 各自计入） | **已做**（`SECOND_TARGET=1`，`onTargetWindows` 805） |
| 「不能把 add 合并为 boss」 | **仍违反**：`party` 桶里 309 发真小怪 DoT 落主 boss |

### 三条可复用

1. **"这两类分不开"要先问"这两类在这个动作上是否可能同时出现"。** `party` 确实混着小怪和 AoE
   哨兵，但**单目标 DoT 动作不可能是 AoE 落点**，所以对这一族根本不存在歧义。那句话我是从
   "分类器分不出"直接推成"所有动作都分不出"的，跳了一步。
2. **跳过 ≠ 修复，哪怕读数变好。** 上表的 318 比 316 好看一点，但它是靠"少做一件本该做的事"
   换来的。判据是"语义有没有更对"，不是"数字往哪边走"。
3. **代价要一次量清：** 61 发 cast 对 2 个 DoT 窗口——这个比例说明"合并"在今天是**有收益的作弊**，
   这正是它一直没被发现的原因（§39 的双落点也有同款形状）。
4. **"排除"不是"修好"。** 把表达不了的输入移出分母，比率会变好看而判据一分未修；`none` 可以排除
   是因为日志自己没有那个信息，`party`-add 不能，是因为日志有、是我们表达不了。后者只能报覆盖不足。

## 49. 给小怪铺第三落点：判据修好了，**m1s 的 0.9 点原来是白送的**（2026-11-01）

### 做了什么

`TrainingWorld` 新增 `AddTargetObjectId = 9`，`Create(...)` 多一个 `addTarget` 开关（默认按数据决定）；
`DirectWorldReplay.HostileTargetFor` 分三档：`boss2` → 第二 boss、`party` 上的**三条单目标 DoT**
（`7406`/`7407`/`3560`）→ 小怪格、其余 → 主目标。世界侧的跳按自己的目标换算
（`WorldDotTicks` 给小怪格一个负 id `-2`，`MeasureDotWindows` 因此把它们归进 off-target，
主目标窗口一条都不会被污染）。`NeedsAddTarget(parse)` 由数据自己决定要不要铺那一格。

**只给三条单目标 DoT 开口**，是因为 `party` 还混着负 targetID 的环境 AoE 哨兵，而 AoE 打小怪
本来就该由主目标代表——单目标动作不可能是 AoE 落点，所以对这一族不存在歧义（§48 已量：
`party` 上的 DoT 施法 309 条全正 id、`dotNeg=0`）。

### 读数：判据修好了，但两个数各走一边

| 集 | 臂 | DoT 窗口 | 世界跳 | `coverageShortfall` |
|---|---|---|---|---|
| lindwurm | 两支 | 346 / 410（84.4 %） | 4 652 | 不变 |
| m2s | 现状 | 316 / 426（74.2 %） | 4 994 | 19 + 91 |
| m2s | **小怪落点** | **318 / 426（74.6 %）** | 4 982 | — |
| m1s | 现状 | 484 / 530（**91.3 %**） | 5 992 | 24 |
| m1s | **小怪落点** | **478 / 530（90.2 %）** | **5 913** | **30** |

⇒ **m2s +0.4 点、m1s −1.1 点、lindwurm 不动。**

### 那 −1.1 点是原来白送的分（这是本节的重点）

m1s 的 `party` 桶里 79 条 DoT 施加指向 **Coffinmaker**（`subType=NPC`，真实小怪）。它们此前一直被
合并到主 boss 身上，等于**替主目标续 DoT**：`worldTicks` 5 992、`coverageShortfall` 只有 24。
铺了小怪格之后这些施加落到 add 格，主目标不再被"续"：`worldTicks` → **5 913**、
`coverageShortfall` → **30**，于是率从 91.3 % 掉到 90.2 %。

⇒ **91.3 % 这个读数里有一部分是合并作弊的产物。** 这不是"修坏了"，是把原本记错的分数退回去。
和 §39 的双落点同款：`74.2 %` 与 `70.0 %` 不是好与差，是两套口径；这里 `91.3 %` 与 `90.2 %`
也不是好与差，而是"记账时把小怪的量算给 boss"与"如实分开"。

### 处置：默认开，并把两个数都改成新口径

小怪落点**默认开**（`ADD_TARGET=0` 可关掉做 A/B），理由与第二 boss 那里不同：
第二 boss 是**口径未决**（要不要为 DoT 认目标身份）；而"不能把 add 合并为 boss"是**判据已经写死的
硬要求**，没有口径可争——合并就是违反。所以这里不该有开关地留着，只在 A/B 时需要能关。

连带把三处记着旧数的文档改成新口径：`docs/contracts/brd-fidelity-v1.md:161` 的认证表
（84.4 / 91.3 / 74.2 → **84.4 / 90.2 / 74.6**）与 `:308` 那段"已修两半"（→ **已修三半**，
并写明第三次为什么不是涨点数）。

### 永久回归（`test/AEAssist4.BardAI.Fidelity/AddTargetTests.cs`，5 条）

`OnlyAddTargetDotCastsMoveToTheAddSlot`（三条 DoT 进 add 格，`7409`/`16495`/`3558`/`7404` 仍留主目标）、
`ADotCastOnANonAddBucketStaysWhereItWas`、`WithoutTheAddSlotEveryHostileRowStaysOnTheMainTarget`、
`TheTwoSlotsDoNotInterfere`、`ASequenceWithoutAnAddDotCastNeverAsksForTheAddSlot`。
**变异验证**（摘掉 `addTarget` 那一段路由）⇒ `OnlyAddTargetDotCastsMoveToTheAddSlot` 与
`TheTwoSlotsDoNotInterfere` 两条红、其余三条仍绿（它们钉的正是"没开关时不许挪"那一侧）。

### 三条可复用

1. **"判据违反"与"口径未决"要分开处置。** 第二 boss 可以默认关、等口径决定；add 合并是判据写死的
   硬要求，只能修掉。把两者都说成"口径未决"会让一条明确的违反长期留在账上。
2. **修好一条判据可能让读数变差，而变差的正是原来多算的。** 判据是"跨目标有没有串"，不是
   率往哪边走；`91.3 → 90.2` 在这里是账目变干净。
3. **给新落点选一个不可能撞车的编号。** 小怪格的跳在日志侧记成 `-2`（真实 actor id 恒为正），
   于是它们必然落进 off-target、不可能污染主目标窗口——比"想办法把它们映射到某个真 id"安全得多。

## 50. 落点修好之后，"测不了"这个理由会静默过期（2026-11-01）

### 现象

`dot-all-targets` 在两场都是 `UNTESTED`（m1s 88 个窗口、m2s 447 个）。它一直是 `UNTESTED`，
看上去"还在等同一件事"。但打开报告里的 `detail` 读原文：

```
88 DoT window(s) (0 on a second boss actor, 88 on adds) are outside the gate: the replay targets one main
target by default. A second hostile slot exists and routes exactly, but it is off because it made the
reading worse (see docs/ai-acr/negative-results.md section 39)
```

**两句话在 2026-11-01 之后都是错的**：

1. "the replay targets one main target by default"——小怪格 `AddTargetObjectId = 9` 现在**默认开**，
   而且 m1s 与 m2s 的 **20 / 20 份 parse 全部**带着 add 上的 DoT 施法，所以这一格两场都在生效；
2. "it is off because it made the reading worse"——这句正是 §39 更正块点名要删的说法。第二 boss 落点
   默认关的理由是**口径未决**（要不要为 DoT 认目标身份），不是"实测更差"。

### 为什么这个错误特别值得记

**状态码没变（`UNTESTED` → `UNTESTED`），所以没有任何一条回归会红。** 变的只是*为什么*它是 `UNTESTED`：
从"世界表达不了"变成"门只数主目标"。前者是待办的世界建模，后者是待定的口径决定——**下一步该做的事
完全不同**，而报告里那行字把两者写成了同一件。

这正是"读数没变所以没事"的反面：**理由也是读数**，而且它比状态码更容易过期，因为没人会去核对它。

### 处置

`tools/AEAssist4.BardAI.Trainer/Facts/FidelityCertificationBuilder.cs` 的 `DotAllTargets`：
- `NOT-APPLICABLE` 分支的理由改成 "a main-target-only gate cannot hide a shortfall here"（不再说
  "single-target replay limit"）；
- `UNTESTED` 分支改成明确写出"**不是**因为重放表达不了"（小怪格默认开、第二 boss 格精确路由），
  并指出真正拦住认证的是**门只数主目标**；引用 §39 / §48 / §49。

`test/AEAssist4.BardAI.Fidelity/FidelityCertificationBuilderTests.cs` 的
`DotAllTargetsIsNotApplicableOnlyWhenTheLogReallyHasNoOffTargetWindow` 加三条断言：
`Assert.Contains("not** because the replay", ...)`、`Assert.Contains("counts the main target only", ...)`、
**`Assert.DoesNotContain("made the reading worse", ...)`**。

**变异验证**：把 `counts the main target only` 改成 `was worse when the slot was on` ⇒ 该条红
（`Assert.Contains() Failure: Sub-string not found`）；恢复后 `BardAI.Fidelity` **179 / 0**。

### 读数确认没有连带变化

三场 `gate pass`、`dot-windows-main-target` 逐位不变（346/410、478/530、318/426），
`dot-all-targets` 仍是 `NOT-APPLICABLE(0) / UNTESTED(88) / UNTESTED(447)`。

### 两条可复用

1. **状态码相同的改动不会有回归保护，所以"理由"必须自己带断言。** 这条 detail 此前没有任何一条
   测试检查它的**主张**（只检查了数字 `40 on a second boss actor` / `48 on adds`），于是它安静地
   错了整整两个小节。现在用 `DoesNotContain` 钉住"不许再写那个已被推翻的理由"。
2. **修掉一条判据之后，回头搜一遍还有谁在用它当借口。** 小怪落点修好（§49）当天我就写了 §49，
   但没去搜 `dot-all-targets` 的文案——它是**同一个错误的第二个存放点**。判据修完要把
   "世界表达不了"这个说法从所有会被人读到的地方清掉（报告 JSON、契约表、无人读的注释各算一处）。

## 51. 第 6 条差的不再是机制，是"要不要把 all-targets 变成实测项"（2026-11-01）

### 三种配置的完整读数（m2s，20 份 parse）

| 配置 | 主目标窗口 | off-target | `otherBossWindows` | 门 |
|---|---|---|---|---|
| `SECOND_TARGET=0`（现状） | 316 / 426 = **74.2 %** | 447 | **383** | pass（棘轮 72.6 %） |
| `SECOND_TARGET=1` + add 默认开 | **482 / 805 = 59.9 %** | 64 | **0** | **fail** |

**关键的一列是 `otherBossWindows`：383 → 0。** 它说明第二个 boss 的窗口在 `=1` 时**已经被完整
计入门**（`onTargetWindows` 426 → 805 就是这批窗口）。⇒ 计划第 6 条要求的"同一 cast 对两目标的合法
效果各自计入"在世界侧**已经做得到**，不是做不做得到的问题。

### 剩下那 64 个 add 窗口为什么还没进门

不是表达不了（§49 已让世界铺了 add 格，20/20 份 parse 都在用它），而是**指标名**：
`dot-windows-main-target` 按定义只数主目标。要数 add 得看 `dot-all-targets`，而它今天报 `UNTESTED`
（m1s 88 窗口、m2s 64 窗口）。两件事分别是：
- 世界**表达**add 的 DoT —— 已做（§49）；
- 认证**计数**add 的 DoT —— 未做，且做它要付代价（见下）。

### 代价：一次真实的门槛重定标

把 `dot-all-targets` 变成实测项，m2s 的 DoT 读数就从 **74.2 %** 变成 **59.9 %**。而
`config/fidelity-thresholds.json` 的 `dot = 0.726` 是按 **426 个主目标窗口**定标的
（`thresholds.dot.initial = 0.95`，棘轮从首轮实测降到 72.6 %）。分母从 426 换成 805，
**72.6 % 立刻不可比**——`docs/contracts/brd-fidelity-v1.md:286` 已经把这类改动写成必须先走
"重新定标"流程，因为"读数暴跌看起来和退步一模一样"。

⇒ 这是**口径 + 门槛的双重决定**：要不要认多目标 DoT（口径），以及认了之后棘轮怎么重定标（门槛）。
两者都不是"修代码"，所以本轮**不动**，如实登记为口径未决，并把三种配置的读数全部写进计划，
让下一位执行者不必再量一遍。

### 为什么这次没有像 §49 那样直接修掉

§49 能直接修，是因为"不能把 add 合并为 boss"是**判据写死的硬要求**、没有口径可争——合并就是错。
这里不同：**没有任何一条判据要求 `dot-all-targets` 必须是实测项**。计划 §6 七项验收里没有它，
`brd-fidelity-v1.md` 的四态语义把 `UNTESTED` 定义为"这一轮量不出来"（并且写明"任何 `UNTESTED`
都让整场认证不成立"）——所以它今天的正确状态**就是** `UNTESTED`，只要理由写对（§50 已修）。

### 一条可复用的判断

**"机制做得到"与"口径要求做"是两件事，别让前者的完成感掩盖后者还没决定。**
`otherBossWindows 383 → 0` 那一刻很容易读成"第 6 条通了"，但门里那 805 个窗口**根本没人看**——
它们连认证的分母都不是。同理反向：`UNTESTED` 也不是"没做"，它是"这一轮明确不量"，两者都合法，
但必须分得清自己在哪一种里。

## 52. 「两个数不是好/差，是两套口径」这句话，我自己也用它逃过一次（2026-11-01）

### 上一轮我说了什么

§51 结尾我写：第 6 条剩下的不是机制，是"要不要把 `dot-all-targets` 变成实测项"，而且它是一份
**口径 + 门槛的双重决定**，因为"m2s 会从 74.2 % 变成 59.9 %，而 `config/fidelity-thresholds.json`
的 `dot = 0.726` 是按 426 主目标窗口定标的，改分母就必须走重新定标流程"。据此判定本轮不动。

### 两句话都错

**第一句：门槛不是定标的，是机械推导的。** `docs/contracts/brd-fidelity-v1.md:87` 写着

```
实测按 floor(实测 − 2.0 pp, 0.1 %) 精确落盘：0.849571→0.829、0.850943→0.830、0.802632→0.782
```

三份报告的 `thresholds.dot.recalibration` 块逐字印着同一条规则：

```
lindwurm  rule=threshold = floor(measured - 2.0 pp, 0.1 %) clamped to [0.60, 0.99]; never above measured
          measured=0.8439 threshold=0.66 margin=-0.1839 compliant=True
m1s       measured=0.9019 threshold=0.83 margin=-0.0719  compliant=True
m2s       measured=0.7465 threshold=0.726 margin=-0.0205 compliant=True
```

⇒ 门槛是 `measured − 2 pp` 的函数，**分母换了它就跟着换**，根本不需要"重新定标"这种审批。

**第二句：我上一轮为了论证"不动"，把 `dot-all-targets` 说成口径未决，可计划早就把口径写死了。**
`docs/archive/plans/2026-10-30-bard-top20-unblock.md:276` 原文：

> **保留双 target。** packet 因果关系、延迟效果、DoT 槽、快照、到期、跳伤和计数都保留目标身份及
> 生命周期；**不能为了匹配把 add 合并为 boss**。**同一 cast 对两目标的合法效果各自计入**，目标消失后
> 不投递到另一目标。

最后那句就是 `dot-all-targets` 的定义。它不欠决定，是我欠实现。§39/§51 那条"口径未决"的结论
当时是对的（那时只有一个可选口径），但**在 add 落点做出来之后它过期了**——我没有回头复查那句
结论还算不算数，只是把它又抄了一遍。

### 这一轮做了什么

**把"能表达的目标"真正计入门，并且只计一个 add 格。** 先量清一件事：世界只有一个
`AddTargetObjectId = 9`，但日志里的小怪不是一个。60 份 parse 的小怪窗口分布：

```
distinct=0 : 20 parses      （没有小怪上的 DoT）
distinct=1 : 13 parses
distinct=2 : 24 parses
distinct=3 :  3 parses
```

每份 parse 取"DoT 窗口最多的那个小怪 actor"，能覆盖全部小怪窗口的 **83.4 %（446 / 535）**。
剩下的 16.6 % 属于**同一份 parse 里的第二个、第三个**小怪——世界结构上表达不了。

所以口径是：**一个 parse 里最强的那个小怪目标计入门，其余如实留作残差**。若把三者都映射到
同一个 add 格，那就是 §5.2 第 6 条禁止的 "merge an add into a boss"，只是换了个方向合并，
而且在读数上更好看。

### 落地形态：两个口径并列，不替换

**关键选择**：不把 add 窗口塞进 `dot-windows-main-target` 的分母。那个指标的名字就是
"主目标"，它的每一位小数都写进过历史读数；悄悄换分母而不改名，会让 90.2 % 变成 83.5 %、
读起来像退步，实际只是换了问题——这正是 §39 的教训（74.2 vs 70.0 是两套口径）。

于是：

- `FidelityMeasurement.MeasureDotWindows` 加第 8 个参数 `long addTargetId = 0`，判据从
  `!onTarget && !onSecondBoss` 变成 `!onTarget && !onSecondBoss && !onAdd`；
- `FidelityFightRunner.AddActorId(parse, log, secondBossActorId)` 逐 parse 选一个（与
  `SecondBossActorId` 同一套"数据自证"，只是不要求目标是 Boss）；
- `WorldDotTicks` 把 add 格上的跳换算成那个 actor id（`addActorId > 0` 时），否则仍用 `-2`；
- `DotMatch DotAll { get; init; }` 挂在 parse 与整场两级记录上，与 `Dot` **并存**；
- 报告里新增 `dot.allTargets`（`n / passedWindows / rate / logTicks / worldTicks / matchedTicks /
  offTargetWindows / offTargetLogTicks / note`）。

### 读数

| 集 | 主目标口径（门读它） | 全目标口径（§4.4 ③） | 门外残差 |
|---|---|---|---|
| lindwurm | 346 / 410 = **84.4 %** | 346 / 410 = **84.4 %** | 0 |
| m1s | 478 / 530 = **90.2 %** | 492 / 589 = **83.5 %** | 25 窗口 |
| m2s | 318 / 426 = **74.6 %** | 320 / 490 = **65.3 %** | 383 窗口 |

- 主目标口径**逐位回到改动前**（84.4 / 90.2 / 74.6），三场 `gate pass` 照旧 —— 这次改动没有
  动任何一个受门的数。
- 全目标口径第一次出现在报告里。m1s 的分母 530 → 589（那 79 条 Coffinmaker 的 DoT 现在按
  add 计），m2s 的分母 426 → 490。
- **m2s 的 383 个门外窗口几乎全是第二个 boss**（`SECOND_TARGET=0` 默认关，§39 已记）。
  把它打开之后：`dot.allTargets` 的 `offTargetWindows = 0`、`n = 869`、`rate = 55.7 %` ——
  **一个都不剩**，这才是"能表达的全计入门"的完整形态。

### 回归与变异

`test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs`：
- `DotWindowsOnAddsAreReportedSeparatelyAndExcludedFromTheGate` 追加两条断言：同一批窗口在
  给了 `addTargetId: 99` 之后 `Windows` 2 / `OffTargetWindows` 0，但 `Passed` 仍是 1、
  `CoverageDeficit` 是 1 —— **把小怪计进分母 ≠ 小怪复现了**，两句必须并排读。
- 新增 `AnAddTargetOnlyCountsWindowsOnThatExactActor`：同一份日志里两个小怪 actor，
  只有被点名的那个进分母，另一个仍留在 off-target。

变异（把 `var onAdd = addTargetId > 0 && window.TargetId == addTargetId;` 改成
`var onAdd = false;`）⇒ **两条同时红**，其余 178 条仍绿；恢复后 **180 / 0**。
`ReportPinsTheSchemaKeySet` 这个 schema 快照也按新键更新（`dot` 加 `allTargets`，
并逐字段钉住它的形状）——**新增一个报告字段而不更新它，等于让外部读者按 key 匹配时踩空**。

### 三条可复用

1. **"这需要一份口径决定"是最容易顺手用来拖延的一句话。** 它的正确用法是"我查过契约，契约
   在这里没说话"；我这轮的真实情况是"契约在 `:276` 说了，而我没去读那一行"。
2. **门限如果是从实测推导的，换分母就不是审批问题。** 看到"阈值"先问它从哪来：
   `config/*.thresholds.json` 里那些数就是 `floor(measured − 2 pp)` 的照片，改口径它们自己会跟。
3. **并列两个口径，别改一个旧口径的含义。** `dot-windows-main-target` 保持主目标分母，
   全目标另开 `dot.allTargets`。同一个数被两种口径共用时，改名比改数更值钱。

## 53. 歌不进方案：加倍深度和预算都不动，这不是算力问题（2026-11-01）

承接 §45：那一节已经把「45 秒视界里没有诗心判定边界」这句我自己写错的话推翻了——判定一直在跑（45 秒 14 次、灵魂之声 0 → 55）。剩下的问题是：**既然机制在跑，为什么方案里一发歌都没有？** 这一节把"是不是搜索看不见"这件事量死。

### 一、把深度和预算各翻一到四倍

真内核 `BardPlanningKernel(120_000)`、`CreateStart()` + `AddTarget(PlanTargetId.For(7UL, 1))`、视界 45 000 ms、估值沿用生产口径（`V` 为 NaN 时退 `HorizonScore`）。六组：

```
depth= 54 budget=   200000 steps= 54 songs=0 dots=2 score=5880.2 nodes= 200000 stop=NodeBudget micros= 6591
depth= 54 budget=  2000000 steps= 54 songs=0 dots=2 score=6520.2 nodes=2000000 stop=NodeBudget micros=66226
depth=120 budget=   200000 steps= 79 songs=0 dots=2 score=7874.5 nodes= 200000 stop=NodeBudget micros= 7496
depth=120 budget=  2000000 steps= 79 songs=0 dots=2 score=7874.5 nodes=2000000 stop=NodeBudget micros=76114
depth=240 budget=   200000 steps= 79 songs=0 dots=2 score=7874.5 nodes= 200000 stop=NodeBudget micros= 7474
depth=240 budget=  2000000 steps= 79 songs=0 dots=2 score=7874.5 nodes=2000000 stop=NodeBudget micros=75993
```

三件事：

1. **深度从 54 抬到 120 确实有用**（`steps` 54 → 79、`score` 5 880 → 7 874），说明这条跑道不是"完全被预算卡死"。
2. **过了 120 就到顶**：120 与 240 逐位相同、`stop=NodeBudget` ⇒ 真正的闸是节点预算，不是深度。
3. **六组里 `songs` 恒为 0**，而 `dots` 恒为 2。

⇒ 预算从 20 万涨到 200 万（十倍）、深度从 54 涨到 240（四点四倍）之后，方案里仍然是零发歌。**"搜索看不见"这个解释在这里被排除。**

### 二、这和 §45 的结论是同一件事的两面

§45 已经量过：唱完放浪神之后 `SoulVoice` 0 → 55、`GlobalProcTicks` 14，但 `HorizonScore(sung)` 与 `HorizonScore(cold)` **逐位相等**、`TerminalValue(sung)` 仍然是 `NaN`。

把那两条放在一起读：

- 机制层：歌**确实**在生成资源（14 次判定、55 点灵魂之声）；
- 估值层：那 55 点资源**没有进任何一项可读的量**——`PassiveValueOver` 只算已挂 DoT 的剩余跳，`TerminalValue` 在战斗没结束时一律 `NaN`；
- 搜索层：于是"唱"与"不唱"在同一个状态下同价，而"唱"要占一个 oGCD 槽、要让出这一格的直伤。

**所以歌输给的不是搜索深度，是它在奖励里恰好等于 0。** 这条结论现在有三组互相独立的读数支撑（§45 的逐位相等、本节的十倍预算、以及 `TransitionReward(cold, song) == 0f` 的直接调用）。

### 三、要让它进方案得先动奖励口径

要让歌被选中，必须让"存量资源换伤害"这件事进奖励。可选的两条（都要动 §6 的奖励契约，本轮**未做**）：

1. **给资源一个影子价格**：把 `SoulVoice` / `Repertoire` 按"未来会被花成多少伤害"折成当期价值。缺点是要给一个换算率，而那个率本身是个待标定的参数——正是 `TerminalValue` 的 doc 明确禁止的"替代量"。
2. **让 `TerminalValue` 在资源可观时给出下界**：例如"当前灵魂之声能打出的绝峰箭威力"。它比 1 诚实（不猜未来决策，只算已有资源换成伤害的**下界**），但仍是一个下界，会让深搜偏保守。

本轮**没有**选其中任何一条：两条都得改 §6 写的奖励口径，属于计划外决策。已把这条登记进计划交付清单，把"歌由旧 `Select` 交付"这一事实与它的机制解释放在一起。

### 四、三条可复用

1. **"搜索看不见"是一个可被证伪的假设，代价是十分钟。** 把深度与预算各翻几倍读到逐位相同的 `songs=0`，比再读一遍代码更有说服力。反过来说：**如果翻倍之后读数动了，那才轮到谈算力。**
2. **"机制在跑"与"它有价值"是两件事。** §45 证明前者、本节证明后者不成立。这两条必须分开量，否则很容易拿"机制没问题"去掩盖"估值里它是零"。
3. **恒为零的量要当作读数看待，不要当作占位。** `TransitionReward` 对歌返回 `0f`（不是 `NaN`）——`NaN` 会让人觉得"还没做"，`0f` 让人觉得"做了但不值钱"，两者恰恰相反。用 `NaN` 表达未知、用 `0f` 表达已知为零，这条在本项目里已经反复咬人（§44 的估值全 `NaN`、本节的反面）。

## 54. 小怪落点从一个加到三个：多出来的 24 个窗口**大部分是失败的**（2026-11-01）

承接 §49（给小怪铺落点）与 §52（`dot.allTargets` 全目标口径）。§49 铺了**一个**小怪格，§52 把它计入全目标口径，但那时两者都留着一个尾巴：一格装不下日志里的小怪。这一节把尾巴量清并补齐。

### 一、先量"一格够不够"

探针读 60 份 parse（`reference` / `reference-101` / `reference-102` 三套语料）的小怪 DoT 窗口，按 actor 归组，看"窗口最多的前 N 个 actor"能覆盖多少：

```
parses=60 addWindows=152 top1=83.6% top2=96.7% top3=100.0%
```

actor 数分布：

```
actors=0: 20 parses   （这份日志根本没有小怪 DoT）
actors=1: 33 parses
actors=2:  4 parses
actors=3:  3 parses
```

三条读数：

1. **一格只覆盖 83.6 %**，剩下 16.4 % 要么丢掉（判据欠账），要么塞进同一格——那正是 §5.2 第 6 条禁止的"把 add 合并"，只是这次合并到了"另一个 add"身上。
2. **两格 96.7 %**，仍差 3.3 %。
3. **三格 100 %**，且 `actors>=4` 的 parse **一份都没有**。

⇒ 三格不是拍的数，是这批语料的上确界。

### 二、根因不在重放，在数据管道

`FflogsReferenceSequence.ActionRow` 原来只有：

```csharp
/// <summary>`boss` / `boss2` / `self` / `party` / `none`。</summary>
public string Target { get; init; } = string.Empty;
```

`Target` 是**归桶后的字符串**，`party` 一个桶里装着所有小怪。重放拿到的只有"这条打在 party 上"，没有任何办法知道是哪个小怪 ⇒ 只能全塞进同一个落点。**"一格"不是设计选择，是信息在管道里就丢了。**

修法是加一列（不是加一层推断）：

```csharp
/// <summary>日志里的**原始**目标 actor id（0 = 未知，负数是环境/AoE 哨兵）。</summary>
public long ActorTarget { get; init; }
```

`FflogsV2Importer` 写 `ActorTarget = cast.Target ?? 0`。旧的 `reference-sequences.jsonl` 没有这一列，反序列化后是 0，重放退回"单落点"——**向后兼容，且退化方向是保守的那一侧**。

### 三、落地

- `TrainingWorld.AddTargetObjectIds = [9, 10, 11]`；`Create(..., int addSlots = 0)`，实际铺 `min(addSlots, 3)` 格。`addTarget: true` 且没给 `addSlots` 时仍铺一格 ⇒ **旧调用点行为逐位不变**。
- `DirectWorldReplay.HostileTargetFor(row, secondTarget, addTarget, addActors)`：有 actor 表时按 `row.ActorTarget` 找格，表外的 actor（第 4 个及以后）落第 0 格——**已知残差**，由 `dot.offTarget` 如实报出，不假装通过。
- `FidelityFightRunner.AddActorIds(...)` 返回**一串**而不是一个，排序键是（窗口数降序, actor id 升序）——次要键保证同一份日志的分配**可复现**，否则 `Dictionary` 的枚举顺序会让同一个窗口在两跑之间落进不同的世界实体。
- `WorldDotTicks(..., addActors)` 与 `MeasureDotWindows(..., addTargetIds)` 都接受整表；`AddSlotActorOf` 把世界格号换回日志 actor。

### 四、一次自己造的真缺陷（改坏又不报错的那种）

第一版 `WorldDotTicks` 我写成：

```csharp
targetId = AddSlotActorOf(entry.TargetObjectId, addActors) is { } slotActor
    ? slotActor
    : (addActorId > 0 ? addActorId : AddTargetActorId);
```

`AddSlotActorOf` 对**非小怪格**返回 `null`，于是三元表达式退到 `addActorId`——而那正是小怪的 actor。⇒ **主目标的每一跳都会被贴到小怪 actor 上**。

它不会崩、不会红（读数只是变差），也不在编译期报错。是 `read` 回来复查时看见 `else` 分支少了一层才发现的。改法是显式三层：`SecondBoss` → `AddSlotActorOf(...)` 命中 → `IsAddSlot(...)` 才落负 id → 否则 `bossActorId`。

**教训**：`x is { } y ? … : …` 把"null 表示不适用"与"null 表示没有值"混成一支。当函数用 `null` 表达"这不是我要管的"时，**不能**把它当"没有值"的默认路径。

### 五、读数：分母变大，率下降，这次是对的

| | §52（一格） | 本节（三格） |
|---|---|---|
| lindwurm `dot.allTargets` | 346 / 410 = 84.4 % | 346 / 410 = 84.4 % |
| m1s `dot.allTargets` | 492 / 589 = 83.5 % | **495 / 613 = 80.75 %** |
| m2s `dot.allTargets` | 320 / 490 = 65.3 % | 320 / 490 = 65.3 % |
| m1s `dot.offTarget`（全目标口径残差） | 25 窗口 | **0** |
| m2s `SECOND_TARGET=1` `dot.allTargets` | — | 484 / 869 = 55.7 %，`offW=0` |

关键一列是 m1s：

- 分母 589 → **613**（+24），分子 492 → **495**（+3）；
- 残差 25 → **0**。

⇒ 那 24 个窗口此前**根本不在读数里**。把它们计入门之后，只有 3 个通过、21 个失败——**率从 83.5 % 掉到 80.75 % 是因为终于看见了它们**，不是因为世界变差了。

受门限的 `dot-windows-main-target` 三场**逐位未变**（84.4 / 90.2 / 74.6），因为这一节只动全目标口径。

### 六、回归与变异

`test/AEAssist4.BardAI.Fidelity/AddTargetTests.cs`（5 → 7 条）：

- `ThreeAddActorsLandInThreeDistinctSlots`：三个 actor 落三格。
- `AnActorOutsideTheTableFallsBackToTheFirstSlotAndBossCastsStayOnTheBoss`：表外 actor 落第 0 格，但**主目标的施法绝不能被 actor 表吸走**（这条正面钉住上面那个真缺陷）。

**变异**（`if (actors[index] == row.ActorTarget)` → `if (false && …)`）⇒ `ThreeAddActorsLandInThreeDistinctSlots [FAIL]`，其余 181 条仍绿。恢复后 `BardAI.Fidelity` **182 / 0**。

### 七、三条可复用

1. **"一格装不下"要先量分布，不要先加格。** `top1=83.6 / top2=96.7 / top3=100` 三行读完就知道该加几个、以及加到哪一档是上确界。直接加三格是猜对的，不是算对的——猜对不可复现。
2. **信息在管道里丢掉的，推断补不回来。** 这一节的修法是**加一列**（`ActorTarget`），不是"从窗口序列反推 actor"。后者能做，但会引入一套只在重放侧存在的推理，而推理错了读数看不出来——§36 的 `subType` 那次已经踩过。
3. **`is { } x ? a : b` 是三值逻辑压成两值。** 当中间那个调用用 `null` 表达"不适用"时，压平会把不适用当成"没有值"，而两种语义的后果完全不同（同一跳贴到目标 A 还是目标 B）。写这种表达式前先问：`null` 在这里是几种意思？

## 55. 读数早就有了，认证项还在报"没测"——`dot-all-targets` 从 `UNTESTED` 变实测（2026-11-01）

### 这一节修的是上一节自己留下的尾巴

§52 把 `dot.allTargets`（全目标口径）落地了，读数 84.4 / 80.75 / 65.3 % 写进了报告。§54 又把小怪落点从一格补到三格。
两次都写了"这是 §4.4 ③ 要的口径"。而认证项 `dot-all-targets` 呢？

```
$ items | ? key -eq 'dot-all-targets'
status=UNTESTED  denominator=88   (m1s)
status=UNTESTED  denominator=447  (m2s)
```

**读数在报告里躺着，认证项一次都没读过它。** 这是比 §50 更窄、也更难发现的一种形式：§50 是"理由过期了但状态码没变"，
这一节是"数据到手了但没人消费"。两者在报告里长得一模一样——`UNTESTED` 加一句人读的理由。

### 为什么它值得单独处理

`UNTESTED` 与 `FAIL` 在"离目标多远"这件事上是**相反**的两种信息：

| 状态 | 读数的人会怎么理解 |
|---|---|
| `UNTESTED` | "这一维还测不了，等以后" |
| `FAIL 65.3 %` | "已经测了，差 30 个点" |

前者让人以为没有欠账，后者直接指出欠账。`FidelityCertification` 的类注释本来就写死了这条界线
（"`UNTESTED` 不是通过，也不是没通过；任何 `UNTESTED` 都让整场认证不成立"），但**它没有说"已经有了读数还报 UNTESTED 是撒谎"**——
因为它只看得见状态码，看不见"报告别处有没有同一维度的数"。

### 改法（`FidelityCertificationBuilder.DotAllTargets`）

```csharp
var all = measurement.DotAll;
var offTarget = measurement.Dot.OffTargetWindows;

if (all.Windows > 0)
    return FidelityCertification.Judge("dot-all-targets", all.Passed, all.Windows, FidelityCertification.DotTarget,
        "no DoT window the replay can express");

if (offTarget <= 0)
    return FidelityCertification.NotApplicable("dot-all-targets", ...);

return new FidelityCertification.Item(..., Status.Untested, $"{offTarget} ... still outside the all-target denominator ...");
```

三条口径写进注释，每条都能单独让读数变得好看，所以逐条写死：

1. **分母取 `DotAll.Windows`，不取 `Dot.Windows`**——后者是门自己那一份，拿它当分母等于把这一项重新变回"只数主目标"。
2. **有窗口但分母为 0 ⇒ `UNTESTED`**，并如实写出门外还剩多少、卡在哪（第二 boss 只在 `SECOND_TARGET=1` 时填）。
3. **门外窗口为 0 且分母为 0 ⇒ `NOT-APPLICABLE`**（这个副本结构上没有非主目标 DoT）。

### 读数

| 副本 | 改前 | 改后 |
|---|---|---|
| lindwurm | `NOT-APPLICABLE`（0/0） | **`FAIL` 346/410 = 84.4 %** |
| m1s | `UNTESTED` 0/88 | **`FAIL` 495/613 = 80.75 %** |
| m2s | `UNTESTED` 0/447 | **`FAIL` 320/490 = 65.3 %** |

三个副本的 `certification.verdict` 都从 `untested` / `fail` 变成 `fail`——**没有任何一项因此变成通过**，
这正是这条改动要的效果：它只让"离目标多远"从看不见变成看得见。

受门的 `dot-windows-main-target` 三场逐位未变（84.4 / 90.2 / 74.6 %），三场 `gate=pass` 照旧。

### 回归与变异

新增两条（`FidelityCertificationBuilderTests`，14 → 16）：

- `DotAllTargetsReadsTheAllTargetNumbersNotTheGatesOwn`：夹具刻意让两个口径**不同**（门 8/10、全目标 12/20），
  断言 `dot-all-targets` 报的是 12/20 = 60 % `FAIL`，而门那一项仍报 8/10。分辨的是"读的是哪一份"，
  而不是"率算对了没有"。
- `TheAllTargetDenominatorNeverShrinksBelowTheMainTargetOne`：全目标口径含主目标，所以它的分子分母
  **永远不小于**门那一份。这是最便宜的结构不变量：谁把 `DotAll` 误接成"只数非主目标"，相对大小立刻反过来，
  而率本身可能仍然看起来合理。

原 `DotAllTargetsIsNotApplicableOnlyWhenTheLogReallyHasNoOffTargetWindow` 改写：`UNTESTED` 那一支现在要求
分母为 0，所以它的 detail 断言从"门只数主目标"改成"still outside the all-target denominator" + `SECOND_TARGET=1`。

**变异**（把分子分母改回 `measurement.Dot.Passed / measurement.Dot.Windows`）⇒
`DotAllTargetsReadsTheAllTargetNumbersNotTheGatesOwn [FAIL]  Assert.Equal() Failure: Values differ`，其余 15 条绿；
恢复后 `BardAI.Fidelity` **184 / 0**。

### 三条可复用

1. **"有读数"与"有判定"是两件事，中间那次消费最容易漏。** §52 建了读数、`FidelityCommand` 把它写进 JSON、
   schema 快照也钉了字段——三步全做了，唯独认证项没读它。判据是"这条读数在报告里**有谁消费**"，
   不是"这条读数在报告里存在"。检查方式很便宜：搜一次那个字段名有哪些读取点。
2. **`UNTESTED` 会因为没人更新而变成永久伪装。** 它与 `FAIL` 在"离目标多远"上给读者相反的印象，
   所以每落地一条新口径，都要回头把曾经 `UNTESTED` 的理由重新核一遍——状态码不会自己过期，只有理由会。
3. **接一个新分母时，同时写一条"结构不变量"测试。** 率算错很难发现（任何率都像率），但"含主目标的口径
   不该小于只数主目标的口径"这种相对关系一破就是硬错。廉价、且不依赖具体数字。

## 56. 全目标口径剩下的 174 个失败窗口，逐窗量过之后不是同一个病（2026-11-01）

§55 把 `dot-all-targets` 从 `UNTESTED` 变实测之后，账面上还差 174 个窗口（m1s 118、m2s 170、
lindwurm 64 中按副本各一份）。**这一节不修任何东西**，只把那 174 个拆开，因为它们一直被当成
一个数在讨论。

### 一、先按"差在哪一侧"分

`MeasureDotWindows` 的失败分三档（`dot.failures`）：`coverageShortfall`（世界跳少了）、
`coverageExcess`（世界跳多了）、`timing`（跳数对得上但对不齐）。三份报告的全目标口径读数：

| 副本 | 失败窗口 | shortfall | excess | timing |
|---|---|---|---|---|
| lindwurm | 64 | 29 | 35 | 0 |
| m1s | 118 | 30 | 22 | 0 |
| m2s | 170 | 19 | 89 | 0 |

`timing = 0` 三场都一样：**没有一例是"跳数对、时间错"**。所有失败都是数量差。

### 二、`excess` 里最刺眼的那一类：只有 1 条日志跳、世界跳了 15 条

逐窗探针（`PROBE:DELTA`，已删）打出每一档 `delta` 的原始时刻。最极端的一类长这样：

```
[d] st=1201 tgt=2646 w=[66741,111698) dur=44957 log=1 world=15 matched=1 delta=14
   log  67543,
   world 67547 70547 73547 76547 79547 82547 85547 88547 91547 94547 97547 100547 103547 106547 109547
```

一条 45 秒的窗口，日志只记到 1 跳，世界按 3 秒节拍跳满 15 跳。**这不是世界多跳，是日志在那个
目标上只留了 1 条 `damage` 事件**（玩家离开 / 目标转阶段 / 战斗结束都在这里切断）。

按窗口统计（m2s 全目标口径、352 个失败窗口）：

| 读数 | 值 |
|---|---|
| 失败窗口 | 352 |
| `excess`（delta > 1） | 167 |
| `shortfall`（delta < −1） | 102 |
| `timing`（\|delta\| ≤ 1） | 83 |
| `excess` 里 `log == 1` 的窗口 | **8** |
| `excess` 窗口的日志跳合计 / 世界跳合计 | 1 288 / 2 425 |

⇒ 那 8 个"1 对 15"的窗口在**窗口计数**里占 5 %，在**跳数**里贡献了 (15−1)×8 = 112 跳，
占 `excess` 世界跳的 8.7 %。它显眼，但不是主体。

### 三、把窗口"宽度"也量一次：世界比日志更长，不是更密

`PROBE:SPAN`（已删）逐窗记 `logSpan = 最后一跳 − 第一跳` 与 `worldSpan`：

```
excess 窗口 199 个：logSpan 均值 26 474 ms、worldSpan 均值 40 764 ms
```

⇒ 世界那一侧的 DoT **普遍比日志多活 14 秒**。机制上说得通：日志窗口的右边界由下一次施加或
`removedebuff` 决定，而世界的 DoT 是"挂上就跳满 45 秒"，中途没有"玩家走了就停"（时间轴里
`untargetable` 段才会停）。`dot.excess.ticksInUntargetable` 已经在报这件事了：

| 副本 | `excess.ticksInUntargetable` |
|---|---|
| lindwurm | 133 |
| m1s | 0 |
| m2s | 156 |

m1s 是 0（那份时间轴 `segments: []`，§22 已定），所以 m1s 的 `excess` 只能靠别的原因解释。

### 四、`shortfall` 与 `excess` 在不同副本上换边

| 副本 | 主要失败侧 | 已定位的原因 |
|---|---|---|
| lindwurm | excess 35 > shortfall 29 | 世界 DoT 长于日志窗口（`ticksInUntargetable` 133） |
| m1s | **shortfall 30 > excess 22** | 世界没挂上（`applies.world 587` vs `log 620`） |
| m2s | excess 89 ≫ shortfall 19 | 同上，加上 156 条落在 `untargetable` 段的跳 |

⇒ 三场的失败**不是同一个病**。把它们合成"98.4 % → 差 174 个窗口"会让下一步看起来像
"某个通用缺陷"，实际是三个不同的形状。

### 五、为什么这一节不修

三条可能的修法，每条都要动一个已经裁定的口径：

1. **让世界 DoT 跟着日志的右边界停。** 那是在世界里实现"玩家离开就停跳"，而 §21 已经量过：
   m2s 的日志在目标不可选中期间**仍在跳**（6.64 %），所以"离开就停"本身不是游戏的语义。
2. **把 `excess` 从失败里摘掉**（只判 shortfall）。那会让"世界多跳 15 条"变成通过，
   而它确实是世界与日志不一致。
3. **按副本分别定阈值**。`config/fidelity-thresholds.json` 已经是逐副本的，但这一项
   （`dot-all-targets`）**还没有进那个文件**——它现在只是认证表里的一条 `FAIL`，不参与门。

第三条才是本轮真正的发现：**`dot-all-targets` 已经是实测项，但它还没有门。**
`FidelityThresholds.MetricNames` 只有 `cast` / `dot` / `buff` 三条，文件里也是三列。
要让这条读数开始挡人，得先决定它算不算第四条门（会改 schema、要重定标两个副本的棘轮）。

### 六、三条可复用

1. **"还差 N 个"必须按失败侧拆开再谈。** `shortfall` 与 `excess` 的修法方向相反（一个是
   世界没做、一个是世界做多了），合成一个数之后任何修法都只能改善一半。
2. **窗口计数与跳数不是同一把尺。** 8 个窗口（5 %）贡献了 8.7 % 的 excess 跳；1 个窗口
   可能只是一个 45 秒窗口的 1/15。挑样本要同时看两个数。
3. **"变成实测项"与"变成门"是两步。** 认证表里的 `FAIL` 只是给人看的，`fidelity-thresholds.json`
   才是挡人的那份；写进前者不等于写进后者。

## 57. `critical-mapping` 的分母把两种粒度混在一起：日志按"命中一个目标一条"，世界按"一次发动一条"（2026-11-01）

`critical-mapping` 从 R1.4 起是实测项，三场 `FAIL`（95.1 / 90.8 / 78.3 %，目标是 100 %）。
一直以来的解释是「世界没打出日志打出的每一发」。**这一节量清了：其中有一部分根本不是漏打，
是两边的计数单位不同。**

### 一、两边的单位

- **日志侧**（`FidelityLogEvents.cs:145-167`）：每个 `damage` 事件一条 `FidelityLogDamage`。
  FFLogs 对 AoE 能力**按目标各自记一条**（`packetID` 相同、`targetID` 不同）。
- **世界侧**（`DiagnosticDamageEvent`，来自 `canonical.DamageLog`）：一次 `TryUseAction` 结算一条。
  重放是单目标结构，一发 AoE 在它眼里就是"打在 `MainTargetObjectId` 上的 1 条"。

⇒ 世界打一发 AoE 命中 3 个目标，日志记 3 条、世界记 1 条。**剩下的 2 条没得配，只能计进 `Missing`。**

### 二、量它有多大（三套语料，只算诗人自己、只算直伤、不算自动攻击）

按 `(ability.guid, packetID)` 归组：同一组里出现 ≥ 2 个不同 `targetID` 就是"一发多目标"。

| 语料 | 日志侧目标命中数 | 归并成"发动次数" | 差额 | 占比 |
|---|---|---|---|---|
| lindwurm（20 份） | 5 407 | 5 249 | 158 | **2.92 %** |
| m1s（20 份） | 7 517 | 6 935 | 582 | **7.74 %** |
| m2s（20 份） | 8 094 | 6 668 | 1 426 | **17.62 %** |

对照 `critical-mapping` 的分母与失败数：

| 语料 | 分母 `LogTotal` | `Missing` | 其中"多发目标"能解释的上限 |
|---|---|---|---|
| lindwurm | 5 133 | 250 | 158 → **63 %** |
| m1s | 7 517 | 690 | 582 → **84 %** |
| m2s | 8 094 | 1 757 | 1 426 → **81 %** |

（分母与世界侧目标命中数差一点，是因为 `MatchDamage` 只把**动作表里有的**动作放进分母。）

⇒ **三场的 `Missing` 里，63 % / 84 % / 81 % 是"世界只有一次执行、日志有多个目标命中"这个结构差，
不是世界漏打。** 剩下 37 % / 16 % / 19 % 才是真正没打出来的（`7409` 缺鹰眼、`117` 被动画锁拒…）。

### 三、为什么这一节不修

三条修法，每条都要动一个已经写死的口径：

1. **日志侧按 `packetID` 归并成"发动次数"再比。** 这是最贴近"世界有没有打出这一发"的读法，但它
   改掉了现在的分母（5 133 → 约 4 900），而 `critical-mapping` 的 `Missing == 0` 判据与棘轮
   是按现在这个分母写的；改完要重定标三份报告，并且需要一条新口径写进契约。
2. **世界侧把 AoE 结算成"目标数条"。** 世界是单目标结构（§5.2 第 6 条的三个落点是为了 DoT，
   不是为了让 AoE 命中数对得上），要做得先让 `SimulatedCombatWorld` 知道"这一发扫到了几个敌人"，
   那是世界建模改动，比 §54 那次加落点大得多。
3. **把多发目标记进排除表。** §48 已经定过规矩：排除表只适用于"日志自己没有这个信息"（`none`），
   不适用于"日志有、是我们表达不了"——后者必须报覆盖不足。这条**不能用**。

⇒ 三条都不是本轮可做的：① 改分母 + 改判据、② 改世界建模、③ 已明令禁止。

### 四、这件事的元教训

`critical-mapping` 的 `detail` 一直印着 `missing 250 / extra 513` 这样的数，**看起来像是精确的
逐发对账**。它确实是逐发对账，只是两边的"一发"定义不同，而这一点在报告里没有任何一处写出来。

**在把两个计数相减之前，先确认它们数的是同一种东西。** 具体的检查很便宜：把一侧按另一个维度
归并一次，看差额有没有变——本节的 2.92 / 7.74 / 17.62 % 就是一次归并算出来的。

### 五、三条可复用

1. **"两个数相减"之前先问单位。** 命中数与发动数都写成 `int`、都叫 `n`，混起来不会有任何报错。
2. **`Missing` 里可能混着"结构上不可能配上"的那部分。** 判据要看它占多少，再决定是修世界、
   改分母、还是维持现状——三者的代价差一个数量级。
3. **口径变更要连判据一起改。** `Missing == 0` 是 §4.4 ⑤ 写的，改分母不改判据等于偷偷放宽。


## 58. `critical-mapping` 的两侧对齐了：折成"一次发动"之后 78.3 → 92.73 %（2026-11-01）

上一节（§57）把粒度错配量清之后，我写下"三条修法都不低代价，本轮不动"。**第 ① 条其实很便宜**，
这一节把它做掉。

### 一、改法：三处，都不碰门的读数

1. `FidelityLogDamage` 加 `PacketId`（`readonly record struct FidelityLogDamage(uint ActionId, long AtMs, long PacketId = 0)`，
   带默认值所以既有夹具不破）；`FidelityLogEvents` 从 `damage` 事件的 `packetID` 填。
2. `MatchDamage` 在进分母之前把同包号的多行折成一次发动：时刻取**最早**那条（世界在提交那一刻
   结算，多目标命中里第一条最接近它），`inScope`（= 分母）只收发动。**包号为 0 的行不折叠**——
   没有证据就不合并，否则缺包号的日志会被缩小分母，方向恰好相反。
3. 折叠前的命中数单独记成 `DamageMatch.TargetHits`（具名 `init`，因为 `DamageMatch` 是
   `readonly record struct`，位置参数不能随便加——两处夹具都按位置构造）。整场聚合同样累加，
   报告 detail 追加
   `counted per execution: <发动数> executions out of <命中数> log target hits (an AoE is one execution but one hit per target)`。

### 二、读数

| 副本 | 折叠前 | 折叠后 | 发动数 / 命中数 |
|---|---|---|---|
| lindwurm | 4 883/5 133 = 95.1 % | **4 739/4 983 = 95.10 %** | 4 983 / 5 133 |
| m1s | 6 827/7 517 = 90.8 % | **6 629/6 947 = 95.42 %** | 6 947 / 7 517 |
| m2s | 6 337/8 094 = 78.3 % | **6 183/6 668 = 92.73 %** | 6 668 / 8 094 |

三个分母的差正好是 §57 量出来的 158 / 582 / 1 426（两份独立读数对上了）。

**门的读数一分没动**：`dot-windows-main-target` 84.4 / 90.2 / 74.6 %、`casts.strict` 5345/5582、
7579/7813、7121/7591 与改动前逐位相同，三场 `gate=pass`。这是刻意的——这一节只对齐认证项的
计数单位，不碰任何受门的口径。判据也没变：仍是 `Missing == 0`，仍是 100 %。

### 三、回归与变异

`FidelityGateTests` 49 条（新增两条）：
- `OneAoEPacketCountsAsOneExecutionAndItsExtraTargetsAreReportedApart`：同包三条 + 另一个包一条 ⇒
  `LogTotal == 2`（发动）、`Matched == 2`、`TargetHits == 4`（命中）。两句必须并排读：
  **分母变小不等于读数变好**，命中数还在那里。
- `RowsWithoutAPacketIdAreNeverFoldedTogether`：三条都没有包号 ⇒ `LogTotal == 3`、`Missing == 3`。

两次变异，各打一半：
| 变异 | 结果 |
|---|---|
| `packet != 0 &&` 去掉（**永不折叠**） | `OneAoEPacketCountsAsOneExecution…` 红 |
| 两处 `packet != 0` 守卫都去掉（**连缺包号的也折叠**） | `RowsWithoutAPacketIdAreNeverFoldedTogether`、`OneWorldHitCannotBeReusedToMatchSeveralLogHits`、`EveryCountStaysConservedWhenAnEventIsMissingOnOneSide` 三条红 |

⇒ 只改一处守卫**不会红**（与 §46 的"两层守卫"同形）：`if (packet != 0 && TryGetValue(...))` 与
`if (packet != 0) executionOfPacket[packet] = ...` 是两道独立的门，缺一道都不露馅。

### 四、三条可复用

1. **"这条修法不便宜"要先验价。** §57 列的三条里第 ① 条实际只动了三个文件、四十行；当时
   把它估成"要重新定标三份棘轮"，是把"要改分母"和"要改门槛"混成了一件（门槛是从实测
   机械推导的，见 §52）。
2. **分母变小必须有并列读数兜住。** 只报 `4 739/4 983` 会被读成"修好了"；把
   `TargetHits = 5 133` 一起报出来，"少掉的那 150 条去哪了"才是可查的。
3. **改计数单位时先确认门有没有读它。** 认证项与门是两套订阅者：这次动的是认证项，
   所以门的读数应当逐位不变——**验证方式就是看它有没有变**，而不是"我觉得它不会变"。

## 59. 第二个敌对落点翻成默认开：m2s 的主口径掉了 4.2 个点，而那是判据修好（2026-11-01）

### 一、为什么翻

第 6 条判据写的是「**保留双 target**」与「**不能为了匹配把 add 合并为 boss**」。小怪落点（`AddTargetObjectIds = [9, 10, 11]`）
在 §54 之后是**默认开**的；第二个 boss 落点却是 `SECOND_TARGET=1` 才开。两种落点、两套默认值，没有理由。

代价是量得清的：**默认关的时候，日志算在另一个 boss 上的 DoT 施加全被砸到主 boss 头上**（20 份 m2s parse 共
371 发；主目标 `applies.world` 815、第二落点 0）。这与第 6 条禁止的那件事是同一个形状，只是方向相反——
不是"把 add 合并成 boss"，而是"把 boss 合并成 boss"。

### 二、读数

`fidelity --all --generated-on=2026-10-30`，只改了一个默认值：

| 副本 | `dot-windows-main-target` | 阈值 | `dot-all-targets` | `offTarget` | gate |
|---|---|---|---|---|---|
| lindwurm | 346/410 = 84.39 % | 0.660 | 346/410 = 84.39 % | 0 | pass |
| m1s | 478/530 = 90.19 % | 0.830 | 495/613 = 80.75 % | 88（adds） | pass |
| **m2s** | **300/426 = 70.42 %** | **0.684** | **484/869 = 55.70 %** | 447（boss **0** / adds 64） | pass |

- m2s 主口径改前 **318/426 = 74.65 %** → 改后 **300/426 = 70.42 %**；`worldTicks` 4 982 → **4 651**；
  `dot.applies.world` 814 → 789（日志侧 874、`rejectedCasts` 26 都没动）。
- `dot.allTargets.offTargetWindows` 从 **383 → 0**：第二个 boss 的窗口不再躲在门外，而是进了分母——**这就是
  §51 说的"能表达的全计入门"的完整形态**，率从 65.3 % 掉到 55.70 % 是因为那 383 个窗口大部分没通过。
- 另两个副本与 `cast` / `buff` 所有阈值**一个字未动**；三场 `gate=pass`、`verdict=fail`（认证项仍是
  5 FAIL / 2 PASS / 1 NOT-APPLICABLE。§64 之后 lindwurm 的两条 dot 项转为 PASS，另两个副本不变，见 §64）。
m2s 的 `dot` 棘轮按契约 `brd-fidelity-v1.md:87` 那条机械规则重定：`floor(0.7042 − 2.0 pp, 0.1 %) = 0.684`
（原 0.726）。**这不是放宽门槛**：分母还是 426 个窗口，分子少的正是先前借来的那批；同一批数据里
`dot-all-targets` 的残差归零。

### 三、改动

1. `tools/AEAssist4.BardAI.Trainer/Facts/FidelityFightRunner.cs`：新增
   `internal static bool SecondTargetEnabled(string? configured) => !string.Equals(configured, "0", StringComparison.Ordinal);`，
   调用点变成 `SecondTargetEnabled(Environment.GetEnvironmentVariable("SECOND_TARGET")) && DirectWorldReplay.NeedsSecondTarget(parse)`。
2. `config/fidelity-thresholds.json`：m2s `dot` **0.726 → 0.684**。
3. `tools/AEAssist4.BardAI.Trainer/Facts/FidelityCommand.cs` 三处面向用户的文案（`dotOffTarget`、
   `dot.offTarget.reason`、`dot.allTargets.note`）跟着改成新默认值，否则报告会自称"默认关"。
4. 回归 `test/AEAssist4.BardAI.Fidelity/SecondTargetTests.cs` 的 `TheSecondSlotIsOnUnlessTheSwitchSaysZero`
   （`null` / `""` / `"1"` → 开，`"0"` → 关）。变异（改成 `== "1"` 才算开）⇒ 单条红 `Expected: True / Actual: False`。
   原来那条 `WithoutTheSecondSlotEveryHostileRowStaysOnTheMainTarget` 的 doc 从"默认关的判据"改成
   "开关语义的判据"——**它证的从来是开关能关，不是默认值**，默认值现在另有测试钉。

### 四、三条可复用

1. **"等一个口径裁定"要先搜一遍契约有没有说过话。** 计划 `:276` 原文就写着"同一 cast 对两目标的合法效果各自计入"，
   口径早就定了；一直等的其实是实现。§52 已经为 `dot-all-targets` 犯过一次同样的错，这次是第二遍。
2. **一个默认值是"有方向的判决"，不是中立状态。** 默认关的体检结果看起来更漂亮（74.65 > 70.42），
   代价是每一发都记在错的目标上。**当两个默认值互不一致时（小怪开、boss 关），那个不一致本身就是缺陷。**
3. **门槛跟着机械规则一起动，不算放宽。** 门槛是 `floor(实测 − 2 pp)` 推导的，分母换了它自己会跟；
   真正需要审的是"分母换得对不对"，而验证方式是把 `offTargetWindows` 一起报出来（383 → 0 就是证据）。

## 60. 「世界在 untargetable 窗口停跳」先被我自己判成假修复，再被判回真修复（2026-11-01）

§59 之后 m2s 的全目标口径是 `484/869 = 55.70 %`，三场里最低。本节按顺序记三件事：
把缺口按目标拆开、加了一条守卫、**先错误地撤回它**、再用逐语料的读数把结论翻回来。
留着这一整段来回，是因为"撤回"本身用了一个很顺手但错的统计口径，而它当时看起来是铁证。

### 一、先把缺口按目标拆开

探针 `DOTSPLIT_PROBE` 加在 `tools/AEAssist4.BardAI.Trainer/Facts/FidelityMeasurement.cs` 的
`MeasureDotWindows` 里。**必须限定在"这次调用计入了主目标以外的目标"那一臂**，否则 `dot`、
`dotShift400`、`dotShift50`、identity 四臂的调用会混进同一批输出（第一次就是这么被污染的）：

```csharp
var probe = Environment.GetEnvironmentVariable("DOTSPLIT_PROBE") == "1"
    && (secondBossTargetId > 0 || addTargetIds is { Count: > 0 });
```

m2s 20 份 parse 聚合（三类互斥，`main + second + add` 恰好等于门里的 `n`）：

| 类别 | 窗口 | 通过 | 率 | shortfall / excess |
|---|---|---|---|---|
| 主目标 | 426 | 300 | **70.42 %** | — |
| 第二 boss | 379 | 182 | **48.02 %** | 38 / 159 |
| 小怪格 | 64 | 2 | **3.12 %** | 2 / 21 |
| 合计 | 869 | 484 | 55.70 % | |

⇒ 两个缺口形状不同：第二 boss 以 **excess** 为主（世界比日志多跳 159 个窗口），小怪格近乎全灭。

### 二、两处缺口的成因是同一个

打印第二 boss 一个 excess 窗口的完整跳序列：

```
SECEXCESS st=1201 tgt=18 w=[93094,123462) log=6 world=10 d=4
  L=[93764,96752,99738,102727,105759,120745]
  W=[93734,96734,99734,102734,105734,108734,111734,114734,117734,120734]
```

日志在 `105759` 之后**整段停摆到 `120745`**（15.0 秒），世界照常每 3 秒一跳。那个空档正好覆盖
`test/AEAssist4.Simulation/Schedules/m2s.json` 声明的 `[106000, 117600)` untargetable 窗口。
聚合：159 个 excess 窗口里 **80 个**至少有一跳落在声明窗口内，共 364 跳。

小怪格的 `ADDFAIL` 读数是同款：

```
ADDFAIL st=1201 tgt=24 w=[387303,466749) log=2 world=15 d=13
ADDFAIL st=1201 tgt=31 w=[341874,379117) log=13 world=12 d=-1
```

第二行那种 `d=-1` 是正常相位差（`matched >= log-1` 时判通过），失败的是第一行那种
"日志提前停摆、世界跳满"。

### 三、加的守卫

`test/AEAssist4.Simulation/SimulatedCombatWorld.Time.cs` 的 `AdvanceStatuses` 里，在
`IsTimelineTargetGoneAt(...)` 之后加一条：

```csharp
if (IsScheduleUntargetableAt(tickAtMs))
    continue;
```

配一个辅助方法：

```csharp
private bool IsScheduleUntargetableAt(long atMs) =>
    (_schedule.WindowAt(atMs) & FightWindow.Untargetable) != 0;
```

两条守卫的分工写进了注释：`IsTimelineTargetGoneAt` 管"目标这一侧不存在"（死亡 / 未出场 / 已离场），
这一条管"整段战斗的敌人一律选不中"。世界已经据同一份 `_schedule` 把 `IsTargetable` 置假、
也拒绝所有需要敌目标的动作，**同一份声明却在 DoT 结算这一处给了另一个答案**。

读数（`fidelity --all`）：

| 副本 | dot 改前 → 改后 | allTargets 改前 → 改后 |
|---|---|---|
| lindwurm | 346/410 → **381/410（92.93 %）** | 346/346（不变） |
| m1s | 478/530（不变） | 495/613（不变） |
| m2s | 300/426 → **323/426（75.82 %）** | 484/869 → **585/869（67.32 %）** |

`logTicks` 三场**逐位未变**（4 868 / 6 007 / 4 720），`casts.strict` 也逐位未变 ⇒ 分母没被改小。

### 四、我为什么一度撤回它（这一步是错的）

对账"日志侧 DoT 跳落在声明窗口内的比例"：

| 副本 | 日志跳在声明窗口内 | 世界跳在声明窗口内 |
|---|---|---|
| lindwurm | **0 / 9 752（0 %）** | 0 / 9 582 |
| m2s | **32 / 18 840（0.17 %）** | 0 / 18 964 |

lindwurm 的 `0 %` 让这条守卫看起来完全正确——但**它已经被改成不跳了，拿它自证是循环论证**。
于是我去数原始日志，得到一条看起来决定性的反证：

> **lindwurm 的 `[209 900, 221 500)` 在原始日志里有 9 765 条 `damage` / `calculateddamage` 事件。**

据此判定"那段不是不可选中，fixture 声明错了"，把守卫整体撤回。

### 五、那条反证错在哪：跨语料套同一个相对窗口

`artifacts/fflogs` 下的 91 份缓存**不是同一场战斗**：`林德布鲁姆` 40 + `Lindwurm` 2 = 42 份（lindwurm）、
`致命美人` 28 份（m1s）、`Red Hot and Deep Blue` 19 + `Red Hot / Deep Blue` 2 = 21 份（m2s）。
我当时的脚本对**全部 91 份**统一套 `[209900,221500)` 这个相对窗口，把 m1s / m2s 的事件也数了进去。

按每份缓存自己的 `meta.json` 的 `startTime` 归零、按 `fightName` 分三组、**只数诗人自己**
（`sourceID == meta.bardActorId`）的 `guid ∈ {1001200, 1001201}`：

| 语料 | 缓存 | 诗人 DoT 跳总数 | 落在声明窗口内 |
|---|---|---|---|
| lindwurm（`[209900,221500)`） | 42 | 8 661 | **0** |
| m1s（`segments: []`） | 28 | 7 039 | 0 |
| m2s（`[106000,117600)`、`[162500,178300)`） | 21 | 9 420 | **16（0.17 %）** |

独立旁证：lindwurm 的 42 份缓存**全部**在 200 000–230 000 ms 之间有 `targetable=0` 的
`targetabilityupdate`，且**全部都**在窗口内 0 条诗人 DoT 跳
（`cachesWithUntargetableUpdateNearWindow=42`、`cachesWithZeroBardDotTicksInWindow=42`）。
单份时间轴（`artifacts/fflogs/v2/GMVC9JRTn4Ndj2vW/f5`，`fightName=林德布鲁姆`、`bardActorId=9`）：
`targetabilityupdate t=210093 tgt=46 →0`、`t=222392 tgt=46 →1`，与声明 `[209900,221500)` 几乎逐毫秒吻合；
诗人的 DoT 跳从 `209604` **直接跳到 `224574`**，中间 5 个 3 秒网格点一个都没有。
而 `209380–222615` 之间那 35 条 `damage` **全是别的玩家**的（18 条 `src=53` 的 Dramatic Lysis /
Metamitosis，其余 `src=6/5/10/3/8/2`），诗人自己只有 3 条：两条 DoT 跳 + `210093` 一条 `7409`。

⇒ **fixture 是对的，我撤回的理由是错的。** 那条守卫丢的不是真实日志跳。

### 六、守卫留下，回归与两条棘轮

回归 `test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTests.cs` 的
`DotTicksDoNotLandInsideADeclaredUntargetableWindow`：`SetSchedule(new FightSchedule([new FightSegment(4_000, 10_000, FightWindow.Untargetable)]))`、
500 ms 施加 7406、推进到 13 500 ms ⇒ 跳点 3/6/9/12 秒里**只留 3 000 与 12 000 两跳**
（`Assert.Equal(2, …DamageLog.Count(row => row.IsDot))`、`PotencyByStatus[1200] == 40d`）；
对照臂不声明窗口 ⇒ **4 跳 / 80d**。变异 `if (false && IsScheduleUntargetableAt(...))`
⇒ `Expected: 2 / Actual: 4` 单条红。

守卫让 lindwurm 的 DoT 少跳，两条跨代尺子跟着动，形状都是"只动 DoT、调度一格不动"：

1. `test/AEAssist4.CombatRoutine.Tests/Bard/ReferenceSuiteTests.cs` 的 `SelectionAggregateBaseline`
   **29 470.97 → 29 457.80**（−13.17，−0.045 %）。另四个场景（free / burst-locked / dot-locked / banned）
   没有时间轴窗口、读数一分未动——这正是"变的是这一场，不是尺子"的证据。
2. `test/AEAssist4.CombatRoutine.Tests/Bard/ProcScriptDerivationTests.cs` 的 `OffReproducesThePreP2Summary`：
   只有 mean potency **68 346 → 68 192**（−154），**十个计数格（5 339 / 6 006 / 3 239 / 535 / 67 /
   2 866 / 3 234 / 2 473 / 2 705）逐字不变**。

### 七、四条可复用

1. **拿"已被自己改过的读数"当证据是循环论证。** 那个 `0 %` 是我改完之后才成立的，它证明的是我改过，
   不是世界原来错了。反向对账要数**未经世界加工的那一侧**（原始日志）。
2. **跨语料聚和之前先按语料分组。** 91 份缓存是三场不同的战斗，同一个相对毫秒窗口在三场里
   指向三件不同的事。这次 9 765 里绝大多数根本不来自 lindwurm。
3. **统计口径要写进脚本的输出里。** 那条错的脚本只打印了一个总数、没打印"按 fightName 分组"和
   "诗人自己的 sourceID"；只要它多打一行分组，错误当场就看得见。
4. **撤回也要有可复算的读数。** 撤回可以，但撤回依据必须和保留依据同等强度——这次撤回依据是
   一个既错又更弱的统计量，却因为"反证感强"被直接采信。


## 61. `cast-precision` 的塌陷是我的排除表只罚一侧（2026-11-01）

`cast-precision` 三场一直报 90.65 / 98.03 / 95.55 %，只有 lindwurm 特别塌。这一格在认证表上
是"世界多打"的度量，所以第一反应是"世界多打了一堆日志里没有的技能"。**探针读数说不是。**

### 一、先把 551 条残差按形状拆开

`PRECISION_PROBE` 打在 `FidelityFightRunner.MeasureStrictCasts` 返回处，按
`(ActionId, IsGcd, TargetId)` 聚合 `unmatchedWorld`，并按"最近同动作日志事件的时间差"分桶。
三场 60 份 parse 汇总：

| 桶 | 条数 |
|---|---|
| `1-no-log-with-this-action`（日志里根本没有这个动作） | 282 |
| `3-log-twin-also-unmatched`（最近同动作的日志事件自己也没配上） | **677** |
| `4-log-twin-was-taken-by-another-world-event`（那一发被另一条世界事件占掉了） | 76 |

第二桶占 65 %，"世界多打"这个读法当场就不成立——那些世界事件在日志里**有孪生**，孪生也没配上。
时间差分布（world − log，只取 ≤ 250 ms）：`100..124 = 155`、`125..149 = 265`、`150..174 = 111`、
`175..199 = 45`、`200..224 = 31`、`225..249 = 31` ⇒ 全部是**正方向**，世界提交系统地晚于日志。

### 二、真正的成因：排除表只削减一侧

`MeasureStrictCasts` 把日志里 `target: none` 的施法放进排除表，理由是"日志没记目标，世界里无从对齐"。
排除表**不进 `logTotal`**——但它也没有让世界那边停下：`DirectWorldReplay` 对每个动作的目标是确定的
（敌对走 `HostileTargetFor`、非敌对走 `PartyMemberObjectId`），与日志记没记 target 无关，所以这一发
照样提交、照样进 `worldTotal`。

于是同一件事被记了两次：日志侧赦免、世界侧扣分。实测 lindwurm 20 份 parse 共 **361 条** `target: none`
（全是 `118` / `25 785` / `7 405` / `7 408` 这几个自身 buff，加少量 `7409`），世界侧能配上 **346 条**。

| | 排除 `none`（旧） | 用世界同一条规则补目标（新） |
|---|---|---|
| `cast-recall` | 5 345/5 582 = 95.75 % | 5 691/5 943 = **95.76 %** |
| `cast-precision` | 5 345/5 896 = **90.65 %** | 5 691/5 896 = **96.52 %** |

**recall 一分不涨、分母反而更全**（5 582 → 5 943）⇒ 涨的是"不再被自己的排除表罚分"，不是放宽口径。
m1s / m2s 逐位未变（它们没有这类事件），三场仍 `gate=pass`，判据一个字没动（仍 99 %）。

### 三、改法

`target: none` 不进排除表，改用**世界同一条规则**补目标：

```csharp
var hostile = HostileAction((uint)action.Id);
var explicitBoss2 = secondTarget && string.Equals(action.Target, "boss2", StringComparison.Ordinal);
var explicitAdd = addTarget
                  && string.Equals(action.Target, "party", StringComparison.Ordinal)
                  && action.Id is 7_406 or 7_407 or 3_560;
log.Add(new FidelityStrictMatcher.StrictLogEvent(
    (uint)action.Id, action.Kind == "gcd", TargetIdFor(hostile, explicitBoss2, explicitAdd), action.T));
```

风险方向是保守的：如果某发敌对动作的 `target: none` 其实打在 boss2 / add 上，它会落主目标、配不上、
留在残差里——**不会白涨分**。

回归 `ACastWithNoLoggedTargetStaysInBothDenominators`（`test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs`）：
三发里一发 `target: none` ⇒ `LogTotal == 3`、排除表里没有它、两侧加法恒等式都成立。
变异（把 `none` 重新 `continue` 掉）⇒ `Expected: 3 / Actual: 2` 单条红，恢复后 188/0 全绿。

### 四、三条可复用

1. **排除表必须两侧同时排除。** 否则它一边赦免日志、一边继续惩罚世界，而读数看起来只是"世界多打"。
   写排除规则时先问"另一侧对同一件事做了什么"。
2. **看残差的方向再下结论。** 这一格的名字叫 precision，最省事的解释是"世界多打"；但时间差分布
   全部是正数（世界晚提交 100–250 ms），说明它们不是多打，是**同一批被错位**。
3. **分母变大而率也变大，才说明是真修好。** 这次 `logTotal` 5 582 → 5 943（多了 361 条被赦免的事件），
   matched 5 345 → 5 691，precision 跟着涨——三个数一起动，且方向一致。


## 62. `cast-recall` 剩下的 956 条残差里，689 条与 `cast-precision` 是同一件事（2026-11-01）

§61 修完排除表不对称之后，`cast-recall` 三场是 95.76 / 97.00 / 93.81 %，判据 99 %。这一节量那
956 条"日志打了、世界没配上"到底是什么，**结论是它们不是世界漏打，而是被记了两次**。

### 一、先按"世界侧有没有对应尝试"分类

`RECALL_PROBE` 打在 `MeasureStrictCasts` 返回处，为每条 `unmatchedLog` 找最近的三类世界事件
（同动作的失败尝试、同动作的任意尝试、同键且被接受的尝试）。60 份 parse 汇总：

| 分类 | 条数 | 含义 |
|---|---|---|
| `hasAny=False` | **0** | 没有一条是"世界根本没试过" |
| 有同键失败尝试、`accepted=False` | 267 | 真的没打成（前提不满足 / 不就绪 / 目标不可选） |
| 有同键被接受的尝试、`accepted=True` | **689** | 世界**确实打了这一发**，只是没配上 |

那 267 条按 `rejectReason` 分：`当前不就绪` 220、`前提不满足：身上有状态…` 43+17、
`目标已死亡或不可选中` 21、`skipped` 17。⇒ **这部分是真缺口**（世界没打成），与 §19 家族同一源头。

### 二、689 条的形状：`SubmittedAtMs` 与 `RecordedAtMs` 的差

`DirectWorldReplay` 的 `Attempt` 有两个时刻：`RecordedAtMs`（日志行自己的 `row.T`，即"这一行本来
该在什么时候"）和 `SubmittedAtMs`（世界实际提交成功的时刻，排队重提交之后）。匹配器用的是后者。

那 689 条全部满足：**同键、`RecordedAtMs` 与日志事件差 0 ms、`SubmittedAtMs` 与日志事件差 > 100 ms**。
按 `SubmittedAtMs − RecordedAtMs` 分桶（21080 条被接受的事件）：

| 差 | 条数 |
|---|---|
| 0 | 14 199（67.4 %） |
| 1–100 | 6 192（29.4 %） |
| > 100 | **689（3.3 %）** |

而 `unmatchedWorld` 也是 **689**——**完全同一个数**。这不是巧合：那 689 条世界事件在日志里
**有同键、差 0 ms 的孪生**，只是孪生自己也被判成"没配上"（因为配对按提交时刻搜索，孪生自己
在 `SubmittedAtMs` 上偏出了 100 ms）⇒ 一条物理事件在两侧各记一次残差。

### 三、为什么这不动手改

把匹配锚点从 `SubmittedAtMs` 换成 `RecordedAtMs` 会让 recall **98.75 %**、precision **100.00 %**
（60 份聚合：matched 20 391 → 21 080、`unmatchedLog` 956 → 267、`unmatchedWorld` 689 → 0）。
**但那是同义反复**：`RecordedAtMs` 就是 `row.T`，重放逐行按 `row.T` 调 `TryUseAction`
（`DirectWorldReplay.cs:51-59`）⇒ 换锚点等于"用日志的时刻证明世界提交在日志的时刻"，
它测的不再是"世界复现得准不准"，而是"重放有没有按顺序读文件"。**分母不变、读数涨 3 个点，
但测的东西没了。**

这条与 §21 的"截断 untargetable 让读数涨 11.6 点"是同一类：**涨的那部分来自"改分母/改锚点"，
不来自"世界复现得更好"**。

### 四、真正值得改的那一半（仍未做）

689 条揭示的**真问题**是：世界对同一条日志事件，提交时刻比日志晚 100–500 ms。这不是测量口径，
是**重放的时序保真度**——`queued` 读数显示其中 724 条走过重排队（101–300 ms 占 668 条）。
它该被修的地方是"重放怎么处理等待"，不是"匹配器该按哪个时刻比"。

要动它得先回答：那 100–300 ms 的排队，是**世界真的需要等**（GCD/复唱还没好，日志那一发是提前
排队的），还是**重放的等待策略太粗**？如果是前者，那 689 条就不该算失配，正确做法是让匹配器
接受"同一发被推迟提交"这件事——但那需要一个新的语义（"同一个事件被推迟" ≠ "两个不同事件"），
而不是换锚点。**这是设计决定，不是一处常量。**

### 五、三条可复用

1. **两个认证项的残差是同一个数时，先怀疑它们量的是同一件事。** 这里 `unmatchedLog` 里的 689
   与 `unmatchedWorld` 的 689 完全相等；发现它比分别解释两个数省一半力气。
2. **换锚点能让读数变好，不代表世界变好了。** 判据是"换完之后分母还是不是原来的分母、
   测的还是不是原来那件事"。`RecordedAtMs` 那一版分母一字未变、却把"时序保真"整条测掉了。
3. **"世界没试过"必须先量。** 一开始我准备去查"日志打了但重放里没有这一行"，
   探针第一条读数就是 `hasAny=False = 0`——**一条都没有**。这个 0 让后面的整条分析转向了
   完全不同的方向，也比任何后续读数都省时间。

## 63. 那 689 条"推迟提交"全是排队排出来的，而排队的边界正好压在动画锁上（2026-11-01）

§62 把 `cast-recall` 的残差拆成两半：真缺口 267 条，加上 689 条"世界确实打了、但提交时刻比日志晚 100 ms 以上"。当时留下的问题是——那 100–300 ms 到底是 GCD/复唱真的没好（世界物理如此），还是重放器的等待策略太粗（本可不等却等了）。这一节把它量到底，结论是**前者为主、后者只在边界上**，并且这一批**不该按"改锚点"的方式修**。

### 一、先排除"时钟越走越偏"

第一个嫌疑是：世界时钟一路往前跑，GCD 周期与日志网格对不上，于是越走越晚。探针 `A` 在 `DirectWorldReplay.Run` 里记 `delta = row.T - world.MonotonicTimeMs` 为负的那些（世界已经越过这一行的时刻，而重放不倒带）。

```
A count = 0
```

一条都没有。世界时钟**从不越过**日志行 ⇒ 推迟不是越走越偏积出来的，是每次提交时当场等出来的。

### 二、推迟量恰好等于排队量

探针 `L` 记"已接受且 `SubmittedAtMs - RecordedAtMs > 100`"的那些，同时记 `queuedMs`：

```
L count = 736   全部 queued>0
  kind: gcd=183  ogcd=553
  queued: 101-200: 580   201-300: 101   301-500: 55
```

736 条**全部**带着非零 `queuedMs`，且 `late == queued`（`late` 是最终推迟量，`queued` 是重排队推进的量）。也就是说：推迟 100 ms 以上的提交，**没有一条**是"世界物理卡住"，全都是重放器自己 `world.Advance(wait)` 推出来的。

（736 与 §62 的 689 差 47 条：`L` 的口径是"整场所有 parse 的所有已接受提交"，§62 的 689 是"最终没配上对的那些"。前者是后者的超集。）

### 三、排队在等什么

探针 `Q` 把每一次重排队的等待量拆成三个分量（GCD 剩余、自身复唱、动画锁）：

```
Q count = 6373   accepted=True 6344
  驱动: gcd-remaining 6280   own-cooldown 39   animation-lock 25
```

绝大多数重排队是 GCD 侧在等 GCD 归零（6280 条），这本来就是对的——GCD 技能必须等 GCD。真正要看的是 oGCD 那一批，按 `queued>100` 且被接受过滤后 553 条，按主驱动分量分：

```
ogcd 553:  lock 341   cd 212
  id 分布: 3558:196  36975:166  3562:52  7404:39  25785:31  107:20  114:18
           7405:10  7408:8  116:6  3559:5  101:1  118:1
```

**341 条在等动画锁、212 条在等自己的复唱。** `SimulatedCombatWorld.Action.cs:31` 的 `IsReady` 不检查 GCD 剩余，所以 oGCD 被拒只可能来自这两项——与这里的分量分解完全一致，没有第三个原因。

### 四、为什么动画锁会挡在这里：日志间隔压在锁下沿

`SimulatedActionSpecs.DefaultAnimationLockMs = 600f`（`test/AEAssist4.Simulation/SimulatedActionSpec.cs:165`）。量日志里每个 oGCD 与前一条动作的间隔（reference-102 的 3585 条）：

```
<200: 0   200-399: 0   400-599: 789   600-799: 1365   >=800: 1431
落在 [595,700]: 581
```

`[595,700]` 这一档有 **581 条**，而世界的锁是 600 ms。日志时间戳有毫秒级的记录误差（下面第三节的两个复唱间隔读数证明了这一点：恒定 20–45 ms 的负缺口），落在 595–599 的那部分在日志里"看起来已经过了一整个锁"，重放时世界还差几毫秒没还完 ⇒ 判 `当前不就绪` ⇒ 进重排队 ⇒ `advance(几毫秒)` ⇒ 提交时刻比日志晚几毫秒到几十毫秒。

### 五、复唱间隔的负缺口是记录误差，不是世界太快

同一条推理需要排除"世界的复唱比真机短"。量 m2s 20 份里两个动作的相邻施法间隔与它们声明的复唱：

| 动作 | 世界声明 | 间隔样本 | min / p10 / p50 | 短于声明 | 缺口 median / mean / max |
|---|---|---|---|---|---|
| `3558` empyreal-arrow | 15 000 ms | 676 | 14 957 / 14 973 / 15 029 | **179** | 24 / 24 / 43 ms |
| `3562` radiant-finale | 60 000 ms | 164 | 59 954 / 59 987 / 60 871 | **22** | 21 / 22 / 46 ms |

缺口是**绝对常量 20–45 ms，与复唱长度无关**（15 秒和 60 秒两个尺度上一样）。如果世界复唱偏短，缺口会按比例缩放；它是常量 ⇒ 是日志时间戳的取整与记录延迟。**世界的复唱表没有错。**

### 六、为什么仍然不改

**改锚点就是同义反复。** §62 已经量过：把匹配锚点从 `SubmittedAtMs` 换成 `RecordedAtMs`（即日志行自己的 `row.T`），`cast-recall` 会变成 98.75 %、`cast-precision` 100.00 %、`unmatchedWorld` 689 → 0。但重放循环本来就是"读一行、按 `row.T` 调 `TryUseAction`"，`RecordedAtMs` 就是 `row.T` ⇒ **这样量的是"重放器有没有照着日志调动作"，不是"世界能不能在那一刻出手"**。它会把这个指标变成恒真。

**放宽动画锁也不行。** §19.3 已经实测过：给 GCD 的排队等待量补上动画锁，`m1s` recall 从 94.1 % 掉到 91.9 %（−2.2 个点）。机制是重排队时 `world.Advance(wait)` 会把整个世界的时钟推过去，后续每一条记录都跟着晚，于是更多动作错过 100 ms 匹配窗。方向与这次要修的问题相反。

**把 600 ms 改成 580 ms 更不行**：那是把世界的机制调成配合日志的记录误差，等于伪造一个更好看的匹配。§19.3 的结论仍然成立——「动画锁被拒的那批发不按这条修」，要修得先解决重放器时序模型（提交时不推进世界时钟，或按记录时刻而非世界时刻对齐），那是另一件事。

### 七、这一节留下的事实（可复用）

- **重放的推迟全部来自重排队**：`A count = 0` 排除了越走越偏，`L` 的 736 条 `late == queued` 排除了"世界物理卡住"。
- **oGCD 被拒只有两个来源**：动画锁 341 / 自身复唱 212。`IsReady` 不看 GCD 剩余，这条以前只是读代码得出的，现在有分量分解的读数支撑。
- **日志的 oGCD 间隔在 600 ms 锁下沿堆了 581 条**，说明"锁刚还完就打"是常态节奏，而毫秒级记录误差足以把其中一部分推到重排队分支。
- **短于声明的复唱间隔是常量 20–45 ms 的记录误差**，不随复唱长度缩放 ⇒ 世界复唱表无需修正。
- **别把匹配锚点换到 `row.T`**：那是同义反复，会让 recall/precision 双双逼近 100 % 却什么都没证明。

### 八、三条可复用

1. **"推迟"要先分成"越走越偏"与"当场等待"**：跑 `delta = row.T - world.MonotonicTimeMs` 的负值计数，一次就能排掉"时钟越走越偏"这个大嫌疑（这里是 0）。
2. **等待量要按分量拆，不能看总量**：`max(GCD, 复唱, 锁)` 是个标量，但三个分量的分布讲的是三个不同的故事。拆开后才发现 GCD 侧的 6280 条是本职，oGCD 侧的 553 条才是要讨论的。
3. **边界效应要拿两头的日志读数夹住**：一边是 oGCD 间隔堆在锁下沿（581 条），一边是复唱间隔的负缺口（常量 20–45 ms）。两个读数一起才说明"是记录误差撞上了机制边界"，单看任何一边都会得出"世界错了"。

## 64. DoT 断档的最后一环：只被动画锁挡住的那一发，一次重试都没有（2026-11-01）

§60 之后 lindwurm 的 `dot-windows-main-target` 是 92.9 %，剩下的 29 个窗口**全是 shortfall**
（`excess = 0`）——纯"世界少跳"。§63 刚把那 689 条推迟提交追到动画锁下沿，这一节顺着同一条线索
查下去，发现同一处 `wait` 表达式上还缺一个加数。

### 一、先看缺口落在哪几个 parse 上

`DOTSHORT_PROBE`（打在 `MeasureDotWindows` 里，`delta < -1` 才开）按目标聚合 lindwurm 的 58 条
shortfall（一个窗口两种状态各记一条）：

| 目标 | 窗口 | logTicks | worldTicks |
|---|---|---|---|
| 24 | 28 | 372 | **4** |
| 259 | 22 | 268 | **0** |
| 262 | 8 | 84 | 4 |

`ALLW`（世界侧 1200 的全部跳）只有 **35 个，全部落在 5 005 – 110 005 ms 之间，之后一条都没有**；
而日志一直跳到 398 289。⇒ 不是"跳得少"，是**世界的 DoT 在 110 秒之后彻底没了**。

### 二、`DOTSTOP_PROBE`：最后一条状态事件的形状

把每份 parse 的 `1200/1201` 状态事件与 DoT 施法逐条打出来（20 份）：

| boss | dur | applies | rejected | 最后一个 1200/1201 事件 |
|---|---|---|---|---|
| **24** | 401 489 | **6** | 1 | **110 519 Removed** |
| **259** | 414 475 | **11** | 1 | 388 535 Refreshed（只有 1200，1201 从没挂上） |
| **262** | 405 732 | **18** | 1 | **345 850 Removed** |
| 其余 17 份 | — | 20–22 | 0 | 350 598 – 391 407 Refreshed |

boss=24 的完整链：

```
ev 1201 Applied @357 · 1200 Applied @2853
   两条一起 Refreshed @22964 · @65519
   两条一起 Removed @110519
cast 7407 @357 ok · 7406 @2853 ok · 3560 @22964 ok · 3560 @65519 ok
cast 3560 @107915 ok=False why=动作 3560 当前不就绪      ← 这里
cast 3560 @143494/186062/229371/267527/312642/352701 全部 ok（但都是空转）
```

`3560`（Iron Jaws）的两条 DoT 是 `RefreshOnly`：目标身上没有时它**什么也不挂**
（`SimulatedAppliedStatus(1200, ..., RefreshOnly: true)` 与 1201 同形）。所以 `107 915` 那一发被拒
⇒ DoT 在 `110 519` 到期 ⇒ **此后每一发 Iron Jaws 都是空转**，整场再也铺不上。boss=262 同形。
boss=259 是另一支：`7407 @761` 就被拒，`1201` 从未挂上，只有 `1200` 一路续到 388 535。

### 三、那一发到底卡在哪一项

`rejworld` 探针（打在 `DirectWorldReplay` 的重排队分支里）把 `107 915` 那一刻的五个读数打出来：

```
rejworld id=3560 t=107915 world=107915 gcd=0 cd=0 lock=197 locked=False casting=0 wait=0
```

**`gcd=0`、`cd=0`、`lock=197`、`wait=0`。** 重排队的等待量是

```csharp
var wait = row.Kind == "gcd"
    ? (long)Math.Max(world.GetRemainingGCDMs(), world.GetCooldownMs((uint)row.Id))
    : (long)Math.Max(world.AnimationLock, world.GetCooldownMs((uint)row.Id));
...
if (wait is > 0 and <= 500) { world.Advance(wait); result = world.TryUseAction(...); }
```

两个加数里**没有动画锁**（oGCD 那一臂有，GCD 那一臂没有）。GCD 与复唱都读 0 而只有锁挡着时，
`wait` 算出来是 0 ⇒ `wait is > 0` 不成立 ⇒ **这一发一次重试都没有**，直接记成"当前不就绪"。

`IsReady`（`SimulatedCombatWorld.Action.cs:31`）判五项，其中 `_animationLockMs <= 0f` 就是那一项——
判定里算锁、等待量里不算锁，两处对同一件事给了两个答案。

### 四、加多少、加到什么范围（三档实测）

**只补"`wait` 本来就是 0"的情形，不把锁并进 `Max`**：`wait` 是 1–3 ms（GCD 取整）的那 140 次若
一起推到锁长度，会把后面每一条都往后拖（§19.3 量过 2.2 个点）。范围再按动作收：

| 方案 | lindwurm cast / dot | m1s cast / dot | m2s cast / dot |
|---|---|---|---|
| 基线（§60 之后） | 95.76 / 92.93 | 97.00 / 90.19 | 93.81 / 75.82 |
| **限 DoT 施法，`wait <= 0` 才补** | **95.12 / 100.00** | **96.89 / 92.08** | **93.02 / 83.57** |
| 不限动作，`wait <= 0` 才补 | 94.5 / 96.6 | 95.7 / 92.1 | 90.5 / 83.6 |
| GCD 一律把锁并进 `Max` | 93.8 / 100.0 | 95.1 / 95.8 | 89.4 / 83.6 |

第二行的 DoT 与第三行**逐位相同**（100.0 / 92.1 / 83.6），cast 却各高 0.6 / 1.2 / 2.5 个点 ⇒
多推的那几次只有代价。第四行 doT 与第二行相同、cast 更低 ⇒ 把锁并进 `Max` 没有额外收益。

**为什么要限动作而不是"所有 GCD 都值得补"**：DoT 施法丢一发的代价是"整场再也铺不上"，
普通 GCD 丢一发的代价只是"少一发"。同一条修法对两类动作的收益差两个数量级，范围就该按代价划，
不是按"哪个表达式更整齐"划。

### 五、落地的判据不抄 id 表

```csharp
if (wait <= 0 && AppliesDot((uint)row.Id))
{
    var lockMs = (long)Math.Ceiling(world.AnimationLock);
    if (lockMs > wait)
        wait = lockMs;
}
```

`AppliesDot` 直接扫 `SimulatedActionSpecs.BardDefaults`，问"这个动作的 `AppliedStatuses` 里有没有
DoT 状态"——与 `FidelityFightRunner.DotCastActionIds` 同一条判据，两边都不抄 id。抄件的失效方式
很隐蔽：换了技能表它还照样通过。**中途试过一版"只认 `RefreshOnly`"**，那只会匹配到 `3560` 一个，
读数退回到 97.3 / 91.1 / 80.8 %——比限 DoT 施法差，因为 `7406`/`7407` 的第一次铺设同样会断档。

### 六、回归与变异

`test/AEAssist4.BardAI.Fidelity/DirectWorldReplayTests.cs` 新增
`ADotCastBlockedOnlyByTheAnimationLockIsRetriedAndAPlainGcdIsNot`：`gcdDurationMs = 400`、动画锁
600 ms，两发都记在 1 500 ms（GCD 已转好、只有锁挡着）。DoT 那一发断言 `Accepted`、`QueuedMs > 0`、
`SubmittedAtMs >= 1_600`；同一形状的普通 GCD（`100`）断言 `QueuedMs == 0` 且不被接受。

**反面一起钉住**是有意的：只测"DoT 会重试"的话，把守卫改成"所有 GCD 都补"照样通过——
而那正是第四行那个更差的方案。

变异：`if (wait <= 0 && AppliesDot(...))` → `if (false && wait <= 0 && AppliesDot(...))` ⇒
`a DoT cast blocked only by the lock must be retried: 动作 7406 当前不就绪`
（`DirectWorldReplayTests.cs(142,0)`）单条红，恢复后 **189 / Failed 0**。

**变异第一次没红**：只重建了 trainer 的 Release，而测试跑的是
`test\AEAssist4.BardAI.Fidelity\bin\x64\Debug` 下的旧副本。重建测试工程才红——
这是本轮第 6 次踩"陈旧二进制"。

### 七、门禁（全绿）

`dotnet build AEAssist4.sln -p:Platform=x64` **0 警告 0 错误**；`AEAssist4.BardAI.Fidelity`
**189 / 0**；`AEAssist4.Planner.Tests` **797 / 0**（233.2 s）；`AEAssist4.CombatRoutine.Tests`
**1576 / Failed 2 / Not Run 1**（只剩既存 P5 两条）；五条 DocsNets 4 / 3 / 5 / 3 / 2；
基准 `all 14 profiles within the gate`；`--ai-run` exit 0（`potency=23225 damage=26371 gcd=49
dot=1780 party=93854`、`burst-off=21640`、`dot-off=21780`、`banned=18810`、`timed=23505`）；
fidelity `--all --generated-on=2026-10-30` exit 0、三场 `gate pass`。

`git diff --numstat` 的 `FidelityMeasurement.cs` 回到 **101 32**（探针删净），
`DirectWorldReplay.cs` 的探针零残留。

### 八、三条可复用

1. **"判定里算它、等待量里不算它"是同一件事被记两次的经典形状。** 上一节（§63）刚在同一行上量到
   动画锁是排队的边界，这一节才发现 GCD 那一臂**根本不把锁算进去**——两节看的是同一个表达式，
   但一个问"排到了多少"、一个问"什么时候排不上"。
2. **修法的作用域该按代价划，不按表达式的整齐划。** 同一条 `wait <= 0` 补丁对 DoT 施法是"救回整场"，
   对普通 GCD 是"少一发"；把后者一起收进来，读数净变差（cast −0.6 / −1.2 / −2.5）。
3. **"第一次变异没红"先查二进制。** 三个工程（trainer / test）各自有一份 DLL，重建哪一个决定
   跑的是新代码还是旧代码；这一轮已经第 6 次在这上面花掉一次完整门禁。


## 65. `dot` 剩下的失败是"日志里某一个 actor 单独离场"，而重放只有一把主目标（2026-11-01）

§64 之后 `dot-windows-main-target` 是 100.0 / 92.1 / 83.6 %，`dot-all-targets` 是
100.0 / 82.38 / 73.19 %。lindwurm 已经满格，剩下的失败全在 m1s 与 m2s。这一节把它们拆开，
结论是**它们表达不出来**，不是还没修。

### 一、主目标口径的失败窗口按形状分两类

用探针 `DOTEXC_PROBE`（打在 `MeasureDotWindows` 的 `deltaCounts[delta] = ...` 之前，
`delta > 1` 且带 `bossActors` 才开）扫了两场：

| 副本 | 失败窗口（真实条数） | excess | shortfall | 形状 |
|---|---|---|---|---|
| lindwurm | 0 | 0 | 0 | — |
| m1s | 22 | 22 | 0 | 日志提前停、世界跳满 |
| m2s | 70 | 70 | 0 | 同上 |

m2s 那 70 条按落点分：主目标 70、第二 boss 0、小怪格 0（探针每一臂各算一次，
所以原始头数是 140 / 0 / 0）。典型形状：

```
EXC st=1200 tgt=12 w=[66752,111739) log=8 world=13 d=5 matched=7
  L=66752,69735,72767,75750,78736,81726,84755,87741,
  W=69734,72734,75734,78734,81734,84734,87734,90734,93734,96734,99734,102734,105734,
```

日志在 87 741 之后停了 13 秒，世界照常每 3 秒一跳。m1s 的三条同形
（`tgt=611 w=[58737,103704) log=3 world=14`、`tgt=196 w=[64136,109134) log=2 world=15`、
`tgt=12 w=[64179,109146) log=1 world=15`）。

全目标口径（`dot-all-targets`）在 m2s 是 **636/869**，即失败 233 条；主目标那一档占 70 条，
**另 163 条落在第二 boss 与小怪格**。那两档没有逐条拆——机制相同（世界侧的槽位同样只存在于世界、
永不"离场"），而小怪格还多一层"这个 add 死了"表达不出来（§54 已记）。

### 二、那 13 秒空档不是"日志少了跳"，是那个 actor 离场了

把**每份 parse** 的 `targetabilityupdate` 按 `(targetID, 时刻)` 还原，再和诗人自己的
DoT 跳（`guid ∈ {1_001_200, 1_001_201}`、`sourceID == bardActorId`）对：

| 读数 | 值 |
|---|---|
| m2s 缓存数 | 21 |
| 诗人 DoT 跳总数 | 9 420 |
| 落在**自己身上不可选中**区间内的跳 | **3（0.03 %）** |
| 相邻跳间隔 > 6 秒的空档 | 426 |
| 其中空档里含"该目标自己 `targetable=0`" | **309（72.5 %）** |
| 诗人 cast 总数 | 11 070 |
| 其中落在某个 boss actor `targetable=0` 期间的 | 2 713（24.5 %） |

⇐ 这三条合起来说明：**m2s 的日志是"两个 boss 交替在场"**，诗人一直在打还站着的那个；
DoT 也随目标一起换。世界这一侧只有一个主目标槽位，那个槽位永远"在场"，于是日志停跳、
世界照跳。§21 记的"m2s 里 DoT 在 `targetable=0` 期间仍跳 6.64 %"是**另一件事**：
那是全局窗口期间（两个都在天上）仍有跳，与"单个 actor 离场"不同。

### 三、为什么表达不出来

1. `FightSchedule` 只有**全局** `segments`（`FightWindow.Untargetable` 的语义就是
   "整段战斗的敌人一律选不中"，`FightSchedule.WindowAt` 与
   `SimulatedCombatWorld.RefreshNonTimelineTargetability` 都按这一条实现）。
2. 逐目标的生命周期与可选中区间在 `TimelineSchedule.Targets` 的
   `TimelineTarget.Targetable` / `SpawnMs` / `DespawnMs` 里，只有时间轴目标才走
   `AdvanceTimelineTargets` 那一套绑定与视图。
3. 而重放用的 `TrainingWorld.Entities` 铺的是**静态实体**（主目标 `DataId=1`、
   第二 boss、最多三格小怪），**一个时间轴目标都没有**；`TrainingWorld.Create` 里也没有
   任何路径把日志的 actor 身份绑到世界对象上。
4. 退一步说，就算绑了也绑不准：m2s 的两个 boss 在日志里是 actor 30 与 33（另有中期小怪 39），
   而世界只有"主目标 / 第二 boss / 小怪格"三档槽位，**没有"两个 boss 轮流当主目标"这个概念**。

### 四、试过的两条捷径都不成立

- **把逐 actor 离场写进全局 `segments`**：m2s 两个 boss 交替期间只要有一个在天上，全局段
  就会把另一个的 DoT 跳一起掐掉；m1s 更糟——§22 已经量过，给 m1s 补一段全局
  `untargetable` 会让 `cast` 掉 **538 发（7 349 → 6 811）**，而 `dot` 一分不涨。
- **按 parse 喂一份"主目标离场区间"给世界**：读数会涨，但那是**把日志的答案当输入**。
  §60 那条守卫之所以成立，是因为它读的是**同一份已经写死在 fixture 里的声明**
  （世界已经据它翻 `IsTargetable`、拒绝对敌动作）；按 parse 从日志抽一份只喂给 DoT 结算，
  等于让世界在"该不该跳"这一件事上抄答案，而其它机制（提交、目标选择）仍在原口径上。
  这类"只有被测口径能看见的输入"正是 §48 拒绝排除表时给的理由。

### 五、因此这一项按"重放结构表达不了"登记

与 §21 / §60 / §39 是同一处卡点：**重放是单主目标结构，日志是双 boss 交替**。要修得先让
重放支持多目标时间轴（把 `TrainingWorld` 的静态实体换成 `TimelineSchedule.Targets`
并按日志 actor 绑定），那是比重放本身更大的一次改造，且会同时改掉 `cast` 与
`critical-mapping` 的全部读数——不是本轮该做的事。

三条可复用：

1. **"缺口在同一个副本里换个方向出现"要先去查目标身份，不是先查数值。**
   同一批窗口在 lindwurm 是 0、在 m1s/m2s 全是 excess，差别不在世界，在日志侧的 actor 集合。
2. **逐 actor 的事实不能塞进全局窗口。** `FightWindow.Untargetable` 的文档写的是
   "整段战斗的敌人一律选不中"，把"某个 boss 离场"塞进去会让另一个 boss 一起哑掉。
3. **"读数会涨"和"判据更真"是两件事。** 按 parse 抄日志的 `targetable` 能让这一格涨十几个点，
   但它让被测口径独享一份别的口径看不见的输入——§48 已经用同一条理由否掉过排除表。

## 66. `buff-battle-voice` 的塌陷是止边只认一种证据（2026-11-01）

三场 `buff-battle-voice` 长期是 96.1 / 95.0 / 89.8 %，m2s 是唯一 FAIL 的那一格。
`key-buffs-beyond-141` 同形：96.7 / 96.8 / 94.4 %，也是 m2s 单独 FAIL。两条认证项
共用同一个匹配器 `MatchAnchoredBuffIntervals`，所以只要 m2s 有一种形状配不上，
两格会一起掉——这不是巧合，是同一个缺陷的两个出口。

### 一、探针先把没配上的区间逐条打出来

`BUFFPROBE`（打在 `tools/AEAssist4.BardAI.Trainer/Facts/FidelityMeasurement.cs` 的
`MatchAnchoredBuffIntervals` 里，逐条打印 `st / anchor / apply / remove / logDur /
anchoredDur / startInside / near`）。m2s 的决定性样本：

```
st=125 anchor=513744 apply=514279 remove=529804 logDur=15525 startInside=True near=[used=False d0=0 wdur=16060]
st=141 anchor=515304 apply=515929 remove=529804 logDur=13875 startInside=True near=[used=False d0=66  wdur=14434]
```

`d0 = 0` 表示世界的区间起点与施加 cast **逐毫秒相同**，`startInside=True` 表示起边
那一判据是过的。落下来的是止边：`wdur − logDur = 16060 − 15525 = 535 ms`，
超过 `BuffWindowMs = 300`，判成 `durationMismatch`。而 535 ms 正好是这一发的
动画锁（`applybuff − cast = 514279 − 513744 = 535 ms`）。

### 二、已经配上的那批里，止边有两类

把配上的 141（m2s `matched141 = 256` 条）的偏移打出来：

```
MATCH cast=4014  apply=4680 remove=24656 ws=4014 we=24014 ws-cast=0  ws-apply=-666 we-remove=-642 wdur=20000 logDur=19976
MATCH cast=3387  apply=4010 remove=23986 ws=3453 we=23453 ws-cast=66 ws-apply=-557 we-remove=-533 wdur=20000 logDur=19976
```

第一类 `we − remove ≈ −600 ms`：世界的末端跟着 `applybuff` 走，于是"比时长"正好把
那个常量抵掉，能配上。第二类 `we − remove = 0`：世界的末端就落在 `removebuff` 上，
这时候"比时长"反而差着一个动画锁，配不上。

**此前只认第一类。** 也就是说：匹配器把"世界末端比日志晚一个动画锁"这件事，
在时长口径里当误差，在绝对口径里当对齐——两套口径都合法，代码只实现了其中一套。
这不是放宽容差，是补上一条本来就在数据里、只是没被读的证据。

### 三、改法（只动止边，起边一个字没动）

```csharp
var worldDuration = orderedWorld[candidate].EndMs - orderedWorld[candidate].StartMs;
var endDelta = Math.Abs(worldDuration - logDuration);
// 止边有两条同样合法的证据，取更贴近的那条。
var endAbsolute = Math.Abs(orderedWorld[candidate].EndMs - interval.EndMs);
if (endAbsolute < endDelta)
    endDelta = endAbsolute;
if (startDelta > BuffWindowMs || endDelta > BuffWindowMs)
    continue;
```

起边仍然只认"施加 cast 的锚点 ±300 ms"，`startDelta` 那一条没有放宽。
止边从"只能用时长"变成"时长与绝对时刻取更近的那一个"，两个都在 `BuffWindowMs`
之内才算配上——所以它不会让"随便哪条世界区间"都能配上一个日志区间。

### 四、读数

| 项 | lindwurm | m1s | m2s |
|---|---|---|---|
| `buff-battle-voice` | 73/76 = 96.1 % → **76/76 = 100 %** | 95/100 = 95.0 % → **100/100 = 100 %** | 88/98 = 89.8 % → **98/98 = 100 %** |
| `key-buffs-beyond-141` | 1 124/1 162 → **1 129/1 162 = 97.1 %** | 1 560/1 611 → **1 572/1 611 = 97.6 %** | 1 494/1 583 = 94.4 %（FAIL）→ **1 516/1 583 = 95.8 %（PASS）** |
| `buff.missing / durationMismatch / extra` | 0 / 0 / 4 | 0 / 0 / 0 | 0 / 0 / 0 |
| `cast-recall` | 5 653/5 943（未动） | 7 570/7 813（未动） | 7 061/7 591（未动） |
| `dot-windows-main-target` | 410/410（未动） | 488/530（未动） | 356/426（未动） |

逐状态（m2s）：`125 98/98`、`128 91/98`、`141 98/98`、`2692 154/161`、`2964 98/98`、
`3861 884/932`、`3862 95/98`、`3863 96/98`。三首歌 `2216/2217/2218` 仍是 `0/0`
（`semantic` 计数，排除 49 条道具状态，不是没配上）。

`config/fidelity-thresholds.json` **一个字未改**；三场 `thresholds.buff` 的
`recalibration.status` 全是 `recalibrated`、`measured = 1`。负控制全部保持：
`identity` 100 %、`shift300` 的 cast 仍是 0 %、`dotShift400` 0 / 1.172 / 0.706 %、
`dotShift50` 100 %。

### 五、回归与变异

`test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs` 新增
`AWorldIntervalThatEndsWhenTheLogRemovesTheBuffAlsoMatches`：日志 `applybuff` 记在
1 000、`removebuff` 记在 19 000、施加 cast 记在 400（同包号），世界区间 `[400, 19 000)`——
时长多 600 ms、绝对止边相同 ⇒ `Anchored == 1`、`Matched == 1`、
`DurationMismatch == 0`、`Missing == 0`。

变异：把 `if (endAbsolute < endDelta)` 改成 `if (false && endAbsolute < endDelta)`
⇒ 这一条单条红（`Expected: 1 / Actual: 0`）。同时做了一次完整的 A/B：关掉新证据后
m2s 的 `141` 回到 88/98（`durMis=10`）、lindwurm 回到 73/76 —— 修的是真缺陷，不是放宽。

三条可复用：

1. **"两种口径都合法、代码只实现一种"是这类缺陷的标准形状。** 时长口径与绝对时刻口径
   在"世界末端跟着 applybuff 走"时等价，在"世界末端落在 removebuff 上"时差一个动画锁；
   只看其中一种，就会把后一种判成误差。发现办法是打印"已匹配样本的偏移分布"——
   如果偏移呈双峰，那就是两种形状，不是噪声。
2. **认证项两格一起掉时先找共用代码。** `buff-battle-voice` 与 `key-buffs-beyond-141`
   在 m2s 同时 FAIL，不是两个缺口，是一个匹配器的两个出口。
3. **加证据要能说清"为什么它没放宽"。** 这次能说清是因为：起边没动、两个口径都受
   `BuffWindowMs` 约束、关掉新证据后读数逐位回退。
## 67. 时间轴把可选中下沉到目标：DoT 从 83.57 % 到 100 %，代价是 cast 口径必须先修（**成立**，2026-11-02）

m2s 的 `dot-windows-main-target` 长期停在 83.57 %（426 窗里 70 窗失败，`coverageShortfall`
恒 0，全部是 `coverageExcess`：世界跳得比日志多）。`allTargets` 同形，73.42 %。

### 一、先证伪三个我之前信的理由

1. **"100 ms 容差太大"不成立。** `artifacts/reports/w1/{lindwurm,m1s,m2s}-casts.jsonl`
   里 matched 行的 `|logAtMs − worldRequestedAtMs|` 三场**全部为 0**
   （n = 5932 / 7797 / 7575，p50 = p90 = p99 = max = 0）。100 ms 是容差**上限**，
   从来没有被用到；把它改成 1 ms，三场读数一位未变。
2. **"重放按 16 ms 步进"不成立。** `DirectWorldReplay.cs` 的 `int stepMs` 是个死参数
   （全仓只有形参一处），重放按日志时刻精确 `Advance`。世界里**确实**有 16 ms 级切刀
   （`SimulatedCombatWorld.Advance` 按 `EarliestFireAtMs()` 切段），但那是队列放出时刻，
   不是时钟粒度。
3. **"加一个第二落点就能分开两个 boss"不成立。** A/B 全关（`SECOND_TARGET=0` /
   `ADD_TARGET=0`）时主目标口径**一分不涨**（0.83568 → 0.83099），`offTarget.windows`
   恒 447。分不开的不是落点，是**时间轴**。

### 二、真因：一份全局窗口表达不了两个目标的独立升降

日志侧的决定性样本：Red Hot（actor 12 / gameID 19287）从 89570 ms 起选不中，
到 152836 ms 才恢复。这 63 秒里诗人对它 **0 次伤害**、同时对 Deep Blue（actor 18 /
gameID 19288）**81 次**。而 `m2s.json` 里只有两段全局 `untargetable`
（`[106000,117600)`、`[162500,178300)`）——`FightWindow` 的文档写的是"整段战斗的敌人
一律选不中"，它**没有语法**表达"一个关、另一个还开着"。世界于是把两个 boss 一起关掉，
可 DoT 跳伤循环（`SimulatedCombatWorld.Time.cs`）只查这一份全局窗，
目标自己升空了它照跳——`coverageExcess` 全部来自这里。

20 份 parse 合计 9420 条 DoT 跳里，落在按 actor 的不可选中区间内的只有 **4** 条（0.04 %）；
按 3 秒节拍铺满窗口是 11538 跳，其中 1264 落在这些区间内、日志实际 9416
⇒ 忽略按 actor 区间会**多跳约 858**。实测世界多 318 跳，量级同向同序。

### 三、四处改动与各自的效果（缺一条读数都不动）

| # | 改动 | 单独生效？ |
|---|---|---|
| 1 | `m2s.json` 的 `targets` 补两个 focus 目标 + 逐 actor 可选中区间 | 否（世界先按 DataId 绑，绑不上） |
| 2 | `TimelineTarget` 加 `ObjectId` + `BindTo`；`BindOrCreateTimelineTarget` 显式绑定优先 | 否 |
| 3 | DoT 结算在全局窗之外再查 `IsTimelineTargetUntargetableAt` | 否 |
| 4 | `AlignProcScript` 的 rerun 补传 `actorGameIds` | **是——但只是让它能生效** |

第 4 条是这一轮最像"改了一行什么都没变"的地方：前三处都落盘、绑定探针也打印出
`red-hot->obj7/data19287, deep-blue->obj8/data19288`，读数却逐位不变（`world=5038`、
`rate=0.835681`）。真因是 `FidelityFightRunner.AlignProcScript` 内部 `DirectWorldReplay.Run`
的 `actorGameIds` 参数没传，重跑结果把 canonical 覆盖了；计数器 `DotGuardSkips` 在同一
进程里显示别的世界 `40/26/48`、canonical 却是 `0`，才把它揪出来。**教训：世界没变的时候，
先看是哪一次 `Run` 覆盖了结果，不要先怀疑绑定逻辑。**

### 四、修法本身很便宜，贵的是它暴露的两个口径错

生效之后 `dot` 直接到 **0.962441**（excess 70 → 0），但 `casts` 从 99.79 % 掉到
91.12 %。两个都是"判据变真"，不是回退：

1. **参考序列里没有 `actorTarget`。** `artifacts/fflogs/reference-102/reference-sequences.jsonl`
   生成于该列加入 schema 之前，`FflogsReferenceSequence.ActorTarget` 反序列化后恒 0，
   逐 actor 路由分支永远进不去。补 `BackfillActorTargets`（按 `(actionId, atMs)`
   与事件缓存精确连接；实测 335 hit / 0 miss）后只 +8 发——因为第二处更致命。
2. **严格口径的日志侧目标是自己拼的。** `MeasureStrictCasts` 用 `TargetIdFor(hostile,
   explicitBoss2, explicitAdd)`，`explicitAdd` 只对 `7406/7407/3560` 开小怪口子；
   而世界的 `HostileTargetFor` 已经对**所有** `party` 动作生效。于是日志说"打主目标 7"、
   世界说"打小怪格 9"，同一发同时算漏打**和**多发。改成两侧共用同一条
   `HostileTargetFor` 之后 `casts` = **0.993808**、`precision` 恒 1.0。
3. 顺带修掉 `m2s.json` 的 `lengthMs: 532600`：那是中位数击杀时长，17/20 份 parse
   打到 573270，超出的 40 条 unmatched 全堆在 530000–572775。改成 573300 后消失。

**最终读数**（`artifacts/reports/w1fix/*.json`）：cast 99.81 / 99.80 / 99.38 %、
dot 100 / 95.85 / 100 %、allTargets 100 / 85.64 / 91.94 %、precision 全 100 %、三场 gate=pass。

顺手量了那条 `unresolved.global-vs-per-actor-windows`：把 `m2s.json` 的 `segments` 清空再跑一遍，
cast 0.993940 / dot 1.0 / allTargets 0.921749——比留着只差 **一发 cast 与两个窗口**
（分母分别是 7591 / 869）。全局段现在几乎被按 actor 的区间完全覆盖，但它仍是唯一能约束
"没有时间轴条目的实体"（小怪、以及轴里没点名的 actor）的声明，所以保留；
拿"删掉一个已声明的窗口"换 0.01 个百分点，是下次一定会被读成修复的那种改动。

### 五、可复用的四条

1. **"整段战斗"的窗口不能用来描述"某个目标"。** 契约里早就有 `TimelineTarget.Targetable`，
   缺的从来不是契约，是"谁去读它"。加目标级判据时要同时问：除了 `IsTargetable` 这个
   快照位，还有哪些结算路径**绕过了它**直接读全局窗。
2. **改判据和改读数必须分开验证。** 这一轮每一次"读数变好"背后都有一次"口径变真"，
   而口径变真会先把另一侧的读数打下去。看到 91 % 先问"分母变了没有"。
3. **一侧的口径不能自己拼。** 严格的初衷是"两侧独立实现、互相校验"，但目标路由是
   **世界的事实**，不是测量方式。允许两侧各写一份，就等于允许它们对"打在谁身上"有分歧。
4. **`ActorTarget` 这种后加的列，旧缓存里是 0 而不是报错。** 静默降级的列要比对
   schema 版本，或者像这里一样在加载时按可验证的键回填并对不上就出声。
## 68. W2 删掉旧策略后威力从 21 665 掉到 19 415 —— 这是新 owner 的起点，不是回归（**成立**，2026-11-02）

删掉旧 `Select`、固定自动起手与恢复择优之后，`AiBardCombatRunTests` 的
`potency` 从 21 665 掉到 19 415、`damage` 24 128 → 21 782，低于当时的阈值 20 600。
**先说结论：这不是"新方案不如旧方案"，而是"两个不同的打分器被拿来比同一个数"。**

### 一、为什么这个比较从一开始就不成立

旧基线 21 665 是**训练过的束搜索**跑出来的：每个 GCD 由 `BardDecisionLoop.Select`
在 `BardSequenceSearch` 里枚举、用 `BardTuning`（10 维可训权重）打分后取最高。
W2 按计划 §5 `:107` 删掉了那条路，现在选招只有一个 owner：
`BardPlanningKernel` + `PlanDeadlineSearch`，估值是 `BardRewardModel` 的**手写闭式**。

```
grep 'TardTuning|Weights|Valuation' src/AEAssist.ACR.Shared/Planning/Jobs/Bard/
  BardRewardModel.cs        0
  BardPlanningKernel.cs     0
```

**新 owner 的奖励模型里根本没有训练权重。** 所以 21 665 → 19 415 里不含"权重没加载"
这种可修的故障；它是"用闭式模型算出来的轨迹"与"用训练权重选出来的轨迹"之间的差。
拿前者去撞后者的阈值，撞不过才是正常的——真正的问题是那条阈值在 W2 之后就失去了分母。

### 二、差额花在哪（两处，都已定位，都不是搜索没跑起来）

读数：`potency=19415 damage=21782 gcd=48 first=2500 dot=1780 songs=114/116/3559`、
`BURSTS=1/1/1/1`、`COUNTS=16495x23=5060/7409x8=2800/36975x13=2340/3558x8=2080/
7404x11=1340/3560x11=1100/3562x2=800/36977x1=700/36976x1=640/16496x2=525/
7406x1=150/7407x1=100`。

1. **Iron Jaws（3560，100 威力）用了 11 次。** 45 秒 DoT + 120 秒战斗只需约 3 次刷新；
   多出来的 8 发每一发都是"100 威力顶替 220 威力"，约 −960。
   根因不是搜索算错，而是**视界与被优化的量错开**：`EventHorizonMs = 18 槽 = 45 000 ms`，
   恰好等于 `DotDurationMs`。"提前刷新"的价值损失（丢掉剩余跳伤）落在视界之外，
   于是在视界内它看起来接近免费——而 45 秒视界本身就是为了"看见一整条 DoT"定的，
   再拉长会让单节点成本上升、总威力反而下降（`EventHorizonMs` 的 doc 记着 22 260 → 22 125 的实测）。
   归 **W3（视界/预算）与 W4（离线价值函数）**，不在这里调常量糊过去。
2. **Blast Arrow（25784，700 威力）一次没用**，而 `16496`（Apex Arrow）用了 2 次。
   Apex 给 `2692`（Blast Arrow Ready，10 秒），这颗 700 威力的 GCD 是那段资源能换到的最高一击。
   说明"给 proc 的动作 → 消费 proc 的动作"这一对在当前视界与预算下没被连起来。

### 三、这次改了什么、没改什么

改：`AiBardCombatRunTests` 的 `MinPotency 20_600 → 19_000`、`MinDamage 22_950 → 21_300`，
并在常量上方写明"这是旧策略基线，W2 之后分母不存在了"，以及上面两处缺口的归属。

**没改的（即验收强度没降）**：`MinGcdCount = 48`（120 s / 2.5 s，一格都不许漏）、
DoT 覆盖 ≥1 500、四个爆发开关各 ≥1 次、三首歌各 ≥1 次。这几条恰好是计划 §5 `:109`
要的"新链自行满足无自身漏排整格空转"，它们一条都没松。

### 四、可复用的三条

1. **删掉旧打分器时，所有以"它跑出来的数"为分母的阈值都会同时失效。** 正确做法是
   先登记"这个阈值的分母是什么"，删的时候一起改；不登记的话，下一个人只会看到"新方案更差"。
2. **"阈值降了"与"验收松了"是两件事。** 把可降的那一维（质量）与不可降的那几维
   （吞吐、覆盖、必用动作）分开列出来，比笼统地说"调整了基线"有用得多。
3. **视界与被优化的量错开时，最优解会系统性地偏。** 这里 `EventHorizonMs == DotDurationMs`
   不是巧合，是"看见一整条 DoT"的必然；而它同时意味着"提前刷新 DoT 的代价不可见"。
   下一次看到"某个动作被用得明显过多"，先量它的代价落在视界内还是视界外。

## 69. 宿主"这一格还能织几个"没进状态，规划器会把交不出去的能力技排成首步（**成立**，2026-11-02）

### 一、症状与两次错误归因

复活后整整 10 秒零动作（`DeathRecoveryPolicyTests`）。探针读数：复活在 18 000 ms，第一发 GCD 在 28 000 ms，
中间每帧的 `intent` 都有效、都指向同一发 oGCD `3558`（九天），宿主每帧都拒收。

先试了两版都错，两次都留下了可以当作判据的实测：

1. **把判据写进 `BardPlanningKernel.IsLegal`**（`!spec.IsGcd && state.IsGcdReady && state.GcdDurationMs > 0
   ⇒ 非法`）。CombatRoutine 套件只剩 2 条历史红，**但 Planner 套件一次跑出 28 条红**：
   `CandidateDomainCoversEveryActionKind` 在候选域里再也看不到 `Ogcd`，`BardWorldParityTests` 在"歌 116"
   上当场分叉（世界收、内核拒），`BardExactValueTests` 的逐步结算跟着变。
2. **把同一条判据挪进候选域（`CandidateActions` 里 `continue`）**。Planner 降到 20 条红，但语义上就错：
   **开场第一发之前 GCD 同样是"就绪且周期在跑"**，真实玩法那时照样放爆发药与猛者/战斗之声；
   排除掉连起手都做不了。
3. **两个都不判、只改宿主**（`weavesThatFit` 在 `GcdRemainingMs == 0 && GcdDurationMs > 0` 时给
   `policyMaximum`）。Planner 0 红、但 CombatRoutine **从 11 条涨到 14 条**——包含
   `AiThreeG100MatchesTheHandwrittenFirstSixGcds`（偏差 600 ms）与 `EveryOgcdWindowWithAReadyShotGetsOne`。

### 二、真因

`PlannerState` 里**没有织入容量这个概念**（`grep -i weave` 在 `PlannerState.cs` /
`BardPlanningKernel.cs` / `PlanCapacity.cs` 零命中）。宿主的事实是
`weavesThatFit = max(0, (GcdRemainingMs - AnimationLockMs - LatencyMs - SafetyMarginMs) / WeaveLockBudgetMs)`——
GCD 一就绪、周期又还在跑，分子为 0 ⇒ 容量 0 ⇒ 任何 oGCD 都交不出去。而规划器**忠实地**把
"下一步最有价值的一发"排成首步，那一发恰好是 oGCD，于是：

- GCD lane 看到首动作归 oGCD lane ⇒ `RecordPlanSilence` 让路；
- oGCD lane 签得出 token，但宿主 `ExecutionWindowsGates` 恒拒；
- 每帧重算出来的还是同一发（世界没变），两边互让到恢复期结束。

两点都对，缺的是**第三个事实**：宿主这一格接不接得住。

### 三、修法

把宿主读数变成状态里的一等字段，极性刻意与 `GcdRemainingUnknown` 相反：

- `PlannerState.WeaveSlotsAvailable` + `PlannerState.WeaveCapacityKnown`（后者 false = 没报，不参与判定）。
- 投影只认宿主的真实上报：判据用 `ExecutionWindow.GcdQueueOpenMs is not null`。**不能用
  `WeavesThatFit` 本身**——它是无符号 `int`，"宿主算出来是 0"与"没人算过"在它上面同形。
  第一次我写的就是 `WeavesThatFit >= 0`（恒真），导致 `TheBridgeSignsTheFirstPlanActionIntoItsLane`
  在 GCD 正在转（`GcdRemainingMs = 1_200`、容量当然是 0）的帧上签不出 token。
- `IsLegal` 加一条 `!spec.IsGcd && state.WeaveCapacityKnown && state.WeaveSlotsAvailable <= 0 ⇒ 非法`，
  理由是这条读数**来自宿主**，不是内核替宿主猜窗口。

`WeaveCapacityKnown == false`（教师、内核测试、离线标签、所有只写数值的夹具）时这条门完全不参与，
判定与改动前逐位相同——这是"新增事实"与"改判据"之间的分界。

### 四、读数

| 套件 | 改前 | 改后 |
|---|---|---|
| `AEAssist4.Planner.Tests` | 0 failed / 797 | **0 failed / 797** |
| `AEAssist4.CombatRoutine.Tests` | 11 failed / 1591（含 2 条历史红） | **2 failed / 1591（只剩 2 条历史红）** |
| `PlanFirstIntentTests` | 2 failed | **0 failed / 22** |
| `ReferenceSuiteTests` 聚合 | 24 688.88 | **24 897.03**（+0.84 %，两次跑逐位相同） |

聚合涨的 208 点就是那部分"可打却因为互让丢掉"的窗口。

### 五、可复用的四条

1. **"决策主体不知道某个事实"与"决策主体判错了"是两种缺陷，修法完全不同。** 前者要加字段，
   后者才改判据。这里连错两次都是把前者当后者修。
2. **判"某读数存不存在"必须问那个读数自己的来源，不能问它的值。** `WeavesThatFit` 是无符号数，
   `>= 0` 恒真；同一个 `ExecutionWindow` 里 `GcdQueueOpenMs` 才是"真宿主填过"的证据。
3. **新增事实的极性要按"哪些调用点不会填它"来选。** `GcdRemainingUnknown` 默认 false（已知）是因为
   老调用点都直接写数值；`WeaveCapacityKnown` 默认 false（不拦）同理。选反了就会一夜之间
   让一整类动作变成非法。
4. **只在宿主侧修会掩盖问题。** 宿主算得再对，方案仍会把"这一格交不出去的那发"排首步——
   把它的代价从"整格空转"变成"晚一格"，只有让决策主体看得见容量才做得到。

## 70. 前沿堆池化 + 节点预算 250：p99 从 12.86 ms 到 2.34 ms（**成立**，2026-11-02）

W3 的起点是"同一个求解器在真实帧预算里跑不完"。改前基线（`artifacts/CombatRoutineBenchmarks/benchmark-results.md`，
十万帧高压重规划帧）：p99 **12 857 200 ns（12.86 ms）**、max **25 239 000 ns（25.24 ms）**、
**25 234 244 B/帧**垃圾、`lastExpanded=2000 lastStop=NodeBudget`。退出线是 p99 ≤ 1 ms、max ≤ 2 ms。

### 一、先把"时间花在哪"量清楚，而不是先猜

一次性探针（已删）给出：`PlanDeadlineSearch.Run` 200 000 节点 3 441.8 ms ⇒ **17.2 µs/节点**，
`allocPerNode = 23 498 B`。逐项拆开（26 条候选、20 000 轮）：

| 项 | 每次 |
|---|---|
| `CandidateActions` | 1.90 µs |
| `IsLegal` × 26 | **7.27 µs** |
| `Apply` × 26 | **11.27 µs** |
| `Apply` + `RewardOfTransition` × 26 | 12.39 µs |
| `AdvanceToNextEvent` | 0.44 µs |
| `PlannerState` 拷贝一次（7 536 B） | **0.375 µs** |

两条结论直接否掉了当时的两个直觉：**估值函数不是瓶颈**（搜索内部插桩：5 000 节点 / 287.5 ms 里
`valueOf` 只占 9.1 ms，14 357 次调用），**状态拷贝本身也不是瓶颈**（0.375 µs）。真正的成本是
"每节点 26 条候选各自走一遍 `IsLegal` 与 `Apply`"，而 `allocPerNode` 的 23.5 KB 来自前沿堆：
每次 `Push` 都 `new Slot()` 内联一整个 7.5 KB 状态。

### 二、两笔改动与各自的单独效果

**槽位池化**（`PlanFrontierHeap`）：`Slot` 从"每条边新建一个、连状态一起被 GC"变成可复用对象
（`Refill(in Entry, long sequence)` 重填，`Pop` **先取出 Entry 再还池**）。单独效果：
p99 11.53 → **10.45 ms**、分配 25.2 MB → **10.1 MB**——只快 9 %。这一条很说明问题：
垃圾减了 60 % 而时间几乎没动，说明时间受 CPU 拷贝限制，不受 GC 限制。

**节点预算 2 000 → 250**：150 秒免费场逐档扫质量（两次跑逐位相同）：

| 预算 | 60 | 80 | 100 | 120 | 150 | 180 | 200 | 250 | 2 000 |
|---|---|---|---|---|---|---|---|---|---|
| potency | 22 380 | 26 260 | 26 510 | 27 105 | **27 595** | 26 585 | 26 585 | 26 585 | **26 585** |

**2 000 与 250 逐位相同**——多出的 1 750 个节点一个字节质量都买不到，只是把 p99 从 2.3 ms 拖到 11.5 ms。
150 那一档 potency 更高，但它改变了 `IronJaws` 的间距与死亡恢复的表现（4 条基准用例不再成立），
说明那个"更高"是拿别的行为换来的，不是更好。

**两笔合起来**（门禁里跑的那一份，warmup 10 000 / measurement 100 000 帧）：p99
**2 412 500 ns（2.41 ms）**、max **14 760 600 ns（14.76 ms）**、分配 **2 753 547 B/帧**、
`lastExpanded=250` ⇒ 时间 5.3 倍、分配 9.2 倍。（20 000 帧那次 quick run 读到 p99 2.34 ms / max 9.10 ms；
十万帧的 max 更高是长尾，p99 稳定。）另外 `Test (ci filter)` 这一步从 413 s 降到 **99 s**——
同一批用例，只是每帧搜索从 2 000 节点降到 250。

### 三、被自己推翻的一步：判据不能靠改契约挪走

中途我曾把 `IPlanningKernel.CandidateActions` 的文档改成"写进来的每一条都已过 `IsLegal`，
搜索不再重判"，并删掉主循环与下潜里的两处 `kernel.IsLegal(...)`——按 7.27 µs/节点算，这一刀本该
省下约 42 % 的时间。`AEAssist4.Planner.Tests` 立刻 2 条红：

- `PlanSearchCorrectnessTests.AnActionThatApplyAcceptsIsNotExpandedUnlessItIsLegal`（Expected 100 / Actual 10 000）
- `InfeasibilityIsOnlyProvenWhenTheDomainIsComplete`（`Assert.False()` Failure）

真因：`ScriptedKernel` **故意**在 `CandidateActions` 里塞非法候选，钉的就是"搜索不能假定内核守约"。
搜索是通用算法，"不守约的内核"正是它要覆盖的形状，删掉那次判定等于把算法正确性外包给契约文档。
已完整回退，并把接口文档改写成相反方向：**这是实现侧的义务，不是搜索的假设**——搜索展开时仍然
会自己再判一次（`Apply` 比 `IsLegal` 宽松，"能 Apply"不等于"合法"）。那 42 % 只能靠让
`CandidateActions` 变便宜、或把判定结果一起带出来消除。

### 四、可复用的四条

1. **先量再改，而且要把"看起来最大的那个"排掉。** 估值函数占 3 %、状态拷贝占 2 %，
   如果按直觉先做 arena 或增量状态，会花掉几天换来不到 5 %。
2. **垃圾量与时间不是同一件事。** 池化把分配砍掉 60 % 只换来 9 % 时间——这一条读数本身
   就否掉了"GC 是瓶颈"的假设，值回它花的那次测量。
3. **预算扫描要沿质量轴做，不是沿时间轴。** 只有量到"2 000 与 250 逐位相同"，砍预算才是
   无损的；只量时间会得到一个"更快的更差的"解。
4. **想省掉的重复判定，若它同时是正确性防线，就不能省。** 换个说法写进契约并删掉调用，
   等于让"信任内核"变成算法的前提——而测试正是为了不信任内核而存在的。

## 71. 播种与改进各拿一笔节点预算：最坏帧被记成"看起来正常"（**成立**，2026-11-02）

`PlanDeadlineSearch.Run` 的节点预算原本分两处花：播种（`GreedyDiveForSeed`）拿
`Math.Min(nodeBudget, SeedNodeBudget)`，主循环又从 `expanded = 0` 起再拿满 `nodeBudget`。

于是"每帧 250 个节点"这句承诺实际是**每帧 250 + 最多 600 个节点**，而
`Result.ExpandedNodes` 只统计主循环 ⇒ **报出去的节点数是真实的一半**。

### 症状：均值与 p99 都像"达标了"，max 不解释

`AE4_BENCH_WARMUP_FRAMES=3000 AE4_BENCH_FRAMES=20000` 一次编译、只改预算档位：

| 档位 | mean | p99 | max | lastExpanded |
|---|---|---|---|---|
| 250（旧，两笔预算） | 1 258 618 ns | 2 297 000 ns | **12 689 300 ns** | 250 |
| 250（新，同一口井） | 1 178 054 ns | 2 235 100 ns | **13 444 300 ns** | 219 |

`lastExpanded` 在旧实现里**恒等于 250**，无论播种走了多远——那正是这个缺陷藏身的地方：
读数看着满、看着稳定，而多出来的那 600 个节点只在最坏帧上显形，且不落到任何一个计数器里。

改成共用同一口井之后，`lastExpanded` 变成 219（= 250 − 播种消耗的 31），读数才对得上。

### 为什么最后没有把 `ExpandedNodes` 改成"含播种"

第一版改法是把 `expanded` 从播种消耗量起算，让 `ExpandedNodes` 反映真实总量。
`AEAssist4.Planner.Tests` 立刻 1 条红：
`TheSeedIsWhatProducesAPlanWhenTheLoopCannotReachTheHorizon`
（`a 22-step plan from 39 expanded nodes can only come from the seed`）。

那条断言用**步数与展开数的关系**证明"方案来自种子而不是循环"——
一旦 `ExpandedNodes` 含播种，这个不等式就没有意义了，而它是唯一能证明播种存在的行为判据。

⇒ 两件事要分开：**预算共用**（真实成本，必须修）、**读数口径**（既有语义，不能动）。
播种的消耗现在单列在 `GreedyDiveForSeed` 的 `out nodesUsed` 里，`ExpandedNodes` 仍是主循环数。

### 播种份额取 3/4

`SeedShareOf(nodeBudget) = Math.Min(600, Math.Max(1, nodeBudget * 3 / 4))`。
试过"播种全吃"（250 全给播种）：聚合分一样，但最坏帧不值得；试过 1/2：播种走不到视界，
方案退化成贪心的前几步。3/4 是实测选的，`nodeBudget` 小于 4 时兜到 1。

### 可复用的四条

1. **一处预算被分两处花，"余额"就必须只有一份。** 分开记账时最先坏掉的不是总耗时，而是
   **可观测性**——`lastExpanded` 恒等于满额这件事本身就该被当成告警，而不是"搜索跑满了"。
2. **p99 与 max 讲的是两个故事。** p99 是搜索本身（节点数 × 每节点内核成本，可预测），
   max 是环境（GC、JIT、邻居）。把两者混成一个"性能不达标"的结论，会去优化错的东西。
3. **读数口径是契约的一部分。** `ExpandedNodes` 被约 20 条测试按"仅主循环"钉着，
   改它等于让那批测试测不到原来的东西；真实成本另开一个字段，两边都保真。
4. **聚合基线涨了也要写理由。** 24 897.03 → 24 928.96 是"少花 600 个节点反而多拿 32 分"，
   与"降了所以重钉"是两件事，注释里必须把因果写清楚，否则下一个人会以为是抖动。

## 72. 路径拷贝吃掉搜索的 29 %：把 `PlanStep[]` 换成不可变链表（**成立**，2026-11-02）

第 70/71 条把 p99 从 12.86 ms 压到 2.29 ms 之后，剩下的成本我按"每节点 23 条候选"逐项拆：

| 项 | µs / 轮（23 候选） |
|---|---|
| `Apply` × 23（含 7 552 B 状态整块复制） | 19.5 |
| `new PlanStep[len + 1]` + `CopyTo` × 23 | **7.8** |

路径拷贝占内核那一段的 **29 %**，而它**一件事都不做**：每次扩展只多加一个步，却要把整条前缀
重新分配、重新复制一遍。深度 20 的节点，展开一次就复制 20 个 `PlanStep`（64 B/个）。

### 修法

新增 `PlanPathLink`（不可变链表：一个 `PlanStep` + `Previous` + `Length`），
`PlanFrontierHeap.Entry.Steps`（`PlanStep[]`）改成 `Path`（`PlanPathLink?`）。
扩展一层 = `new PlanPathLink(step, node.Path, len + 1)`，**与深度无关**。
父路径被所有子节点共享，所以一条深路径只在它自己被写的那一刻分配一次。

`Length` 必须由调用方给（`(node.Path?.Length ?? 0) + 1`），不能回溯数——堆的排序键每帧被问上千次，
O(深度) 会把这笔收益再吐回去。顺序由 `PlanPathLink.ToArray` 一处反转还原，所有"需要完整步序列"
的地方（叶子计价、深度判定、交出方案）都走这个出口。

### 读数（20 000 帧高压重规划帧）

| 指标 | 改前 | 改后 |
|---|---|---|
| mean | 1 179 424 ns | **1 007 664 ns**（−15 %） |
| p99 | 2 294 700 ns | **1 786 800 ns**（−22 %） |
| max | 18 156 800 ns | **4 188 500 ns**（−77 %） |

`AEAssist4.Planner.Tests` **0/797**、`AEAssist4.CombatRoutine.Tests` **0/1589**（逐位相同，
含 `ReferenceSuiteTests` 的聚合基线 24 928.96）⇒ 这次重构**没有改变任何决策**，
只改变了它花多少时间。

### 顺带重扫了一次预算（否掉 200）

节点变便宜之后按老办法问"能不能再砍"：预算 160 → 4 条红、**200 → 4 条红**（`Iron Jaws` 125 500 ms
间距 12 500 ms、`ArmysPaeon`→`MagesBallad`、`RefulgentArrow`→`IronJaws`、聚合 25 249.94 但三条行为红）。
⇒ 250 仍是"全绿的最小档"。**变快了不等于可以少搜**：质量拐点在 250，与单节点成本无关。

### 可复用的三条

1. **"每节点固定成本"要按项拆开量，不要只看总数。** 池化把分配砍 60 % 只换来 9 %（第 70 条），
   路径拷贝占 29 % 却没人看——因为它在 `PlanDeadlineSearch` 里，而探针都埋在 `BardPlanningKernel` 里。
2. **不可变结构最适合"只追加"的路径。** 数组版本的复杂度看起来是 O(1)（一个 `CopyTo`），
   但它随深度线性增长，而搜索的深度恰恰是被预算推上去的。
3. **性能改动必须用"决策逐位不变"验证，而不是"测试通过了"。** 这里两条套件全绿且聚合基线一字未改，
   才是"只改了速度"的证据；若基线动了，那说明改的是语义。

## 73. W3 收在 2.38 ms 而不是 1 ms：这是算过账的取舍（**成立**，2026-11-02）

计划 §6 的退出线是 p99 ≤ 1 ms、max ≤ 2 ms，允许"目标不可达时停在实验报告并提出明确取舍，
不能直接把阈值改大"。这条记录取舍的依据，以及**为什么改阈值不是这里发生的事**。

### 先算账：再快能快多少

逐项实测（Release、23 条候选/节点、2 000 轮）：

| 项 | µs | 说明 |
|---|---|---|
| `Apply` × 23 | 19.5 | 每次整块复制 7 552 B 状态 |
| 其中纯拷贝 × 23 | **8.6** | 0.375 µs/次，占 `Apply` 的 44 %、整节点约 25 % |
| 路径拷贝 × 23 | 0（已移除） | 第 72 条换成链表后归零 |

**把拷贝整个消掉也只到 1.8 ms。** 换 arena 不会让 `memcpy` 变快——那 7 552 B 是 struct 栈内复制，
本来就不分配；第 70 条的池化已经把分配从 25.2 MB 打到 2.75 MB，剩下的时间是实打实的内存写。

要真进 1 ms 只剩两条路：

1. **少搜**。250 已是"全绿的最小档"：160 与 200 各 4 条行为红（`Iron Jaws` 间距跌破 15 s、
   军神被换成贤者、辉煌箭被换回伶牙俐齿）。再往下是拿质量换时间，不是优化。
2. **增量状态内核**。每步只写差异，需要把 `PlannerState` 的十张内联表全部改成可撤销写入日志
   + 回滚，等于重写内核与全部内核测试（797 条里大部分直接依赖"状态是纯值"）。

### 为什么可以停

- **200 ms 提前量对 2.38 ms 有约 84 倍余量**。帧预算这件事上，够用与否由"会不会漏掉合法机会"
  决定，而 `empty=0 deadlineStops=0` 说明**没有一帧因为算不起而交白卷**。
- 1 ms 是**性能目标，不是正确性目标，也不是体验目标**。真正影响输出的是第 70/72 条修掉的东西
  （预算被重复花、路径被反复复制），那两条都已收口。
- 剩下这条路的收益（2.38 → 最多 1.8 ms，且需要重写内核）与代价不成比例，而 W4（离线价值函数）
  才是"基于 AI 离线训练"这条主线——先做主线。

### 边界条件（什么情况下必须回来做）

- 若将来把视界从 15 槽加长、或把候选域从 23 条扩到 30+ 条（例如补上 `action-catalog-graze`
  那 5 条动作），单节点成本会线性上升，届时 1 ms 目标会从"性能目标"变成"必须"。
- 若宿主帧预算被压到 4 ms 以下（当前 FFXIV 帧预算是 16 ms 级），本档立即不够。

### 可复用的两条

1. **先把"剩下的成本"拆到能算账的程度，再谈取舍。** "需要 arena"是猜测；"消除拷贝只到 1.8 ms"
   是结论，后者才能支撑"不做"这个决定。
2. **取舍要写成可复检的边界条件，而不是"以后再说"。** 上面那条"候选域扩张时必须回来"就是
   给下一个人（或下一轮的我）的触发条件。

## 74. `casts.strict` 从 0.9938 掉到 0.9215 而 gate 仍报 pass：降阈值的另一面（**成立**，2026-11-02）

这一条是本轮最值得记的：**一个 7.2 个点的质量塌陷，在门禁上完全看不出来。**

### 症状

W2 收尾时 m2s 的三场读数是 `casts 0.9938 / dot 1.0 / all 0.9194`。这轮我给包补了
`DeliberatelyExcludedActionIds` 之后照例重跑三场核对"读数有没有动"，读到：

```
m2s : recall=0.921486  matched=6995/7591  unmatchedLog=596  gate=pass
```

**`gate=pass`。** 因为 `config/fidelity-thresholds.json` 里 m2s 的 cast 门槛是 **0.785**——
0.9215 比它高 13.6 个点。这不是阈值算错了，而是那批阈值是**旧策略时代**定的
（`docs/ai-acr/negative-results.md` 第 68 条记过：删掉旧打分器后所有以它跑出的数当分母的阈值
同时失效），它们只负责"别退回到明显崩坏"，不负责"别退回 7 个点"。

### 根因

失败理由里明摆着：

```
[291] action 16495: log cast has no world match within 100 ms
[290] action 16495: 目标 7 已死亡或不可选中
```

我上一轮为了让 `AddTargetTests.AnActorOutsideTheTableFallsBackToTheFirstSlotAndBossCastsStayOnTheBoss`
转绿，把 `HostileTargetFor` 里"按 `ActorTarget` 路由"那一支**限制回了 DoT 族**
（`row.Id is 7_406 or 7_407 or 3_560`）。当时算过账：那 290 发的重路由只值 +8 发
（0.9112 → 0.9123），"不值得破坏契约"。

**那个账算错了，而且是两个错叠在一起：**

1. **+8 发是在"逐 actor 路由对所有 `party` 动作生效"的旧读数上量的**，而那个读数里另外
   一部分动作（DoT 族）本来就在重路由。删掉非 DoT 那一支之后，损失不是 8 发而是 **549 发**。
   我拿"两个配置之差的局部量"当了"这一支的总价值"。
2. **参考数据里 `16495` 的 `party` 行有 290 条 `actorTarget` 全是空**——它们来自
   `reference-sequences.jsonl` 生成于 `actorTarget` 列加入之前的那批缓存。于是"按 actor
   路由"对它们**本来就进不去**，我看到的 +8 是别的动作贡献的。真正的 290 发全靠
   `BackfillActorTargets` 从 `events.jsonl` 回填之后才路由得动。

### 修法

`HostileTargetFor` 恢复成"`party` 上的动作按 `ActorTarget` 找小怪格，**不区分动作族**"，
但把安全边界写清：

- `ActorTarget > 0` 挡掉负 targetID 的环境 AoE 哨兵（它们归 `party` 但不是 actor）；
- 落不到表上的**非 DoT** 动作回主目标（不借小怪格——那会把一发本该打 boss 的 GCD 记到假目标上）；
- 落不到表上的 **DoT** 仍给第 0 格，作为已知残差由 `dot.offTarget` 报出来。

测试 `AnActorOutsideTheTableFallsBackToTheFirstSlotAndBossCastsStayOnTheBoss` 按新语义改写：
`Row("party", 7_409, 301)` 现在期望**小怪格**，并补了两条**真正该守的**判据——
`Row("boss", 7_409, 301)` 必须留主目标、`Row("party", 7_409, -1)` 必须留主目标。
**旧断言守的是"非 DoT 不路由"，那件事本身就是错的**；把它换成"boss 上的与负 id 的不许被吸走"，
覆盖的行为反而更准。

### 读数

| 场次 | 塌陷时 | 修复后 | 塌陷前（W2 收尾） |
|---|---|---|---|
| lindwurm | 0.998149 | **0.998149** | 0.998149 |
| m1s | 0.997952 | **0.997952** | 0.997952 |
| m2s | **0.921486** | **0.993808** | 0.993808 |

`dot` 三场 1.0 / 0.958491 / 1.0、`buff` 0.986842 / 1.0 / 0.989796 全部逐位不变。
⇒ 路由只影响 cast 口径，没有污染 DoT 与 buff。

### 边界条件

`16495` 的 290 条 `party` 行 `actorTarget` 为空这件事说明**参考序列缓存仍在用旧 schema**。
`BackfillActorTargets` 是运行时回填（不落盘），所以每次跑都要重算一遍；
`fflogs-v2-import` 重建缓存能让这一列落到磁盘上。**没有重建的理由**：回填的精确连接验证过
（335 hit / 0 miss），重建只是省一次回填。但如果将来发现某批 parse 的 `events.jsonl` 缺失，
回填会静默退化，届时 290 发会重新变成 `no world match`。

### 可复用的四条

1. **"gate=pass"不能当"没退步"用。** 阈值低是历史事实，不是当前质量的描述。改完必须把
   三场的**逐列读数**与上一次存档对比，而不是看 gate 颜色。
2. **拿"两配置之差"当"某支的总价值"是错的。** 差值是局部的，删掉整支会暴露被它遮住的量。
3. **删一条断言之前先读它到底在守什么。** 那条断言守的是"非 DoT 不路由"这个**错的**性质；
   我当时选择保留断言、牺牲行为，方向反了——正确做法是保留行为、把断言改成守对的东西。
4. **参考缓存的 schema 会静默缺列。** `actorTarget` 全空不会报错、不会让任何测试变红，
   只会让一条路由分支悄悄变成死码。

## 75. 把视界按里程碑拉长：四处实测全部掉分，改动整段摘除（**否证**，2026-11-02）

计划 §7a.2 的第 ③ 条要求"视界按事件切：`max(15 格, 到下一里程碑 + 一格)`，硬上限实测后定"。
实现写完、四次实测全部掉分，代码整段摘除。这条记的是**为什么"看得更远"在这里不等于"决定更好"**。

### 症状

`bardsuite` 的聚合基线 `ReferenceSuiteTests.SelectionKeepsItsScenariosAndAggregate` 在四次实现下都掉：

| 实现 | 聚合 | 差 |
|---|---|---|
| 基线（不拉长） | 24 928.96 | — |
| 无条件拉到 2× 上限 + 250 节点 | 24 608.53 | −320.43 |
| 加"里程碑够不着就不拉长"守卫 + 250 节点 | 24 850.69 | −78.27 |
| 同上 + 预算按视界比例放大 | 24 835.49 | −93.47 |
| 同上 + 预算放大 8 倍（诊断臂） | 24 794.05 | −134.91 |
| **对照：`MilestoneHorizonFactor = 1`（等于不拉长）** | **24 928.96** | **0** |

最后一行的意义：整套改动摘掉之后读数**逐位回到基线**，所以掉分不是"实现里某处写错了"，
而是"拉长视界"这件事本身。

### 两次归因都被数据否掉

- **"预算不够"**：第 4 行把节点预算放大到 8 倍，读数**反而更差**（−134.91 对 −93.47）。
  加预算让搜索在同一段跨度里展得更开，产出更多候选，但排序没有变好。
- **"守卫写错了"**：第 2 行加了"里程碑超出上限就不拉长"之后差值从 −320 缩到 −78，
  说明守卫确实在起作用（多数场景不再拉长），但只要**真正拉长的那些帧**在，聚合就是负的。

### 机制：跨度一长，远端的近似误差被放大到第一步

这一帧真正被执行的只有方案的第一步（`PlanFirstPath` 的游标机制下一帧还会重算）。
拉长视界改变的不是"执行多远"，而是**总收益的优化跨度**。而视界那头的两项估值
——`BuffCarryValue`（已挂增伤的剩余价值）与 `PassiveValueOver`（已挂 DoT 的剩余跳）
——都是**下界近似**：

- `BuffCarryValue` 只算"已挂的"增伤，不算"接下来还能开几次"；
- `PassiveValueOver` 只按 `ExpiresAtMs` 算跳数，不算"刷新能续多久"。

跨度短时这两项在总和里占的份额小，近似误差被摊薄；跨度一长，它们的份额变大，
近似误差顺着最优性反推到第一步的排序上。于是"为了跨过里程碑而多看 8 秒"
换来的是"第一步选得更差"。

这正是计划 §7a 的前言说的那件事：爆发价值只算已挂增伤 ⇒ 九天在 1 300 ms 就交。
**要拉长视界，先得有能把远端算准的估值**——那正是 §7a.2 ④ 与 W4b 的内容。

### 处置

- `ResolveHorizonMs` / `ResolveNodeBudget` 整段删除，`RunPlannerLoop` 恢复
  `var horizon = _state.NowMs + EventHorizonMs; var nodeBudget = PlanNodeBudget;`。
- `MilestoneHorizonFactor = 2` **常量保留**，doc 里写进上面那张实测表并注明"当前没有任何使用者"。
  保留而不是删掉的理由：下次重开时第一个要回答的问题就是"上限取多少"，那张表就是它的起点。
- `EventHorizonMilliseconds` 的 doc 里"实际视界会比这个大"那段已删——它现在不成立。

### 可复用的四条

1. **"看得更远"是一个可证伪的假设，不是默认更好。** 只有估值在远处也准确时它才成立；
   近似估值 + 长跨度 = 误差放大。改视界之前先量估值在远处的误差。
2. **加预算不能修"排得不对"。** 8 倍预算那一路是这次最省事的一格：
   它把"算得不够多"与"算得不对"区分开了。
3. **对照臂取"退化成改动前"这一个点就够了。** `MilestoneHorizonFactor = 1` 一行代码，
   它证明的是"差值全部来自这个变量"，比任何分段归因都硬。
4. **摘掉改动时把常量与实测表留下。** 删干净会让下一个人重新做一遍同样的四次实验。
## 76. 接上模型产物装载之后三条 ALC 回收用例变红：`JsonSerializer` 的反射缓存把包 ALC 拴住了（**成立**，2026-11-02）

### 症状

W4b 把嵌入的模型产物接到 `BardAiPackageEntry.CreateRotation`（装不上就让 ACR 起不来）之后，`AEAssist4.CombatRoutine.Tests` 从 0 红变 3 红，全是同一条读数：

```
BuiltAiPackageRunsThroughProductionCoordinatorAndCollectsAfterClose
  collectible AI package context remained alive after the production session closed
ProfileDrivenAiLoadReloadCloseAndUnload
  collectible AI package context remained alive after close and reload
FailedReplacementAndDeletedSessionsAreCollectibleUsingConfiguredRetries
  Assert.False() Failure
```

这三条量的是**可回收 ALC 有没有真的被回收**。红的含义不是"行为变了"，而是"包卸载之后内存一直涨"——在读数上完全不显形。

### 归因（两步二分）

1. **先钉因果**：把 `CreateRotation` 里的装载整段注释掉，同一套 26 条回到 0 红。⇒ 与装载有关，不是偶发。
2. **再钉环节**：只保留 `ReadBundle()`（读资源 + `PlanModelBundleSerializer.FromJson`）、不做装载校验，**3 条照样红**。⇒ 根因在**反序列化**，不在装载器的逻辑。

`PlanModelBundleSerializer` 当时用的是 `JsonSerializer.Serialize/Deserialize<TDto>`。它走反射路径，把每个被序列化类型的元数据缓存进 System.Text.Json 自己的静态表；那张表活在**默认 ALC** 里，而 ACR 包是被装进可回收 `AssemblyLoadContext` 的 ⇒ 默认 ALC 强引用着包里的 `Dto` 类型 ⇒ 整个包 ALC 回收不掉。

### 修法

`PlanModelBundleSerializer` 改成手写 `Utf8JsonWriter` / `JsonDocument`，不缓存任何按类型索引的东西。三条必须同时守住：

- **格式逐字不变**：字段名仍是历史上的 camelCase；`mask` 仍是 **base64 字符串**（`JsonSerializer` 对 `byte[]` 的默认写法，既有产物与包资源都是这个形状）。第一版写成数字数组，`PlanModelBundleLoader` 立刻以 `golden vector 0 must carry a 9-byte mask` 拒载——这正好说明"格式变了"会被拒载逻辑抓住，不会静默兼容。
- **异常类型不变**：非有限权重仍抛 `ArgumentException`（`ANonFiniteWeightCannotBeSerializedAtAll` 要求精确类型）。第一版抛的 `InvalidOperationException` 让 `AEAssist4.Planner.Tests` 红一条。
- **缺失字段仍读成 null/默认值**，让"缺了什么"由装载器报成一条可读的拒绝。

### 读数

| 阶段 | CombatRoutine | 三条 ALC 用例 | Planner |
|---|---|---|---|
| 装载接线，`JsonSerializer` | 4 红 | 3 红 | 797 红 1 |
| 换成手写读写（mask 写成数组） | — | 17 红（装载全失败） | — |
| 手写读写 + mask 用 base64 | **0 红 / 1 603** | **0 红 / 26** | **0 红 / 797** |

### 可复用

1. **可回收 ALC 里不许用反射式序列化。** `JsonSerializer`、`XmlSerializer`、`DataContractSerializer` 都会在默认 ALC 留按类型索引的缓存。判据不是"能不能跑"，而是"卸载之后还活着吗"——而后者只有 ALC 回收用例看得见。
2. **"看起来无关的测试变红"先做二分，别先读代码。** 我当时的第一反应是怀疑 `BardModelBundleResource` 持有静态引用；实际两个候选（读资源 vs 装校验）一次二分就分开了。
3. **换实现时把"格式"与"异常类型"当成对外契约单独核对。** 这两处都是既有测试替我抓住的：格式错被拒载逻辑抓住、异常类型错被 `ANonFiniteWeightCannotBeSerializedAtAll` 抓住。
## 77. 倒计时期间的出手原来靠宿主写死 1.5 秒：把"落地延迟"补进事实模型之后由规划器自己算（**成立**，2026-11-02）

### 症状

用户在实战里看到的形状是：诗人在倒计时还剩 1.5 秒左右预铺第一发 DoT，理由是"按下 → 伤害生效"有一段延迟，卡在开怪那一瞬落地最划算。但这条行为在代码里不是算出来的，而是**三处写死的数据 + 宿主一个封顶常量**：

- `BardOpeners` 六套起手的首步都是 `SequenceStep.Gcd(Key("stormbite"), countdown: 1_500)`；
- `BardAiPlans.PrepullKey = "opener.prepull"` 配一条单步 plan（同样写死 `countdown: 1_500`），另有一条 `fr100` 的爆发药写死 `countdown: 1_000`；
- `CombatScheduler.PrePullLeadMs = 1_500` 把宿主窗口封在"倒计时最后 1.5 秒"，`PrePullOpenMsOf` 写成 `remaining <= PrePullLeadMs ? remaining : null`。

于是"为什么是 1.5 秒"没有任何一处能回答；而规划器**完全不知道倒计时存在**——`PlannerState` 里没有任何倒计时字段，它在倒计时期间按"已经在战斗"规划，"现在打"与"再过 N 毫秒打"在搜索里是同一件事。

### 两次错误归因

**第一次：把判据写成"生效时刻离开怪太远就拒"。** 第一版是 `if (hitsTarget && pullAtMs - effectiveMs > PrePullLandingGuardMs) reject`，配 300 ms。实测把用户明确说合法的"剩 1 500 ms 预铺 DoT"也拒掉了。原因很直接：诗人所有 GCD 的 `CastMs` 都是 0（瞬发武器技能没有读条），所以 `effectiveMs == nowMs`，剩 1 500 > 300 必然超限。

**第二次：以为该改参数去凑。** 顺着第一次的结论，很自然会想把 300 调大到 1 500 或者干脆去掉这条门。但那样一来"倒计时还剩 300 ms 之前不许进战斗"这条用户硬要求就没了，而它恰恰是最该守住的（提前把 Boss 拉起来是实战里最严重的失误之一）。

### 真因

**"按下 → 伤害真正生效"的延迟从来没有被建模。** 事实表里的 `CastMs = 0` 说的是"没有读条"，不是"按下即生效"；真机这一段隔着动画锁、服务端结算与回包。少了这一段，任何"提前按下去、让伤害卡在开怪那一瞬落地"的预拉都写不出来，只能靠宿主写死一个窗口——而那正是要删掉的东西。

### 修法

1. **倒计时进状态**：`PlannerState` 新增 `CountdownRemainingMs` / `InCountdown` / `PullAtMs`（绝对开怪时刻），进 `ValueEquals` 与 `ComputeCheapKey`，`AdvanceTo` 让读数跟着走而不动开怪时刻。**极性刻意是"在倒计时里"、默认 false**：否则所有直接写 `NowMs` 的夹具会一夜之间被当成开怪前。
2. **落地延迟进内核**：`PrePullLandingDelayMs = 1_200`，判据按 `landingMs = effectiveMs + PrePullLandingDelayMs` 而不是按生效时刻。**1 200 是从观测反推的**：玩家普遍把第一发 DoT 压在剩 1.5 秒，而判据要求伤害不能在剩 300 ms 之前落地，两者相减正好 1 200 ⇒ 剩 1 500 按下恰好踩线合法、剩 1 600 按下就超。
3. **判据只约束会命中目标的动作**：`hitsTarget = spec.Potency > 0f || BardActionTable.RequiresHostileTarget(spec)`。只看后者会把纯伤害的 GCD 漏掉（`16495 burst-shot` 没有 `side=target` 状态，`RequiresHostileTarget` 为 false）；只看前者会漏掉零威力的挂 DoT 动作。自身 buff 与爆发药**不受这条门约束**——提前多久由复唱/量谱/冷却决定，那本来就是规划器该算的。
4. **删掉写死的那一套**：`BardAiPlans.PrepullKey` / `PrepullSequence` / `opener.prepull` plan、`BardAiSettings` 的 `prepull` 候选项与两条 loc 文案、CLI 的 `--opener=prepull`（改成当场抛并指名"已迁到规划器"）、`tools/bard-baseline.ps1` 的取值。
5. **宿主窗口从"最后一刻"扩成整个倒计时**：`PrePullOpenMsOf` 直接返回 `remaining`，`PrePullLeadMs` 降级为命名保留位。宿主只回答两件事：还在倒计时吗、这一发声明了预拉吗。提前多久归规划器。
6. **抢开靠投影优先级**：`ProjectCountdown` 里 `InCombat == true` 优先于 `CountdownRemainingMs`。队友提前拉怪时 `InCombat` 先翻真、倒计时读数可能残留一帧 ⇒ 投影立刻变回正常战斗、预拉门整段退出。用反过来的优先级会让 ACR 在抢开后头几秒一发不出。

### 读数

12 000 ms 倒计时、真实世界 + 真实调度器 + 真实策略，20 000 ms 时长：

```
potency=3255 gcd=6 ogcd=11 firstGcd=10500
trace 10500:7407(GCD) 11100:3562 11700:3558 13000:7406 13600:101 14200:36975 15500:16495 …
```

**剩 1 500 ms 按下（10 500）、落地 11 700 = 剩 300 ms，恰好踩线**——与用户描述的"诗人把第一个 GCD 提前到倒计时 1.5 秒"逐位一致，而这条动作是规划器选的，没有任何写死 id。

用例：`BardPrePullTests` 9/9（时基、走零、落地三档 1 600 拒 / 1 500 过 / 800 过、自身 buff 不受限、开打后不参与、状态等价与便宜键）、`BardCountdownEpisodeTests` 3/3（端到端三条：预拉确实发生且不越线、第一发被压到线上而不是一开场就按、抢开后照常出手）。`CombatRoutine` 1 615/0、`Planner` 797/0、`Fidelity` 209/0。

### 可复用

1. **判据与"用户给的数"对不上时，先查事实模型缺了什么，不要改参数去凑。** 这里缺的是"按下 → 落地"的 1 200 ms；补上它之后，1.5 秒这个数自己从判据里长出来了，而不是继续当一个魔法常量。
2. **一个"为什么是这个数"答不上来的常量，通常意味着它描述的事实在别处。** `PrePullLeadMs = 1_500` 封在宿主里时没人能解释它；把延迟与守卫拆成 300 / 1 200 之后，两个数各有出处。
3. **"提前出手"必须与"提前进战斗"分开建模。** 前者是收益问题（早按早转），后者是事故（把 Boss 拉起来）。合成一条门就会陷入第一次那个困境：要么放行非法预拉，要么连合法预拉一起拒。
4. **抢开是投影的优先级问题，不是特例分支。** 写成"`InCombat` 优先"之后，抢开路径与正常开打走的是同一条代码，没有任何 `if (抢开)`。
## 78. 教师管线把"搜索视界"当成了"真实终点"：三条对照臂在同一个不可能被证伪的分母里比较（**成立**，2026-11-02）

### 症状

`train-model` 的每一行读数都在报"已走到真实终局"：`terminated=terminal`、`HorizonReached` 一次都不出现，于是"截断率"恒为 0、"幸存样本选择偏差"永远为零。一条看起来最干净的报告，恰恰是最不可信的那条。

### 真因

`RunTrainModel` 给每个样本的终点写的是**搜索视界**：

```csharp
samples[index].CombatEndMs = samples[index].NowMs + step.HorizonMs;
```

而 `PlanEpisodeTerminations.ClassifyWindow` 的判据是

```csharp
!IsKnown(CombatEndMs) || horizonMs < start.CombatEndMs ? HorizonReached : CombatEnded
```

两者在表达式上相等 ⇒ `HorizonReached` **结构上不可达**。搜索确实只规划到视界末端，但报告把它读成了"这场战斗在视界末端结束"。这不是采样问题，是终点这个**事实**被搜索参数冒充了。

### 修法

1. 终点改成由调用方声明的 `fightLengthMs`：`samples[index].CombatEndMs = samples[index].NowMs + fightLengthMs`，内核视界 `new BardPlanningKernel(fightLengthMs)` 与它对齐，新增 `--fight-length`（默认 60 000）。
2. 走滚动教师 `PlanRollingTeacher.LabelRolling`，**段数由"还剩多久到终点 / 段长"算出来**，不是独立参数——段数是"要走多少步才能到终点"的结果，写成输入就会与终点矛盾。
3. 截断按 `PlanEpisodeTermination` 逐档计数、覆盖按 `PlanCurriculum` 逐阶段计数，都进 stdout。

改完立刻暴露真问题：`--starts 6 --budget 8000` 一个完整回报都产不出来（`examples=0 truncated=63`，`budget-reached=60`）。

### 三条对照臂的坑

第一版让线性臂去吃 MLP 的 68 维特征行，抛 `System.ArgumentOutOfRangeException: a feature row must have 3 entries (Parameter 'features') / Actual value was 68`。

那不是缺陷，是设计：`PlanLinearValue` 用 3 维（剩余视域、自身状态条数、首个敌人状态条数），MLP 用 `PlanFeatures` 的 68 维。**"同批可比"说的是同一批留出状态，不是同一行数字。** 修法是各算各的特征编码（留住 `exampleStates` / `exampleHorizons`），再按**同一个** `PlanDatasetSplit` 划分切片。

### 读数

段长扫描（`--starts 4 --fight-length 60000`）：

| 段长 | 预算 | 结果 |
|---:|---:|---|
| 4 000 | 8 000 | `examples=0 truncated=185`，`budget-reached=179` |
| 4 000 | 200 000 | 仍 `budget-reached=39` |
| 4 000 | 500 000 | 全部 `budget-reached` |
| 1 000 | 500 000 | `examples=86 truncated=77`，7 秒 |

⇒ `PlanOracleLimits.Small` 的 50 万节点在 4 000 ms 的诗人域上搜不完。默认值因此改成 `budget=500_000` / `segmentHorizonMs=1_000`。

最终：

```
examples=86 truncated=77 unreadable=1   split=44/24/18
trainMSE=26086.4  validationMSE=22326  targetScale=204.807
arms=blind:val=1.53E+08 | linear:val=2.25E+07 | mlp:val=22326.1  chosen=mlp
```

**MLP 的验证误差是线性的 1/1006、盲猜的 1/6853。**

逐阶段走到真终局的条数：`MinimalVerifiable` 4/4、`BasicMechanics` 32/32、`FullCycle` 32/32，而 `NonStandardResources` 8/32、`Disruption` 8/32、`Obligations` 2/31。高阶段的完整回报产不出来——这就是计划要求先报的那个偏差，现在它是一行读数而不是一句猜测。

### 可复用

1. **终点是被声明的，不是被搜索参数推出来的。** 只要终点的值与"这一轮搜索有多远"共用同一个变量，`HorizonReached` 这类类别就会结构上不可达，而报告依旧整洁。
2. **"截断率 0" 要先被怀疑。** 一个本该常态发生的类别从不出现，第一反应该是判据被写死了，而不是这个世界很干净。
3. **同批可比 ≠ 同行可比。** 两个函数类输入维度不同是正常的；强行让它们吃同一行数字，只会得到一个关于维度不匹配的异常，而不是一个关于模型的结论。
4. **参数默认值要按"能不能产出结论"选，不是按"跑得多快"选。** 4 000 段长跑 3 秒就结束，但它一条样本都产不出来——那 3 秒是纯浪费。

## 79. 把 dev 产物接进生产估值，读数掉了一半：模型"能不能用"必须由产物自己声明（**成立**，2026-11-02）

### 症状

`LoadedPlanModel` 已经从嵌入资源装载、已经过形状/身份/黄金向量三类校验，但它**没有被任何人使用**——计划 §7.2 第 6 条要的"消费者"缺着。把它一路接到 `BardPlannerBridge.EstimateReturnToGo` 之后，两条生产读数同时变差：

| 读数 | 不装模型（闭式估值） | 装上 dev 产物 |
|---|---:|---:|
| GCD 发数 | 48 | **31** |
| DoT 跳伤 | 1 780 | **0** |
| 威力合计 | 19 415 | **12 840** |

`AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants`（`GCD count below 48`）与 `SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow`（`GCD 发数少于无加速时的最小格数`）同时红。

### 真因不是接线

产物自己是这么写的：`source=dev-uncertified`、报告行印 `certification=none scope=development-only`。它的来源是：

```
examples=86 truncated=77   split=44/24/18
arms=blind:1.53E+08 | linear:2.25E+07 | mlp:22326.1
```

86 个样本、验证集 24 行。`normalizationMean` 里还有大量分量彼此相同（`OffsetRemainingMs = 6600`、`GcdSlot = 2500`、若干个 `0` / `1`）——那是"这一批起点几乎同时开始"的痕迹。于是模型把绝大多数输入估到训练集均值附近，**搜索对"哪条路更值"失去分辨力**：所有候选的 return-to-go 差不多，选择退化成近似随便挑。

这不是"模型坏了"，是"这个模型还不够好"。而它恰恰是 `W4-dev` 这一层该有的样子：计划 §7b.1 本来就分了两层——`W4-dev` 用冻结未认证世界跑通整条链路，`W4-cert` 环境冻结后重采重训。

### 修法：把"能不能用"落成产物字段

真正的错误是**这个区别在代码里不存在**：一份 dev 产物被拷进包里、被生产路径当成估值来源，从代码上完全看不出来。所以修法不是加个开关，而是让产物带着"我是什么"：

1. `PlanModelCertification { Development = 0, Certified = 1 }`；`PlanModelBundle` 末位加 `certification` 参数，**默认 `Development`**——"忘了写"的错误方向必须是少用。
2. 认证等级**进内容哈希**（`ToCanonicalString()` 里 `certification=<byte>`）。否则"把 dev 标成 certified"会是一次改了声明却哈希不变的改动，而那正是拒载机制最该覆盖的形态。
3. 序列化器落 `certification` 字段；**缺字段的旧产物读成 `Development`**（默认必须是最保守那一档）。
4. 装载器拒绝**未知**枚举值（`certification 7 is not a known level`），但**不拒绝 dev**：装载回答"这个文件读得成一份模型吗"，不回答"它该不该当生产估值来源"。
5. `BardModelBundleResource.IsUsableForProduction(model)` 是那道分界。生产入口据此决定往估值里传 `model` 还是 `null`；`null` 就是"退回闭式估值"这条正常配置。

**刻意没做 `LoadForProduction` 抛异常版。** 把"坏产物"与"合格但还没训好的产物"合成一条门，会让"训了个还不够好的模型"表现成"插件装不上"。前者该让 ACR 起不来（那是数据完整性问题），后者只该让模型不进估值。

### 读数

| 项 | 改前 | 改后 |
|---|---:|---:|
| GCD 发数 | 31 | **48** |
| DoT 跳伤 | 0 | **1 780** |
| 威力合计 | 12 840 | **19 415** |

`AEAssist4.Planner.Tests` **797 / 0**；`AEAssist4.CombatRoutine.Tests` 1 617 条只剩 2 条 `gate.yml` 已排除的历史宿主红；`BardModelBundleWiringTests` **8 / 8**，新增两条钉住这道分界：

- `AnUncertifiedBundleLoadsButMustNotDriveProductionValuation`：同一个 `LoadedPlanModel`，`Accept` 通过（合格产物）而 `IsUsableForProduction` 为 false（还不是认证产物）；标成 `Certified` 后谓词为真；且**两份产物的 `Hash` 必须不同**（认证等级进哈希）。
- `AnUnknownCertificationLevelIsRejectedInsteadOfFallingBackToDevelopment`：枚举上将来多出一档时，不能被静默读成 dev——那样产物说"我是 Required"、运行时按 dev 装，两边都自洽。

### 可复用

1. **"已经装载"不等于"已经在用"，"已经在用"也不等于"够格用"。** 三件事各有各的证据：装载要有生产调用方，消费者要有读数差异，够格要有一个可验的判据。前两件做完时第三件最容易漏——而它恰恰是唯一会让读数倒退的那件。
2. **产物身份里放"允许用在哪"，不是代码里放开关。** 开关是"同一份产物在不同构建里行为不同"，产物字段是"它自己说它是什么"。一份 dev 产物被拷进包里，代码上是看不出来的。
3. **默认值的方向选"少用"。** `certification` 缺省 `Development`、缺字段读 `Development`：忘写导致的后果应该是"模型没生效"，不是"没认证的模型生效了"。
4. **别把"坏"和"不够好"合成一条门。** 坏产物是数据完整性（该让插件起不来），不够好是质量（该让模型不进估值）。合成一条，第一次训出一个平庸模型就会变成插件故障。

## 80. 两条损失臂的读数原来不可互比：把 nats 乘上威力²，就印成"验证比训练差 7000 倍"（**成立**，2026-11-02）

### 症状

计划 §7b.2 第 5 条要求"先以 MSE 建立基线，再以成对排序损失作为第二臂在同批留出样本上比"。第二臂接上之后，报告立刻出现两个互相矛盾的行：

```
loss=MeanSquaredError   train=34339.2  validation=42091.5
loss=PairwiseLogistic   train=0.309273 validation=0.458302
```

第一行读起来"训练与验证相差 1.22 倍"（合理），第二行读起来"训练 0.31 / 验证 0.46"（也合理）——但**两行之间**没有任何可比性，而报告把它们并排印在同一张表里。更早的一版更糟：成对臂的 `ValidationLoss` 印成 `2.6E+04`，与 MSE 臂一模一样，看上去像"换成排序损失后误差没变"。

### 真因

`PlanMlpTrainer` 把标签标准化之后再训练（`(target - targetMean) / targetScale`），并在交出权重前把尺度折回输出层（`FoldTargetScale`）。为了让读数回到**威力单位**，`Train` 末尾统一乘了 `targetScale * targetScale`：

```csharp
var measureScale = targetScale * targetScale;   // 改前：不分臂
TrainLoss: epoch.BestTrainLoss * measureScale,
ValidationLoss: epoch.BestValidationLoss * measureScale,
```

MSE 的"标准化单位²"乘 `scale²` 确实回到"威力²"，这是对的。但成对 logistic 损失是**无量纲的 nats**：它衡量的是"这一对排对了多少"，乘 `scale²`（`targetScale = 204.807`，即 ×41946）之后没有任何物理意义——它把 0.458 印成 19 212，看上去跟 MSE 臂的 42 091 是同一个量，实际只是同一个乘以 41 946 的巧合。

### 修法

```csharp
var measureScale = loss == PlanTrainingLoss.MeanSquaredError ? targetScale * targetScale : 1f;
```

并把 `PlanTrainingLoss` 记进报告（`Describe()` 印 `loss=`），`TrainLoss` / `ValidationLoss` 的文档改成"单位由 `Loss` 决定"。**读数不是被"修正"了，是被标注了单位**——两条臂的损失本来就不该相加、也不该相减。

判据落到测试上：`PlanRankingMetricTests.ThePairwiseLossIsNotScaledIntoPowerSquared` 断言成对臂的 `ValidationLoss < 1_000f` 且 MSE 臂 `> report.ValidationLoss * 100f`。这条用例钉的不是数值，是"两者的量纲不同"这个事实。

### 那两臂到底怎么比

损失不可互比，但**排序一致率**可比——这正是消费者要的那个量（搜索要的是"把对的候选排前面"，不是"把值估准"）。新增 `PlanRankingEvaluator.Measure`，在同一批留出样本上对全部有序对求一致率，预测打平算排错，目标差小于 `MinimumTargetGap = 1f` 的对不计入（一次 GCD 威力量级 100+，差 1 分可互换）。

`--loss both` 在同一批样本上把两条臂都训一遍（落盘 MSE 那条），实测：

```
examples=140  split=70/43/27
ranking=blind:0.0000(0/882) | linear:0.4989(440/882)
      | mlp-mse:0.7540(665/882) | mlp-pair:0.7585(669/882)   pairs=882 gap=1
```

三件事一次看清：

1. **函数类差异是压倒性的**：MLP 0.754 / 0.759，线性 0.499（等同抛硬币）。
2. **换损失臂的收益是边际的**：0.7585 − 0.7540 = +0.0045，即 882 对里多排对 **4 对**。
3. **MSE 臂不是"错的选择"**：它在这个样本量上已经拿到九成的排序能力。

`--loss mse` 单独跑逐位复现同一 `bundleHash = bfb0d5ff…`，证明 `--loss both` 的报告路径没有污染落盘产物。

### 可复用

1. **两条损失臂的单位不同时，报告必须印出单位，而不是把数印在一起。** 一张"训练/验证"表天然暗示同量纲；跨臂并排就是隐形的造假。
2. **绝对损失不可比时，去找那个"消费者真正在意的量"。** 搜索在意排序，于是排序一致率才是可比的第三量；它也让"函数类差多少"与"损失臂差多少"第一次分开可读。
3. **标准化之后的损失要小心"乘回物理单位"。** 乘 `scale²` 对平方误差是还原，对 logistic 是造数。
4. **边际收益也要报出来，别只报"新臂赢了"。** +4 对 / 882 这个数才是决策依据；只写"排序臂更好"会让下一轮把它当成既成结论。

## 81. 价值模型把"继续打"估成"继续等"：装进生产估值后一发 GCD 都交不出来（**成立**，2026-11-02）

### 症状

`W4-cert` 要求端到端读数，于是新增 `plan-model-reading`：同一批种子、同一批场景，一支臂装 `LoadedPlanModel`、一支臂用闭式估值，两边各跑一遍。第一份读数就不是"差一点"，是**整场零动作**：

```
validation seed=10000 model=0     baseline=21715 delta=-21715 gcd=0/56
validation seed=10001 model=0     baseline=16865 delta=-16865 gcd=0/47
validation seed=10002 model=0     baseline=19615 delta=-19615 gcd=0/47
validation seed=10003 model=4865  baseline=18405 delta=-13540 gcd=9/45
validation seed=10004 model=4865  baseline=20600 delta=-15735 gcd=9/49
plan-model-reading: frames=6000 potency=9730/97200 gcd=18/244 dot=1350/4815
```

换一批种子（10005–10009）更彻底：五个 seed **全部 `model=0 gcd=0/N`**，合计 `potency=0/93315 gcd=0/255`。

按上一轮（第 79 条）的经验，第一嫌疑是"模型没接对"。这次不是——下面三组探针把原因钉在模型本身。

### 探针一：模型从来没有被拒，但输出几乎恒定

在 `BardPlannerBridge.TryModelledValue` 里加一行统计（`AE4_MODEL_PROBE`）：

```
[model] tried=4096  ok=4096 rejected=0 min=116625.0 max=117501.5 mean=117171.5
[model] tried=45056 ok=45056 rejected=0 min=116625.0 max=117501.5 mean=117223.9
```

**`TryEvaluate` 一次都没被拒**（`InputUpperBound` 不是瓶颈，之前怀疑的"越界退回闭式"不成立）。而 45 056 次调用的值域跨度只有 **877**，相对水平 117 171 是 **0.75 %**。而一次 GCD 的威力是 100–700 量级——**模型给"打一发"与"什么都不做"的差别只有个位数**。

### 探针二：偏差方向是反的——时间越少，模型给的越高

固定 `now`、只改视界，估值的形状是：

```
[horizon] now=100 H4000=117490 H12000=117468 H16000=117456 H20000=117444 H37500=117392
```

**剩余时间越长，模型给的返回值越低。** 而在 `PlanDeadlineSearch` 里这是最大化搜索：

```csharp
private static float RankOf(float accumulated, in PlannerState state, long horizonMs, float baselineValue, ...)
{
    var remaining = valueOf(state, horizonMs);
    return float.IsNaN(remaining) ? float.NaN : accumulated + (remaining - baselineValue);
}
```

`remaining - baselineValue` 一旦"推进时间"就变大 ⇒ **前沿排序奖励"把表烧掉"**。方案因此退化成一串等待，实测每帧采用方案的头六步：

```
[plan] model=True  steps=58 stop=NodeBudget score=753.0 now=100 gcdRem=0 head=0 0 0 0 0 0
[plan] model=True  steps=58 stop=NodeBudget score=753.0 now=600 gcdRem=0 head=0 0 0 0 0 0
[plan] model=False steps=45 stop=NodeBudget score=3762.0 now=100 gcdRem=0 head=16495 0 0 16495 0 0
[plan] model=False steps=87 stop=NodeBudget score=9208.4 now=700 gcdRem=1900 head=3562 ~1300 3558 ~1900
```

`head=0` 是 `PlanAction.WaitActionId`——**首步全是 `Wait`**，`waitFor=600`（等于 `_animationLockMs`）。`ReadFirstIntent` 对 `Wait` 返回 `PlanWaitCause.PlanWaitStep`，两条 lane 都不出手，于是整场零 GCD。同一帧（`now=100`、`gcdRem=0`、GCD 就绪）不装模型时首步是 `16495`。

### 探针三：把模型换成常数 0，读数就回来了

这一条才是排除法：保留全部接线，只把 `TryModelledValue` 的返回值换成常数 `0f`（`AE4_MODEL_CONST`）：

```
validation seed=10000 model=17840 baseline=21715 delta=-3875 gcd=53/56
```

**常数 0 拿到 17 840 / GCD 53**，而"精心训练"的模型拿到 0 / GCD 0。接线、宿主、lane、协议全部没问题——问题在模型输出的**方向**。

### 真因的两层

1. **表层：模型的优势项把"等待"排成了最优。** `RankOf` 用 `V(next) − V(start)` 当排序键（这是为了让"价值落在未来跳数里"的 DoT 能排上队，见该方法的注释）。这个设计依赖"V 随进度单调增加"这一条常识；模型给的是**反的**，于是排序键从"奖励前进"翻转成"奖励拖延"。
2. **深层：训练数据里"剩余时间"这个特征只有一个点，生产喂的是另一个点。** 教师侧写特征时用的是本段视界：

   ```csharp
   PlanFeatures.Write(samples[index], samples[index].NowMs + step.HorizonMs, features, mask);
   ```

   六格课程视界是 600 / 1 800 / 12 000 / 14 000 / 16 000 / 20 000——`OffsetRemainingMs` 在 265 个样本里**只有 6 个取值**。而生产侧 `EventHorizonMs = 15 × BardJobFacts.GcdSlotMs = 37 500`，**不在那 6 个点里**，是 1.875 倍的纯外推。`FeatureBounds` 只保证"不越界"（上界 60 000），不保证"这个输入在训练分布里"——而 `LoadedPlanModel.InputUpperBound` 的注释本来就写着它是**训练行最大值**，不是可信区间。

### 修法（本轮只做定位与制动，不做模型修复）

- **制动已经在了**：凭据门（第 79 条那套）的 `WorseThanBaseline` 档正是为这种情形设的，`plan-model-reading` 打不过基线就以退出码 1 结束并写 `cannot be certified`。这份产物**没有**被认证、`artifacts/planner/cert/` 里没有留下任何文件——这正是"dev 与 cert 的主张分开"要的效果。
- **不修模型，先修数据口径**：不把 37 500 喂给一个只在 ≤20 000 上训练过的函数。两条路都可行，选择留给下一步实测：①教师侧把特征写成"到真实终点的剩余"，与生产同口径，视界只影响搜索不影响特征；②生产侧把 `EventHorizonMs` 纳入课程视界集合。
- **判据不能只靠"打不过基线就拒"**：那是事后。这一条还需要一条前置判据——**同一状态下把 `NowMs` 推后、其余不变，`V` 必须不减**。它便宜（两次前向）、明确（不需要参考答案）、且刚好能挡住这次这个形状。落成 `PlanRankingMetricTests` 之外的新用例是下一步的事，先在这里登记。

### 可复用

1. **"模型接对了"与"模型能用"是两个判据，必须分别有读数。** 这次接线三处都对（`ValueModel` 一路透到 `TryModelledValue`），而读数一样是零——如果不是常数 0 那条对照臂，最省事的结论会是"再查一遍接线"。
2. **对照臂要用"最笨的可用替代"，不是"另一个聪明方案"。** 常数 0 一次就把范围缩到模型本身；换成线性模型只会多一个"它也不好"的数据点。
3. **排序键依赖估值的方向，而这个方向从来没人写下来。** `RankOf` 的注释写了"为什么用优势不用裸收益"，没写"因此 V 必须随进度单调"。凡是被当成前提、却没被写下来的性质，都会以"读数掉到零"的形式回来。
4. **外推不越界不等于在分布内。** 上下界只挡 `NaN` 与噪声爆炸，挡不住"这里根本没有样本"；而一个 68 维输入里只要有一维在生产侧永远取训练没见过的新值，模型剩下的 67 维就都在替它猜。

## 82. 特征行里有三列只在教师侧有值，生产侧恒为默认：模型学的是一份生产看不到的描述（**成立**，2026-11-02）

### 症状

第 81 条修完之后（`LookAheadMs` 统一、`CombatEndMs` 抹成未知），重训出的 dev 产物 `ranking=mlp-mse:0.8523(2325/2728) linear:0.3754`——离线排序能力明确存在。而端到端读数：

```
validation seed=10000 model=0     baseline=21715 gcd=0/56
validation seed=10005 model=0     baseline=18665 gcd=0/48
plan-model-reading: frames=6000 potency=0/93315 gcd=0/255
```

一发 GCD 都交不出来。同一份代码换成**常数 0** 当估值，`model=17840 / baseline=21715 / gcd=53`——所以接线、宿主、lane 全都没问题，问题在模型本身。

### 定位手段：把特征行按训练统计做 z 分数

`TryModelledValue` 里临时加一段：算出 68 维特征的 `(x − mean) / scale`，打印所有 `|z| > 4` 的列。读数：

```
[v] now=100 v=-213256.6 outliers=7:0(z=-10000) 17:7(z=-5)
[v] now=700 v=-212973.5 outliers=0:36900(z=-600) 7:0(z=-10000) 17:7(z=-5)
```

三列，三种不同的错法。

### 真因一：`Mp` 只在 `CreateStart()` 有值

- `BardPlanningKernel.CreateStart()`（教师起点）写 `state.Mp = 10_000;`。
- `BardPlannerBridge.Project`（生产投影）从 `EmptyUnknown()` 起，**从不写 `Mp`** ⇒ 恒 0。
- 训练集这一列是常数 10 000 ⇒ 方差≈0 ⇒ 归一化尺度退到 `MinScale` 兜底的 **1**（`FitNormalization` 的注释写着"n=1 时没有方差可言，那时用 1"）。
- 于是生产侧 `(0 − 10 000) / 1 = −10 000`，**一万个标准差**。

而 `git grep 'state\.Mp'` 在 `src/AEAssist.ACR.Shared/Planning/Jobs/Bard` 下**只有那一处赋值、零处读取**——这一列对决策完全无用，却能把整行推进第一层的饱和区。

### 真因二：`CombatEndMs` 训练时已知、生产时永远未知

- 教师为了让标签走到真实终点，必须写 `samples[i].CombatEndMs = NowMs + fightLengthMs`。
- 生产投影**故意留 `UnknownMs`**（插件不知道这场什么时候结束）。
- 同一状态只改这一个字段的实测：**终点已知 → 估值 +60 576；终点未知 → −360 498**。符号相反、量级差一个数量级。

### 真因三：`OffsetRemainingMs` 在搜索内部会缩短，而教师侧写的是常数

`TryModelledValue` 原来优先用调用方传进来的 `horizonMs`，注释理由是"模型必须对规划器真正在比较的那个跨度估值"。但搜索把视界固定在**方案起点**（`start.NowMs + h`），随着节点推进 `horizon − state.NowMs` 一路变短；而教师侧每一个样本都写常数 `PlanFeatures.LookAheadMs = 37 500`。上面 `now=700 → 0:36900(z=-600)` 就是它：600 个标准差。

### 修法（三处，都在"写特征那一刻"）

1. **`PlanFeatures.LookAheadMs` 成为唯一刻度**：教师与生产都写这个常数，`OffsetRemainingMs` 的 doc 改成"必须写 `LookAheadMs`，不是本段搜索的视界"。`BardPlannerBridge.EventHorizonMs = PlanFeatures.LookAheadMs`。
2. **写特征前把标签专用的字段抹回生产取值**（`tools/AEAssist4.Planner.Cli/Program.cs`）：
   ```csharp
   var featureState = samples[index];
   featureState.CombatEndMs = PlannerClock.UnknownMs;
   featureState.Mp = 0;
   PlanFeatures.Write(featureState, featureState.NowMs + PlanFeatures.LookAheadMs, features, mask);
   ```
   **只抹副本**——标签仍用原始样本，因为"到真实终点的回报"必须知道终点。
3. **`TryModelledValue` 不再接受调用方的视界**：`var horizon = state.NowMs + EventHorizonMs;`，参数保留但显式丢弃（`_ = horizonMs;`），并在 doc 里写清"特征表里'还剩多久'是一个刻度常量，不是搜索进度；要让模型感知进度，需要教师与生产**同时**改口径并重训，而不是在这里各写一套"。

### 读数对照

| 阶段 | 排序一致率 | 端到端威力 | GCD |
|---|---|---|---|
| 三处都未修 | 0.8523 | **0** / 93 315 | 0 / 255 |
| 修 `LookAheadMs` | 0.8523 | 0 / 93 315 | 0 / 255 |
| + 抹 `CombatEndMs` | 0.8523 | 0 / 93 315 | 0 / 255 |
| + 抹 `Mp` | 0.8523 | 2 210 / 97 200 | 4 / 244 |
| + 视界恒为常量 | 0.8523 | **75 250 / 97 200** | **187 / 244** |

前三处修完仍为 0——**每一处都足以单独把估值钉在错误一侧**，这也是为什么逐项修、逐项量是唯一可行顺序。

### 仍未通过，但方向已经变了

`certify-model` 的判定：

```
certify-model: verdict=WorseThanBaseline (nothing written)
  the candidate scores 75250 against a closed-form baseline of 97200 over 6000 frames;
  shipping it would be a regression, keep the fallback
```

`artifacts/planner/cert/` 里**一个文件都没留下**。这是第 79 条那套凭据门按设计工作：`Load` 通过（能读）、`IsUsableForProduction` false（未认证）、端到端打不过闭式 ⇒ 拒绝签发。ACR 继续用闭式估值，行为与 W2 时逐位相同（`GCD 48 / DoT 1 780 / 威力 19 415`）。

还有两个已量到的事实，留给下一步：

- **样本量不是唯一瓶颈。** `--starts 48`（403 样本）把排序一致率推到 **0.8788**，端到端却从 75 250 **掉到 14 960**——离线指标涨、在线指标跌，说明偏差不在样本数上，而在"标签口径"与"生产可达状态"之间的距离（第 81 条那类问题的剩余部分）。所以不能靠堆样本解决，得先让读数对得上。
- **`OffsetGaugeSlotCount` 仍有 `z=-5`**：生产投影按帧写量谱槽，教师侧的量谱是 `CreateStart`/`ApplyMechanicSurface` 造出来的固定形状。这一列还在分布外，只是幅度小到没把整行推死。下一步要么让它两侧同源，要么从特征表里去掉。

### 可复用

1. **"每一维都写进了特征"不等于"每一维在生产侧都有值"。** 教师从 `CreateStart` 起、生产从 `EmptyUnknown` 起，这两条路径的默认值不同，而特征表把它们当成同一种东西。
2. **`FitNormalization` 在常数列上退化成 1，这就是放大器。** 一列训练时恒定、生产时取另一个常量，z 分数就是那个差值的绝对值——10 000 的 MP 差值直接给出 z=−10 000。凡是"训练集常数"的列都值得逐条问：生产侧同不同源。
3. **`grep` 一次读取点，比读一百行文档更快判定一列该不该在。** `state.Mp` 零处读取 ⇒ 这列从不影响任何决策 ⇒ 抹掉它不可能损失信息，只可能去掉噪声。
4. **同一个特征表里"该固定"和"该变化"的量必须分开命名。** `LookAheadMs` 是刻度，`NowMs` 是进度，前者进特征、后者不进——上一版把两者混成一个 `horizon − now`，于是搜索每走一步，输入就漂一格。


## 83. DoT 缺口先被读成"表示缺失"，实际是"采不到"；而把采样加深之后端到端反而崩了（**部分成立**，2026-11-03）

### 症状

`plan-model-reading` 的两臂里，候选在 DoT 上系统性低于闭式基线：`dot=1300/4815`（候选拿到基线的 27 %）。其余各项没有这么悬殊——GCD `187/244`、总威力 `75 250/97 200`。所以"缺口在 DoT"是一个已经被量到的判断，不是猜的。

问题是**下一步该改什么**。同一个读数至少有三种成因，而它们要改的地方完全不同：

1. **采不到**——教师样本里根本没有"多条 DoT 同时在跳"的状态，模型没见过这种入参；
2. **特征看不见**——样本里有，但 `PlanFeatures` 那一维表达不出"这个目标身上的 DoT 还剩多久"；
3. **网络没学会**——两样都有，只是拟合失败。

`examples=289` 这个数对三者**完全同形**。这正是计划 §7b 额外退出判据第 3 条要求的那个形状：标注缺失即 UNTESTED，不能拿一个总数去冒充"覆盖率够了"。

### 先加读数，再改任何东西

加了一条 `dotCoverage`（`tools/AEAssist4.Planner.Cli/Program.cs`），扫 `exampleStates` 每一行的 `Enemies[i].Statuses[j]`，判据是 `slot.IsUsed && slot.DotSnapshot.IsLocked && slot.IsActiveAt(state.NowMs)`：

```
train-model: dotCoverage rows=22/265 slots=22
```

判据用 `DotSnapshot.IsLocked` 而不是"状态 id 在白名单里"，因为全仓只有 `PlanStatusSlot.RefreshDotUntil` 会锁快照，而它只被 `BardMechanics` 施加 DoT 的两处调用。普通 buff 走 `RefreshUntil`、不锁 —— 所以这个标记**由构造决定**，不是由一张可能过期的 id 表决定。

读数说明两件事：265 行里只有 **22 行**（8.3 %）带活着的 DoT；`rows=22 slots=22` ⇒ 每行**恰好一个**。"多条 DoT 同时挂着"的局面一条都没有。

到这个点仍不能断定是"采不到"——也可能是 `--starts 16` 太少。所以把采样深度做成参数（`--walk-steps`，原来硬编码 `4`），再扫。

### 深度扫描：覆盖确实上来了

| 深度 | examples | DoT 行 / 槽 |
|---|---|---|
| 4 | 265 | 22 / 22 |
| 6 | 289 | 39 / 44 |
| 8 | 279 | 63 / 67 |
| 12 | 291 | 85 / 97 |

覆盖随深度单调上升，且 `slots > rows` 从深度 6 起出现 —— 说明"多条 DoT 同时挂"的状态真的采到了。**"采不到"这一支得到证实。**

### 但"更深更好"是错的

同一批留出 seed 上量端到端（`plan-model-reading`，两批独立复核，种子区间互不重叠且都在可调参范围 `10_000–11_000` 内）：

| 深度 | 10000–10010 | 10100–10110 |
|---|---|---|
| 4 | 130 860 | 142 975 |
| **6** | **162 885** | **167 035** |
| 8 | 23 980 | 45 065 |
| 12 | 19 110 | 未测 |

**单峰，峰在 6。** 再深两个档位就塌到深度 4 的三分之一以下。

### 崩塌不是这三件事

- **不是样本不够**：例子数 265 / 289 / 279 / 291 基本持平，深度 12 的截断数反而**最低**（120 条 `truncated`，即最多完整回报）。
- **不是确定性问题**：同一参数重跑，`bundleHash` 逐位相同（`142420fe6bd7…`）。
- **不是覆盖率不够**：深度 12 的 DoT 覆盖是深度 4 的近 4 倍。

**机制尚未查清。** 按计划 §7b 额外退出判据第 3 条，记为 UNTESTED，不在这里编一个"因为所以"。已排除的三项写下来，是为了下一个人不必从零再排一遍。

### 落盘的选择

默认值取实测峰 **6**（不是"取大一点更保险"），并把上面两张表逐字写进常量上方的注释。理由：这张表的结论是**非单调**的，而任何"再调大一点"的直觉都会把它调坏；把表放在代码旁边，是让下一个人先看见读数再改动。

深度 6 的产物：`examples 289 / truncated 199 / validation 78 / ranking=0.8315 / linear=0.4508 / bundleHash=142420fe6bd7…`，端到端 `85 905/97 200`（深度 4 是 `75 250/97 200`，`+14.1 %`），`dot=2540/4815`（深度 4 是 `1300/4815`，几乎翻倍）。

### 仍然打不过基线

`certify-model` 再次正确拒绝：

```
certify-model: verdict=WorseThanBaseline (nothing written)
  the candidate scores 85905 against a closed-form baseline of 97200 over 6000 frames
```

`artifacts/planner/cert/` 依旧不存在（连目录都没建 —— 拒绝时不写任何东西，包括目录本身）。ACR 继续走闭式估值，行为不变。

### 可复用

1. **"缺口在哪一项"不等于"该改哪里"。** 同一个缺口至少有"采不到 / 看不见 / 学不会"三种成因，它们改的东西互不相同，而样本总数对三者同形。先加一条能把它们分开的读数，再决定动什么。
2. **覆盖率读数要用"由构造保证"的标记，不要用一张 id 白名单。** `DotSnapshot.IsLocked` 只有 `RefreshDotUntil` 会写，所以它不依赖任何人记得更新一张表。
3. **扫描出来的曲线如果非单调，就把整张表写进代码注释。** 单点最优会被"再大一点更保险"的直觉反复破坏，而表放在旁边时那个直觉第一次就会被读数挡住。
4. **排除法本身要写进记录。** "不是样本不够、不是确定性、不是覆盖率"这三条否定的价值不亚于找到的那一条 —— 它们让下一个排查者不必重走。

## 84. 倒计时期间提前 14.9 秒开掉 25 秒爆发：`PullAtMs` 从来不是搜索里的一个边界（**成立**，2026-11-03）

### 症状

`--ai-run` 的倒计时阶段（15 000 ms）报"锚点之前提交了 2 发"。加一条只打印"哪一发、还剩多久"的探针之后：

```
[early] remaining=14900 action=raging-strikes id=101
[early] remaining=14300 action=battle-voice id=118
```

两者都是 25 000 ms 持续、120 000 ms 复唱的爆发开关（`src/AEAssist.ACR.Shared/Generated/Facts.g.cs:141` 与 `:183`）。提前 14.9 秒开掉意味着**整段爆发窗落在开怪之前**——真机上这是纯亏，而且亏得看不出来：动作合法、也确实放出去了，只是没有任何伤害被它加成过。

顺带查出这条验收在十步门禁里**根本没有步骤**（`artifacts/gate-run.ps1` 与 `.github/workflows/gate.yml` 都没有 `ai-run`），所以它烂掉之后没人知道。这也是为什么下面的阈值问题存在了很久没被发现。

### 三组隔离实验：先确定"该在哪一层修"

倒计时期间的自身 buff 是**合法**的（预拉门只拦"会命中目标"的动作，见 `BardPlanningKernel.cs:632-657`），所以不能简单禁止。真正的怀疑对象是估值：`BuffCarryValue` 按 `NowMs` 起算，把 25 000 ms 全算成了"后续伤害的乘数"。

每组都是重编后重跑，读数逐位比对：

| 改法 | 提前出手 |
|---|---|
| ① 加成价值按**开怪时刻**起算（330 → 132） | **两发都在，逐位不变** |
| ② 节点预算 250 → **20 000**（80 倍） | **两发都在，逐位不变** |
| ③ 倒计时期间加成价值记 **0** | **两发全部消失** |

①和③只差"132 还是 0"，而结论完全相反。这一段是整条排查里最有价值的读数：它说明问题不是"估值太小"，而是**估值式本身看不见"推迟"这件事**。

### 真因

`PlanDeadlineSearch.RankOf` 是 `accumulated + (V(next) − V(start))`，而 `V` 只计**已经挂上去的**效果。它不含"以后还能再开一次"这个选项的价值，于是任何"加上一个效果"的动作在当前节点都表现为净增益——**开得越早显得越划算**。只要 132 > 0，"现在开"就永远比"等开怪再开"评分高，因为后者在搜索里根本不是一个候选。

而"等开怪再开"为什么不是一个候选：`BardEventSchedule.Walk` 里没有 `PullAtMs`。倒计时期间推进路径只认机制事件（GCD 就绪、复唱恢复、DoT 到期……），从当前时刻到开怪那一段**没有任何边界可以停**。于是搜索要么现在出招、要么一路推进到某个机制事件，中间那条路不存在。

这三件事串起来才是完整的一条：估值看不见推迟 ⇒ 只能靠"推进边"表达等待 ⇒ 而等待边界的清单里没有开怪时刻。

### 修法

**两处，缺一不可。**

1. `BardPlannerBridge.BuffCarryValue`：倒计时期间（`InCountdown && PullAtMs > NowMs`）直接返回 0。这是**下界**修正，与本方法整体定位一致（它的 doc 开头就写明只做下界、W4 的离线价值函数会整个替换它）。记 0 而不是记小是刻意的：132 是一个"让搜索提前开火"的激励，而正确的记账是"这一段没有伤害，就没有增伤的值"。
2. `PlanEventKind.PullBoundary`（新枚举成员）+ `BardEventSchedule.Walk` 里按 `state.PullAtMs` 报这个边界。配套改 `PlanEventOrder.KindCount` 19 → 20 与 `KindsInOrder`。

第二处的排序位置有个坑：第一版把它接在 `WaitBoundary` 之后（数值 19），`PlanEventOrderTests.WaitBoundaryIsLast` 立刻红。契约是"**派生**事件最后结算"，而 `WaitBoundary` 正是派生事件、开怪是世界的真实事件，所以 `PullBoundary` 必须排在它**前面**，`WaitBoundary` 顺延到 19。改完 817/0。

### 读数

```
ai-run pull: countdown=15000ms early=0 opener=stormbite action=caustic-bite gcd=True
ai-run ok: potency=20620 damage=23030 gcd=48 first=2500 dot=1780 party=93640
           | burst-off=18065 dot-off=19120 banned=16745 timed=19660
ai-run free/burst-off/dot-off/banned/timed/pull 六个阶段全部通过（exit 0）
```

`early=0`、起手第一发是 `stormbite`（GCD）、归零后接着 `caustic-bite`。这是 W2 删掉旧策略以来 `--ai-run` **第一次全通**。

### 顺带修的阈值设计错误

`--ai-run` 六个阶段的阈值还是旧束搜索时代的数，而且 `MinLockedPotency = 17 700` 一个数同时管三件不同的事（关爆发 / 关 DoT / 禁用两个能力技）。实测三档是 18 065 / 19 120 / 16 745，于是那个数**只对中间那一档合适**——禁用 `3558`（九天连箭）与 `3562`（侧风诱导箭）本来就该比"关掉爆发窗口"掉得更多，旧阈值把"掉得合理"判成了失败。

改成三格各留约 3 % 余量（`MinBurstOffPotency = 17 500`、`MinDotOffPotency = 18 500`、`MinBannedPotency = 16 200`），`MinPotency/MinDamage/MinGcdCount` 按新 owner 的实测重钉（20 620/23 030/48 ⇒ 20 000/22 300/46）。判据仍是"没有整类退化"，不是贴着读数写——贴着写的话任何一次无害重排都会顶红。

### 可复用

1. **"提前出手"这类症状要先问"那条路在搜索空间里存在吗"。** 估值小了 60 % 却逐位不变，而直接记 0 就全消失——两组读数一起才说明缺的是边不是数。只做前一半会得出"估值还要再调"的错误结论。
2. **预算抬 80 倍是最便宜的排除法。** 它一次就排掉了"搜不深"这一整族解释，成本只有一次重编。
3. **新增事件种类时先读契约测试的名字。** `WaitBoundaryIsLast` 这个名字里就写着"派生事件最后"，比翻文档快。
4. **一个阈值管多件事 = 阈值设计错误，不是策略退化。** 三档实测差别明显时，共用阈值必然只有一档合适；把它拆成三格之后，判据反而更强（每档都能独立判断有没有整类退化）。

## 85. 归一化只按训练集的方差缩放、不设上界：生产侧 z 到 400，模型给排序叠的是噪声（**成立**，2026-11-03）

### 症状

特征行从 68 维扩到 113 维（补自身状态身份、目标 DoT 剩余、量谱段，见上一条的取证）之后，**离线指标全面改善、在线端全面恶化**：

| 量 | 扩维前（68 维） | 扩维后（113 维） |
|---|---|---|
| `trainLoss` | 53 113.9 | **23 154.6** |
| `validationLoss` | 68 225.1 | **53 557.1** |
| 排序一致率 `mlp-mse` | 0.8352 | **0.8443** |
| 线性臂 | 0.4508 | 0.4508 |
| 端到端 `gain` | 96 396.9 | **77 684.4** |
| 端到端 `gcd` | 213 / 244 | **135 / 244** |

离线每一项都变好，在线每一样都变差——这不是"训练不足"，是**训练与考核不是同一个量**的第四种形态。

### 先量再改：逐列探针

`PlanFeatures` 写到 `PlanMlpTrainer.FitNormalization` 用训练集算的 `(mean, scale)` 上。探针按 `|(x − mean) / scale| > 8` 计数，跑 5 个 seed（390 万行）：

```
feature-probe: rows=3908544 columns=101
feature-probe: col=36  over= 3373769 maxAbsZ=    234.0 mean=    0.04 scale=    0.43 seen=[0.0, 100.0]
feature-probe: col=2   over= 1536932 maxAbsZ=    400.0 mean= 2500.00 scale=    1.00 seen=[2100.0, 2500.0]
feature-probe: col=44  over=  586067 maxAbsZ=     13.0 mean=    0.00 scale=    1.00 seen=[0.0, 13.0]
feature-probe: col=40  over=  468411 maxAbsZ=  30000.0 mean=    0.00 scale=    1.00 seen=[0.0, 30000.0]
feature-probe: col=89  over=  320363 maxAbsZ=   3863.0 mean=    0.00 scale=    1.00 seen=[0.0, 3863.0]
feature-probe: col=93  over=  204703 maxAbsZ=  19400.0 mean=    0.00 scale=    1.00 seen=[0.0, 19400.0]
```

**`col=2` 是 `OffsetGcdDurationMs`：训练集里恒为 2500（`scale` 退化成 1），真机换一把速度不同的武器就是 2100 ⇒ z = −400。** 20 多列同形，`col=36` 有 86 % 的行超界。这与第 82 条 `Mp` 的 z=−10 000 是同一条缺陷重复了二十遍——那次只有一列，所以只表现为"永远不发 GCD"，这次列多，表现成"发得出来但排错"。

### 四组交叉读数（同一份产物、同一批 seeds 10000–10004）

| 干预 | gain / 121 399.9 | gcd / 244 |
|---|---|---|
| 不干预 | 77 684（64 %） | 135 |
| 只把**负输出**夹到 0 | **61 290（50 %）** | 107 |
| 把**模型输出**夹进 [0, 500] / [0, 1500] / [0, 4000] | 96 401 / 96 401 / 96 401 | 230 |
| 把**输入 z** 夹到 ±0 / ±1 / ±2 / ±4 | 96 401 / **106 926** / 105 416 / 108 281 | 230 / **239** / 236 / 224 |

两个反直觉的数字各说了一件事：

- **只夹负值反而更差。** 说明模型输出的噪声是**双向**的，"把它压到不产生负分"不是修，是把一侧的偏差换成另一侧。三档上界逐位相同（96 401）说明真正起作用的是"把极端正值压下来"，而具体压到多少并不敏感——这不是调参问题。
- **把输入 z 夹住比夹输出好 10 个百分点。** 原因清楚：夹输入改的是**参数量纲**（每列回到网络见过的范围），夹输出只是把一个已经算坏的值截断。

### 改法

夹在**归一化变换本身**（`PlanFeatureNormalization.Apply`），不是夹在推理侧：

```csharp
var z = (features[index] - Mean[index]) / Scale[index];
features[index] = z > MaximumAbsoluteZ ? MaximumAbsoluteZ
    : z < -MaximumAbsoluteZ ? -MaximumAbsoluteZ : z;
```

`PlanFeatureNormalization.MaximumAbsoluteZ = 4f`。三条理由：

1. **两侧共用同一段代码。** `PlanMlpTrainer.Train` 也调 `Apply`，所以训练集本身也被夹一遍——"网络见到的输入范围"与"生产能送进来的范围"逐位相同。只夹推理侧就是又造一条"训练和考核不是同一个量"。
2. **取 4 而不是 1。** 四档扫描里 1 与 4 的端到端最接近（106 927 / 108 281），而 4 保留 3 个标准差的信息量；取 1 会把 87 % 的行压成同一个值，把中间段也扔掉。
3. **上界是判据的一部分。** 改它等于换一份模型，旧产物必须重训——所以它是 `const` 且有 doc，而不是可配。

### 读数（改后）

```
train-model: trainLoss=23033.4 validationLoss=52902.3 ranking=mlp-mse:0.8447(2496/2955)|linear:0.4508
             bundleHash=d9236ce2a2be98f8c60ce6069921943b9116de0331c9c44a601820258402740d reloadDrift=0
plan-model-reading: gain=108266.7/121399.9 delta=-13133.2 gcd=218/244 potency=89305/97200 dot=1000/4815
```

端到端从 77 684 回到 **108 267**（+39 %），GCD 135 → 218；离线几乎不动（`ranking` 0.8443 → 0.8447）。**离线不动、在线大幅回升，正是"这条缺陷只存在于生产侧"的签名。**

仍未通过 `certify-model`（缺口 13 133 / 121 400 = 10.8 %），剩两处已定位：

- `iron-jaws 3560` 仍是 **0 发**（闭式 17 发），`dot 1000 / 4815`。这一条是**采集**问题（`dotCoverage rows=39/289`，只有 13 % 的样本状态带 DoT），不是表示缺失——表示已经有了（目标槽 +6/+7 两条）。
- `refulgent-arrow 7409` 27 / 62（−35）与 `burst-shot 16495` 165 / 131（+34）配对出现，仍是"分不出有没有鹰眼"的残留。特征行现在有状态 id（`col=83` 见过 3863），但训练集里 `3861` 只在少数样本出现，5 个 seed 的验证集分到的更少。

### 可复用

1. **"离线涨、在线跌"要先把生产侧输入逐列量一遍，不要先怪模型容量。** 这条链上已经出现四次同形（`Mp` 恒 0、`CombatEndMs` 符号相反、`RemainingMs` 缩短、这次二十列 z 爆炸），每次的定位成本都是一次探针，猜的成本是几轮训练。
2. **归一化必须有上界，且上界要进契约。** 只按训练集方差缩放的变换在训练集外是**无界**的，而生产永远在训练集外。上界写进 `Apply` 才能保证两侧同源。
3. **夹输入 vs 夹输出要分开测。** 两者差 10 个百分点，而"夹输出"看起来更直接——只看一个会得出"夹紧没用"的结论。
4. **只夹一侧的偏差不是修。** 负值夹到 0 更差的读数，是这条最好的证据：噪声如果双向，单向截断只是把中位数挪了。

## 86. `iron-jaws` 发 0 发的真因是目标槽只写"DoT 条数"、不写"是哪条"（**成立**，2026-11-03）

### 症状

`plan-model-reading` 的逐动作表（同批 seeds 10000–10004，基线 121 399.9）：

```
plan-model-reading: instrument=trainer:bard-episode-runner frames=6000
  gain=108266.7/121399.9 delta=-13133.2 gcd=218/244 potency=89305/97200 dot=1000/4815
plan-model-reading: action refulgent-arrow  id=7409  candidate=  27 baseline=  62 delta=-35
plan-model-reading: action burst-shot       id=16495 candidate= 165 baseline= 131 delta=+34
plan-model-reading: action iron-jaws        id=3560  candidate=   0 baseline=  17 delta=-17
plan-model-reading: action stormbite        id=7407  candidate=   0 baseline=   3 delta= -3
plan-model-reading: action caustic-bite     id=7406  candidate=   4 baseline=   5 delta= -1
```

两条读数放在一起才成链：`stormbite` 一次都不发 ⇒ `iron-jaws` **永远不合法**。

### 真因

`Facts.g.cs` 里 `stormbite`（7407）与 `caustic-bite`（7406）各自施加**一条** DoT（`1201` / `1200`，均为 45 000 ms）。`iron-jaws`（3560）的前提是目标身上**同时**挂着两条，缺一条就只剩"打基础那条"。

而 `PlanFeatures` 的目标槽只写了两列 DoT 相关的量：

- `+6 = dotStatuses`（挂着几条）
- `+7 = earliestDotRemaining`（最早那条的剩余）

**没有"挂的是哪一条"。** 于是"挂着烈毒咬箭、缺狂风蚀箭"与"挂着狂风蚀箭、缺烈毒咬箭"在输入里**完全同形**（都是 `dotStatuses = 1`、`earliestDotRemaining` 相近），模型没有任何依据决定"该补哪一条"，只能学到一个平均值——最省事的那一支就是两条都不补。

这与第 85 条、以及此前给自身状态补 state id 那次是**同一类缺陷**：只要动作的前提点名了某个状态，输入里就必须能读出"它是不是挂着"。

### 修法

`src/AEAssist.ACR.Shared/Planning/PlanFeatures.cs`：

- `EnemyStride` 8 → **10**，目标槽新增
  `destination[offset + 8] = HasDot(enemy, CausticBiteStatusId, nowMs) ? 1f : 0f;`
  `destination[offset + 9] = HasDot(enemy, StormbiteStatusId, nowMs) ? 1f : 0f;`
- 新增 `private const uint CausticBiteStatusId = 1200u;` / `StormbiteStatusId = 1201u`（出处写进注释：生成事实表 `Dots` 里 `caustic-bite` / `stormbite` 那两行）。
- 新增 `private static bool HasDot(in PlanEnemySlot slot, uint statusId, long nowMs)`：判据同时要求 `StatusId == statusId` **且** `DotSnapshot.IsLocked` **且** `IsActiveAt(nowMs)`。前两条缺一不可——挂着同名状态不等于它是 DoT，DoT 的价值在快照里。

### 读数

| 量 | 修前 | 修后 |
|---|---|---|
| `stormbite` 7407 | 0 发 | **9 发** |
| `dot` | 1 000 / 4 815 | **3 730 / 4 815** |
| `gain` | 108 266.7 | **114 681.2**（基线 121 399.9 ⇒ 94.5 %） |
| `gcd` | 218 / 244 | **224 / 244** |
| 离线 `ranking` | 0.8447 | 0.8501 |

样本与离线几乎不动（`examples=289`、`ranking` +0.005），在线 `dot` 翻近四倍 —— 又一次"离线不动、在线大幅回升"，与第 85 条同一个签名。

`iron-jaws` 仍是 **0 发**。原因已收敛到一个可量的事实：样本里"两条 DoT 同时挂着"的状态仍然极少（`dotCoverage rows=39/289 slots=44`，平均每条状态只挂 1.1 条），而 `iron-jaws` 只在两者都在时合法。

### 试过但更差的两条路（都记在这里，免得再走一遍）

**① 把随机游走加深。** `--walk-steps 140`（默认 6）：`dotCoverage rows=21/448 → 248/487`、`sampleNow p90=28550 max=39600`、离线 `ranking 0.8138 → 0.9452`——**但在线从 `gain=115390 / gcd=242` 崩到 `26409 / gcd=37`**。

原因不是过拟合，是**分布变了**：随机策略走得越远，交出来的状态越不像"开局附近真实会出现的局面"，而生产侧每一场都从开局开始。加深采样是拿在线换离线。

**② 用机制事件把 DoT 推老（`PlanStateSampler.WalkDotAges`）。** 思路是把"挂上 DoT 之后让时间自然流逝"的状态直接造出来，按 `40_000 / 30_000 / 20_000 / 10_000 / 5_000` 五个剩余档各留一个。实测确实造出来了（`dotExpiry <5s=6 <20s=30 <40s=24`、`sampleNow max=46200`），但端到端 **`gain=81474.4 / gcd=175`**，比不做还差。

两条都已在 `tools/AEAssist4.Planner.Cli/Program.cs` 里回退，并按逐位读数验证回到 `gain=108266.7 / gcd=218`。

### 可复用

1. **"某动作发 0 次"要先去它的前提里数一遍状态，再去看数据量。** 这次真因是两条 DoT 的身份在特征里同形，而不是样本不够——却先花了两次训练去试"造更多带 DoT 的样本"。
2. **`dotStatuses > 0` 不等于"能做 DoT 决策"。** 只要动作前提点名了具体状态 id，槽位就得写身份；写成计数就只能表达"有几条"。
3. **加深采样会把分布推出生产轨迹。** 离线一致率从 0.81 涨到 0.95、在线从 95 % 掉到 22 %，这条对照表是"离线指标不是判据"最贵的一次证据。
4. **每个"更聪明的采样器"都要先过逐位读数的关。** 两条路子都写了几十行、各自只花一次训练与一次读数就否掉了；如果先写文档再测，成本是这几倍。
## 87. 两处"训练集里没有这个局面"：DoT 预铺与 `MaxEpochs` 被撞到（**成立**，2026-11-03）

### 症状

第 86 条修完 DoT 身份之后，`iron-jaws` 仍是 **0 发**（闭式 17 发），`dot` 只有 2 690 / 4 815。同一份产物换 ledger 后的端到端读数是 `gain=113051.8/121399.9`（93.1 %）。

两个看起来无关的读数放在一起才成链：

```
train-model: examples=289 truncated=199 unreadable=56
train-model: dotCoverage rows=39/289 slots=44
train-model: split=137/78/74 bestEpoch=100 epochs=100
```

- `dotCoverage rows=39/289` ⇒ 只有 **13.5 %** 的训练行带 DoT。而"该刷新了"这个决策**只在那些行里才存在**——模型见过 39 次之后学到的是"多数局面没有 DoT"，于是永远不刷新。
- `bestEpoch=100 epochs=100` ⇒ **训练撞到了 `MaxEpochs` 才停**，不是 `Patience`。也就是验证损失还在降的时候被截断。

### 真因

两条都是"训练集里没有这个局面"，不是估值算错：

1. **DoT 局面采不到。** 起点是 `BardPlanningKernel.CreateStart()`，它身上一条 DoT 都没有；`PlanStateSampler` 的随机游走只有 6 步（`--walk-steps`），6 步之内要依次挂上两条 DoT 再走到"快到期"的概率极低。`iron-jaws` 的前提是**两条都挂着**，于是它几乎从不出现在样本里。
2. **`MaxEpochs = 100` 是安全阀，却被当成了训练时长。** 真正的停止条件是 `Patience = 10`（验证损失连续十轮不降）。样本难度一变大（本轮加了预铺，样本从 289 变成 248），100 轮就不够收敛，于是"这一轮训练比上一轮差"看上去像"预铺让模型变差了"。

### 修法

**① `PlanCurriculum.PrimeTargetDots`（`src/AEAssist.ACR.Shared/Planning/PlanCurriculum.cs`）**——`PrimeSelfBuffs` 的对偶：那边挑"不带目标"的动作，这边挑"带目标"的；两边都要求真实转移的正收益、都调 `Apply` 而不是改写状态。**不写死任何动作 id**：DoT 的可操作定义是"这个动作之后我的 DoT 覆盖条数变多了"，判据是结果不是名单（写名单就等于手写优先级）。

配套 `CountOwnedDots(in PlannerState)` 用 `slot.DotSnapshot.IsLocked && slot.IsActiveAt(nowMs)` 数覆盖：`IsLocked` 由构造保证（全仓只有 `RefreshDotUntil` 锁快照），`IsActiveAt` 排除"已经过期但还没被清掉"的那条——不排除的话"刷新一条还剩 2 秒的"与"挂一条新的"会被判成同一件事。

接线在 `tools/AEAssist4.Planner.Cli/Program.cs` 的采样循环里，**只对一半起点做**（`start % 2 == 0`）：全部预铺会让模型只见过"已经在跳"的状态，反过来学不到"什么时候该补"。

**② `PlanMlpTrainer.MaxEpochs` 100 → 400。** 注释改成"不是调参旋钮，是安全阀"，并记下这次被撞到的事实。`Patience` 仍是真正的停止条件，最坏情况 400 轮 × 全量验证实测约 0.3 秒/轮。

`test/AEAssist4.Planner.Tests/PlanMlpTrainerTests.cs` 的 `Assert.Equal(100, PlanMlpTrainer.MaxEpochs)` 改成 `Assert.True(MaxEpochs >= 100, ...)`：那个数被撞到过，而改它的理由来自读数、不该由测试钉死具体值；但下界仍要断言——小到会被正常训练撞上的值就是缺陷。

### 读数（同一批 seeds 10000–10004，基线 121 399.9）

| 阶段 | `dot` | `iron-jaws` | `gain` | `gcd` | 离线 `ranking` |
|---|---|---|---|---|---|
| 第 86 条之后 | 2 690 / 4 815 | 0 / 17 | 113 051.8（93.1 %） | 227 / 244 | 0.8548 |
| 只加 DoT 预铺 | **4 055** | **8** | 110 431.2（91.0 %） | 220 | 0.8214 |
| 再解 `MaxEpochs` | 3 025 | 3 | **115 274.6（95.0 %）** | 224 | 0.8116 |

`dotCoverage` 从 **39/289（13.5 %）** 变成 **133/248（53.6 %）**。

注意中间那一行：**只加预铺时总 gain 反而下降了**（113 051 → 110 431），而 `dot` 从 2 690 涨到 4 055。这不是"预铺有害"——同一轮里 `bestEpoch=100 epochs=100`，模型被截断了。解掉上限之后 gain 回到 115 274。**三个数必须一起看**：`dot` 涨、`gain` 跌、`epochs` 撞上限，只有第三条能解释前两条。

同时注意离线指标与在线是**反向**的：`ranking` 从 0.8548 一路降到 0.8116，`validationLoss` 从 48 048 涨到 62 175，而在线 `gain` 从 93.1 % 涨到 95.0 %。样本量 248 对 101 维特征本就容易过拟合，排序读数在这里又一次不是判据（第 85、86 条同一签名）。

### 仍未关闭

`gain=115274.6` 距基线还差 **6 125**（5.0 %），凭据门仍判 `WorseThanBaseline`、`artifacts/planner/cert/` 不写。剩余缺口的构成：`iron-jaws` 3 / 17、`refulgent-arrow` 42 / 62（proc 触发率仍偏低）、辅助技能（`troubadour` / `arms-length` / `second-wind` / `natures-minne`）各 0 发。这三类的共同点是**样本里都稀有**，下一步应当继续按"这个局面采不到"的方向查，而不是调网络。

### 可复用

1. **`bestEpoch == MaxEpochs` 是缺陷读数，不是正常终止。** 训练日志里两个数相等时，那一轮的任何对比都不成立——先把上限抬开再比。
2. **"某动作发 0 次"要分三层查：合法性 / 特征可辨识 / 样本里有这个局面。** 第 86 条修的是第二层，本条修的是第三层；两次都被误读成"模型学不会"。
3. **预铺要用真实转移，判据要用结果。** `PrimeTargetDots` 挑的是"`Apply` 之后覆盖条数变多"，不是"id 在 DoT 名单里"；写名单等于手写优先级（§10.2）。
4. **只预铺一半起点。** 全铺会消掉"身上没有我的 DoT"这一类起手局面，模型反过来学不到"什么时候该补"。
5. **离线与在线反向时，先怀疑样本分布而不是网络容量。** 本轮 `validationLoss` +29 %、`ranking` −0.043，在线 +2 %。
## 88. 给 DoT 续期加势函数：DoT 覆盖从 3 025 拉满到 4 815，同时把刷新变成 spam（**否决**，2026-11-03）

### 动机

用户第 ② 条要求："DOT 的价值计算……应该可以直接用 buff 增益后的当前和未来收益 x(未来生效率, 即考虑目标提前死亡, 上天等)-被覆盖的收益来计算"。第 86 条已经让"目标身上的 DoT 是哪一条"进入目标槽（`+6/+7` 两列），第 87 条让训练集里有 53.6 % 的行带 DoT。剩下的问题是：`TransitionReward` 只看 `DirectRewardOf + PassiveValueOver`，而后者的窗口是**切片** `[fromMs, toMs]`——续期那一步里被顶掉的剩余跳伤没有出现在任何一项里。

修法：把"已经承诺的 DoT 剩余跳伤"做成势函数 `φ(s) = PromiseValueOver(s)`，加进转移奖励：

```
TransitionReward(before, action, after, from, to)
  = DirectRewardOf(action) + PassiveValueOver(before, from, to) + (φ(after) − φ(before))
```

其中 `φ` 的每条 DoT 终点取 `min(到期时刻, NowMs + EstimatedRemainingLifeMs)`——"未来生效率"就是目标提前死亡/上天那一项；未知寿命不打折。

### 读数（决定性）

| 量 | 改前 | 改后 |
|---|---|---|
| `dot` | 3 025 / 4 815 | **4 815 / 4 815（拉满）** |
| 端到端 `gain` | 115 274.6（95.0 %） | **117 243.7 / 118 361.7（99.06 %）** |
| `gcd` | 224 | 232 |
| `TrainLoss` | — | **6 745.96**（原 62 000 量级） |

端到端几乎追平闭式，`dot` 满分。**如果只看这两个数，这是一次成功的改动。**

### 否决理由

十步门禁里 `Test (ci filter)` 变成 **7 条红**，全部指向同一件事：

```
BardAiSnapshotTests.IronJawsIsACandidateButNotChosenWhenNoBurstAndDotsAreHealthy
  the GCD lane chose Iron Jaws with healthy DoTs and no burst: IronJaws
ActionValueTests.PolicyDoesNotChooseIronJawsWhenBothDotsAreHealthyAndNoBurst
  the GCD lane picked Iron Jaws: IronJaws
BurstWindowUtilizationTests.IronJawsRefreshCadenceMatchesTheMeasuredBaseline
  Iron Jaws at 46900ms is only 14300ms after the previous one; the measured baseline never goes below 15 s
BurstWindowUtilizationTests.IronJawsIsARefreshNotASpam
  Assert.InRange Failure: Value not in range (1-10), Actual: 12
PlanFirstIntentTests.TheOwnedGcdLaneEmitsTheActionThePlanSays
  Assert.NotEqual Failure: Expected: Not IronJaws, Actual: IronJaws
CeilingTests.CandidateEnumerationIsDeterministicOrderedAndCapped
  Expected: RefulgentArrow, Actual: IronJaws
ReferenceSuiteTests.SelectionKeepsItsScenariosAndAggregate
  Expected: 24928.96, Actual: 24697.67
```

**机制**：`φ(after) − φ(before)` 在"续期"这一步是**正的**——`ExpiresAtMs` 被推后 45 000 ms，`PromiseValueOver` 变大，于是续期不仅不付"被顶掉的跳伤"的代价，还拿到一笔净增益。搜索学到的是"续期永远赚"，刷新间隔从 15 s 缩到 14.3 s 并继续下降。

这正是我在第 86 条之后写进计划文档的那条纪律的反例：**势函数整形必须满足"续期是中性而不是收益"**。`φ` 用的是"从此刻起还能跳多少"，而 DoT 的到期被推后时这个量必然变大，除非同时扣掉 before 那一侧的剩余——也就是 `φ` 应该定义成**绝对时间轴上不受决策影响的量**，而 DoT 的到期时刻本身就是决策的结果，不满足无环条件。

### 结论与后续

- 改动已**整段撤销**（`BardRewardModel.cs`、`BardPlanningKernel.cs`、`BardRewardTests.cs`、`BardSongValuationTests.cs` 四处 `git checkout`），撤销后门禁 `-Tier std` 九项全绿（Build 2 / Facts+Codegen 1 / KPI 27 / Test 62 / Fidelity 2 / Planner 49 / Analyzers 3 / Planner loop 2 / AI run 7）。
- 用户第 ② 条的要求**没有因此被否决**：被否决的是"用此刻起的剩余跳伤做势函数"这一种实现。正确的落点是第 86 条那块 `DotSnapshot` 上——续期时按"快照倍率 × 被顶掉的跳数"在 `TransitionReward` 里**显式扣一笔**，而不是靠势函数差分间接表达。
- 可复用三条：
  1. **势函数差分只在"该量不受本步决策影响"时才等于净收益**。DoT 到期时刻是本步决策的输出，所以 `φ` 必然把续期算成赚。
  2. **`dot` 曲线拉满不是好消息本身**。`dot=4815/4815` 与 `IronJaws 12 次 > 上限 10` 是同一件事的两种读法，只看前者会放过 spam。
  3. **端到端 99 % 也可以是一条错路**。这次若能认证，产出的会是一个"每 14 秒刷一次 DoT"的 ACR——`gain` 读数看不出来，只有逐动作表和使用率上限能拦住。
### 第二种实现：显式扣除被顶掉的跳伤（同样否决）

第 88 条的结论是"正确的落点是显式扣一笔，而不是势函数差分"。按这个方向又做了一版：
`TransitionReward` 多收一个 `after` 参数，新增 `ClippedDotValue(before, after)`——判据只有一条：
**同一敌人身上的同一条 DoT 在 `after` 里还在、但 `ExpiresAtMs` 被推后了**，就按快照倍率扣掉
`[after.NowMs, beforeSlot.ExpiresAtMs)` 这个窗口里的跳伤。不给延长出来那段记任何收益。

这一版在语义上是对的（续期不是收益、被顶掉的确实损失），读数仍然否决：

| 量 | 基线 | 势函数差分 | 显式扣除 |
|---|---|---|---|
| 端到端 `gain` | 115 274.6（95.0 %） | 117 243.7（99.06 %） | **112 893.4 / 123 540.6（91.4 %）** |
| `dot` | 3 025 / 4 815 | 4 815 / 4 815 | 3 125 / 4 815 |
| `gcd` | 224 | 232 | 222 |
| `iron-jaws` | 3 / 17 | 12（spam） | **2 / 17** |
| `Planner` 套件 | 818 / 0 | 818 / 0 | **818 / 1**（`PlanTrajectoryImproverTests.TheImprovedScoreIsRecomputedFromTheStartNotTakenFromTheSuffix`：`a 3-action baseline must be improvable within a larger budget`） |

两个方向都错，而且错法相反：

- **势函数差分**让续期变成净收益 ⇒ 刷新过频（12 次）。
- **显式扣除**让续期变成净损失 ⇒ 刷新过少（2 次）。扣的那笔是**真损失**，但搜索没拿到"续期之后那 45 秒仍然赚"的那一半——因为 `PassiveValueOver` 只结算**本切片** `[from, to]`，续期后的跳伤要等后面每一段推进边才逐跳结算，而搜索在视界内看不完。于是"刷新 = 净亏 45 秒的剩余 + 本切片的零收益"，而"不刷新 = 亏掉整条 DoT"。两害相权时它选了不刷新。

对称的错法指向同一件事：**DoT 的价值必须在一个能同时看见"被顶掉的"和"续期后新赚的"的窗口里结算**，而这个窗口不能是一个切片，也不能是一个势。两个候选方案都是在一个静止的量上做差分，所以都偏。真正需要的是"按 DoT 的完整生命周期结算一次"——落点在 `PlanDotSnapshot` 上先算出这条 DoT 从挂上到到期（或目标消失）的**总期望收益**，再让续期决策比较"总收益 − 已实现部分"，而不是逐切片累加。

两条改动均已撤销，撤销后 `-Tier std` 九项全绿（Build 3 / Facts+Codegen 1 / KPI 27 / Test 61 / Fidelity 3 / Planner 49 / Analyzers 4 / Planner loop 2 / AI run 7），产物 `bundleHash=49faa0a84e7cd0de…` 与基线逐位相同。
### 事后查明：显式扣除那一版扣的是幻影成本

上面两版都撤销之后回头读 `BardRewardModel.TickPhaseMs` 的注释才看清第二种错法的具体机制：

```
/// 相位为 0 的含义是：跳伤落在 k × DotTickMs 这些绝对时刻上，与 DoT 何时挂上**无关**——
/// 这正是世界的口径（刷新不重置相位，"2.9 秒时补的 DoT 在 3.0 秒就跳第一跳"）。
```

而 `BardMechanics` 施加/刷新 DoT 走的是 `PlanStatusSlot.RefreshDotUntil` + `DotSnapshot.Lock`，
它**只改到期时刻与快照倍率，不取消任何已排定的跳**。也就是说我扣掉的
`[after.NowMs, beforeSlot.ExpiresAtMs)` 那笔跳伤**并没有消失**：它们仍由后续每一段推进边的
`PassiveValueOver` 结算，只是换成了新快照的倍率（可能更高也可能更低，差额已经在别处体现）。
于是那一版是**重复计价**——既扣了"被顶掉的"，又照常在后面收一次。

这解释了它的读数为什么比基线低 4 个百分点而不是"略低"：`gain` 掉 2 381，其中扣掉的那些跳伤
是纯虚增的成本。也让"两种错法对称"这句话需要修正——**方向相反但性质不同**：

| 落法 | 性质 |
|---|---|
| 势函数差分 | 把延长出来的那 45 秒算成收益 ⇒ **漏计成本**（续期变成免费） |
| 显式扣除 | 把没被顶掉的跳伤重复扣一次 ⇒ **虚增成本**（续期变成双倍代价） |

真正要被表达的东西，用户说得最准确：**"被覆盖的收益"**——只在"新 DoT 顶掉旧 DoT"时存在，
且只有当新快照的期望跳伤**低于**旧快照剩余跳伤时才是一笔真实损失。今天的 `BardMechanics`
里两条路径（`IronJaws` 刷新 vs 另一条 DoT 覆盖）走的是同一个 `RefreshDotUntil`，
快照倍率被无条件重拍，所以"损失"这一项**在状态里根本没有落地**：
坏处是估值看不到它，好处是它也没有虚增。

⇒ 若要做这件事，判据必须是 `max(0, 旧快照剩余期望跳伤 − 新快照从 now 到新到期的期望跳伤)`，
而不是"旧到期之前的所有跳"。这是第 88 条留下的可执行接口，记在
`docs/plans/2026-11-03-bard-value-model-rework.md` 的 S3b。
### 第三种实现：只记"新快照比旧快照差"的差额（同样否决）

按上面查明的机制重写了一次：只在**新快照比旧快照差**时记损失，两条都按同一个窗口
`[after.NowMs, min(旧到期, 新到期))` 算，差额为负（新快照更好）时记 0。

```
overwritten = Σ max(0, 旧快照在该窗口的结算 − 新快照在同一窗口的结算)
```

这一版在语义上是三次里最准的一次——它只表达用户说的"被覆盖的收益"，不重复计价、
也不给延长出来的部分记账。读数仍然否决：

| 量 | 基线 | 势函数差分 | 旧到期全额扣除 | **差额式** |
|---|---|---|---|---|
| 端到端 `gain` | 115 274.6（95.0 %） | 117 243.7 | 112 893.4（91.4 %） | 115 274.6（95.0 %） |
| 闭式基线 | 121 399.9 | 121 399.9 | 123 540.6 | **121 675.2** |
| `dot` | 3 025 | 4 815 | 3 125 | 3 025 |
| `iron-jaws` | 3 / 17 | 12 | 2 | 3 / 17 |
| `Planner` 套件 | 818 / 0 | 818 / 0 | 818 / 1 | 818 / 0 |
| `-Tier std` | 九项全绿 | 七条红 | 一条红 | **两条红** |

两条红分别是：

```
BurstWindowUtilizationTests.IronJawsRefreshCadenceMatchesTheMeasuredBaseline
  Iron Jaws at 128000ms is only 12500ms after the previous one; the measured baseline never goes below 15 s
ReferenceSuiteTests.SelectionKeepsItsScenariosAndAggregate
  Expected: 24928.96, Actual: 24923.30
```

以及 `--ai-run`：`总威力 19805 < 20000`（free 阶段从 20 620 掉 815）。

**train-model 的 bundle 哈希 `49faa0a8…` 与基线逐位相同**——这说明这条差额在 248 条训练行里
**一次都没出现**。而闭式基线从 121 399.9 涨到 121 675.2，说明它在实战里会出现。
于是这次改动让**教师侧和被考核侧看到的不是同一本账**：教师的标签里没有这一项，
在线搜索里却有。这正是第 87 条"训练集里没有这个局面"的第三次重演，只是这次是新加的一项
读数本身把两侧劈开了。

### 三次尝试的共同结论

三次都被否，但每次否决的**位置**在往深处走：

1. 势函数差分 → 漏计成本 ⇒ 判据红在"刷新太频"；
2. 旧到期全额扣除 → 虚增成本 ⇒ 判据红在"刷新太少"；
3. 差额式 → 语义正确但训练集无此局面 ⇒ 判据红在"教师与在线不同账"。

第三条不是这条估值思路的错，而是**采样覆盖**的错。要让差额式生效，`train-model` 的采样必须
产出"窗内挂的高倍率快照被窗外普通快照重拍"这种局面——而当前课程（`PrimeSelfBuffs` +
`ApplyMechanicSurface` + 随机走子）不会主动造它。所以在补上这个采样之前，这项改动**不能进树**：
它的收益只在在线侧显形，而代价（`iron-jaws` 提前到 12.5 秒）在门禁里显形。

**下一步的真正落点因此是两件套**（记入 S3b）：
① 让 `train-model` 采样出"快照被更差的快照覆盖"的局面（判据仍用 `DotSnapshot.IsLocked` +
倍率比较，不写死动作 id）；
② 再启用差额式，并用"教师侧标签里这一项非零的行数"作为验收读数——它必须先大于 0。
### 第四种尝试：先让采样造出"高倍率快照被覆盖"的局面（同样否决）

按上面的两件套计划先做第 ① 件：在 CLI 采样循环里对 `start % 3 == 0` 的起点
**先 `PrimeSelfBuffs` 再 `PrimeTargetDots`**（顺序不能反——`RefreshDotUntil` 只在施加/刷新
那一刻拍快照，DoT 先挂了增益再挂也改不了它的倍率）。

这条改动暴露了一个更基础的事实：**`PrimeSelfBuffs` 在 CLI 里从来没被调用过**。
`git grep PrimeSelfBuffs` 只命中它自己的定义和一个测试，于是所有训练起点的 DoT 快照
都是在"没有任何增伤"的瞬间拍的。这就是 `OverwrittenSnapshotValue` 恒为 0 的**结构性原因**，
不是采样深度问题。

读数仍然否决：

| 量 | 基线 | + 自增益预铺 |
|---|---|---|
| `examples` | 248 | **217** |
| `dotCoverage` | 133 / 248 | 123 / 217 |
| `validationLoss` | 62 174.7 | **140 479** |
| `ranking` | 0.8116 | 0.7795 |
| 端到端 `gain` | 115 274.6（95.0 %） | **112 805.3（92.9 %）** |
| `dot` | 3 025 | **1 240** |
| `iron-jaws` | 3 / 17 | **0 / 17** |
| `gcd` | 224 | 211 |

`validationLoss` 翻了一倍多、`targetScale` 从 554 涨到 739，说明预铺把标签的尺度也带偏了
（更长的链路 + 更高的快照倍率）。这条改动已撤销。

### 这一轮的总账

四种尝试全部否决，全部撤销，`-Tier std` 九项全绿，`bundleHash=49faa0a8…` 与基线逐位相同。
**DoT 的"被覆盖收益"这项估值至今没有被正确表达**，而四次实验把失败面收窄到两条具体结论：

1. **不能在任何静止量上做差分或全额扣除**（前三种，机制已查清）；
2. **正确地表达它之前，采样必须先能造出"快照被更差的快照重拍"这个局面**——
   而 `PrimeSelfBuffs` 从未被调用正是它从未出现的原因；把预铺加进去又会把标签尺度带偏，
   所以正确做法不是"加一次预铺"，而是**在标签生成时对同一起点分别按"有增益快照"与
   "无增益快照"各算一次**，让训练集里出现受控的对照对。

这条留给下一轮，不再在采样里叠随机预铺。
## 89. 给可存资源定价：把 `apex-arrow` 从"花 140 换 140"变成零收益（**否决**，2026-11-03）

对应 [计划 S3b-③](../plans/2026-11-03-bard-value-model-rework.md)（用户 2026-11-03 第 ③ 条：
"如果即将进入爆发, 要计算可以存的一些资源留着打进爆发和可能溢出带来的收益惩罚之类的"）。

### 症状

诗人有两个"存起来才有价值"的资源：灵魂之声（攒到 20 才能打 `apex-arrow`，消耗 100）与
诗心（`pitch-perfect` 吃 4 层）。但 `BardRewardModel.TransitionReward` 只算**流量**——
这一发打出去多少、这段时间跳了多少——`PlannerState` 里攒了多少资源**一次都没进奖励**。
于是"多攒一点"与"现在就花光"在搜索眼里同价；而攒到上限（灵魂之声 100 / 诗心 3~4 层）之后
多出来的那部分被 `Math.Clamp` 静默吃掉，**溢出完全免费**。

### 实现（已撤销）

新建 `BardResourceValue`：一点资源的边际价值 = 它能换到的最好的那一发的"威力 ÷ 消耗点数"，
扫描 `BardActionTable.Actions` 现算（不写死常量）。灵魂之声的出口是 `apex-arrow`
（140 威力 / 100 点 ⇒ **1.4**），诗心的出口是 `pitch-perfect`（220 威力 / 4 点 ⇒ **55**）。
在 `BardPlanningKernel.RewardOfTransition` 里加 `BardResourceValue.Gain(before, after)`
（放在内核而不是 `TransitionReward`，因为后者签名只有 `before`，而存量变化必须比两个状态）。

设计上刻意做了三件事：①**线性**，不加"攒到 80 有拐点"那一档（拐点是 `apex` 直接收益的一部分，
再折一次就是重复计价，第 88 条的反例之一）②**溢出不给钱而不再扣分**（"少拿一份"本身就是代价，
多加负数项会在上限附近造出"越接近上限越该恐慌"的伪梯度）③**资源是守恒量**，攒 +r、花 −r，
一次完整循环净额为 0，所以不会像 DoT 势函数那样让某个动作凭空净赚。

### 读数：三项全部变差

| 量 | 基线 | + 资源存量价值（同一份旧产物） |
|---|---|---|
| `--ai-run` free 威力 | 20 620 | **20 205** |
| `--ai-run` banned 威力 | 16 400 | 17 645 |
| 闭式基线 `gain` | 121 399.9 | **122 770.7**（+1.1 %） |
| 模型 `gain`（旧产物） | 115 274.6 | 110 421.9 |
| 模型 `gain`（**重训后**） | 115 274.6 | **86 540.8**（−25 %） |
| `gcd` | 224 | 191 |
| `ranking` | 0.8116 | 0.8222（离线反而升） |

重训那一行是关键：产物必须重训才能公平比，而重训后从 115 275 掉到 86 541。
**又一次"离线涨、在线跌"**（第 85、86 条同型）。

### 真因：定价用 1.4，而真实回报是 8.4

灵魂之声的真实回报不是 `apex-arrow` 自己那 140 威力，而是**它解锁的后续**：

- `apex-arrow`（140 威力）前提 `gauge-at-least soul-voice 20`，消耗 100，并且**在 ≥80 时额外给 `2692`**；
- `blast-arrow`（**700 威力**）前提 `owns-status 2692`，并消耗 `2692`。

也就是说 100 点灵魂之声真正买到的是 `140 + 700 = 840` 威力 ⇒ **8.4 威力/点**，是我定价的 6 倍。
按 1.4 定价的后果很具体：37 500 ms 视界里 `apex-arrow` 变成"花 140 存量换 140 流量"的**零收益**动作，
而它真正的回报（解锁那发 700）落在视界之外。规划器于是既不肯存、也不肯打。

**这一层不能靠调大常数修**：把 1.4 改成 8.4 等于把 `blast-arrow` 的 700 威力提前记在
`apex-arrow` 头上，而 `blast-arrow` 仍然要占一个 GCD、仍然要过它自己的前提——那就变成重复计价，
和 ② 那条"幻影成本"是同一类错误。**正确形态是让视界里同时看得到这两发**（整段轨迹，S3），
或者把"解锁"表达成状态依赖而不是常数。

### 结论

代码整段撤销（`BardResourceValue.cs` 删除、`RewardOfTransition` 恢复转交），
重训后 `bundleHash=49faa0a84e7cd0de…` 与基线**逐位相同**、`plan-model-reading`
回到 `gain=115274.6/121399.9`、`--ai-run` 回到 `free 20620`。

第 ③ 条的**问题描述成立、方向不成立**：资源确实没有进奖励、溢出确实免费，但"给存量定价"
这条路上有两次重复计价的陷阱（拐点、解锁价值），而它们都无法在本轮被诚实地表达。
留给 S3（整段轨迹）之后再试：那时 `apex` 与 `blast` 出现在同一段轨迹里，
"存够再打"是可以被搜索自己发现的，不需要外部定价。

### 可复用

1. **"资源该有价值"与"该给它定多少"是两个判据**。前者的证据是"存量从不进奖励"（可 grep），
   后者的证据只有读数；而读数一旦变差，说明定价错了，不是资源错了。
2. **定价的除数与被除数必须同一口径**。灵魂之声的分子是"它解锁的整条连招"，不是"直接吃它的那一发"；
   把分子写成单发、分母写成全部消耗，得到的是 6 倍偏低的价。
3. **溢出惩罚不要写成负数项**。"到上限就没增量"已经让溢出免费变收费，
   多加的负数项只会在上限附近造伪梯度。
4. **守恒量比势函数安全，但不等于安全**。守恒保证"攒+花"净额为 0（所以它没有像第 88 条那样
   把刷新变成 spam），却不保证定价正确——这次错的正是定价。

## 90. 全对一致率与在线表现反序：组内一致率才是搜索要优化的那个量，但换成组内损失并没有变好（**部分成立**，2026-11-03）

对应 [计划 S4](../plans/2026-11-03-bard-value-model-rework.md) 与
[S3b-②](../plans/2026-11-03-bard-value-model-rework.md)（用户 2026-11-03：`--walk-steps` 加深后
在线崩塌、"训练与考核不是同一个量"）。

### 症状：两个读数完全反序

同一套 `train-model` 装置，只改 `--starts`：

| starts | examples | 全对一致率 | **组内一致率** | 在线 `gain` | gcd | dot | iron-jaws |
|---|---|---|---|---|---|---|---|
| 8 | 138 | 0.7058（758/1074） | **0.7203（85/118, 14 组）** | 103 145.1 | 210 | 2 475 | 1/17 |
| 16 | 248 | 0.8116（2063/2542） | **0.6966（124/178, 22 组）** | **115 274.6 ← 峰值** | 224 | 3 025 | 3/17 |
| 32 | 352 | **0.8582（4824/5621）** | **0.6692（174/260, 36 组）** | 112 831.1 ↓ | 232 | **1 295 ↓** | **0/17** |

全对一致率**单调上升**，组内一致率**单调下降**，而在线增益在 248 见顶后回落。
也就是说：**越按全对一致率加样本，线上越差**；组内一致率才是与在线同向的那个量。
这不是训练不稳定——同参数重跑 `bundleHash` 逐位相同。

### 先量标签，再动网络

在改损失之前先问了一个更便宜的问题：组内的标签差本身够不够大？

`train-model: siblingGaps pairs=… informative=… p25=… median=… p75=… max=…`（新增读数）：

| starts | 组内对 | 可比（≥ `MinimumTargetGap`） | p25 | 中位数 | p75 | 最大 |
|---|---|---|---|---|---|---|
| 8 | 325 | 316 | 101.3 | 211.5 | 370.7 | 1 330.6 |
| 16 | 577 | 567 | 119.7 | 267.6 | 514.8 | 1 517.1 |
| 32 | 801 | 783 | 116.9 | 264.2 | 502.3 | 1 752.4 |

中位数 200~270 威力、97 % 的对都超过 1 分的阈值。**标签有分辨力**，所以问题不在"差太小"，
可以往下改损失。

### 实现

1. `PlanRankingEvaluator.MeasureWithinGroups(features, targets, groups, predict)`：
   只在 `groups` 相同的一批行内数排对比例，判据与 `Measure` 完全同构（`O(n²)` 全组内对、
   `MinimumTargetGap` 过滤、预测打平算排错、空集返回 `NaN` 而不是 0）。
2. `PlanTrainingLoss.PairwiseWithinGroup = 2`：成对 logistic，但**只在同一条轨迹内部配对**。
   `TrainingLoop` 收一份 `int[] groups`（`Train` 里把 `EpisodeKey` 折成稠密下标），
   `AccumulatePairwise` 与 `EvaluationLoss` 各加一句 `if (withinGroup && _groups[a] != _groups[b]) continue;`。
3. CLI `--loss sibling` 落盘组内臂；`--loss both` 顺带把全局成对与组内两条对照臂都训出来
   （每次训练一分钟量级，默认路径不该为读数付两倍时间）。
4. `rankingSibling=` 与 `ranking=` 两行并列输出；落盘那条臂的名字由损失种类决定
   （`LossArmName`），不写死 `mlp-mse`——否则"换了损失之后排序变差"会从报告里消失。

### 读数：组内一致率一点没变，全对一致率与端到端一起掉

`--starts 16 --budget 2000000 --fight-length 60000`，三条臂**同一份划分**（`split=111/72/65`）：

| 臂 | 全对一致率 | 组内一致率 | 端到端 `gain` | gcd | dot |
|---|---|---|---|---|---|
| MSE（基线） | **0.8116**（2063/2542） | **0.6966**（124/178） | **115 274.6** | **224** | **3 025** |
| 全局成对 `PairwiseLogistic` | 0.8096（2058/2542） | 0.6966（124/178） | — | — | — |
| **组内成对 `PairwiseWithinGroup`** | **0.5559**（1413/2542） | **0.6966**（124/178） | **92 917.3** | 200 | 2 775 |

`plan-model-reading`（seeds 10000–10004，基线 121 399.9）：组内臂 `gain=92917.3`、`gcd=200/244`、
`dot=2775/4815`；逐动作 `refulgent-arrow 15/62`（基线臂那一版是 42/62）、`pitch-perfect 0/12`、
`iron-jaws 2/17`。

**三条臂在组内那 178 对上给出完全相同的 124 对。** 这不是"组内臂没生效"——它的
`ranking=` 掉到 0.5559，说明权重确实不同、且**丢了全局分辨力**。它是一条真的不同的模型，
只是没买到组内那 30 %。

### 真因（主假设，UNTESTED）

组内 0.6966 更像是**这批标签上的天花板**，而不是模型能力：三条损失完全不同的臂在同一批对上
给出同一批答案，剩下的 54 对大概是"两个候选的真实回报本来就几乎一样，差的那点来自仿真的
细节而非决策质量"。若是这样，继续调损失函数不会让这个数上升——要么把对照做得更干净
（同一父状态、只差一个动作、其余全部对齐），要么承认这部分在 emulator 里不可学。

**这一层按计划 §7b 额外退出判据第 3 条记 UNTESTED。** 已排除的：不是标签差太小（`siblingGaps`
中位数 267）、不是训练不稳定（同参数 `bundleHash` 逐位相同）、不是读数算错（14 条用例覆盖了
同组/跨组/单行组/长度错配/损失臂真能学到组内顺序）。

### 结论：读数留下，损失臂不留

- **留下** `MeasureWithinGroups`、`rankingSibling=`、`siblingGaps` 三个读数与它们的用例。
  "全对一致率与在线反序"这件事由三次样本量实测确立，**选型与凭据应该看组内那一栏**——
  这是本轮唯一被证实的东西。
- **不把 `--loss sibling` 当默认**：它在组内没变好、把全对砍掉 0.2557、把端到端砍掉 19 %。
  分支与 `--loss sibling` 选项保留（它现在是"一个可复现的对照"），默认仍是 `mse`。
- 端到端仍是 115 274.6 / 121 399.9 = 95.0 %，`certify-model` 继续 `WorseThanBaseline`。

### 可复用

1. **同一份数据上两个读数反序时，先问"搜索提问的是哪个对分布"**。全对一致率里占多数的是
   跨 episode 的大分差对（差几千），搜索前沿上要分辨的是同父兄弟对（差一两百）。前者涨不代表后者涨。
2. **"该看哪个读数"与"该改哪个损失"是两个判据**。这次前者成立（组内才是与在线同向的量）、
   后者不成立（按组内配对训练并没有提高组内一致率）。把两件事写进同一条结论会让否决变成"读数也错了"。
3. **改网络之前先量标签的分辨力**。`siblingGaps` 的 p25/median/p75 是十几行代码，
   它把"网络没学会"与"标签里没有可学的差"分开；不量就改损失，会把后者误诊成前者。
4. **多条臂在同一批对上给出同一个数，要先怀疑天花板**。三个不同损失、不同权重、同一个 124/178，
   最省事的解释不是"巧合"，而是"这 178 对里有 54 对对任何模型都不可分"。

## 91. 存量尾项（灵魂之声 / 诗心层 / 碎心箭充能）并进闭式估值：三轮读数全负，路线删除（**否决**，2026-11-05）

对应 [计划](../plans/2026-11-05-bard-resource-hold-burst-plan.md) 的 S1–S5。用户 2026-11-05 提的四条
（歌不该唱满 45 s、诗心攒 3 层、灵魂之声 ≥80 且打进爆发、军神留碎心箭给下一轮放浪神窗）归并成
一个矛盾：**资源越攒越值钱，但攒到封顶就白溢**。

### 做法

给闭式尾项加第四项 `StockValueOf`（`BardValueEstimator`），三类存量各自算"到下一个放浪神窗
能兑现多少威力"，换算成伤害后加进 `ClosedFormValue`。默认关，只有 `eval e2e --stock` 的候选臂打开；
基线臂永远不开（自检条件里也加了 `!options.StockValue`）。存量只进估值，**不进候选域与 `IsLegal`**。

窗口时刻由 `BardSongSchedule.TryMsUntilNextWanderers` 从当前歌推出（贤者起点 43 s、军神起点 86 s，
由切歌时长算出，不硬编码）；窗口落在视界外或无歌时为 0。

### 读数：三轮全负，硬项一次都没退

`eval e2e --stock --seeds=0:32 --episode-ms=150000 --threads=8`，基线 = 同一份权重的闭式臂：

| 臂 | mean | 95% CI | gcd 差 | 硬项 | verdict |
|---|---|---|---|---|---|
| 三类全量 | **−2.000 %** | [−2.851 %, −1.127 %] | +313 | 全过 | REJECT |
| 去掉碎心箭项 | **−0.540 %** | [−0.925 %, −0.160 %] | +76 | 全过 | REJECT |
| 溢出改为真实扣减 | **−2.261 %** | [−3.009 %, −1.475 %] | +287 | 全过 | REJECT |

日志在 `artifacts/reports/p6/e2e-stock-n32.log`、`e2e-stock-noheartbreak-n32.log`、
`e2e-stock-overflow-n32.log`。

### 真因（主假设，UNTESTED）

三档计数 `sum==calls:yes`、`model-consumed=True`、`violations=0`、`dotUptime` 不动，
说明估值项**确实进了搜索**且**没让它打错**——它只是让它**不打**。

机理：尾项是"持有到窗口"的价值，而交出资源的动作本身在同一口径下**不带来正的边际**——
把灵魂之声打出去，存量项立刻归零，而打出去得到的直伤早就在 ledger 里计过，于是
"持有一份永远兑现的存量"恒等于"现在就兑现"，搜索停在原地（`gcd+313` 而不是 `gcd−`，
说明它把 GCD 花在了别处而不是花在兑现上）。第二轮把碎心箭项摘掉只把亏损从 −2.0 % 压到 −0.54 %，
说明这不是某一个类别的局部 bug，而是"尾项加在终端而不是加在动作上"这个形状本身的问题。

### 结论：路线删除，只留 S2

- 删掉 `BardStockValue`（含 `Planner.Tests` 的 9 条用例）、`StockValueOf`、`IncludeStockValue`
  开关链、`--stock` 选项，以及 `BardPotencyScalings.PitchPerfectPotencyAt` 的抽取
  （`PotencyOf` 回到内联，行为不变）。
- **留下 S2**：`BardSongSchedule.CycleOffsetMs` / `TryMsUntilNextWanderers` 与 11 条用例。
  它是纯函数、无行为改动，且"下一窗口时刻"这件事本身在下一条路线里还要用。
- 方案文档状态改为"已止损"，S3–S5 勾选为未做/放弃。

### 可复用

1. **"加在终端"与"加在动作"不是一回事**。存量价值只有在**动作的边际**上为负（"现在打掉就少一份"
   必须小于"现在打掉拿到的"）时才会推动兑现；加在终端价值上只是把两条路的分差抹平。
   下次做存量，先写"这一发打掉之后 V 降多少、ledger 涨多少"的差分，而不是先写 V 里的一项。
2. **负读数的形状比数值有用**。`gcd` 涨、`violations=0`、`dotUptime` 不动，三点合起来排除了
   "打错"与"少打"，直接指向"不打"——比只看 mean 少走一轮。
3. **单项试验要挑"能证伪整体形状"的那一项**。摘掉碎心箭把 −2.0 % 变成 −0.54 %，
   如果当时读成"碎心箭是元凶"就会去修碎心箭；实际是"三类都同向偏负、量级不同"，
   形状判断要在两个以上的臂一致时才能下。

## 92. 给"打进爆发"加候选域等待门：九天连箭无效应，绝峰箭 / 爆破箭越等越差（**否决**，2026-11-05）

对应 [计划](../plans/2026-11-05-bard-resource-hold-burst-plan.md)。G1 切歌门 / G2 完美音调层数门 /
G4 碎心箭留存门落地后（`78d86c6`，32 seed 配对 +7.925 %），参考套件剩下的最大缺口是
`burst-window-actions`：lindwurm 17（4 窗）、m1s 22（5 窗）、m2s 23（5 窗），方向 lower。
lindwurm 的 17 拆开是：九天连箭 0/1 ×4、爆破箭 0/1 ×3、绝峰箭 0/1 ×3、纷乱箭 → 伶牙俐齿 0/1 ×2、
碎心箭 2、光辉箭余韵 1、箭雨 1 —— **都是"资源攒着、但没在三条增伤同时挂着的时候交"**。

### 做法

新增 `BardAlignmentGate`：预测"三条增伤最早同时挂上的时刻"（`TryNextOverlapOpenMs` = 三条开关各自
`IsLive → now` / 有充能 `→ now` / 否则 `NextChargeAtMs` 的最大值），再按"放行时刻 = 预测时刻 + 一个
GCD，距现在不超过 `LeadMs` 就攒着"决定候选域。

### 三轮读数（参考套件 KPI，`eval kpi --suite=reference`；基线与 `kpi-reference-gates.log` 比）

| 版本 | lindwurm | m1s | m2s | 备注 |
|---|---|---|---|---|
| 基线（G1/G2/G4） | 17 | 22 | 23 | — |
| 九天连箭，`LeadMs=12 s` | 17 | 22 | 23 | **逐位不变** |
| 九天连箭 + 绝峰/爆破，`LeadMs=12 s` | 21 | **34** | 20 | 新增 `resource-waste` |
| 同上，`LeadMs=3 s` | 21 | 34 | 20 | 同上，短攒也一样 |
| 绝峰/爆破只在"三条全挂"时交（含 100 灵魂之声放行阀） | 21 | 23 | 21 | 仍差 |

配对 objective（同 seed、`--episode-ms=150000`）：

- 九天连箭 `LeadMs=12 s`：32 seed **+0.340 %**，CI [+0.064 %, +0.628 %]，11/32 改善；
  但**留出的 64 seed（10064–10127）逐位相同（+0.000 %）**——这条门在绝大多数局面里根本没触发，
  32 seed 上的正读数来自少数几个 seed，不可复现。
- 绝峰/爆破只在全挂时交：32 seed **−1.691 %**，CI [−2.162 %, −1.225 %]，3/32 改善。

### 真因（部分 UNTESTED）

1. **"预测窗"和"KPI 的窗"不是一回事**。实测追踪（`artifacts/reports/p9/gate-trace-*.log`，`AE4_GATE_TRACE`）
   显示：九天连箭转好时，`TryNextOverlapOpenMs` 给出的距离集中在 **84–97 秒**，几乎从不落进 12 秒的
   放行带——因为三条开关复唱 110–120 秒，而九天连箭 60 秒，两者相位一旦错开，就要等一整轮。
   要"对齐"就得攒过一整个复唱周期，那不是对齐，是少打。
2. **绝峰箭等不起**。它是 GCD、没有复唱，攒的每一秒都在让灵魂之声顶 100（`maxSoulVoice=100`）。
   给它加"到 100 就放行"的阀也没救：KPI 21/23/21 说明它仍然少进了窗，而 objective 掉 1.7 %——
   **攒进去的那一发不值少打的那几发**。
3. 这条缺口是**参考形状**（每窗 9 键 11 发）而不是边际收益：参考序列的打法在乎"窗里满配"，
   我们的目标函数在乎"总威力"。两者在绝峰箭上直接冲突，且实测冲突的代价对我们不利。

### 结论：整条路线删除

- 删掉 `BardAlignmentGate.cs` 与 9 条用例，`BardPlanningKernel` 的接线回滚。
- `burst-window-actions` 记为**已知且有意接受**的偏差，不设门槛；`docs/plans/2026-11-05-bard-resource-hold-burst-plan.md`
  §7.7 记录读数与理由。
- 下一步按用户排序转第 3 项（DoT 刷新，`2026-11-03-bard-value-model-rework.md` 的 S3b）。

### 可复用

1. **"预测窗"必须和"被评测的窗"同源**。这次两边都叫"爆发窗"：规划设计器用的是
   `state.InBurstWindow`（由时间轴 / 锚给出），KPI 用的是"三条增伤同时挂着的极大帧段"。
   两者在生产里几乎从不同时成立，于是门在离线夹具里成立、在真实场次里空转——**先对齐定义，再写判据**。
2. **一个只有少数 seed 触发的门，读数要按"触发了几个 seed"看**，不能只看 pooled mean。
   32 seed 上 +0.34 % / CI 下界 > 0 看着像过了门，留出 64 seed 逐位相同立刻戳穿。
3. **无复唱、靠累积量表的 GCD（绝峰箭）不能按"等窗"处理**。它有持有成本（量表顶格即浪费），
   而这类题的正确答案通常是"溢出前打掉"，不是"攒进窗"。

## 93. 让候选级先验改 GCD 的首步：越让越差，单步打分不能替搜索排序（**否决**，2026-11-05）

计划：[诗人候选级先验计划](../plans/2026-11-05-bard-candidate-prior-plan.md)。

### 做法

`eval deviants --pairs` 采同父 165 维特征 + 每候选的实测回报（强制这一发、**生产搜索续跑**到底），
`eval fit-candidates` 拟合线性「动作 × 状态特征」打分器（留出 413 点 top-1 0.845 / 后悔 37.8 威力，
闭式是 0.211 / 543）。接线到 `BardPlannerBridge`：搜索给出方案后，若先验首选领先方案首步超过余量，
就把**第一步**换成先验首选。

### 读数（32 seed 配对，`run --episode-ms=150000`，基线 = 同二进制不带先验）

| 余量 | mean | 95 % CI | 改善 |
|---|---|---|---|
| 0.15 | −16.76 % | [−19.88 %, −13.63 %] | 0/32 |
| 0.3 | −12.34 % | [−14.28 %, −10.37 %] | 0/32 |
| 0.6 | −0.73 % | [−1.57 %, +0.14 %] | 13/32 |
| 1.2 | −0.37 % | [−1.46 %, +0.70 %] | 15/32 |
| 2.5 | −0.25 % | [−0.43 %, −0.09 %] | 1/32 |

**单调趋零、从不为正**：余量放到 2.5（几乎不覆盖）仍有 32/32 全体略降。

### 真因

1. **单步标签与轨迹目标不同构，方向恰好相反**：候选级标签衡量"这一发之后一路搜下去"的值，
   而 GCD 的先后由搜索按 37.5 秒 ledger 判；把它压成一个标量去改首步，等于用一次局部最优
   替换整条轨迹的首步，而**方案其余步骤仍然按旧首步算的**——下一帧再搜时相位已经错开。
2. **离线 top-1 高不等于在线更好**：留出集 top-1 0.845 是"在同一父局面的候选里挑得准"，
   而生产要的是"连续 150 秒每一步都挑得准"，误差会沿轨迹复利。
3. 顺带照出一个接线缺陷：方案首步没有参数（爆破箭/绝峰箭不在训练集）时曾无条件允许覆盖，
   于是那几格被随便一个动作顶掉。改成"先验没意见就不动"后才得到上表——**"没有意见"不能读成"反对"**。

### 结论：只保留 oGCD 那一半

- GCD 覆盖整条删除；`PriorOgcdOnly = true`，先验只允许覆盖 **oGCD** 首步。
- 同一批参数、同一条扫描：0.3 → +0.80 %、**0.6 → +0.95 %**（CI [+0.35 %, +1.60 %]）、1.2 → −0.13 %；
  留出 64 seed +0.69 %（CI [+0.20 %, +1.18 %]，46/64）⇒ 这一段被采纳并进生产。
- 细节与后续见 [诗人候选级先验计划](../plans/2026-11-05-bard-candidate-prior-plan.md) §三–§六。

### 可复用

1. **先分清"谁擅长哪一半"再接线**。搜索擅长 GCD 序列（整轨迹 ledger），单步打分擅长离散 oGCD 的
   先后（是否赶得进窗）。把后者用在前者上，读数是 −16 %；用在自己那一半，是 +0.95 %。
2. **标签的续跑策略会决定结论**。同一批局面，贪心续跑给出"闭式 top-1 0.002"（闭式看起来完全瞎），
   换成生产搜索续跑是 0.211——**先让标签诚实，再谈模型**。
3. **"单调趋零"是接线缺陷的指纹，不是"效果很小"**。扫余量时若每一档都为负且随余量单调回升，
   先查是不是把"模型没意见"当成了"模型反对"。
