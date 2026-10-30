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

§19.3 的教训是"症状对、方向错"，但当时留了一个没验证的假设：重放整场只用一个**中位数** GCD（MedianGcd，FidelityFightRunner.cs:982），而语料里 GCD 间隔的离散度是实测的（eference-101，n=4306：`min=2036 p10=2095 p50=2494 p90=2539 max=3965`，p90−p10 = 444 ms）。既然有 58 发绝峰箭被"当前不就绪"拒掉，很自然会想：固定 GCD 让重放的整体节奏偏了，补上真实的逐发间隔就能救回来。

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

计划 `docs/plans/2026-10-30-bard-top20-refactor-review.md:524` 记的缺口是"**方案源本身仍未接线**"：`BardPlannerBridge.AdvanceThroughOneEvent` 拿 `RunPlannerLoop` 跑了一步，却把它交出的 `next` 无条件丢弃，于是缓存里的方案只用来给首动作签 token，游标一步都不前进。看起来是一处 `if` 的事，试完发现不是。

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