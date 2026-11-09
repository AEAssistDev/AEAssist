> 回答什么问题 / 读者 / 不回答什么：回答相对门槛文件的**机读形状**——`brd-thresholds-v1` 的字段、样本下限、判定粒度表、bootstrap 口径、`--against` 的两种分支、落盘路径与刷新流程；读者是改 `eval kpi-thresholds`、接 A7 判红、换一批参考 parse 的人。不回答指标定义与公式（见 [brd-kpi-v1.md](brd-kpi-v1.md)）、不回答「门槛为什么取相对值」（见 [ai-acr/evaluation.md](../ai-acr/evaluation.md) 的「相对门槛」）、不回答读数（见 [ai-acr/readings.md](../ai-acr/readings.md)）。

> 状态：v1。`schema = "brd-thresholds-v1"`、`version = 1`、`formulaVersion = "brd-kpi-v2"`（2026-11-09 起；此前为 `brd-kpi-v1`，旧门槛文件保留历史）。输入是 `brd-kpi-reference-summary` **version 2**（带逐份值）；产物是 A7 的 CI 只读的那一份，镜像进 `config/thresholds-<version>.json`。

# 一句话

参考侧三个集（各 20 条 parse）在同一公式下的均值 `R`、样本数与 95 % bootstrap 区间落成一份 JSON：A7 判「我们的读数不劣于同副本 top-20 均值」。**样本不足不出线**，**拿不到的事实不补 0**。

# 产物与路径

| 产物 | 路径 | 进 git | 用途 |
|---|---|---|---|
| 门槛 JSON（工作副本） | `artifacts/reports/kpi/thresholds-<version>.json`（`--out`） | 否 | 本次生成的证据，gitignored |
| 门槛 JSON（镜像） | `config/thresholds-<version>.json`（`--config-out`） | 是 | A7 的 CI 只读；与工作副本**逐字节相同** |

两份文件由同一次调用写同一段文本，所以字节相同不靠事后拷贝。`<version>` 只来自 `--version`（例如 `7.5`），不读墙钟、不猜游戏版本。

# 命令

```powershell
dotnet Output/Tools/AEAssist4.BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-reference `
  --require-full --json=artifacts/reports/kpi/reference-all-20-v2.json
dotnet Output/Tools/AEAssist4.BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-thresholds `
  --summary=artifacts/reports/kpi/reference-all-20-v2.json --version=7.5 --generated-on=2026-10-26
```

- `--summary` 必填：`brd-kpi-reference-summary` version 2。
- `--version` 必填：只做文件名与 JSON 的 `gameVersion`（字母 / 数字 / `.` / `_` / `-`）。
- `--generated-on` 必填：严格 `YYYY-MM-DD`，**不读墙钟**（否则两跑不逐字节相同）。
- `--sets` 可选：默认汇总里的全部集、顺序不变；集名必须在汇总里。
- `--fight-map` 可选：`<set>=<fight>` 逗号分隔；默认 `reference=lindwurm,reference-101=m1s,reference-102=m2s`（`lindwurm` = encounter 104；`m1s` / `m2s` 取自两份缓存 `fightName` 对 `Schedules/m1s.json` / `m2s.json`）。**集不在映射里当场抛**，不猜副本。
- `--against` 可选：旧汇总 / 旧 thresholds，**只打控制台**，数字不进这份 JSON（见下）。
- `--out` / `--config-out` 可选：默认见上表。不建世界、不碰机制 profile，所以不要 `--allow-research`；`--fail-below` 拒收（判红在 A7）。

# 输入校验（坏输入退出码 2）

| 检查 | 不过时 |
|---|---|
| `schema = brd-kpi-reference-summary` | `ArgumentException` |
| `version = 2` | `ArgumentException`（version 1 没有逐份值，不许拿聚合造样本） |
| `formulaHash` 等于当前 `BardKpiCalculator.FormulaSurfaceHash()` | `ArgumentException`（汇总不是当前构建算的） |
| 每个 `n > 0` 的行 `mean` 与 `values` 的均值差 ≤ `1e-5` | `InvalidDataException`（两份数据不同源） |
| 每个 `n > 0` 的行 `n = values.Count`、`values` 存在 | `InvalidDataException` |
| 有集 / 有 `--sets` 指定的集 | `ArgumentException` |

# 顶层字段

| 字段 | 类型 | 含义 |
|---|---|---|
| `schema` | string | 恒 `"brd-thresholds-v1"` |
| `version` | int | 恒 `1`（字段形状一变就升） |
| `gameVersion` | string | 来自 `--version` |
| `generatedOn` | string | 来自 `--generated-on`（`YYYY-MM-DD`） |
| `formulaVersion` | string | `"brd-kpi-v2"`，与 KPI 报告同一常量（旧文件可以是 `brd-kpi-v1`，按文件自身读取） |
| `formulaHash` | string | 与参考侧汇总 / 线上侧逐份报告同一个公式面哈希 |
| `resolutionMs` | int | 采样分辨率（100） |
| `minSamples` | int | 样本下限（10） |
| `bootstrap.resamples` | int | 重采样次数（10 000） |
| `bootstrap.level` | number | 置信水平（0.95） |
| `fights[]` | array | 逐副本，顺序 = `--sets` / 汇总的集顺序 |

# `fights[]`

| 字段 | 类型 | 含义 |
|---|---|---|
| `fight` | string | 副本 id（来自 `--fight-map`） |
| `set` | string | 参考集名 |
| `samples` | int | 该集 measured 的 parse 数 |
| `status` | string | `measured` / `insufficient-samples`（`samples < 10`） |
| `metrics[]` | array | 逐指标，顺序 = 契约指标顺序 |
| `perAction[]` | array | 逐指标 × 逐动作，顺序 = 指标顺序、动作键 ordinal |

## `metrics[]`

| 字段 | 类型 | 含义 |
|---|---|---|
| `id` | string | 契约指标 id（见 [brd-kpi-v1.md](brd-kpi-v1.md)） |
| `direction` | string | `higher` / `lower` / `report` |
| `unit` | string | 契约单位 |
| `judge` | string | `metric` / `per-action` / `none`（见下节） |
| `n` | int | 参与统计的样本数（= 汇总的 measured 数） |
| `r` | number? | 参考值 `R`（均值，6 位） |
| `min` / `max` | number? | 取汇总的 6 位值 |
| `ci95Low` / `ci95High` | number? | 逐份值的 bootstrap 区间（6 位） |
| `status` | string | `measured` / `insufficient-samples` / `masked` / `untested` / `not-applicable` / `report-only` |
| `reason` | string? | 非 `measured` 的固定原因；`measured` 为 `null` |

## `perAction[]`

| 字段 | 类型 | 含义 |
|---|---|---|
| `metric` | string | 父指标 id |
| `action` | string | 动作键（`BardActions` 的 `Key`） |
| `direction` | string | 与父指标一致 |
| `unit` | string | 取**该动作行自己的**单位，不一定等于父指标：`first-use-offset` 的指标行是 `count`（违规次数）、逐动作行是 `ms`（首发偏移毫秒）；其余指标两者相同 |
| `judge` | string | `per-action` / `none` |
| `n` / `r` / `min` / `max` / `ci95Low` / `ci95High` | int / number? | 与指标行同一套口径 |
| `status` | string | `measured` / `insufficient-samples` |
| `reason` | string? | 不可比动作的固定原因；其余为 `null` |

# 规则

## 样本下限

`n ≥ 10` 才出线（计划 A6 的 `explicit_rule`）。`n < 10` 时：

- 行的 `status = "insufficient-samples"`，`r` / `min` / `max` / `ci95Low` / `ci95High` **全部 `null`**——不许把 9 份的均值当门槛；
- `samples < 10` 的 fight 整份 `status = "insufficient-samples"`。

## 判定粒度（`judge`）

这张表是代码常量（`BardThresholdsJudge`），不从汇总推。

| 指标 | `judge` | 理由 |
|---|---|---|
| `burst-window-actions` / `own-buff-align-share` / `dot-uptime` / `dot-snapshot-net` | `metric` | 参考侧读数与世界的量同口径，直接按指标比 |
| `idle-free` / `idle-aligned` / `dot-clip-per-min` | `per-action` | 指标级读数会被「本场不该按的技能」占住（单体场次里的死亡箭雨），必须按动作比 |
| `empyreal-drift` / `first-use-offset` | `none` | 诊断线；[evaluation.md](../ai-acr/evaluation.md) 明确「不单独判红」。读数保留（`status = measured`、`r` / CI 照出），只是不进 A7 判红；首发起手差异噪声大，覆盖已由 `idle-free` / `idle-aligned` 承担 |
| 其余（掩码 / 只报 / 本就未测） | `none` | 没有可判的单一 `R` |

逐动作行的 `judge`：父指标是 `per-action` 且动作不在不可比清单 → `per-action`；否则 `none`。
所以 `first-use-offset` 的逐动作行（6 个动作）也是 `none`——**读数在，但不判红**。

## 不可比动作

`heartbreak-shot`（36975）与 `rain-of-death`（117）共用复唱组 9，且那一组每吃一次诗心就减 7 500 ms；参考侧逐动作独立重放、只用静态 15 s。两边的「满层等待」不是同一个量：

- **保留读数**（`r` / `min` / `max` / CI 照出）；
- `judge = "none"`；
- `reason` 写固定文案（`BardThresholdsJudge.IncomparableActionReason`）。

## 状态机（按此优先级）

1. `direction = "report"` → `report-only`、`r = null`（只报类没有单一门槛）。
2. `n = 0` 且 `untested > 0`：指标属于「**两侧都未测**」表（`muse-gcds` / `control-blocked-gcds`，世界与参考侧都没有观测面）→ `untested`；否则 → `masked`（参考侧拿不到输入，原因见 [brd-kpi-v1.md](brd-kpi-v1.md) 的掩码表）。
3. `n = 0` 且 `notApplicable > 0` → `not-applicable`。
4. `n < 10` → `insufficient-samples`。
5. 其余 → `measured`。

有样本时 `measured` 优先：部分 parse 的 `notApplicable` 计数不改变一份已出线的门槛（`n` 只数 measured）。
**`untested` 不是 `masked`**：前者两侧都不可测，后者只是参考侧拿不到；两者各有固定原因，A7 都跳过。

## 单侧

只判「不劣于均值」：空转类 `our ≤ R`，其余 `our ≥ R`；比均值更好不额外加分。`direction` 原样落盘，A7 按它选比较方向。

# bootstrap

- **只对逐份值有放回重采样**（`metrics[].values` / `perAction[].values`），不从 `mean` / 分位数造样本。
- 每行 10 000 次重采样取均值；95 % 区间用 nearest-rank 取 2.5 % / 97.5 %。
- 随机流是自带的 SplitMix64（`BardDeterministicRandom`），**不用 `System.Random`**：它的实现跨 .NET 版本可以变，CI 会跟着漂。
- 种子由行键派生：`FNV-1a64(fight + "|" + metric + "|" + action?)`。所以指标行顺序变了、只跑一部分集或换一次运行，同一行的区间逐位相同。

# A7 怎么消费

`eval kpi --thresholds=<path>`（只读，恒退出 0）与 `--fail-on-regression`（任一回归退出 1）读这一份：

| 字段 | A7 怎么用 |
|---|---|
| `fights[].fight` | 只有 scenario 名与它**同名**才比（`config/thresholds-7.5.json` 有 `lindwurm` / `m1s` / `m2s` 三份，配 `--suite=reference` 才能三份都判；`--suite=selection` 里只有 `lindwurm` 同名）；其余场景打 `no-reference`，不判 |
| `judge` | 粒度：`metric` 用报告 `metrics[]` 同 id 的值；`per-action` 用报告 `perAction[]` 同 `metric + action` 的值；`none` 跳过（逐条打印 `skip`） |
| `status` | 门槛行 `status ≠ measured` 跳过（`masked` / `untested` / 样本不足 / 只报 / 不适用）；报告行 `status ≠ measured` 也跳过（掩码 / 未测） |
| `direction` | 单侧：`lower` 要 `ours ≤ R`，`higher` 要 `ours ≥ R`，相等通过；`report` 不判（跳过，`reason = direction-report`） |
| `R` / `ci95Low` / `ci95High` | **判定界取 `R` 的 95 % CI**：比 `R` 差但仍在 CI 内 → `BELOW-MEAN`（只报不判红）；超出 CI → `REGRESSION`（真回归）。`higher` 的回归界是 `ci95Low`，`lower` 的回归界是 `ci95High`。CI 为 null 时退回点比并在行上标 `ci-null` |
| `n` | `n < 10` 的门槛行本来就落成 `insufficient-samples`，A7 自然跳过 |
| `perAction[]` | 报告里没有那一行 → 打 `missing`（不算回归，提示人工看，例如某个动作一场都没按） |

- **硬项不从本文件读**（任何 scenario 都判）：`control-violations > 0`、`dot-uptime < 0.95`；该场 `DotBlocked` 为真时不判 DoT 断档。硬项行在控制台里 `judge = hard`；硬项没有 CI，按固定线点比。
- 阈值来源：`--thresholds=<path>` 显式给；不给就发现仓库 `config/thresholds-*.json`，**恰好一份才用**（0 份 / 多份 → 退出码 2）。
- `--fail-on-regression` 只在有 `regression` 行或硬项失败时退出 1；`BELOW-MEAN` **不触发**；**只读阶段 CI 不带它**（B6 通过前世界未过保真度）。
- 文件坏（JSON / schema / 版本 / `formulaHash` 与当前 `BardKpiCalculator` 不符 / `fights` 为空或含 null / 行里 `metrics` 或 `perAction` 为 null）→ 退出码 2，不把阈值当读数用。
- 汇总行：`gate rows=N pass=… below-mean=… regression=… skip=… no-reference=… missing=… mode=read-only|fail-on-regression`。**计数按行**：硬项与相对门槛各占一行，`dot-uptime` 会各出现一次（硬项 + 相对门槛）；`missing` 不并入 `skip`。

# `--against`（只打控制台）

| 旧文件 | 分支 | 输出 |
|---|---|---|
| 汇总 version 2（有逐份值） | `two-sample` | 每行 `diff = r_new − r_old` 与两样本均值差的 95 % CI |
| 汇总 version 1（只有聚合） | `no-samples` | 点差；`ci95=n/a`（没有样本可重采样） |
| thresholds JSON（只有聚合） | `no-samples` | 点差；`ci95=n/a` |

最后一行 `against-rows=<打印行数> skipped=<任一侧缺行或被判丢的行数> mode=<分支>`。`--against` 不改门槛 JSON、不改 `config/`——数字要进文档就手抄。

# 刷新流程

1. `eval kpi-reference --require-full --json=artifacts/reports/kpi/reference-all-20-v2.json`（新一批 parse 就重跑；`--require-full` 保证三个集都 20/20）。
2. `eval kpi-thresholds --summary=<上面那份> --version=<game version> --generated-on=<YYYY-MM-DD>`。
3. 检查 `config/thresholds-<version>.json` 与工作副本逐字节相同（同一次调用自动满足）。
4. A7 只读 `config/thresholds-<version>.json`；换版本 = 新文件，不覆盖旧版本的门槛。

# 退出码

| 码 | 含义 |
|---|---|
| 0 | 门槛已落盘（两个路径） |
| 2 | 参数 / 输入坏：缺必填项、`--generated-on` 格式错、summary 不是 version 2、`formulaHash` 不符、`values` 与 `mean` 不同源、集不在汇总或映射里、`--against` 的 schema 不认识 |
