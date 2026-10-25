> 归档（非现行）：保留决策与读数出处，不作为当前依据。

# 2026-10-23 覆盖率读数与蒸馏（把已判定的杠杆落进权重）

> 历史实验记录（非现行）。现行参考：[docs/ai-acr/README.md](../../ai-acr/README.md)；后续计划：[2026-10-24-timeline-aware-planner.md](2026-10-24-timeline-aware-planner.md)。

状态：A0 完成（三轴 + 冻结基线 §7.5）；A1 PASS；A2 PASS（按退路：不注入，`c−b` 不可测）；
A3a 完成（C2 降级）；A3b PASS；C1 **FAIL**；D1 PASS（388 维 + 6 条窗内交互特征）；
D2 **FAIL**（v4 标签蒸馏、30 维受限蒸馏均不达标）；ES 探针 **−2.7 %**；E 扫描无达标项。
**权重/特征路线已穷尽，目标数值未达成**；下一步需要策略层改动，超出本计划 §11 边界。
提案已写：`docs/plans/2026-10-24-window-aware-policy-proposal.md`（选项 ① plan 层谓词 / 选项 ② 窗内序列重排），
**等用户放行**；批准前不动策略代码。

## 0. 目标（用户口径）

把 `AEAssist.ACR.BardAI` 练成能打的 AI 诗人 ACR：同一副本（`lindwurm` 轴）下，窗内意图与 FFLogs
前 20 名数据大致一致；爆发/非爆发细节扣准，**更多 GCD/OGCD 吃进增伤窗口**。

上一份计划（`docs/plans/2026-10-23-window-order-and-dot-timing.md`）已经证明两件事**是杠杆**：
DoT 刷新进窗（E1，clip +1.071 % obj_A/两窗）与窗内顺序（E2，窗口伤害中位 +8.854 %）。但它们还停在
"求解器能挖到"的地步，**没有一克进入策略**。本计划只做一件事：把这些读数变成权重，并且用同一批
parse 的留出集验收。

## 1. 承接的读数（不再重跑）

| 读数 | 值 | 出处 |
| --- | --- | --- |
| 窗内意图 LCS（39/80 头条窗） | **71.25 %**（223/313） | §11.1 |
| 全 80 窗 LCS（含偏移窗） | 71.12 %（463/651） | §11.1 |
| 旧 ordinal 口径 | 49.06 % | §11.1（只作诊断） |
| 窗内 Maintain 占比 | 解析 **12.14 %** / 我们 **0.00 %** | §11.1 |
| E1 clip（窗末换入 `iron-jaws`） | median ΣΔ/obj_A **+1.071 %**，40/40 窗正 | §11.2 |
| E2 窗内顺序（3 parse × 2 窗） | median `r_window` **8.854 %**，`c−a` +483…+763，6/6 窗正 | §11.3 |
| E2 parse 臂 | 6/6 `unusable`，`c−b` 无值 | §11.3 |
| 权重 | 358 维（v3）；`Ai/weights.json` 是 330 维，装载走 `UpgradeV2` | `PolicyLayout` / `PolicyWeights` |

## 2. 四个可测读数 + 一条不退化

| # | 读数 | 口径 | 基线 |
| --- | --- | --- | --- |
| 1 | `LCS` | 窗内意图序列 LCS；头条只算 `|offset| < 1250 ms` 的窗 | 71.25 % |
| 2 | `MaintainShare` | 窗内 GCD 里 Maintain 占比 | 解析 12.14 % / 我们 0.00 % |
| 3 | `Coverage` | §3 的五个数（`rsGcdShare` / `rsOgcdShare` / `anyBuffGcdShare` + 两个加权版） | parse 9.70 / **15.59** / 10.87 / 15.67；ours 9.40 / **9.27** / 12.52 / 13.27（%） |
| 4 | `r_window` | E2 的窗内顺序缺口（`(c−a)/窗内期望伤害`） | median 8.854 % |
| 5 | 不退化 | `Selection()` 配对 95 % 下界 ≥ −0.3 %（0.3 % 以下不作结论） | — |

最终验收（用户口径 → 读数）：意图"大致一样" = **LCS ≥ 75 %（头条）且 held-out 子集 ≥ 基线 +3 pp**；
"细节扣准" = **MaintainShare ≥ 8 %**、**Coverage 与解析差 ≤ 3 pp**、**held-out `r_window` 中位 ≤ 4.4 %**
（pilot 缺口的一半）；**Selection 不退化**。

**三条轴，只训一条**（防过拟合，2026-10-23 追加）：区 73 的三个 boss——`104 lindwurm`（已有数据，训练 +
同副本留出 11–20）、`101 Vamp Fatale`、`102 Red Hot and Deep Blue`（各 20 parse，**只做外部验收，
永不进训练、不参与挑权重**）。外部两轴在改权重之前先测一遍基线并冻结；权重改完之后外部轴掉超过 1 pp
即判过拟合，无论 lindwurm 上多好。

## 3. `Coverage` 定义（双方同口径）

- 自增益窗口：从**该侧自己的** `raging-strikes` 施放时刻起 20 s（`SimulatedActionSpecs` 的
  101 → 状态 125，20 s）；`battle-voice`（状态 141）与 `radiant-finale`（状态 2964）时长取
  `SimulatedActionSpecs` 的同一张表。**实验里不另写一份常量**，缺的常量先在表里补。
- `rsGcdShare` = 施放时刻落在任一 RS 窗口内的 GCD 数 ÷ GCD 总数。RS 施放本身不计；oGCD 同口径
  （`rsOgcdShare`，RS/BV/RF 自身不计）。
- `anyBuffGcdShare` = 落在 RS ∪ BV ∪ RF 并集内的比例（次要读数）。
- 加权版：以 `BardActions.Of(action).BasePotency` 作代理权重（报告标 `weight="basePotency proxy"`），
  不作为判定；判定用施放次数版。
- 偏移 ≥ 1250 ms 的窗不计（与 §2.1 同一条排除）。DoT 只按施放时刻记，不另算快照。

## 4. A1：覆盖率读数（实现）

- 新文件 `tools/AEAssist4.BardAI.Trainer/Benchmark/BuffCoverage.cs`；`intent-match` 的 JSON 加
  `buffCoverage` 块（两侧各五个数 + 每窗明细）。
- 只读：不改变任何决策；不传覆盖率开关时行为逐位不变（新代码只在报告阶段调用）。
- 验收：
  1. 合成 trace 三例（0 % / 50 % / 100 %）单测；
  2. `intent-match --axis=lindwurm` 对 20 parse 都产出两侧数值，0 个 `null`；
  3. 同一个 run 两次输出逐字节相同。

## 4.5 A0：多副本数据与轴（实现，2026-10-23 追加）

- **数据通道**：v1 `api_key` 没有留存，改走 v2 OAuth（凭据 `artifacts/fflogs/credentials.json`，
  或环境变量）。榜单不再需要 v1：`worldData { encounter(id: N) { characterRankings(metric: dps,
  className: "Bard", specName: "Bard", page: 1) } }` 直接给 `report.code` + `report.fightID` +
  `duration` + `aDPS`；`hidden: true` 的条目剔除，按 aDPS 取前 20。已落盘
  `artifacts/fflogs/rankings-101-top20.json` / `rankings-102-top20.json`。
- **CN 匿名报告的两个坑**（已实测）：actor 的 `gameID` 是 `1000000+n`（不是职业 id 23），按
  `gameID == 23` 认诗人会得到 0 个候选；同一份报告里有多个诗人（如 id 6 与 9）。所以批处理必须
  ① 先按 `subType == "Bard"` 收窄，② 用榜单里的角色名与 actor 名对上（同名多个时取该场
  cast 数最多的一个），③ 仍然撞墙才要求 `--actor` 并给出候选清单。
- **新增子命令** `fflogs-v2-dataset --encounter=<id> --top=20 --out-dir=<dir>`：按榜单逐份 fetch，
  合并成 `reference-sequences.jsonl`（rank 升序，一行一个 parse）+ `manifest.json`（复用一个
  `fflogs-import` 的账格式）。逐份下载落 cache，失败重试后中止并点名 report/fight。
- **boss 轴**：`m1s`（101 Vamp Fatale）/ `m2s`（102 Red Hot and Deep Blue）。轴先按 20 份 parse 的
  共有的施放空档找窗口（≥ 4 s 且 ≥ 70 % 的 parse 都有）；**没有这样的窗口就不编窗口**，只声明
  `LengthMs` = 击杀时长中位数（取整到 100 ms）。文件落 `test/AEAssist4.Simulation/Schedules/`，
  过 `FightScheduleFile.Parse` 与现有轴契约测试。
- 验收：① 两轴各 20 行、`fflogs-import` 的账对得上；② `intent-match --axis=m1s|m2s` 能跑完并出数；
  ③ 轴文件被 `FightScheduleFile.Parse` 接受，`--schedule=m1s` 能跑一场；④ 榜单/actor 的坑有单测
  （匿名 gameID、同名多诗人）。

## 5. A2：parse 臂注入（实现）

现状：解析臂只在 `top-C ∪ Maintain` 里找解析动作，找不到就整窗 `unusable`（6/6）。

- 在 `EvaluateParseArm` 里对每个槽：解析动作**在快照候选表里**但不在候选集 → 追加进该槽候选集并标
  `injected`；解析动作**不在快照候选表里**（此刻不 ready / 被控制挡）→ 记 `unready` 并按 miss 计，
  不硬塞。
- 验收：pilot 3 窗重跑，`parse-arm` 可用率从 0 % 抬到 ≥ 90 %，或给出逐槽 `unready` 原因；
  `c−b` 逐窗有值。报告保留"注入了几发"。

**预注册的退路（2026-10-23 复核后加）**：`TryForceGcd` 用的是策略的**全部**候选（不是 top-C），
所以 miss 可能不是"候选集截断"而是**状态分叉**——解析那一发在我们这一帧根本不 ready（鹰眼/纷鸣/
爆发箭 proc、灵魂之声层数、歌相位不同）。先诊断每一发属于 `not-in-candidates` 还是
`in-candidates-but-not-forced`：

- 前者为主 ⇒ 判定 parse 臂在本模拟器里**结构性不可复现**，`c−b` 不可测；不注入（注入等于伪造），
  只保留诊断字段与逐发证据，`c−b` 从 §7/§8/§9 的门里去掉，改用 `c−a` + Coverage 判定。
- 后者为主 ⇒ 按上面的注入方案实现。

## 6. A3：标签导出（实现）

E2 的束搜索沿一条前缀走到最佳顺序；**每个槽的快照就是计划真正面对的状态**，直接当训练样本。

- `GcdCandidateSnapshot` 扩成 `(AtMs, Intent, Chosen, StateFeatures[29], Candidates[])`，每个候选带
  18 维动作特征（采集时 `_observation.View(action)` + `CounterfactualActionFeatures.Compute`）。
- `window-order --emit-labels=<dir>`：只对**最佳顺序节点沿路**的快照发标签；`chosen = plan[slot]`，
  `alternative = 其余每个候选`，`delta = (c−a)/M`（每槽分到的那一份，符号即"计划更好"），
  `deltaZero=false`。行 schema 直接用 `CounterfactualLabelRow`，`scenario` 写 `e2-p{rank}-w{index}`。
- **只导出 parse 1–10**；11–20 不进标签（§7 留出）。
- 验收：行数 = 窗数 × 槽数 × (候选数−1)；`train-ranker --labels` 能过校验；两次导出逐字节相同。

## 7. B：E2 全量（跑数）

20 parse × 窗 0–1，`B=16`、`C=4`、注入 on。产物 `artifacts/reports/window-order/e2-full.json`。

- 预注册判定：`c−a` 中位 ≥ 5 % **且** 正窗 ≥ 70 % ⇒ 窗内顺序缺口在 20 parse 上复现；
  否则记"pilot 特例"，C1 停在这里并把读数写进 §15。
- 同时报告：`parse-arm` 的 `ready / unready / state-divergence` 逐窗计数（`c−b` 已按 §5 的退路判定为
  不可测，不再作为读数）。

## 7.5 B0：三轴基线（外部验收的起点）

A0 完成后、任何权重改动之前，先在三条轴上各跑一遍只读读数并冻结：

| 轴 | 命令 | 冻结的读数 |
| --- | --- | --- |
| `lindwurm` | `intent-match` / `window-order` | LCS、MaintainShare、Coverage、`r_window` |
| `m1s` | 同上 + `--in=artifacts/fflogs/reference-101` | 同上 |
| `m2s` | 同上 + `--in=artifacts/fflogs/reference-102` | 同上 |

产物 `artifacts/reports/intent-match/{axis}.json`。这三份是 C1/C2 的外部对照，**之后不许重跑或换参数**。

**冻结基线（2026-10-23 23:40，B0 完成）**：

| 轴 | 头条窗 | LCS | Maintain（解析/我们） | rsOgcd（解析/我们） | anyOgcd（解析/我们） |
| --- | ---: | ---: | ---: | ---: | ---: |
| `lindwurm` | 39/80 | 71.25 % | 12.14 / 0.00 % | 15.59 / 9.27 % | 15.67 / 13.27 % |
| `m1s` | 30/100 | 71.37 % | 13.71 / 1.25 % | 9.36 / 5.62 % | 9.61 / 8.00 % |
| `m2s` | 22/98 | 62.09 % | 14.84 / 2.27 % | 6.70 / 4.43 % | 6.70 / 6.24 % |

三轴同向：**Maintain 缺口 10–15 pp、oGCD 吃 RS 缺口 2–6 pp**，两个诊断都不是 lindwurm 特有；
`m2s` 的意图一致率明显更低（62 %），外部验收里要按轴分别看，不许只报 lindwurm。

## 8. C1：L2 蒸馏（动作顺序）

`train-ranker --labels=<A3b 目录> --out=weights.e3.json --epochs=<E> --lr=0.01`——它只动 358 维里的第二层
（`ActionBias` / `ActionFeature` / `SharedFeature`），第一层与估值不动。

**训练预算的选定（2026-10-24 00:45 预注册，先于 10-parse 标签完成）**：`E ∈ {10, 30, 100, 200}`，每个 E
训一版权重，按 `eval --suite=selection` 的 aggregate objective 选最大者（并列取更小的 E）——Selection
是仓库规定的跨代尺子，允许用它选超参；held-out 的 E2 窗与 `m1s`/`m2s` 不参与选 E。选完的那一版才进
§8 的门 ①–⑤。原因：预览实测（3-parse pilot 的 325 行，200 轮）Selection 掉 **−4.4 %**（五个场次全负，
−2.5…−7.8 %）——这套模仿标签"所有 alternative 都更差"的假设会过度改写权重，必须靠 Selection 早停。

评估**在应用集上**（不是标签准确率）：held-out parse 11–20 的 E2 窗重跑（`B=16`/`C=4`），取新权重的
**策略臂 `a′`**（不搜）与**新上界 `c′`**（搜），外加整场 `eval --suite=selection` 配对。

- 门：① **回收率 `(a′−a)/(c−a)` 的窗中位 ≥ 50 %**（策略自己吃回多少求解器指出的缺口；
  `c′` 只当新上界报告，不参与回收率的分子）；② `median r_window′ ≤ 4.4 %`，其中
  `r_window′ = (c′−a′)/窗内期望伤害`；③ LCS ≥ 基线 −1 pp；④ Selection 95 % 下界 ≥ −0.3 %；
  ⑤ **外部两轴 LCS 各 ≥ 冻结基线 −1 pp，且相对基线的提升 ≥ lindwurm 提升的 50 %**（过拟合判决：
  外部掉超过 1 pp 直接 FAIL，不看 lindwurm）。

**分两段付费（先写死，省 held-out 的两次全量）**：

1. 冒烟段：用 **训练集本身**（parse 1–10 × 窗 0–1）跑一次新权重，和生成标签那次（同参数、旧权重）比
   `a′` vs `a`、`c′` vs `c`。这一段是**上界**（训练见过的窗），只用来决定要不要继续；`< 50 %` 直接 FAIL，
   省掉 held-out 的两次 ~50 分钟运行。
2. 验收段：冒烟 ≥ 50 % 才跑 held-out（parse 11–20，先窗 0；不够再补窗 1），旧/新权重各一次，
   按门 ①–⑤ 判。`m1s`/`m2s` 只做 `intent-match` + `eval` 的轻量验收，不跑 E2 束搜索。
- 不过门 ⇒ 看 FAIL 落在哪一条：①不过而③④过 = "线性第二层表达不了"，进 C2 后仍不过 ⇒ §10。

## 9. C2：L1 意图蒸馏（**降级为可选**，见 §15.3）

> 2026-10-23 23:50：A3a 的标签显示我们侧第一层输出在窗内 100 % 是 Burst，而指标比的是**动作类别**
> （窗内动作 Filler 55 / Maintain 0 / Burst 45）——第一层输出与指标不同源，训 L1 复述解析动作类别
> 不能直接提高 LCS。本步保留设计但不再默认执行；主路径是 C1。

第一层的 144 维（`intent bias 4` + `4×29` + `4×6` timeline）单独训；L2 冻结。

- 标签：在**我们自己的 GCD 决策帧**上，取 parse 在 `|Δ| < 1250 ms` 内最近一发 GCD 的意图
  （动作→意图复用 `IntentMatch` 的表）；只取 1–10。
- 训练：4 类多项 logistic（交叉熵），报告 train / held-out 准确率与混淆。
- 门：① held-out `MaintainShare ≥ 8 %`；② held-out LCS ≥ 基线 +3 pp；③ Selection 下界 ≥ −0.3 %；
  ④ 外部两轴 LCS 各 ≥ 冻结基线 −1 pp，且外部 MaintainShare 不得比基线低。
- C1 与 C2 改的维度不相交，可分别评估；两者都过 ⇒ 合并一版权重再验一次，合并版必须同时过两套门。
  合并版还必须过 §8 的门 ⑤（外部两轴），否则只保留 C2 或只保留 C1——**不许用外部轴再挑一次**，
  只允许在这两个预先产出的候选之间二选一。

## 10. D：L2 特征结构（C1 FAIL 后启用；2026-10-24 01:20 触发）

触发条件成立：C1 的四个预算在 Selection 上分别 −1.7 / −3.1 / −4.4 / −4.7 %（最好 −1.7 %，门是 −0.3 %），
LCS 在 lindwurm/m1s 上掉 2.3/3.6 pp；而 E2 的最佳顺序依赖"窗内第几发"（slot 5 才换 `stormbite`）——
**第二层动作特征里没有任何"窗内位置 / 剩余增伤"的量**（5/14 退役后动作层看不到相位），
线性模型表达不了这个依赖。这就是 §10 的触发读数。

`ActionFeatureCount` 18 → 24（append-only），**新特征必须是"状态 × 动作"的交互**——对所有候选都相同的
特征在 argmax 里会抵消，等于没加。六条（18..23）：

| # | 定义 | 想学的行为 |
| ---: | --- | --- |
| 18 | `inRsWindow × isDot` | 窗内优先刷新 DoT（E1） |
| 19 | `inRsWindow × isDotRefresh`（`iron-jaws`） | 窗末 clip（E1 的 clip 臂） |
| 20 | `rsRemainingNorm × isOgcd` | oGCD 往 RS 窗里排（A1 的 6.3 pp 缺口） |
| 21 | `dotExpiresAfterWindow × isDotRefresh` | 刷新能锁住整段增伤时才刷 |
| 22 | `inRsWindow × isBurstCooldown` | RS/BV/RF 的窗口自对齐 |
| 23 | `partyBuffAligned × isOgcd` | oGCD 跟团辅窗对齐（次要） |

布局：`Total = 388`，偏移 `Hold 120 / ActionBias 124 / ActionFeature 236 / SharedFeature 332 /
TimelineState 356 / Valuation 380`（`4×24=96`、`24`、`4×6=24`）。`UpgradeV4` 从 358 迁到 388：
每个意图的动作特征块按 `236 + intent×24` 重新落位，新维度补 0；`weights.json` 同步写 388 维。

**先试蒸馏、再试 ES**（2026-10-24 01:20 预注册）：v4 标签重新生成后（`window-order --emit-labels`，
训练集 1–10 × 窗 0–1），先用 ranker 按 §8 的预算集训练；Selection 仍 < −0.3 % 才上 ES
（`train --generations=180 --population=24`，从 v4 升级权重热启）。门同 §8。

## 10b. E：手工交互权重扫描（D2/D FAIL 后，2026-10-24 02:45 预注册）

ES 探针（30 代 × 12）Selection **−2.1 %**（worst −5.0 %），不满足"≥ +0.3 % 且单场回退 ≤ 1 %"，
按 §10 停掉结构路线。剩下唯一不改代码的手段是**直接给新交互维赋值**——E1/E2 已经告诉我们该往哪边推。

预注册（跑之前写死）：

- 只动共享交互维 `SharedFeatureIndex(f)`，`f ∈ {18, 19, 20, 22}`；单维扫描 `w ∈ {+0.5, +1, +2, +4}`；
  起点 = 包内当前 388 维权重；其它维一个都不动。
- 选择规则：Selection aggregate ≥ **+0.3 %** 且**没有任何单场回退 > 1 %**；并列取更小的 `|w|`、再取更靠前的 `f`。
- 选中后在三条轴跑 `intent-match`：LCS 不得低于冻结基线 −1 pp、Maintain 必须上升、`rsOgcd` 不得下降。
  任何一条不过 ⇒ E 判 FAIL，不再手调。
- 选择只用 Selection（仓库规定的尺子）与训练轴；`m1s`/`m2s` 只在最后验一次，不用来挑 `w`。

## 11. 不做什么

- 不做运行时束搜索/查表；蒸馏只落权重。
- 不改 `ResolveGcd`/`ResolveOgcd` 的 mask 与战术判断，不加塑形项，不动 `Selection()` 的场景。
- 不用 11–20 训练、挑权重或调超参（epochs/lr 在跑之前写死）。
- 不改模拟器机制、不新增动作、不动 Contracts ABI。
- 不按结果改门限（本文件 §2/§8/§9 的门先写死）。

## 12. 预算

| 步 | 内容 | 墙钟 |
| --- | --- | --- |
| A0 | 多副本数据（榜单 + 40 份 fetch）+ 两轴 | 1–2 h（实测一份 fetch 约 5 s / 22 k 事件 / 12 MB cache） |
| A1 | 覆盖率读数 | 1–2 h |
| A2 | parse 臂注入 | 1 h |
| A3 | 标签导出 | 2–3 h |
| B0 | 三轴基线冻结 | 20–40 min |
| B | E2 全量 20×2 | 40–80 min（~20 000 episodes） |
| C1 | ranker + held-out 重跑 | 1 h（训练秒级） |
| C2 | 意图蒸馏 + 重跑 | 2–3 h |
| D | 特征结构 + ES | 4–6 h（仅当触发） |

## 13. 风险与已定选择

1. **反事实状态分布**：E2 的槽快照来自被强制前缀之后的状态，真实运行很少到达。C1 只看应用集，
   标签准确率不作数。
2. **解析动作可能不 ready**：A2 只"表里有就注入"，否则记 `unready`，不硬塞（硬塞等于伪造）。
3. **覆盖率代理**：`BasePotency` 与真实伤害权重不同；判定用施放次数版，加权版只作报告。
4. **20 parse 偏少**：1–10 训练 / 11–20 留出；全 20 只作次要读数，不用来挑权重。
5. **自反馈**：改权重会改变后续帧的候选集，所以评估必须整场重跑，不能拿旧轨迹套新权重。
6. **DoT 快照语义**：刷新锁增伤倍率；覆盖率只按施放时刻记，DoT 收益仍归 E1 的读数。
7. **CN 匿名报告**：actor 的 `gameID` 是 `1000000+n`，按职业 id 认人会得到 0 个候选；同一报告可能
   有两个 `subType=Bard` 的 actor（id 6 与 9，实测 `kMGPha2FXLzA7VNx`）。批处理按"名字对上榜单 +
   cast 数最多"选人，误选会让整份 parse 的动作序列变成别人的。
8. **外部轴没有停手窗口**：101/102 若 20 份 parse 里没有 ≥ 4 s 的共时空档，轴只声明 `LengthMs`，
   不编窗口。这会让我们的模拟战斗时长与机制不同（boss 不消失），所以外部轴只用来判"意图/覆盖率
   是否同向"，不用来判绝对伤害。
9. **v2 可用性**：技能文档记录过整站 503（维护）。批处理遇 503 直接退出并保留 cache，不按"每块重试"
   硬跑；第二天续跑时 cache 命中就一个请求都不发。

## 14. 执行协议

沿用上一份 §10：一步一个实现子 Agent，主 Agent 复审出 PASS/FAIL；构建/运行串行；交付物是
`git diff --stat` + 命令原始输出 + 逐条自证。额外两条：

- 权重改动后必须 `dotnet build AEAssist4.sln` + `--ai-run` + 目标测试，再 `eval --suite=selection`。
- 训练器命令一律 `--allow-research`；`--weights` 显式给；证据落在 `artifacts/`。

## 15. 实测（待填）

每步一节，只写"杠杆 / 不是杠杆"或"达标 / 未达标"，并附原始命令与产物路径。

### 15.0 A0（多副本数据与轴）— 进行中

已验通的部分（2026-10-23 23:00–23:20）：

- 榜单：v2 `characterRankings` 一次拿到 100 条，剔除 `hidden` 取前 20；落盘
  `artifacts/fflogs/rankings-101-top20.json`（Vamp Fatale）、`rankings-102-top20.json`（Red Hot and Deep Blue）。
- 单份 fetch+import 实测：`kMGPha2FXLzA7VNx` f1（517 s）→ 22 040 events / 12 MB cache / **5 s**，
  389 发（gcd 215 / ogcd 172 / item 2）。
- 全量落盘：`artifacts/fflogs/reference-101/reference-sequences.jsonl`（20 行 / 702 040 B）、
  `reference-102/reference-sequences.jsonl`（20 行 / 684 384 B）；`rank` 已按榜单顺序改成 1–20
  （v2 importer 写的全是 0，合并后手工重排并在报告里核对）。
- CN 匿名坑实测：该报告两个 `subType=Bard` actor（id 6 无施法、id 9 才是本人）且 `gameID=1000006/1000009`，
  按 `gameID == 23` 认人直接 0 候选；40 份 parse 里最多的一份报告有 **283 个** Bard actor（跨 18 次
  开荒的记录），所以批处理必须"榜单角色名对 actor 名"优先，对不上才退回逐个试。40 份里名字命中
  38 份，2 份同名双命中（林延康、雪解）也按名字收窄后逐个试成功。
- 停手窗口（施放空档 + 保守边界）：
  - 101：20 份里 ≥ 4 s 的空档一共只有 4 个，分属 rank 4/13/14/18，**没有共有的** ⇒ 不编窗口；
  - 102：**两个共有窗口**——`[105967, 117625)` 与 `[162474, 178372)`（20/20 份都有覆盖它的空档，
    取"最晚的窗前最后一发"与"最早的窗后第一发"，窗内 0 发 GCD；窗内仍有 8 / 37 发非 GCD 自施，
    说明玩家没被锁行动 ⇒ `untargetable`）。
- 轴文件：`test/AEAssist4.Simulation/Schedules/m1s.json`（`lengthMs=515900`，无窗口）、
  `m2s.json`（`lengthMs=532600`，两个 `untargetable` 窗口），均带 `evidence` 与
  `unresolved: untargetable-vs-invulnerable`。

已验证：`dotnet build` 0 error；`FightScheduleFileTests` 4/4（含 `TheShippedSchedulesDirectoryConforms`
把两份新轴都过了一遍）；`intent-match --axis=m1s --in=artifacts/fflogs/reference-101` 与
`--axis=m2s --in=reference-102` 各 6 s 跑通，三轴基线见 §7.5（已冻结）。

### 15.1 A1（覆盖率读数）— **PASS**

实现：`Benchmark/BuffCoverage.cs`（新，738 行）+ `IntentMatch` 报告层接入（+26/−5）+ 7 个单测。
主 Agent 复审（2026-10-23 23:10）：

- 构建：`dotnet build AEAssist4.sln -c Debug` → 0 error（增量 0 warning）。
- 测试：`-class ...BuffCoverageTests` → 7/7；`-class ...IntentMatchTests` → 17/17。
- 决定性：`intent-match` 连跑两次，SHA256 均 `1FDE803C…7A2FB60`，256 815 B，逐字节相同。
- 范围：只动 3 份文件（`git status` 核对），未改 `SimulatedActionSpecs`（三条 20 s 时长从表里查）。

读数（20 parse；分子只取 39 个已对齐窗，分母是整场，口径见 §3）：

| 侧 | rsGcd | rsOgcd | anyGcd | anyOgcd | rsGcd(威力) | anyGcd(威力) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| parse | 9.70 % | **15.59 %** | 10.87 % | 15.67 % | 13.37 % | 14.41 % |
| ours | 9.40 % | **9.27 %** | 12.52 % | 13.27 % | 13.01 % | 15.94 % |
| 差（ours−parse） | −0.30 pp | **−6.32 pp** | +1.65 pp | −2.40 pp | −0.36 pp | +1.53 pp |

**判读：GCD 已经不差（我们甚至略高）；缺口全在 oGCD 吃 RS 的比例，差 6.3 pp。**
这与"让更多 GCD/OGCD 吃到增伤"的目标对上了，而且把目标收窄成了一条可测的线：oGCD 该往 RS 窗里排。
逐窗明细还能看出机制：解析侧 BV/RF 常在 RS **之前** 1–3 s 按下（窗口往回盖住开场 GCD），
我们侧常在 RS 之后 1–3 s（窗口往后再盖 2–3 发 GCD）——所以我们的 GCD 覆盖反而高、oGCD 覆盖低。
基线已冻结，作为 C1/C2 的外部对照。

已知口径缺口（记录，不改）：加权版用 `BasePotency` 代理；解析侧丢 `item/unknown`、我们侧丢药水，
两侧对"道具/职能动作"不完全对称；`anyBuff` 的 BV/RF 归属按"与这一段 RS 窗口重叠"。

### 15.2 A2（parse 臂注入）— **PASS（按 §5 退路收尾：不注入）**

逐槽诊断（每槽固定前 k 槽、让策略打第 k 发，读该帧全表）：

```
1/0 s2 radiant-encore  unready rank=-1 chosen=refulgent-arrow cand=8
1/0 s4 refulgent-arrow unready rank=-1 chosen=radiant-encore  cand=6
... 6 窗共 19 发 unready / 28 发 ready，injected=0，reason=state-divergence
```

- **19/19 都是 `not-in-candidates`**：解析打的 `radiant-encore` / `refulgent-arrow` / `resonant-arrow` /
  `blast-arrow` 需要自身 buff / proc / 量谱，在我们这一帧的全表里根本不存在；`TryForceGcd` 查的是
  `CopyGcdCandidates` 全表（不是 top-C），所以"在表里却强制失败"一次都没有。
- 判定：parse 臂在本模拟器里**结构性不可复现**（状态分叉），`c−b` **不可测**（`cMinusBCount=0`）；
  不注入（注入 = 伪造这一发能打）。E2 判定仍按 `c−a`：6/6 valid，`lever`。
- 回归：与 `e2-lindwurm.pre-a2-2026-10-23.json` 逐窗比对，`a / c / c−a / r_window` **6/6 完全一致**；
  episode 3705 → 3752（+47 = 每槽一次扫描），不影响目标值。
- 测试：`WindowOrderTests` 7/7（新增注入路径、unready 路径、注入不改候选集三条）。
- 差额：`injected` 在本 pilot 恒为 0（28 个 ready 槽的 rank 都在 0–3），注入路径只有单测覆盖。

### 15.3 A3a（意图标签）— 产物可用，但**暴露了 C2 的口径问题**

`intent-labels --axis=lindwurm`：293 行 / 39 个已对齐窗 / 20 parse，`unmapped=0`；两次运行 JSONL 与
meta 逐字节相同；`IntentLabelsTests` 6/6。

- 我们侧标签 `ourIntent` 100 % 是 **Burst**（293/293），而解析侧是 Filler 128 / Maintain 37 / Burst 128。
- 但 B0 的意图一致率是按**动作类别**算的，我们窗内动作是 Filler 55 / Maintain 0 / Burst 45——
  也就是说：**第一层说 Burst，第二层打出来的是 Filler**；A3a 的 `ourIntent`（第一层输出）与
  `parseIntent`（动作类别）不同源，不能直接当"我们已经预测对了/错了"。
- 结论（记录，不改预注册门）：**C2 的前提不成立**——把第一层训成复述解析的动作类别，不等于提高
  LCS（LCS 比的是动作类别，而我们的动作类别由第二层决定）。加上我们侧标签零方差（全 Burst），
  C2 的 4 类分类器只能学到"窗内多数类是 Filler"，风险大于收益。
  → **C2 降级为可选**；主路径改走 **C1（第二层动作蒸馏，标签来自 E2 最佳顺序）**，它同时覆盖
  Maintain 缺口（E2 最佳顺序含 DoT 注入）与窗内顺序缺口（+8.85 % 窗口伤害）。
- A3a 的产物与代码保留：一旦 C1 需要"第一层/lane 的对照实验"，这套标签（29+6 维、逐槽配对、
  未对齐窗排除）可以直接复用。

### 15.3b A3b（E2 决策点标签）— **PASS（符号修正后）**

- 实现：`GcdCandidateSnapshot` 加 29 维状态特征 + 逐候选 18 维动作特征（只在候选观测面打开时复算）；
  `window-order --emit-labels=<dir> [--label-parses=N]` 沿最佳完整顺序的前缀树取**父节点**同刻快照，
  写成 `CounterfactualLabelRow`（`labels.jsonl` + `weights.json` + `meta.json`）。
- 回归：与 `e2-lindwurm.pre-a2-2026-10-23.json` 逐窗 `a / c / c−a / r_window` **6/6 完全一致**；
  pilot 325 行（6 窗 × 8 槽，候选 54–70/窗），`skipped` 为空。
- **符号缺陷（复审抓到）**：`CounterfactualRanker` 的口径是 `delta = obj(alternative) − obj(action)`，
  正 = alternative 更好；子 Agent 按任务书写的 `+(c−a)/M` 会让训练方向反转（accuracy 23.4 %→28.0 %
  正是它在压低计划动作）。主 Agent 直接改成 **`delta = −(c−a)/M`**，并补了方向单测：
  合成可分行训 200 轮后 `LastAccuracy = 1.0` 且 `ScoreDifference(计划动作 vs 其它) < 0`；
  `meta.deltaDefinition` / `deltaNote` / `candidateScope` 同步写清"模仿标签、全表候选、非逐槽反事实"。
- 测试：`WindowOrderLabelTests` 6/6；构建 0 error（唯一 warning 仍是既有的 `SigmaScale` CA2264）。

### 15.4 B（E2 全量）

### 15.5 C1（L2 蒸馏）— **FAIL**（触发 §10 的 D）

训练集：`--parses=10 --windows=2`，12 530 episodes / 3 150 s，20/20 窗 `lever`（median `r_window`
10.69 %）；**1 069 行**标签（负 delta）。

| 预算 | Selection Δ mean [worst..best] | 判定 |
| --- | --- | --- |
| E=10 | **−1.7 %** [−5.7..+0.8] | 最好的一版，仍破门 ④（−0.3 %） |
| E=30 | −3.1 % [−5.8..−0.8] | |
| E=100 | −4.4 % [−7.8..−2.4] | |
| E=200 | −4.7 % [−8.3..−2.4] | |

E=10 那版的三轴读数（门 ③）：`lindwurm` LCS 71.25 → **68.95 %**、`m1s` 71.37 → **67.75 %**、
`m2s` 62.09 → 62.09 %；Maintain 0 / 0 / 2.27 %（没学到 DoT）；`rsOgcd` 9.27 → 11.11、5.62 → 6.31、
4.43 → 4.38。

**判定：FAIL。** 两个独立信号同时指向"线性第二层表达不了窗内顺序"：① 标签把 DoT 用起来了
（pilot 版 200 轮 Maintain 0 → 6.8 %）但 Selection 全面下滑；② 全预算下 LCS 不升反降。
按 §10 触发 D（第二层看不见"窗内第几发 / 剩余增伤"，只能加状态×动作的交互特征）。

### 15.6 C2（L1 意图蒸馏）

### 15.7 D（特征结构，2026-10-24 01:20 触发）

**D1（结构与特征）— PASS**：

- `ActionFeatureCount 18 → 24`，`Total 358 → 388`，偏移 `120 / 124 / 236 / 332 / 356 / 380`；
  六条交互特征（18 窗内×DoT、19 窗内×`iron-jaws`、20 RS 剩余×oGCD、21 DoT 活过窗×`iron-jaws`、
  22 窗内×爆发开关、23 团辅窗×oGCD）在包与训练器两侧同构；`UpgradeV4` 逐意图块搬 18→24 补 0；
  `weights.json` 388 维（原 330 逐项核对 `mismatches=0`，新增维全 0）。
- 验证：构建 0 error；`WindowInteractionFeatureTests` 6/6、`CounterfactualLabelTests` 6/6（现在跑"零权重 +
  给 18..23 非零系数"两遍，分数与策略报告逐位相等）、`PolicyBundleTests` 5/5、`BardTimeFeatureTests` 12/12、
  `BardPartyBuffFeatureTests` 16/16、`ObjectiveV2Tests` 6/6、`EpisodeRunnerTests` 27/27；
  `--ai-run` 五阶段 + pull 全过；`intent-match` 仍 71.25 %，报告与基线逐字段相等（零权重下新特征中性）。
- 全量测试曾因计划文档里的一个禁用词红了一条（`TermGlossaryTests`），已换成中性说法，复跑 3/3。
- 已知口径：`#21` 带 `inRsWindow` 前置（窗外强制 0，语义是"刷新能锁住整段增伤"）；`#20/#23` 在 oGCD lane
  内对所有候选同值（只能整体抬/压 lane 的 hold 阈值，区分开关靠 `#22`）——训练时要按这个前提读。

**D2（v4 标签 + 蒸馏）— FAIL（触发 ES）**：

- v4 标签：`--parses=10 --windows=2` 重新生成 1 069 行；与 v3 那次逐窗 `a/c` **0 处不一致**（新特征零权重下中性）。
- 全量 ranker（旧维也动）：E=10/30/100/200 的 Selection 依次 **−1.7 / −3.1 / −4.4 / −4.7 %**（与 v3 同量级，
  新特征没救回来）。
- **只更新新维**（新开关 `train-ranker --new-features-only`：只动 18..23 × 4 意图 + 共享，共 30 维，偏置与旧维冻结；
  单测钉住"旧维逐位不动"）：E=10/30/100 全部 **0.0 %**（权重变化太小、一个决策都没翻），E=200 **−0.9 %**
  （worst −4.7 %）。→ 门 ① 回收率 = 0，FAIL。
- 结论：**线性第二层 + 有监督模仿标签这条路走不通**，不是特征不够，而是"每个 alternative 都更差"的窗口级信号
  与逐槽决策不匹配。剩下的合法手段是 ES（直接对目标函数搜，不经过标签）。

**ES 探针（30 代 × 12）**：Selection aggregate 27 187（基线 27 943）= **−2.7 %**，worst −5.0 %（`lindwurm`）、
best +0.4 %；不满足「≥ +0.3 % 且单场回退 ≤ 1 %」→ 不续跑 120 代，结构路线停。

**E（手工交互权重扫描）**：`SharedFeatureIndex(18/19/20/22)` × `w ∈ {0.5,1,2,4}` 共 16 组，按 §10b 的规则
没有一组达标——最好的是 `f18,w0.5` **−0.2 %**（worst −0.6 %）；`f20/f22` 四档全部 **0.0 %**（正如口径预警：
这两维在 oGCD lane 内对全体候选同值，抬不动排序）；`f19` 全负（−1.7…−7.4 %）。
补测 `f21`（"DoT 会活过窗"那条精确条件）`w ∈ {0.5,1,2,4,8}`：−0.2 / −0.4 / −0.4 / −4.0 / −4.0 %，
两组与 `f19` 的组合 −6.2 / −7.4 %——**没有一组过 +0.3 %**。

**实测反事实标签（P5 的 `counterfactual`，368 行 / 66 个正 delta）**：用真实逐槽 rollout 的差值训练排序器，
E=10/30/100 的 Selection 为 **−3.4 / −6.6 / −41.6 %**——有监督改权重这条路整体被判死，不是标签口径的问题。

**小结（截至 2026-10-24 02:20）**：A0–E 全部按预注册门跑完，**没有一条权重/特征路线能让 Selection 不掉**；
三轴读数（LCS 71.25 / Maintain 0 / rsOgcd 9.27）与冻结基线一致，目标数值**未达成**。下一步只能动策略逻辑
（窗感知的 DoT/顺序规则、或动作层的运行时约束），这超出本计划 §11 的"不改策略"边界，需要用户放行。

### 15.8 E-谓词（窗末 DoT clip，2026-10-24 03:55）

提案 `docs/plans/2026-10-24-window-aware-policy-proposal.md` 的选项 ① 落地为第四台 plan 谓词
`WindowDotClip`，并加了谓词掩码（`BardPlanMode.Clip` / `--plans=clip`），默认仍 `Off`。

**隔离读数**（`--plans=clip`，与临时短接旧三台的历史读数逐位一致）：

| 读数 | 默认 | clip | 差 |
| --- | --- | --- | --- |
| Selection aggregate | 27 943.44 | 27 963.41 | **+0.071 %** |
| lindwurm / m1s / m2s LCS | 71.25 / 71.37 / 62.09 % | **73.80 / 74.19 / 64.84 %** | **+2.55 / +2.82 / +2.75 pp** |
| lindwurm Maintain | 0.00 % | 0.00 % | 0 |
| rsOgcd（三轴） | 9.27 / 5.62 / 4.43 % | 同 | 0 |

判定：**方向对、量不够**——门 ① 要 +0.3 %（实测 +0.071 %），门 ② 要 Maintain ≥ 8 %（实测 0）。
机制：窗末意图确实翻成 `Maintain`（`WindowDotClipBias=4` 才压得过 `Burst` 的 >2 logit 领先），
但第二层在 `Maintain` 下仍没选 DoT。

**补 Maintain 的两次权重尝试都失败**：`Maintain→IronJaws` +1/+2/+4 → Maintain 9.7–10.4 % 但 Selection
−8.3…−8.7 %（worst −42.6 %）；共享 `f21` × `plans=clip` 1/2/4 → Maintain 23/52 % 但 LCS 62/47 %。
结论：**"多刷 DoT"用权重做不到**，8 % Maintain 只剩动作层规则（选项 ②）一条路。

验证：`BardPlanLayerTests` 30/30、`--ai-run` 全过、构建 0 error；默认 `Off` 逐位不变。

**动作级 clip（选项 ② 的第一小步，2026-10-24 04:10）**：`Clip` 模式下窗末那一帧给 `iron-jaws` 一个
帧内分数加成（`WindowDotClipActionBonus = 8`，只影响这一帧这一发；默认 `Off`）。读数：

| 配置 | lindwurm / m1s / m2s LCS | Maintain（三轴） | Selection |
| --- | --- | --- | --- |
| 默认 | 71.25 / 71.37 / 62.09 % | 0 / 1.25 / 2.27 % | 27 943.44 |
| 意图级 clip（上一节） | **73.80 / 74.19 / 64.84 %** | 0 / 1.25 / 2.27 % | 27 963.41 |
| 意图级 + 动作级 clip | 64.54 / 66.13 / 62.11 % | **16.56 / 19.17 / 17.39 %** | 27 941.70 |

**这是一个硬取舍**：动作级 clip 把 Maintain 推过 8 %（16.6–19.2 %），但 LCS 掉 7–8 pp、Selection 也不再为正；
意图级 clip 反过来（LCS +2.6–2.8 pp，Maintain 不动）。原因是解析的 Maintain 动作出现在特定槽位，
"窗末一律换 `iron-jaws`"与它的序列对不上。两条读数都记在这里，谁优先需要用户拍板。

**槽位分析（2026-10-24 04:20）**：39 个已对齐窗里，解析的 Maintain 动作分布是
k=1:1 / 2:11 / 3:10 / 4:15 / 5:15 / **6:21 / 7:20** / 8:13 / 9:1——峰值在窗内第 6–7 发；
我们的意图级 clip 只在第 8 发（`RagingRemainingMs <= 2500`）翻意图。逐槽一致率也证实：
clip 只把 k=8 从 62 % 抬到 78 %，k=1–7 一点没动（46–50 %）。

**把触发提前到 k≈6–7 的探针**（`RagingRemainingMs <= OneGcdMs * 4` + 动作级加成）：Selection 掉到
27 191.21（**−2.7 %**），比只改末发更差；提前换 `iron-jaws` 会白丢 DoT 跳数。探针已还原（`<= OneGcdMs`），
31 条 plan 测试复跑全绿。

结论不变：**末发 clip 是 objective 的最佳点，但它只修第 8 发；解析的 Maintain 峰值在第 6–7 发**，
两条目标（LCS / Maintain）在"只改规则、不估序列价值"的范围内互斥。

**触发时点扫描（2026-10-24 04:40）**：`WindowDotClip` 的进入门限 `RagingRemainingMs <= OneGcdMs * N`：

| N | 动作级加成 | Selection aggregate | lindwurm LCS |
| --- | --- | --- | --- |
| 1（末发，默认） | 8 | 27 941.70 | 64.54 % |
| 1 | 0（意图级） | **27 963.41（+0.071 %）** | **73.80 %** |
| 4（窗内第 5 发起） | 8 | 27 191.21（−2.7 %） | — |
| 4 | 0 | **27 994.16（+0.18 %）** | 71.23 % |

两条前沿：**要 LCS 就 N=1 意图级（73.80 %），要 Selection 就 N=4 意图级（+0.18 %），但没有一格同时过两个门**。

**配对 seed 检验（`run --seeds=0:20 --schedule=lindwurm`，默认 vs `--plans=clip`）**：
mean Δ = **−0.5**，sd 54.7，95 % CI **[−24.5, +23.5]**，正 seed **2/20**——意图级 clip 在 20 个
proc/机制变体上与默认**统计上不可分**（单次 eval 的 +63 是夹具噪声）。这条读数是"不退化"的证据，
不是"有提升"的证据。

**当前可交付的最佳配置**（都默认 `Off`，需用户放行才上线）：

- `PlanMode.Clip` + `N=1` + 动作级加成 0：LCS **73.80 / 74.19 / 64.84 %**、Selection **+0.071 %**、Maintain 0；
- `PlanMode.Clip` + `N=4` + 动作级加成 0：Selection **+0.18 %**、LCS 71.23 %、Maintain 0；
- `PlanMode.Clip` + `N=1` + 动作级加成 8：Maintain **16.6–19.2 %**、LCS 64.5–66.1 %、Selection −0.006 %。
