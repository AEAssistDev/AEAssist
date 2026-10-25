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
- **出处**：`docs/archive/plans/2026-10-24-model-first-refactor.md` §8；训练器 `intent-match` 的 LCS 只作诊断。
- **处置**：不设门；报告里并列 `fixed` / `aligned-windows` 两套口径。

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
  - 单维不动的那些照旧不动：`DotRefreshWindowMs` 四档全同分（它只有诊断与 `Experimental/` 消费者）；`ApexHoldForWindowMs` / `PitchPerfectSlackMs` / `WindowGateLeadMs` / 两个溢出价 大多不动（边界条件，与 §-单维探针一致）。`OgcdSetBranches` 是唯一有强信号的维：1 → 20 651.03（−28.9 %）、2 → 28 969.55（−0.31 %），说明"每槽最多 2 发"的分支真的有用。
- **结论**：训练族的 +0.22 % 落在 0.3 % 噪声线内，尺子上是 −0.1 %，留出轴 `mix7` 越了 −0.5 % 的门 ⇒ **不采纳**。与 §7 的单维扫描一致：这十维里没有可测的杠杆，坐标搜索只是把训练族的噪声拟进去了。
- **出处**：2026-10-25 本机；构建为当日 S8 读数；候选基因组 `artifacts/bard-ai/s7-genome.json`、显式先验 `artifacts/bard-ai/s7-prior.json`、逐候选读数 `artifacts/tmp/s7-coordinate.csv`、脚本 `artifacts/tmp/s7-coordinate.ps1`（都在 gitignored 的 `artifacts/` 下）。
- **处置**：**默认保持 `BardTuning.Prior`**。十维继续只作"接线证据"（[readings.md](readings.md) 的单维探针）；要再试必须先换搜索目标或换尺子，不能在同一把尺子上把 +0.2 % 当收益。

## 13. B6 事件级保真度：世界重放达不到日志（不成立；`deployable` 保持 false）

- **假设**：把 FFLogs 的动作序列强制重放进模拟世界，cast 能按 ±100 ms 对齐到 ≥99%，DoT 跳能按 ±1 跳/±100 ms 对齐到 ≥95%，于是世界可以被当作训练与决策的可信来源。
- **方法**：`fidelity --fight=lindwurm`，20 份 parse；直接驱动世界（不经 `CombatScheduler`），按记录时刻提交、不排队/不重试，喂入本 parse 的 GCD 与 `ProcScriptDeriver` 派生的 proc 脚本；100 ms 与 20 ms 两档步长；比对 cast / DoT tick / 伤害离散度（buff 未测）。
- **读数**：cast **76.0%**（4 518/5 943，100/20 ms 相同）< 阈值 99%；DoT **26.8%**（1 307/4 876）< 阈值 95%，世界只有 1 601 跳（日志 4 876）；伤害逐 parse 离散度 24.2%（过）；buff **未测**。首份 parse 对账：DoT 施加/刷新 accepted，但世界只有 **15 跳/状态**（恰好一个 45 s 周期）；cast 拒绝集中在「不就绪」与 Refulgent Arrow 前提。
- **结论（2026-10-26 探针后）**：差距不在缺输入（GCD 与 proc 脚本都喂了、率没变）。DoT 覆灭的链条已定位：首份 parse 的 Iron Jaws 记录在 20 731 ms，世界此时 GCD `ready=20 732`（**早 1 ms**），`TryUseAction` 判「当前不就绪」→ 1200/1201 在 45 s 后过期 → 63 344 ms 再刷时 `RefreshOnly` 为 false → 后段全失（15 跳/状态 vs 日志 123/124）。**DoT 不是独立的时钟 bug**；26.8 % 是「测量臂没有 500 ms 输入队列」的产物——真机的队列会吸收这 1 ms。cast 76.0 % 同理是 no-queue/no-lock 的下界（1 048/1 542 拒绝是「不就绪」，427 是前提/资产差异）；**即使所有 not-ready 都算接受，上限 92.75 % 仍 < 99 %，B6 不通过不变**。下一步先修测量臂（500 ms 队列或 retry-until-ready）再重跑，再决定是否做世界时序 overhaul。
- **处置**：按计划 B6「中止与回滚」——停在第 5 步，只出研究报告，**不翻 `deployable`**，B7 与依赖 B6 的 C/D/E 不推进；未放宽窗口/阈值。解除二选一：① 世界时序保真度 overhaul（oGCD 锁内接受、GCD/技能速度逐动作、DoT 刷新语义）；② owner 依据本轮证据重新校准 B6 阈值（含 buff 未测是否计入）。
- **出处**：2026-10-26 本机；commit `c0ad1be`；报告 `artifacts/reports/fidelity/lindwurm.json`；读数见 [readings.md](readings.md) 的「B6 事件级保真度」。
