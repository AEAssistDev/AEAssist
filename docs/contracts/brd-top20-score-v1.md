> 回答什么问题 / 读者 / 不回答什么：回答 R0.3 计分尺子的**机读形状与算术**——主分怎么定义、配对样本怎么聚、下界取哪个分位、门槛用哪一侧、KPI 的方向与容差怎么声明、主张等级怎么发；读者是跑 R0.3 判据、写 R5 认证报告、判断「这条读数能不能当成通过证据」的人。不回答伤害模型本身（见 review §3.5 与 R1）、不回答环境与观测投影（见 R1.3/R2）、不回答训练与值函数（见 R4）、不回答采集（`data ingest` 仍以退出码 2 报未实现）。

# Top20 计分与统计契约（v1）

> 状态：**schema `brd-top20-score-v1` v1 已实装**（2026-10-30，`data score`）。8 条必守门 + 3 条可选门；`thresholds-frozen` 恒 UNTESTED——`0.98 / 1.00 / 各类容差` 仍是 review 里**待冻结**的目标值，本命令把它们当参数收，不假装已认证。没有模型误差证书时只发 in-model 读数，绝不发伤害认证。

## 命令

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data score `
  --manifest=artifacts/reports/data/top20-audit.json `
  --results=artifacts/reports/data/top20-results.jsonl `
  --out=artifacts/reports/data/top20-score.json `
  --generated-on=2026-10-30 --repetitions=10000 --seed=20261030
```

| 选项 | 含义 |
|---|---|
| `--results` | 必填，JSONL，一行 = 一份 parse 在**一侧**的读数 |
| `--manifest` | 默认 `artifacts/reports/data/top20-audit.json`，只接受 `brd-top20-manifest` v1 |
| `--out` | 默认 `artifacts/reports/data/top20-score.json` |
| `--generated-on` | 必填 `YYYY-MM-DD`：命令从不读挂钟 |
| `--model-error` | 可选模型误差证书；缺它就是 `UNTESTED`，只发 in-model |
| `--kpis` | 可选 KPI 声明；缺它就是 `UNTESTED`，一条 KPI 都不判 |
| `--party-weight` | 默认 `0`：主判据是**个人伤害**；非 0 时缺 `dPartyDelta` 的配对直接排除 |
| `--repetitions` | bootstrap 重复数，≥ 100，默认 10000 |
| `--seed` | bootstrap 主种子，默认 20261030 |
| `--gate` / `--exceed` | damage 门槛（默认 0.98）/ 优效阈值（默认 1.00） |
| `--primary-fight` | 预注册的单一优效战斗；给了就不做 Holm，其余战斗一律不参与优效主张 |

退出码：0 = 全部必守门 PASS；1 = 有必守门未 PASS（报告照写，失败本身要留档）；2 = 参数 / 输入错误。

## 边界

只读三个（最多五个）本地文件：清单、结果 JSONL、可选的误差证书与 KPI 声明。**不联网、不读凭据、不读模型权重、不重算伤害**。报告 `boundary` 段逐份列出读过的文件。

## 结果行（输入侧）

```json
{"parseId":"reference-101#03","side":"ai","seed":7,"environmentHash":"…","modelHash":"…",
 "dPersonal":1234567.5,"dPartyDelta":0,"metrics":{"alignment":0.83,"idle":0.02}}
```

- `side` 只有 `ai` / `reference`；`reference` 行强制 `seed=0`，同一 `parseId` 出现多行 reference 直接报错。
- `dPersonal` 必填且有限；`dPartyDelta` 可省略，省略即 `null`（**不是** 0）：`"dPartyDelta":0` 写的是"这一场团辅贡献确实是 0"，省略写的是"没测"。`--party-weight` 非 0 时只排除后者（`party-term-missing`），前者照常参与；AI 侧任一 seed 省略也整份排除。
- `metrics` 可选；每条 KPI 各自在自己那份样本上判，不与主分混用。
- 同一 `parseId` 的同号 seed 出现两次是输入错误（不是"多算一次更好"）。
- 缺字段 / 类型错 / 非有限数一律退出码 2：结构非法是输入错误，与"结构合法但缺另一侧 → 排除"是两件事。

## 主分

- 单位是**冻结模型算出的有效伤害**（`D_effective`），本命令不重算，只消费两侧的 `dPersonal`（+ 可选 `w_party · dPartyDelta`）。
- 主判据 = `R = Σ w_i · A_i / Σ w_i · H_i`，默认 `w_i = 1/N`：`A_i` = 该环境 AI 多 seed 均值，`H_i` = 人类观测轨迹在同一环境下的冻结模型值。
- `durationNormalized` 是把每份 parse 先除以自己时长再算同一比值，**只作敏感度**，永远不改主判据。
- 两侧必须在同一 `environmentHash` 下配对，任一 seed 不符即整份排除（`environment-mismatch`）并让 `paired-identity` 失败。

## 区间与下界

- 重采样单位是**整份 report 聚类**（`reportGroup`），不是行、不是 seed：同一 report 的多名 actor / 同一 parse 的多 seed 一起进一起出。
- 单侧 95 % 下界取 **5 % 分位**（nearest-rank `ceil(0.05·B)`），双侧 95 % 区间取 `[2.5 %, 97.5 %]`——两者是不同统计量，报告里分开列，绝不把 2.5 % 分位改名成"单侧下界"。
- `damage-lower-bound` 门禁比较的是**未取整**的下界：`0.979999` 不等于 `0.98`。
- `precision[]` 是 seed 阶梯（1,2,4,…）：用来证明"加 seed 缩不小由报告太少撑起来的区间"，不是通关手段。同一个数的 seed 重复多少次，半宽都不变。

## 模型误差

- 误差证书声明 `{ domain, aiRelativeError, referenceRelativeError, evidence }`，两个界都必须在 `[0, 1)`。
- 含误差的保守下界 = `lower · (1 − e_ai) / (1 + e_ref)`；只有它 ≥ `--gate` 才发 `near`，否则发 `below-gate-after-error`。
- 没有证书：`model-error-certificate` 恒 `UNTESTED`，主张最高只到 **in-model-only**，报告里不出现"伤害达标"这种话。
- 证书按域生效；域外读数不得借用域内证书。

## KPI

`--kpis` 文件：

```json
{"kpis":[{"id":"alignment","direction":"atLeast","toleranceKind":"absolute","tolerance":0.02},
         {"id":"idle","direction":"atMost","toleranceKind":"referenceRelative","tolerance":0.10}]}
```

- `direction` 必须显式写 `atLeast` / `atMost`，没有默认值：`atLeast` 取差值分布 5 % 分位，`atMost` 取 97.5 % 分位。
- `toleranceKind=referenceRelative` 的容差**在同一份重采样样本上**用该轮的参考均值重算，不把点估计的参考均值当零误差常数。
- 同一 `id` 声明两次、`kpis` 为空、方向拼错都是输入错误（退出码 2）：空声明证明不了任何事。

## 优效与多重校正

- 默认对所有战斗做 **Holm** 校正（按 p 升序，`p_adj = max(单调累积, (m−i)·p)`），不允许事后挑一个未校正的最小 p 值。
- 给 `--primary-fight` 时该战斗用自己的 p，其余战斗一律 `1.0`（不参与优效主张）；`--primary-fight` 不在结果里是输入错误。
- `exceed` 需要同时满足：校正后 `p < 0.05` 且该战斗的单侧下界**严格 > `--exceed`**（默认 1.00）。恰好等于 1.00 不算。
- 恰好全等的样本 p 值 = 1.0：一模一样不是优效证据。

## 主张等级

| 字段 | 取值 | 含义 |
|---|---|---|
| `damageGateClaim` | `below-gate` | 未取整下界 < 门槛 |
| | `in-model-only` | 下界过门但无误差证书：只在模型内成立 |
| | `near` | 下界过门且含误差的保守下界仍过门 |
| | `below-gate-after-error` | 无证书时过门，含误差后跌破门槛 |
| `superiorityClaim` | `not-established` / `exceed` | 见上 |
| `sealedDomainAvailable` | 恒 `false`（清单声明） | 现有 60 份都是 dev 可见数据 |

## 门禁

| id | 必守 | PASS 条件 |
|---|---|---|
| `manifest-schema` | 是 | 清单 `schema`/`version` 是 `brd-top20-manifest` / `1` |
| `paired-identity` | 是 | 无环境不符的配对，且全部 AI 行同一 `modelHash` |
| `report-clustering` | 是 | 聚类非空、每个聚类都有配对；重采样抽整份 report |
| `one-sided-quantile` | 是 | 单侧下界用 5 % 分位，与双侧 2.5 % 分开 |
| `unrounded-threshold` | 是 | 门槛与下界按未取整值比较 |
| `damage-lower-bound` | 是 | `lower ≥ --gate` |
| `multiplicity` | 是 | 要么 Holm 覆盖全部战斗，要么主战斗真的存在 |
| `kpi-declarations` | 是 | 声明非空且每条 KPI 都有判定（缺声明 = UNTESTED） |
| `model-error-certificate` | 否则可选 | 无证书 UNTESTED；有证书则要求证书下界过门 |
| `sealed-domain` | 否 | 清单 `sealedAvailable=false` → NOT-APPLICABLE |
| `thresholds-frozen` | 否 | 恒 UNTESTED：阈值仍是待锁定目标 |

## 排除原因

| `reason` | 触发 | 处置 |
|---|---|---|
| `not-in-manifest` | 结果里有清单没有的 parse | 记录，不参与任何统计 |
| `no-reference-side` | 缺人类观测轨迹行 | 排除；**不补 0、不猜** |
| `no-ai-side` | 缺 AI 多 seed 行 | 排除 |
| `environment-mismatch` | 两侧 / 某 seed 的 `environmentHash` 不同 | 排除并让 `paired-identity` 失败 |
| `party-term-missing` | `--party-weight≠0` 而参考侧或任一 AI seed 省略了 `dPartyDelta` | 排除；写 `"dPartyDelta":0` 不算省略 |
| `reference-nonpositive` | 参考值不 > 0 | 排除（比值无界） |
| `kpi-no-samples` | 该 KPI 没有任何两侧齐全的 parse | 记一条，KPI 判定为 `pass=false` |

## 设置回执与确定性

- `settingsHash` = SHA256（小写 hex）over `{schema, version, settings, inputs, damage, durationNormalized, fights, kpis, claims, gates, exclusions}` 的 camelCase 缩进 JSON；同一输入两次运行相同，改设置或改结果就变。
- 每个统计量一条**独立**随机流（`seed ^ FNV-1a("ratio|…"/"superiority|…"/"kpi|…")`）：多加一场战斗或一条 KPI 不会让别的统计量的区间跟着变。
- 无样本时区间是 `NaN`，序列化成字符串 `"NaN"`（命名浮点字面量），不是 0——读的人能一眼看出"没算出来"。
- 发布走 `<out>.staging` 再原子替换，中断不会留半份报告。

## 已知的未完成项

1. 阈值未冻结：`0.98 / 1.00 / 各 KPI 容差` 仍是 review 的目标，`thresholds-frozen` 保持 UNTESTED，等 R0.4 的冻结文档。
2. 没有模型误差证书：`/reports/data/top20-results.jsonl` 目前还不存在（需要一个 R1 之后的冻结模型打两份侧值），所以本命令在真实数据上尚未产出过认证读数；它的判据靠合成小样本验证。
3. `w_party` 未认证：主判据默认只算个人伤害；派对贡献要不要进主门、权重取多少仍未决定，本命令不允许中途换 `--party-weight` 而不换 `settingsHash`。
4. 有效样本量下限未预登记：`data audit` 的 `cluster-count-floor` 仍 UNTESTED，本命令的 bootstrap 只如实反映"报告太少"带来的宽度，不替它定门槛。
