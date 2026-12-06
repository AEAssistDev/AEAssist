# 相对门槛契约（brd-thresholds-v1）

定义参考侧相对门槛 JSON 的结构（`schema = "brd-thresholds-v1"`，`version = 1`，`formulaVersion = "brd-kpi-v2"`）、生成命令 `eval kpi-thresholds` 以及门禁消费规则 `eval kpi --thresholds=...`。

实现位置：
- 命令与生成：`acr/tools/AEAssist4.BardAI.Trainer/Commands/ThresholdsCommand.cs`、`Kpi/Thresholds/`
- 门禁消费：`acr/tools/AEAssist4.BardAI.Trainer/Kpi/Gate/BardKpiGate.cs`、`Commands/KpiGateThresholdsFile.cs`

## 产物路径与 CLI

| 产物 | 默认路径 | 入库 | 说明 |
|---|---|---|---|
| 工作副本 | `artifacts/reports/kpi/thresholds-<version>.json`（`--out`） | 否 | 单次生成输出 |
| 镜像副本 | `acr/config/thresholds-<version>.json`（`--config-out`） | 是 | 门禁默认读取，与工作副本同次写出、逐字节一致 |

```powershell
# 1. 汇总参考侧 3 个集（要求每集满 20 份）
dotnet Output/Tools/AEAssist4.BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-reference `
  --require-full --json=artifacts/reports/kpi/reference-all-20-v2.json

# 2. 生成相对门槛 JSON（不建世界，无需 --allow-research）
dotnet Output/Tools/AEAssist4.BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-thresholds `
  --summary=artifacts/reports/kpi/reference-all-20-v2.json --version=7.5 --generated-on=YYYY-MM-DD
```

| 选项 | 说明 |
|---|---|
| `--summary` | 必填，`brd-kpi-reference-summary` version 2 JSON |
| `--version` | 必填，仅允许 `[A-Za-z0-9._-]` |
| `--generated-on` | 必填，`YYYY-MM-DD`（不读取系统时钟） |
| `--sets` | 可选，默认汇总内全部集且保持顺序 |
| `--fight-map` | 可选，`<set>=<fight>` 逗号分隔，默认 `reference=lindwurm,reference-101=m1s,reference-102=m2s` |
| `--against` | 可选，与历史汇总或门槛仅在控制台输出对比，不修改输出 JSON |
| `--out` / `--config-out` | 可选，覆盖两个输出路径 |

退出码：`0` = 写出成功；`2` = 参数错误或输入校验失败（不支持 `--fail-below`）。

## 输入校验（不通过退出码 2）

- `schema == "brd-kpi-reference-summary"` 且 `version == 2`。
- `formulaHash == BardKpiCalculator.FormulaSurfaceHash()`。
- 每个 `n > 0` 的行必须包含 `values`、`values.Count == n`，且 `|mean - avg(values)| <= 1e-5`。
- `--sets` 指定的集必须存在于汇总且在 `--fight-map` 中有映射。

## JSON 结构

### 顶层字段

| 字段 | 类型 | 说明 |
|---|---|---|
| `schema` / `version` | `string` / `int` | `"brd-thresholds-v1"` / `1` |
| `gameVersion` / `generatedOn` | `string` | `--version` / `--generated-on` |
| `formulaVersion` / `formulaHash` | `string` | `"brd-kpi-v2"` / 公式面哈希 |
| `resolutionMs` / `minSamples` | `int` | `100` / `10` |
| `bootstrap` | `object` | `{ resamples: 10000, level: 0.95 }` |
| `fights[]` | `array` | 按集顺序排列的逐副本门槛 |

### `fights[]`、`metrics[]`、`perAction[]`

- `fights[]`：`fight`、`set`、`samples`、`status`（`measured` / `insufficient-samples`）、`metrics[]`、`perAction[]`。
- `metrics[]`：`id`、`direction`（`higher`/`lower`/`report`）、`unit`、`judge`、`n`、`r`、`min`、`max`、`ci95Low`、`ci95High`、`status`、`reason`。
- `perAction[]`：`metric`、`action`、`direction`、`unit`（该动作自身单位，如 `first-use-offset` 为 `ms`）、`judge`、`n`、`r`、`min`、`max`、`ci95Low`、`ci95High`、`status`、`reason`。

## 判定规则与状态机

1. **样本下限**：`n < 10` 时 `status = "insufficient-samples"`，`r`/`min`/`max`/`ci95Low`/`ci95High` 全为 `null`；`samples < 10` 的副本整体标为 `insufficient-samples`。
2. **状态优先级**：
   1. `direction == "report"` → `report-only`（`r = null`）
   2. `n == 0` 且 `untested > 0` → `untested`（`muse-gcds`、`control-blocked-gcds`）或 `masked`（参考侧缺输入）
   3. `n == 0` 且 `notApplicable > 0` → `not-applicable`
   4. `n < 10` → `insufficient-samples`
   5. 其余 → `measured`
3. **判定粒度（`BardThresholdsJudge`）**：
   - 全部 24 条代理 KPI 及逐动作行的 `judge` 均为 `"none"`（只输出诊断读数，不触发回归判红）。
   - 不可比动作 `heartbreak-shot`、`rain-of-death`（共用复唱组 9 且受诗心减 7500ms）保留读数，`judge = "none"` 并写入 `IncomparableActionReason`。
4. **Bootstrap**：对逐份 `values` 做 10000 次有放回重采样，使用 `BardDeterministicRandom`（SplitMix64，种子 `FNV-1a64(fight + "|" + metric + "|" + action?)`），nearest-rank 取 2.5% / 97.5% 分位。

## 门禁消费（`eval kpi`）

- 未传 `--thresholds` 时自动发现 `acr/config/thresholds-*.json`（须恰好存在 1 份，否则退出码 2）。
- 仅将与 `fights[].fight` 同名的场景与相对门槛对齐；合成场景记 `no-reference`。
- 相对门槛行按 `judge`（`metric` / `per-action` / `none`）与 `status == "measured"` 判定；以 `R` 的 95% CI 为回归界（`higher` 取 `ci95Low`，`lower` 取 `ci95High`）：劣于 `R` 但在 CI 内记 `below-mean`，超出 CI 记 `regression`。
- **硬项（`judge = "hard"`，全场景生效，不依赖门槛文件）**：
  - `control-violations <= 0`
  - `dot-uptime >= 0.95`（`DotBlocked` 场次跳过）
- `--fail-on-regression` 仅在出现 `regression` 或硬项失败时退出 `1`；默认只读退出 `0`。
- `--against`：旧文件为 summary v2 时输出两样本差值与 95% CI（`mode=two-sample`）；为 summary v1 或 thresholds JSON 时仅输出点差（`mode=no-samples`）。
