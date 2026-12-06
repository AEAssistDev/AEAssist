# Top20 计分与统计契约（brd-top20-score-v1）

`data score` 的机读输出与统计判定契约（`schema = "brd-top20-score-v1"`，`version = 1`）。实现位于 `acr/tools/AEAssist4.CombatRoutine.DataPipeline/Scoring/`（`Top20ScoreCommand`、`Top20ScoreCalculator`）。

## CLI 与退出码

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data score `
  --manifest=artifacts/reports/data/top20-audit.json `
  --results=artifacts/reports/data/top20-results.jsonl `
  --out=artifacts/reports/data/top20-score.json `
  --generated-on=YYYY-MM-DD --repetitions=10000 --seed=20261030
```

| 选项 | 说明 |
|---|---|
| `--results` | 必填，JSONL，每行对应一份 parse 在一侧的读数 |
| `--manifest` | 默认 `artifacts/reports/data/top20-audit.json`（仅接受 `brd-top20-manifest` v1） |
| `--out` | 默认 `artifacts/reports/data/top20-score.json` |
| `--generated-on` | 必填 `YYYY-MM-DD`（不读取系统时钟） |
| `--model-error` | 可选模型误差证书 JSON；省略时 `model-error-certificate` 为 `UNTESTED` |
| `--kpis` | 可选 KPI 声明 JSON；省略时 `kpi-declarations` 为 `UNTESTED`（必守门未通过，退 1） |
| `--party-weight` | 团辅增量权重（默认 `0`）；非 0 时缺 `dPartyDelta` 的配对被排除 |
| `--repetitions` | bootstrap 重复次数（`≥ 100`，默认 `10000`） |
| `--seed` | bootstrap 主种子（默认 `20261030`） |
| `--gate` / `--exceed` | 伤害门槛（默认 `0.98`）/ 优效阈值（默认 `1.00`） |
| `--primary-fight` | 可选预注册单一优效战斗名；指定时仅该战斗不做 Holm，其余战斗校正后 `p = 1.0` |

退出码：`0` = 必守门全 PASS；`1` = 存在必守门非 PASS（报告照写）；`2` = 参数或输入格式错误。仅读本地文件，不联网、不读凭据、不重算伤害。

## 输入格式（`--results` JSONL）

```json
{"parseId":"reference-101#03","side":"ai","seed":7,"environmentHash":"…","modelHash":"…","dPersonal":1234567.5,"dPartyDelta":0,"metrics":{"alignment":0.83,"idle":0.02}}
```

- `side` 仅允许 `"ai"` / `"reference"`；`reference` 强制 `seed = 0`，同 `parseId` 不允许重复 `reference` 或同号 `ai` seed。
- `dPersonal` 必填且有限；`dPartyDelta` 省略为 `null`（与显式 `0` 语义区分）。
- 结构缺项、类型错误或非有限数退出码 `2`。

## 统计口径

1. **主分（等权 ratio of means）**：
   - `V = dPersonal + partyWeight × dPartyDelta`
   - `R = (Σ A_i) / (Σ H_i)`，其中 `A_i` 为该 parse 的 AI 多 seed 均值，`H_i` 为参考侧值。
   - `durationNormalized` 先按 parse 时长归一再算比值，仅作敏感度指标。
2. **聚类配对 bootstrap**：
   - 重采样单位为整份 `reportGroup`，同 report 下的所有 parse 及 parse 内所有 seed 整体抽样。
   - 单侧 95% 下界取 **5% 分位**（nearest-rank），双侧 95% 区间取 **`[2.5%, 97.5%]`**。
   - `damage-lower-bound` 按未取整值比较 `lowerOneSided >= gate`。
   - `precision[]` 按每战斗 seed 阶梯（`1, 2, 4, ...` 及最小可用 seed 数）输出半宽。
3. **模型误差证书（`--model-error`）**：
   - 字段 `{ domain, aiRelativeError, referenceRelativeError, evidence }`，两误差界均须在 `[0, 1)`。
   - 保守下界：`certifiedLower = lowerOneSided × (1 − aiRelativeError) / (1 + referenceRelativeError)`。
4. **KPI 判定（`--kpis`）**：
   - 声明 `{ "kpis": [{ "id", "direction": "atLeast"|"atMost", "toleranceKind": "absolute"|"referenceRelative", "tolerance" }] }`；不可为空或重复 `id`。
   - `referenceRelative` 容差在每轮重采样样本上以当轮参考均值重算。
   - `atLeast` 取 `difference + tolerance` 的 5% 分位判定 `≥ 0`；`atMost` 取 `difference - tolerance` 的 97.5% 分位判定 `≤ 0`。
5. **优效与多重校正**：
   - 未指定 `--primary-fight` 时对全部战斗做 Holm 步降校正。
   - 优效成立（`exceed`）当且仅当校正后 `p < 0.05` 且该战斗 `lowerOneSided > exceed`（严格大于）。

## 主张等级（`claims`）

| 字段 | 取值 | 含义 |
|---|---|---|
| `damageGateClaim` | `below-gate` | 未取整下界 `< gate` |
| | `in-model-only` | 下界过门但无误差证书 |
| | `near` | 下界过门且含误差保守下界 `≥ gate` |
| | `below-gate-after-error` | 无误差下界过门但含误差后 `< gate` |
| `superiorityClaim` | `not-established` / `exceed` | 优效结论 |
| `sealedDomainAvailable` | 跟随清单 `sealedAvailable` | 当前恒为 `false` |

## 门禁清单

| `id` | 必守 | PASS 条件 |
|---|---|---|
| `manifest-schema` | 是 | 清单 `schema = "brd-top20-manifest"` 且 `version = 1` |
| `paired-identity` | 是 | 无 `environment-mismatch` 且全部 AI 行 `modelHash` 唯一 |
| `report-clustering` | 是 | 聚类非空且每聚类有配对 |
| `one-sided-quantile` | 是 | 单侧下界分位（5%）与双侧下界分位（2.5%）分离 |
| `unrounded-threshold` | 是 | 恒 PASS（按未取整值比较） |
| `damage-lower-bound` | 是 | `lowerOneSided >= gate` |
| `multiplicity` | 是 | Holm 覆盖全战斗或指定 `--primary-fight` 存在于配对中 |
| `kpi-declarations` | 是 | 提供 `--kpis` 时 `PASS`；缺失为 `UNTESTED` |
| `model-error-certificate` | 有证书时是 / 无证书时否 | 无证书 `UNTESTED`；有证书需 `certifiedLower >= gate` |
| `sealed-domain` | 否 | 清单 `sealedAvailable = false` 时 `NOT-APPLICABLE` |
| `thresholds-frozen` | 否 | 恒 `UNTESTED` |

## 排除原因与确定性

- 排除原因：`not-in-manifest`、`no-reference-side`、`no-ai-side`、`environment-mismatch`、`party-term-missing`、`reference-nonpositive`、`kpi-no-samples`。
- 每个统计量使用独立随机流 `seed ^ FNV-1a(key)`；无样本区间序列化为 `"NaN"`。
- `settingsHash` 对 `{ schema, version, settings, inputs, damage, durationNormalized, fights, kpis, claims, gates, exclusions }` 的 camelCase 缩进 JSON 取 SHA-256（小写 hex）；写入走 `<out>.staging` 原子替换。
