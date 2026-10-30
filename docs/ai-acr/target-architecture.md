> 回答什么问题 / 读者 / 不回答什么：回答彻底改造之后 `AEAssist.ACR.BardAI` 与训练器工程由什么组成、数据怎么流动、每个工程拥有什么、构建期生成什么、运行时热路径是什么；读者是要动这次改造的人；不回答分步执行顺序（见 [重建程序](../archive/plans/2026-10-25-bard-ai-rebuild-program.md)）、不回答指标定义（见 [evaluation.md](evaluation.md)）、不回答当前实现（见 [decision-path.md](decision-path.md)）。

> **这是目标态，不是现状。**本文描述的是「训练与数据面落地之后」的形状；每一节末尾的「现状」只用于对照，不承诺这些类型已经存在。迁移映射见文末。

# 一句话

把「诗人怎么打」拆成**四层可独立验证的东西**：事实（游戏怎么算）、门槛（什么时机算好）、价格（什么值得多少）、求解（给定价格求最优）。前三层由数据推导、构建期烘焙进包；只有求解器在热路径。这样版本一变，改的是前三层的数据与生成物，求解器一个字不动。

**门槛与价格同属「效用层」**，两者与第三项「续期价值」合起来才是估值：门槛是效用比较被压成布尔之后的残留，只在续期价值覆盖不到的地方保留决策权。形式 `U(s,a) = Exact + Π + V − Mask`、五类判据的分诊、以及「哪一项能学」见 [utility-model.md](utility-model.md)。

# 分层与单一真相源

| 层 | 拥有什么 | 谁产生 | 谁消费 | 变化频率 |
|---|---|---|---|---|
| **事实** `Facts` | 动作表、复唱/充能、DoT 时长与跳伤、状态 id 与时长、量谱规则、proc 规则 | 数据管道从日志推导 + 真机探针确认 | 包、模拟世界、训练器 | 版更 |
| **门槛** `Thresholds` | 每个结构动作「什么时机算该放」的阈值与分位点 | 校准器从参考集算（**兜底与先验**，不是真相源） | 求解器的候选资格，仅在续期价值覆盖不到处 | 版更 / 新副本 |
| **价格** `Prices` | 资源与状态的兑换率（每点灵魂之声、每层诗心、每 3 秒 DoT、每个窗口秒） | 拟合器从世界 rollout 的**配对扰动**算 | 求解器的叶分 | 版更 / 机制改动 |
| **续期价值** `Value` | 从任意状态到战斗结束的期望伤害 | 拟合值迭代（关掉门槛做探索 rollout） | 求解器的叶分与 Bellman 备份 | 版更 / 机制改动 |
| **求解** `Solver` | 束搜索、候选枚举、执行面 | 人写，稳定 | 宿主 | 极少 |
| **判据** `Kpi` | 五原则读数与相对门槛 | 采集器 + 参考集 | 验收 | 每次评估 |

四层的**唯一真相源**分别是 `brd-facts-v1`、`brd-thresholds-v1` 两份机读契约加一份人读定义（[evaluation.md](evaluation.md)）。任何一层想读另一层的内部数据都算越界。（第四层"价值"的 `brd-prices-v1` 曾是第三份机读契约，随 D3/D4 中止与 R4.3 删除已转为历史文档。）

# 工程拆分

| 工程 | 职责 | 引用 | 产物 |
|---|---|---|---|
| `src/AEAssist.ACR.Shared` | 事实与价格的**纯值类型** + 生成的常量表；与模拟世界链接同一份源码 | 无（仅 BCL） | 链接进包与世界的源码 |
| `src/AEAssist.ACR.BardAI` | 运行时：观察 → 状态 → 候选 → 求解 → 提交；含 UI 与设置 | Contracts、Shared | 单 DLL |
| `src/AEAssist4.BardAI.Codegen`（新） | 构建期：把 `facts` / `thresholds` / `prices` 的 JSON 生成 `.g.cs`，并输出 `tableHash` | 无 | 生成源码 + 哈希 |
| `tools/AEAssist4.BardAI.Data`（新） | 数据管道：拉取、归一、推导 facts 草案、共识轴、门槛校准；**不引用世界** | 无（仅 BCL + JSON） | `artifacts/**` 的 JSON |
| `tools/AEAssist4.BardAI.Trainer` | 评估与训练：世界重放、rollout、价格拟合、KPI、一致率、门 | Core、Simulation、BardAI、Data | 报告 + 权重 + 门槛 |
| `test/AEAssist4.BardAI.Fidelity`（新） | 事件级保真度：日志动作重放进世界，逐事件对账 | Simulation、Data | 测试与报告 |
| `test/AEAssist4.CombatRoutine.Tests` | 跨层门禁与既有场景 | 全部 | 测试 |

**两条边界**：

1. `Data` 不引用世界——推导 facts 与共识轴时不能用「我们自己的模型」当证据，否则是循环论证。
2. `Codegen` 不引用业务——它只认 JSON schema；schema 变了它该编译失败。

# 数据流

```text
FFLogs v2 ──► Data.ingest ──► 原始事件（artifacts/fflogs/**
                  │
                  ├─► Data.facts ──────► facts.json ──┐
                  ├─► Data.axes ───────► axes.json    │
                  └─► Data.calibrate ──► thresholds.json
                                                      │
Simulation 世界 ──► Trainer.rollout ──► prices.json ──┤
                                                      ▼
                                            Codegen ──► *.g.cs ──► Shared ──► BardAI
                                                      │
参考集 ──► Data.reference ──► thresholds（相对门槛）──┴──► Trainer.kpi / decisions / gate
```

三条数据各有各的**证据等级**，落盘时必须带：`exact(cast)` / `exact(buff)` / `exact(gauge)` / `derived`；混档的数字不参与比较。

# 构建期生成

包**不读文件、不读时钟**（现有约定），所以四层里除求解器外都必须编译进包。做法：

1. `Data` / `Trainer` 产出三份 JSON，带 schema 版本、`tableHash`、生成日期、样本数与公式版本。
2. **现状（2026-10-30）**：`Codegen` 只生成 `Facts.g.cs`，写进 `src/AEAssist.ACR.Shared/Generated/` 并由包与世界共同编译；~~`Prices.g.cs` / `Utility.g.cs` 由训练器写到 `artifacts/prices/` / `artifacts/utility/`~~（两者随 D3/D4 在 R4.3 删除，历史产物仍在 `artifacts/`）；`Thresholds.g.cs` 不存在。
3. **生成物进版本库**：改动在 diff 里可见、可 review；`Codegen --verify` 在 CI 里重生成一次并比对，不一致即红。
4. `tableHash` 覆盖事实层，与现有 [`mechanics.md`](../contracts/mechanics.md) 的算法同源；门槛与价格各自带独立哈希，避免「改了一条门槛却以为事实没变」。

生成物里每个常量都带一行注释写它的**出处**（样本数、日期、公式版本），这是「可审计」的最低要求。

# 运行时

热路径的形状不变（一帧一次刷新、两条 lane、一次搜索），变的是估值的**来源**：

| 现状 | 目标态 |
|---|---|
| 28 分支 `switch` 写死威力与倍率 | 事实表 + 动作类型（直伤 / 施加 / 刷新 / 资源兑换 / 增伤开关 / 率增益）组合出值；新技能只填一行表，漏填启动即抛 |
| 终值只算 DoT | 叶分 = `Exact + Π + V`：DoT 跳数 + 资源价格 + 续期价值；项数固定、可解释 |
| 候选资格三道手工门 | 精确算术 + 影子价格 + 续期价值；门槛表只兜底（`V` 覆盖不到的状态） |
| 十维 `BardTuning` | **保留为运维开关**（不是训练空间）：只放风险/偏好类参数，不放收益类 |
| 排序单通道 `ObjectiveDamage` | 仍是单通道，但由效用层组成；不引入第二条排序通道 |

执行面与宿主契约、`BardControl` 的外部控制语义、死亡恢复状态机**不变**——这次改造换的是知识从哪来，不是怎么出手。

## 包内目录形状（目标态）

```text
src/AEAssist.ACR.BardAI/
  Ai/
    Runtime/      观察、状态、记忆、恢复、编排（形状不变）
    Decision/     候选资格（读效用层；门槛兜底）、安全层、外部控制
    Search/       束搜索与 rollout；叶分改 `Exact + Π + V`，`V` 准了之后深度降到 1–2 槽
    Valuation/    动作类型组合式估值 + 影子价格 + 续期价值；不再有 28 分支 switch
    Diagnostics/  只读诊断面（输出效用分解，回答「哪一项主导了这次选择」）
  Generated/      Facts.g.cs（现状只有它：Codegen 产出、编译、进版本库）
  loc/            文案
```

`Generated/` 里的文件**只由 Codegen 写**，手改会在 CI 的 `--verify` 里红。~~`Prices.g.cs` / `Utility.g.cs` 是训练器的确定性 C# 产物~~（随 D3/D4 在 R4.3 删除，历史产物仍留在 `artifacts/prices/` / `artifacts/utility/`，不编译、不进版本库）；`Thresholds.g.cs` 未生成。

# 训练器

## 模块

| 模块 | 职责 | 关键产物 |
|---|---|---|
| `Harness` | 世界 + 生产调度器 + 帧泵（沿用现有） | 可重放的 episode |
| `Replay` | 把参考序列铺进世界（强制提交），导出逐帧状态 | 决策点数据集 |
| `Rollout` | 从任意状态跑「当前策略到结束」，算 `V(s)` / `Q(s,a)` | 值样本 |
| `Fit` | 最小二乘（价格，**配对扰动样本**）、分位点（门槛兜底） | `prices.json` / `thresholds.json` |
| `Value` | 拟合值迭代：`V_{k+1}(s) = max_a [r + V_k(Advance(s,a))]`，学 `A(s,a)` 不学水平 | `utility.json`（续期价值系数） |
| `Ceiling` | D0：一步 + 精确续跑，测「正确未来」的天花板 | 天花板报告（含续跑样本） |
| `Rank`（可选） | 决策点 pairwise 排序 | 排序器权重（带开关） |
| `Kpi` | 五原则读数与相对门槛比对 | KPI 表 |
| `Gate` | 汇总接受判据（噪声线、留出轴、结构门、KPI 非回归） | 退出码 |

## 命令面

```text
data ingest   --report=… --fight=…            # 拉取 + 校验 + 落盘
data facts    --corpus=…                      # 推导 facts 草案（带证据等级）
data axes     --corpus=… --min-parses=10      # 共识轴 + 队友 buff 相位
data reference --corpus=…                     # 参考集指标（与线上同公式）
calibrate     --axes=… --out=thresholds.json   # 分位点门槛（兜底与先验）
fit prices    --axes=… --rounds=… --out=prices.json   # 配对扰动 → 影子价格（D3 已中止并删除，见下）
eval utility  --generated-on=… --out=artifacts/utility  # 拟合值迭代 → 续期价值（D4 已中止并删除，见下）
eval ceiling  --schedule=…                    # D0：一步 + 精确续跑
eval fidelity --corpus=…                      # 事件级对齐率
eval kpi      --axes=… --thresholds=…          # 五原则读数
eval decisions --corpus=…                     # 分层一致率 + 后悔分桶
gate          --baseline=… --candidate=…      # 汇总门
```

**已实现的（截至 2026-10-26）**：`data axes`（`--set`/`--fight`/`--confidence`/`--generated-on`）、
`data buffs`（`--set`）、`data facts`（DoT 全局时钟复核）、`fidelity`（`--all`/`--report-only`）、
`eval kpi --thresholds`、`eval kpi-reference`、`eval kpi-thresholds`、`eval ceiling`、`eval decisions`、
`eval --suite=reference`。**`eval prices`（D3）与 `eval utility`（D4）已在 R4.3 随各自代码一起删除**：两项都未过门
（见 [negative-results.md](negative-results.md) §15/§16），边界契约的删除清单点名它们，且"新旧策略不得同时可选"要求
研究臂不能留在生产树里。上面代码块里的其余命令仍是**目标态**：
`calibrate` 由 `eval kpi-thresholds` 承担一部分；`fit prices` / `eval utility` 两行是**历史目标态**，随 D3/D4 中止不再实现；
`fit value` 已不存在（S3b 删掉整条学习版 V 臂）；`gate`（E1 步骤 10 的汇总器）尚未实现。

旧命令（`eval` / `train` / `trace` / `death-recovery` / `ogcd-loss`）在迁移期保留，语义不变；`train` 的 ES 路径降级为「结构搜索的一次实验」，不再是主训练入口。`intent-match` / `dot-timing` / `window-order` 三个旧实验命令已在 X2 删除（与 `Benchmark/IntentMatch` / `DotTimingExperiment` / `WindowOrderExperiment` / `BuffCoverage` 一起），窗内一致率与顺序读数改由 `eval decisions` / `eval ceiling` / `fidelity` 承担。

## 目录形状（目标态）

```text
tools/AEAssist4.BardAI.Trainer/
  Harness/    世界 + 生产调度器 + 帧泵（沿用）
  Replay/     参考序列铺进世界，导出决策点
  Rollout/    V(s) / Q(s,a) 采样（含关门探索 rollout）
  Fit/        最小二乘（价格）、分位点（门槛兜底）
  Value/      拟合值迭代与备份残差
  Ceiling/    一步 + 精确续跑的天花板测量
  Rank/       pairwise 排序（可选，带开关）
  Kpi/        五原则读数与相对门槛
  Gate/       接受判据与退出码
  Commands/   每个子命令一个类（沿用现有约定）
```

`Replay/` 与 `Rollout/` 都只读世界、不写世界；`Fit/` 与 `Rank/` 只读样本、不读世界，保证训练产物可离线复现。

## 与世界的关系

- 世界是**唯一**能给出「这一发值多少」的地方；日志只给「人类怎么打」与「机制怎么算」。
- 世界的可信度由保真度门约束（事件级对齐率），不是由「跑得通」约束。
- 训练器不修改世界机制，只喂参考序列与随机化种子。

# 判据的三层门

| 层 | 问什么 | 数据 | 放行 |
|---|---|---|---|
| 事件级 | 世界算得对不对 | 日志事件流 | 对齐率达标才允许 `deployable` |
| 决策点级 | 时机选得对不对 | 重放后的候选集 | 分层一致率不劣 + 后悔分桶无新增正桶 |
| KPI 级 | 五条原则各自如何 | 真实副本轴 | 逐项非回归；空转/对齐不劣于同副本前 20 均值 |

三层都过才叫「更好」；只过 KPI 而事件级不达标，说明我们只是更符合自己写的世界。

# 迁移映射

| 现状 | 目标态 | 处置 |
|---|---|---|
| `BardJobFacts` 手写常量 | `Facts.g.cs`（由日志 + 探针推导） | 保留为生成物的类型；手写值迁进 JSON |
| `BardActions.Defs` 手写 28 行 | 事实表 + 动作类型组合 | 保留目录结构，威力/复唱迁进 JSON |
| `BardDamageModel` 的 28 分支 `switch` | 六个动作类型的组合式估值 | 逐个动作类型迁移，每个类型一条等价测试 |
| 三道手工门 | 效用层（`Exact + Π + V`）+ 门槛兜底 | 先做 D0 测天花板，再逐道移交决策权（掉 0.3 % 即回滚）；代码保留为分布外 fallback |
| `BardTuning` 十维 | 运维开关（安全/偏好）+ 价格与续期价值在生成物里 | 十维里收益类五维迁到 `Π` 与 `V` |
| `SimulatedActionSpecs` 手写 626 行 | 从 `facts.json` 加载 | 世界与包读同一份生成物 |

# 风险

1. **世界仍是天花板**。事件级保真度不达标时，价格与门槛都只是「更符合我们自己」；所以保真度门必须先于训练。
2. **生成物会让 diff 变大**。缓解：生成文件按层分片、每片一个文件；CI 的 `--verify` 只比对哈希与关键字段。
3. **数据量**。每个副本 20 份 parse 是底线；少数副本凑不齐时，门槛只用绝对兜底，不虚构相对值。
4. **训练会再次拟噪声**。所有接受判据都走「配对 seed + 留出轴 + 0.3 % 噪声线」；单轮不掉分的改动不许直接进默认路径。
5. **效果量可能落在噪声线内**。手写先验已经是局部最优（三串搜索都没跑赢），所以这次改造的收益是版更成本而不是分数；判据与预期写在 [utility-model.md](utility-model.md)「不是终点」与重建程序「判据与预期」。
6. **sim-to-real**。世界不建模提交延迟、GCD 量化抖动与输入队列深度；在模型里最优的策略不等于在真机最优。风险由 `iron_jaws_safety` 这类用户旋钮与分布外兜底承担，不由训练承担。
