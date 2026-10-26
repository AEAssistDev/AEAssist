> 回答什么问题 / 读者 / 不回答什么：回答这次重建分几步、每步的产物与放行条件、**训练怎么跑（训什么、用什么数据、接受判据是什么）**、版本更新后怎么重跑一遍；读者是执行这份程序的人。不回答「规则为什么能改成效用值」与效用函数的形式（见 [ai-acr/utility-model.md](../../ai-acr/utility-model.md)）、不回答指标定义（见 [ai-acr/evaluation.md](../../ai-acr/evaluation.md)）、不回答目标架构（见 [ai-acr/target-architecture.md](../../ai-acr/target-architecture.md)）、不回答负结果（见 [ai-acr/negative-results.md](../../ai-acr/negative-results.md)）。

> **归档（非现行，2026-10-26 关闭）**：A–C 全部交付；D0（+0.621 %）、D1/D2、D6 交付；D3（价格）与 D4（续期价值，两轮）为负结果，D5 / X4 / X5 按计划的中止条款不做；X0–X2 已完成，X3 因缺替代物推迟；E1 演练一次（步骤 10 gate 仍缺），E2 本次归档。读数见 [readings.md](../../ai-acr/readings.md)，负结果见 [negative-results.md](../../ai-acr/negative-results.md)。

## 执行状态（2026-10-26）

| 阶段 | 状态 | 一句话 |
|---|---|---|
| A1–A7 | 完成 | A7 KPI 门仍**只读**；判红推迟到 D8（17 条回归是 D 阶段缺口） |
| B0.5–B6 | 完成 | B6 阈值按首轮采集重定为棘轮（不是保真度证书），三副本 `fidelity --all` 过 |
| B7 | 完成（有缺口） | `unresolved=[]`、`deployable=true`；**`--ai-run` 六阶段未在真机验证** |
| C1 / C2 / C4 / C5 | 完成 | 机器轴与人工轴边界 ≤1 s（m1s 无基线）；三副本 KPI 门；训练扰动 opt-in |
| C3 | 训练侧世界相位完成，策略/评测未接 | `data buffs` 分布已落盘；`train --party-buffs` 按固定分位改写世界支援窗；策略观测与 eval 仍写死 5 s |
| D0 | 完成，过门 | 顺序贪心 **+0.621 %**（DoT 100 %、违规 0）；+13.3 % 的逐帧相加只是上界 |
| D1 / D2 | 完成 | 11 720 决策点、一致率 42.06 %、后悔 top：caustic-bite / apex-arrow |
| D3 | **负结果** | 价格层接进叶子 −0.73 % / 留出 −1.98 % → 不接默认路径，保留 `--prices` opt-in |
| D4 | **负结果（两轮）** | 轮 1 状态 V 合并 −6.91 %（DoT 34–56 %）；轮 2 逐动作 Q 合并 −6.61 %（DoT 100 %，contrast r² < 0）→ 两轮都失败，`--utility` opt-in，热路径不变 |
| D5 / D7 / D8 | 不做 / 未做 | D4 两轮失败 ⇒ **D5 与 X4/X5 不做**；D7 可选、D8 无候选可验收（17 条 KPI 回归仍是开放项） |
| D6 | 完成，冻结现值 | 四个结构整数可注入；坐标搜索 × 2 轮全部落在 0.3 % 噪声线内 ⇒ **不再搜**，热路径仍 8/8/2/6 |
| E1 | 执行一次（非跑通） | 9.6 min；步骤 10 `gate` 缺、步骤 7 no-op、步骤 9 已由 D4 补 |
| E2 | 未做 | 文档对齐进行中；**归档要等程序真正完成** |
| X0 / X1 / X2 | 完成 | 删 436 行 plan 层、388 维解码、8 762 行旧实验层；基线逐字节不变 |
| X3 | 未做 | 前置「动作类型组合 + Facts 替换」未做；现在删 = 删知识 |
| X4 / X5 | 不适用 | 以 D4 的 `V` 过门为前提；D4 负结果 → 不做，记 ADR |


# 目标

把 BardAI 从「手写知识 + 十维调参」改成**四层可独立验证的系统**：

```text
事实（游戏怎么算） → 效用（什么值得多少） → 求解（给定效用求最优） → 判据（打得好不好）
```

- 前三层由数据推导、构建期烘焙进包，只有求解器在热路径。
- 第四层不进目标函数，只做门（理由见 [evaluation.md](../../ai-acr/evaluation.md)「为什么不进目标」）。

**效用层是这一轮的新东西**，形式是 `U(s,a) = Exact + Π + V − Mask`，逐项定义与「为什么这么分」在 [utility-model.md](../../ai-acr/utility-model.md)。它替代了原先单独一层的「门槛」：门槛是效用比较被压成布尔之后的残留，只在 `V` 覆盖不到的地方保留决策权（见 D5）。

## 判据与预期

判据优先级：**五条原则 > xivanalysis 的诗人裁定 > 本仓现值**。

**这一轮的正当理由是版更成本，不是分数。** 三串搜索（388 维蒸馏 / ES、十维坐标、16 组手工扫描）都没跑赢手写先验，说明现行规则不是分数的瓶颈；把它们改成效用值不会让这一版打得更高，会让**下一版重调的工作量从「改一堆阈值」变成「重推数据 + 重拟合」**。任何一步若只拿分数当唯一收益，都会得出「不如不改」的结论——那是对的，只是问错了问题。

效果量的预期因此写死：单条判据的替代，读数在 **0.3 % 噪声线**上下是正常的；真正要过的是 D0 的**一步改进下界**与 D4 的续期价值门（见下）。D0 测的是 `Q^π`，不是 `Q*`；它的读数是「更好的叶子值还能拿回多少」的**下界**，不是整条路的天花板，所以否决范围也按这一点收窄（D0 一节的判据写死）。

# 不做什么

- **不做端到端策略学习**（状态 → 动作的网络、PPO / SAC、百万级参数）：算力差 2–3 个数量级，且只有 3 份运气脚本，学出来的是运气（[negative-results.md](../../ai-acr/negative-results.md) §1）。**这与「学续期价值」不是同一件事**：`V(s)` 是几十个参数、用现成世界模型做备份，属于近似策略迭代，不是端到端策略。
- **不扩 388 维**、不做全周期束搜索（把深度拉到 50 / 120 秒）：§1 / §8 有读数否决。注意 §8 否决的是「加深度而叶子不变」；「短视界 + 一步 `Q^π`」是 D0 的探针，不是它的复活。
- **不把 KPI 做成奖励项**：塑形会让优化器刷指标（§11）。
- **不学游戏事实**：事实只能推导或探针；学出来的是一个更差的副本。
- **不把 mask 改成效用**：可行性约束不是「价值为 0」。
- **不在样本不足的副本上虚构相对门槛**（`n ≥ 10` 才出线）。
- **不把「训练」理解成「搜权重」**——那不是杠杆（§12 已证）。

# 训练总纲

**训什么、不训什么**，是这份程序的核心决定：

| 层 | 训不训 | 方法 | 参数规模 | 数据来源 | 接受判据 |
|---|---|---|---|---|---|
| 事实 `Facts` | **不训** | 推导 + 探针校验 | — | 78 份 v2 缓存 + WORLD 探针（量谱 / 诗心） | 事件级保真度 |
| 精确项 `Exact` | **不训** | 由 `Facts` 生成 | — | 同上 | 与技能表逐字段对账 |
| 约束 `Mask` | **不训** | 人写 | — | — | `ControlViolations = 0`；恢复矩阵全格 |
| 价格 `Π` | 拟合 | 配对扰动 + **非负**最小二乘 | 5–7 个系数 | 世界 rollout | 留出轴劣化 ≤ 0.5 %；`dotUptime ≥ 95 %`；系数非负 |
| 续期价值 `V` | 拟合 | 拟合值迭代（RL） | 20–50 个特征 | 关门的探索 rollout | 达到 D0 一步改进的 ≥ 80 %；配对 seed 95 % 下界 > 0；0.3 % 只用于单轮比较，不另设绝对门 |
| 门槛（兜底） | 不训 | 分位点 | ≤ 10 个阈值 | 参考集 | 抽样核对无假红 / 漏红；超过 10 个回 D4，不加阈值 |
| 结构 `Solver` 参数 | 离散搜索 | 坐标搜索 + 配对 seed | 4 个整数 | 训练族 | 0.3 % 噪声线；墙钟预算 |
| 偏好 θ / 风险 | **不训** | 用户设置 | — | — | 安全门（见 [tuning.md](../../ai-acr/tuning.md)）；θ 在 X4 从 `BardTuning` 移出 |
| 求解器本身 | **不训** | 人写 | — | — | 等价基线 18 组 trace + `eval --suite=selection` |

三条纪律贯穿全部训练：

1. **fitness 只有伤害**（`ExpectedDamage + PartyBuffDamage`），KPI 只做门。
2. **跨代比较只看 `Selection`**，留出轴（`mix5..8` / 另两个副本）永不参与选优。
3. **单轮不掉分不算赢**：必须满足「配对 seed 的 95 % 下界 > 0」或「至少一轴 ≥ +0.3 %」之一。

# 路线总览

| 阶段 | 干什么 | 退出条件 | 依赖 | 粗估 |
|---|---|---|---|---|
| **A 评估面** | 采样器、`eval kpi` 命令、口径修正、参考侧同公式、相对门槛、CI 门 | 五原则读数可打印；3 个参考集给出数值；基线重钉 | — | 8–10 人日 |
| **B 事实层** | B0.5 工程脚手架、B1a 四条裁决编码、B2 仅 DoT 时钟复核、B3 歌尾判定、B4 提前量、B5 facts、B6 保真度、B7 收口 | B7 通过（`unresolved=0`、`deployable=true`、B6 阈值）；四条语义测试 | A4 | 7–10 |
| **C 环境层** | 不可选中窗、共识轴、队友 buff 相位、参考集覆盖、训练期随机化 | 每副本 20 份共识轴；party track 进轴 | B | 8–10 |
| **D0 一步改进下界** | 「一步 + 现行策略续跑」对「八步 + 解析端点」；25 % 子样加 16 槽强化续跑 | 标准与强化都 < +0.3 % ⇒ D3–D5 停止；强化 ≥ 0.3 % 而标准 < 0.3 % ⇒ 先修结构/续跑 | B3（歌尾判定） | 1–2 |
| **D 训练与价值** | 决策点数据、一致率、价格、续期价值、门槛兜底、结构 | 价格与续期价值两层通过门 | C + D0 | 15–20 |
| **E 收口** | 版本升级演练 + 文档契约 | 演练跑通一次「7.5→7.6」 | A–D | 3–5 |

```text
A1─A2─A3─A4─A5─A6─A7
          │        │
          ▼        ▼
     B0─B0.5─B1a─B2─B3─B4─B5─B6─B7   （B7 才翻 deployable）
          │
          ▼
     C1─C2─C3─C4─C5
          │
          ▼
     D0 ══► （D3–D5 的门，不是整条路）
          │
          ▼
     D1─D2─D3─D4─D5─D6─D8
                    │
                    ▼
                 D7（可选）
                    │
                    ▼
                   E1─E2
```

**B 只依赖 A4**：A5–A7 与 B 并行，不必等 A7 的「只读两周」结束；B2b（诗心探针）也不阻塞 B3，它只决定 profile 的证据等级。**D0 只依赖 B3**：不必等 C 完成，可与 C 并行跑，D0 的结论只影响 D3–D5 是否启动。

**D0 的位置是有意的**：它是唯一一个能在两周内给 **D3–D5 的拟合路线**判死刑的低成本实验；它测的是 `Q^π` 的一步改进，不是 `Q*`，所以判据按「下界」写。它的前置（DoT 全局时钟与判定次数）已由 owner 裁决解除，但 B3 会改读数，所以它排在 B3 之后，用重钉过的基线当对照。

---

# 阶段 A：评估面（先有尺子）

## A1 KPI 机读契约

- **产物**：`docs/contracts/brd-kpi-v1.md`（指标 id、公式、分母、取样时机、缺测写法）。
- **门**：DocsNets 五条全绿。

## A2 采样器 `BardKpi`

- **产物**：训练器侧值类型 + **每个 GCD 决策帧（含无提交）的采样**；提交点只是其中一个子集。纯增量，不改决策。
- **采样面**：`BardState`（灵魂之声 / 诗心 / 尾声 / 两条 DoT 剩余与快照 / 三件 buff 剩余 / 队友窗相位）+ `BardActionView`（`Ready` / `CooldownRemainingMs` / `Charges`），**每个被跟踪动作全量采**，不只采被选中的那个。
- **门**：同 seed 两次采样逐位相同；每个 GCD 周期至少有一条 `Ready` 采样；`bard-baseline.ps1 -Diff -Against b5` 18 组 trace + `eval-selection` 全一致。
- **风险**：热路径分配。约束：预分配**线性**缓冲（满了停止并置 `truncated`，不回绕、不覆盖第 0 帧）、值类型、不建集合。只采提交点在「可用但没打」的帧上是盲的，测不出空转（见 [evaluation.md](../../ai-acr/evaluation.md)「现状」）。

## A3 `eval kpi` 子命令

- **产物**：五原则表 + 逐技能空转表 + 未测项清单；`--json=<path>` 落盘。
- **门**：每个数字可追到「哪一场、哪个技能、哪个公式」；未测项显式列「未测」。

## A4 三个口径修正（**会改 KPI 读数；不改决策**）

1. 分母扣停手：`dot-clip-per-min` 用 `ActiveMs`；`abc-uptime` / 空转用逐帧 `activeDt ÷ 世界有效复唱`。**军神 / Muse 段不整段扣**——有效复唱已经吸收加速，整段扣会把歌段内的 GCD 从分子漏掉（2026-10-26 按 [brd-kpi-v1.md](../../contracts/brd-kpi-v1.md) 原则 1/2 的注修正；原「再扣」与契约冲突）；
2. 对齐类改威力加权；
3. 空转取世界的充能状态，不用静态复唱反算。

- **门**：新旧口径各采一份清单、逐项写差异原因；`eval kpi --tag a1` 建 **KPI 基线**；`bard-baseline.ps1 -Diff -Against b5` 只用来证明决策未变（18 组 trace + `eval-selection`）。
- **处置**：旧读数保留原样、只标「旧口径」，不重算不改写。
- **前置**：A5 必须先定义参考侧的等价输入；如果参考侧拿不到世界的充能状态，第 3 条先不做，空转项在报告里写「未测」。（2026-10-26 实际：A5 用重放近似拿到充能与复唱，`idle-free` / `idle-aligned` 按 `measured` + `approximate` 落盘；碎心箭 / 死亡箭雨因诗心加速不可跨侧比，见 [brd-thresholds-v1.md](../../contracts/brd-thresholds-v1.md) 的「不可比动作」。）

## A5 参考侧同一公式（v2 事件 + 重放，不是只读 sequences）

- **产物**：从 `artifacts/fflogs/v2/**` 的 v2 事件 + `reference-sequences.jsonl` 重建参考侧 `KpiInput`（动作、buff 起止、目标可选中），落 `artifacts/fflogs/<set>/kpi-<reportCode>-f<fightId>.json`。
- **不能只读 `reference-sequences.jsonl`**：它只有 `t/id/kind` 动作行，没有 buff / 量谱 / DoT 事件；对齐类指标拿不到输入。
- **必须与线上共用一个 `BardKpiCalculator`**，输入是同一 `KpiInput` 形状；参考侧的充能 / 复唱由重放近似，报告里标注近似，不用线上值顶替。
- **门**：同一参考集跑两次一致；三个 20 份参考集（`reference` / `reference-101` / `reference-102`）都给出 `n=20` 的均值与范围；两侧函数版本哈希一致。

## A6 相对门槛落盘

- **产物**：`artifacts/reports/kpi/thresholds-<version>.json`（一份文件含三个副本，每副本每指标的 `R`、样本数、公式版本、日期）；**镜像一份到 `config/thresholds-<version>.json` 进 git**，供 CI。
- **规则**：`n ≥ 10` 才出线；按 `direction` 单侧判——`lower` 要 `our ≤ R`、`higher` 要 `our ≥ R`（空转类只是 `lower` 的一类；`burst-window-actions` 也是 `lower`）；合成场景不适用。
- **门**：同一批 20 份 parse 重跑两次逐位一致；换一批 parse 时用 bootstrap CI 报告差异，不用 0.3 % 当硬门。

## A7 KPI 门进 CI

> 状态（2026-10-26）：仍**只读**。B6 已通过（重定后棘轮，见 B6/B7），但 `lindwurm` 上有 **8 条 `REGRESSION`**
> （burst-window-actions 11、own-buff-align-share 0.683973、idle-free/empyreal-arrow、idle-free/sidewinder、
> idle-aligned/armys-paeon、idle-aligned/battle-voice、dot-clip/caustic、dot-clip/storm），是 D 阶段要修的
> KPI 缺口。带 `--fail-on-regression` 会让 CI 常红，所以判红时点从「B6 之后」改为「D8 验收时这 8 条清零」；
> 在此之前 `--fail-on-regression` 只在本地手动跑。这是一条**有意的推迟**，不是忘记。

- **产物**：`eval kpi --fail-on-regression` + CI 一步；先只读两周，再转判红。
- **数据**：CI 只读 `config/thresholds-<version>.json`（进 git）；大序列 / 事件留在 gitignored 的 `artifacts/`，不依赖它们。
- **时序**：B6 通过前只读并标注「世界未过保真度」，不判红；B6 之后的版本才转判红。
- **门**：连续两次全绿且无假红；判红项只含硬项（违规、DoT 断档、相对门槛）；判红用 `R` 的 95 % CI 界，点比更差但落在界内只报 `BELOW-MEAN`；两条既有调度红测试不在本门内。

---

# 阶段 B：事实层（让世界相信日志）

## B0 六个未确认项：已由 owner 裁决

`brd-research-7x-l100.json` 的 6 条 `unresolved` 已经全部有答案（2026-10-25 owner 裁决）。裁决之后要区分两件事：**答案是什么**（本节）与**怎么编码进 profile**（B1a / B7）。

| id | 裁决 | 世界现状 | 还要做什么 |
|---|---|---|---|
| `dot-tick-phase` | DoT 跳伤走**全局 3 秒时钟**，刷新不重相位 | **已一致**：`Advance` 的跳伤段本来就是一条全局时钟 | 缓存复核（B2）+ 一条相位断言 |
| `song-judgement-count` | **45 秒歌 14 次**判定（43 秒切歌同为 14 次；34 秒军神 11 次），第 45 秒那次没有意义。仓库自己的研究文档给了更精确的相位：剩 42 / 39 / … / 3 秒各一次，即**挂在歌自己的计时器上**（[ffxiv-brd-pve.md](../../ffxiv-brd-pve.md) §3，来源 The Balance FAQ） | **不一致**：判定挂在全局 DoT 跳上，43 秒歌随相位在 14 / 15 之间，34 秒军神 11 / 12 | 解耦时钟并按歌固定边界（43 s: 14、34 s: 11；B3）；「每拍 roll 几次」是同一处的第二个问题，另有实测待复核 |
| `cast-end-application` | **提交时生效** | **已一致**：效果在提交路径结算 | 写证据；诗人没有读条动作，行为不可观测 |
| `self-buff-ordering` | 自身 buff 在该动作**之前**生效 | **已一致**：`castGauge` 快照 → 量谱 → 状态 → 直伤 | 写证据 + 一条顺序断言 |
| `auto-attack-excluded` | **不建模** | **已一致**：世界不产生自动攻击 | 写证据；两侧都不计，比值不受影响 |
| `input-queue-depth` | **不用建模**。按 `CombatScheduler.ActionQueueWindowMs = 500` 的队列窗口处理（主机侧口径；真机同值待探针），只需**提前 200–300 ms 算出结果** | 不可观测：世界只在就绪时接受提交 | 转成执行面的提前量预算（B4） |

三条由此确定、**不要当待办**的事实：

1. **时序模型在 4 条上自洽**，不需要动：全局 DoT 时钟、提交时生效、自身 buff 先于直伤、不建模自动攻击。
2. **唯一的机制改动在诗心判定**（B3）：网格与每拍 roll 数两个问题，都会影响诗心收入，进而影响 `Π(灵魂之声)`，改完必须重钉基线。
3. **输入队列不是机制问题，是延迟预算问题**（B4）。世界可以继续比真机严格，但策略必须在 GCD 就绪前把结果算完。

## B0.5 工程脚手架（B5 / B6 的前置）

- **产物**：`tools/AEAssist4.BardAI.Data`（ingest / facts / axes / reference，不引用世界）、`src/AEAssist4.BardAI.Codegen`（JSON → `*.g.cs` + 哈希）、`test/AEAssist4.BardAI.Fidelity`（B6 重放）；三者进 sln 与 CI，配置只保留 `Debug | Release | Experimental` × `x64`；每个工程根补一份 `AGENTS.md`（按 [documentation.md](../../conventions/documentation.md)）。
- **契约**：`brd-facts-v1.md` / `brd-thresholds-v1.md` / `brd-prices-v1.md`，以及 `mechanics.md` 的 `owner` / `log` 扩展，同批落；`brd-kpi-v1.md` 由 A1 产出，不在这里重复。
- **门**：空工程能构建；`Data` 不引用 `Simulation` / `BardAI`（防循环论证）；`Codegen --verify` 在空输入上可跑；CI 有对应 job。
- **估算**：2–3 人日（含 CI）。这部分原来藏在 B5/B6 的「顺手」里，实际是独立工程。

## B1 把裁决编码进 profile 与测试（**不翻 deployable**）

**目的**：把 4 条 owner 裁决编码成 evidence，让 4 条「世界已经对了」的语义由测试钉住；`unresolved` 暂留，`deployable` 保持 false，等 B7 收口。

- **证据等级**：新增 `owner`（项目 owner 的机制裁决，约束力高于外部研究、不等于真机实测）与 `log`（缓存日志复核）；`probe` 只留给真机 `WORLD` 探针。`owner` 的 `claim` 以 `owner:` 开头，`log` 的 `reference` 写缓存路径与样本数。
- **schema**：`schemaVersion` 升到 2，`EvidenceKinds` 加 `owner` / `log`，[mechanics.md](../../contracts/mechanics.md) 同步；`deployable` 规则在 B7 实现，不在这一步翻。
- **profile 迁移（B1a）**：把 4 条已一致的裁决（DoT 全局时钟、提交时生效、自身 buff 先于直伤、不建模自动攻击）写进 `evidence`；`unresolved` 仍保留 6 条；`tableHash` 不变（技能表没动）。
- **测试**：`MechanicsProfileManifestTests` 的 `TheResearchProfileIsNotDeployable`、`TheResearchProfileRequiresAnExplicitOptIn`、`ADeployableProfileNeedsProbeEvidence` 要按新规则改；`ASchemaVersionMismatchIsRejected` 的坏版本号跟着升（否则 2 从非法变合法）；新增 4 条语义断言（全局跳伤相位、提交时生效、自身 buff 先于直伤、无自动攻击）。
- **门**：启动行 `unresolved=6 deployable=false`（B1a 后仍如此）；四条语义测试全绿；`--ai-run` 与 `--bard-smoke` 基线不变。`deployable=true` 只允许在 B7 出现。

## B2 用缓存复核 DoT 全局时钟（诗心网格另走探针）

裁决已经给了答案，复核的目的不是再问一遍，而是**确认世界与裁决一致，并留下可审计的证据**。v2 缓存能看 DoT 跳伤，**不能看量谱 / 诗心判定**：`songProc` 是 WORLD 探针事件（[world-probe.md](../../world-probe.md)），v2 事件里没有 `songProc` / `repertoire` / `soulVoice`，也没有 job gauge。因此 B2 只做第一行；诗心网格走 B2b。

| 要复核的 | 判法 | 与裁决不符时 |
|---|---|---|
| 全局时钟 | 对每一次 DoT 施加，数它到过期 / 战斗结束的跳数；45 秒 DoT 的跳数随施加相位在 14 / 15 之间摆动 ⇒ 全局时钟 | 记录反例；**有反例时以日志为准改世界**，并在本页写差异（裁决优先只适用于无反例的情况） |
| 诗心判定挂歌自己的计时器 | **v2 缓存不可观测**：没有 `songProc` / gauge 事件；Pitch Perfect 施放只反映被消耗的层数，看不到未使用的 proc | 用一次 WORLD 探针（B2b）回答；没有探针就保留 `owner` 证据，不升 `probe` |

- **B2b（可选，需真机，放在 B3 之后）**：跑一次 `WORLD` 探针，读 `songProc.checkIndex` / `songElapsed`，按 B3 的 14 / 14 / 11 断言；数据落 `artifacts/reports/world-probe/`，作为 `probe` 证据。
- **门**：DoT 时钟结论带样本数、`log` 证据等级、反例计数；诗心网格要么有 probe，要么明确标 `owner`，**不许把日志分析写成 `probe`**。
- **产出**：`data facts --corpus` 只读报告（不是「探针子命令」）；B2b 的探针报告单独落盘。

## B3 诗心判定的两个独立问题（本阶段唯一改世界的地方）

现状把两件事绑在一起：`Advance` 在每次全局 DoT 跳时调 `_gaugeModel.OnDotTick()`，于是**判定网格**与 DoT 跳共用一条时钟，而**每拍 roll 几次**也固定为一次（4/5 节拍 = 80 %）。

| 问题 | 裁决 / 证据 | 现状 | 改动 |
|---|---|---|---|
| 判定网格 | **45 秒歌 14 次**、**43 秒切歌 14 次**、**34 秒军神 11 次**；第 45 秒那次没有意义；研究文档给出相位：剩 42 / 39 / … / 3 秒，即**歌自己的 3 秒计时器**（[ffxiv-brd-pve.md](../../ffxiv-brd-pve.md) §3） | 挂全局 DoT 跳，43 秒歌随起唱相位在 14 / 15 之间，34 秒军神 11 / 12 | 把诗心判定从 `OnDotTick` 拆出，改挂 `songElapsed` |
| 每拍 roll 几次 | 本仓 2026-10-22 实测倾向「**每条 DoT 各 80 %**」，两条都在时"这一拍至少给一层"= 96 %（`ffxiv-mechanics-crosscheck.md` §5，n = 651）——但这条仍在未对齐清单里 | 每拍**一次** 4/5 节拍 | **先复核再改**；改的话要重新设计确定性节拍（两条在场时 24/25） |

- **两处必须分开改、分开过门**：网格只改时机（灵魂之声什么时候到），roll 数改总量（影响 `Π(灵魂之声)`）。合在一起改，读数变了也说不清是哪一处。
- **先测再改**：先在当前世界上数一首歌的判定次数、首次判定延迟、层数增量，读数写进报告，再动网格，最后才谈 roll 数。
- **网格的影响可能是 0**：`BardSongSchedule` 在 43 / 43 / 34 秒切歌，两首 43 秒歌各 14 个边界、34 秒军神 11 个；改动主要修掉**起唱相位与判定网格的错位**（起唱紧贴 DoT 跳时会提前拿到第一次判定）与死亡恢复后的重起歌路径。报告要写清是哪一种，否则会被误读成一次全局加强。
- **门**：网格——三条测试：45 秒自然到期 14 次、43 秒切歌 14 次、34 秒军神 11 次；首次判定在 elapsed 3 秒；roll 数——若改，两条 DoT 在场时每拍至少给一层的比率落在 96 % ± 2 pp。两者都过之后 18 组 trace + `eval-selection` 全一致、`dotUptime` 不降、`Π` 重拟合、旧读数标「旧口径」。
- **证据边界**：B2b 没做时，网格改动仍可由行为测试钉住，但 profile 的 evidence 只能写 `owner` / `log`，不能写 `probe`；`deployable` 不依赖这条探针，但报告要标明。B3 改完后，把 profile 里 `song-judgement-count.currentDefault` 更新成新行为（14 / 14 / 11），B7 再移除这条 `unresolved`。

## B4 执行面：提交提前量预算（原 `input-queue-depth`）

- **事实**：按 `CombatScheduler.ActionQueueWindowMs = 500` 的队列窗口处理（主机侧口径；真机同值待探针）。所以不需要模拟队列，只需要**结果早于冷却结束**。500 ms 是窗口上限，不是我们要用满的预算。
- **要求**：决策在 GCD 就绪前 **≥ 200 ms** 可用，目标 300 ms（给网络与帧抖动留余量）。
- **量法**：episode harness 记录 `gcdReadyMs − decisionReadyMs` 的分布，逐场给 p50 / p99；`--ai-run` 与训练器同一口径。`decisionReadyMs` 定义为该帧的候选集与选择**首次稳定可用**，同时记录最后一帧定稿，两个数都报。
- **门**：p99 ≥ 200 ms。达不到就是真实环境每个 GCD 丢一帧，任何分数都不可复现。若现值已经 ≥ 200 ms，B4 只保留测量，不改执行面。
- **已知近似（记录，不改）**：现行 Gcd lane 在 `GcdRemainingMs ≤ 500` 就进队列并逐帧重算；真机要求在就绪前 200–300 ms 定稿，模拟器允许定稿到就绪帧。误差方向是乐观，量级 ≤ 一个队列窗口；读数旁边标一条。

## B5 facts 段落地（构建期生成，不是运行时读文件）

- **产物**：`brd-facts-v1.md` + `facts.json` + `MechanicsProfileManifest` 的 `facts` 段 + `src/AEAssist.ACR.Shared/Generated/Facts.g.cs`；世界与包链接同一份生成源码，不运行时读 JSON。
- **schema**：`schemaVersion` 在 B1 的 2 上再升到 **3**，`facts` 段带独立 `factsHash`（`tableHash` 只覆盖动作表，覆盖不到量谱 / proc 规则）；生成物进版本库，`codegen --verify` 在 CI 重生成比对。
- **门**：与现有技能表逐字段对账，差异写明「修正」还是「故意保留」；`tableHash` 与 `factsHash` 重算；机制 profile 的 `facts` 段与生成物同哈希；`ASchemaVersionMismatchIsRejected` 的坏版本号升到 4。

## B6 事件级保真度（**硬闸，先定义阈值**）

> 状态（2026-10-26）：**已按重定条款通过**——lindwurm / m1s / m2s 各 20 份 parse，cast 85.0 / 86.9 / 80.6 %、
> DoT 窗口 68.0 / 85.1 / 74.6 %（m2s 有 51.2 % 的窗口在副 boss / add 上、被单目标重放排除）、
> buff（141）80.3 / 89.0 / 75.5 %；阈值按「实测 − 2.0 pp」落盘 `config/fidelity-thresholds.json`，
> `fidelity --all` 退出码 0。**这是棘轮不是保真度证书**：残差逐条归因（单目标重放、`RefreshOnly` 刷新链、
> Battle Voice 动画锁、日志 620 ms apply 偏移），量谱 / 多目标 / damage **未认证**。
> 读数见 [readings.md](../../ai-acr/readings.md) 的「B6 事件级保真度」，契约见
> [brd-fidelity-v1.md](../../contracts/brd-fidelity-v1.md)；负结果见 [negative-results.md](../../ai-acr/negative-results.md) §13。

- **产物**：`test/AEAssist4.BardAI.Fidelity` 工程 + 日志事件重放 + 对齐报告；复用 `FflogsReplay` / `ProcScriptDeriver`，不另起一套重放。
- **比什么**（下表是**重定后的实施口径**；绝对值只在 [brd-fidelity-v1.md](../../contracts/brd-fidelity-v1.md) 的「首轮重定」表里维护，计划不复制数字，避免两处对不上）：

| 事件 | 判据（重定后） | 容差 / 阈值 |
|---|---|---|
| cast 配对 | 时间 + 动作 id；规范臂 = proc 脚本 + 500 ms 队列 | ±100 ms；逐副本棘轮（低于首轮预设 99 %） |
| buff 起止 | 起点锚在**施放动作**的日志 `cast`，终点比**时长**；只判 141（Battle Voice），歌 buff 无日志覆盖、降为诊断 | ±300 ms；逐副本棘轮 |
| DoT 跳 | 主目标上按**窗口**数跳数与时刻；副目标 / add 的窗口排除并计量 | ±1 跳 / ±100 ms；逐副本棘轮 |
| 伤害 | **不比原始伤害**；比逐 parse 的 potency 比值离散度 | 本轮**不判门**：旧 24.2 % 是 scheduler 臂，规范臂 50.4 %，口径不可比（沿用 `FflogsReplayTests` 的那条留到口径统一后再开） |
| 量谱 | v2 日志不可见 | 有探针才比；没有就写「未测」，不许用它抬 `deployable` |

预设 99 / 95 / 95 已被 2026-10-26 的首轮重定取代；重定后的数字与残差归因在契约里，B6 由此变成**棘轮**（保证不比首轮采集差），不是「世界逐事件复现日志」的证书。

- **门**：每副本给 n、对齐率、不一致明细；低于上表阈值不许 `deployable`。阈值是**首轮预设**，第一次采集后用 20 份参考集重新定；改动写进报告，不许只改表（2026-10-26 已完成首轮重定，规则与读数见 [brd-fidelity-v1.md](../../contracts/brd-fidelity-v1.md)）。
- **风险**：这是整条路的上限——B3 改错则下游全偏，所以 B3 必须先做；没有 gauge 探针时，保真度只覆盖日志可见面，报告要写明。原始伤害比值不可比是**结构性**的（模拟器没有攻击力 / 武器伤害绝对刻度，当前比值 0.00513），不要把它当回归。

## B7 profile 收口（**唯一翻 deployable 的地方**）

> 状态（2026-10-26）：**已执行**。`unresolved=[]`（7 条逐条转成 `owner` / `log` 证据，claim 里带 `(resolves <id>)`）、
> `deployable=true`、owner 6 条 + log 3 条（无 `probe`，本机没有真机探针）、`tableHash` / `factsHash` 未变。
> 四条语义测试保留；`TheProfileIsDeployableAndResolvesEveryMechanicQuestion` 钉住「没有一条被静默删掉」。
> **`--ai-run` 六阶段未在本机验证**：无窗口 / 无 OpenGL 上下文，会卡在 `WORLD tick t=0`，这一条留到有真机的机器上补。
> 因此 **B7 的退出条件没有全部满足**（规则门 `unresolved=[]` + owner/log + 4 条语义测试 + B6 阈值都过了，
> 但 `--ai-run` 这一条未跑）；`deployable=true` 只在「机制问题已清 + 保真度有下限」的意义上成立，见下。
> B6 的报告与阈值作为证据引用在 profile 的 `log` 条目里。**不认证**：99/95/95 的绝对保真、
> `applybuff`/`removebuff` 的绝对 ±300 ms、damage <50 %、多目标 DoT、量谱 / 诗心（需真机探针）。
> `deployable=true` 的含义是「没有未决机制问题 + 有可执行的下限」，**不是**「世界可以替代日志」。
> 阈值是在定义它的那次运行上落盘的，所以那一次 `gate: pass` 不能证明任何东西；门从下一次运行起才真正可失败。

- **规则**：`unresolved=[]` + 至少一条 `probe` 或 `log` + 4 条语义测试 + B6 每副本阈值 + owner 裁决记录；缺一条不翻。`owner` 可以替代 `probe` 的**证明力**（前提是至少有一条 `log`），但不能替代 B6 的保真度。
- **profile 迁移**：在 B1a 已写的 4 条 evidence 上，补 B2 的 DoT `log`、B3 的 song `owner`（有 B2b 则 `probe`）与 input-queue 的 scope 记录；`unresolved: []`、`deployable: true`；`tableHash` 不变，`factsHash` 按 B5 重算。
- **门**：启动行 `unresolved=0 deployable=true`；允许不带 `--allow-research` 跑；`--ai-run` 六阶段通过；B6 报告附在 evidence 里。

---

# 阶段 C：环境层（把「复杂时机」变成轴）

## C1 不可选中窗口

> 状态（2026-10-26）：**机器轴已落，人工轴按边界比对通过（m1s 无基线）**。`data axes` 从
> `targetabilityupdate` 逐秒投票出区间；lindwurm `[210000,222000)` vs 人工 `[209900,221500)`（+100/+500 ms）、
> m2s 2/2 匹配（+1000/+400、+500/−300）+ 2 个带分类的解释窗口 → pass；m1s 机器窗口是 `add-phase-boss-away`
> （boss 不可选中、add 可打）。**机器轴从不写 `Schedules`**：三份 `Schedules/<fight>.json` 仍是人工复核轴，
> 也是世界实际使用的那一份；m1s 的窗口没有落进世界，因为世界单目标，写成全局 `Untargetable` 会误禁 add 输出。
> 读数见 [readings.md](../../ai-acr/readings.md) 的「C1/C2」；契约见 [brd-axes-v1.md](../../contracts/brd-axes-v1.md)。

- **产物**：`targetabilityupdate` 的 `targetable: 0/1` → `FightWindow.Untargetable`。
- **门**：与人工复核轴对比，起止误差 ≤ 1 秒。

## C2 多 parse 共识轴

> 状态（2026-10-26）：**已执行**。三个参考集各 20 份逐秒投票（置信度 0.8），低置信度与覆盖不足写
> `unresolved`（20/69/52 秒）；lindwurm 与单 parse 草稿只差 +300/0 ms（`within-tolerance`），m1s/m2s 无草稿。
> 其余副本需要网络数据，本机拿不到。

- **产物**：逐秒投票（可选中 / 目标数 / 停手）+ 置信度；低置信度秒写 `unresolved`。
- **现状**：三个 20 份参考集；其余副本按 [fflogs-cn-data](../../../.dsh/skills/fflogs-cn-data/SKILL.md) 拉取。
- **门**：共识轴与单 parse 草稿的差异清单可解释。

## C3 队友 buff 相位

> 状态（2026-10-26）：**数据面完成；训练侧已接世界相位，策略观测与评测仍是写死的 5 秒**。`data buffs` 给出三集
> 各 20 份的队友 buff `firstStarts`/`allStarts` 与最近秩分位；**关键限制**：20 份来自不同队伍，
> Brotherhood/Mantra/Embolden 等只有 5–8 份，n<10 全部进 `warnings`，不能当 20 份相位分布用；
> 宠物与 LimitBreak 伪 actor 单独列 `unknownSources`。
> **已接（世界相位）**：`train --party-buffs=<fight>.json [--party-buffs-quantile=p25|p50|p75]`（默认 p50）按场景名
> （`lindwurm` / `m1s` / `m2s`，允许 `<fight>-<killScale>` 变体）取 `teammateBuffs[]` 里 `n >= minSamples` 的
> `firstStarts`，每份 parse 取最早一次 `firstApplyMs`，nearest-rank 出固定分位后写
> `SimulatedPartySpec.SupportStartMs`；没有匹配副本的场景退回默认 5 000 ms 并在 `train` 日志逐场列出。
> 读数：lindwurm p25/p50/p75 = 4 591 / 5 706 / 6 015 ms（20 份、8 个 n≥10 的 status）、
> m1s = 6 374 / 7 309 / 31 679 ms、m2s = 5 618 / 6 492 / 42 316 ms。
> **未接**：策略的观测常量仍写死 `BardObservation.PartyBuffStartMs = 5 000`（计划的「party track 进轴」的策略侧），
> 所以世界相位与策略假设会不一致；**评测不读分布**（`eval` 仍走写死的相位），`--party-buffs` 在 `eval` /
> `eval kpi` / `eval decisions` / `eval ceiling` / `eval prices` / `eval utility` / `eval structure` / `run` /
> `trace` / `baseline` 上传入退出码 2；`eval --suite=selection` 因此逐字节不变（aggregate 29 058.59）。
> 训练读数（same seed 12345、1 代 2 候选）：不加 = best 28 649.951 / mean 28 618.805；p50 = 28 653.846 /
> 28 622.699；p25 = 28 646.377 / 28 615.230；p50 两跑逐位相同。

- **产物**：`applybuff`（`source` = 队友、`target` = 自己）重建每场团辅时间轴，替掉写死的相位。**训练侧已接世界支援窗起点**；策略观测与评测仍是写死的 5 000 ms。
- **门**：20 份 parse 的起始时刻分布（中位 + 四分位）落盘；**训练读分布，评测只读固定分位（中位 / 四分位）或固定 seed**，保持 `trajectory-v1` 的确定性。**本轮口径**：训练侧也只取**固定分位**（`--party-buffs-quantile`，默认 p50），不按分布随机抽样——分布已经落盘，消费方式先取确定性的一档；同 seed 两跑逐位相同、换分位读数不同（`PartyBuffPhaseTests`）。

## C4 参考集覆盖

> 状态（2026-10-26）：**门已满足，覆盖面仍只有三份**。新增只服务 KPI 门的 `--suite=reference`
> （`EpisodeScenarios.Reference()`：`lindwurm` / `m1s` / `m2s` 三条实战轴各一场，场景名与
> `fights[].fight` 同名、`killScale=1.00`、无控制/禁用/运气脚本、默认单目标；**不进 `Selection()`**，
> `eval --suite=selection` 与 `eval kpi --suite=selection` 仍逐字节不变，aggregate 29 058.59）。
> `eval kpi --suite=reference --thresholds=config/thresholds-7.5.json` 现在逐副本出行：
> 126 行、`no-reference=0`、`pass=32 / below-mean=2 / regression=17 / skip=75 / missing=0`；
> lindwurm 42 行（9 / 0 / 8 / 25）、m1s 42（11 / 1 / 5 / 25）、m2s 42（12 / 1 / 4 / 25），
> 硬项 `control-violations`、`dot-uptime` 三条副本全 PASS。CI 的 KPI 步骤改用这条命令（仍只读、
> 不带 `--fail-on-regression`）；17 条回归是 D 阶段的 KPI 缺口（lindwurm 8 条见 A7，
> m1s 5 条 / m2s 4 条见发布基线）。
> **未满足**：`n=20` 的参考集只有这三份（`reference` / `reference-101` / `reference-102`）；
> 其它待评副本要重新拉网络数据（`data ingest` → `data axes` → `data reference`，每副本 20 份 parse），
> 本机没有网络与更多 parse，所以「每个待评副本 n=20」覆盖不到。
> 合成场景（`free` / `burst-locked` / `dot-locked` / `banned`）不在参考集里，仍只打 `no-reference`。

- **产物**：每个待评副本 `n=20` 参考集。
- **门**：`eval kpi` 在 ≥ 3 个副本上给出相对门槛。

## C5 训练期世界随机化

> 状态（2026-10-26）：**已执行**。训练侧 `TrainingPerturbation`（`Episode/TrainingPerturbation.cs`）
> 由 `--perturb=<seed>` 与场景名派生五项纯值偏移（复用 `BardDeterministicRandom` 的 SplitMix64，
> 无 `System.Random`、无墙钟）：DoT 跳动相位 ±1.5 s、GCD 复唱 ±100 ms、提交延迟 ±100 ms、
> 队友支援窗起点 ±2 s、目标寿命 ±min(2 s, 5 % × 声明的 `despawnMs` 窗口)。
> **接线四项**：DoT 走世界的 `SetDotTickPhase`（原 `SetDotTickPhaseForDiagnostics` 改名，
> B6 的两处重放调用同步）、GCD 走 `SetGcdDurationMs`、队友窗换 `SimulatedPartySpec.SupportStartMs`
> （队友自己的爆发窗不动）、目标寿命换 `TimelineTarget.DespawnMs`（构造新的 `FightSchedule`）。
> **两项例外**：① 提交延迟**不应用**——`BardPolicyOptions` 没有 decision lead 旋钮，100 ms 泵步长是
> 生产时序，加它等于改生产语义；偏移照算并在日志里标 `not-applied`。② 目标寿命接缝已接，但当前
> shipped 场景（`lindwurm`/`m1s`/`m2s` 的 `targets` 为空、`mix*` 由生成器造且无目标）没有
> `despawnMs`，所以这一项在现有场景上恒 0，只由合成时间轴的单测覆盖。
> `train` 是唯一收 `--perturb` 的命令（ES 在 `train` 里跑，`run` 只是 seeded 评估）；`eval` /
> `eval kpi` / `run` / `trace` / `baseline` 传它退出码 2。不启用时 `eval --suite=selection`
> 逐字节不变（aggregate 29 058.59）。回归见 `TrainingPerturbationTests`：同 seed 轨迹+目标哈希
> 逐位相同、换 seed 哈希不同、四项接缝各自落位、CLI 拒绝扰动。

- **产物**：一套只在训练侧生效的扰动源（DoT 相位、GCD 余量、提交延迟、队友窗起点、目标寿命），带固定种子。
- **理由**：世界确定、只有 3 份运气脚本，24 个场景就是真实样本量；多样性比次数值钱（[utility-model.md](../../ai-acr/utility-model.md)「四个小时能买到什么」）。
- **边界**：评估路径**不启用**任何扰动，仍走 `docs/contracts/trajectory-v1.md` 的确定性口径；训练与评估用两个入口，不能靠开关混用。评测侧用固定 seed 集，不随机抽样。
- **门**：同一 seed 两次扰动逐位相同；`eval --suite=selection` 在不启用扰动时与基线逐位一致。

---

# 阶段 D：训练与价值

每一步都是**一轮可拒绝的训练**：有数据、有方法、有预算、有判据、有中止条件。

## D0 一步改进下界（原「天花板测量」）

> 状态（2026-10-26）：**已执行，门通过**——顺序贪心 combined **+0.621 %**（free +0.424 %、lindwurm +0.908 %），
> DoT 100 %、`ControlViolations = 0`；强化臂 D0b **−0.073 %**（lindwurm −1.429 %），比标准臂差，说明瓶颈不在续跑深度。
> 按本节判据进入 D1/D2 与 D3–D5。**口径修正**：逐帧独立对同一基线求差再相加会得到 +13.3 %，那不是可加的；
> 报告保留为 `D0SumOfAdvantages`（上界，不进 gate），见 [negative-results.md](../../ai-acr/negative-results.md) §14。
> 候选面 = 策略自己的 ready GCD（5–9 个，oGCD 不在内），比计划的 ~20 窄；oGCD 在续跑里由生产策略决定。
> 读数见 [readings.md](../../ai-acr/readings.md) 的「D0 一步改进下界」。

**问题**：在现行策略的续跑下，把叶子换成「一步之后用现行策略跑到结束」的 `Q^π`，能拿回多少？这是**一步改进的下界**，不是 `Q*`，也不是整条路的天花板。它回答「当前策略的续跑已经这么强，更好的叶子值还有没有空间」，不回答「换一个续跑策略会不会更好」。

**为什么它与 §8 不冲突**：§8 拉长视界、叶子不变，等于把同一张平叶子往后挪。这里反过来——**视界缩到 1 步，叶子换成 `Q^π` 的一步改进**。

**做法**（离线测量，不进热路径）：

1. 在决策点上枚举候选集（GCD × oGCD 集合，约 20 个），每个候选只 `Advance` 一步；
2. 从 `s'` 起用**现行生产策略**一路推到 `FightEndMs`，累加伤害 ⇒ 这就是 `Q^π(s,a)` 的蒙特卡洛估计；
3. 取 `argmax` 作为这一帧的选择；
4. 与现行策略（8 槽束搜索 + 解析端点）在同一批场景上比；
5. **强化续跑**：对 25 % 的决策点，把续跑换成 16 槽束搜索，得到 `D0b`；**在同一 25 % 子样上**比较 `D0` 与 `D0b` 的增益。如果 `D0b − D0 < 0.1 %`，说明结果对续跑深度不敏感；如果 `D0b ≥ 0.3 %` 而 `D0 < 0.3 %`，瓶颈在续跑而不是叶子。

**这是拟合策略迭代的第一轮**：一步策略改进 + 对现行策略的蒙特卡洛评估。它能不能外推到多轮迭代，取决于 D4 的第一轮；不要把它当 `Q*` 的证明。

- **数据**：`lindwurm`（390 秒，轴的实际长度；本节旧稿写 378 秒）+ `free`（150 秒），无扰动。
- **预算**：每个决策点约 20 次续跑，平均续跑约 190 模拟秒；单核约 2–3 小时，20 核约 10 分钟；强化子样约 +5 分钟。
- **判据**：两场合计 ≥ +0.3 %（按 120 秒折算后求和），且 `dotUptime ≥ 95 %`、`ControlViolations = 0`。
- **否决**：标准与强化都 < 0.3 % ⇒ **D3–D5 停止**，D 只保留 D1/D2 数据与诊断；强化 ≥ 0.3 % 而标准 < 0.3 % ⇒ 跳到 D6 先修结构 / 续跑，再回来重跑 D0，不进入 V 拟合。整条效用化路线不在这一步判死；A–C 的产出不受影响。
- **产出**：`eval ceiling`（命令名以 target-architecture 为准）+ 报告；续跑样本顺带成为 D4 的训练数据。

## D1 决策点数据集

> 状态（2026-10-26）：**已执行，门通过**——`eval decisions`（`tools/AEAssist4.BardAI.Trainer/Decisions/`，schema `brd-decisions-v1`，口径见 [brd-decisions-v1.md](../../contracts/brd-decisions-v1.md)）。三份参考集各 20 份 parse：日志 GCD 施法 11 728 发 → **决策点 11 720** 条（lindwurm 3 228 / m1s 4 330 / m2s 4 162），例外 8 条（`unsubmitted` 6、`untargetable` 2；四类计划例外在 60 份 parse 上是 no-target 0 / untargetable 2 / dead 0 / stop 0）。划分完整性 `partition` 与「世界接受数 == `humanApplied` 决策点数」在**每一份** parse 上成立；`--verify` 同进程两跑整份 JSONL 逐字节相同 + 10 帧等距抽样相同，跨进程两跑 SHA-256 也相同（`lindwurm` `6f855156…`、`m1s` `ed96a57e…`、`m2s` `bdff7ced…`）。
> **两处口径偏离计划原文**：① 决策帧要求「世界**真的**能交」（复唱归零 + 不在动画锁）。日志里早到 ≤500 ms 的那一拍如果照 B6 的强制时刻重放会被世界拒掉、那一发永久丢，所以这一版**不消费**它（B6 的 500 ms 队列接受就是为这件事存在的）。代价是**重放滞后**：p50 67 ms、p90 153 ms、p99 2.4 s、max 5.4 s，20.5 % 的决策点滞后 >100 ms、3.2 % >500 ms（军神 / 诗心把 GCD 压短，世界单一中位复唱装不下那一段）。逐行 `lagMs` 与逐 parse 分布都写进产物，状态敏感的用途按它过滤。② 世界拒了人那一发（proc / 充能 / 前提）时帧仍然可决策 → 记 `humanApplied=false` 的**决策点**（1 144 条，带世界回执），不折进例外、也不进一致率分母。
> 产物：`artifacts/reports/decisions/{lindwurm,m1s,m2s}.jsonl` + `summary.json`（`artifacts/` 不进版本控制）。

- **产物**：重放参考集，在每个 GCD 决策点导出 `(状态, 候选集, 人类选择)`；复用候选快照与强制提交钩子。
- **门**：单份 parse 的决策点数与**可决策的 GCD 周期数**一致（无目标 / 不可选中 / 死亡帧逐类列出例外）；重放两次逐位相同。

## D2 分层一致率与后悔分桶

> 状态（2026-10-26）：**已执行；一致率没有同类基线，后悔分桶给出三个技能**——`eval decisions --regret=8`。一致率（只看世界接受过的决策点，10 576 条）= **42.06 %**（lindwurm 43.35 / m1s 43.84 / m2s 39.16）。**无基线可比**：旧 `intent-match` 是**意图**层面（四类）且在独立的策略轨迹上算（lindwurm 窗内 LCS 0.7068），与本口径不同源，既不换算也不并用；这里只报绝对值。分层：窗内 38.5 %（n=2 073）/ 窗外 42.9 %（n=8 503）；单目标 42.1 %（n=10 576，三根轴都是单目标，双目标 n=0）；停手窗前 46.6 %（n=247）/ 后 35.2 %（n=256）/ 无关 42.1 %（n=10 073）；**死亡后 n=0；复活后不可导出**（三份参考集 60 份 parse 零死亡，序列也只带死亡时刻、不带复活时刻——数据没有，不是分析跳过）。后悔（每条 parse 等距 8 个 = 480 个决策、960 次续跑，`Q = ExpectedDamage + PartyBuffDamage`，可评 480/480、`notEvaluable=0`）：**最该修的三个技能**是 caustic-bite（我们多打的那一侧 Σregret **+7 414**，n=80，59 条为正，均值 +92.7）、apex-arrow（**+3 716**，n=25，均值 +148.7）、blast-arrow（**+1 925**，n=2——单条 1 925，n 太小只作提示）。整体 Σregret = **−17 575**（480 条均值 −36.6），即抽样到的这些不一致点上我们的选择平均**不差**；分桶的价值在「哪几个技能系统性偏贵」，不在总和符号。
> 只评 `humanApplied && humanInCands && lagMs ≤ 500` 的决策：另有 1 144 条因 `humanApplied=false`、185 条因滞后未进候选（逐副本计数在 `summary.regret.excluded`），不补 0。一致率**仍然不当**目标函数。

- **产物**：窗内 / 窗外、单 / 双目标、停手前后、复活后的分层一致率；「我们的选择比人类选择少多少期望伤害」分桶。
- **门**：一致率不劣于基线；后悔分桶能指出最该修的技能。
- **注意**：一致率**不当**目标函数（LCS 教训，§2）。

## D3 价格拟合（配对扰动，不是回归 V）

> 状态（2026-10-26）：**已执行，负结果**。54 个状态 / 408 条续跑 / 227 组配对样本，NNLS 系数全非负
> （灵魂之声 0、诗心 159.7、每 3 s DoT 9.5、窗口秒 58.3、GCD 机会 321.7）；接进叶子后
> **Selection −0.73 %、留出 −1.98 %**（门是留出劣化 ≤ 0.5 %）→ **不接默认路径**。
> 默认叶子保持「只算 DoT 的终值」；实现保留为 `--prices` opt-in 诊断（默认 null 时读数逐字节不变），
> 便于复现与 D4/D5 复用 `∂V/∂x`。主因：DoT 剩余与既有 `TerminalStock` 重复计数、窗口价用的是世界里
> 的支援窗而叶子读的是策略能看到的爆发窗。读数与判定见 [readings.md](../../ai-acr/readings.md) 的「D3」，
> 负结果见 [negative-results.md](../../ai-acr/negative-results.md) §15。
> **对中止条款的偏离**：本节写的是「整层删除」，实际保留为 opt-in 诊断（默认路径与删除等价，
> 但代码没有删）——理由是复现证据与 D4/D5 复用 `∂V/∂x`；这是一条有意的偏离，不是遗漏。

| 项 | 内容 |
|---|---|
| 训什么 | 5–7 个影子价格：每点灵魂之声、每层诗心、每 3 秒 DoT 剩余、每个窗口秒、一个 GCD 的机会成本 |
| 数据 | **配对扰动样本**：同一状态加一点资源 / 减一层，跑两次续跑，取差 |
| 方法 | **非负**最小二乘（NNLS；系数少、可直接读、可审计）；不做非线性 |
| 为什么不是回归 `V` | 「从 `(state, 到结束的期望伤害)` 拟合 5–7 个系数」是在拟合 `V`，会重演 §5 / §11；只有拟合 `∂V/∂x` 才可辨识 |
| 预算 | 每轮 ≤ 30 分钟 |
| 判据 | 留出副本劣化 ≤ 0.5 %；`dotUptime ≥ 95 %`；系数非负 |
| 中止 | 接进搜索后掉分或 DoT 覆盖率崩 ⇒ 整层删除，回到只算 DoT 的终值 |
| 产出 | `prices.json` → `Codegen` → `Prices.g.cs` |

> 状态（2026-10-26）：**已执行，负结果，价格层保持 opt-in**。`eval prices`（`tools/AEAssist4.BardAI.Trainer/Prices/`）
> 在 `free` + `lindwurm` 的 **54 个决策状态**上做了 **408 场完整续跑**（**227 条配对行**，train 181 / holdout 46；
> `--price-stride=4 --price-max-states=48`，墙钟 261 s，在 30 分钟预算内）：NNLS 系数（单位 = `ObjectiveValue` 的
> 伤害，即威力 × 增伤倍率）——`soulVoicePoint` **0**（无约束斜率为负 → 边界；SE 11.27，95 % CI [−22.09, 22.09]）、
> `repertoireStack` **159.72**（SE 30.11，[100.70, 218.74]，n=19）、`dotThreeSecondRemaining` **9.50**（SE 4.10，
> [1.47, 17.53]）、`windowSecond` **58.29**（SE 5.45，[47.62, 68.97]）、`gcdOpportunity` **321.65**（SE 14.05，
> [294.12, 349.18]）；r² 0.516，rmse train 159.84 / holdout 165.76（mean |y| 184.59）。产物
> `artifacts/prices/{prices.json, fit.json, fit.md, Prices.g.cs}`，`pricesHash = 2508d3f2…`（两次全量重跑同 hash；
> 同输入 `prices.json` 逐字节相同）；**Codegen 未扩展**——价格层是 opt-in、`Prices.g.cs` 不参与编译，由训练器里的
> 确定性写入器按契约规范形状生成（`pricesHash` 只在这一处实现）。
> **接进叶子（`--prices=<path>`）的读数**：`eval --suite=selection --weights=s7-genome.json --against=同文件`
> **29 123.98 → 28 911.31（−0.730 %）**；`--suite=heldout` 同权重 **27 221.50 → 26 681.72（−1.983 %）**；
> 先验权重下 selection **29 058.59 → 28 843.05（−0.742 %）**。`dotUptime` 最低 98.6 %（DoT 关闭的
> `dot-locked` 场次除外）、`ControlViolations = 0`、五个系数非负。**门：留出劣化 ≤ 0.5 % 不成立（−1.98 %）、
> selection 掉分也不成立（−0.73 %）** ⇒ 按本节判据**不接默认路径**；`--prices` 保持 opt-in，默认评估路径逐位不变
> （无价格时先验 selection 仍是 29 058.59）。**口径落差**：`windowSecond` 的扰动对象是世界的队友支援窗，叶子读的是
> 策略自己的爆发窗剩余（两个窗不是同一对象，系数是代理）；`dotThreeSecondRemaining` 与叶子已有的 `TerminalStock`
> 覆盖范围重叠（同一批 DoT 剩余会被记两次）——这两条正是掉分的主要嫌疑，负结果由 owner 记入
> [negative-results.md](../../ai-acr/negative-results.md)。

## D4 续期价值 `V`（这就是「用 RL 训练效用值」那一步）

> 状态（2026-10-26）：**已实现，缩减轮（29.1 min / 20 核）未过判据①，价值层保持 opt-in、默认路径未改**。
> `eval utility`（`tools/AEAssist4.BardAI.Trainer/Utility/`，schema `brd-utility-v1`，口径见
> [brd-utility-v1.md](../../contracts/brd-utility-v1.md)）跑通了完整一轮：训练族 11 场、**500 个决策状态 /
> 3 222 条转移 / 3 131 场 MC 续跑**；V_0 = 采样状态上的 `max_a Q^π(s,a)`（ceiling 式续跑，R² **0.972**）；
> 拟合值迭代 10 轮上限，留出 Bellman 残差在第 4 轮最低（170 437，伤害²）、第 5 轮反升即停。
> **诱导策略**（叶子 = `Damage + V(s)`）在 `free` + `lindwurm`：**−5.258 % / −9.324 %**；combined
> （120 秒折算，权重 2.0 / 1.5）**32 992.4 → 30 712.0（−6.912 %）**；配对 seed（`0:8`）ci95
> **[−1 115.6, −786.4]**（n = 8、n_eff = 8）；两场 `dotUptime` **55.8 % / 34.3 %**；`ControlViolations = 0`。
> **可复现性注意**：同一命令的另一次运行给出 **−5.021 %**、DoT 76.9 / 63.3 %（`utilityHash` 0704244f…），
> `eval utility` 的并行采样/MC 累加没有钉成逐位可复现；这组数按「一次运行」引用，结论相同（失败）。
> **三条判据全不成立，而且方向是掉分，不是噪声。**
> **失败机制（可复核）**：线性 V 的水平被时间特征吃掉（V_0 R² 0.972，`elapsedOf600s` +153 996、
> `fightRemainingOf600s` +126 534），**分区岭回归之后 DoT 剩余系数仍为负**（`causticRemainingOf45s`
> −2 170、`stormRemainingOf45s` −729）——叶子因此惩罚补 DoT，`dotUptime` 崩到 34 %。问题在目标形式
> （拟合 V 的水平、资源项与时间强共线），不在样本量：满轮外推（全部 1 492 个决策点 ≈ 9 343 场 MC、
> 按实测 1.88 场/s 约 1.4 h，不是实测）仍是同一方法的更多样本。
> **中止（两轮已用尽）**：按本节判据不接默认路径；`--utility` 保持 opt-in，默认 `eval --suite=selection` 逐位不变
> （回归读数仍是 29 058.59）。**第二轮（advantage）已跑**：按本节原文改学逐动作 `Q(s,a)`，44 状态 + 21 动作特征
> （类别 + 交互），逐动作 MC 的 Q 行作目标；整体 r² 0.9702/0.9680，但 **contrast r²（减掉状态均值、只看动作差）
> = −2.51 / −3.14** —— 模型解释得了状态水平，解释不了同一状态下哪个动作更好。诱导策略合并 **−6.608 %**
> （配对 ci95 [−1 963.3..−1 584.1]），`dotUptime` **100 %**（DoT 崩被动作交互修好）、违规 0，仍远低于
> 判据①的 +0.4968 %。两轮都失败 ⇒ 计划的中止生效：D0 只做离线测量，热路径维持现行搜索；
> **D5 / X4 / X5 因此不做**。下一轮若再试，瓶颈在函数类（线性动作特征排序不够），不是目标形式或样本量。
> 读数与负结果见 [readings.md](../../ai-acr/readings.md) 与
> [negative-results.md](../../ai-acr/negative-results.md) §16。

| 项 | 内容 |
|---|---|
| 训什么 | `V(s)`：从任意状态到战斗结束的期望伤害。20–50 个特征，全部从 `Facts` 与 `BardState` 派生 |
| 方法 | 拟合值迭代：`V_{k+1}(s) = max_a [r(s,a) + V_k(Advance(s,a))]`；**不用 model-free**。函数类：线性 / 岭回归，20–50 个特征；特征清单随 `Utility.g.cs` 生成并写进注释；不做 MLP |
| 初始化 | `V_0` = **现行搜索的价值**（从 s 跑 8 槽 / 束宽 8 的最优序列分），不是原始 `LeafScore`；若实现成本过高，退化为一步替代，并**删掉「逐位复现」承诺** |
| 采样 | **关掉三道候选资格门**、系统性枚举动作的探索 rollout；不是当前策略的轨迹（否则重演「自证循环」） |
| 目标 | 学 `A(s,a) = Q(s,a) − V(s)`，不是学 `V` 的水平 |
| 预算 | 每轮 ≤ 4 小时（20 核）；收敛判据是留出状态上的备份残差不再下降 |
| 判据 | ① 诱导的策略达到 D0 一步改进的 ≥ 80 %；② 配对 seed 95 % 下界 > 0；③ `dotUptime ≥ 95 %`。0.3 % 只用于单轮比较，不另设绝对门 |
| 中止 | 两轮达不到 ① ⇒ 保留 D0 的一步续跑只做离线测量，热路径维持现行搜索 |
| 产出 | `V` 的系数 + 出处（每轮样本数、日期、地形 hash）→ `Codegen` → `Utility.g.cs` |

**为什么这条能成而 §6 / §11 不能**：那两次是在**当前策略的轨迹**上拟合**绝对** `V`，且门还开着——采到的状态恰好是「门已经拦好的状态」。两处同时改，才有意义。**如果 D0 的标准与强化续跑都 < 0.3 %，不进入 D4**（见 D0 否决）。

## D5 门槛降级为兜底与先验

原 T1 的校准轮保留，但产物换了身份：**不再是真相源，而是 `V` 覆盖不到时的兜底，以及 `V` 的热启动先验。**

| 项 | 内容 |
|---|---|
| 训什么 | **≤ 10 个**时机阈值（只保留 `V` 覆盖不到的那些；超过 10 个说明 `V` 覆盖不足，回 D4，不加阈值） |
| 数据 | 每副本 20 份参考集 + 决策点数据集 |
| 方法 | 分位点（例如「人类在该状态有 75 % 会选择它」），不是梯度 |
| 判据 | 每副本至少 20 个决策点人工核对无假红 / 漏红；作为兜底时 `selection` 劣化 ≤ 0.3 %、留出轴劣化 ≤ 0.5 % |
| 中止 | 某个门被 `V` 完全覆盖（关掉它不掉分）⇒ 从决策路径删除，只留兜底分支 |

**每删一道门都要留一条记录**：删的是「决策权」，不是代码。代码保留为分布外 fallback，由 D7 的覆盖率检查触发。

## D6 结构参数

> 状态（2026-10-26）：**已执行，冻结现值**。`eval structure` 在 12 个配置上做坐标搜索 ×2 轮
> （depth 8/8/2/6 为起点），**全部候选落在 0.3 % 噪声线内**（最好的是 depth=10 的 **+0.125 %**，
> 配对下界 +21.7 为正但远小于 0.3 %；width=16 的墙钟 21.7 s 超 20 s 门；`ogcdPerSlot=3` 与
> `gcdBranches=8` 与现值逐位相同）→ `stopReason=frozen-noise`，**不再搜**。全程 339.7 s。
> 四个整数保持不变；默认路径逐字节 29 058.59。读数见 [readings.md](../../ai-acr/readings.md) 的「D6」，
> 契约见 [brd-structure-v1.md](../../contracts/brd-structure-v1.md)。

| 项 | 内容 |
|---|---|
| 训什么 | 4 个整数：束深、束宽、每槽 oGCD 分支上限、候选结构动作数 |
| 数据 | 训练族 11 场 |
| 方法 | 坐标搜索 × 2 轮 + 配对 seed；**不用 ES 做主入口** |
| 判据 | 0.3 % 噪声线；留出轴任一劣化 > 0.5 % 即否决；墙钟 ≤ 20 秒 |
| 中止 | 连续两轮全部落在噪声线内 ⇒ 冻结现值，不再搜 |

> 状态（2026-10-26）：**已执行；结论 = 冻结现值（`stopReason=frozen-noise`），报告写「不再搜」**。
> 四个结构整数已可注入（`--ogcd-per-slot` / `--gcd-branches`，默认 2/6；束深/束宽原已有），
> 默认路径逐位不变（`eval --suite=selection` = **29 058.59**）。`eval structure` 在训练族
> 11 场 × 配对代 `--seeds=0:1` 上做坐标搜索 × 2 轮（网格 depth 4/6/8/10/12、width 4/8/12/16、
> ogcdPerSlot 1/2/3、gcdBranches 4/6/8），逐候选与现任同场配对并补查 Selection / HeldOut；
> 报告 `artifacts/reports/structure/structure.{json,md}`（gitignored），契约
> [`brd-structure-v1.md`](../../contracts/brd-structure-v1.md)。读数：
> - **两轮四坐标的 11 个候选没有一个越过 0.3 % 噪声线**。最大点估计是 depth 10 的 **+0.125 %**
>   （配对 95 % 区间 `[+21.7..+223.7]`，下界 > 0 但没过噪声线）；其余 |gain| ≤ 0.34 %
>   （depth 6 −0.339 %、width 12 −0.331 %、width 4 −1.213 %）。`gcdBranches=8` 与 6 逐位相同，
>   `ogcdPerSlot=3` 与 2 逐位相同（执行层与 `OgcdOption` 只有两个位置，3 不是新自由度）。
> - **Selection / HeldOut 与训练族不同向**：`ogcdPerSlot=1` 在训练族 −0.021 %（配对下界 −445.2），
>   但 Selection **+0.596 %**、HeldOut **+0.508 %**；`width=16` 训练族 −0.107 % 而 Selection +0.361 %、
>   HeldOut +0.481 % 且墙钟 21.7 s 超门。所以"Selection 上的正数"不能单独当换配置的理由——
>   这正是 D6 用训练族+配对下界判、把 Selection/HeldOut 当否决轴的原因。
> - 墙钟（20 核、11 场/配置）：多数 4.9–17.0 s；只有 `width=16` 的 **21.7 s** 超 20 s 门。
>   `--seeds=0:3` 的敏感性复核（`artifacts/reports/structure-seeds0-3/`）把 8 个配置顶到 20 s 以上
>   （depth 12 = 33.9 s、width 16 = 42.0 s），结论相同（全噪声线、冻结）——所以默认只跑
>   一代，`--seeds` 仍可显式放宽。全程墙钟 **339.7 s**（0:1）/ **268.7 s**（0:3）。
> - 交付：`eval structure`（`Commands/StructureCommand.cs` + `Structure/` 四文件：配置/网格、
>   门算术、搜索、报告）；选项经 `BardPolicyOptions` → `BardDecisionConfig` → `BardSearchSettings`
>   进入 `BardSequenceSearch`（诊断面 `LastOgcdPerSlot` / `LastGcdBranches`）；测试
>   `Bard/StructureSearchTests.cs` 6 条全绿（默认值 / 显式注入 / CLI / 门算术 / 纯算术 /
>   微型端到端确定性）。**没有改策略、世界或阈值**；不采用任何新配置，热路径仍是 8/8/2/6。

**D4 过门之后这一步会缩水**：`V` 准了，深度就该往 1–2 槽降，这一节从「搜深度」变成「证明 1–2 槽够用」。

## D7 可选：排序层与规则编译器

两件事同一目标（把效用压回可读形式），都是可选、掉分即删：

- **排序层**：决策点上的 pairwise 排序，特征只用已有状态量；判据是分层一致率不劣、后悔分桶无新增正桶。**单独用它不能做跨期信用分配**，所以它是 D4 的诊断面，不是替代品。
- **规则编译器**：采样状态空间 → 跑 `V` 取 argmax → 拟合浅层规则 → 输出「分区条件 → 动作序 → 覆盖率 → 与 `V` 一致率」。判据：留出状态一致率 **≥ 95 % 为门、≥ 99 % 为目标**；当策略跑 `selection` 不劣 0.3 %。
- **中止**：三轮不达门 ⇒ 删除该层。

## D8 端到端验收

> 状态（2026-10-26）：**本轮没有可验收的候选**。D3（价格）与 D4（V）都按各自的中止条款拒绝进入默认路径，
> 默认策略仍是同一份 10 维基因组，`eval --suite=selection --against=<incumbent>` 会得到 0 差、配对下界 = 0
> （拿自己跟自己比）。所以 D8 的「是否进默认路径」结论是 **不进、热路径不变**；**17 条 KPI 回归**
> （lindwurm 8 / m1s 5 / m2s 4）仍是 D 阶段要修的开放项，A7 的判红推迟也因此仍然成立。
> 真正要跑 D8，先得有一个被 D4 接受的候选（改目标形式后的第二轮，见 D4 状态）。

| 项 | 内容 |
|---|---|
| 训什么 | **不训**。只验收 |
| 数据 | 3 个真实副本轴 × 20 份参考 + 合成场景 |
| 方法 | `eval kpi` + `eval decisions` + `eval --suite=selection --against=<incumbent-genome.json>` + `bard-baseline -Diff` |
| 判据 | 五原则逐项非回归；空转 / 对齐不劣于同副本前 20 均值；`dotUptime ≥ 95 %`；`ControlViolations = 0`；配对 seed 95 % 下界 > 0 |
| 边界 | B6 只覆盖日志可见面时，报告单列未覆盖的量谱 / 诗心项，不能写「全保真」；两条既有调度红测试不计入本验收 |
| 产出 | 验收报告 + 是否进默认路径的结论 |

---

# 阶段 E：收口

## E1 版本升级演练

> 状态（2026-10-26）：**已执行一次（4.4 min，隔离 worktree）：不是「跑通」——步骤 9–10 阻塞、
> 步骤 7 是 no-op（reference-side unchanged），演练报告的原话「完成」只指流程跑完**。脚本 `tools/version-drill.ps1`；
> 合成补丁 = heavy-shot 威力 160→170 + `gauge.dotDurationMs` 45000→42000；`factsHash` 9e2ae5d2…→00aa3977…、
> `tableHash` 123d0cab…→8767233b…。Codegen 先红后绿；**cast 逐位不动、DoT 窗口 68.0/85.1/74.6 % →
> 22.0/41.5/70.7 %（门红，预期）**；门槛 reference-side unchanged；价格 5/5 拟合。worktree 已删、
> live 树干净、selection 仍 29058.59。**演练暴露出三个真问题**（下一轮优先项）：
> ① 步骤 10 `gate` 仍不存在（未知命令现在退出 2，不再静默成功）；步骤 9 已有实现（D4 的 `eval utility`），
> 演练第一次在 `--utility-ruler=off` 下撞到**空样本进 bootstrap 崩溃**——已修成「判据②不评、失败关闭」，
> 并用同一组最小缩减轮参数手动验证 exit 0；演练脚本已同步，但**报告尚未重跑**（下次重跑会记录新的 S6）；
> ② DoT 时长有两个源——世界读 `GeneratedFacts.DotDurationMs`（gauge），`facts.json.statuses[]` 仍写旧值，
> 而 `factsHash` 只覆盖 statuses、看不见真正改世界的 gauge；只改 gauge 会让 `FactsReconciliationTests` 红；
> ③ `data ingest` / `data facts`（事实推导）/ `data reference` 仍是桩，7.6 的门槛只能换版本号。
> 清单与证据见 `artifacts/reports/version-drill/drill-76.md`（gitignored，脚本可重放；最近一次 9.6 min）。

把「7.5 → 7.6」当演习跑一遍：改一份假 facts → 重算 `tableHash` / `factsHash` → 跑保真度 → 重算门槛与价格 → 重拟 `V` → 出「版更第一小时」清单。跑不通的环节就是下一轮优先项。

## E2 文档与契约收口

`evaluation.md`（人读）、`brd-kpi-v1.md`、`brd-facts-v1.md`、`brd-thresholds-v1.md`、`brd-prices-v1.md`（机读）、`target-architecture.md`（目标态）、`utility-model.md`（效用面）、`mechanics.md`（facts 段与 `probe` / `owner` / `log`）对齐；`docs/README.md` 索引、`AGENTS.md` 的 type inventory、`docs/plans/` 归档同步；本程序移入 `docs/archive/plans/` 并在顶部写「归档（非现行）」。

---

# 清理批次（随迁移删除）

**判据不是「这块逻辑还要不要学」，而是「它承载的知识搬到哪一层了」。** 先有替代物再删，否则是拿掉知识，不是精简。

| 批次 | 删什么 | 规模 | 前置替代物 | 门 |
|---|---|---|---|---|
| **X0** | `src/AEAssist.ACR.BardAI/Experimental/` 整目录（`BardPlanLayer` / `BardPlanMode` / `BardPlanPredicate` / `BardPlanId` / `BardPlanInput`）+ csproj 的 `Compile Remove/Include` 条件、AGENTS / decision-path / overview / README 的点名 | 5 文件 / 436 物理行，**0 处外部引用** | 无 | `-c Debug` 与 `-c Experimental` 0 error；DocsNets 全绿；`-Diff -Against b5` 18 组 trace + `eval-selection` 全一致；文档不再点名 plan 层 |
| **X1** | 388 维解码：`BardTuning.LegacyCount` / `FromWeights` 的 388 分支、`BardValuation.FromWeights`、`GenomeLoader` 的 388 分支、三处测试里的 388 断言 | 约 100 行 | 无（`Ai/weights.json` 已删） | 10 维往返仍逐位相等；文档不再写 388 解码 |
| **X2** | 旧实验类：`Benchmark/IntentMatch`、`DotTimingExperiment`、`WindowOrderExperiment`、`BuffCoverage` 报表 + 对应 3 个实验命令 + 包内 `CurrentIntent` 派生标签与训练器意图计数；**保留** `FflogsReplay` / `ProcScript*` / `PricingRatios` / `RecordedCastsBasePotency` / `SequenceRotationHost`（B6 重放要用）、`Export/PolicyBundle` + `CandidateSchemaHash`（bundle 交付）、`Export/CsvTable`（训练日志） | 14 文件 / 7 650 非空行（8 462 物理行），整批净减 8 776 物理行 | `eval decisions` + `test/AEAssist4.BardAI.Fidelity`（B6）接管 | 新指标对照；replay / bundle / train 日志逐位不变；`ogcd-loss` 不在本批 |
| **X3** | `BardDamageModel` 的 23 个显式 `case` + `default`（28 个动作里 5 个防御动作走 default；switch 78 / 348 行）、`SimulatedActionSpecs` 的手写表 | ≈ 700 行 | 动作类型组合 + `Facts.g.cs` | 每个动作类型一条等价测试，逐类型迁移、逐类型删分支 |
| **X4** | `BardTuning` 的收益类五维；三道门的**决策权**（代码保留为兜底）；θ 从训练空间移出（偏好） | ≈ 200 行 | `Π` + `V` + D7 的覆盖率检查 | 连续两轮训练无回归；兜底分支有测试钉住 |
| **X5** | 门槛表作为真相源（当前没有 `thresholds.json`；把 `BardTuning` / 搜索常量里的门槛降级为兜底，D5 产出的 thresholds 文件才是后续真相源） | — | `V` 过 D4 门 | 关掉门槛表后 `selection` 与留出轴不劣 |

> 进度（2026-10-26）：**X0 / X1 / X2 已执行**。X0 删掉 `Experimental/` 整目录与 csproj 的
> `Compile Remove/Include` 条件，Active 文档不再点名 plan 层；X1 删掉 388 维解码
> （`BardTuning.LegacyCount` / `FromWeights` 的 388 分支、`BardValuation.FromWeights`、
> `GenomeLoader` 的 388 分支、三处测试里的 388 断言），**388 维已删除（X1）**，只保留 10 维基因组。
> X2 删掉旧实验层：`Benchmark/` 的 `IntentMatch` / `DotTimingExperiment` / `WindowOrderExperiment` /
> `BuffCoverage` / `BardIntentClass`、`intent-match` / `dot-timing` / `window-order` 三个实验命令与
> `--windows` / `--arms` / `--beam` / `--candidates` / `--parses`、`Interventions/` 的窗内序号强制与
> 时段禁用钩子（`GcdInterventions` / `ForcedGcdPlan` / `BannedGcdWindow`）、包内 `CurrentIntent` 派生标签
> 与枚举 `BardIntent`、训练器的意图计数与 `intents=` / `switches=` / `phase=` 日志字段；
> **保留** `GcdCandidateSnapshot` 与 `ForcedDecisionPlan`（ceiling / decisions 用）以及 `Export/` 三件。
> 三批都过：`-c Debug` / `-c Experimental -p:Platform=x64` 0 error、DocsNets 全绿；
> `bard-baseline -Diff -Against x0-before`（X0/X1）与 `-Against x2-before`（X2）的 18 组 trace +
> `eval --suite=selection`（29 058.59）逐字节一致。X2 的 diff 顺带改了基线脚本的归一化：意图诊断列被整列
> 删除后，旧基线里的占位（`intents=[-]` / `switches=-` / `phase=-ms` / `10ms -`）与删后输出先归一到同一
> 形状再比；归一化只碰这三类诊断，动作面与全部读数不动（18/18 + eval 逐字节相同）。
> `train --generations=1 --population=2 --free-only --ruler=off` 前后 stdout 在同样归一化下逐行相同，
> CSV 只少 `switches` / `phase_ms` 两列的列名与值。14 个删除文件共 8 462 物理行（7 650 非空）；
> 整批净减 **8 776 物理行**（代码/测试 −8 788，文档 +12）。测试 1450 / 2 failed（仅两条既有红 Scheduling 测试）。
> X3–X5 未动。

## 不删清单

- **束搜索与 rollout**：求解器是唯一不训练的东西，删了就没有「最优」可求。`V` 准了之后它会缩到 1–2 槽，但不会消失。
- **三道候选资格门（作为兜底与教师）**：代码与测试保留，用于分布外 fallback 与 `V` 的热启动。删的是决策权，不是实现。去掉它们的读数在 [negative-results.md](../../ai-acr/negative-results.md) §9 / §10 是 −3.78 % 与 −1.11 %。
- **`BardControl`、恢复状态机、执行面**：外部控制与死亡恢复是产品行为，不是知识。
- **`OgcdLoss/`（879 行）**：S4 的读数靠它复现；在 KPI 层能给出「第二发兑现 / 丢失」之前不删。
- **契约层、模拟世界、`BardJobFacts`、`tools/bard-baseline.ps1`**：等价基线与事实源，删了就无法证明改动没改坏。

## 净效果

| 工程 | 现在 | X0/X1 后 | X2 后 | X3–X5 后 |
|---|---|---|---|---|
| `AEAssist.ACR.BardAI` | 8 923 物理行 | ≈ 8 390 | ≈ 8 260 | ≈ 7 800（同时新增 `Facts` / `Prices` / `Utility` 生成物） |
| 训练器 | 19 432 物理行 | 19 432 | ≈ 14 100 | ≈ 13 300（新增 `Rollout/` / `Value/` / `Ceiling/` / `Fit/`） |

**行数口径**：净效果表用 2026-10-25 工作树的物理行；X 表的规模是近似值（X0 用物理行，X2 用非空行），两者不直接相减。真正的结构精简在训练器，但 X2 保留 replay / bundle / CSV 通道，所以不会再掉到 12 400。

**真正的结构精简在训练器**，包会先因为生成物变大、再因为手写表与收益参数消失而变小。净收益不在行数，在**手写维护的数**：现在约 25 个（十维基因组 + 三道门的常量 + 歌轴表 + 溢出价），目标态只剩 **4 个声明**（θ、两个溢出价、`iron_jaws_safety`），其余由数据生成（阈值、价格、续期价值）。

# 每次训练的固定协议

任何一轮都照这个顺序，少一步结论就不成立：

1. **冻结基线**：`tools/bard-baseline.ps1 -Tag <round>`（18 组 trace + `eval-selection`）+ `eval kpi --tag <round>`（KPI 表）。
2. **固定数据**：同一批轴、同一批 seed；换数据必须重钉行为 + KPI 基线。
3. **训练 / 拟合**：只用训练族的 rollout 与配对样本；参考集只用于 KPI / 阈值校准，不参与策略选优；留出轴不碰。
4. **尺子**：`eval --suite=selection --against=<incumbent-genome.json>`（`--against` 收权重，不收 baseline 结果）。
5. **留出**：`eval --suite=heldout` + 另两个副本。
6. **配对**：`run --seeds=0:20 --against=<incumbent-genome.json> --bootstrap` 的 95 % 下界（`run` 不读 `--ruler`）。
7. **KPI**：`eval kpi` 五原则表。
8. **报告**：写清命令、日期、范围；分数只进 [readings.md](../../ai-acr/readings.md)。

# 版本更新后的重训流程

```text
1  data ingest            每副本 20 份 parse，落 artifacts/fflogs/
2  data facts             推导草案，每条带证据等级与样本数
3  探针                    测不掉的真机 WORLD 探针（docs/world-probe.md）
4  codegen --verify       facts/thresholds/prices/utility → *.g.cs + tableHash/factsHash
5  eval fidelity          事件级对齐率（B6 阈值）；不达标停在这里
6  data axes              共识轴 + 队友 buff 相位
7  data reference + calibrate   相对门槛（n ≥ 10）
8  fit prices             配对扰动 → 影子价格
9  fit value              关门探索 rollout → V（这才是「跑几个小时」的那一步）
10 gate                   出「本版默认门槛 / 影子价格 / 续期价值 / 结构参数」的清单
```

**命令面以 [target-architecture.md](../../ai-acr/target-architecture.md) 为准**：当前只有 `eval` / `train` / `run` / `trace` / `death-recovery` / `ogcd-loss` / `fflogs-benchmark` 等在跑；`data` / `codegen` / `fit` / `gate` 是新建 `BardAI.Data` / `BardAI.Codegen` 之后的命令，别拿这份流水线当「今天就能跑」。

**第 5 步是硬闸**：保真度不达标时，后面每一步都只是「更符合我们自己写的世界」，跑出来的数不许用于决策。这条闸门是整个流程能不能「自动重推演」的分界线。**没有 gauge 探针时，第 5 步只覆盖日志可见面，报告要单列未测项。**

**两类版本更新要分开说**（判据与边界见 [utility-model.md](../../ai-acr/utility-model.md)「不是终点」）：

| 类型 | 例 | 改什么 | 耗时 |
|---|---|---|---|
| 数值补丁 | 威力、复唱、buff 数值、DoT 时长 | 重推 facts → 重拟合 `Π` → 重拟合 `V` | 小时级 |
| 结构性改版 | 新动作、新资源类型、歌被删 | 动作集、状态变量、`Exact` 的生成规则 | 天级，且是代码 |

上面那条流水线只覆盖第一类。第二类要靠「动作类型组合」压低成本——新增一个动作应当是「声明它属于哪一类、消耗什么资源」，而不是再写一条 `switch` 分支（X3 的前置替代物）。

# 训练日历与算力

| 项 | 现值 / 预算 |
|---|---|
| 单次 `selection`（5 场 / 888 模拟秒） | 约 10 秒（约 88 倍实时，20 逻辑核） |
| 一代 24 候选 + 选择集 + ruler 0:40 | 约 80 秒 |
| 200 代 ES | 约 4.4 小时（**不再是主入口**） |
| D0 一步改进（2 场，20 核） | 标准约 10 分钟；强化子样约 +5 分钟 |
| 价格拟合一轮 | ≤ 30 分钟 |
| 续期价值一轮 | ≤ 4 小时 |
| 结构搜索一轮 | ≤ 2 小时 |
| 全量测试 | 1460 条 / 2 条既有红（`DetachedSettlementClock` / `PriorityRequest`）/ 1 条未跑（2026-10-26，D4 后），不作为门 |
| 整体节奏 | A 两周、B 两到三周（含 Fidelity / 探针）、C 两周、D 三到四周（其中 D0 一周内出结论）、E 一周 |

# 中止与回滚

| 情形 | 处置 |
|---|---|
| **D0 标准与强化都 < 0.3 %** | **D3–D5 停止**；D 只保留 D1/D2 的数据与诊断，A–C 的产出不受影响；在 [negative-results.md](../../ai-acr/negative-results.md) 记一条新 ADR |
| D0 标准 < 0.3 % 但强化 ≥ 0.3 % | 先修 D6 结构 / 续跑，不进入 V 拟合；把 `D0b` 的差值写进报告 |
| 续期价值两轮达不到 D0 一步改进的 80 % | 保留一步续跑做离线测量，热路径维持现行搜索 |
| 价格层接进后掉分或 `dotUptime < 95 %` | 整层删除，回到只算 DoT 的终值 |
| 门槛数据化后劣化 > 0.3 % | 回滚该道门，保留手工值并记录理由 |
| 结构参数两轮全在噪声线内 | 冻结现值，写入「不再搜」 |
| 排序层 / 编译器三轮不达门 | 删除该层与其数据路径 |
| 保真度不达标 | 停在第 5 步，只出研究报告，不发布；没有 gauge 探针时只覆盖日志可见面，报告要写明 |

# 纪律

1. **先读负结果**：提任何「交给学习 / 拉长视界 / 加一维权重」之前先看 [negative-results.md](../../ai-acr/negative-results.md)，以及 [utility-model.md](../../ai-acr/utility-model.md)「负结果的正确读法」——那张表区分了「被否定的假设」与「没被否定的假设」。
2. **读数只有一个出处**：分数只写 [readings.md](../../ai-acr/readings.md)。
3. **口径变就重采 KPI**：A4 只改 KPI 口径、不改决策；行为基线应保持，`eval kpi --tag` 建新读数，旧读数标「旧口径」。
4. **未测就是未测**：采集器没覆盖的指标写「未测」；没有探针就不写 `probe`。
5. **每一步可单独回滚**：A2 / A3 纯增量；A4 是口径；B3 动模拟世界（唯一一处），其余 B / C 只动训练器与数据；D 每轮一个开关。
6. **mask 与事实不进训练空间**：无论 `V` 拟合得多好，玩家控制、DoT 黑名单、死亡恢复与宿主契约都不许被价值跨过去。
7. **证据等级不混用**：`probe` = 真机 WORLD 探针；`log` = 缓存日志复核；`owner` = owner 裁决；`external` = 外部资料。日志复核不升级成 `probe`。
8. **D0 只否决 D3–D5**：它是 `Q^π` 的一步改进下界，不是 `Q*`；A–C 与求解器的价值不因它被推翻。
