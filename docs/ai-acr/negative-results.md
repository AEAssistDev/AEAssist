> 回答什么问题 / 读者 / 不回答什么：回答哪些方向试过、读数是多少、为什么不再试；读者是准备提新方案或调参的人；不回答现行实现（见 [decision-path.md](decision-path.md)）与当前读数（见 [readings.md](readings.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：这些方向已被实测排除，不再重试；每条只留「假设 / 读数 / 结论 / 出处」，过程与中间表在 `docs/archive/plans/`（非现行）。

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
- **处置（按计划 D3 中止条款）**：**不接默认路径**，默认叶子回到「只算 DoT 的终值」。实现保留为 `--prices` opt-in（默认 null，读数逐字节不变），`prices.json` 与 fit 报告留在 `artifacts/prices/` 作为复现证据；`pricesHash = 2508d3f2…`。下一轮若再试，先去掉 DoT 双计、把窗口价换成策略可观测的特征。
- **出处**：2026-10-26 本机；`artifacts/prices/{prices.json,fit.json,fit.md}`；读数见 [readings.md](readings.md) 的「D3 影子价格」。

## 16. D4 的诱导策略两轮都掉分：状态 `V` 合并 −6.9 %，逐动作 `Q` 合并 −6.6 %

- **假设**：44 个特征 + 拟合值迭代学出的 `V(s)` 作为叶子（`Damage + V(s)`）能拿到 D0 一步改进的 ≥80 %。
- **方法**：`eval utility`，训练族 11 场 500 个决策状态 / 3 222 条转移 / 3 131 场 MC 续跑（三道候选资格门关闭）；`V_0 = max_a Q^π(s,a)`（ceiling 续跑，r² 0.9717）；FVI 用分区岭回归、留出 Bellman 残差首降即停（第 4 轮 170 437）。
- **读数**：诱导策略 free **−5.258 %**（DoT 55.78 %）、lindwurm **−9.324 %**（DoT 34.27 %）、合并 **−6.912 %**；配对 seed ci95 [−1 115.6, −786.4]；`eval --suite=selection --utility` −5.79 %。判据①②③全不成立。**两次全轮读数不同**：另一次运行（当前 `artifacts/utility/`，`utilityHash` 0704244f…）给出 **−5.021 %**、DoT 76.9 / 63.3 %；原因未定，这两个数都按「一次运行」引用，不当基线。**不要把它当成"流水线不确定"**：2026-10-26 用四种配置（含 MC 500、FVI 10 轮、workers 1 与 20）各跑 2–3 次，`utilityHash` 全部逐位相同（读数见 [readings.md](readings.md)「可复现性复核」）；此后 `fit.json` 的 `dataset` 块记录采样参数，两份 fit 那一块不同就不可比。
- **结论**：**不是样本量**。V 的**水平**被时间特征吸收（elapsed +153 996、fightRemaining +126 534），分区投影后 DoT 剩余系数仍为负（caustic −2 170、storm −729），叶子惩罚补 DoT → DoT 覆盖崩 → 伤害掉。根因是「拟合 V 的水平 + 资源项与时间强共线」的**目标形式**；满轮约 3× 状态（外推 ≈1.38 h），同形式不会翻盘。
- **处置**：按计划 D4 中止——**保留 D0 一步续跑做离线测量，热路径维持现行搜索**；`--utility` 保持 opt-in（默认 null，selection 逐字节 29 058.59）。下一轮若再试，先改目标形式（学 `A(s,a)=Q−V` 或对资源项加单调约束），而不是加样本。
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