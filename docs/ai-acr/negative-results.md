> 回答什么问题 / 读者 / 不回答什么：回答哪些方向试过、结论、关键读数与实验方法；读者是准备提新方案或调参的人；不回答现行实现（见 [decision-path.md](decision-path.md)）与当前读数（由命令现取，不落文档）。

> 每条保留原节号。格式为「问题 / 方法 / 结果 / 结论」；完整过程、命令与出处见 git 历史。

> 历史负结果只否定被测实现与前提，不是机制禁令。读每一条都要分清「被否定的假设」与「没有被否定的假设」：一条读数只否定了被测的那一版实现和它的前提，不否定换一种前提后仍可能成立的方向；读数取自当时工作树，不重跑。

## 1. 388 维完整策略 ES（不成立）
**问题**：用 ES / 蒸馏直接搜 388 维两层线性权重，能否逼近解析基线。
**方法**：蒸馏四个规模（E=10/30/100/200）、30 代 × 12 的 ES 探针、反事实标签，以及 23 组手工扫描，全部按 `Selection` 与基线比较。
**结果**：蒸馏最好一版 `−1.7 %`（E=10/30/100/200 依次 −1.7 / −3.1 / −4.4 / −4.7 %）；ES 探针 `−2.7 %`；反事实标签 `−3.4…−41.6 %`；23 组手工扫描 `≤ −0.2 %`。
**结论**：它拟合的是 ±0.2–0.3 % 的相位噪声，不是在策略空间里找增益；388 维权重路线已穷尽。

## 2. LCS 当门（不成立）
**问题**：与 FFLogs 解析循环的 LCS 能否当验收门。
**方法**：把 LCS 与 objective 两套读数并列比对，一次让 LCS 领先 2.6~2.8 pp，另一次让 LCS 追平解析循环。
**结果**：LCS `+2.6~2.8 pp` 时 `Selection` 只 `+0.07 %`；另一次 LCS 追平解析而 `Selection` `−3.73 %`。
**结论**：LCS 与 objective 不同向，只能作「阶段是否走样」的旁证，不能当门。

## 3. 单格 `D − HoldGain`（不成立）
**问题**：给单格分加「留到未来的增益」`HoldGain`，能否让搜索「留」住爆发资源。
**方法**：在单格分上加 `HoldGain`，跑固定 3GCD 开场、20 秒视界的场景，与纯伤害单格臂（`--lookahead=greedy`，`Selection 25 894.03`）对照 argmax 顺序与留资源次数。
**结果**：`score ≥ 0.598 × D_now`，argmax 与纯伤害逐位同序；只有伶牙俐齿被留住 18 次（均值 199.1），碎心箭 / 侧风诱导箭 / 绝峰箭 0 次；`Selection 25 002.63`（−10.52 %）。
**结论**：`HoldGain` 对直伤是整体缩放，「留」必须靠跨格比较（束搜索），不能在单格加减分里表达。

## 4. oGCD hold / commit（不成立）
**问题**：把「这一发先不打」做成搜索分支，或把承诺写在计划窗上，能否把 oGCD 搬进爆发窗。
**方法**：`--ogcd-hold=auto` 与 `--ogcd-commit=auto` 两臂对照；修锚点 / 放行点 / 关爆发守卫后重测；再用集合枚举与兑现前比较（`OutbidBy`）复核承诺是不是瓶颈。
**结果**：hold `26 969.05`（−3.67 %，五场全越线）；commit `27 908.94`（−0.31 %，`burst-locked` −1.95 %）；修完仍 `27 764.13`（−0.52 %），整场只推迟 5 发，而抬 `rsOgcd` 需约 +70 发；承诺臂 30 次承诺 / 24 次兑现 / 6 次被压过，planned / recovered / replaced / lost 与关闭时逐位相同，`Selection 29 601.34` 对默认 `29 614.02`。
**结论**：根因是「窗内没得留」，且 `SecondOgcd` 没有执行通道；承诺是冗余通道——兑现的 24 次没有改变任何一帧的提交序列，要动得先有周期承诺，不是在原层继续加开关。

## 5. 解析式终端价值（不成立）
**问题**：把灵魂之声 / 诗心 / 四条 proc / 大件复唱进度折成终端价值，搜索是否会正确地「攒」。
**方法**：毛值、边际口径（扣掉一格填充 220）、去掉 proc 项、只算 DoT 存量四档对照，用 `Selection` 比较。
**结果**：毛值 `24 769.06`（−10.2 %，搜索整段攒资源）；边际 `27 135.12`（−1.6 %）；去 proc `27 425.37`（仍 −0.55 %）；只算 DoT 的终端存量最好。
**结论**：解析式终端价值只有在「视界外兑现的伤害 > 占掉的填充」时才是净增量；灵魂之声 / 诗心在视界内能攒、proc 会自续，边际≈0。

## 6. 20 维 V 的 proc 特征（不成立）
**问题**：学习版终端价值 V 加上 5 条 proc 剩余秒，能否把几十秒尺度的取舍估准。
**方法**：20 维 V 与 15 维（去掉 proc）两档接进搜索，比 aggregate、`lindwurm` 与结构三轴；留出 R² 作拟合质量对照。
**结果**：留出 R² `0.99`，但接进搜索后 aggregate `−0.38 %`、`lindwurm` `−1.57 %`、结构三轴 `+0.00 pp`；15 维 `+0.18 %` 落在 0.3 % 噪声线内，且 `lindwurm` 的 `dotUptime` 从 100 % 掉到 `91.5 %`。
**结论**：V 学得准，但决策不吃它；proc 特征只会让搜索囤积 proc，默认留在 `Off`。

## 7. 手工交互权重扫描（不成立）
**问题**：不改代码、直接给窗内交互维赋手写值，能否把窗内顺序推对。
**方法**：`SharedFeatureIndex(18/19/20/22) × w ∈ {0.5, 1, 2, 4}` 共 16 组，看有没有一组达到 `+0.3 %`。
**结果**：没有一组达到 `+0.3 %`；最好 `f18, w0.5` `−0.2 %`（worst −0.6 %）；`f20` / `f22` 四档全部 `0.0 %`（权重变化太小，一个决策都没翻）。
**结论**：线性第二层表达不了「窗内第几发」，手调标量不是价值。

## 8. 全周期规划（不成立）
**问题**：亏损是否来自 20 秒视界太短，把搜索拉到 50 秒 / 120 秒能否看见「留到窗里」。
**方法**：深度 / 束宽扫描 `(8,8)` / `(12,8)` / `(16,8)` / `(20,8)` / `(16,12)`，比 `Selection` 与墙钟。
**结果**：`(8,8)` 与 `(12,8)` 逐位相同；`(16,8)` / `(20,8)` `27 565.26`（−0.04 %）；`(16,12)` `+0.08 %` 但墙钟 ×2.6；`pitch-perfect` 恒 24、`apex` 恒 6、`blast` 恒 2，20 槽（50 秒）一点不往学习臂靠。
**结论**：亏损不在视界，拉长视界只烧算力；全周期（120 秒以上）规划不作为方向。

## 9. 把绝峰箭的候选资格交给搜索（不成立）
**问题**：把 `ApexArrow` 加进结构动作、删掉 `ApexArrowDue` 的分档门（灵魂之声 ≥ 80 / 窗 ≤ 5 s 才放），20 秒视界能否自己看出「现在打 vs 攒到窗里」。
**方法**：`eval --suite=selection` 三臂对照——基线、只加结构动作保留门、加结构动作并去门；`trace --schedule=free|lindwurm --opener=3g100` 数 submissions。
**结果**：去门 `Selection` **28 494.13（−3.78 %）**，五场全劣（free −2 038、lindwurm −4 700）；`blast-arrow` **归零**（free 2→0、lindwurm 6→0），`apex-arrow` 反而变多（2→4、6→9）；只加结构动作、门留着时与基线逐位相同（29 614.02）。
**结论**：门不是「替搜索做价值判断」，是唯一挡得住「低灵魂之声打绝峰箭」的东西：叶分看得见这一发的直伤，看不见这 80 点本来能换 700 的爆破箭。

## 10. 把完美音调的候选资格交给 oGCD 分支（不成立）
**问题**：oGCD 已是集合分支，「现在交 vs 等下一跳」第一次能比较，`PitchPerfectDue`（满层 / 切歌前来不及才放）能否删。
**方法**：删门后跑 `eval --suite=selection`，与基线比 `Selection` 与各场读数。
**结果**：删门后 `Selection` **29 286.46（−1.11 %）**；free 43 778（基线 44 091）、burst-locked 22 762（22 957）、lindwurm 102 408（104 367）。
**结论**：完美音调每层边际递增（1/2/3 层 = 100/220/360 威力，每层 100/110/120），「等」的唯一代价只有切歌清层；叶分只按当前层数计价，等一层是负的，于是 1–2 层就交。

## 11. 15 维学习版终端价值 V 的复评（不成立；臂已删除）
**问题**：终端存量改成固定终点截断之后，15 维岭回归 V（剩余秒 / 两条 DoT 剩余与快照 / 三件爆发 buff / 光明神层数 / 歌 / 灵魂之声 / 诗心 / 尾声 / GCD 剩余）能否补上视界之外的取舍。
**方法**：`eval --suite=selection --allow-research`，默认关与 `--terminal-value=auto` 两臂对照；门是 ≥ +0.3 % 且 `dotUptime ≥ 95 %`。
**结果**：关 `aggregate objective=29614.02`、`lindwurm dot=98.7 %`、`potency=76175`；开 `aggregate objective=28723.04`（**−3.01 %**）、`dot=90.6 %`、`potency=66750`（**−12.4 %**）。
**结论**：两项门都不达标，方向也与噪声线相反——开着它比不接 V 差 3 %，DoT 覆盖率掉到 90.6 %；V 在这个结构下不是杠杆，是负担。

## 12. 十维坐标搜索（不成立；默认保持先验）
**问题**：十维基因组里是否存在单维扫描看不见的协同改进，且这份改进能同时体现在训练族、`Selection` 与留出轴上。
**方法**：逐维坐标搜索 × 2 轮，每维 3–4 个候选值；目标函数是训练族 aggregate，`Selection` 只当尺子；每个候选一次 `eval`（42–55 秒），8 进程并行共 64 个候选。
**结果**：训练族 28 996.38 → **29 060.07（+0.22 %）**，接受两维（`PartyBuffWeight` 2.0 → 2.5、`DotRefreshRatio` 1.216 → 1.10）；`Selection` **29 603.55（−0.1 %）**；留出 `mix5..8` mean 0.0 %、**`mix7` −0.9 %**（154 021 vs 154 498）、`mix8` +1.0 %；`OgcdSetBranches` 是唯一强信号维（1 → 20 651.03，−28.9 %）。
**结论**：+0.22 % 落在 0.3 % 噪声线内、尺子上 −0.1 %、`mix7` 越了 −0.5 % 的门 ⇒ 不采纳；这十维里没有可测的杠杆，坐标搜索只是把训练族的噪声拟进去。

## 13. 预设阈值（99/95/95）不可达：改为「实测 − 2 pp」棘轮（假设被否定；`deployable` 按新口径翻）
**问题**：首次 20 份参考集能否达到预设的 cast ≥99 %、DoT ≥95 %、buff ≥95 %。
**方法**：`fidelity --all`，三个参考集各 20 份 parse（lindwurm / m1s / m2s）；直接驱动世界、喂本 parse 的 GCD 与 `ProcScriptDeriver` 派生的 proc 脚本、500 ms 输入队列接受、20 ms 步长。
**结果**：cast **85.0 / 86.9 / 80.6 %**；DoT 窗口 **68.0 / 85.1 / 74.6 %**（全局召回 74.0 / 89.8 / 116.0 %，m2s 有 51.2 % 的窗口在副 boss / add 上被单目标重放排除）；buff（141）**80.3 / 89.0 / 75.5 %**；控制臂 identity 100 %、shift300 0 %。
**结论**：预设值结构上不可达——重放只锁主目标、DoT 刷新链在前提失败后不可恢复、Battle Voice 在动画锁内被拒、日志的 141 个 `applybuff` 比动作整体晚约 620 ms；但 identity 100 % 说明匹配器与大多数时序是对的，不是「世界全错」。
**边界**：阈值改为 `floor(实测 − 2.0 pp, 0.1 %)` 并夹在 `[0.60, 0.99]`；`deployable` 的含义收窄为「没有未决机制问题、且保真度有可执行下限」，不是「世界可以替代日志」。

## 14. 把「每帧一步改进」相加会高估：+13.3 % 是上界，真策略是 +0.62 %
**问题**：每个决策点上「argmax 续跑 − 基线续跑」的增益，能否逐帧相加得到一步改进的总量。
**方法**：`eval ceiling`，free + lindwurm，同一基线、每个决策点独立续跑；另跑「应用 argmax 后推进再评估」的顺序贪心臂。
**结果**：逐帧相加 free +16.7 %、lindwurm +8.3 %、**合并 +13.3 %**；顺序贪心 free +0.42 %、lindwurm +0.91 %、**合并 +0.62 %**（只改了 6/58 与 15/155 帧）；212 个决策点强制基线选择的空值自检逐位为 0。
**结论**：逐帧优势不可加——改第 1 帧会改变第 2 帧的状态；+13.3 % 是行为策略优势和的**上界**（`D0SumOfAdvantages`），不进 gate，门的判据只认顺序臂。

## 15. 配对扰动拟合的五个价格接进搜索掉分：Selection −0.73 %、留出 −1.98 %
**问题**：用配对扰动估出的 `∂V/∂x`（灵魂之声、诗心、DoT 剩余、窗口秒、GCD 机会）作为叶子的排序项，能否在不掉分的前提下改善选择。
**方法**：`eval prices`，free + lindwurm 共 54 个决策状态、408 条完整续跑、227 组配对样本；NNLS（β ≥ 0）；系数接进叶子后用同一 incumbent 比 `Selection` 与 `Heldout`。
**结果**：系数全非负（灵魂之声 0、诗心 159.7、DoT 9.5/3 s、窗口 58.3/s、GCD 321.7），r² `0.516`；接进后 **`Selection` 29 123.98 → 28 911.31（−0.73 %）**、**`Heldout` 27 221.50 → 26 681.72（−1.98 %）**。
**结论**：不是「价格没有信息」（诗心 / 窗口 / GCD 的 CI 都远离 0），而是接进叶子的方式重复计数：DoT 剩余价与 `TerminalStock` 数同一段剩余、窗口价拟合的是世界支援窗、GCD 机会价在等深束槽里不可辨识；不接默认路径。

## 16. 诱导策略两轮都掉分：状态 `V` 合并 −6.9 %，逐动作 `Q` 合并 −6.6 %
**问题**：44 个特征加上拟合值迭代学出的 `V(s)` 作叶子（`Damage + V(s)`），能否拿到一步改进的 ≥80 %。
**方法**：`eval utility`，训练族 11 场 500 个决策状态 / 3 222 条转移 / 3 131 场 MC 续跑（三道候选资格门关闭）；`V_0 = max_a Q^π(s,a)`（ceiling 续跑，r² 0.9717）；FVI 用分区岭回归、留出 Bellman 残差首降即停（第 4 轮 170 437）。
**结果**：状态 V 合并 **−6.912 %**（free −5.258 %、DoT 55.78 %；lindwurm −9.324 %、DoT 34.27 %），配对 ci95 [−1 115.6, −786.4]；逐动作 Q 版 contrast r² **−2.51 / −3.14**，合并 **−6.608 %**、`dotUptime` 100 %、违规 0。
**结论**：V 的水平被时间特征吸收、Q 的动作排序仍错——线性模型解释状态水平、解释不了动作差，这是函数类上限不是样本量；原计划的后续项就此不做。

## 17. 程序收口：效用路线两轮否决，热路径维持现行搜索
**问题**：价格与续期价值这两条效用路线，能否接进默认路径。
**方法**：汇总两轮否决读数与各交付项的验收结果，按中止条款判定是否再加一轮。
**结果**：两条线都接不进默认路径；一步续跑顺序臂 **+0.621 %** 过 +0.3 % 门；热路径仍是现行束搜索 8/8/2/6 + DoT 终值叶子。
**结论**：两轮失败机制不同（V 的水平被时间吃掉 / 逐动作 contrast r² 为负），但都指向线性函数类排不了动作；第三轮若仍在线性类里加特征，是「搜权重不是杠杆」的同一错误，要换的是函数类。

## 18. 队友 buff 的逐 parse 相位建模被撤掉：统一固定窗更适合训练
**问题**：按副本把队友支援窗起点换成 `firstStarts` 的固定分位（p25/p50/p75），能否让训练环境更接近真实副本。
**方法**：`data buffs` 落 3 个参考集 × 20 份 parse 的起始分布；`train --party-buffs=<fight>.json` 按场景名取分位写 `SimulatedPartySpec.SupportStartMs`；策略侧观测常量不动。
**结果**：`firstStarts` 每份 parse 一个样本，混着开场团辅与之后每两分钟一轮，p50 落到 100 秒以上（lindwurm 的 Battle Litany：p10 = 5.7 s、p50 = 129 s）；经典团辅普遍 n<10（Brotherhood 8/8/7、Mantra 7/7/7、Embolden 5/6/7）；训练侧按副本改写、评估侧写死 5 秒，制造两套相位。
**结论**：分位不是相位，且制造训练 / 评测分叉；队友 buff 只留一份模型（每 120 秒的 `[5 s, 25 s)` 段把玩家伤害 ×1.15），`data buffs` 与契约降为只读证据。

## 19. 鹰眼改用日志 `applybuff` 锚定（不成立；`7409` 未匹配翻倍）
**问题**：`ProcScriptDeriver` 从辉煌箭 / 影噬箭倒推鹰眼序号答不了「这一发武器技能到底有没有触发 proc」，改用日志里 `3861` 的 `applybuff` 起边直接锚定是否更准。
**方法**：新增 `ProcScriptDeriver.DeriveWithLoggedHawksEye`，用 `FflogsV2ProcScript.OrdinalBefore` 把每个施加时刻换成 1-based 武器技能序号；`fidelity --set=reference-101`（m1s）比 `3861` matched、world 区间与 `7409` 未匹配。
**结果**：基线 307/946 = 32.5 %、world 850、`7409` 未匹配 150；`ordinal − 1` 为 306/946 = 32.3 %、634、**317**；`ordinal`（+1 修正）为 315/946 = 33.3 %、628、**328**。
**结论**：日志锚点给出的是「鹰眼在哪个时刻出现」，换算出的序号常落在没有 proc 声明的动作上，世界无处可挂、30 秒窗口整体缺失；12 格回看不是冗余而是多个可挂点，改动全部回滚。

## 20. 把执行回路交出的 `next` 接上（不成立；回路一步也执行不了，`StepsExecuted` 恒为 0）
**问题**：缓存里的方案只用来给首动作签 token、游标一步不前进，是否只是 `AdvanceThroughOneEvent` 无条件丢弃 `next` 这一处 `if`。
**方法**：让 `RunPlannerLoop` 返回 `LoopStep(Executed, Next, Kind, AtMs)`，执行档采用 `loop.Next` 且不再走 `AdvanceToNextEvent`；用 `USABLE_PROBE` 打可用性与内核重导出的下一事件。
**结果**：`attempts=20 adopted=20 steps=0 outcome=NeedsPlan reason=StalePlan drill=LateArrival`；方案可用（`usable=True`，游标推进到 5900，而 `now=5650`），但内核在当前状态重导出 `kernelNext=7650`，与 5900 不等 ⇒ 判晚到。
**结论**：根因是前提互斥——每帧 `Project` 把 `NowMs` 钉在本帧，而方案建在上一帧锚点、推进步是绝对时刻；要接上得让回路同帧连续执行多步，或让投影在方案视界内不重置 `NowMs`，两者都是设计决定。缺口如实保留。

## 21. 把 DoT 窗口按「目标不可选中」截断（不成立；它丢了 6.6 % 的真实日志跳，是改分母）
**问题**：m2s 的失败一边倒是 `coverageExcess`（45/46 条窗口，`worldTicks / logTicks = 1.063`），是否因为世界在目标不可选中后仍多跳，能否用 `targetabilityupdate` 截断修掉。
**方法**：解析日志 `targetabilityupdate`，给窗口加「目标 `targetable=0` 即截断」条件；`TRUNC_PROBE` 核对截断丢掉多少真实日志跳；另用 C# 口径重数全语料（21 份 m2s parse、9 897 条 DoT 跳）。
**结果**：三项 84.4 / 91.3 / 74.2 → **92.9 / 95.5 / 95.5 %**，`coverageExcess` 全部归零、负控制仍全红；但每份 parse 丢 20–40 条真实日志跳，`dot.logTicks` 从 4 720 掉到 4 558（m2s）；**657 / 9 897 = 6.64 %** 的跳落在该目标不可选中区间里。
**结论**：「不可选中 ⇒ 没有这一跳」前提不成立，率涨是分子分母一起变小；m2s 那 45 条 excess 是单目标重放结构上表达不了双 boss 交替，落在 `offTarget` 已声明的那半边，要动得先让重放支持多目标。

## 22. 给 m1s 补上「Boss 离场」那段 untargetable（不成立；cast recall 掉 538 发，DoT 一分不涨）
**问题**：m1s 的 `dot-windows-main-target` 是 91.3 %（484/530），失败里 `coverageExcess` 22 条，是否因为 `m1s.json` 的 `segments` 空着、缺了 Boss 离场那段不可选中。
**方法**：用 27 份 parse 的 `targetabilityupdate` 求 firstOff / reOn 的交集，给 `m1s.json` 补 `{"startMs":68807,"endMs":113652,"window":"untargetable"}`，比 cast strict 与 dot-windows。
**结果**：cast strict 7 349/7 813 → **6 811/7 813（−538 发）**；dot-windows **484/530 = 91.3 % 一分不涨**；27 份 parse 在这段里共 **8 346 发 cast（7.05 %）** 打在 add 上；全 m1s 语料（68 份 parse、19 265 条 DoT 跳）落在 `targetable=0` 区间里的是 **0 条**。
**结论**：`segments: []` 不是漏填——判据是连续 GCD 空档，而 Boss 离场期间诗人在打 add；全局 `untargetable` 段连 add 一起关掉，要表达得用 `targets` 的逐目标 `SpawnMs` / `DespawnMs`，而重放是单目标结构。

## 23. 鹰眼换键：不是「把起边锚到某处」，而是改成逐发通道（**成立**）
**问题**：七次调判据都失败之后，问题是否不在判据口径，而在接口的键。
**方法**：实测 `reference-101` 的 20 份 parse、963 个 `1003861` 事件，把 946 段新开区间归因到紧跟其前的 GCD（gap `p50=0 / p90=0 / p99=1 / max=2` ms）；新增逐发键 `HawksEyeAfterActionUse`（`(动作 id, 该动作自己的第几次成功提交)`），与旧的全局武器技能序号键对照，并用短路消融验证。
**结果**：cast recall 5285 → **5322（95.3 %）**、7349 → **7453（95.4 %）**、6912 → **7015（92.4 %）**；`3861` 280 → **442**、308 → **539**、308 → **508**；key-buffs 734 → **896（75.4 %）**、926 → **1157（69.9 %）**、871 → **1071（67.1 %）**；短路逐发分支后三场读数逐位回到基线。
**结论**：根因是全局武器技能序号只给成功提交推进，重放每漏一发就整体前移一位，12 格回看只吸收得到一格；逐发键不受别的动作漏发影响，增益确认来自这条通道。`3861` 仍只有 66.3 / 57.0 / 54.5 %，缺的是配对而不是数量。

## 24. 「摘掉旧 `Select`」之前必须先修三个静默缺陷（**三个都成立**）
**问题**：直接摘掉旧 `Select` 是否只差一次替换——接上真实时钟后方案到底能覆盖多少发 GCD。
**方法**：先量 `PlanAttempts` / `PlansAdopted` / `EmptyPlanAttempts`，再用四层探针（`[dive]` / `[seed]` / `[rp]` / `[dot]`）与 `[bar]` / `[yg]` 逐层定位；600 帧 / 60 秒形状。
**结果**：覆盖率 **0**（`PlanAttempts=122`、`PlansAdopted=0`、`EmptyPlanAttempts=122`）；未锁定 DoT 快照使 `ScoreOfSteps=NaN`、incumbent 被静默丢弃；纷乱箭修前 `withBarrage=280` 与 `withoutBarrage=280` 同价、修后 840 对 280（delta=560）；`EventHorizonMs=2 000` 短于 `GcdSlotMs=2 500`，改 7 500；GCD lane 让路修后 24 发 → **49 发**、整格空转 1 次 → **0 次**。
**结论**：这几个缺陷没有一个在读数上报警，只在端到端行为上留痕；修好让方案从「一帧都产不出」变成「每帧都有方案」，但覆盖率仍低——先量清覆盖率再决定摘不摘，不要先删。

## 25. 场景枚举接进 `train-model`：诚实地什么也没改变
**问题**：验收要求「正式 teacher/MPC 须枚举小分支或独立场景采样」，接缝落地并接进 CLI 后，产物是否真的变了。
**方法**：`train-model --starts 8 --budget 50000 --scenarios 0` 与 `--scenarios 8` 两臂比 `bundleHash`；再逐阶段量 182 行读数（求积 ≠ 均值 / 最多几种分值 / 完整回报）。
**结果**：两臂 `bundleHash` 逐位相同（`f5af35af…91f1b2`）；MinimalVerifiable 8 行与 BasicMechanics 22 行的 `distinct=1`、`var=0.000`，18 条训练样本全部出自它们；后四阶段确有方差（FullCycle 单行最大 `var=25 543`、NonStandardResources 一条给出 6 种分值），但在 50 000 节点预算下一条完整回报都产不出来。
**结论**：结局是「什么也没变」，而合计读数分不出「没用上」还是「用上了但没关系」——前者是接线缺陷、后者是装置覆盖缺陷，应对方式相反；要分开只能逐阶段量。

## 26. 给 DoT 加「因果落地延迟」以替代 1.9 秒宽限（**不成立**）
**问题**：去掉 1.9 s 复活宽限后，能否用「cast 锁资格、落地才计时」的因果落地模型把代价补回来。
**方法**：先只删宽限（`RefreshOnlyGraceMs: 1900 → 0`），再把 `ApplyStatus` 拆成「锁资格 + 投递」（`StatusLandingDelayMs` 后落地、到期从落地起算），扫 0 / 900 / 1 100 / 1 300 / 1 500 / 1 700 / 3 000 / 6 000 档。
**结果**：只删宽限 DoT 通过窗口率 84.4 → **73.7 %**、91.3 → **86.0 %**、74.2 不变（闸门仍 pass）；1 300 ms 只到 83.9 %（比 84.4 差 0.5 点），要回到 84.4 得给 3 000 ms，是实测 1 241–1 332 ms 的 2.3 倍；`grace = 1900` 与 `delay` 叠加也能到 84.4 %；6 000 ms 时 m1s / m2s 闸门 fail。
**结论**：这条延迟与那条宽限在补同一个洞，都在拿与真实因果无关的量去凑；要成立得先有逐发 cast 的因果链，而语料里只有事件到达时刻（已被证伪），所以 1.9 s 宽限保留、整套回退。

## 27. 「搜索的首步总是偏爱 oGCD」这个归因是错的
**问题**：GCD 窗口开着 144 帧却没有一帧拿到 GCD token，是否因为搜索产出的首步总是 oGCD（rank 与视界形状问题）。
**方法**：在同一 GCD 已就绪的帧上直接调 `PlanDeadlineSearch.Run` 绕开桥的节流；再把 `MinReplanIntervalMs` 从 250 改成 0 重跑同一档，比 `gcdFromPlan` / `ogcdFromPlan` / `attempts`。
**结果**：直调搜索首步就是 `Gcd:7409`（`steps=12 score=1460 nodes=791`），而同帧 GCD 分 280 高于 oGCD 最高 260；节流 250 ms 时 `gcdFromPlan` **0 发**、无节流 **6 发**（`ogcdFromPlan` 11）；上升沿重数后 600 帧里 `gcdOpen=144`、`gcdFromPlan=6`、`gcdOpenNoPlan=138`。
**结论**：真因是 250 ms 重算节流让方案总产出于 GCD 未就绪的那一帧，两段相位错开；去掉后暴露第二个缺陷——7 500 ms 视界看不见 45 秒 DoT（只算 2 跳）⇒ 系统性输给瞬发 GCD，改成 30 000 ms 后行为测试转绿且覆盖率没被挤掉。

## 28. 「覆盖率 120 帧」数错了：跨帧粘住的标志必须数上升沿
**问题**：`gcdFromPlan=120`（144 个 GCD 开窗帧里覆盖 120 个）这个读数是否可信。
**方法**：用 `policy.LastGcdFromFirstIntent` 的当帧取值计数，并把 `gcdOpen` 一起打出来；再改成数上升沿（`previous` 记上一帧，只在 `false → true` 时 +1）；另按机会帧（`CanSubmitGcd` 从假到真那一帧）与 `SubmissionHandedOut` 增量重算分母。
**结果**：当帧取值 6 发 × 20 帧 = **120**（一整格 GCD 约 20 帧都算真）；上升沿重数 `frames=600 gcdOpen=144 gcdFromPlan=6 gcdOpenNoPlan=138 ogcdFromPlan=19 anyFromPlan=279`；按机会计 `gcdOpportunities=24`、`gcdOnOpportunity=22`（22/24）。
**结论**：那一层在窗口关着时根本不被调用，布尔标志停在上一发留下的 `true` 上；「本帧发生了 X」的读数必须数上升沿，否则量的是「上一次发生之后过了多久」，会随窗口长度线性膨胀。

## 29. 两个「读数上完全不报警」的缺陷，让方案签得出来却一发也交不出去（原先记的三条里有一条后来被证伪）
**问题**：修完节流后覆盖率仍几乎为零——方案签得出来、一发也交不出去，缺口在哪。
**方法**：逐层探针（`[grd]` / `[yg]` / `[bar]` 等）加候选域与容量检查；裸内核探针（`CreateStart` + `AddTarget(7,1)`、视界 30 000、`FakeClock { MicrosecondsPerRead = 1 }`、800 µs 预算、深度 72）开 / 关推进门对照；`PlanMaxDepth` 从 24 提到 72。
**结果**：① 推进边一步跨过 30 000 ms（首步推进 1 888.8 对立刻 GCD 1 503.6）——门挪到 `PlanDeadlineSearch` 后读数逐位相同、覆盖率反从 24 掉到 23，结论被证伪；② 方案首步是 `id=97`（heavy-shot，160 威力，57 级）而包只认 `16495`，`LastIntentRejectReason=unknown-action`，内核从没读过 `ReplacementMinLevel`；③ `PlanCapacity.ActionUseCounters = 16` 让 204/216 次搜索抛 `InvalidOperationException`，改成 40 后 `PlannerState` 7 344 → 7 536（91.99 %）。
**结论**：②「候选域混进已被替换的低级动作」与 ③「容量 16 让深搜必炸」成立；它们都不报警——`PlanAttempts` / `PlansAdopted` / `EmptyPlanAttempts` / `SubmissionHandedOut` 全都看起来正常，只有把「这一发是不是方案给的」和机会帧数一起数才看得见覆盖率。

## 30. 「把回退换成 throw 一次都没触发」是最假的一个读数
**问题**：生产是否已不再走 `BardResolver.ResolveGcd` 的搜索回退。
**方法**：三版探针——把 `Select` 换成 `ResolverResult.NoDecision`、换成 `throw` 指望一走到就炸、最后在自增之后抛并把计数打进报文；然后改用两个只在真正登记移交那一行 +1 的计数器，并显式断言 `GcdSearchFallbacks > 0`。
**结果**：第一版与基线逐位相同（`gcdOpp=24 gcdHandouts=24 handed=49 attempts=282 adopted=282`）；第二版测试全绿、无任何异常；第三版 `PROBE opp=24 fallbacks=120 handed=24 ogcdHanded=25 attempts=282`；真实读数是 GCD 方案交出 **24** / 旧搜索回退 **120**，oGCD 25 / 16（41 个机会）。
**结论**：`ResolverLaneRunner` 的 `catch` 把 resolver 异常隔离成 `NoDecision`，在 resolver 里抛异常做探针等于把探针扔进黑洞；「没观察到异常」不等于「没发生」，判据要从「做了多少次」里取，不要从状态标志读。

## 31. 「把 120 次搜索回退堵成 0」看着漂亮，但它把整格 GCD 打空了
**问题**：120 次回退远大于 24 发方案 GCD，是否说明大部分 GCD 仍由旧入口决定、该把「方案说等」和「没有方案」分开并堵掉回退。
**方法**：加 `PlanHoldsAnOpinion` 标志（首步未来推进 / 首步一等 `Wait` / 首步动作此刻不合法三种分支置真），在 `Select` 之前直接返回 `NoDecision`；600 帧 / 60 秒、每次读时钟 1 µs，比方案交出 GCD 与 `GcdSearchFallbacks`；再用 `CombatRunCheck` 看相邻 GCD 间隔与空转次数。
**结果**：加标志前 24 / 120；只挡「未来推进 + 一等 `Wait`」24 / **24**；再挡「首步动作此刻不合法」24 / **0**（30 秒夹具 12/12）；但 `--combat-run` 转红：GCD 49 发 → **38 发（−11 发、−22 %）**，空掉一整格的次数 0 → **2**，相邻间隔 min/avg/max = 2100/3148/30000 ms。
**结论**：那 120 次回退多在 GCD 就绪前约 500 ms 的队列窗口里把动作提前排进宿主队列（会在 2 500 ms 边界落地），堵死等于要求方案在「还打不出」的那一拍就给答案；120 ≈ 24 个机会 × 5 帧，本来就夸大五倍，改动整体撤回。

## 32. 摘掉 oGCD 的旧 `Select`：歌一次都不切了
**问题**：oGCD lane 的 41 个机会里只有 6 次走回退，摘掉 `Select` 是否几乎无痛？
**方法**：用环境变量把 `ResolveOgcd` 里的 `_decision.Select(...)` 短路成 `NoDecision`，跑模拟器场景与 `--combat-run`；另打逐发探针，记录每一发是不是歌、分数多少。
**结果**：歌切换 3 → 0、威力 20 415 → 16 990（−17 %）、oGCD 发数 46 → 20，两条回归转红；600 帧探针读数 `songPos=1 songNonPos=1 other=11`，正分歌（118.8）与负分结构豁免（−∞）各出现一次。
**结论**：短路后整条 oGCD lane 只剩伤害类 oGCD，歌与诗心、灵魂之声随之归零——旧 `Select` 今天是歌的唯一入口，在把歌迁进方案之前不能动。

## 33. 内核不认「档位威力」：绝峰箭满资源时被低估 5 倍
**问题**：`BardRewardModel.DirectRewardOf` 只读 `spec.Potency` 的基础档，世界侧声明的五种按状态或量谱取档从未被内核读取，偏差有多大？
**方法**：按 `docs/contracts/planner-v1.md` 的收益口径手算逐档偏差；新增 `BardPotencyScalings` 供内核取档，用 `BardPotencyScalingParityTests`（3 条）与 `BardRewardTests.TransitionRewardPricesTheDeclaredPotencyTier` 对账世界侧声明。
**结果**：绝峰箭 140 vs 满资源 700（低估 5 倍）、完美音调 220 vs 100 / 220 / 360（相对顺序会翻）、返场余音 700 vs 1 100；跑道威力 20 415 → 21 475、辉煌箭加成 0 → 2 段、灵魂之声峰值 75 → 40。
**结论**：档位（一段值多少）与段数（打几段）正交，必须分别读；`SoulVoiceThreshold` 60 → 30 是修复生效的形状，抬着门槛等于把缺陷锁回去。

## 34. 「模拟器跑道偶发红」归因到墙钟预算是对的，但**用确定时钟修它是错的**
**问题**：1200 步计数基线偶发转红，是随机抖动，还是搜索预算随机器速度浮动？
**方法**：连跑 150 次统计失败率并落盘 `check.Summary` 比对同一二进制；注入「每读一次推进 1 µs」的确定时钟；在 `RunPlannerLoop` 后用缓冲探针量 `ProgNodes`。
**结果**：150 次里 1 次红（8 个忙等进程下 2/30）；真实墙钟 4 次跑出 3 种读数；确定时钟使 DoT 威力 1 780 → 165、伤害事件 168 → 97、总威力 21 365–21 475 → 20 470，而真实节点数 p50=12 / p90=17 / max=27 / zero=38，替身约 750（60 倍）。
**结论**：确定时钟不是去抖而是改算力——真机上没有的算力被凭空发给 AI；要可复现必须把预算从微秒换成节点数（`PlanDeadlineSearch.Run` 的 `nodeBudget`），那会改真机行为，本轮撤回。

## 35. `--ai-run` 今天本来就是红的；改动只是把红点从 ③ 挪到了 ②
**问题**：补完发动率声明后 `--ai-run` 阶段 ② 抛 `关爆发不该把 DoT 一起关掉：DoT 威力 1370`，是本轮改动引入的吗？
**方法**：连跑 8 次记 `burstOff.DotPotency`；把发动率换回 `1f` 再跑 4 次；在干净 HEAD（`43b794f`）的独立 worktree 上构建跑 4 次；用只读探针按阶段记 `PotencyByStatus`（1200 每跳 20、1201 每跳 25）。
**结果**：`burstOff.DotPotency` 落在 1055–1720，8 次只有 1 次越过 1 500，`free` 恒 1780；去掉发动率仍红；干净 HEAD 4/4 红在阶段 ③（关 DoT 后 GCD 23 < 48）。补满视界后 12 格 10/10 失败 → 18 格 0/15（空载）+ 0/8（忙等），门槛未动。
**结论**：红是既有缺陷的症状（前视终点落在 DoT 生命周期内），不是本轮引入；「基线也红」不等于「与本次改动无关」，要问它是不是已知缺口的症状。

## 36. 「日志分不出第二个 boss」这个前置问题从来没存在过
**问题**：保留双 target 被「日志的 `party` 分不出第二 boss 与小怪」挡住四遍，这个前置问题成立吗？
**方法**：重数 20 份 parse 的 `parse.Actions[].target` 桶；按 `actors.json` 里一直存在的 `subType` 重分 m2s 21 份 parse 的 8 303 次诗人施法；再给 `ClassifyTarget` 加 `boss2` 档验证。
**结果**：`party` 占 4 235 / 7 982（53.1 %）而不是 0；`subType=Boss` 的另一个 boss 占 2 300 / 7 879（29.2 %）；拆档后单份 parse 的 205 个 `party` 分成 128 + 77，三场 fidelity 逐位未变（95.8 / 84.4、97.0 / 91.3、93.8 / 74.2）。
**结论**：前置问题来自一次没人复核的探针读数；`ActionRow.Target` 全仓只有一处消费点，所以这是「改对了但看不见」。双 target 仍不勾，缺的是世界侧多落点。

## 37. 「模拟器跑道 3/40 红」不是定价层，也不是算力：是**每帧都搜**把 800 µs 摊成三份
**问题**：`AiBardCombatRunTests` 偶发 `DoT potency below 1500 … dot=1360`（正常 1 780），是定价层变贵还是预算不足？
**方法**：用独立 `git clone` 取真基线（共享 `Output\` 的 worktree 会互相覆盖）；同过滤连跑 270 / 250 次；量 `plan.ExpandedNodes`；把四层定价全摘、`ReplanBudgetMicros` 800 → 4 000、临时装回 `MinReplanIntervalMs = 250`，各做 A/B。
**结果**：基线 0/270、本树 3/250；四层全摘仍 3/40，节点数 p50 都是 11；预算 4 000 反而 34/40 红；装回 250 ms 节流 0/190，但 `gcdFromPlan` 24 → 0。真因是 `EventHorizonMs = 12 × 2 500 = 30 000` 只覆盖 45 000 ms DoT 的 2/3：改 18 格后 `dot` 1 360 → 1 705、威力 21 555 → 22 150、失败 3/250 → 0/210。
**结论**：这是系统性的定价偏斜，补满视界即修复；18 = `DotDurationMs / GcdSlotMs` 是有原则的最短停点，再加并不单调（19–20 格到顶 22 260，22–30 格回落到 22 125）。

## 38. 「等一个能把生效时刻与事件到达时刻分开的读数」：这个读数存在，但它证不了第 4 条
**问题**：按效果拆时刻卡在「缺一个能把生效时刻与事件到达时刻分开的读数」；这个读数存在吗，分开之后 DoT 收益会涨吗？
**方法**：按技能统计 `applydebuff` 相对 `cast` 的延迟与跨 90 场极差；核对 91 份缓存里 `calculateddamage` / `cast`、`applydebuff` / `damage` 的同刻比例；对 15 跳整除做 0–3000 ms 每 7 ms × 每 13 ms 起点的 99 099 组相位穷举，并在 m1s 上做 δ=+1 291 ms 的施加平移。
**结果**：延迟按技能各异且跨场稳定（铁颚 634 ms、辉煌箭 1 472 ms、九天连箭 1 647 ms）；`calc` 与 `cast` 同刻 533/533、`applydebuff` 与 `damage` 同刻 2 597/2 597；45 000 / 3 000 整除，穷举违例 0；平移后跳数不变 26/34、对称变化 8/34。
**结论**：读数确实存在，但落地延迟对「跳数」口径原理上不可观测，收益恒为零，代价此前已量（900–1 700 ms 档只把 lindwurm 从 73.2 % 拉回 83.9 %，仍低于 84.4 %；6 000 档 m1s/m2s 直接闸门 fail）；这个方向应记为已否决。

## 39. 双 target 做对了，读数反而更差：不是多算一个目标，是 DoT 被路由走了
**问题**：双落点做对之后主目标读数反而变差，代价来自「多算一个目标」还是别处？
**方法**：`TrainingWorld.SecondaryTargetObjectId = 8` 铺第二落点，`HostileTargetFor` 只把 `Target == "boss2"` 的施法路由过去，`WorldDotTicks` 按各自目标换算；m2s 20 份 parse 四臂 A/B，另加主目标单侧与世界侧「施加次数 / 总时长」两个探针。
**结果**：cast 93.8 % 不动，dot 74.2 % → 24.9 %（串目标）→ 70.0 %（修换算）→ 59.6 %（第二 boss 计入门，主目标 298/426、第二 boss 182/379 = 48 %）。两臂 cast 逐位相同（`logTotal=7591`、`matched=7121`、`worldTotal=7453`）；主目标施加 815 → 444、第二落点 0 → 345，总时长 21.16 M → 20.98 M ms（−0.86 %）。
**结论**：行为一字未变，变的是分母怎么切——单落点把本该属于另一个 boss 的 371 发白送给主目标；机制保留但默认关，口径（fidelity 要不要为 DoT 认目标身份）未定。

## 40. 在线分支加权不是没接线，是**接上之后一条世界线都跑不完**
**问题**：生产每帧 800 µs 的搜索为何还在走求积，而不接场景枚举与在线分支加权？
**方法**：在真内核（`BardPlanningKernel.CreateStart()`，视界 45 000 ms，种子 `[7,8,9,10]`）上跑 `perSeed=500` 与 `10 000`；测 500–500 000 节点/世界线跑 4 条世界线的耗时；把预算压回生产值跑 `PlanOracle.Solve`；再比两条路的估值函数。
**结果**：四种子里两种分数不同，方差 1424.7 / 1010.0；最省可行配置 500 节点/世界线耗时 9.6 ms，是整帧预算的 12 倍（4 条 48 倍）；`NodeBudget = 400` 时全部 `BudgetExhaustedWithoutFeasible`、steps=0；4 000 节点上 `PlanDeadlineSearch` 66 步 / 6 655 分 vs `PlanOracle` 61 步 / 2 133 分。
**结论**：三条实测阻塞——预算差一到两个数量级、压回真实预算无可行轨迹、两条路的 `EstimateReturnToGo` 与 `RankedScore` 口径不同；随机接缝确实分叉，问题成立但当前预算答不了。

## 41. 后四格训练覆盖不到，不是预算不够，是**搜索在 16 步深就炸了**
**问题**：`train-model` 的后四格（`FullCycle` / `NonStandardResources` / `Disruption` / `Obligations`）在 50 000 节点内产不出完整回报，是步数上限还是预算？
**方法**：把 `MaxWaits` 随视界放大做对照；打印 `PlanOracle.Solve` 的 `PlanOracleStatistics`（`FullCycle`，视界 12 000 ms，起点相同），预算 200 000 与 2 000 000 各一次。
**结果**：`waits` 6 → 10 使 steps 12 → 14，`termination` 不变；`expanded` 200 007 / 2 000 009，`maxDepth=16` 恒撞 `cap=16`，`actionCap` 1658532 / 20086472，`proven=False` 两次。
**结论**：不是参数不够，而是「12–20 秒视界上做已证最优穷举」的节点数在 10⁶–10⁷；放大 `MaxWaits` 不算修复，方向是换求解器（有界近似 + 误差 ledger）或改课程定义。

## 42. oGCD 覆盖率停在 24/41：一个「只许抬高」的守卫让半个内核看不见 oGCD 冷却
**问题**：oGCD 半边覆盖率长期停在 24/41，是规划器没有插槽概念，还是状态里缺冷却？
**方法**：60 秒跑道（100 ms 步长）数 `CanSubmitOgcd` 上升沿得 41 个槽位；按层数与 `Unknown` 分流重数 `RecastGroups`；把 `ProjectRecastGroups` 的守卫改成「本帧未观测过或层数更高」再跑同一夹具。
**结果**：24 个由方案交出、7 个走旧 `Select`、10 个两路都没出手；880 次组观测里 `fullUnknown=364`（满层，正常）、`partialUnknown=506`（缺陷，覆盖 16 个组）。修后 `zero+unknown` 506 → 195、组数 16 → 5、已知到期时刻 10 → 307，oGCD 交出 22 → 21。
**结论**：根因是 `0 > 0` 为假，正在冷却的组一次都不被写入，`IsLegal` 与 `ChargeRestored` 双双失明；状态修对了但覆盖率一分未涨——「看见冷却」不等于「会插进槽位」，仍得让 `PlannerState` 出现插槽单位。

## 43. oGCD 的覆盖率缺口是分母造出来的：39 个窗口里只有 18 个有东西可插
**问题**：所谓「四成 oGCD 机会被浪费」（39–41 个机会、交出 18–25 个）是真的缺口吗？
**方法**：同一夹具（`TrainingWorld.Create` + `WarmGcd` + `CountingClock` + 600 帧）逐窗口对齐「世界里真就绪的伤害型 oGCD」与「方案这一帧是否交出 oGCD 意图」。
**结果**：`windows=39 withDamaging=18 withAny=39 handed=18`，逐窗口 agree 39/39、零例外；伤害型集合为 110 / 117 / 3558 / 3562 / 7404 / 36975 / 36976 / 36977。
**结论**：`CanSubmitOgcd` 是权限位不是库存，那 21 个空窗口由复唱上限决定；旧读数不该被读成覆盖率，回归改钉「有货必出」的对应关系。

## 44. 在线搜索的「最佳优先」其实从未生效：估值恒 NaN
**问题**：在线搜索产得出方案、各计数正常，最佳优先真的在排序吗？
**方法**：真内核、带敌人起点、视界 45 000 ms、节点预算 20 000，数 `EstimateReturnToGo` 的 NaN；`V` 读不到时退回 `BardRewardModel.HorizonScore` 做 A/B，并跑 60 秒生产跑道。
**结果**：`calls=34071 nans=34071 (100%) usedEst=False`；冷起点 66 步 / 6 655 分且 DoT 0 发，唱过放浪神后退化成一串铁颚 ×18。换 `HorizonScore` 后 72 步 / 7 480 分、DoT 12 发；跑道威力 11 185 → 11 265、`dot` 0 → 750、`ogcdPlan` 21 → 23。
**结论**：NaN 在前沿堆里排最后，整台最佳优先退化成「贪婪播种那一条轨迹」；「能产方案」不等于「搜索在起作用」，判启发式要看比较分（`usedEst`）而不是最终分。

## 45. 「45 秒视界里没有诗心判定边界」是错的：机制一直在跑，只是估值里没有它
**问题**：歌不被方案选中的理由是「45 秒视界内没有诗心判定边界」，这个机制真的没跑吗？
**方法**：读 `JudgeProcBoundaries`（由 `Facts.SongProcIntervalMs` 驱动，`elapsedBefore = SongDurationMs - songBefore`）；真内核探针 `CreateStart()` + `AddTarget(7)`、唱 `3559` 后每 3 000 ms 推进到 45 000 ms；另把节点预算 20 000 → 200 000 跑同一搜索。
**结果**：`procPermille=800 interval=3000`，45 秒判 14 次（3 000…42 000）、灵魂之声 0 → 55、首次授予 6 000 ms；`HorizonScore(sung)` 与 `(cold)` 逐位相等、`TerminalValue` 仍 `NaN`。预算涨 10 倍 `songs` 恒 0，score 5 520 → 5 880；灵魂之声预置 80 时 `apex=1`、歌仍 0。
**结论**：机制在跑，歌的边际价值在这一版奖励模型里恒为零（存量资源不进任何可读的量）；要它被选中必须先让「资源换伤害」进奖励，不是调机制或加算力。

## 46. 验收 1 的第五句一直没测试；补上时发现「只结算一次」有两层，改一层不会红
**问题**：验收第 1 行第五句「成功恰好关联一次 `AttemptId`，终态重复不重记」没有专门断言，它真的被钉住了吗？
**方法**：在 ledger 与签发处各补一条（记录后改用新 `SourceSequence` 的确认事件 + `Expire` + `CancelSubmitted`）；四组变异：分别与同时摘两层守卫、把 `Submitted(id)` 换成新 id，以及重发同一 batch。
**结果**：单摘 `AttemptLedger.Transition` 的 `if (attempt.State != ActionAttemptState.Submitted) return;` 或 `FindMatchingAttempt` 的状态过滤都 6/0 全绿，两条一起改才单条红；重发同一 batch 被 `_consumedEvents.Add((item.SourceOrdinal, item.SourceSequence))` 去重挡住，根本到不了被测层。
**结论**：「只结算一次」是两层冗余守卫，变异不红不是测试假，而是打在了被另一层兜住的地方；制造「重复」必须换新身份（本次 50 → 51）。

## 47. 给拒绝分支补原因码，补完发现四档在今天的流水线上够不到
**问题**：`TryResolveFirstIntent` 的五道拒绝里 ④⑤ 是裸 `return false`；补上原因码之后，这些档位今天真的可达吗？
**方法**：④ 补 `target-gone`（两处）、⑤ 补 `dot-guard`；沿 token 签发链核查 `_kernel.IsLegal`、`PlanFirstIntentGate.Route` 与同帧目标投影；在 `AnActionIdThePackageDoesNotKnowFallsBackToTheSearch` 末尾加 `Assert.Null(planned.LastIntentRejectReason)`，并摘掉上游 `IsLegal` 门做变异。
**结果**：①②④⑤ 四档都在签发前被上游拒掉，今天可达的只有 ③；变异后该行红（`Expected: null / Actual: "unknown-action"`），恢复后 `PlanFirstIntentTests` 22/0。
**结论**：够不到的档位，正确产物是「钉住顺序的断言 + 写在代码里的说明」，而不是伪造路径的夹具；④ 与 ⑤ 方向相反却共用一个出口，本身就是诊断缺陷。

## 48. 「不能把 add 合并为 boss」确实被违反：`party` 桶里 309 发 DoT 全是真小怪
**问题**：`HostileTargetFor` 把 `party` 桶的 DoT 兜底到主 boss，这算不算验收里禁止的「把 add 合并为 boss」？
**方法**：按 `target` 桶数 m2s 20 份 parse 的 DoT 施法；回原始 `events.jsonl` 按 `targetID` 符号重数（只算诗人三条单目标 DoT、排除主 boss）；用 `SKIP_ADD_DOT` 与 `EXCLUDE_ADD_DOT` 两个探针各做一臂。
**结果**：`allDotCasts boss=276 boss2=257 party=52`；`dotNeg=0 dotPos=309 dotZero=0`，即 100 % 是正 actor id 的真小怪。跳过它们 DoT 窗口 316 → 318，但 strict cast 7 121 → 7 060（−61 发）；进排除表 recall 93.81 → 93.79 %、precision 95.55 → 94.87 %。
**结论**：合并确实违反判据，而且是「有收益的作弊」（61 发 cast 换 2 个 DoT 窗口）；跳过只是把错的变成缺的，排除表只适用于日志本身没信息（`none`），正确形状是世界侧第三落点。

## 49. 给小怪铺第三落点：判据修好了，**m1s 的 0.9 点原来是白送的**
**问题**：给三条单目标 DoT 铺独立小怪格后，判据修好会不会反而让读数变差？
**方法**：`TrainingWorld.AddTargetObjectId = 9`，`HostileTargetFor` 把 `party` 上的 7406 / 7407 / 3560 路由到小怪格，`WorldDotTicks` 给小怪格负 id `-2`（必然落进 off-target）；三场 A/B。
**结果**：m2s 316/426 → 318/426（74.2 → 74.6 %）、m1s 484/530 → 478/530（91.3 → 90.2 %）、lindwurm 346/410 不变；m1s `worldTicks` 5 992 → 5 913、`coverageShortfall` 24 → 30，因为 79 条 Coffinmaker 的施加不再替主目标续 DoT。
**结论**：91.3 % 里有一部分是合并作弊的产物；小怪格默认开，因为「不能把 add 合并为 boss」是写死的硬要求而非口径未决；三处旧读数改成 84.4 / 90.2 / 74.6。

## 50. 落点修好之后，「测不了」这个理由会静默过期
**问题**：`dot-all-targets` 在两场都是 `UNTESTED`，状态码没变，理由还成立吗？
**方法**：读报告 `detail` 原文，对照小怪格已默认开、20/20 份 parse 都带 add 上 DoT 施法的事实；改 `FidelityCertificationBuilder.DotAllTargets` 的文案，并加 `Assert.DoesNotContain("made the reading worse", ...)` 钉住已推翻的说法。
**结果**：原文两句（「默认只打主目标」「因为读数更差才关」）都已过期；改后三场 gate pass、`dot-windows-main-target` 逐位不变（346/410、478/530、318/426），`dot-all-targets` 仍 `NOT-APPLICABLE(0) / UNTESTED(88) / UNTESTED(447)`。
**结论**：状态码相同的改动没有回归保护，所以「理由」必须自己带断言；修完一条判据要回头搜还有谁在拿旧说法当借口。

## 51. 双 target 差的不再是机制，是「要不要把 all-targets 变成实测项」
**问题**：第二个 boss 的合法效果已能各自计入门，双 target 还差什么？
**方法**：m2s 20 份 parse 跑 `SECOND_TARGET=0` 与 `=1`（add 默认开）两臂，比主目标窗口、off-target、`otherBossWindows` 与门。
**结果**：`=0` 时 316/426 = 74.2 %、off-target 447、`otherBossWindows` 383、pass（棘轮 72.6 %）；`=1` 时 482/805 = 59.9 %、off-target 64、`otherBossWindows` **0**、fail。
**结论**：`383 → 0` 说明机制已做得到，剩下 64 个 add 窗口卡在指标名（`dot-windows-main-target` 只数主目标）；把它变实测项要把分母 426 换成 805，`dot = 0.726` 立刻不可比，属口径 + 门槛的双重决定，本轮不动。

## 52. 「两个数不是好/差，是两套口径」也可以用来拖延：门槛本来就是机械推导的
**问题**：把 `dot-all-targets` 变实测项被写成「口径 + 门槛的双重决定」，这个理由成立吗？
**方法**：读 `docs/contracts/brd-fidelity-v1.md:87` 的门槛规则与三份报告的 `thresholds.dot.recalibration` 块；数 60 份 parse 的小怪窗口分布；给 `MeasureDotWindows` 加第 8 个参数 `long addTargetId = 0`，让 `DotAll` 与 `Dot` 并存上报。
**结果**：门槛规则是 `floor(measured − 2.0 pp, 0.1 %)`，分母换了自动跟（lindwurm 0.8439 → 0.66、m1s 0.9019 → 0.83、m2s 0.7465 → 0.726）；小怪 actor 数 0/1/2/3 的 parse 分别 20/13/24/3 份，最强一格覆盖 446 / 535 = 83.4 %。新读数 84.4 / 83.5 / 65.3 %，受门主口径逐位回到 84.4 / 90.2 / 74.6。
**结论**：口径早已写死（「同一 cast 对两目标的合法效果各自计入」），欠的是实现；门槛由实测机械推导，换分母不是审批问题。两个口径并列、不改旧口径含义。

## 53. 歌不进方案：加倍深度和预算都不动，这不是算力问题
**问题**：机制在跑（45 秒判 14 次、灵魂之声 0 → 55），方案里却零发歌，是搜索看不见吗？
**方法**：真内核视界 45 000 ms，depth 54 / 120 / 240 × budget 200 000 / 2 000 000 六组；估值沿用生产口径（`V` 为 NaN 时退 `HorizonScore`）。
**结果**：depth 54 → 120 使 steps 54 → 79、score 5 880 → 7 874；120 与 240 逐位相同且 `stop=NodeBudget`；六组 `songs` 恒 0、`dots` 恒 2。
**结论**：歌输给的不是深度或预算，是它在奖励里恰好等于 0（`TransitionReward(cold, song) == 0f`，不是 `NaN`）；要它进方案必须让存量资源换伤害进奖励，那是奖励契约改动。

## 54. 小怪落点从一个加到三个：多出来的 24 个窗口**大部分是失败的**
**问题**：一个 add 格装不下日志里的小怪，到底要几个？多出来的窗口计入门后会怎样？
**方法**：60 份 parse 按 actor 归组量 top1 / top2 / top3 覆盖率；`FflogsReferenceSequence.ActionRow` 加原始 `long ActorTarget`（`FflogsV2Importer` 写 `cast.Target ?? 0`，缺列时为 0、退回单落点）；`TrainingWorld.AddTargetObjectIds = [9,10,11]`，`HostileTargetFor` 按 actor 表分格。
**结果**：`addWindows=152 top1=83.6 % top2=96.7 % top3=100 %`，`actors>=4` 一份都没有；m1s 全目标 492/589 = 83.5 % → 495/613 = 80.75 %（+24 窗口中只有 3 个通过）、残差 25 → 0；受门主口径三场逐位不变（84.4 / 90.2 / 74.6）。
**结论**：三格是语料上确界不是拍数；率下降只是因为终于看见了那 24 个窗口。信息在管道里丢掉的必须加列补，不能靠重放侧推断。

## 55. 读数早就有了，认证项还在报「没测」——`dot-all-targets` 从 `UNTESTED` 变实测
**问题**：`dot.allTargets` 已写进报告，认证项 `dot-all-targets` 为何仍报 `UNTESTED`？
**方法**：改 `FidelityCertificationBuilder.DotAllTargets` 读 `measurement.DotAll`（不是 `Measurement.Dot`）；三条口径写死：分母取 `DotAll.Windows`、有窗口但分母 0 仍 `UNTESTED`、门外为 0 且分母 0 才是 `NOT-APPLICABLE`；补两条回归，含结构不变量。
**结果**：lindwurm `NOT-APPLICABLE` → `FAIL` 346/410 = 84.4 %、m1s `UNTESTED` 0/88 → `FAIL` 495/613 = 80.75 %、m2s 0/447 → `FAIL` 320/490 = 65.3 %；三场 verdict 仍是 fail，受门主口径逐位不变。
**结论**：`UNTESTED` 与 `FAIL` 对「离目标多远」给读者相反的印象，「有读数」不等于「有判定」；接新分母时同时写一条结构不变量测试（全目标口径永不小于主目标口径）。

## 56. 全目标口径剩下的 174 个失败窗口，逐窗量过之后不是同一个病
**问题**：全目标口径还差 174 个窗口，是同一个缺陷吗？
**方法**：按 `dot.failures` 三档（`coverageShortfall` / `coverageExcess` / `timing`）拆三份报告；逐窗打 `PROBE:DELTA` 与 `PROBE:SPAN`；对 `excess.ticksInUntargetable` 与 `dot.applies` 对账。
**结果**：lindwurm 64（29 / 35 / 0）、m1s 118（30 / 22 / 0）、m2s 170（19 / 89 / 0），`timing` 三场全 0；excess 窗口 logSpan 均值 26 474 ms vs worldSpan 40 764 ms；`ticksInUntargetable` 133 / 0 / 156；m1s 主因是 shortfall（`applies.world 587` vs `log 620`）。
**结论**：三场是三种形状（世界 DoT 长于日志窗口 / 世界没挂上 / 再加 untargetable 段的跳），合成一个数会让任何修法只改善一半；`dot-all-targets` 已是实测项但还没进门（`FidelityThresholds.MetricNames` 只有 cast / dot / buff），要挡人得先决定它算不算第四条门。

## 57. `critical-mapping` 的分母把两种粒度混在一起：日志按「命中一个目标一条」，世界按「一次发动一条」
**问题**：三场 `critical-mapping` 95.1 / 90.8 / 78.3 % 的 `Missing`，有多少是真的漏打？
**方法**：按 `(ability.guid, packetID)` 归组，同组出现 ≥ 2 个 `targetID` 记为「一发多目标」，把日志侧命中数折成发动次数，与 `LogTotal` / `Missing` 对照（三套语料各 20 份）。
**结果**：命中数 → 发动数：5 407 → 5 249（差 158，2.92 %）、7 517 → 6 935（582，7.74 %）、8 094 → 6 668（1 426，17.62 %）；`Missing` 250 / 690 / 1 757 中可解释的上限为 63 % / 84 % / 81 %。
**结论**：主体是「世界一次执行、日志多目标命中」的结构差，不是漏打；三条修法（改分母与判据、改世界建模、进排除表）都不便宜，本轮不动——但相减之前先确认两侧数的是同一种东西。

## 58. `critical-mapping` 的两侧对齐了：折成「一次发动」之后 78.3 → 92.73 %
**问题**：把日志侧折成「一次发动」这条修法到底有多贵？
**方法**：`FidelityLogDamage` 加 `PacketId`，`MatchDamage` 进分母前把同包号多行折成一次（时刻取最早），包号 0 的行不折叠；命中数另记 `DamageMatch.TargetHits`；三场重跑。
**结果**：lindwurm 4 883/5 133 → 4 739/4 983（95.10 %）、m1s 6 827/7 517 → 6 629/6 947（95.42 %）、m2s 6 337/8 094 → 6 183/6 668（**92.73 %**）；三个分母差正好是 158 / 582 / 1 426；受门读数逐位不变（84.4 / 90.2 / 74.6，`casts.strict` 5 345/5 582、7 579/7 813、7 121/7 591）。
**结论**：实际只动三个文件、四十行——把「要改分母」估成「要重定标三份棘轮」是混了两件事；分母变小必须并列报 `TargetHits`，否则会被读成「修好了」。

## 59. 第二个敌对落点翻成默认开：m2s 的主口径掉了 4.2 个点，而那是判据修好
**问题**：小怪落点默认开、第二 boss 落点默认关，这个不一致是不是缺陷？
**方法**：`fidelity --all` 只改默认值（`SecondTargetEnabled`：`null` / `""` / `"1"` 开、`"0"` 关），m2s 20 份 parse A/B；按机械规则重定 m2s 的 `dot` 棘轮。
**结果**：m2s 主口径 318/426 = 74.65 % → 300/426 = 70.42 %、`worldTicks` 4 982 → 4 651、`dot.applies.world` 814 → 789（日志侧 874、`rejectedCasts` 26 未动）；`dot.allTargets.offTargetWindows` 383 → 0、484/869 = 55.70 %；阈值 0.726 → 0.684；另两副本与 cast / buff 阈值一字未动。
**结论**：默认关时 371 发本该属于另一个 boss 的 DoT 全砸在主 boss 上，与禁止「add 合并为 boss」同形；默认值是有方向的判决，两个默认值互不一致本身就是缺陷；门槛随分母机械重定不算放宽。

## 60. 「世界在 untargetable 窗口停跳」先被判成假修复，再被判回真修复
**问题**：m2s 全目标 55.70 % 的缺口按目标拆开后，第二 boss 的 excess 与小怪格全灭是同一成因吗？
**方法**：在 `MeasureDotWindows` 挂 `DOTSPLIT_PROBE`（限定第二 boss / 小怪臂）逐类聚合；打印 excess 窗口的跳序列；在 `SimulatedCombatWorld.Time.cs` 的 `AdvanceStatuses` 加 `if (IsScheduleUntargetableAt(tickAtMs)) continue;`；再按 `fightName` 分组、只数诗人自己的原始日志复核。
**结果**：主目标 300/426 = 70.42 %、第二 boss 182/379 = 48.02 %（38 shortfall / 159 excess）、小怪格 2/64 = 3.12 %；159 个 excess 里 80 个至少一跳落在声明窗口内（364 跳）。加守卫后 lindwurm 346/410 → 381/410（92.93 %）、m2s 300/426 → 323/426（75.82 %）、allTargets 484/869 → 585/869（67.32 %），`logTicks`（4 868 / 6 007 / 4 720）与 `casts.strict` 逐位未变。
**结论**：两处缺口同源——世界在声明的 untargetable 段照常结算 DoT；撤回依据错在把 91 份不同战斗套同一个相对窗口（按 `fightName` 分组后 lindwurm 42 份缓存窗口内诗人 DoT 跳为 0），守卫保留，两条跨代尺子只动 DoT（29 470.97 → 29 457.80、mean potency 68 346 → 68 192）。

## 61. `cast-precision` 的塌陷是排除表只罚一侧
**问题**：`cast-precision` 三场 90.65 / 98.03 / 95.55 %，lindwurm 特别塌，是世界多打了吗？
**方法**：`PRECISION_PROBE` 在 `MeasureStrictCasts` 返回处按 `(ActionId, IsGcd, TargetId)` 聚合 `unmatchedWorld`，并按「最近同动作日志事件的时间差」分桶；再对 lindwurm 20 份 parse 的 `target: none` 施法做「补目标 vs 进排除表」A/B。
**结果**：551 条里 `1-no-log-with-this-action` 282、`3-log-twin-also-unmatched` 677（65 %）、`4-log-twin-was-taken-by-another-world-event` 76；时间差全为正（125–149 ms 265 条、100–124 155 条等）。lindwurm 361 条 `target: none`，世界能配上 346 条；precision 5 345/5 896 = 90.65 % → 5 691/5 896 = **96.52 %**，recall 5 345/5 582 → 5 691/5 943 = 95.76 %。
**结论**：排除表一边赦免日志、一边继续罚世界，同一件事被记两次；recall 一分不涨而分母更全、率也涨，才是真修好。

## 62. `cast-recall` 剩下的 956 条残差里，689 条与 `cast-precision` 是同一件事
**问题**：`cast-recall` 三场 95.76 / 97.00 / 93.81 %、956 条残差，是世界漏打吗？
**方法**：`RECALL_PROBE` 为每条 `unmatchedLog` 找最近三类世界事件（同动作失败尝试 / 同动作任意尝试 / 同键被接受的尝试）；按 `SubmittedAtMs − RecordedAtMs` 分桶。
**结果**：`hasAny=False` **0**；同键失败 267（`当前不就绪` 220、前提不满足 43+17、目标不可选 21、skipped 17）、同键被接受 689；被接受的 21 080 条里差 0 为 14 199（67.4 %）、1–100 为 6 192（29.4 %）、>100 为 689（3.3 %），与 `unmatchedWorld` 689 完全相等。换锚点可达 recall 98.75 % / precision 100 %。
**结论**：689 条是同一物理事件在两侧各记一次残差，不是漏打；换 `RecordedAtMs` 锚点等于用日志时刻自证日志时刻，分母不变却把「时序保真」整条测掉——真问题是提交晚 100–500 ms（724 条走过重排队），该修重放的等待策略。

## 63. 689 条“推迟提交”全是排队排出来的，排队的边界压在动画锁上（成立）
**问题**：`cast-recall` 残差里那 689 条“世界确实打了、但提交比日志晚 100 ms 以上”的记录，是 GCD/复唱真的没好，还是重放器的等待策略太粗。
**方法**：在 `DirectWorldReplay` 里加三个探针——A 记 `row.T − world.MonotonicTimeMs` 为负的行，L 记已接受且推迟 >100 ms 的提交及其 `queuedMs`，Q 把每次重排队的等待量拆成 GCD 剩余 / 自身复唱 / 动画锁；另量 20 份 parse 的 oGCD 间隔与复唱负缺口。
**结果**：A `count=0`；L `count=736` 全部 `queued>0` 且 `late==queued`；Q `count=6373` 中 gcd-remaining 6280、own-cooldown 39、animation-lock 25，oGCD 553 条中 lock 341 / cd 212；oGCD 间隔落在 [595,700] 的有 581 条而 `DefaultAnimationLockMs=600f`；复唱缺口是常量 20–45 ms（3558 样本 676 条、短 179；3562 样本 164 条、短 22）。
**结论**：推迟全部来自重排队，oGCD 被拒只有动画锁与自身复唱两个来源，毫秒级记录误差正好压在 600 ms 锁的下沿；把锚点换成 `row.T` 会让 recall/precision 变成同义反复（98.75%/100%，689→0），放宽锁会让 m1s recall 从 94.1% 掉到 91.9%，所以世界不动，待办是重放器的时序模型。

## 64. DoT 断档的最后一环：只被动画锁挡住的那一发，一次重试都没有（成立）
**问题**：lindwurm 的 `dot-windows-main-target` 停在 92.9%，剩下 29 个窗口全是 shortfall（`excess=0`）——世界少跳的那几发卡在哪一项上，以及为什么一次重试都没有。
**方法**：`DOTSHORT_PROBE` 按目标聚合 58 条 shortfall；`DOTSTOP_PROBE` 打出 20 份 parse 的 1200/1201 状态事件与 DoT 施法；`rejworld` 探针在重排队分支打 gcd / cd / lock / wait；三档对照（只给 DoT 施法补锁、不限动作补锁、锁并入 `Max`）。
**结果**：boss 24 的 110 519 `Removed` 之后 3560 Iron Jaws 全部空转（`RefreshOnly` 不会新铺 DoT）；107 915 那发读数为 gcd=0、cd=0、lock=197、wait=0，因 GCD 臂的 wait 表达式不含动画锁而直接记成不就绪。限 DoT 施法且 `wait<=0` 才补后 cast/dot 为 95.12/100.00、96.89/92.08、93.02/83.57（基线 95.76/92.93、97.00/90.19、93.81/75.82）；不限动作 94.5/96.6、95.7/92.1、90.5/83.6；锁并入 `Max` 93.8/100、95.1/95.8、89.4/83.6。
**结论**：“判定里算锁、等待量里不算锁”让只被动画锁挡住的那一发连一次重试都拿不到；补上后 DoT 到 100.00/92.08/83.57 而 cast 只掉零点几。范围按代价划在 DoT 施法（判据用 `AppliesDot`，不抄 id），普通 GCD 不补——多推的那几次只有代价。

## 65. `dot` 剩下的失败是日志里某个 actor 单独离场，而重放只有一把主目标（成立）
**问题**：m1s/m2s 主目标 DoT 窗口的失败全是 excess（世界跳得比日志多），是伤害结算算错，还是重放结构表达不了日志里的目标切换。
**方法**：`DOTEXC_PROBE` 按落点给失败窗口分类；逐份 parse 还原 `targetabilityupdate`，按 `(targetID, 时刻)` 与诗人自己的 DoT 跳对齐；统计 >6 秒空档中含 `targetable=0` 的比例；再试两条捷径（写进全局 `segments`、按 parse 喂主目标离场区间）。
**结果**：m1s excess 22、m2s 70，全部落在主目标，日志在窗口内提前停跳而世界照 3 秒一跳；m2s 21 份 parse、9420 条诗人 DoT 跳中只有 3 条（0.03%）落在自己不可选中区间，426 个 >6 秒空档里 309 个（72.5%）含目标 `targetable=0`，11070 发 cast 中 2713 发（24.5%）落在某个 boss `targetable=0` 期间；全目标口径 636/869。
**结论**：日志是两个 boss 交替在场，重放只有一把主目标槽位，而全局 `FightWindow.Untargetable` 没有“一个关、另一个还开着”的语法；给 m1s 补全局段会让 cast 掉 538 发（7349→6811）而 dot 一分不涨，按 parse 抄 `targetable` 属于把答案当输入，故登记为“重放结构表达不了”，前提是先支持多目标时间轴。

## 66. `buff-battle-voice` 的塌陷是止边只认一种证据（成立）
**问题**：`buff-battle-voice` 与 `key-buffs-beyond-141` 在 m2s 同时 FAIL，两项共用 `MatchAnchoredBuffIntervals`——是容差太紧，还是止边少了一种本来就存在的证据。
**方法**：`BUFFPROBE` 逐条打印 `st / anchor / apply / remove / logDur / anchoredDur / startInside`；对已配上的 141 统计 `ws/we` 与 cast、apply、remove 的偏移分布；止边改成“时长差与绝对时刻差取更近”，起边不动；再用关掉新证据的 A/B 与变异验证。
**结果**：决定性样本 `wdur − logDur = 16060 − 15525 = 535 ms` 超过 `BuffWindowMs=300`，而 535 正是该发动画锁（applybuff 514279 − cast 513744）；已匹配区间里止边呈双峰（`we−remove≈−600` 与 `=0`）。改后三场 100/100/100，`key-buffs` 97.1/97.6/95.8（m2s 转 PASS），阈值文件未改，负控制全部保持。
**结论**：时长口径与绝对时刻口径在“世界末端跟着 applybuff 走”时等价、在“落在 removebuff 上”时差一个动画锁，代码只实现了前者；补上后者是补证据而非放宽容差——起边没动、两个口径都受 `BuffWindowMs` 约束、关掉新证据读数逐位回退。

## 67. 时间轴把可选中下沉到目标：DoT 从 83.57% 到 100%，代价是 cast 口径必须先修（成立）
**问题**：m2s 的 `dot-windows-main-target` 长期 83.57%（426 窗失败 70、`coverageShortfall` 恒 0），allTargets 73.42%——是容差、步进或落点问题，还是窗口本身表达不了两个目标的独立升降。
**方法**：先逐条证伪三个假设（100 ms 容差、16 ms 步进、加第二落点），再按 actor 还原 Red Hot / Deep Blue 的可选中区间并与 `m2s.json` 的全局 `segments` 对比；四处改动（补 targets、加 `ObjectId`/`BindTo`、DoT 结算查目标级区间、rerun 补 `actorGameIds`）逐条量。
**结果**：matched 行里 `logAtMs` 与 `worldRequestedAtMs` 之差三场全为 0（n=5932/7797/7575）；关掉第二落点 0.83568→0.83099；Red Hot 89570–152836 选不中 63 秒内诗人对它 0 伤害、对 Deep Blue 81 次；9420 跳中只有 4 条（0.04%）落在按 actor 区间，忽略会多跳约 858、实测多 318。生效后 dot 0.962441 而 casts 99.79→91.12；补 `ActorTarget` 335 hit/0 miss 只 +8；两侧共用 `HostileTargetFor` 后 casts 0.993808；`lengthMs` 532600→573300。
**结论**：全局窗口表达不了“一个目标关、另一个开”，DoT 结算绕过了 `TimelineTarget.Targetable` 直接读全局窗；修完 cast 99.81/99.80/99.38、dot 100/95.85/100、allTargets 100/85.64/91.94。代价是 cast 口径必须先修：旧缓存的 `actorTarget` 恒 0、日志侧目标自己拼，两侧不同源时同一发会同时算漏打与多发。

## 68. 删掉旧策略后威力从 21 665 掉到 19 415——这是新 owner 的起点，不是回归（成立）
**问题**：删掉旧 `Select`、固定自动起手与恢复择优后，威力从 21 665 掉到 19 415（阈值 20 600），这是同一策略的退化，还是新 owner 的起点。
**方法**：同场景重跑 `--ai-run` 与参考套件，逐项看 Iron Jaws、Blast Arrow 的使用次数，以及 `EventHorizonMs`（18 槽 = 45 000 ms）相对 `DotDurationMs` 的关系；并确认新 owner 是否带训练权重。
**结果**：potency 21 665→19 415、damage 24 128→21 782；新 owner 无训练权重；Iron Jaws 用 11 次（45 秒 DoT、120 秒战斗约需 3 次），Blast Arrow（25 784）一次未用而 16 496 用了 2 次。
**结论**：掉的是旧策略里写死的技能选择与视界，不是同一策略的退化，因此按新起点记录读数：MinPotency 20 600→19 000、MinDamage 22 950→21 300，MinGcdCount=48 等未降，缺口留给后续训练与视界。

## 69. 宿主“这一格还能织几个”没进状态，规划器会把交不出去的能力技排成首步（成立）
**问题**：复活在 18 000 ms 后整整 10 秒零动作，每帧 `intent` 都有效且指向同一发 oGCD 3558，而宿主每帧拒收——是判据错，还是决策主体缺一个事实。
**方法**：三版修法分别把判据写进 `IsLegal`、挪进候选域、只改宿主 `weavesThatFit`；再给 `PlannerState` 补 `WeaveSlotsAvailable` + `WeaveCapacityKnown`（判据用 `ExecutionWindow.GcdQueueOpenMs is not null`），`IsLegal` 加一条容量为 0 则 oGCD 非法，跑三套件。
**结果**：三版之后 CombatRoutine 分别为 28 红、20 红、11→14 红；真因是 `PlannerState` 里没有织入容量，宿主 `weavesThatFit = max(0, (GcdRemainingMs − AnimationLockMs − LatencyMs − SafetyMarginMs) / WeaveLockBudgetMs)`，GCD 一就绪分子即为 0；补字段后 Planner 797 条 0 红、CombatRoutine 11→2 红（只剩历史红）、`ReferenceSuiteTests` 24 688.88→24 897.03（+0.84%）。
**结论**：“决策主体不知道某个事实”与“判据判错”是两种缺陷，前者要加字段而不是改判据；判“读数存不存在”要问来源（`WeavesThatFit` 是无符号数，`>= 0` 恒真），`WeaveCapacityKnown == false` 时整条门不参与，旧路径逐位不变。

## 70. 前沿堆池化 + 节点预算 250：p99 从 12.86 ms 到 2.34 ms（成立）
**问题**：同一个求解器在真实帧预算里跑不完（p99 12.86 ms、max 25.24 ms、25.2 MB/帧），瓶颈在估值、状态拷贝，还是每节点 26 条候选的处理。
**方法**：一次性探针量 200 000 节点的每节点耗时与 `allocPerNode`，再拆 `CandidateActions`、`IsLegal`×26、`Apply`×26、`AdvanceToNextEvent`、状态拷贝；两笔改动各自量：前沿堆槽位池化、节点预算 2 000→250（沿质量轴扫 60–2 000）。
**结果**：17.2 µs/节点、23 498 B/节点；`IsLegal`×26 7.27 µs、`Apply`×26 11.27 µs、状态拷贝 0.375 µs、估值只占 9.1 ms/287.5 ms。池化 p99 11.53→10.45 ms、分配 25.2→10.1 MB（只快 9%）；预算 2 000 与 250 的 potency 逐位 26 585（150 档 27 595，但 4 条基准失效）。合并后 p99 2.41 ms、max 14.76 ms、2 753 547 B/帧、测试 413 s→99 s（quick run p99 2.34 ms）。
**结论**：成本在“每节点 26 条候选各走一遍 `IsLegal` 与 `Apply`”，不在估值也不在 GC——垃圾减 60% 只换 9% 时间。砍预算无损只能用质量轴证明；删掉那次 `IsLegal` 被 2 条红否掉，因为 `ScriptedKernel` 故意塞非法候选，搜索不能假定内核守约。

## 71. 播种与改进各拿一笔节点预算：最坏帧被记成“看起来正常”（成立）
**问题**：节点预算 250 的读数看起来正常，最坏帧是否被“播种与主循环各领一笔”掩盖了。
**方法**：读 `PlanDeadlineSearch.Run` 的分配：播种 `GreedyDiveForSeed` 拿 `min(nodeBudget, SeedNodeBudget)`，主循环再从 `expanded = 0` 拿满 `nodeBudget`；把两笔改成共井，量 `ExpandedNodes`、`lastExpanded` 与参考套件聚合。
**结果**：250 实际是 250+600，`ExpandedNodes` 只算主循环、`lastExpanded` 恒 250；改共井后为 219，`SeedShareOf = min(600, max(1, budget*3/4))`；`ExpandedNodes` 不能含播种（否则 1 条红：22-step plan from 39 expanded nodes）；聚合 24 897.03→24 928.96。
**结论**：预算被两处各领一次会让最坏帧的节点数翻倍而读数仍显示 250，等于把超支记成正常；共井后的总额才是真上限，播种份额要显式按比例给，且统计字段必须写清它数的是哪一段。

## 72. 路径拷贝吃掉搜索的 29%：把 `PlanStep[]` 换成不可变链表（成立）
**问题**：单节点成本里路径拷贝占多少，把 `PlanStep[]` 换成不可变链表能换回多少时间。
**方法**：对 23 条候选量“拷贝路径”与 `Apply` 的耗时；实现 `PlanPathLink`（不可变链表，`Length` 由调用方给），跑基准的 mean/p99/max 与预算 160/200/250 的套件。
**结果**：路径拷贝 7.8 µs / 23 候选，占 29%（`Apply` 19.5 µs）；改后 mean −15%、p99 −22%（2 294 700→1 786 800 ns）、max −77%（18 156 800→4 188 500 ns）；预算 160/200 各 4 条红，250 仍是全绿的最小档。
**结论**：路径拷贝是仅次于 `Apply` 的第二大项，链表把最坏帧的长尾削掉四分之三，而 mean 只降 15%——收益集中在长尾；预算不能再降，250 是“全绿”的下界。

## 73. 收在 2.38 ms 而不是 1 ms：这是算过账的取舍（成立）
**问题**：p99 已到 2.38 ms 而退出线是 1 ms——剩下的是拷贝、GC，还是搜索量本身。
**方法**：量纯拷贝占 `Apply` 与占节点的比例，估算“消除拷贝”后的下界；核对 200 ms 提前量与实测 p99 的余量，以及 empty / deadlineStops 读数。
**结果**：纯拷贝 8.6 µs 占 `Apply` 44%、占节点 25%，消除后也只到 1.8 ms；1 ms 只剩“少搜”或“增量状态”两条路；200 ms 提前量对 2.38 ms 有 84 倍余量，empty=0、deadlineStops=0。
**结论**：2.38 ms 是算过账的取舍而不是没做完，再往下要么牺牲搜索质量、要么改状态表示，当前余量下不值得付这个代价。
**边界**：视界加长、候选域从 23 扩到 30+、或宿主帧预算低于 4 ms 时，这个取舍不再成立，必须回来重做。

## 74. `casts.strict` 从 0.9938 掉到 0.9215 而 gate 仍报 pass：降阈值的另一面（成立）
**问题**：m2s 的 `casts.strict` 从 0.9938 掉到 0.9215 而 gate 仍报 pass（阈值 0.785）——是读数掉了，还是阈值把退化吃掉了。
**方法**：定位到把 `HostileTargetFor` 的 `actorTarget` 路由限回 DoT 族（7406/7407/3560）的那次改动，逐动作量损失发数；检查旧 schema 的 party 行 `actorTarget`。
**结果**：实际损失 549 发而非预估的 +8；16 495 的 290 条 party 行 `actorTarget` 为空（旧 schema）；修复后 m2s 0.993808，dot 1.0/0.958491/1.0、buff 0.986842/1.0/0.989796 不变。
**结论**：阈值 0.785 让 0.9215 静默通过，gate=pass 只证明没跌破下限、不证明没退化；`actorTarget` 这种后加列在旧缓存里是 0 而不是报错，路由口径必须两侧同源，否则“修一处、漏一片”。

## 75. 把视界按里程碑拉长：四处实测全部掉分，改动整段摘除（否证）
**问题**：把搜索视界按里程碑拉长（无条件 2×、加守卫、预算按比例、预算 8×）能否提高质量。
**方法**：四臂各跑参考套件聚合，并与 `MilestoneHorizonFactor=1` 的对照逐位比；再读 `BuffCarryValue` 与 `PassiveValueOver` 的近似方向。
**结果**：基线 24 928.96；无条件 2× 上限 24 608.53（−320.43）、加守卫 24 850.69（−78.27）、预算按比例 24 835.49（−93.47）、预算 8× 24 794.05（−134.91）；对照逐位回基线。
**结论**：`BuffCarryValue` / `PassiveValueOver` 是下界近似，跨度越长误差越放大到第一步，于是视界加长稳定掉分；代码整段摘除，常量保留作边界记录。

## 76. 接上模型产物装载之后三条 ALC 回收用例变红：`JsonSerializer` 的反射缓存把包 ALC 拴住了（成立）
**问题**：接上模型产物装载后三条 ALC 回收用例变红（包 ALC 不回收），是装载器持有了包内类型，还是序列化路径的问题。
**方法**：二分定位到 `PlanModelBundleSerializer`：默认 `JsonSerializer` 的反射缓存把包 ALC 里的 Dto 强引用住；改手写 `Utf8JsonWriter` / `JsonDocument`，保持 `mask` 仍为 base64、异常仍为 `ArgumentException`。
**结果**：回收用例复绿；`mask` 写成数组会被拒（golden vector 0 must carry a 9-byte mask）；最终 CombatRoutine 0 红/1603、ALC 26、Planner 797。
**结论**：反射序列化器会在默认 ALC 里缓存包内类型，任何跨 ALC 的产物反序列化都要走不建反射缓存的手写路径；契约字段（mask 编码、异常类型）不能顺手“现代化”，否则回收门会以“用例变红”的形式回来。

## 77. 倒计时期间的出手原来靠宿主写死 1.5 秒：把“落地延迟”补进事实模型之后由规划器自己算（成立）
**问题**：倒计时期间出手靠宿主写死 1.5 秒（起手表 `countdown:1500`、`opener.prepull`、`PrePullLeadMs=1500`）——是精度问题，还是“按下→落地”的延迟根本没被建模。
**方法**：把 `CountdownRemainingMs` / `InCountdown` / `PullAtMs` 放进规划状态，新增 `PrePullLandingDelayMs=1200`，`hitsTarget` 判据改为“有威力或带敌对目标前提”，删掉写死预拉并放开宿主窗口，`InCombat` 优先。
**结果**：potency=3 255、gcd=6、ogcd=11、firstGcd=10 500；剩 1 500 按下、落地在 11 700（余 300 踩线）；`BardPrePullTests` 9/9、`CountdownEpisode` 3/3、CombatRoutine 1 615/0、Planner 797/0、Fidelity 209/0。
**结论**：写死 1.5 秒是宿主替规划器猜“落地延迟”，补进事实模型后同一发由搜索自己排出；延迟是职业事实（1 200 ms）而不是宿主常数，预拉窗口应随剩余时间与落地延迟联动，否则倒计时一改长度就要重调常数。

## 78. 教师管线把“搜索视界”当成了“真实终点”：三条对照臂在同一个不可能被证伪的分母里比较（成立）
**问题**：`train-model` 每一行都报 `terminated=terminal`、`HorizonReached` 一次不出现、截断率恒 0，三条对照臂是否在同一个不可被证伪的分母上比较。
**方法**：把终点改成调用方声明的 `fightLengthMs` 并与内核视界对齐，走滚动教师、段数由“剩余时长 / 段长”算出；扫段长与预算；线性臂与 MLP 各算各的特征编码，但共用同一个 `PlanDatasetSplit`。
**结果**：段长 4 000/预算 8 000 得 `examples=0 truncated=185`、`budget-reached=179`，预算 500 000 仍全 `budget-reached`；段长 1 000/预算 500 000 得 `examples=86 truncated=77`、7 秒。最终 `validationMSE=22326`，MLP 是线性的 1/1006、盲猜的 1/6853；逐阶段走到真终局：MinimalVerifiable 4/4、BasicMechanics 32/32、FullCycle 32/32，而 NonStandardResources 8/32、Disruption 8/32、Obligations 2/31。
**结论**：终点的值一旦与“这轮搜多远”共用一个变量，`HorizonReached` 就结构上不可达，而报告依旧整洁；同批可比指同一批留出状态而非同一行数字，默认值要按“能不能产出结论”选（预算 500 000、段长 1 000），不是按跑得多快选。

## 79. 把 dev 产物接进生产估值，读数掉了一半：模型“能不能用”必须由产物自己声明（成立）
**问题**：已装载、已过形状/身份/黄金向量校验的 dev 产物没人使用；接到生产估值后读数掉一半，是接线错，还是产物不够格。
**方法**：把 `LoadedPlanModel` 接到 `EstimateReturnToGo`，对“不装模型”与“装 dev 产物”两支各跑生产读数；再给产物加 `PlanModelCertification { Development = 0, Certified = 1 }`、把认证等级放进内容哈希、缺字段读成 Development，生产入口用 `IsUsableForProduction` 分界。
**结果**：GCD 48→31、DoT 跳伤 1 780→0、威力 19 415→12 840；产物自述 `source=dev-uncertified`、`certification=none scope=development-only`，86 个样本、验证集 24 行，`normalizationMean` 里大量分量彼此相同（`OffsetRemainingMs = 6600`、`GcdSlot = 2500`）。加字段后回到 48 / 1 780 / 19 415，Planner 797/0。
**结论**：“已装载”不等于“已在用”，“已在用”也不等于“够格用”，够格必须由产物自己声明并进哈希，默认方向取“少用”（缺字段=Development）；坏产物与不够好不能合成一条门——前者该让 ACR 起不来，后者只该让模型不进估值。

## 80. 两条损失臂的读数原来不可互比：把 nats 乘上威力²，就印成“验证比训练差 7000 倍”（成立）
**问题**：MSE 臂与成对排序臂被并排印在同一张表里（`34339.2/42091.5` 与 `0.309273/0.458302`），两臂的量纲是否可比。
**方法**：检查 `PlanMlpTrainer.Train` 末尾统一的 `measureScale = targetScale * targetScale`（`targetScale=204.807`），按损失种类分别定标；改用同一批留出样本上的排序一致率 `PlanRankingEvaluator.Measure` 比较，`--loss both` 在同一批样本上各训一遍。
**结果**：成对 logistic 是无量纲 nats，乘 41 946 后 0.458 被印成 19 212，与 MSE 的 42 091 只是同乘一个常数的巧合；同批 882 对上 ranking：blind 0.0000（0/882）、linear 0.4989（440/882）、mlp-mse 0.7540（665/882）、mlp-pair 0.7585（669/882），差 +4 对；`--loss mse` 逐位复现 `bundleHash=bfb0d5ff…`。
**结论**：两臂单位不同时并排印数等于隐形造假，必须印出单位或换成消费者在意的量；排序一致率把“函数类差多少”（MLP 0.7540 对线性 0.4989）与“损失臂差多少”（+0.0045）分开，后者不足以支持换默认臂。

## 81. 价值模型把“继续打”估成“继续等”：装进生产估值后一发 GCD 都交不出来（成立）
**问题**：装上 `LoadedPlanModel` 后整场零动作（多个 seed 全 `model=0 gcd=0/56`），是接线错，还是模型输出的方向错。
**方法**：三组探针——在 `TryModelledValue` 统计调用数与值域，固定 `now` 只改视界看估值形状，保留全部接线只把返回值换成常数 0 作对照臂。
**结果**：`tried=45056 ok=45056 rejected=0`，值域 116625.0–117501.5（跨度 877，相对 117171 约 0.75%）；`now=100` 时 H4000=117490、H37500=117392（时间越长估值越低）；首步全是 `Wait`（waitFor=600），`ReadFirstIntent` 因此两条 lane 都不出手；常数 0 拿到 17 840 威力 / GCD 53。
**结论**：表层是 `RankOf` 用 `V(next) − V(start)` 排序、模型给了反向单调，于是前沿奖励“烧表”；深层是训练特征 `OffsetRemainingMs` 只有 6 个课程取值（600–20 000），生产喂 37 500（1.875 倍外推），上下界只保证不越界、不保证在分布内。这一步只做定位与制动，凭据门拒绝签发。

## 82. 特征行里有三列只在教师侧有值，生产侧恒为默认：模型学的是一份生产看不到的描述（成立）
**问题**：重训后离线 ranking 0.8523，端到端仍 `model=0 gcd=0/255`——模型学的特征描述与生产能看到的不是同一份。
**方法**：在 `TryModelledValue` 按训练统计对 68 维特征算 z 分数，打印所有 z 绝对值超过 4 的列；再逐项修（`LookAheadMs` 统一、`CombatEndMs` 抹回未知、`Mp` 抹 0、视界恒为常量），每修一项量一次端到端。
**结果**：三列三种错法——`Mp` 训练侧恒 10 000、生产侧恒 0，尺度退化成 1 ⇒ z=−10 000（该列零处读取）；`CombatEndMs` 已知→+60 576、未知→−360 498；`OffsetRemainingMs` 在搜索内部从 37 500 缩到 36 900 ⇒ z=−600。修 `LookAheadMs` 后仍 0，再抹 `CombatEndMs` 仍 0，再抹 `Mp` 到 2 210 / gcd 4，视界恒常量后到 75 250 / gcd 187。
**结论**：“每一维都写进特征”不等于“每一维在生产侧都有值”，常数列的归一化尺度退化成 1，会把两侧默认值之差放大成上万 z；`certify-model` 仍判 WorseThanBaseline（75 250 对 97 200），ACR 继续走闭式。
**边界**：样本量不是唯一瓶颈——403 个样本把 ranking 推到 0.8788，端到端却从 75 250 掉到 14 960，偏差在标签口径与生产可达状态之间；`OffsetGaugeSlotCount` 仍 z=−5。

## 83. DoT 缺口先被读成“表示缺失”，实际是“采不到”；而把采样加深之后端到端反而崩了（部分成立）
**问题**：模型 DoT 只有基线的 27%（1300/4815），是采不到、特征看不见，还是网络没学会——`examples=289` 对三者同形。
**方法**：加 `dotCoverage` 读数（扫 `Enemies[i].Statuses[j]`，判据 `slot.IsUsed && slot.DotSnapshot.IsLocked && slot.IsActiveAt(now)`，不靠 id 白名单）；把采样深度做成参数 `--walk-steps`，扫 4/6/8/12；在同一批留出 seed 上分两批独立复核端到端。
**结果**：深度 4 时 `rows=22/265 slots=22`（8.3%，每行恰好一条）；深度 4/6/8/12 的 DoT 行/槽为 22/22、39/44、63/67、85/97，`slots>rows` 从深度 6 起出现。端到端：深度 4 为 130 860/142 975、6 为 162 885/167 035、8 为 23 980/45 065、12 为 19 110/未测——单峰在 6，再深两档塌到深度 4 的三分之一以下。
**结论**：“采不到”这一支成立，“更深更好”不成立；崩塌已排除样本不足（深度 12 截断最少，120 条）、确定性（同参数 `bundleHash` 逐位相同）、覆盖率（深度 12 是深度 4 的近 4 倍），机制未查清记 UNTESTED。默认取峰 6（产物 examples 289、端到端 85 905/97 200、dot 2 540/4 815），仍打不过基线。

## 84. 倒计时期间提前 14.9 秒开掉 25 秒爆发：`PullAtMs` 从来不是搜索里的一个边界（成立）
**问题**：倒计时 15 000 ms 内提前 14.9 秒开掉两发 25 秒爆发（raging-strikes、battle-voice），是估值太小，还是“等开怪再开”根本不在搜索空间里。
**方法**：三组隔离实验逐组重编重跑——①加成价值按开怪时刻起算（330→132）；②节点预算 250→20 000（80 倍）；③倒计时期间加成价值记 0；再查 `BardEventSchedule.Walk` 的事件边界清单。
**结果**：①两发都在、逐位不变；②两发都在、逐位不变；③两发全部消失。真因是 `RankOf` 只计已挂上的效果、不含“以后还能再开”的选项价值，而 `Walk` 里没有 `PullAtMs`，从当前时刻到开怪没有任何边界可停。修法为加成价值记 0 + 新增 `PlanEventKind.PullBoundary`（排在 `WaitBoundary` 之前，`KindCount` 19→20）。
**结论**：提前出手不是估值偏小，而是缺少“推进到开怪”的边，只调数值会得到相反结论；修后 `early=0`、首发起手 `stormbite`、`--ai-run` 六阶段全过（potency 20 620），并把“一个阈值管三件事”拆成三格。

## 85. 归一化只按训练集的方差缩放、不设上界：生产侧 z 到 400，模型给排序叠的是噪声（成立）
**问题**：特征从 68 维扩到 113 维后离线全面改善、在线全面恶化（gain 96 396.9→77 684.4、gcd 213→135），是训练不足，还是生产侧输入越界。
**方法**：按 `FitNormalization` 的 `(mean, scale)` 对 5 个 seed、390 万行逐列统计 z 绝对值超过 8 的行数；四组交叉读数（夹负输出、夹输出上界、夹输入 z）；最后把上界写进 `PlanFeatureNormalization.Apply`，训练与推理共用。
**结果**：`col=36` 有 86% 的行超界（maxAbsZ 234），`col=2` 是 `OffsetGcdDurationMs`——训练集恒 2500、scale 退化成 1，换一把速度不同的武器就是 2100 ⇒ z=−400，20 多列同形。只夹负输出 gain 61 290（更差）；夹输出到 [0,500]/[0,1500]/[0,4000] 逐位 96 401、gcd 230；夹输入 z 到 ±1/±2/±4 得 106 926/105 416/108 281。取 `MaximumAbsoluteZ = 4f` 后 gain 108 267、gcd 218，离线 ranking 0.8443→0.8447。
**结论**：“离线涨、在线跌”的签名是生产侧输入无界，归一化必须有上界且上界要进 `Apply` 让两侧同源；夹输入比夹输出好 10 个百分点，只夹一侧不是修（噪声是双向的）。缺口仍有 13 133/121 400（10.8%），`iron-jaws` 0 发、dot 1000/4815。

## 86. `iron-jaws` 发 0 发的真因是目标槽只写“DoT 条数”、不写“是哪条”（成立）
**问题**：`iron-jaws` 0 发（闭式 17 发）而 `stormbite` 也 0 发，是样本不够，还是目标槽表达不出“挂着哪一条 DoT”。
**方法**：读 `PlanFeatures` 目标槽（+6 挂几条、+7 最早一条的剩余），对照 `Facts.g.cs` 里 stormbite 7407 与 caustic-bite 7406 各挂一条 45 000 ms DoT、iron-jaws 3560 要求两条同时在；给槽位加两条身份位并量逐动作表；再试加深随机游走与 `WalkDotAges` 两条采样路。
**结果**：`stormbite` 0→9 发、dot 1 000→3 730/4 815、gain 108 266.7→114 681.2（基线 121 399.9，94.5%）、gcd 218→224、离线 ranking 0.8447→0.8501；`iron-jaws` 仍 0（`dotCoverage rows=39/289 slots=44`）。加深到 `--walk-steps 140` 使离线 0.8138→0.9452，但在线 gain 崩到 26 409 / gcd 37；`WalkDotAges` 端到端 81 474.4 / gcd 175，比不做还差。
**结论**：动作前提点名了某个状态，输入就必须能读出“它是不是挂着”，只写条数会让两种缺法同形；加深采样是拿在线换离线（分布被推出开局轨迹），两条采样路都已回退并逐位验证回到 108 266.7 / 218。

## 87. 两处“训练集里没有这个局面”：DoT 预铺与 `MaxEpochs` 被撞到（成立）
**问题**：修完 DoT 身份后 `iron-jaws` 仍 0 发、dot 只有 2 690/4 815，且 `bestEpoch=100 epochs=100`——这两个读数是否同源。
**方法**：加 `PlanCurriculum.PrimeTargetDots`（判据是 `Apply` 之后 DoT 覆盖条数变多，不写死动作 id，用 `IsLocked && IsActiveAt` 计数），只对一半起点预铺；`MaxEpochs` 100→400，`Patience` 仍为真正停止条件，测试改为断言下界。
**结果**：`dotCoverage` 39/289（13.5%）→133/248（53.6%）；只加预铺时 dot 4 055、iron-jaws 8、gain 110 431.2（91.0%）、gcd 220；再解 `MaxEpochs` 后 dot 3 025、iron-jaws 3、gain 115 274.6（95.0%）、gcd 224，而离线 ranking 0.8548→0.8116、validationLoss 48 048→62 175。
**结论**：只加预铺时 gain 反而下降，是因为同一轮撞了 `MaxEpochs`——dot 涨、gain 跌、epochs 撞上限三个数必须一起看；`bestEpoch == MaxEpochs` 是缺陷读数，抬开上限再比。离线与在线反向时先怀疑样本分布而非网络容量，剩余 6 125（5.0%）缺口来自稀有局面。

## 88. 给 DoT 续期加势函数：DoT 覆盖从 3 025 拉满到 4 815，同时把刷新变成 spam（否决）
**问题**：`TransitionReward` 只看切片内的直伤与 `PassiveValueOver`，续期顶掉的剩余跳伤不在任何一项里，能否用势函数或显式扣除把“被覆盖的收益”表达出来。
**方法**：依次实现并各跑门禁与端到端：①势函数差分 `φ(s)=PromiseValueOver(s)`；②按旧到期时刻显式扣除被顶掉的跳伤；③只记“新快照比旧快照差”的差额；④先给部分起点预铺自增益再挂 DoT，让“高倍率快照被更差快照重拍”的局面出现。
**结果**：①dot 3 025→4 815/4 815、gain 117 243.7（99.06%）、gcd 232，但 IronJaws 12 次（上限 10）、刷新间隔缩到 14.3 秒，门禁 7 条红；②gain 112 893.4（91.4%）、iron-jaws 2/17，且属重复计价（跳伤仍由后续推进边结算）；③gain 115 274.6 与基线逐位相同、闭式基线 121 675.2、`bundleHash` 未变，说明训练集里这一项零出现，2 条红；④ examples 248→217、validationLoss 62 174.7→140 479、gain 112 805.3（92.9%）、dot 1 240。
**结论**：四种实现全部否决并撤销——在任何静止量上做差分或全额扣除都不等于净收益（势函数漏计成本、全额扣除虚增成本、差额式语义正确但训练集无此局面），且采样造不出被覆盖的局面；正确形态是显式结算 `max(0, 旧快照剩余期望跳伤 − 新快照到新到期的期望跳伤)`，但须先让训练集出现受控对照对，否则教师与在线不同账。

## 89. 给可存资源定价：把 `apex-arrow` 从“花 140 换 140”变成零收益（否决）
**问题**：`TransitionReward` 只算流量，`PlannerState` 里攒了多少资源从不进奖励，攒到上限后多出的部分被 `Math.Clamp` 静默吃掉——能否给存量定价。
**方法**：新建 `BardResourceValue`（一点资源价值 = 能换到的最好一发“威力 ÷ 消耗点数”，扫 `BardActionTable.Actions` 现算：灵魂之声 `apex-arrow` 140/100=1.4、诗心 `pitch-perfect` 220/4=55），在 `RewardOfTransition` 加 `Gain(before, after)`；保持线性、溢出不给负数项、靠守恒量保证一次循环净额为 0；重训后再比。
**结果**：`--ai-run` free 20 620→20 205；模型 gain（旧产物）115 274.6→110 421.9、（重训后）86 540.8（−25%），gcd 224→191，而离线 ranking 0.8116→0.8222；闭式基线反而 121 399.9→122 770.7。
**结论**：定价错在分子——100 点灵魂之声真正买到的是 `apex-arrow` 的 140 加上解锁 `blast-arrow` 的 700，共 840 威力（8.4/点），按 1.4 定价让 `apex-arrow` 在 37 500 ms 视界里变成“花 140 存量换 140 流量”的零收益；改成 8.4 等于把 `blast-arrow` 的 700 提前记账，属重复计价。代码整段撤销，留给能同时看见两发的整段轨迹。

## 90. 全对一致率与在线表现反序：组内一致率才是搜索要优化的那个量，但换成组内损失并没有变好（部分成立）
**问题**：加深采样后全对一致率单调上升而在线下落，哪个一致率才是搜索要优化的量，换成组内损失能否变好。
**方法**：同一装置只改 `--starts`（8/16/32），并列全对一致率与新增的组内一致率 `MeasureWithinGroups`、标签分辨力 `siblingGaps`；再实现 `PlanTrainingLoss.PairwiseWithinGroup`（只在同一轨迹内配对）并在同一划分上对照三条臂。
**结果**：starts 8/16/32 的全对一致率为 0.7058/0.8116/0.8582，组内为 0.7203/0.6966/0.6692，在线 gain 为 103 145.1/115 274.6/112 831.1（16 见顶）；`siblingGaps` 中位数 211.5/267.6/264.2，97% 的对超过 1 分阈值。三条损失臂在同一 178 对上给出同一批 124 对：全对为 0.8116/0.8096/0.5559，组内均 0.6966，组内臂 gain 92 917.3、gcd 200。
**结论**：组内一致率才是与在线同向的量（全对一致率里多数是跨 episode 的大分差对，搜索要分辨的是同父兄弟对），但按组内配对训练没有买到组内那 30%——三条权重不同的臂给出同一批答案，剩余 54 对更像仿真标签的天花板（UNTESTED）。读数与用例留下，组内损失不作默认。

## 91. 存量尾项（灵魂之声 / 诗心层 / 碎心箭充能）并进闭式估值：三轮读数全负，路线删除（否决）
**问题**：四条要求（歌不该唱满 45 秒、诗心攒 3 层、灵魂之声 ≥80 且打进爆发、军神留碎心箭给下一轮放浪神窗）归并成“资源越攒越值钱、攒到封顶就白溢”，能否用闭式尾项给存量定价。
**方法**：给 `BardValueEstimator` 加第四项 `StockValueOf`（三类存量各自算“到下一个放浪神窗能兑现多少威力”），窗口时刻由 `BardSongCycle.TryMsUntilNextWanderers` 从当前歌推出（该纯函数随估值链一起删除）；默认关，只开候选臂、基线臂永不开；`eval e2e --stock --seeds=0:32 --episode-ms=150000` 跑三档。
**结果**：三类全量 mean −2.000%（CI [−2.851%, −1.127%]）、gcd +313；去掉碎心箭项 −0.540%（[−0.925%, −0.160%]）、gcd +76；溢出改真实扣减 −2.261%（[−3.009%, −1.475%]）、gcd +287；三档硬项全过、`violations=0`、`dotUptime` 不动。
**结论**：尾项确实进了搜索、也没让它打错，只是让它不打——存量价值加在终端而不是动作边际，“持有一份永远兑现的存量”恒等于“现在就兑现”，GCD 被花到别处。这是形状问题而非某一类别的 bug，路线删除；为它写的两个纯函数（`CycleOffsetMs` / `TryMsUntilNextWanderers`）后来也随估值链一并删除。

## 92. 给“打进爆发”加候选域等待门：九天连箭无效应，绝峰箭 / 爆破箭越等越差（否决）
**问题**：参考套件最大缺口 `burst-window-actions`（lindwurm 17、m1s 22、m2s 23）都是“资源攒着、但没在三条增伤同时挂着时交”，能否加一道候选域等待门。
**方法**：新增 `BardAlignmentGate`，预测三条增伤最早同时挂上的时刻（各开关 `IsLive→now` / 有充能 `→now` / 否则 `NextChargeAtMs` 取最大），放行时刻 = 预测时刻 + 一个 GCD，距现在超过 `LeadMs` 就攒着；扫 12 秒 / 3 秒，覆盖九天连箭与绝峰/爆破，32 seed 配对加 64 seed 留出。
**结果**：九天连箭 `LeadMs=12 s` 时 KPI 17/22/23 逐位不变、32 seed +0.340%（CI [+0.064%, +0.628%]）、11/32 改善，但留出 64 seed 逐位 +0.000%；九天加绝峰/爆破后 21/34/20 且新增 `resource-waste`，`LeadMs=3 s` 同；只在三条全挂时交 21/23/21、32 seed −1.691%（CI [−2.162%, −1.225%]）。追踪显示九天连箭转好时到下一窗集中在 84–97 秒。
**结论**：“预测窗”与 KPI 的“三条增伤同时挂着的极大帧段”不同源，门在离线夹具成立、真实场次空转；绝峰箭是无复唱、靠量表的 GCD，等窗的持有成本高于收益（−1.7%），冲突的代价落在负的一侧。整条路线删除，缺口记为有意接受的偏差。

## 93. 让候选级先验改 GCD 的首步：越让越差，单步打分不能替搜索排序（否决）
**问题**：候选级先验离线 top-1 0.845、后悔 37.8 威力（闭式 0.211/543），能否用它替换搜索方案的首步。
**方法**：`eval deviants --pairs` 采同父 165 维特征与每候选实测回报（强制这一发、生产搜索续跑到底），`eval fit-candidates` 拟合线性“动作 × 状态特征”打分器；搜索给出方案后，若先验首选领先首步超过余量就替换第一步；32 seed 配对扫 0.15–2.5。
**结果**：余量 0.15/0.3/0.6/1.2/2.5 的 mean 为 −16.76%/−12.34%/−0.73%/−0.37%/−0.25%，改善 0/32、0/32、13/32、15/32、1/32——单调趋零、从不为正。改成只覆盖 oGCD 后同一扫描 0.3→+0.80%、0.6→+0.95%（CI [+0.35%, +1.60%]）、1.2→−0.13%，留出 64 seed +0.69%（CI [+0.20%, +1.18%]，46/64）。
**结论**：单步标签与轨迹目标不同构，用局部最优替换首步会让方案其余步骤仍按旧首步算、下一帧相位已经错开，误差沿轨迹复利；搜索擅长 GCD 序列、单步打分擅长离散 oGCD 的先后，只保留 oGCD 那一半。另：把“先验没意见”读成“反对”会让读数随余量单调回升，那是接线缺陷的指纹。

## 94. 把内核资源门接进生产 L1：KPI 对齐改善、吞吐净负（否决）
**问题**：生产 L1（`GreedyCandidates.Collect`）只调 `BardSongCutGate` 与窗外开关门，内核已有的 Apex / 九天连箭 / 碎心箭 / DoT 续期门从未进入生产候选域；把它们接进去，能否在“原始吞吐跌 ≤2%”的前提下改善 PP 低层浪费、DoT clip 与窗口动作。
**方法**：接入 `BardBurstAnchor`、`BardApexGate`、`BardPitchPerfectGate`、`BardHeartbreakGate`、`BardDotRefreshGate`；再做四种隔离——只改估值（Apex bank、DoT 窗内 20 秒快照例外）、三增伤全挂才挡、只留 Apex+DoT 两门、全部门撤掉；20 拷贝 KPI 全表 + 三轴 `fflogs-benchmark`。
**结果**：全门 KPI 22/6/23 → 27/3/21，PP 浪费 26/50/51 → 1/2/2、clip 26.99/23.17/14.82 → 3.09/3.12/7.83、own-buff 0.659/0.417/0.434 → 0.718/1.0/0.812；但 benchmark 76 125/100 115/88 205（compensated 0.972/0.972/0.932），低于基线 77 580/103 695/91 915（0.990/1.007/0.971），Apex 全窗 0 发，snapshot-net 184/378 vs 基线 654/611。只留 Apex+DoT 为 75 650/98 960，撤掉窗门为 76 110/100 160/87 755；**全部门撤掉后逐位回到 77 580/103 695/91 915**，证明损失来自候选域删动作，不是 Apex 计价或 DoT 例外。
**结论**：门把“KPI 对齐”换成了“少打”，而 L1 目标是吞吐，删除的施法价值高于对齐收益；与 §92 同形，候选域硬等待门在自由轴间距上净负。四文件全量回退，不再加硬门；要让“等”有正收益，只能把 `WindowOptionValue` 放进 L1 叶节点（P2），而不是继续删候选。

## 95. 只保留三类“存量会白交”的资源门：真实轴与入包 R 双正，PP 浪费近零（成立，保留子集）
**问题**：§94 证明全门净负，但损失是否来自 Apex/DoT 这两类高价值窗口动作，而非资源门本身；能否只挡“现在交出去会把存量作废”的三类，保留吞吐。
**方法**：生产 `GreedyCandidates.Collect` 只接 `BardBurstAnchor.MayOffer`、`BardPitchPerfectGate.ShouldOffer`、`BardHeartbreakGate.ShouldOffer`，不接 `BardApexGate` / `BardDotRefreshGate`；同构建跑三轴 `fflogs-benchmark`、`eval kpi` 全表、入包模型 5 拷贝 `eval two-layer`。R 必须显式 `--model=src/AEAssist.ACR.BardAI/Resources/directive-policy.txt`；默认 artifact 模型是 cf 产物，接门后会假跌到 0.87。
**结果**：`fflogs-benchmark` 78 000/105 000/92 565，基线 77 580/103 695/91 915；compensated 0.996/1.020/0.978，基线 0.990/1.007/0.971。KPI 总数仍 22/6/23/75，但 PP 浪费 26/50/51 → 2/4/0，m1s `burst-window-actions` 21→18、own-buff 0.417→0.5625；lindwurm/m2s 的窗口与 own-buff 未改善，m2s `dot-snapshot-net` 仍 185.5。入包模型 R 1.1251/1.0160/1.0334，基线 1.1053/1.0062/1.0117。
**结论**：资源门不是全负——“诗心/碎心/锚”三类只挡会白交的存量，放行 Apex/Blast/DoT 后，真实轴三场吞吐、补偿比、入包 R 全部高于基线，PP 低层浪费接近归零。保留该子集；窗口对齐与 own-buff 仍缺，交给 P1 教师排程标签与 P2 `WindowOptionValue`，不再扩门。

## 96. 教师 fallback 改成“下一发在前方 3/8 秒就保留”：R 不升反降（否决）
**问题**：教师无参考动作时一律 `ReleaseEverything`，只在动作前 0.8/1.4 秒才挡，蒸馏模型因此学不到提前攒资源；若按“未来 8 秒内要用的 Release 组先 hold”改标签，能否让 34 维 G1 学生超过入包模型。
**方法**：`ReferenceDirectiveProvider` 预扫 `_cursor` 之后 `PoolHorizonMs` 内的参考动作，按组清位；两档 8 秒 / 3 秒分别重训 34 维 G1（20 拷贝 × 2 训练集，120 epochs），5 拷贝 `eval two-layer --model=<新模型>`；8 秒档另嵌包跑 KPI 全表。教师代码随后回退。
**结果**：8 秒 R 1.0950/0.9965/1.0033，入包（同一三子集门）1.1251/1.0160/1.0334；KPI 24/3/24（基线 22/6/23），burst 17/19/13（基线 11/18/13），own-buff 0.591/0.540/0.434。3 秒 R 1.1249/1.0144/1.0272，与入包持平/略低，未做 KPI。
**结论**：只改 fallback 排程不成立。8 秒档把“提前攒”教得过头，真实轴吞吐与对齐同时下降；3 秒档退化成近似入包。瓶颈不在“教师不懂排程”，而在“特征永远按全开构建 + 线性头 + free 轴选模型”；要修应先让训练/推理特征同源，并改用 KPI 复合分选模型，fallback-only 不再重试。

## 97. 训练/推理特征同源：G1 学生仍低于入包模型（否决）
**问题**：`TeacherDirectiveProvider` 与 `ModelDirectiveProvider` 都按 `ReleaseEverything` 构建 gain 特征，学生看不到“自己当前位图下”的候选收益；若训练时用教师位图、推理时用上一帧位图构建特征，能否补上 pooling 标签。
**方法**：两处改为传入当前/上一帧 `BardDirective`；用同一条 G1 参考推导标签重训 34 维学生（20 拷贝 × 2 训练集，120 epochs），5 拷贝 `eval two-layer --model=新模型`。样本数从约 7 100/副本降到约 4 400/副本。
**结果**：R 1.1147/1.0049/1.0204；入包（同一三子集门）1.1251/1.0160/1.0334。三场都略低，没有 KPI 提升迹象；未嵌包跑 KPI。
**结论**：特征同源不是瓶颈；剩下的差异更可能来自 10 个线性头的容量、`ReleaseEverything` 隐含的“选模型只看 free 轴 R”准则，或训练集只有两个参考套件。两处代码已回退，不再重试单点特征开关。

## 98. Apex 满层计价 / 窗口成形窄门：吞吐微涨、快照变差（否决）
**问题**：Apex 在灵魂之声 80 层就被 L1 交掉（Blast 解锁收益 700），从不进爆发窗；若在满层 100 时不再扣存量机会成本，或在“三个伤害开关已转好/正在成形”时压一两秒，能否把 Apex 推进窗内而不长期囤积。
**方法**：
- A. 满层计价：`ResourceDelta` 在 `soulVoice >= 100` 时把 bank 置 0，其余仍按 7/点；不接 Apex 门。先误写成 `direct - bank` 导致 direct 双计，实测 72 850/96 775/86 600；修正为 `blast - bank` 后与三子集完全一致。
- B. 窗口成形窄门：`BardBurstWindow.IsTripleBuffReady`（三开关全就绪）或 `IsTripleBuffForming`（已挂 1–2 个）时跳过 Apex；trace 显示 366.3 s 的 Apex 从 367.2 推到 373.5、Blast 375.6，确实进入 w4 窗。
**结果**：B 的 `fflogs-benchmark` 78 155/105 070/92 705（三子集 78 000/105 000/92 565），comp 0.998/1.021/0.979；但 KPI lindwurm `dot-snapshot-net` 641.7（BELOW-MEAN，三子集约 670.6）、`dot-clip` 30.3 s/min，m2s own-buff 0.343（三子集 0.403），burst 仍 11/18/13。A 与三子集逐字节相同，说明 Apex 实际在 80 层就被交掉，满层分支根本没有机会触发。
**结论**：Apex 的问题不是“满层计价”，而是“80 层即时换 Blast”本身；窄门只挪动了个别 Apex，代价是 DoT 快照/剪裁变差，吞吐增益在噪声内。两条都已回退。要真正让 Apex/Blast 进窗，必须把“等待窗口”的期望收益放进叶节点（P2 `WindowOptionValue`），或改 L2 的 Fire/Release 时序，而不是继续在候选域加门。

## 99. KPI 直接选 L2 模型：现有候选没有优于入包（否决）
**问题**：`eval two-layer` 只用 free 轴 R 选模型，会奖励吞吐；能否直接用五原则 KPI 比较候选模型，选一个窗口/浪费更少的位策略。
**方法**：给 `eval kpi` 加 `--model=<path>`（经 `EpisodeEvaluation.Evaluate` 的 `net` 参数注入 `BardPolicyOptions.Net`，不改嵌入资源、不重编译）；对 `artifacts/two-layer/` 下 6 个候选跑同一组 `--suite=reference --thresholds=config/thresholds-7.5.json`。
**结果**：入包（imitation2）仍是最好的一组：lindwurm burst 11、own-buff 65.9%、dot-uptime 95.1%、snapshot 670.6 PASS、PP 浪费 2；m1s burst 18、own-buff 56.2%、snapshot 900.4 PASS；m2s burst 13、own-buff 40.3%、snapshot 267.8 PASS、PP 浪费 0。`cf6` 的 KPI 与入包逐项相同（尽管 free 轴 R 只有 0.876）；`sched`/`sched3` 的 burst 17/19/13 与 12/19/10、own-buff 59.1/54.0/43.4 与 59.1/59.1/38.0，均没有整体更好；`featfix` 的 KPI 更差（burst 16/18/13，m2s snapshot 95.8）。
**结论**：KPI 选模型工具可用，但现有候选没有能同时改善 burst/own-buff/浪费的；free 轴 R 与 KPI 不是同一条尺子（cf6 即反例）。KPI 只能当选模型的**门**，不能进训练目标（[evaluation.md](evaluation.md) 的“门自证循环”）；下一步只剩 P2 的叶节点价值，而不是在已有模型里挑。（2026-11-07 修正：此前写的“训练目标直接带 KPI 项”与 evaluation.md 冲突，已撤。）

## 100. 碎心箭攒窗期 20s → 30s：窗内动作变多，但总量与门槛更差（否决）
**问题**：入包的三门里碎心箭门只在军神期窗口前 20s 内攒层；提前到 30s 是否能把更多充能留进窗口，改善 `burst-window-actions`。
**方法**：只改 `src/AEAssist.ACR.BardAI/Bard/BardHeartbreakGate.cs` 的 `HoldSinceMs` 20 000→30 000，其余不动；跑同一组 `fflogs-benchmark` 与 `eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`。
**结果**：`burst-window-actions` 短口从 11/18/13 变为 **10/18/11**（lindwurm 与 m2s 各少 1），多个窗口的 `heartbreak-shot+rain-of-death` 到 3/3；但 `fflogs-benchmark` lindwurm 78 000、m1s **104 720**（20s 基线 105 000）、m2s 92 565；KPI 总计 **22/4/25**（20s 基线 22/6/23），回归反而多 2 条。
**结论**：攒得更早换来的窗内次数不足以补偿少打的充能与 KPI 回归；门的常数不是可调空间。已回退到 20_000。

## 101. P2a 窗口蓄力离线标定：按到队伍窗口再放行，配对 ΔR 全部落在噪声里（否决，P2 关闭）
**问题**：把某个 Release 组（Apex / 完美音调 / 死亡箭雨/碎心箭 / 共鸣箭 / 九天连箭）在窗口前 6/8/10 秒起按住、到下一次队伍窗口开始再放行，整场 R 会变多少？这是 P2 `WindowOptionValue` 能拿到的收益上界；与 §91 的区别是不改候选域、不并存量，只量“等”的价值。
**方法**：当时的只读命令 `eval window-option`（`tools/AEAssist4.BardAI.Trainer/TwoLayer/WindowOptionCommand.cs`，现已下线）。入包模型先跑基线并记快照；对每个队伍窗口（5 s + 120 s 周期）、每个蓄力时长、每组，在窗口前第一个决策点把该组的位强制为 Hold 直到窗口开始，同种子 CRN 复跑，ΔR = R(hold) − R(base)。三个集合各取 rank 1–2（`reference-102` 为留出集），共 315 个配对；另算“逐点取各组最优且 ≥ 0”的 oracle 上界。
**自检（两次踩坑，不改结论）**：(1) `--sanity` 整场按住某组时 ΔR 为 −2.7%…−11.8%，证明探针链路能改变行为；(2) 第一版 `PatchHold=0` 时 `PatchStart + int.MaxValue` 在 int 里溢出，探针整段失效、ΔR 恒 0，已改成 long 并加 `PatchChanges` 计数（每次探针都打印改动次数）；(3) `window − horizon < 0` 的开场窗口不测。
**结果**：每组 63 个配对。Apex 中位 0、均值 +0.008%、正向占 10%；完美音调、死亡箭雨、共鸣箭 均为 0（0 个正向）；九天连箭均值 −0.145%、正向 3%。单点最大正值 +0.34%（reference rank1/2 第 365 s 窗的 Apex，且同一模式在 reference-101 反号 −0.02%）；oracle 均值 +0.027%。留出集 `reference-102` 无任何正向且显著的格子。
**结论**：中位数与 oracle 上界都远低于 0.3% 噪声线 → 按事先约定的停止阈值 1，**P2 `WindowOptionValue` 关闭，不进 P2b**。读法的限制：队伍窗口用的是 `DirectiveFeatures` 的固定 5 s + 120 s 相位，不是各场真实增伤；只量了“把单一组按到窗口”的一次性蓄力，没有量多组联合或连续蓄力。这些限制不改变判断，因为 oracle 上界也只有 0.027%，比世界保真误差小一个量级。

## 102. 方案2 AoE 溅射与站位表（进行中，未入基线）
**问题**：归因（追最好阶段的 m2s 缺口分析）发现 m2s 的"补偿后 0.978 缺口"主要来自 AI 估值按覆盖数放大（`GreedyCandidates.cs:146-168`，`HostileCount`/`AoeCoverage` 半径 5）而世界 AoE 只结算一个目标；两 boss 在时间轴上都落在原点，覆盖数被系统性高估为 2。
**做法（已实现，未提交）**：(a) `SimulatedActionSpec.AoeRadiusYalms`（默认 0 = 单体）；五个 AoE 动作（106、16494、25783、36974、117）设为 `BardAoeRadiusYalms = 5`，与估值用的半径同一个数；命中后对圆内其余可选中敌对各按同一威力逐段结算（`SimulatedCombatWorld.Damage.cs` `DealAoeSplash`）。(b) `FightScheduleLayout` 站位表（仅 Simulation 侧 JSON，不进 Contracts）：`m2s.json` 的 `layout` 按 FFLogs 实测两 boss 间距（5 秒桶，见 `.tmp/bossdist-points.txt`）给 red-hot 与 deep-blue 的 X 坐标；red-hot 认领训练木桩（`dummyHost`）。(c) 重放臂按日志 `boss`/`boss2` 选目标（`SequenceRotationHost` 的 `resolveTarget`，`FflogsReplay` 在两个以上时间轴目标时启用）。
**结果（HEAD 对照，同一 reference-102，`fflogs-benchmark`）**：m1s 与 lindwurm 与 HEAD 逐数一致（溅射只影响多目标场景）；m2s 重放 mean 88084→80036、丢弃 490→943，AI 原始 92565→85355，比值 1.051→1.066。关闭站位表（去掉 layout）后重放 mean 102095、丢弃 490，AI ratio 1.327；站位开启时丢发回升，主要是 `RefulgentArrow(7409)` 的 `OwnsStatus(128)` 前提（鹰眼缺失时 readyNow=False）与 oGCD 队头阻塞。
**未决（阻塞项）**：`Quick Nock(106)` 与 `Ladonsbite(25783)` 手写射程 12（`SimulatedActionSpec.cs:252,350`），而 Wide Volley（36974）游戏内射程 25m（[Game8 ワイドボレー](https://game8.jp/ff14/621627)）；两 boss 间距中位约 10、峰值 36.8 yalm，射程 12 会让远距 boss2 的 AoE 被提交门拒绝。把射程改 25 会改变 `MechanicsProfileHash`，`brd-research-7x-l100` 的 `tableHash` 不再匹配，`RequireDeployable` 直接拒绝运行（`MechanicsProfileManifest.cs:199-202`）；这属于 ground truth 变更，需先决定是否重签 profile。
**测试**：新增 `test/AEAssist4.CombatRoutine.Tests/SimulatedAoeSplashAndLayoutTests.cs`（7 条：溅射命中圈内一次、圈外不中、无半径保持单体、站位阶梯保持、非法轨迹拒绝、站位落到实体、木桩认领、WithTimeline/WithLayout 保留）；全量 `dotnet test test/AEAssist4.CombatRoutine.Tests` 1435/1435 通过。
**方案1 评测开关（`--single-target`，已实现）**：覆盖圆半径归零（`BardPolicyOptions.AoeCoverageRadiusYalms = 0`，经 `BardStateProjector` 构造参数落地），覆盖数恒为 1；距离、可选中性、射程判据不动，生产默认仍为 5。只作用于 AI 臂（策略经 `ToPolicyOptions` 读取），重放臂不变。
**m2s 归因（同一构建，reference-102）**：基线 policy 85355、ratio 1.066、DoT 100%；`--single-target` 84645、ratio 1.058、DoT 100%。覆盖放大只占 AI 原始吞吐约 0.8%，m2s 补偿后 0.978 的缺口**不主要**来自覆盖估值；剩余约 5.8%（相对 sim-priced 80036）不是覆盖，需另查。
**方法教训（已排除的错误路径）**：曾把非当前敌对置 `IsTargetable=false` 或挪到远处，两者都改变了目标选择或规划器的射程判据（`BardPlanningKernel.cs:699` 读 `DistanceMilliYalms`），DoT uptime 掉到 72%，结论作废；覆盖计数只能从半径入手。
**状态**：站位表保留与否、射程修正、基线重标定均待决定；剩余 5.8% 归因未做。

**射程修正与 profile 重签（2026-11-07，已完成）**：去掉 Quick Nock(106) 与 Ladonsbite(25783) 的手写射程 12，两者改用表默认 25 yalm（Wide Volley 36974 的游戏内射程 25 m，[Game8](https://game8.jp/ff14/621627)；Quick Nock PvE 射程未验证，按默认值）。rd-research-7x-l100.json 的 	ableHash 由 f0e…8fb 重签为 967a026f…5722，并补一条 external 证据（外部资料只作假设，不抬高部署门）。m2s 重放 sim-priced 80036→80674（丢弃 943→911），AI 比值 1.066→1.058。全量测试 1435/1435。

## 103. DoT 相位钉死的容差：clip 预算是刚性约束（两个方向都否决）

**问题**：KPI 的逐窗表显示 `burst-window-actions` 的唯一主项是"伶牙俐齿没落进窗"（14 个窗里 9–10 个 `iron-jaws` 为 0，而 `gcds` 全部 ≥ `expectedGcds`）。第 28 轮已在"窗刚开的那一格"（`BardSafetyPolicy.PinWindowAgeMs = 1_500`）无条件整对重铺、把 DoT 周期钉成"从窗起算的 40 秒"，读数：回归仍 13、`dot-snapshot-net` 336.75 → 476.03（lindwurm）、`burst-window-actions` lindwurm 6 → 5、clip 三场不变。本轮问的是：能不能把钉相位的窗口放宽、或用合并容差腾出更多 clip 预算。

**方法**：
- A. `PinWindowAgeMs` 1_500 → 3_000，另加 `PinMaxMs = 25_000`（较早那条剩余还很多时不钉，理论上省 clip）。
- B. `MergeAlignMs` 4_000 → 2_000（merge 只在两条更接近时发生），看 clip 是否随之下降。

**结果**：
- A：回归 **13 → 14**；`dot-snapshot-net` m2s 433.6 → **515.5**、`burst-window-actions` m2s 8 → **7**，但 `dot-clip-per-min` m2s stormbite 8.6 → **9.25**（阈值 7.82）新红。上一轮试过的 3 000 档（不带 `PinMaxMs`）是 clip lindwurm 13.4/12.7、5 000 档是 20 条回归——**每多钉一次相位就多付约 40 秒 clip**，多钉一次的收益（窗缺口 −1）抵不过一条 clip 回归。
- B：`dot-clip-per-min` 三场**逐位不变**（8.2/7.4、5.7/5.4、4.4/8.6），只有 m2s `dot-snapshot-net` 444.9 → 433.6。⇒ clip 与合并容差无关，它等于"重铺那一刻较早那条还剩多少"，来源只有常规续期与钉相位两处。

**结论**：钉相位的窗口必须停在一个 GCD 左右，clip 预算（基线 8.2、阈值 10.7）没有余量再放宽。两条都回退。要继续推 `dot-snapshot-net`（476 vs 653）与 `burst-window-actions`（5/8/8），得先把 clip 降下来——而 clip 的下限由"45 秒 DoT + 每 40 秒续期"这个节奏本身决定（约 5–6 s/min），腾不出一次 40 秒的钉相位。

**附带确认的结构性问题**：m2s 有约 91 秒完全没有可选中目标，那段里歌、碎心、侧风都出不来——`ResolveGcd` 一进门就因 `TargetSelection.Collect == 0` 返回、`ResolverLaneRunner` 在 GCD 就绪时不排 oGCD 车道、`ResolveOgcd` 又因 `RemainingWeaveCapacity <= 0` 直接拒绝，三层任缺其一都出不来。第 14/19 轮分别只动过中间一层，所以两次都是"逐位不变"。

## 104. L1 两发展开（rollout）修换歌/诗心顺序：通用版三场全红；只修冲突格零改动且不达目的
**问题**：用户 2026-11-09 指出 L1 的贪心在这一格必错——"马上要从放浪神切到别的歌，现在有 1 层诗心（100 威力），切歌后诗心就消失，而此时 GCD 内只能用两发 oGCD，第二发肯定是下一首歌"。同一个窗口里若还有一发碎心箭（180 威力），碎心是充能的可以等，所以该先打诗心。用户 bet 的是"L1 该分两档优先级：①马上消失的资源 ②常规技能用贪心"，并问"也可以在 L2 层学会这种策略？"。

**方法**：三轮，都只改 `src/AEAssist.ACR.BardAI/`，读数一律 `eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`（三场 lindwurm/m1s/m2s）：
- **A. 通用两发展开**：新 `Decision/GreedyRollout.cs`，对域里**每个**候选展开一发（`kernel.Apply` → 重算域 → 取第二发），按两发之和最大者选，同分退回贪心；接在 `BardTwoLayerResolver.SelectWithOrdering` 的 oGCD 车道。
- **B. 只覆盖冲突格**：仅当"正在唱歌 + 身上有诗心 + 域里有能换的歌"时比"换歌在前 vs 诗心在前"两种顺序；域里没有诗心消费者时按 `kernel.IsLegal` 补一发完美音调参与比较（它在 Release 组，位灭时不在域里）。
- **C. B + 严格要求这一格有两个织入槽**：`state.WeaveCapacityKnown && state.WeaveSlotsAvailable < 2` 时不介入。

**关键实现细节（都踩过）**：
- Fire 候选的 `Gain` 恒为 0（`GreedyCandidates.Emit` 里 `gain = isFire ? 0f : BardExpectedGain.Of(...)`），三首歌又都在 Fire 组 ⇒ 换歌在数值上与"什么都不做"同分，任何基于 `Gain` 的比较都看不见它清掉诗心。所以比较时必须回到 `BardExpectedGain.Of` 重算真实价值。
- `kernel.Apply` 会把 `WeaveSlotsAvailable` 扣掉**并把 `AnimationLockRemainingMs` 抬到 $>=600$ ms**（`BardPlanningKernel.cs:1074`），于是按 `afterFirst` 原样重算的域**恒为空**（实测 `nextCount=0`）。比较"同一格第二发"必须临时把这两条读数关掉（`probe.WeaveCapacityKnown=false; probe.AnimationLockRemainingMs=0`），否则这一层永远只能看见"只打一发"、比不出顺序。
- 补出来的完美音调若留 `Gain=0`，在比较里恒等于"什么都不做"，必须同样定价（实测补价后 `gain=102.8`）。
- 实测三场里"有诗心 + 能换歌"的格只有 **1 处**（m2s `t=284100`，song=WanderersMinuet、reper=1、域里能换贤者），正是用户描述的形状。

**结果**：
- A：`gate rows=180 pass=37 below-mean=3 regression=20`。`burst-window-actions` lindwurm 2→8、m1s 3→11；`buff-covered-ogcds` 28→17 / 36→21 / 35→24；`idle-aligned` lindwurm 五条全线恶化（贤者 0.062→0.090、放浪神 0.006→0.040）。⇒ 否决，已删文件。机制：两发之和把"能接一发大收益"的候选整体前移，而歌的第二发永远是 0（Fire），于是换歌被系统性推迟到窗口末尾。
- B：三场**逐字节不变**（`gate pass=54 regression=1`），因为唯一那格的完美音调不在域里、补进来的那一发定价后 102.8 仍低于换歌的 1300，两者之和 1502.8 vs 1300 … 但因 `nextCount=0` 两种顺序的"第二发"都算不出来，比较退化成单发比较。另外它会把 L2 点着的纷乱箭挤掉（m2s `t=519700` keep=Barrage）。
- C：真正走到比较后，`t=284100` 判出诗心先手（1502.8 > 1300），行为改变 ⇒ `gate pass=53 regression=2`：m2s `burst-window-actions` 5→9、`own-buff-align-share` 0.819→0.759、`dot-clip-per-min` 15.36→16.63、`dot-snapshot-net` 51.0→52.1、`refulgent-proc-waste` 34→35。

**结论**：三条都回退（`git checkout` 掉 `BardPitchPerfectGate.cs`、`BardTwoLayerResolver.cs`，删 `GreedyRollout.cs`），全量测试 1618/1618 通过、KPI 回到 `pass=54 regression=1`。否决的理由不是"收益不够大"，而是**判据本身不成立**：诗心先手换来 100 威力，代价是歌整体晚一格 GCD（2.5 秒），那一格的 `own-buff-align-share` 与 `burst-window-actions` 立刻变差——用户描述的场景里"第二发肯定是下一首歌"是**前提**，一旦宿主这一格真的只放得下一发，先手就是净亏。要再做，得先有"这一格确实还剩两发"的权威读数（内核的 `WeaveSlotsAvailable` 与宿主的 `RemainingWeaveCapacity` 都不是"接下来还能打几发"），而不是继续在顺序上做文章。

## 105. 换歌/诗心的先后只用「依赖偏序 + 剩余织入发数」：真实威力上升，旧代理门判回归

**问题**：§104 的结论是"先补剩余织入发数这个事实，别再在顺序上做文章"。补上之后，能否不改 rollout、只加一条结构性排序把诗心提到换歌之前？

**方法**：三步，都只改 `src/AEAssist.ACR.BardAI/`：
- **前置事实**：`Decision/WeaveCapacityFact.cs` 把宿主 `ExecutionWindow.RemainingWeaveCapacity` 与 resolver 的 `_weaveSubmittedInCycle` 合成"本 GCD 周期含本帧还能交几发 oGCD"，作 `GreedyExecutor.Select` 的显式入参（不投影进 `PlannerState`）。这一步单独上，三场 episode 与基线 SHA256 逐字节相同。
- **第一版判据**：域里存在"会销毁资源的 Fire 候选"（换歌）时把诗心前置。**三场再次逐字节相同**——插桩实测所有换歌格的 `isFire` 都是 `false`：L2 歌位常灭，`GreedyCandidates.Collect` 的 `songExempt` 让歌绕过 Skip 进域，于是它由 `BardSongValue.Delta` 定价（实测 421.9 / 1158.4 / 1292.0 / 1300.0 / 1512.0）并靠"最大 Gain"胜出。§104 与方案文档里"换歌作为 Fire 抢第一槽"这个前提在生产不成立。
- **第二版判据**（`Decision/ResourceDependency.cs`）：先按常规规则算出胜者（Fire 取目录序号小者，否则最大 Gain、并列取序号小者），**只有这个胜者是换歌、本格还剩 ≥2 发、且域里有诗心出口时**才把诗心提到它前面。判据从"域里有没有换歌 Fire"改成"按现状会选中的那一发是不是销毁者"。

**结果**：
- 三场里"诗心与换歌同域"的格只有 **1 处**（m2s `t=284100`，song=WanderersMinuet、reper=1、域里能换贤者），与 §104 实测一致；其余格诗心的 Release 位灭、连域都进不来。
- 该格生效：`trace --schedule=m2s` 里 `284100ms` 先打完美音调、`284700ms` 才换贤者。
- **真实威力**（`eval --suite=reference`，规则 ON/OFF 各重构建一次）：m2s `102900 → 103395`（**+495**），lindwurm 与 m1s 逐位不变。
- **旧 KPI 门判 `pass=53 regression=2`**（m2s `burst-window-actions` 5→9、`idle-aligned[mages-ballad]` 0.0659→0.0706），与 §104 C 的读数完全一致。
- 全场完美音调仍 60+ 发（诊断目标"34 → 20±2"未达成），说明低层诗心的浪费不是这一格的问题。

**结论**：保留规则。判据换成 `TotalPotency / ActiveMs × 120_000` 之后，+495 是净收益、两条"回归"是代理指标自己的口径问题（`burst-window-actions` 数的是窗内发数不是窗内威力）。这一条正是"指标当判据"会误杀真实改进的实例，见 [evaluation.md](evaluation.md) 的北极星一节。

## 106. 起手落点「越晚越差」：两个尺子上都不支持"为不同队伍推迟双团辅"（队伍模型缺相位耦合）

**问题**：用户 2026-11-10 的口径是"不同起手是为不同队伍准备的——有的队伍第 2 个 GCD 就吃到增益，有的第 3 个、第 4 个"。若这句话在读数上成立，把双团辅压到第 N 拍就该在**某些相位下**更优，训练这一维才有意义。它成立吗？

**方法**：`BardOpenerGate` 把三件零增益开关压到目标拍（`--target-burst-gcd=2..16`），`PartyPhaseShift` 把队友的爆发窗与支援窗一起平移（`--party-shift-ms`，7 档 −5000…15000）。每格跑 `eval --suite=reference --allow-research`，同时读两个尺子：`TotalPotency/120s`（北极星，只含自己的原始威力）与 `ExpectedDamage + PartyBuffDamage` 的 120 秒率（含团队收益）。

**结果**：
- **自己的威力**：`t=0` 23153.3、`t=2` 23153.3（2G 的猛者窗从第 1 拍就开，等于不压）、`t=3` 23088.5（−0.28%）、`t=4` 23006.4（−0.63%）。所有 7 个相位下**逐位相同**——队伍相位不影响自己的原始威力。
- **含团队收益**：相位 0 下 `t=0` 31175.7 → `t=4` 30884.7（−0.93%）；相位 5000 下 30694.2 → 30491.9；相位 15000 下 29636.5 → 29457.5。**每个相位里都是 `t=0` 最好，平移整体只往下压。**
- 机制：`PartyBuffDamage` 的窗口是 25 秒（`SimulatedPartySpec.SupportDurationMs`），三条增伤只有 20 秒；把双团辅从 1.3 秒推到 3.2 秒，能多盖住的队伍窗口不到 2 秒，而少盖的自己的载荷是实打实的。相位平移换不来"晚开更值"。

**结论**：不把这一维当可训维度，也不给它单独的 fitness。起手保留为**玩家按队伍选的配置项**（默认 3G），`BardOpenerGate` 只负责"到点之前别把窗打散"。要在读数上复现"不同队伍 → 不同起手"，前置是把队伍侧建模成有自己起手相位的爆发序列（现在只有固定周期窗）。

## 107. 十维基因组不在执行面上：整条估值链与权重通路删除

**问题**：`BardTuning` 的十个维度曾被当作"唯一一份收益类可训参数集"，2026-10-25 的接线读数还证明过"极端基因组改分"。它今天真的在执行面上吗？如果不在，该删到哪一档？

**方法**：两次单点扰动 A/B，每次改完重新构建整个解决方案再跑 `eval --suite=reference --allow-research`：
- θ（`PartyBuffWeight`）2.0 → 3.9；
- `DotRefreshWindowMs` 8 000 → 3 000。

**结果**：
- 两次扰动下三场读数**逐位相同**（`78490 / 107925 / 105510`、`aggregate 23662.07`）⇒ 十个维度没有一个在执行面上。
- 链路追下来：`BardTuning` → `BardPolicy._tuning` / `_valuation` → `BardObservation.Valuation` → `BardActionView.Potency`。而生产对 `BardActionView` 只读 `RangeYalms`（`BardCandidateGate.ActionInRange`）与 `Ready` / `CooldownRemainingMs`（`BardRecoveryController`）——`Potency` 零读取。
- `BardDamageModel.ObjectiveDamage`（θ 的唯一消费点）唯一调用方是测试；`BardWindowSchedule` / `BardSongCoverage` 只在彼此与期望伤害链之间引用。整个"期望伤害"分支从生产链上脱落。
- 搜索通路同样空转：`train` 的 ES 只搜这十维，`GenomeLoader` 只认 10 维数组，`PolicyBundle` 只装这十维权重——搜的是执行面读不到的数。

**结论**：整条链删除，不保留"占位维"。删掉的是 `BardTuning`、`BardValuation`、`BardWindowSchedule`、`BardSongCoverage`、`BardSongSchedule`，`BardObservation` 的估值表与 `ExpectedPotency` 一族，`BardActionView.Potency`，`BardDamageModel` 的期望伤害/期望倍率/Jaws 等价威力一族，训练器的 `train`、`EvolutionStrategy`、`SigmaScale`、`GenomeLoader` 的权重读法、`--weights`、`--against`/`--bootstrap` 的配对基线、`PolicyBundle` 与其 `CandidateSchemaHash`、训练库的 `WeightsJson`。学习面只剩 L2 的 `DirectiveNet`（`Resources/directive-policy.txt`，55 维 → 12 位）。`CurrentMultiplier` 与 `PitchPerfectPotency` 留下，因为 DoT 快照与换歌清诗心还在用它们。

删除后三场读数**逐位不变**（`78490 / 107925 / 105510`、`aggregate 23662.07`），这正是"它不在执行面上"的第二次证明；全量测试从 1658 降到 1611，减掉的 47 条全部是被删测试文件里的用例，不是回归。

## 108. 离线最优解当上界（不成立）

**问题**：用 150 秒无轴单体训练假人上的束搜索求出「最优序列」，能否当作产线策略的上界，用来判断还有多少提升空间。
**方法**：在同一套世界与计分口径下，把离线束搜索的结果与产线 `trace` 的读数并排比；束搜索放宽了候选域和裁剪，理论上不该比产线差。
**结果**：oracle 世界威力 17 210，反而低于产线 `trace` 的 30 545；连产线都追不上，谈不上上界。
**结论**：这条方向关闭，不能当上界，也不作为继续投入的依据。当前代码里没有 `oracle` 子命令、`Oracle/` 目录与 `BardPlanningKernel.pruneCandidateDomain`。

## 109. 前缀重放省算力（不成立）

**问题**：评估一个改动时，能不能只重放战斗前缀、从中间状态接着跑，省掉重复推进世界的开销。
**方法**：在每个切点比较「同一前缀跑两次」与基线是否逐位相同，并核对重放到底要还原哪几份状态。
**结果**：重放是「世界 + 策略 + 泵/调度器」三份状态的函数，只还原世界、让策略停在新建状态，读数会静默对不上；`PrefixReplayIdentity` 要求每个切点两次同前缀运行与基线逐位一致，代价上限约 2×，走前缀决策重放约 1.6×。
**结论**：省不下来，还多一份要维护的一致性契约。当前代码里没有 `StateInjection/`、`eval prefix-cost` 与对应保真度测试；评估改动一律从头跑完整世界。

## 110. 窗口蓄力与教师改造（关闭）

**问题**：把内核资源门接进 L1、给教师加 fallback、让训练与推理特征同源、对窗口蓄力做离线标定，能否把两层位策略的 held-out R 抬上去。
**方法**：按事先约定的停止阈值逐项做配对 A/B，分项结论分别登记在 §94–§97 与 §101。
**结果**：把内核资源门接进 L1 后 KPI 对齐改善但吞吐净负（§94 否决，§95 只留三类资源门这个成立的子集）；教师 fallback 不升 R（§96 否决）；训练/推理特征同源不升 R（§97 否决）；窗口蓄力离线标定的配对 ΔR 全在 0.3 % 噪声线内、oracle 上界也只有 +0.027 %（§101 关闭这条支线）。
**结论**：当前执行面只保留 §95 那三类资源门子集；没有窗口蓄力标定、教师 fallback 与训练/推理特征同源这些实现。开发计划、逐轮状态表与成本读数不再保留。
