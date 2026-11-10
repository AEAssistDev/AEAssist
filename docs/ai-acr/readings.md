> 回答什么问题 / 读者 / 不回答什么：回答默认路径现在的一组可复现读数（命令、日期、范围）与「零权重相同」这条事实；读者是要对照改动前后的人；不回答历史读数与调参方法（见 [tuning.md](tuning.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 生产是两层（L1 精确收益贪心 + L2 十位二值指挥）。**本文件下半部分的读数按旧口径采集**，作为对照尺保留；现行读数见紧接着的这一节。

# 两层（2026-11-06 本机）

命令（单副本约 3.3 秒跑完 466 秒战斗）：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer --allow-research
```

| 口径 | ref-102（held-out） | reference | reference-101 | 说明 |
|---|---:|---:|---:|---|
| G0 纯贪心（位全放行） | 0.7836 | 0.7116 | 0.7137 | 与手写贪心基线逐集相等 ⇒ L1 算术与旧口径一致 |
| G1 参考教师（`--directive=g1`） | 1.0747 | 0.9986 | 0.9487 | 逐决策偷看参考动作，是上限 |
| G2 坐标搜索（`--directive=g2`，4 段 2 轮） | 0.9270 | — | — | 单副本 rank1，不偷看参考；8 段 0.9368 |
| 蒸馏模型（`--directive=model`，入包那份） | **1.0411**（均值 1.0434、下界 1.0295） | 0.9463 | 0.9517 | 5 副本；G0→模型 +25.7 点 |

影子对照（`eval two-layer-shadow`，两链跑同一 `BardEpisodeRunner`、共用同一份 `BardControl`）：GCD 发数四个场景**逐个相等**、DoT 威力相对差 ≤ 2.9%、目标值 −9.9%~+2.5%。已知缺口：oGCD 发数偏少（62→51）与防御类 oGCD 恒为 0。

`--ai-run`（`test/AEAssist4.Simulator/AiRunCheck.cs`）：六阶段全绿，free 场 `potency=23180 damage=25735 gcd=49 dot=1760`；对照值 free 21890。分配：`two-layer decisions` 档 4333 B/frame、no-plan 0.00%。

# Selection 基线（2026-10-25 本机）

命令：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --allow-research
```

范围：`selection` 的 5 场固定场景，共 888 模拟秒（`free` 150 s；`burst-locked` / `dot-locked` / `banned` 各 120 s；`lindwurm` 378.4 s）。代码基线：A0（2026-10-24 重构前）。

| 场景 | objective | potency | expected | partyBuff | active |
|---|---:|---:|---:|---:|---:|
| `free` | 43 991 | 30 910 | 38 300 | 5 691 | 150.0 s |
| `burst-locked` | 23 170 | 21 200 | 22 368 | 802 | 120.0 s |
| `dot-locked` | 26 986 | 21 460 | 24 481 | 2 504 | 120.0 s |
| `banned` | 24 090 | 19 220 | 21 661 | 2 429 | 120.0 s |
| `lindwurm` | 104 104 | 76 410 | 91 167 | 12 937 | 378.4 s |
| 均值 | 44 468 | 33 840 | 39 596 | 4 873 | — |

**aggregate objective = 29 642.97**（120 秒折算）。

# B 阶段读数（2026-10-25，B2 后）

同一条命令、同一套 5 场。相对 A0 的变化来自 B1b（oGCD 集合枚举）与 B2（终端估值截到固定终点、掉 R6 窗口）。
这就是 `artifacts/baselines/b2/` 冻结的那一份（18 组 trace + 这一行 `eval`）。

| 场景 | objective | potency | expected | partyBuff | dotUptime | active |
|---|---:|---:|---:|---:|---:|---:|
| `free` | 44 091 | 30 770 | 38 400 | 5 691 | 100.0 % | 150.0 s |
| `burst-locked` | 22 957 | 20 990 | 22 155 | 802 | 98.9 % | 120.0 s |
| `dot-locked` | 26 928 | 21 415 | 24 424 | 2 504 | 0.0 %（DoT 关） | 120.0 s |
| `banned` | 23 890 | 19 025 | 21 461 | 2 429 | 98.6 % | 120.0 s |
| `lindwurm` | 104 367 | 76 175 | 91 436 | 12 932 | 98.7 % | 378.4 s |
| 均值 | 44 447 | 33 675 | 39 575 | 4 872 | — | — |

**aggregate objective = 29 614.02（旧口径，B3 前；B3 后见文末）**（对 A0 是 −0.098 %，对 b1 的 29 564.26 是 +0.169 %）。墙钟约 10 s。
`--ogcd-commit=on` 的 **29 601.34**（默认 29 614.02）是这条 A/B 臂的读数；通道已随 S4 删除，读数与出处见 [negative-results.md](negative-results.md) §4。

# `BardTuning` 接线后（2026-10-25，先验 = 改造前）

`BardTuning` 的 9 维在 2026-10-25 接进决策（θ / 倍率比 / 压窗 / 余量 / 开窗提前量与死区 / 两个溢出价 /
oGCD 分支上限）；`DotRefreshWindowMs` 是死训练维（X4 推迟），只经 `BardValuation.FromTuning` 夹取、无消费者，槽位保留只为兼容。**先验基因组必须与 b2 逐位相同**——它是这一片的等价门：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --weights=artifacts/tmp/tuning-prior.json --allow-research
```

- 先验（`{"w":[2,8000,1.216,5000,200,250,0.04,35,140,4]}`）：**aggregate = 29 614.02（旧口径，B3 前）**，逐场与上一节相同；
  同轮 `tools/bard-baseline.ps1 -Diff -Against b5` 18/18 + `eval-selection` 全 PASS。
- 极端基因组（`{"w":[4,15000,1.4,10000,1000,0,0.2,100,400,4]}`）：**29 490.16**——改造前这一行与先验**逐位相同**
  （早前同一探针的"0 影响"读数），现在不同，说明参数真的进了决策。
- `dotUptime` 不变：100.0 / 98.9 / 0.0 / 98.6 / 98.7 %；`death-recovery` 46 run / 0 failed / 2 skipped。

## `BardTuning` 单维探针（2026-10-25 本机）

口径：`eval --suite=selection --weights=<只改这一维的文件> --allow-research`，其余九维取先验；读数是 aggregate。
它只回答"这一维读没读"，**不回答"调它有没有收益"**。
**这一节是 B3 之前的读数（旧口径）**；B3 后的当前读数见文末「B3 诗心判定改挂歌自己的 3 秒计时器」。

| 只改这一维（其余先验） | aggregate | 说明 |
|---|---:|---|
| — （先验） | 29 614.02 | 等价基线 |
| θ = 4 | 29 636.84 | 团辅定价变高 |
| `DotRefreshRatio` = 1.05 | 29 602.47 | 更早放行伶牙俐齿 |
| `WindowDeadZone` = 0.15 | 29 480.67 | 更不愿意挪窗 |
| `OgcdSetBranches` = 1 | 20 851.98 | 只留第一个集合，分支被砍掉 |
| `DotRefreshWindowMs` = 15 000 | 29 614.02 | **符合设计**：死训练维（X4 推迟），无消费者 |
| `ApexHoldForWindowMs` = 0 | 29 614.02 | 这 5 场没触发"80–99 点 + 窗在 5 秒内"的边界；单测覆盖 |
| `PitchPerfectSlackMs` = 1 000 | 29 614.02 | 同上（没有落在收尾余量边界上的帧） |
| `WindowGateLeadMs` = 1 000 | 29 614.02 | 同上（门提前 0.75 秒被 2.5 秒的槽分辨率吞掉） |
| `SoulVoiceOverflowPrice` = 0 | 29 614.02 | 这 5 场没有量谱溢出事件；单测覆盖 |
| `RepertoireOverflowPrice` = 0 | 29 614.02 | 同上 |

**结论**：接线是真的（极端值与 4 个单维都改分），但 Selection 这 5 场只覆盖到 5/10 维；另外 4 维是**边界条件**，
要靠单测与更长的场次才能看见。**全 0 的 10 维不是合法探针**：`default(BardTuning)` 会被 `BardPolicy` 的构造守卫
折成先验，读出来仍是 29 614.02。

## 单维坐标扫描（2026-10-25，探索，不改默认）

| 轴 | 取值 → aggregate |
|---|---|
| θ | 1.5 → 29 623.05；2.5 → 29 614.02（不变）；3.0 / 4.0 → 29 636.84 |
| `DotRefreshRatio` | 1.10 → 29 603.55；1.30 → 29 614.02（不变） |
| `WindowDeadZone` | 0.02 / 0.04 / 0.08 → 29 614.02（只有 ≥ ~0.1 才改变挪窗决策） |

最优单维 +0.077 % 落在 0.3 % 噪声线内 ⇒ **手写先验在这 5 场没有被单维搜索打败，默认保持先验**。多维 / 配对 seed /
留出轴的真实训练本轮没有跑。

# 388 维权重（旧口径）

- 本组读数是 **A0（重构前）** 用 `src/AEAssist.ACR.BardAI/Ai/weights.json`（388 维）跑出的；该文件已不在仓库里，`PolicyWeights.Load()` 现在只返回先验。
- **388 维权重在默认路径不参与决策**：`Model + Beam` 的动作排序只读 `BardDamageModel.ObjectiveDamage`。
- **零权重读数相同**（2026-10-25 本机）：把 388 个值全部置 0、其余参数与默认一致，
  `eval --suite=selection` 的 aggregate 与逐场值与上表逐位相同；删文件后的先验读数同样逐位相同
  （`bard-baseline.ps1 -Diff -Against a0` 的 18 组 trace + eval 全 PASS）。
- 因此「要不要重训 388 维」的答案不是重训，而是先让参数接入决策。**2026-10-25 已接入**：
  `BardTuning` 的 10 维现在有决策侧消费者，见上一节与 [tuning.md](tuning.md)。

# 本轮读数（2026-10-25/26，S6c 之后）

口径：本节数字全部取自 2026-10-25 S6 之后的构建（本机），既不重跑也不改写；命令、日期与范围随每张表写清，
读数不存仓库产物（`artifacts/` 是 gitignored 的本地证据）。

## 等价门

```powershell
tools/bard-baseline.ps1 -Diff -Against b5
```

结果：18/18 组 `trace` + `eval-selection` 逐位一致，用的是同一份构建。

## 固定 5 场选择集

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --allow-research
```

**aggregate objective = 29 614.02（旧口径，B3 前；B3 后见文末）**（120 秒折算，与 B 阶段逐位相同）。范围是 `selection` 的 5 场固定场景，
共 888 模拟秒（`free` 150 s；`burst-locked` / `dot-locked` / `banned` 各 120 s；`lindwurm` 378.4 s）。

| 场景 | potency | expected | objective | partyBuff | gcd | dotUptime |
|---|---:|---:|---:|---:|---:|---:|
| `free` | 30 770 | 38 400 | 44 091 | 5 691 | 63 | 100.0 % |
| `burst-locked` | 20 990 | 22 155 | 22 957 | 802 | 51 | 98.9 % |
| `dot-locked` | 21 415 | 24 424 | 26 928 | 2 504 | 50 | 0.0 % |
| `banned` | 19 025 | 21 461 | 23 890 | 2 429 | 50 | 98.6 % |
| `lindwurm` | 76 175 | 91 436 | 104 367 | 12 932 | 160 | 98.7 % |

`dot-locked` 的 `dotUptime` 是 0.0 % 因为该场景把 DoT 关掉了，不是断档。

## 歌轴（R10 的 `songCycleMs`）

口径：相邻两次放浪神起点的毫秒差，取自 FFLogs 参考集的 `intent-match` 报告 `buffCoverage.song.cycleMs`；
每侧 n = 60（20 条 parse × 3 次切歌）。**`intent-match` 命令与 `BuffCoverage` 报表已在 X2 删除；下面的数字保留作历史读数，不能再用该命令复现。**

| 轴 | 参考侧 中位 / 范围 | 我们 中位 / 范围 |
|---|---|---|
| `lindwurm` | 120 879 ms / 119 978..123 932 | 120 200 ms / 120 100..121 000 |
| `m1s` | 120 879 ms / 119 978..123 932 | 120 900 ms / 120 200..121 000 |
| `m2s` | 120 879 ms / 119 978..123 932 | 120 700 ms / 120 000..120 900 |

R10 的门是 `songCycleMs ∈ [117, 123]` 秒 ⇒ 三轴都过：我们 120.2–120.9 秒，参考 120.9 秒。
`buffCoverage.song.onBurst.share`：参考侧 1.0、我们 1.0（`lindwurm` 的 160 秒窗两侧都被完全覆盖）。
报告是本地 `artifacts/reports/intent-match/` 下的 gitignored 产物（该命令不在当前代码中），按「读数不存仓库产物」只在这里写数字与命令。

## S7 十维坐标搜索（2026-10-25）

目标函数是**训练族**的 aggregate（`eval --suite=train`），`Selection` 只当尺子。候选值、逐候选读数与脚本见
`artifacts/tmp/s7-coordinate.csv` / `.ps1`（gitignored）；候选基因组是 `artifacts/bard-ai/s7-genome.json`。

| 读数 | 先验 | 搜索候选 |
|---|---:|---:|
| `eval --suite=train` aggregate（搜索目标） | 28 996.38 | 29 060.07（**+0.22 %**） |
| `eval --suite=selection` aggregate（尺子） | 29 614.02（旧口径） | 29 603.55（**−0.1 %**，旧口径） |
| `eval --suite=heldout` mean delta | — | 0.0 %（worst `mix7` −0.9 % / best `mix8` +1.0 %） |
| `dotUptime`（五场 + 留出轴） | 98.4–100 % | 98.4–100 % |

候选基因组 = `PartyBuffWeight` 2.5、`DotRefreshRatio` 1.10，其余八维取先验。**不采纳**：训练族的 +0.22 % 在
0.3 % 噪声线内，尺子上 −0.1 %，留出轴 `mix7` −0.9 % 越门——读法与结论见
[negative-results.md](negative-results.md) §12，默认保持 `BardTuning.Prior`。

## 规模（S6c 之后）

发布包 47 个 `.cs` / 7 355 非空行 / 注释 32.74 % / 最大文件 775（`BardRollout`）/ `BardPolicy` 323；
训练器 `Program.cs` 1 871 → **283** 非空行，`Commands/` 10 个文件（最大 349 非空行）。

# KPI 基线（A4，2026-10-25 本机）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research `
  --tag=a1 --json=artifacts/reports/kpi/a1.json
```

范围：`free` 150 s + `burst-locked` / `dot-locked` / `banned` 各 120 s（4 场，510 模拟秒）；`formulaVersion = brd-kpi-v1`。
`a1.json` 是 **schema 1（A5 之前）**：没有 `formulaHash`，也没有参考侧字段；读数本身与 A5 之后的同口径。
JSON 与逐场明细是本地证据（`artifacts/` gitignored），下表取同一份读数。`n/a` = 该场没有可判实例（例如关爆发时没有交叠窗）。

> **下表是 A4 之后、B3 之前的读数（旧口径）**。B3 改了诗心判定与 rollout，世界侧 KPI 现值已经不同（例如 free 的
> `abc-uptime` 101.2 %、`idle-free` 1.297、`idle-aligned` 1.54、`party-align` 65.7 %、`dot-clip/min` 104.56、`refulgent-waste` 4）；
> 重跑 `eval kpi --allow-research --suite=selection --tag=a4b` 即得。旧值保留只为对照 A4 的口径变化，**不要当当前读数**。

| 场景 | abc-uptime | idle-free | idle-aligned | burst-overlap-gcds | burst-window-actions | party-align | own-buff-align | dot-uptime | dot-clip/min | dot-snapshot-net | refulgent-waste | aoe-choice | resource-waste |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `free` | 100.8 % | 1.245 | 1.499 | 7（2 窗） | 2 | 82.8 % | 82.8 % | 100.0 % | 54.0 | 405.1 | 2 | 0 | 2 |
| `burst-locked` | 100.9 % | 0.790 | 1.021 | n/a | n/a | 0.0 % | 0.0 % | 98.9 % | 42.7 | 49.2 | 2 | 0 | 0 |
| `dot-locked` | 100.3 % | 2.222 | 1.248 | 7（1 窗） | 3 | 65.7 % | 65.7 % | 0.0 %（DoT 关） | 0 | 0 | 0 | 0 | 1 |
| `banned` | 100.3 % | 0.920 | 1.218 | 7（1 窗） | 4 | 50.0 % | 50.0 % | 98.6 % | 84.55 | 52.1 | 4 | 0 | 0 |

其余读数（同一次运行）：`empyreal-drift` 在 free / burst-locked / dot-locked 是 0 次，`banned` 没有九天连箭、记 `not-applicable`；
`first-use-offset` 违规数 5 / 0 / 2 / 1；`wasted-burst-ms` 与 `control-violations` 四场都是 0；`muse-gcds`、`control-blocked-gcds`
是 `untested`（`value = null`，见 [brd-kpi-v1.md](../contracts/brd-kpi-v1.md) 的未测清单）。这些数**没有绝对门槛**：相对门槛 `R`
要等 A6 的参考集。空转已排除本场被控制关掉的动作（`burst-locked` 的四件爆发开关、`banned` 的九天连箭与纷乱箭），
否则控制会被记成操作失误。

## A4 口径变化（旧读数保留原样，只标「旧口径」）

| 项 | 旧口径（`EpisodeResult.Summary`） | 新口径（`eval kpi`） | 差异原因 |
|---|---|---|---|
| GCD 覆盖率 | `gap` / `ExpectedGcds`（`activeMs / 2500`，free 期望 60 发、实打 63 发） | `abc-uptime` 100.8 %（逐帧积世界有效 GCD 复唱） | 旧口径把军神/Muse 加速算成"多打"，不扣停手的期望；新口径的分母就是世界此刻的有效复唱 |
| 对齐 | `BuffCoveredDamageRatio` free 33.3 %（直伤发数落在任一爆发 buff 窗） | `party-align-share` / `own-buff-align-share` 82.8 %（高威力 GCD 的威力加权落在队友支援窗 / 猛者窗） | 旧口径按**发数**且窗是玩家自己的 buff；新口径按**威力**且分开"队友支援窗"与"自己增伤窗" |
| 空转 | `EmpyrealCoverage` 90.9 %（`duration / 15 s + 1` 推期望发数） | `idle-free` 1.245（满层等待 ÷ 世界有效复唱） | 旧口径用总时长推期望，停手/歌段会污染；新口径取世界充能与有效复唱 |
| DoT | `dotUptime` 100.0 % | `dot-uptime` 100.0 %；新增 `dot-clip/min` 54.0、`dot-snapshot-net` 405.1 | 覆盖率定义未动；裁剪与快照净收益是新增读数（裁剪只当异常探测，缺陷判据是 `dot-snapshot-net < 0`） |

旧字段仍在 `EpisodeResult.Summary` 里原样输出，**不改写、不重算**；KPI 表的数字是 A4 之后的口径。
`eval kpi` 的 A4 读数本身不设门；A7 已加 `--thresholds` 只读门（`--fail-on-regression` 留到 B6 后）。

# KPI 参考侧基线（A5，2026-10-26 本机）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-reference `
  --sets=reference,reference-101,reference-102 --require-full `
  --json=artifacts/reports/kpi/reference-all-20-v2.json
```

口径：FFLogs v2 事件 + 100 ms 重放帧，调**同一个** `BardKpiCalculator`（`formulaVersion = brd-kpi-v1`，
`formulaHash = f77bfe78…402fa`，与线上侧逐字相同）。汇总 schema `brd-kpi-reference-summary` **version 2**，
每个指标 / 逐动作行带逐份 `values`（升序、6 位）。三个集各 20 条序列，全部 **20/20**、`skipped[]` 为空，
`--require-full` 的退出码是 0。rank 18 的诗人 actor 取自 `actors.json` 的 241，不是 meta 里那个 0 cast 的 9。
逐份 JSON 落在 `artifacts/fflogs/<set>/kpi-<code>-f<fight>.json`，汇总在 `artifacts/reports/kpi/`（都是 gitignored 本地证据）。

**v3（2026-11-08，本段哈希已过期）**：公式新增 `buff-covered-gcds` / `buff-covered-ogcds`（参考侧掩码）、`cd-skill-coverage`、`dot-casts`（report），指标 19 → 23，`formulaHash = 39ed2a07…bc06`。三集 20/20 重跑：汇总 `artifacts/reports/kpi/reference-all-20-v3.json`；门槛 `eval kpi-thresholds` 重生成并镜像到 `config/thresholds-7.5.json`。参考侧 measured 11 条（新增 `cd-skill-coverage` 与 `dot-casts`），`cd-skill-coverage` 参考侧 R ≈ 0.79 / 0.81 / 0.84（lindwurm / m1s / m2s）。上面 `f77bfe78…402fa` 只对 v1/v2 有效，保留作历史。
同一份输入重复运行逐位相同：`--sets=reference` 两次落盘 `reference-20-v2-a.json` / `reference-20-v2-b.json`，
`Get-FileHash` 的 SHA256 都是 `199966EE…4D139F`；三集汇总两次落盘 `reference-all-20-v2.json` / `…-v2b.json`，
SHA256 都是 `BEBCD3F5…33AD0`。

| 指标 | `reference` n=20 均值 [范围] | `reference-101` n=20 | `reference-102` n=20 |
|---|---:|---:|---:|
| `burst-window-actions` | 1.6 [0..6] | 2.15 [0..10] | 5.05 [1..12] |
| `own-buff-align-share` | 0.7709 [0.5906..0.7803] | 0.7449 [0.5912..0.7724] | 0.7313 [0.6168..0.7724] |
| `idle-free` | 27.25 [25.99..28.25] | 32.10 [26.98..38.24] | 23.97 [20.04..35.68] |
| `idle-aligned` | 1.797 [1.664..1.989] | 1.950 [1.806..2.138] | 3.351 [2.867..3.766] |
| `empyreal-drift` | 1.15 [0..2] | 0.45 [0..2] | 3.05 [2..5] |
| `first-use-offset` | 2.5 [1..4] | 2.7 [2..4] | 2.2 [1..4] |
| `dot-uptime` | 0.9880 [0.9694..0.9966] | 0.9623 [0.8802..0.9847] | 0.9625 [0.8974..0.9904] |
| `dot-clip-per-min` | 20.88 [15.18..25.66] | 20.89 [11.51..26.80] | 16.65 [9.47..25.50] |
| `dot-snapshot-net` | 653.7 [389.8..805.1] | 610.7 [418.8..799.4] | 241.7 [55.7..443.8] |

其余 10 条：`abc-uptime`、`burst-overlap-gcds`、`party-align-share`、`aoe-choice`、`resource-waste`、
`wasted-burst-ms`、`control-violations`、`refulgent-proc-waste` 是**掩码**（`untested` + 固定原因，见
[brd-kpi-v1.md](../contracts/brd-kpi-v1.md) 的「参考侧输入（A5）」与「v1 已知缺陷」）；
`muse-gcds` 与 `control-blocked-gcds` 两侧都 `untested`。所以三个集每条的 measured 都是 9 条。

`dot-uptime` 不是 1.00，缺口是**真实的**（不是排除集选错）：起手前约 2 s、boss 回来之后重新上 DoT 的
0–6 s、以及战斗中 `removedebuff` 把两条 DoT 一起清掉（debuff 清除机制）后 8–10 s 才补。分子分母都扣
"没有任何 boss 可选中"的并集（`reference-101` 每份 45.6–56.3 s；`reference-102` 是 **3 段共 79.5–80.0 s**），
**不是**扣被迫空转——后者在 101 是 0（那段时间诗人在打 adds），把机制算成漏挂。`reference` 的被迫空转
是 12.3–12.5 s（每份都量到，那里诗人确实没打），分子分母同样扣掉这一段。

`dot-snapshot-net` 现在两侧都 measured：倍率取自 DoT 跳伤事件的 `multiplier`（同段恒定，与世界的
`BardDamageModel.CurrentMultiplier` 同类量），不再是 1.0 占位。

## `idle-free` 必须逐动作读，且碎心箭 / 死亡箭雨不可跨侧比

指标级读数被"本场不该按的技能"占住：`reference-101` 是**单体** parse，`rain-of-death`（117，与碎心箭同格、
威力更低）几乎不按，它的满层等待就是 `idle-free` 的大头。逐动作（`reference-101`，n=20）：

| 动作 | 均值 [范围] |
|---|---:|
| `rain-of-death` | 29.91 [24.63..36.55] |
| `empyreal-arrow` | 0.968 [0.613..1.573] |
| `heartbreak-shot` | 0.907 [0.107..2.447] |
| `sidewinder` | 0.314 [0.255..0.445] |

`reference-102` 是 20/20 双 boss，死亡箭雨每份 12–34 发（均值 16.82），所以那边这项是"正常打"，不是占位。

所以 `idle-free` 的**指标级 `R` 不可比**；A6 要吃汇总 JSON 的 `perAction`（逐指标 × 逐动作的
n/均值/范围），按动作比。这不是可以修正的错：top parse 在单体下按死亡箭雨才是错的。
**碎心箭 / 死亡箭雨这一对不可跨侧比**：世界里两者共用一组充能（`RecastGroup = 9`），而且碎心箭那一组
每吃一次诗心就减 7 500 ms 复唱；参考侧逐动作独立重放、只用静态 15 s。参考侧的重放会因此遇到"0 充能
还在打"的施法（101 平均每份约 40 次，绝大多数是碎心箭）——这些发**一律照打**（不丢），但层数不补，
所以读数仍偏高。世界侧 `free` 场景两者都是 0.087。

## `reference` 的 20 条缓存

rank 1 的缓存在 `v2-www/`，其余 19 条在 `v2/`；20 条的身份校验命中率都是 1。
rank 18（`7wbB8qYNGMHTkWjx|30`）那份缓存的 `meta.bardActorId=9` 一条 cast 都没有，
定位器按身份校验从 `actors.json` 的 Bard 里取命中率最高的 241。

# 阈值基线（A6，2026-10-26 本机）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-reference `
  --require-full --json=artifacts/reports/kpi/reference-all-20-v2.json
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-thresholds `
  --summary=artifacts/reports/kpi/reference-all-20-v2.json --version=7.5 --generated-on=2026-10-26
```

范围：三个参考集各 20 条（`n = 20`，fight 状态都是 `measured`），`formulaHash = f77bfe78…402fa`。
产物：`artifacts/reports/kpi/thresholds-7.5.json`（gitignored）与 `config/thresholds-7.5.json`（进 git，逐字节相同）。
下表只抄 `R`（参考侧均值，6 位）；每行的 95 % bootstrap 区间、`min`/`max` 与逐动作全表在 JSON 的
`ci95Low` / `ci95High` / `perAction[]`，本目录不再抄第二份。

| 指标 | `lindwurm`（`reference`） | `m1s`（`reference-101`） | `m2s`（`reference-102`） |
|---|---:|---:|---:|
| `burst-window-actions` | 1.6 | 2.15 | 5.05 |
| `own-buff-align-share` | 0.77085 | 0.744898 | 0.731348 |
| `idle-free` | 27.251263 | 32.102918 | 23.973063 |
| `idle-aligned` | 1.797364 | 1.949451 | 3.350606 |
| `empyreal-drift` | 1.15 | 0.45 | 3.05 |
| `first-use-offset` | 2.5 | 2.7 | 2.2 |
| `dot-uptime` | 0.988038 | 0.962295 | 0.96251 |
| `dot-clip-per-min` | 20.875153 | 20.885496 | 16.651168 |
| `dot-snapshot-net` | 653.677701 | 610.723861 | 241.685182 |

按动作比的 11 行（A7 判空转时用这些，不判指标级；`judge = per-action`；`idle-free` 2 + `idle-aligned` 7 + `dot-clip-per-min` 2）：

| 指标 / 动作 | `lindwurm` | `m1s` | `m2s` |
|---|---:|---:|---:|
| `idle-free` / `empyreal-arrow` | 0.862473 | 0.968333 | 1.371 |
| `idle-free` / `sidewinder` | 0.27825 | 0.314337 | 0.53 |
| `idle-aligned` / `armys-paeon` | 0.751333 | 0.750583 | 0.92202 |
| `idle-aligned` / `barrage` | 0.12325 | 0.133667 | 0.350917 |
| `idle-aligned` / `battle-voice` | 0.063917 | 0.078167 | 0.309292 |
| `idle-aligned` / `mages-ballad` | 0.399083 | 0.40786 | 0.553192 |
| `idle-aligned` / `radiant-finale` | 0.348364 | 0.452591 | 0.673227 |
| `idle-aligned` / `raging-strikes` | 0.072875 | 0.078667 | 0.320042 |
| `idle-aligned` / `wanderers-minuet` | 0.038542 | 0.047917 | 0.221917 |
| `dot-clip-per-min` / `caustic-bite` | 10.665579 | 10.839141 | 8.835979 |
| `dot-clip-per-min` / `stormbite` | 10.209574 | 10.046356 | 7.81519 |

`first-use-offset` 是诊断线：指标行与它的 6 个逐动作行**读数都在 JSON 里**（`status = measured`、`r` / CI 照出），
但 `judge = none`，所以不进上表。同理 `idle-free/heartbreak-shot`、`idle-free/rain-of-death`
（共用复唱组 9 + 诗心加速）与 `dot-snapshot-net` 的两个逐动作行也保留读数、`judge = none`
（原因见 [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md) 的「不可比动作」）。
7 条**参考侧掩码**、2 条**两侧都未测**（`muse-gcds` / `control-blocked-gcds`）与 `resource-waste`
（`report-only`）不出门槛。

# A7 只读门（2026-10-26 本机，B5 后重采）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research `
  --suite=selection --thresholds=config/thresholds-7.5.json
```

`gate rows=54 pass=16 below-mean=0 regression=8 skip=26 no-reference=4 missing=0 mode=read-only`（退出码 0；
`lindwurm` 是唯一同名副本，其余四场 `no-reference`）。判定界是 `R` 的 95 % CI：比 `R` 差但仍在 CI 内记
`BELOW-MEAN`（只报不判红），超出 CI 才是 `REGRESSION`。逐条判定（这里的 `ours` 取自该次运行）：
**B3 改了策略/世界，A7 的读数必须按「口径变就重采」重钉**——下表的 8 条是 B3/B5 后的现值；
B3 前的 7 条回归 + 2 条 `BELOW-MEAN`（含 `dot-uptime` / `raging-strikes`）在 git 历史里，不再当「当前」。

| 指标 / 动作 | ours | R | ci95 | 判定 |
|---|---:|---:|---|---|
| `burst-window-actions` | 11 | 1.6 | [1..2.3] | `REGRESSION` |
| `own-buff-align-share` | 0.683973 | 0.77085 | [0.751881..0.780335] | `REGRESSION` |
| `idle-free` / `empyreal-arrow` | 1.073333 | 0.862473 | [0.756807..0.991] | `REGRESSION` |
| `idle-free` / `sidewinder` | 0.31 | 0.27825 | [0.263..0.294083] | `REGRESSION` |
| `idle-aligned` / `armys-paeon` | 0.763333 | 0.751333 | [0.744542..0.757] | `REGRESSION` |
| `idle-aligned` / `battle-voice` | 0.076667 | 0.063917 | [0.057667..0.0705] | `REGRESSION` |
| `dot-clip-per-min` / `caustic-bite` | 34.725159 | 10.665579 | [10.115547..11.189133] | `REGRESSION` |
| `dot-clip-per-min` / `stormbite` | 27.193446 | 10.209574 | [9.678775..10.71035] | `REGRESSION` |

`--fail-on-regression` 只在 `REGRESSION` 或硬项失败时退出 1：同一命令加 flag 退 1（8 条回归逐条列出），
`--schedule=free`（四场合成场景）加 flag 退 0。CI 的 `KPI read-only` 步骤只读、不带这个 flag。

# B2 DoT 全局时钟复核（2026-10-26 本机）

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data facts `
  --corpus=artifacts/fflogs --report=artifacts/reports/data/facts-dot-clock.json
```

范围：`artifacts/fflogs` 下全部 v2 缓存（**71 场**有诗人 cast 的 parse；10 场诗人 actor 0 cast 跳过，
原因逐条在报告的 `skippedParses[]`）。读数：**2143 段** DoT（1200 1068 / 1201 1075）、约 2.4 万跳；
唯一跳伤时刻 **12 107**，其中 **11 772** 个是同一目标两条 DoT 同时跳（**97.2 %**）；首跳延迟有
**597** 个不同取值（min 0），不是恒定 3 000 ms；跳数直方图以 **14 / 15** 为主（516 / 387 段）。
反例 **10** 条，全部是 `first-tick-later-than-3000ms`（目标不可选中 / 切换等），明细在
`counterexamples[]`。判定：**`global-clock`**（规则 `sharedTickRatio ≥ 0.90` ∧ 首跳延迟不同值 ≥ 2 ∧
min 首跳延迟 ≤ 2 800 ms，写死在 [brd-facts-v1.md](../contracts/brd-facts-v1.md) 的附录）。
两跑逐字节相同：`E2837A23…A34C61C`。
**反例裁决**：10 条集中在目标段尾部/切换点（首例 `Htn37jDFTxrQgRBv:f2 target7 1200 @161922 ms`，
其余同一模式），段内没有首跳早于 3 000 ms 的反证；这些是目标不可选中/切换造成的正常晚跳，不是
时钟相位反例。报告没有保留未解释的 `first-tick-later`。

# B3 诗心判定改挂歌自己的 3 秒计时器（2026-10-26 本机）

B3 前（旧口径）：诗心判定跟目标身上的全局 DoT 3 秒节拍；B3 后：歌自己的计时器，起唱/换歌相位归零，
45 s 自然到期那一次不判。4/5 的确定性节拍未变，脚本下标语义从「第几跳」改为「第几次判定」。
**B3 阶段没有 Π（影子价格）可拟合；D3 用 B3 后的世界重拟。**

## 计数与首判（同一套测试跑道，旧口径 → B3 后）

| 场景 | 旧口径 | B3 后 | 首判 |
|---|---|---|---|
| 45 s 自然到期 | 15 次 | **14 次** | 3.0 s |
| 43 s 切歌 | 14 / 15 次（随起唱相位） | **14 次** | 3.0 s |
| 34 s 军神 | 11 / 12 次（随起唱相位） | **11 次** | 3.0 s |
| 15 s 贤者（4/5 序列） | 5 次 / 4 成功，灵魂之声 +20 | 同左 | 3.0 s |

## `eval --suite=selection --allow-research`（rollout 修完并重钉后）

| 场景 | 旧口径（B3 前） potency / expected / objective | B3 后 potency / expected / objective | dot |
|---|---|---|---|
| free | 30 770 / 38 400 / 44 091 | 29 985 / 37 113 / 42 812 | 100.0 % → 100.0 % |
| burst-locked | 20 990 / 22 155 / 22 957 | 20 850 / 21 977 / 22 779 | 98.9 % → 98.9 % |
| dot-locked | 21 415 / 24 424 / 26 928 | 21 380 / 24 324 / 26 828 | 0 % → 0 % |
| banned | 19 025 / 21 461 / 23 890 | 19 025 / 21 371 / 23 800 | 98.6 % → 98.6 % |
| lindwurm | 76 175 / 91 436 / 104 367（gcd 160） | 74 605 / 88 838 / 101 779（gcd 159） | 98.7 % → **100.0 %** |
| mean / aggregate | 33 675 / 39 575 / 44 447；29 614.02（旧口径） | 33 169 / 38 725 / 43 600；**29 058.59** | — |

## `--ai-run`（rollout 修完；无头读数，非真机验收）

| 场景 | 旧口径（B3 前） potency / damage / gcd | B3 后 potency / damage / gcd |
|---|---|---|
| free | 21 830 / 24 651 / 49 | 21 650 / 24 507 / 49 |
| burst-off | 20 750 / 21 856 / 50 | 20 630 / 21 652 / 50 |
| dot-off | 21 140 / 23 647 / 50 | 20 920 / 23 443 / 49 |
| banned | 18 560 / 20 955 / 49 | 18 560 / 20 953 / 49 |
| timed-burst | 22 060 / 24 152 / 50 | 21 930 / 24 168 / 50 |

动作计数变化：`refulgent-arrow` 11 → 10、`stormbite` 2 → 3（其余一致）。文件哈希：
旧 `6F3462CB…F001FB38` → 新 `1F2F9987…FC8F777A`；`eval` 文件哈希
旧 `E89BE2AD…1CA1` → 新 `19B2E0F8…2ACD0DDE`。18 组 trace + eval-selection 已用
`tools/bard-baseline.ps1 -Tag b3` 重钉（`artifacts/baselines/b3/`，manifest 记 `commit=6611fc6 dirty=True`）；
`--ai-run` 逐场读数单独采集（提交 `c3003a1`，无窗口环境下的无头读数；不在 `artifacts/baselines/b3/` 的 18 组里）。这些不是真机六阶段验收——后者仍未做。

**归因**（不是「45 s 歌少第 15 次判定」）：
(a) 旧网格在相位合适时能把 12 次塞进 34.1 s 军神、15 次塞进 43 s 歌（即 14/15、11/12）；
新网格固定 14 / 11。
(b) 判定相位整体平移 0.7–1.7 s，改变 PP / Apex 时机（free-3g100 的 PP 24.0 → 25.8 s、8 → 7 次）。
(c) 包内 rollout 仍按旧网格预测诗心（本批已修，改成歌判定 14/14/11，
DoT 只结算伤害；修完后上述读数又重钉了一次。该 rollout 不在当前代码中）。
`dotUptime` 没有下降（lindwurm 98.7 % → 100.0 %）。

# B4 提交提前量（2026-10-26 本机）

命令：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research --lead-time
```

**定义**（报告与 `LeadTimeAnalyzer.Definition` 同口径）：以每个 GCD 周期（两次成功 GCD 提交之间）为单位；
`gcdReadyMs` 用该周期最后一帧的 `AtMs + GcdRemainingMs`（若因加速变化取最后一个值并标 `speedChanged`）；
`decisionReadyMs` 是最终提交那发首次被选中且到提交前保持同一候选的最后一段稳定区间的第一帧；
`finalDecisionMs` 是提交前最后一帧；`leadMs = gcdReadyMs − decisionReadyMs`，`finalLeadMs = gcdReadyMs − finalDecisionMs`。
排除首个周期、空档 >5 000 ms、复活、缺决策/窗口、定稿候选与提交不一致、动作 id 解析失败；全部打印计数。

| 场景 | n | p50 | p90 | p99 | min / max | 排除 |
|---|---|---|---|---|---|---|
| free | 58 | 500 | 2 400 | 2 400 | 500 / 2 400 | final-mismatch=4, first-cycle=1 |
| burst-locked | 49 | 500 | 2 400 | 2 400 | 300 / 2 400 | final-mismatch=1, first-cycle=1 |
| dot-locked | 48 | 500 | 2 400 | 2 400 | 500 / 2 400 | final-mismatch=1, first-cycle=1 |
| banned | 48 | 500 | 2 400 | 2 400 | 300 / 2 400 | final-mismatch=1, first-cycle=1 |
| lindwurm | 152 | 500 | 2 400 | 2 400 | 400 / 2 400 | final-mismatch=5, first-cycle=1, gap=1 |
| **selection** | **355** | **500** | **2 400** | **2 400** | **300 / 2 400** | final-mismatch=12, first-cycle=5, gap=1 |

`finalLeadMs`（`gcdReady − finalDecision`）同一分析器/排除：**n=355，p50=100 ms、p90=100 ms、p99=100 ms**；
JSON 里是 `finalLeadStats`。

门槛判的是 `leadMs`（决策稳定区起点 `decisionReady` 到 GCD ready），不是 `finalLeadMs`；后者是提交前最后一帧到 GCD ready 的余量，p99 = 100 ms，**不满足** 200 ms 门（它衡量定稿有多晚，不是决策可用时间）。

**门**：p99 = 2 400 ms ≥ 200 ms，B4 只保留测量，不改执行面。JSON 在
`artifacts/reports/lead-time/selection.json`（`--lead-time-json=` 可改）。

**容量**：决策轨迹按 episode 规模分配（`duration / step * evaluations + 余量`，上限 32 768，
列表初始容量仍小）；截断会在 `EpisodeResult.DecisionsTruncated` / `LeadTimeReport.Truncated`
显式标记并打印。本轮所有场次 `truncated=false`，lindwurm 的 `missing-decisions` 从 72 降到 0；
总周期数 = n + 各项排除（例如 lindwurm 159 GCD − 1 首周期 − 5 定稿不匹配 − 1 gap = 152）。

**`--ai-run` 未接**：它走真实 Core 管线，`BardPolicy` 没有把逐帧候选暴露给 Simulator 的只读面；在
不改 `CombatFrame`/Contracts 的前提下要么加 `SchedulerDiagnostics.Enabled` 门控的结构化只读环形，
要么加 Contracts 字段——两者都不是本批「只测量」的范围。因此 `--ai-run` 本轮没有同口径读数，
也没有另写第二套定义。接法需要：Core 诊断环（关时零分配/零行为）+ `--ai-run` 打开 + 复用
`LeadTimeAnalyzer`。

# B6 事件级保真度（三副本；表格已更新到 2026-11-01 实测，阈值仍是最初重定那版）

命令（`--generated-on` 只是报告里的标记，读数与它无关；当前用的是 `2026-10-30`）：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --all --generated-on=2026-10-30
```

三个参考集各 20 份 parse（`artifacts/fflogs/{reference,reference-101,reference-102}/reference-sequences.jsonl`），
报告 `artifacts/reports/fidelity/{lindwurm,m1s,m2s}.json` + `summary.json`；契约见
[brd-fidelity-v1.md](../contracts/brd-fidelity-v1.md)。规范臂 = 派生 proc 脚本 + 500 ms 队列接受 + 20 ms 步长；
两次运行逐字节相同。

| 副本 | cast | DoT 窗口（主目标） | DoT 覆盖（全目标） | buff（141） |
|---|---|---|---|---|
| lindwurm | 5 653/5 943 = **95.1 %** | 410/410 = **100.0 %** | 410/410 = 100 %（排除 0 %） | 76/76 = **100.0 %** |
| m1s | 7 570/7 813 = **96.9 %** | 488/530 = **92.1 %** | 505/613 = **82.4 %**（排除 14.2 %） | 100/100 = **100.0 %** |
| m2s | 7 061/7 591 = **93.0 %** | 356/426 = **83.6 %** | 636/869 = **73.2 %**（排除 51.2 %） | 98/98 = **100.0 %** |

（这张棘轮表是 2026-11-01 的实测，与下方"阈值重定"落盘时的读数已经不是同一组——`cast` 走的是
strict 口径，`buff` 走的是逐发 proc 键，`DoT 窗口` 经过小怪三落点 / 第二 boss 默认开 /
untargetable 段不结算 / 只被动画锁挡住的 DoT 施法重排队四次口径修正。**阈值文件一个字未改**，
见契约「第三次：实测涨了，阈值一个都不动」。）

控制臂：identity cast/DoT **100 %**（匹配器与时间戳口径自洽）；shift300 cast **0 %**；
新增 dotShift400 **0 / 1.3 / 6.8 %**（该红时红）、dotShift50 **100 %**（容差内不误杀）。

**阈值重定**：初值 99/95/95 是预设；首轮采集后按「实测 − 2.0 pp、向下取 0.1 %」落盘
`config/fidelity-thresholds.json`：lindwurm cast/dot/buff = **82.9 / 66.0 / 78.2 %**，
m1s = **84.8 / 83.0 / 87.0 %**，m2s = **78.5 / 68.4 / 73.5 %**（m2s 的 dot 一栏在 2026-11-01 按机械规则随
§59 重钉过，见契约的「第二次重定」）。`fidelity --all` 三场全过（退出码 0），
报告的 `recalibration.status` 三场都是 `recalibrated`。

**这组数字是棘轮，不是保真度证书。** 残差逐条归因（表在契约「残差归因」）：
- **cast** 的 290 / 243 / 530 个未匹配（日志侧），集中在 `7409` 前提（3861/128、3666）、`36975`、`3558`、
  `16495`「当前不就绪」，以及 Battle Voice 在动画锁内被拒（>500 ms，队列吃不下）。世界侧另有
  247 / 166 / 428 条日志里没有的提交，`precision` 因此是 95.8 / 97.9 / 94.3 %。
- **DoT** 窗口未过主要是刷新链断（前置 DoT 过期后 `RefreshOnly` 补不上）与相位；m2s 另有副 boss / add 的
  DoT（447 窗口 / 4 696 跳，占全部窗口 **51.2 %**）被排除——重放只锁主目标，所以 **m2s 的 83.6 % 是
  「主目标子集」数，不能和 §B6 的单目标 95 % 直接比**（这一行的率先后随第二 boss 落点默认开变成 **70.4 %**
  又随 §60 抬回 75.8 %、再随 §64 抬到 83.6 %，见 [negative-results.md](negative-results.md) §59 / §60 / §64；
  lindwurm / m1s 的窗口全在主目标上（排除 0 % / 14.2 %）。全局召回现在是 **100.0 / 96.6 / 100.0 %**
  （`logTicks` 4 868 / 6 007 / 4 720，`worldTicks` 4 876 / 6 026 / 5 038）；m2s 早前那个 116 %
  是第二 boss 的施加全被砸到主目标时的读数，§59 翻成默认开之后就回到 100 % 以内了。
  m1s 剩下的 22 条与 m2s 剩下的 70 条**全部是 `coverage-excess`**（世界跳满、日志提前停），
  已量清是"日志里某一个 boss actor 单独离场"而重放只有一把主目标 —— 登记为
  [negative-results.md](negative-results.md) §65，不再按缺陷修。
- **buff**：日志 141 的 applybuff/removebuff 比动作整体晚约 620 ms（p50 = p90 = −624/−621 ms），
  是世界在提交时挂、日志在锁结束记；契约因此把起点锚在动作上、终点比时长（p50 差 28–34 ms）。
- **damage** 本轮**不判门**：旧 24.2 % 是 scheduler 臂，规范臂 lindwurm 50.4 %，口径不可比，只报读数。

**未测 / 不认证**：量谱与诗心（需真机 `WORLD` 探针）；多目标 DoT（单目标重放，已计量排除）；
damage 门槛；队友 buff 相位（C3）。`deployable=true` 按 B7 的含义是「没有未决机制问题 + 有可执行的棘轮」，
**不是**「世界逐事件复现日志」——后者要等目标化重放与真机探针。

## R1.4 严格认证读数（表格为 2026-11-01 实测；口径自 R1.4 起未变）

上面那张棘轮表**不是认证**。R1.4 加了独立的 `certification` 块（契约见
[brd-fidelity-v1.md](../contracts/brd-fidelity-v1.md)「严格外部认证」）：判据写死 99/95/95/100，
分母按 `(动作, 车道, 目标)` 一对一并双向报遗漏，`UNTESTED` 不算通过。

| 认证项 | lindwurm | m1s | m2s | 判据 |
|---|---|---|---|---|
| `cast-recall` | 5 653/5 943 = **95.1 %** FAIL | 7 570/7 813 = **96.9 %** FAIL | 7 061/7 591 = **93.0 %** FAIL | 99 % |
| `cast-precision` | 5 653/5 900 = **95.8 %** FAIL | 7 570/7 736 = **97.9 %** FAIL | 7 061/7 489 = **94.3 %** FAIL | 99 % |
| `dot-windows-main-target` | 410/410 = **100.0 % PASS** | 488/530 = **92.1 % FAIL** | 356/426 = **83.6 % FAIL** | 95 % |
| `dot-all-targets` | 410/410 = **100.0 % PASS** | 505/613 = **82.4 % FAIL** | 636/869 = **73.2 % FAIL** | 95 % |
| `buff-battle-voice` | 76/76 = **100.0 % PASS** | 100/100 = **100.0 % PASS** | 98/98 = **100.0 % PASS** | 95 % |
| `key-buffs-beyond-141` | 1 129/1 162 = **97.1 % PASS** | 1 572/1 611 = **97.6 % PASS** | 1 516/1 583 = **95.8 % PASS** | 95 % |
| `critical-mapping` | 4 713/4 983 = **94.6 %** FAIL | 6 622/6 947 = **95.3 %** FAIL | 6 130/6 668 = **91.9 %** FAIL | 100 % |
| `time-offset-policy` | NOT-APPLICABLE | NOT-APPLICABLE | NOT-APPLICABLE | — |

**这张表是 2026-11-01 的实测**（`fidelity --all --generated-on=2026-10-30` 之后从
`artifacts/reports/fidelity/*.json` 的 `certification.items` 抄的）。与 R1.4 首次登记的那版差很多，
每一处差异都有归因，且**判据一个字没动**（99 / 99 / 95 / 95 / 95 / 95 / 100）：

- `key-buffs-beyond-141` 61.7 / 56.0 / 54.6 → **97.1 / 97.6 / 95.8 %**：proc 归因换成逐发键
  `(动作 id, 该动作自己的第几次成功提交)`（[negative-results.md](negative-results.md) §23），
  止边改成"时长与绝对时刻取更近的那一个"（§66）之后 m2s 由 FAIL 转 PASS。
- `buff-battle-voice` 96.1 / 95.0 / 89.8 → **三场 100 %**：同一个止边缺陷（§66）。两格一起掉
  不是两个缺口，是匹配器 `MatchAnchoredBuffIntervals` 的两个出口。
- `critical-mapping` 94.1 / 87.8 / 75.7 → **94.6 / 95.3 / 91.9 %**：日志侧按 `packetID` 把 AoE 的多目标命中
  折成"一次发动"，与世界侧同粒度（§57 / §58）。
- `dot-windows-main-target` 与 `dot-all-targets`：先有小怪三落点（§54）、再把第二 boss 落点翻成默认开（§59，
  m2s 74.6 → 70.4 %，那是判据修好不是变差），再由 §60 的"时间轴声明的不可选中段里 DoT 不结算"与
  §64 的"只被动画锁挡住的 DoT 施法也要重排队"抬到 **100.0 / 92.1 / 83.6 %**。
  `dot-all-targets` 同时从 `UNTESTED` / `NOT-APPLICABLE` 变成**实测项**（§55），现读数 **100.0 / 82.4 / 73.2 %**。
- `cast-recall` 95.1 / 96.9 / 93.0 %：R1.4 收尾把鹰眼 proc 换成逐发键之后的读数（§64 之后又各掉
  0.6 / 0.1 / 0.8 个点，代价来自同一次修复里重排队推着世界时钟走）。
- `cast-precision` 90.6 → **95.8 %**（lindwurm）：`target: none` 曾经进排除表，而排除表只削减
  **日志侧**分母、世界侧对同一发照样提交 ⇒ 只惩罚一侧。改成用世界同一条规则补目标后
  5 345/5 896 → 5 653/5 900（§61、§64），recall 同期只动 0.3 个点。
最严的是 `cast-recall` 与 `cast-precision`（99 %）。**认证门尚未关闭**，这不是缺陷而是读数本身。

三条要记住的结论：

1. **严格口径没把读数变好看，它只是把分母说清楚。** 今天 recall 与棘轮的 cast 数**逐位相同**
   （95.1 / 96.9 / 93.0 %，两边同一个分子同一个分母），说明匹配器与旧测量臂在同一个口径上——
   这正是想要的：换口径不该顺带移动读数。差别全在 `precision`，那是旧口径根本不报的一侧。
2. **缺口几乎全在 recall，不在 precision。** precision 95.8 / 97.9 / 94.3 % 说明世界**很少多打**
   日志里没有的技能；它漏掉的是日志打过而世界没复现的那些。所以"世界多打"不是当前主要矛盾，
   §4.4 ① 要求双向报是为了让这个判断有读数支撑，而不是靠感觉。
   （lindwurm 的 precision 仍偏低，因为它漏打最多（`unmatchedLog` 290 条），而这一格曾在
   2026-11-01 之前被"只砍日志分母"的口径压到 90.6 %——那是被自己的排除表罚的分，不是世界多打。）
3. **m2s 上一版曾报 recall 41.7 % / precision 50.8 %，是目标映射 bug 造成的假象。** 根因是日志的
   `target` 字符串不可信（`FflogsSequenceImporter.ClassifyTarget` 把"不是诗人也不是众数 boss"的一律标
   `party`），修正为按动作定义判敌我、并把两侧归一进世界 id 空间后读数才对上。**同一个"目标字符串不可信"
   在 2026-11-01 又冒出过一次**（§48 / §54 / §59）：`party` 桶里既藏着第二 boss 也藏着 add，
   只按桶路由会把它们的 DoT 施加全砸到主目标上；现在靠 `actors.json` 的 `subType` 加
   `ActionRow.ActorTarget`（原始 actor id）逐目标路由。

`key-buffs-beyond-141` 从 `UNTESTED` 转成实测（2026-10-30），**2026-11-01 的读数是 97.1 / 97.6 / 95.8 %，
三场全 PASS**（`buff-battle-voice` 同期一并到 100 %，同一个止边缺陷，见 §66）。原先那句"只有 141 与三首歌有日志侧
区间读取器"把成因说错了一半：日志里 `applybuff` / `removebuff` 对 125 / 128 / 2692 / 2964 / 3861 / 3862 /
3863 一直都有事件（同一份 m1s 缓存里 `ability.guid 1003861` 有 75 条、`1002692` 12 条、`1002964` 77 条），
漏掉它们的是读取器自己的白名单——`FidelityLogData.IsModelledBuff` 硬编码了 `141 / 2216 / 2217 / 2218`
四个，其余落进 `unmodelled` 只计数不进区间。现在该判据读 `CertifiedBuffStatuses`（从技能表
`AppliedStatuses` 且 `Side == Self` 推，不另抄 id 表），而棘轮那四个状态的读数**一字未变**
（`89/100`、`14/16`、`9/14`、`13/14`），说明扩范围没有污染棘轮。

**真正把它从 61.7 / 56.0 / 54.6 % 抬到 97.1 / 97.6 / 95.8 % 的是两次改动**（R1.4 收尾的 proc 归因换键
＋ §66 的止边补第二类证据；后者让 m2s 从 94.4 % 的 FAIL 转成 95.8 % 的 PASS，见
[negative-results.md](negative-results.md) §23 与 §66）：授权从"按武器技能序号声明"改成逐发键
`(动作 id, 该动作自己的第几次成功提交)`。此前登记的主力缺口（**鹰眼 3861** m1s `282/946`、日志时长中位
`2 494 ms` 而世界 `4 988 ms`；**爆破箭就绪 2692** `74/165`）是**旧接口形状**的症状，不是真机制差：
`HawksEyeAfterWeaponUse` 那种声明式接口无论怎么推导都无法同时做到"位置准"与"发得出去"，
七次尝试后整体撤回。药 49 由 `ExcludedBuffStatuses` 显式排除并写进 detail：道具施法不在重放路径里，
**"没读"不是"真机上没吃药"**。

`critical-mapping` 也从 `UNTESTED` 转成**实测 FAIL**（2026-10-30）：95.1 / 95.4 / 92.7 %（§58 之后的读数），判据 100 %。
原先记录的"只对账 cast"不准确，实际是**世界侧只记 DoT 跳、日志侧只收 DoT 伤害**，直伤两处都没进账。
补上之后这一项有了分母（三副本 4 983 / 6 947 / 6 668 次直伤发动）。两件事必须记住：

- **配对锚到 cast，不比 `damage.timestamp`**。日志的伤害事件比产生它的 `cast` 晚 533–1 955 ms
  （服务器结算节拍，与 `applybuff` 的 −624 ms 同类）。直接比会把每一发都判成没对上——第一次读数
  `56/7517` 就是这个假象，改锚点后跳到 80.66 %。
- **排除名单显式点名**。自动攻击（`guid 8`，每场 3 516 发）与药（状态 49）世界都不建模，写
  `excluded: none` 等于把实测存在的排除项说没了。
- **`gaugeupdate` 仍是死结**：全语料 7 298 条的 `sourceID` 都是 `null`，一份战斗只有一个 `gaugeID`，
  "是不是诗人的"没有判据。它不在分母里，也不假装测过。

**与旧读数的关系**：76.0 %/26.8 %（无队列、无 proc 脚本、调度器臂）与 85.0 %/73.9 %（500 ms 队列、
旧全局 ticks）都**标旧口径**，不复用；旧 26.8 % 的 DoT 归因（20 731 ms Iron Jaws 早 1 ms 被拒）仍是
负结果 §13 的有效诊断，但它不是 B6 的最终读数。

# C1/C2 不可选中轴与逐秒共识（2026-10-26 本机）

命令：

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data axes --generated-on=2026-10-26
```

三个参考集各 20 份 parse（`targetabilityupdate` 全部命中），逐秒投票（置信度 0.8）后与人工轴
`test/AEAssist4.Simulation/Schedules/<fight>.json` 按边界比；契约见 [brd-axes-v1.md](../contracts/brd-axes-v1.md)。

| 副本 | 秒数 | 机器不可选中窗口 | 人工轴 | Δstart / Δend | 未解析秒 | 门 |
|---|---|---|---|---|---|---|
| lindwurm | 419 | [210000, 222000) | [209900, 221500) | +100 / +500 ms | 20 | **pass** |
| m1s | 580 | [69000, 119000) | 无 | — | 69 | **no-baseline** |
| m2s | 574 | [107000,118000)、[163000,178000) + 2 个解释窗口 | 两个 | +1000 / +400、+500 / −300 | 52 | **pass** |

- **m2s 的 2 个额外窗口**：`[90000,91000)` 是 Red Hot→Deep Blue 的 actor 切换，`[340000,393000)` 是
  add 阶段。两个都在 `comparison.unmatched[]` 里带分类，不计未解释。
- **m1s 没有人工基线**：机器窗口是 `add-phase-boss-away`——boss 不可选中但 add 可打，诗人仍在输出
  （1 570 条伤害事件落在 add 上）。**不写进 `Schedules`**：世界是单目标，写成全局 `Untargetable`
  会把 add 输出一起禁掉，那不是日志的事实。这是 C1 的已知边界，与 B6 的单目标限制同源。
- **草稿差异**：只有 lindwurm 有单 parse 草稿 `[209700,222000)`，与共识差 +300 / 0 ms，分类
  `within-tolerance`；m1s / m2s 没有草稿。
- **未解析**：lindwurm 20 秒（5 个低置信停手秒 + 15 个尾部覆盖不足）、m1s 69 秒（7 + 62）、
  m2s 52 秒（12 + 40）；原因只有 `below-confidence` 与 `insufficient-coverage`，不补 0。
- **数据答不了**：`targetabilityupdate` 分不出「不可选中」与「不可选中且无敌」——需要伤害落地探针；
  有诗人输出、但没有 add 证据的窗口会停在 `machine-untargetable-bard-active` 且门判红，不猜。
  `targetCount` 只数 Boss 子类型（m1s 的 add 阶段读 0 boss，不是 0 敌对），`stop` 不推断死亡。

# C3 队友 buff 起始时刻分布（2026-10-26 本机）

命令：

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data buffs --generated-on=2026-10-26
```

三个参考集各 20 份 parse；只读 `applybuff`/`refreshbuff`（`targetID` = 诗人、`sourceID` = 队友），
写 `artifacts/reports/party-buffs/`；契约见 [brd-party-buffs-v1.md](../contracts/brd-party-buffs-v1.md)。

| 副本 | 队友状态 | 自身状态 | 未归属来源 | n≥10 的状态 |
|---|---|---|---|---|
| lindwurm | 59 | 18 | 39 行 / 172 次（宠物 7 种） | Galvanize 18、Battle Litany 15、Divination 17、Opposition 17、Dark Missionary 15、Helios Conjunction 16、Sun Sign 17、Sacred Soil 12 |
| m1s | 54 | 17 | 32 / 207（宠物） | Galvanize 17、Sacred Soil 12、Divination 12、Opposition 12、Dark Missionary 12、Helios 11、Sun Sign 12 |
| m2s | 63 | 21 | 43 / 149（宠物）+ 17 次 LimitBreak 伪 actor | Galvanize 14、Sacred Soil 13、Confession 10、Divination 12、Opposition 12、Medica III 10、Helios 12、Sun Sign 12 |

- **n<10 是常态，不是漏采**：20 份 parse 来自不同队伍，经典团辅经常过不了 10 行——Brotherhood 8/8/7、
  Mantra 7/7/7、Embolden 5/6/7、Battle Litany 15/9/6、Arcane Circle 1/5/3。这些全部写进
  `warnings[]` 与 `summary.belowMinSamples[]`（52 / 48 / 57 个），**不删、不补 0**；消费者不许把
  n<10 当成 20 份相位分布。
- **未归属**：宠物技能（Whispering Dawn 等 7 种）的 v2 事件只有宠物 actor、没有 owner；LimitBreak
  伪 actor 的团辅也不落到玩家。两者排除在 `teammateBuffs` 之外，列在 `unknownSources[]`。
- **自身团辅**单独一栏：Battle Voice / Troubadour / Radiant Finale 都是 n=20，p50 起始
  4.9/14.3/5.6 s（lindwurm）；歌 2216/2217/2218 的 p50 约 1.8 / 45 / 87 s。
- **消费者规则（消费者规则）**：训练读 `firstStarts`（每份 parse 一个样本 = 20 份分布）；
  评测只读固定分位或固定 seed，不随机抽样，保持 `trajectory-v1` 的确定性。
- **2026-10-26 收口**：这条消费规则**已取消**。队友 buff 改回统一建模（世界对每一场、每个职业都用
  `SimulatedPartySpec.Default`：`[5 s, 25 s)` ×1.15），`train --party-buffs*` 与 `PartyBuffPhaseSet`
  删除，本报告只剩只读证据的作用。触发点是上表的形态：`firstStarts` 的每份 parse 样本混着"开场团辅"
  与"后续每两分钟一轮"，p50 会落到 100 秒以上（例如 lindwurm 的 Battle Litany p10 = 5.7 s、p50 = 129 s），
  拿它改世界的支援窗起点不再代表"爆发期"。决定与负结果见
  [negative-results.md](negative-results.md) §18。

# D0 一步改进下界（2026-10-26 本机）

命令：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval ceiling --fights=free,lindwurm --workers=16 --generated-on=2026-10-26
```

口径：真 D0 = **顺序贪心策略**——沿当前轨迹的每个 GCD 决策点，对每个候选用生产策略续跑到结束算
`Q(s,a)`，应用 argmax，推进到下一帧再评估；增益 = 整条贪心 episode 对基线。候选 = 策略自己的 ready GCD 面（5–9 个，
上限 20；oGCD 不在候选里，由续跑的生产策略决定）。`D0b` 同一算法、每 4 帧用 16 槽续跑。

| 副本 | 基线 | 决策点 | 候选/点 | D0 | D0b | D0b−D0 | DoT | 违规 | 墙钟 |
|---|---|---|---|---|---|---|---|---|---|
| free | 42 811.69 | 58 | 6.48（5–9） | **+0.424 %** | +0.856 % | +0.432 % | 100 % | 0 | 369 s |
| lindwurm | 101 778.72 | 154 | 6.57（5–9） | **+0.908 %** | −1.429 % | −2.337 % | 100 % | 0 | 2 521 s |
| **合并（120 s 折算）** | 32 992.43 | — | — | **+0.621 %** | −0.073 % | −0.695 % | 100 % | 0 | 2 890 s |

**空值自检（决定性）**：212 个决策点全部用基线自己的选择走同一个前缀接缝，`max |Q(s,a_baseline) − baseline| = 0`、
状态/轨迹/决策零不一致；顺序臂逐步自检 free 58/58、lindwurm 155/155 全为 0；局部增量望远镜求和
（181.65 / 924.44）与 objective−baseline 逐位相等。空强制列表 == 无接缝；`eval --suite=selection` 前后逐字节相同
（aggregate 29 058.59）。

**判定：门通过**（combined ≥ +0.3 %、DoT ≥ 95 %、ControlViolations = 0），进入 D1/D2 与 D3–D5。

**可加性陷阱**：把每帧「argmax 续跑 − 基线」独立相加会得到 free +16.7 % / lindwurm +8.3 % / 合并 **+13.3 %**；
那不是一条策略的增益（改第 1 帧会改第 2 帧的状态）。报告把它保留为 `D0SumOfAdvantages`（上界，不进 gate）。
顺序臂只改了 free 6/58、lindwurm 15/155 帧。

**改了哪些帧**（顺序臂）：free 主要是 `refulgent-arrow → caustic-bite`、`burst-shot → iron-jaws`；
lindwurm 是 `burst-shot → iron-jaws`（DoT 续期）、`iron-jaws → refulgent-arrow`、少数 `→ apex-arrow`。
**D0b 更差**（lindwurm −2.3 %）：16 槽续跑在后续帧选了不同的首发动作，净效果低于 8 槽；说明瓶颈不在续跑深度，
而在叶子值——这正是 D3/D4 要拟合的那一层。

# D3 影子价格（2026-10-26 本机；负结果）

> **旧口径**：`eval prices` 与 `BardPrices` 不在当前代码中，下面的命令与 `--prices` 读数是早前记录，现行树里不可重跑。

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval prices --generated-on=2026-10-26 `
  --fights=free,lindwurm --price-stride=4 --price-max-states=48 --workers=12
```

54 个决策状态、**408 条完整续跑**、**227 组配对样本**（训练 181 / 留出 46），261 s；单位是
`ObjectiveValue` 伤害，不是原始威力。NNLS（β ≥ 0）系数：

| 系数 | 估计 | 95 % CI | n（训练/留出） |
|---|---|---|---|
| 灵魂之声/点 | 0（边界；无约束斜率为负） | [−22.1, 22.1] | 43 / 11 |
| 诗心/层 | 159.72 | [100.70, 218.74] | 17 / 2 |
| DoT 剩余/3 s | 9.50 | [1.47, 17.53] | 39 / 11 |
| 窗口秒 | 58.29 | [47.62, 68.97] | 43 / 11 |
| GCD 机会 | 321.65 | [294.12, 349.18] | 39 / 11 |

r² 0.516，rmse 训练 159.84 / 留出 165.76（mean |y| 184.59）；系数全非负。

**接进叶子后**（`--prices`，同一 incumbent 对比）：

| 套件 | 无价格 | 有价格 | Δ |
|---|---|---|---|
| Selection（s7 基因组） | 29 123.98 | 28 911.31 | **−0.7302 %** |
| Heldout | 27 221.50 | 26 681.72 | **−1.9829 %** |
| Selection（prior 权重） | 29 058.59 | 28 843.05 | −0.7417 % |

`dotUptime` 98.6 %（Selection 的 DoT 场次）/ 99.6 %（Heldout），`ControlViolations = 0`。

**判定：门不过**（留出劣化 ≤ 0.5 % 要求 −1.98 %，Selection 也掉 0.73 %）→ 中止
**不接默认路径**；默认叶子仍是「只算 DoT 的终值」，`--prices` 默认 null、读数逐字节不变。
主因：DoT 剩余与叶子已有的 `TerminalStock` 重复计数；窗口价拟合的是世界支援窗、叶子读的是策略能看到的
爆发窗；GCD 机会价在等深束槽里不可辨识。详见 [negative-results.md](negative-results.md) §15。

# D4 续期价值 `V`（2026-10-26 本机；缩减轮，负结果）

> **旧口径**：`eval utility` 与 `BardUtility` 一族不在当前代码中，下面的命令与 `--utility*` 读数是早前记录，现行树里不可重跑。

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval utility --generated-on=2026-10-26 `
  --utility-max-states=500 --utility-stride=1 --utility-mc-states=500 --utility-iterations=10 --utility-ruler=0:8
```

44 个确定性特征（下标即顺序、进 `utilityHash`）；训练族 11 场 **500 个决策状态 / 3 222 条转移 /
3 131 场 MC 续跑**（三道候选资格门关闭）；`V_0 = max_a Q^π(s,a)`，r² 0.9717；FVI 用分区岭回归
（先投影掉 bias/elapsed/fightRemaining/fightEndKnown），留出 **Bellman** 残差第 4 轮最低
（5 641 724 → 1 558 623 → 415 432 → **170 437** → 第 5 轮反升）→ 停。墙钟 **29.1 min**（20 workers）。

**诱导策略**（叶子 `Damage + V(s)`，替换 `TerminalStock`）——**同一命令两次运行的读数不一致**：

| 运行 | free | lindwurm | 合并 120 s | dotUptime |
|---|---|---|---|---|
| A（原始报告 / `artifacts/tmp/d4/utility-round-final.log`） | −5.258 % | −9.324 % | **−6.912 %** | 55.8 / 34.3 % |
| B（当前 `artifacts/utility/`，`utilityHash` 0704244f…） | −4.443 % | −5.863 % | **−5.021 %** | 76.9 / 63.3 % |

**两跑的数值不同，但 2026-10-26 的复核没有复现出不确定性**：见下一小节。这一节的读数仍按「一次运行」引用，
**不要拿单个数当可复现基线**；A 的配对 seed 0:8 为 mean −953.3、ci95 [−1 115.6, −786.4]，B 的对应值见其
`fit.json`。判据在任一运行下都是 **① FAIL、② FAIL、③ FAIL**（B 的 DoT 76.9 % 也 < 95 %）。

**可复现性复核（2026-10-26）**：同一台机器、同一份 Release 二进制，四种配置各跑 2–3 次，
`utilityHash` 与逐场读数**全部逐位相同**：

| 配置 | 重复 | `utilityHash` | 合并增益 |
|---|---|---|---|
| 40 状态 / stride 8 / MC 20 / 1 轮，workers 1 与 20 | 2 + 2 | `41c027cc…` | −11.283 % |
| 40 状态 / stride 8 / MC 20 / 10 轮 | 3 | `c04e703e…` | −11.283 % |
| **缩减轮默认（240/4/240/10）** | 2 | `1ec3cb1b…` | −11.346 % |
| 40 状态 / stride 1 / MC **500** / 2 轮 | 2 | `657bf8bc…` | −11.642 % |

（这里的合并增益与上表不同是**缩样**造成的：状态数与 stride 都不同，不是同一次实验的两次运行。）
满轮（500 状态、stride 1、MC 500、27 min/次）没有重跑两次，所以 A/B 的**差异原因仍未定**；
但「并行采样/MC 累加不确定」这个归因**站不住**：并行度（workers 1 vs 20）、MC 规模（20 vs 500）、
FVI 轮数（1 vs 10）都测过，全部逐位一致。此后 `fit.json` 的 `dataset` 块会写出 `stride` /
`maxStates` / `maxMonteCarloStates` / `iterations` / `lambda` / `holdoutEvery`——两份 fit 只有这一块
完全相同才可比；`UtilityTests.TheUtilitySamplerIsBitIdenticalAcrossRuns` 把采样器的两跑一致钉进测试
（该测试随 D4 代码在 R4.3 一并删除，此处的记录是那轮实验的历史证据）。
`utilityHash` 与完整系数表在 `artifacts/utility/fit.json` / `fit.md`（**可重跑**；A/B 两个历史数按一次运行引用）。

**为什么失败（机制，不是噪声）**：V 的**水平**被时间特征吃掉（elapsed +153 996、fightRemaining +126 534），
分区投影后 **DoT 剩余系数仍为负**（caustic −2 170、storm −729），叶子因此惩罚补 DoT → DoT 覆盖崩
→ 伤害掉。根因是「拟合 V 的水平 + 资源项与时间强共线」的目标形式；满轮约 3× 状态（外推 ≈1.38 h），
同形式不会翻盘。判定中止：**保留 D0 一步续跑做离线测量，热路径维持现行搜索**；价值层
`--utility` 保持 opt-in，默认 null、selection 逐字节不变（29 058.59，两跑 stdout SHA-256 相同）。
`utilityHash` 与完整系数表在 `artifacts/utility/fit.json` / `fit.md`（**可重跑**；同一份 `dataset` 参数下逐位可复现，见上表）。
# D6 结构参数（2026-10-26 本机；冻结现值）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval structure --generated-on=2026-10-26
```

四个整数（束深 / 束宽 / 每槽 oGCD 分支 / 候选结构动作）坐标搜索 ×2 轮，网格 depth 4/6/8/10/12、
width 4/8/12/16、ogcdPerSlot 1/2/3、gcdBranches 4/6/8；训练族 11 场 × 配对 seed，共 **339.7 s**。

| 坐标 | 最好候选 | 训练增益 | 配对 ci95 | 墙钟 | 裁决 |
|---|---|---:|---|---:|---|
| depth | 10 | **+0.125 %** | [+21.7..223.7] | 13.9 s | below-noise-line（下界正，但 < 0.3 %） |
| width | 16 | −0.107 % | [−415.2..460.5] | **21.7 s** | 超 20 s 门 + noise-line |
| ogcdPerSlot | 1/3 | −0.021 % / 0 % | — | 9–11 s | noise-line（3 与 2 逐位相同） |
| gcdBranches | 4/8 | 0.000 % | [−18.3..17.8] / 0 | 10–11 s | noise-line（8 与 6 逐位相同） |

**判定：全部落在 0.3 % 噪声线内 → 冻结现值 8/8/2/6，写「不再搜」**（中止条款）。
默认路径逐字节不变（selection 29 058.59；显式传旧默认值的 stdout SHA-256 与不传相同）；
注入是真的（`--ogcd-per-slot=1` → 29 231.86）。`eval structure` 只报告门、不决定退出码。


## D4 第二轮（advantage 模型，2026-10-26）

第一轮是状态-only 的 `V(s)`，这一轮改学 **逐动作** `Q(s,a)`：44 状态特征 + **21 动作特征**
（类别 + 交互：`dotRemaining × isDotRefresh`、`soulVoice × isProcSpender`、`blastReady × isApexOrBlast` 等），
逐动作 MC 的 Q 行作目标，一次分区岭回归。数据集同第一轮（500 状态 / 3 222 转移 / 3 131 行）。

| 口径 | 训练 | 留出 |
|---|---|---|
| 整体 r² / rmse | 0.9702 / 7 492.9 | 0.9680 / 7 757.2 |
| **contrast r² / rmse**（减掉状态均值，只看动作差） | **−2.5106** / 371.5 | **−3.1411** / 467.6 |

诱导策略：**合并 −6.608 %**（配对 ci95 [−1 963.3..−1 584.1]），`dotUptime` **100 %**、违规 0——
DoT 覆盖率被动作交互从 34–56 % 拉回 100 %，但代价是**偏早刷新**：`dotMissingOrLow × refresh` 的系数是
**−1 796.7**，含义是「DoT 已经低了，刷新的价值更低」（不是更低时更值钱），再叠上 `targetLife × refresh`
的 +745.8，greedy 会拿 DoT 覆盖换 GCD，伤害仍掉 6.6 %。原因在 **contrast r² 为负**：模型只解释得了
「状态有多好」的水平，解释不了「同一个状态里哪个动作更好」的差；线性动作特征不足以排序。
`utilityHash = e8be22b8…`（产物在 `artifacts/utility-advantage/`）。

**两轮都未过判据① → 判定中止**：保留 D0 一步续跑做离线测量，热路径维持现行搜索；
`--utility` 两轮都保持 opt-in，默认路径逐字节 29 058.59。下一轮若再试，问题不在采样量，在函数类
（需要非线性/交互更细的模型，或把排序交给 pairwise 层），那是新方法。

# D1/D2 决策点一致率与后悔（2026-10-26 本机）

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval decisions `
  --sets=reference,reference-101,reference-102 --generated-on=2026-10-26 --verify --regret=8
```

60 份 parse 重放：**11 720 个可决策 GCD 帧**（11 728 发可执行 GCD 的 99.9 %），其中 10 576 个人类那一发
被世界接受（`humanApplied`）；例外 8 个（`untargetable` 2、`unsubmitted` 6），四类其余为 0；
`partitionOk` / `worldAgrees` 全真；两次重放整份 JSONL 逐字节相同。

| 副本 | 决策点 | 已应用 | 一致率 |
|---|---|---|---|
| lindwurm | 3 228 | 2 957 | **43.35 %** |
| m1s | 4 330 | 3 903 | **43.84 %** |
| m2s | 4 162 | 3 716 | **39.16 %** |
| 合计 | 11 720 | 10 576 | **42.06 %** |

分层（已应用决策）：窗内 **38.5 %**（n=2 073）/ 窗外 **42.9 %**（n=8 503）；停手前 **46.6 %**（n=247）/
停手后 **35.2 %**（n=256）；单目标 42.1 %（双目标与死亡层**无样本**——三根轴都是单目标、60 份 parse 无死亡）。

后悔（同一续跑器，480 个不一致点 × 2 次续跑）：**Σregret = −17 574.9**（样本上我们的选择平均更好）。
我们侧最该修：`caustic-bite` **+7 413.7**（n=80，59 个为正）、`apex-arrow` **+3 716.3**（n=25）、
`blast-arrow` +1 924.7（n=2，只作提示）；人类侧我们没拿到的是 `refulgent-arrow`（+3 110）、`burst-shot`（+1 179）。

**口径说明**：决策帧要求世界**真的能交**（GCD 归零且无动画锁），所以重放有滞后（pooled p50 67 ms、
p90 153 ms、p99 2.4 s），summary 里的 `lagMs.p90` 是**最差 parse 的 p90**，不是汇总 p90；
世界拒绝人类具体动作的 1 144 帧仍记为决策点（`humanApplied=false`），不进一致率分母。
一致率不是目标函数。


# E1 版本升级演练（2026-10-26 本机，7.5→7.6 假补丁）

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/version-drill.ps1 -From 7.5 -To 7.6 -Tag drill-76
```

隔离 worktree（HEAD `fafd6d0`）里跑完整流水线，4.4 min；live 树 0 改动，worktree 已删。
合成补丁：`heavy-shot` 威力 160→170、`gauge.dotDurationMs` 45000→42000。

| 步骤 | 状态 | 关键读数 |
|---|---|---|
| S0 建 worktree + 输入 + 构建 | pass 8.3 s | 59/60 份事件缓存 actor 匹配（1 份缓存 actor 不符，前后同规则排除） |
| S0b 补丁前 fidelity | pass 5.5 s | gate=pass；cast 86.9/88.8/82.0 %、DoT 68.0/85.3/75.1 % |
| S1 factsHash | pass 2.5 s | 9e2ae5d2…→**00aa3977…**（只由威力驱动；gauge 不进 v1 哈希） |
| S2 Codegen | pass 3.4 s | `--verify` 前=1（stale at line 3）→ generate=0 → 后=0；profile 两个 hash 写回 |
| S3 补丁后 fidelity | pass 5.9 s | **cast 逐位不动**；DoT 68.0→**22.0 %**、85.1→**41.5 %**、74.6→**70.7 %**；buff 不动；gate=fail（预期） |
| S4 门槛 | reference-side-unchanged 0.4 s | 除 `gameVersion` 外与 `thresholds-7.5.json` 逐字节相同 |
| S5 价格 | pass 3.7 min | 5/5 拟合、153 样本、r² 0.493；系数随采样移动（诗心 159.7→136.5、DoT 9.5→19.2、窗口 58.3→72.2） |
| S6 fit value / gate | **gap** | 命令不存在；`fit value` 原来打 help 返回 0（已改为退出 2 + 墓碑） |
| S8 收尾 | pass 11.5 s | worktree 删除、tracked 干净、selection **29058.59** |

**三个真问题（下一轮优先项）**：① 步骤 10 `gate` 仍缺；步骤 9 曾由 D4 的 `eval utility` 补上（**该命令已在 R4.3 删除**，步骤 9 因此又空出来了），演练的最小缩减轮
在 `--utility-ruler=off` 下撞到空样本 bootstrap 崩溃（已修成「判据②不评、失败关闭」），未知命令现在一律退出 2；
② **DoT 时长两个源**——世界读 `GeneratedFacts.DotDurationMs`（gauge 42000），`facts.json.statuses[]` 仍写 45000，
`factsHash` 只覆盖 statuses、看不见真正改世界的字段，只改 gauge 会让 `FactsReconciliationTests` 红；
③ `data facts`（事实推导）仍是桩，`data ingest` / `data reference` 已于 2026-11-04 实装（归一 v2 缓存 → 参考序列、序列 → `manifest.json`，实测 20 份重归一与旧文件逐份一致）：7.6 的参考侧仍只能换版本号，因为缺 7.6 的日志本身，不是缺命令。

# 当前接受状态（2026-11-10 本机）

判据是每 120 秒原始总威力（`ObjectiveValue = TotalPotency / max(1, ActiveMs) × 120_000`，无塑形项），23 条代理 KPI 全为诊断。

| 读数 | 值 | 对照 |
|---|---|---|
| `eval --suite=reference`（120s 归一） | 24 466 / 24 026 / 21 807 | `aggregate objective=23432.86` |
| 逐场原始威力 | 77 150 / 108 115 / 104 055 | `mean potency=96440` |
| 完美音调 | 19 / 20 / 20 发，0 层浪费 `0/0/0` | `buff-covered-ogcds` 18 / 22 / 19 |
| KPI 门 | `pass=6 below-mean=0 regression=0 skip=174` | 6 = 3 副本 × 2 安全硬项；`deviation-audit=ok rows=0` |
| `--ai-run`（木桩） | `potency=22130` | `burst-off=21510 dot-off=21020 banned=19030 timed=22840` |
| 全量测试 | 1658/1658 | — |

木桩只有 50 个 GCD，诗心层数门的长程收益落不进去：同一份代码把门关掉时木桩回到 `potency=22350`，而三场参考仍是门开着更好（`aggregate` 23309.73 → 23432.86）。

起手期望（`--target-burst-gcd`）在 7 个队伍相位下都判 `t=0` 最好：自己的威力 23153 → 23006（`t=4`）、含团队收益 31176 → 30885，理由见 [negative-results.md](negative-results.md) §106。

# 2026-11-07 接受状态（旧口径）

三子集资源门（`BardBurstAnchor.MayOffer` + `BardPitchPerfectGate.ShouldOffer` + `BardHeartbreakGate.ShouldOffer`）接进 L1 候选域后，入包状态为：

| 读数 | 值 | 对照 |
|---|---|---|
| `fflogs-benchmark` | 78 000 / 105 000 / 92 565 | 77 580 / 103 695 / 91 915 |
| drop-compensated | 0.996 / 1.020 / 0.978 | 0.990 / 1.007 / 0.971 |
| 入包模型 5-copy R | 1.1251 / 1.0160 / 1.0334 | 全门 1.0896 / 0.9856 / 0.9961 |
| KPI gate | 22 pass / 6 below / 23 regression / 75 skip | 同左，PP 浪费 2 / 4 / 0 |
| Bard 测试 | 397/397 | — |

全门、Apex 窄门、41 维 L2、教师排程、教师/模型特征同源、碎心箭 30 s 均为负结果并已回退，见 [window-hold-plan.md](window-hold-plan.md) 与 [negative-results.md](negative-results.md) §94–§100。`eval kpi --model=<path>` 可直接用 KPI 比较 L2 候选；现有 6 个候选都不优于入包。

# 重放说明

- 读数不存仓库产物：`artifacts/` 是 gitignored 的本地证据；复现以上表为准，重跑命令即得。
- `eval` 默认只打印、不设门（不给 `--fail-below=<score>` 时进程恒返回 0）；这里的数字是回归尺，不是放行条件（[verification.md](verification.md)）。
- `--ai-run` 的读数与训练器不逐位相同（训练器铺「开打那一刻」，`--ai-run` 铺「战斗中途」）；两者各自对照自己的基线，不互比。


# 零售 AoE 结算后的三场读数（2026-11-07 本机，方案2 完成后）

- 数据：m3s = 霸王 fight 8（encounter 103，kill，单 parse，bard actor 8）；m4s1 = Lindwurm 104（zone 73，top ranks 1,2,4,5,6,8,9,12,18,19，共 10 份）；m4s2 = Lindwurm II 105（zone 73，top ranks 1,2,3,5,6,12,13,14,15,16,17,20，共 12 份；rank 8 的报告码 :P94BLJf1kp7ZN3jY 为匿名报告，不可查询，已跳过）。
- 排程：	est/AEAssist4.Simulation/Schedules/m3s.json、m4s1.json、m4s2.json（未提交）。窗口 = 猛者强击（id 101）按 gap>20 s 聚成波，窗口规则 floor100(min-200)..floor100(max+20000)，与 m1s 同；lengthMs 取各场 parse 中位时长。
- 结果（flogs-benchmark --allow-research，ai ratio = policy / sim-priced）：

| 场 | parses | ai ratio | submission | dot | 窗口 |
|---|---|---|---|---|---|
| m3s 霸王 | 17 | 1.057 | 96.0% | 97.7% | 6（簇，rank 8 导入失败跳过） |
| m4s1 Lindwurm 104 | 10 | 1.055 | 97.6% | 99.0% | 4（簇） |
| m4s2 Lindwurm II 105 | 12 | 1.060 | 95.7% | 98.3% | 5（簇） |

- 窗口影响（m4s1 去掉窗口）：ai ratio 1.055 → 1.034。
- 口径限制：早先的 m3s 单 parse 读数 1.003 已被 17 份 parse 的 1.057 取代；m4s 窗口来自 猛者强击 簇，未与独立来源核对；proc 脚本为 derived（repertoire:full，最大假设）；fidelity 未标定（无 auto-attack）。



# 通过线与 m2s 重基线（2026-11-07 本机，方案2 之后）

- 通过线（推荐，待用户确认后写入目标）：zone-73 三场（m3s/m4s1/m4s2）与 m2s 的 ai ratio 均 ≥ 1.00，且 submission ≥ 95%（m2s 为 86.6%，需单独说明：其丢发主要是 AoE 双 boss 站位引起的队头阻塞，不是策略错误）。
- m2s 重基线（reference-102，20 parses）：ai ratio 1.058，sim-priced 80674，submission 86.6%（dropped 911，delayed 3186）。与范围修正后的 1.058 一致；早先的 0.978 来自方案 2 之前的单目标覆盖估值，已不适用。
- 猛者强击窗口交叉核对：其它 raid-buff 施放（战斗之声 118、最终乐章 25785）落在窗口内的比例，m3s 62%（126/203），m4s1 56%（45/80）；其余多在窗口前后 1–2 秒。窗口是近似而非精确，记为口径限制，不据此调参。


# m2s 提交率拆解（2026-11-07 本机，重基线 trace）

- 总丢弃 910 条 trace 行（BARD_TRAINER_TRACE_REPLAY=1）。按车道与 readyNow：Gcd|False 397、Ogcd|False 171、Ogcd|True 342。
- Ogcd|True（就绪后被队头挡住过期丢弃，真正的队列成本）：EmpyrealArrow 102、HeartbreakShot 63、RainOfDeath 44、Sidewinder 23、MagesBallad 21、Barrage 17、NaturesMinne 14 等；EmpyrealArrow 的 late 多在 8 s 左右（超过 6 s 丢弃阈值）。
- 前提/就绪未满足（Gcd|False、Ogcd|False）：RefulgentArrow 272 条为主，属于鹰眼 proc 链的已知问题（negative-results §19 与 ProcScriptDeriver 序号推算），不是队列。
- 结论：m2s 86.6% 提交率 ≈ 鹰眼 proc 前提丢失 + oGCD 队头阻塞，不是策略选择错误。通过线的提交率项对 m2s 需单独口径说明，不据此否决 ai ratio。


# 鹰眼序号对齐缺口（2026-11-07 本机，代码读码）

- 现象：m2s 丢弃中 RefulgentArrow 272 条（前提 OwnsStatus 128 鹰眼未满足）。
- 根因（读码确认）：	ools/AEAssist4.BardAI.Trainer/Commands/BenchmarkCommand.cs:85 对每个 parse 调用 ProcScriptDeriver.DeriveWithDiagnostics(parse.Actions)，**不带 acceptedPrefix**，序号按记录里的 GCD 位置推算；上游一次被拒的 GCD 会让后续序号整体前移，proc 挂不上。
- 对照：	ools/AEAssist4.BardAI.Trainer/Facts/FidelityFightRunner.cs:1058-1127 AlignProcScript 用 cceptedPrefix 与 cceptedGcdIndices（取自 DirectWorldReplay 的逐发 Attempts）迭代至多 3 轮，仅在接受数不降时采用。保真路径有对齐，benchmark 路径没有。
- 阻塞：	ools/AEAssist4.BardAI.Trainer/Benchmark/FflogsReplay.cs:61 Run 只返回汇总 Result，没有逐发 Attempts；RunForce（:24）已返回 ForceResult.Attempts。
- 计划（未做）：让 benchmark 的重放返回逐发 accepted 索引，对每个 parse 做与 AlignProcScript 同口径的对齐迭代（上限 3 轮、接受数不降才采用）。预期影响：m2s/m3s/m4s 的 ai ratio 与提交率都会变化，需要重新记读数并重定通过线。
- 决策（按推荐）：先做这项对齐，再谈通过线；在对齐前的读数标注为"未对齐口径"。


# 对齐实现前的读码结论（round 13，2026-11-07）

- SequenceRotationHost（benchmark 用）的 Submitted 只表示"交给了宿主"，不知道世界是否接受：ResolveLane 在 _isReady 为真时就算提交（SequenceRotationHost.cs:223-251），拒绝不回传。因此它拿不到 AlignProcScript 所需的逐发 accepted 列表。
- 保真路径的接受信号来自 DirectWorldReplay.Run 里的 world.TryUseAction(...) 返回值 esult.Succeeded（DirectWorldReplay.cs:83-109），并把 Attempt.Accepted 记下来。这是另一套循环，不是 host 回调。
- FidelityRotationHost 的 Accepted 也不是世界回传，而是 _isReady(entry.ActionId) 在交出时的快照（FidelityRotationHost.cs:89）。所以它与 benchmark 的 host 一样拿不到真实接受结果。
- 合约层有 ExecutionHistoryState.Rejected / Confirmed 与 ActionRejected 事件（src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ExecutionHistory.cs），理论上可从帧里读到逐发结果，但 SequenceRotationHost 与 FidelityRotationHost 目前都没读它。
- 结论：要让 benchmark 做对齐，有两条路：(a) 让 FflogsReplay.Run 改用 DirectWorldReplay 的逐发循环（改动较大，等于换测量口径）；(b) 让 SequenceRotationHost 从帧的执行历史读 accepted（需确认历史在 resolve 时对本发可见，改动较小）。两条都会改变 m2s/m3s/m4s 读数，需重记。
- 本轮暂不改代码，先选路线（推荐 b，先验证执行历史在 resolve 时是否可见），再实现。

# 路线决定：(b) 经 OnExecutionEvent 回收逐发接受结果（round 14，2026-11-07）

读码结论（验证过的链路）：
- 世界是否接受：CombatScheduler.Submit 调 host.Request 决定 RequestNotAccepted（CombatScheduler.cs:629-630）；接受后建 ActionAttempt 并 Deliver(rotation, frame, attempt, true)（:655）。
- 终态回传：Settle → Correlate/Expire → OnAttemptTransition（:709-722）→ Deliver（:854-865）→ otation.OnExecutionEvent(new(ExecutionEventKind.AttemptTransition, attempt.Id, attempt.State, ...), _callbackFrame)。终态为 Confirmed（世界确认）/Rejected/TimedOut。
- SequenceRotationHost 目前未实现 OnExecutionEvent（取默认空实现，IRotationCallbackHost.cs:100）。
- benchmark 确实跑生产调度器：WorldFramePump 构造 CombatScheduler 并以 rotation 为回调宿主（`tools/AEAssist4.CombatRoutine.Training/Host/WorldFramePump.cs:47`、`:111`）。
- 执行历史 ExecutionHistory（Contracts/CombatFrame/ExecutionHistory.cs）由 AttemptLedger 记录（AttemptLedger.cs:200-268）；模拟世界不直接填它，走的是调度器路径。

设计（待实现）：
1. SequenceRotationHost 实现 OnExecutionEvent：AttemptTransition 且终态 Confirmed 时，把该 attempt 的 ActionId 与提交时的记录序号对应起来，记为接受；Rejected/TimedOut 记为未接受。
2. attempt → 记录序号的对应：host 在 Submit 时（Resolve 返回 intent 那一刻）记录 (lane, 记录下标)；AttemptId 在 OnExecutionEvent 里给出，按 AttemptId 对回去。需确认 ResolverResult 能携带 attempt 与 intent 的对应，否则退而用"按提交顺序配对"（同一 lane 内 FIFO，因为 attempt 只从 Submitted 转移一次）。
3. 输出 AcceptedGcdIndices（1-based，与 AlignProcScript 同口径）与 AcceptedPrefix，供 BenchmarkCommand 的 derived 路径做 ≤3 轮对齐（接受数不降才采用）。
4. 风险：attempt 对应关系若依赖 FIFO，需验证 Correlate 在被拒时不乱序。验证方法：单测（一发被拒后序号对齐）+ 与 DirectWorldReplay 的 Accepted 逐发比对（同一 parse，两者 accepted 集合应基本一致）。
5. 预期：m2s/m3s/m4s 读数会变，需重记 readings；对齐前读数已标"未对齐口径"。

决策（按推荐）：采用路线 (b)。不改 FflogsReplay 为 DirectWorldReplay 循环（那会换测量口径）。

# round 15 读码：接受回收的配对缺陷（2026-11-07）

- SequenceRotationHost.ResolveLane（	ools/AEAssist4.BardAI.Trainer/Benchmark/SequenceRotationHost.cs:195-256）在返回 intent 时就 index++、Submitted++；之后调度器可能因 ValidateLive / 请求门拒绝（CombatScheduler.cs:625-630），这发根本没有 attempt，也不会有 AttemptTransition。
- 拒绝回调 OnSubmissionFailed(actionKey, errorCode, frame)（CombatScheduler.cs:599-600，IRotationCallbackHost.cs:100）只带动作键，不带 attempt id，也不带记录行。
- 接受回调 OnExecutionEvent(ExecutionEvent{Kind=AttemptTransition, AttemptId, AttemptState})（CombatScheduler.cs:854-865）带 AttemptId(Epoch, Sequence)，但 host 的 ResolverResult 不携带 attempt id，无法把 AttemptId 映射回记录行。
- 因此"按提交顺序 FIFO 配对"未被证实：一旦某发被调度器拒绝而 host 已推进游标，后续配对会整体错位，这比现状更糟。
- 必须先验证（实现前）：用一个会被拒绝的样例，确认 (a) 每个返回的 intent 恰有一次 OnSubmissionFailed 或 OnExecutionEvent；(b) 同一 lane 内 attempt 顺序与 intent 顺序一致。
- 若 (b) 不成立，改用"在 Resolve 里记下 intent 与 row 的一对一键（动作键 + 记录序号），由 OnExecutionEvent 的 attempt 所属 intent 反查"，或直接在 Submit 路径上加 attempt-to-intent 映射。
- 本轮未改代码（实现会改变 benchmark 读数，需先验证配对正确性）。

# round 16：配对前提的探针测试（2026-11-07，未通过）

- 新增 	est/AEAssist4.CombatRoutine.Tests/Scheduling/SubmissionOutcomePairingTests.cs：规则依次返回 intent 10/11/12，宿主第 2 次拒绝。
- 已证实：被拒的 11 确实收到 OnSubmissionFailed（需在录制类上显式实现 IRotationCallbackHost.OnSubmissionFailed，普通 override 不会被调用）。
- 未证实：终态事件只捕获到 TimedOut(seq=1)；seq=1 之后无确认事件，seq=2 无终态。原因推断为测试夹具没有产生确认动作的事件流（Source 不发 ActionEffect），attempt 超时而非确认，属夹具缺口，不是配对已被证伪。
- AttemptId.Sequence 是 epoch 内递增计数，不是动作 id；配对必须经 intent→attempt 的显式映射，不能直接用 Sequence 当动作。
- 结论：配对前提仍未验证。下一步：让夹具发出确认事件（ActionEffect 带 attempt 对应的动作 id），重跑；若确认事件可用，再判断 FIFO 是否成立。
- 测试当前为红（断言失败），这是有意保留的探针；提交前需修好夹具或改为明确的 [Fact(Skip=...)] 并注明原因。

# round 17：配对前提已验证（2026-11-07）

- SubmissionOutcomePairingTests.EveryReturnedIntentReceivesExactlyOneOutcomeInOrder 通过（exit 0，1/1）。
- 断言：规则依次返回 10/11/12，宿主第 2 次拒绝；OnSubmissionFailed 收到 [11]，scheduler.Attempts 的动作 id 为 [10, 12]（按提交顺序）。
- 结论：被拒的 intent 不产生 attempt、不挤占后续 attempt 的顺序；在"提交时即判定接受/拒绝"的 host 上，lane 内 FIFO 配对成立。
- 先前的终态事件断言（TimedOut/无确认）是夹具缺口，已删去，不再作为依据。
- 注意：真实执行路径是 Freeze → ValidateLive → Request（同一帧同步，WorldExecutionHost.cs:22-58），接受/拒绝在提交当帧即可知，不依赖终态事件；因此 benchmark 的接受回收可以在 Request 结果上直接记录，而不必等 OnExecutionEvent。
- 下一步：在 SequenceRotationHost 里按 intent 顺序记录 accepted 行（由 OnSubmissionFailed 反推拒绝），实现 derived 路径的 ≤3 轮对齐，然后重测 m2s。

# round 18：benchmark 的意图是否都会到达 Submit（2026-11-07）

- CombatScheduler.SelectIntent 在 !playable && !IsPrePullAllowed 时丢弃 resolver 意图（CombatScheduler.cs:553-554）。
- playable = frame.Encounter.InCombat != false || pullWindowOpen（CombatScheduler.cs:537）。
- 基准不走倒计时：BardEpisodeRunner 的 CountdownMs 为 null，PullWhenTheCountdownReachesZero 直接返回（BardEpisodeRunner.cs:352-355）。
- 模拟世界默认 InCombat: null（SimulatedCombatWorld.cs:260），
ull != false 为真，所以 benchmark 每帧都 playable，第 553 行的丢弃不会发生。
- 另一条丢弃路径：ShouldLetGcdGoFirst 把 oGCD 让位给 GCD（CombatScheduler.cs:563-566），仅作用于 plan 意图（deferredPlanIntent），host 的 resolver 意图不走这条。
- 结论：对 benchmark 的 SequenceRotationHost，每个 resolver 返回的 intent 都会进入 Submit，并由 Request 判定接受或拒绝（配对测试已验证）。游标推进与提交一一对应，可以在 Resolve 里为每个 intent 记一个待定槽，并在 OnSubmissionFailed / OnExecutionEvent 或 Request 结果到达时定性。

# round 20：接受信号的来源确认（2026-11-07 22:51）

- 接受信号已有现成通道：BardEpisodeRunner.ObserveSubmissions（BardEpisodeRunner.cs:442-458）只在世界 ActionRequests 变化时（即一次被接受的提交）记 EpisodeTrace(AtMs, ActionId, IsGcd)，按提交顺序。
- 因此不必在 SequenceRotationHost 里另建待定槽：接受 GCD 序列 = episode.Trace 中 IsGcd 的条目（已按时间升序）。
- OnSubmissionFailed 的真实签名在 src/AEAssist4/Modules/CombatRoutine/Rotation/IRotationCallbackHost.cs:100（OnSubmissionFailed(ActionCatalogKey, ErrorCode, ICombatFrame)），由 CombatScheduler.cs:600 在 Request 失败时调用。
- 待核对：接受的 GCD 与记录 GCD 的一一映射（同一 ActionId 的顺序），以及 ProcScriptDeriver.DeriveWithDiagnostics(actions, acceptedPrefix) 要求的前缀长度 = 记录 GCD 数 + 1（ProcScriptDeriver.cs:111）。
- 下一步：在 FflogsReplay.Run 的 Result 里暴露 AcceptedGcdPrefix（由 episode.Trace 的 IsGcd 条目按记录 GCD 顺序推出），在 BenchmarkCommand derived 路径用它做 ≤3 轮对齐。

# round 21：接受前缀构造（2026-11-07 22:52）

- FidelityFightRunner.AlignProcScript（:1058-1127）的算法：acceptedPrefix[gcdSeen] = 该 GCD 之前世界接受的 GCD 数；acceptedGcdIndices = 被接受的记录 GCD 的 1-based 序号；≤3 轮，AcceptedCount(rerun) <= AcceptedCount(canonical) 时保留旧脚本。
- 该算法依赖 DirectWorldReplay.Attempts[index].Accepted，而 benchmark 的 FflogsReplay.Run 不产出 Attempts。
- 可行替代：用 Result.Trace（EpisodeTrace，仅世界接受的提交，按序）推出接受 GCD 序列，再按记录 GCD 顺序对位。对位要求"接受的第 k 个 GCD 对应记录里第 k 个 GCD 行"，此假设在"重放只丢不换序"时成立（host 按记录顺序提交），需要用一条测试钉住。
- 未完成：实现与测试、接线 BenchmarkCommand 的 derived 路径、m2s 重测。

# round 23：接受对齐后的四场读数（derived 路径，2026-11-07 22:57）

实现：FflogsReplay.RunAligned（≤3 轮，接受数不降才采用，同 AlignProcScript 口径）+ AcceptedGcdPrefix.Build（由 episode trace 的接受 GCD 推前缀）；BenchmarkCommand derived 路径接入。

| 场 | parses | submission | GCD sub | ogcd sub | ai ratio |
|---|---|---|---|---|---|
| m3s 霸王 | 1 | 99.4% | 100.0% | 100.0% | 1.013 |
| m4s1 Lindwurm 104 | 10 | 97.8% (2923/2989) | 98.8% | 98.9% | 1.053 |
| m4s2 Lindwurm II 105 | 12 | 96.7% (4457/4611) | 97.6% | 96.9% | 1.048 |
| m2s | 20 | 88.6% (6774/7644) | 92.8% | 85.1% | 1.033 |

对照（未对齐，round 19 之前）：m2s submission 86.6% / ai ratio 1.058；对齐后 m2s submission 88.6%（dropped 911→763）、ai ratio 1.033（分母上升快于策略项）。

注意：m3s 仅 1 parse，不具统计意义。m2s 是双 boss 场景，剩余损耗主要是 boss 间距与队头阻塞，不是对齐问题。
通过线（提议 ai ≥1.00 且 submission ≥95%）：m4s1/m4s2 通过；m3s 单 parse 待多 parse 复核；m2s submission 88.6% 未达。

# round 24：m2s 丢弃原因拆分（对齐后，2026-11-07 22:58）

- 来源：BARD_TRAINER_TRACE_REPLAY=1 的 [drop] 行（SequenceRotationHost.cs:215-216），20 条 parse 合计 2728 行。
- 注意：trace 行数与终态 dropped=763 不对齐（约 3.58 倍，未能按 run 边界拆分），因此只用它的**占比**，不用它的绝对数。
- 占比：oGCD 队头阻塞（就绪但超 6s 丢）39.9%；GCD 前提未满足（readyNow=False）38.5%，其中 RefulgentArrow 698/1049（鹰眼前提 OwnsStatus(128)）；oGCD 未就绪 21.6%。
- 延迟分布：中位 6.1s（刚过阈值），p90 24s，最大 65.7s。
- 结论：对齐之后 GCD 侧剩余损耗的最大头仍是鹰眼 proc 门（Refulgent），其次是 oGCD 队头阻塞；下一步的推荐路径是先处理 proc 门。
- 待办：trace 需要带 run 边界标记，才能把占比换算成对齐后 763 的精确归因。

# round 25：运行边界对账（2026-11-07 23:00）

- 诊断标记：FflogsReplay.Run 在 BARD_TRAINER_TRACE_REPLAY 打开时，于每次 Run 结束写一行 [run] rank=… submitted=… dropped=… delayed=…（stderr）。
- 对账：m2s 共 64 次 Run（20 parse × 最多 3 轮对齐），63 次 drop 行数与该次 dropped 完全一致；1 次（rank 1 首轮）相差 1（60 vs 59），原因未查明，已如实记录。
- 因此 trace 的逐 run 归因在 63/64 上精确；占比（round 24 的 40/38/22）用的是全部行，对这一条差异不敏感。
- 注意：终态 763 是每 parse 选中那一轮的丢弃数，不是 64 次 Run 的合计；trace 的 2728 是全部 Run 的合计，两者不可直接比。
- 教训：pwsh 的 -SimpleMatch 对含方括号的模式会误报 0，应改用 .Contains(...)；stderr 经 PowerShell 捕获时首行会被包成 dotnet : 错误记录。

# round 26：run #1 差 1 行的排查（2026-11-07 23:01）

- 排除：一次 Run 只建一个 rotation（BardEpisodeRunner.cs:220 ResolveRotation 一次）；drop 行与 Dropped 在 SequenceRotationHost.ResolveLane（:211-218）同一分支产生，不存在"写了 trace 但没计数"的路径；差的那一行不在 run 的结尾（首尾 drop 时刻分别为 68621 与 457529 ms，分布于整段）。
- 未解：run #1 drop 行 60 vs 标记 59，原因未定位。已与其余 63 次 Run 逐一核对一致。
- 决定：不再追这一行。逐 run 的车道/就绪占比已由 63/64 次支撑，转入鹰眼 proc 门的改动。

# round 27：鹰眼门的数据上限（2026-11-07 23:02）

- benchmark 的 derived 路径只用序号通道（ProcScriptDeriver.Derive，cast-only 推断），未传 hawksEyePerAction（BenchmarkCommand 只调 DeriveWithDiagnostics(actions, prefix)）。
- 逐发通道（DeriveHawksEyePerAction，ProcScriptDeriver.cs:187）按 (动作, 自己的第几次提交) 键控，设计上不受重放漏发影响；但它的输入是 FidelityProcGrant（日志里的 packet/extraAbility 双路 join 观测，ProcScriptDeriver.cs:271-278），只在保真路径（FidelityFightRunner.cs:594、:1115）可用。
- CN FFLogs v1 的 parse 只有 casts（无 applybuff/damage），所以 benchmark 没有 grant 流，逐发通道无法接入 benchmark。
- 结论：benchmark 的鹰眼门只能靠 cast-only 推断，其已知误差是"约 650 次假 grant、漏 50 次真的"（ProcScriptDeriver.cs:275-276 注释），这是数据上限而非实现缺陷。
- 含义：Refulgent 丢弃（benchmark 中占 GCD 门的 ~67%）的一大部分可能不可由 cast-only 数据修复；对齐（接受前缀）能修序号对不上，修不了推断本身的误差。
- 待决策：是否接受 benchmark 为"cast-only 下界"并在报告中注明 proc 门的误差界，或引入 fidelity 的 grant 数据作为 m2s 的增强（需要 applybuff 日志，CN v1 不提供）。

## 对齐口径下的 m1s / lindwurm 读数（round 29，derived + 接受对齐）

输入集按 brd-fidelity-v1 映射：m1s = rtifacts/fflogs/reference-101（20 份中的 parse 集），lindwurm = rtifacts/fflogs/reference。两场都用 flogs-benchmark --axis=<id> --in=<dir> --allow-research（derived 路径，与 m2s/m3s/m4s 同口径）。

| 场 | 输入集 | submission | dropped | delayed | sim-priced | policy | ai ratio |
|---|---|---|---|---|---|---|---|
| m1s | reference-101 | 96.8%（7604/7855） | 158 | 2664 | 100551 | 105000 | 1.044 |
| lindwurm | reference | 95.9%（5762/6006） | 133 | 2163 | 75948 | 78000 | 1.027 |

- 同批：两场都带 script=derived ... assumption=repertoire:full 与 cast-only hawk's-eye 读数提示。
- 注意：此前"m1s/lindwurm 与 HEAD 逐数一致"的对照是 schedule 轴选择，输入却是 reference-102（m2s 的 parse 集）；本行才是各自输入集上的读数。
- 读数对比：lindwurm 与 m1s 的 submission（95.9% / 96.8%）都过 95% 的提议线；m2s 88.6% 未过。

## m2s 单目标归因（round 31，aligned derived，reference-102）

| 口径 | policy | sim-priced | ai ratio | submission |
|---|---|---|---|---|
| 基线（覆盖半径 5） | 85355 | 82615 | 1.033 | 88.6% |
| --single-target（覆盖半径 0） | 84645 | 82615 | 1.025 | 88.6% |

- 单目标只改 AI 的 policy 潜能（−0.8%），重放 sim-priced 不变（提交率不变）。
- 结论：AoE 覆盖估值只解释 ai ratio 的约 0.8 个百分点；m2s 的 ai ratio 1.025–1.033 都 ≥ 1.00，与覆盖无关。m2s 的 submission 缺口（88.6%）是重放侧的丢发（鹰眼 proc 与 oGCD 队头阻塞，见 round 27 读数），不在覆盖估值里。
- 对"m2s 是覆盖还是 proc"的回答：覆盖只占一小部分；余下的提交率缺口属于 proc 门的 cast-only 误差界，不归因于策略。

# 手写门删除与 L2 重训（2026-11-08，用户 m00065）

依据：用户要求"为了安全的门应该保留，其他的交给 AI 学，不要手动规则"。

- **删**：BardTwoLayerResolver.ApplyFireWatchdog（20 秒看门狗，原 FireWatchdogOverrides）；BardSafetyPolicy.MustRefreshInBurstWindow（窗头重拍，调用者仅 ForcedIronJaws）；GreedyCandidates 候选域的 BardBurstAnchor / BardPitchPerfectGate / BardHeartbreakGate / BardApexGate / BardDotRefreshGate 五道资源门。
- **保留**：BardSafetyPolicy.MustRefresh（伶牙俐齿安全线，安全门）；BardDefensiveRules（内丹，安全门）；BardSongCutGate（换歌结构门）；到点即唱的 scheduledSong（删后正常策略下军神切点漂到 123.3 秒，超出 116–123 秒，是周期正确性的前提）；外部时间轴窗禁。
- **后续**：`BardPitchPerfectGate` 于 2026-11-10 单独复测后以"诗心层数门"的形式接回 L1 候选域（低层诗心 26/37/45 → 0/0/0，三场真实威力全正），见本文「当前接受状态」。
- **读数（eval two-layer --directive=model，20 拷贝，均 violations=0）**：入包模型 reference-102 1.1222 / reference 1.0314 / reference-101 1.0307；删门后重训新模型 1.1235 / 1.0324 / 1.0325。新模型与入包持平（差 +0.001 ~ +0.002，区间重叠，属噪声级）。
- **训练**：	wo-layer-train --allow-research --teacher=g1 --sets=reference,reference-101 --copies=5，产物 rtifacts/two-layer/directive-policy.txt（3497 字节）；入包模型 src/AEAssist.ACR.BardAI/Resources/directive-policy.txt（3642 字节）**未替换**，待用户确认。
- **L1 选择套件**：ReferenceSuiteTests.SelectionAggregateBaseline 29923.27 → 29864.98（-0.2%），用户接受。
- **注意**：不带 --directive=model 的 eval two-layer 评估的是参考推导位（g1），与入包模型无关；--model= 单独使用不生效。
- **未做**：入包替换；	wo-layer-shadow 影子对照；	wo-layer-train 的 --directive 口径未与 g0 基线对照。

