# 诗人 Top20：现行状态表

只记实测事实与出处。计划与判据见 [2026-11-01-bard-top20-delivery-plan.md](2026-11-01-bard-top20-delivery-plan.md)；门禁的拟议变更见 [2026-11-01-bard-gates-review.md](2026-11-01-bard-gates-review.md)。

基线身份：`HEAD 43b794fa8691676dd19cf438c7992e1d3beb3e3c` 加工作区内容（工作区 dirty，不是干净 HEAD）。SDK 10.0.101，Windows 10.0.26200，i7-12700K，31.8 GB。机器可读清单在 `artifacts/reports/w0/run-manifest.json`，W0 明细见 `artifacts/reports/w0/w0-report.md`。

## 阶段

| 阶段 | 状态 | 已完成的具体版本与命令 | 未完成范围 |
|---|---|---|---|
| W0 复现基线与数据冻结 | 进行中 | `data audit`（`artifacts/reports/data/top20-audit-w0.json`）与三次逐集 `fidelity`（`artifacts/reports/fidelity-w0/*.json`）均 exit=0，读数与 2026-10-30 逐项相同；`dotnet build AEAssist4.sln -c Release` 0 警告 0 错误；门禁九步连续四轮 exit=0 | 独立测试集 UNTESTED；`data score` 端到端 UNTESTED（`top20-results.jsonl` 不存在）；`P_raw` / `P_effective` 两侧 ledger 无生产者 |
| W1 外部事件因果与目标生命周期 | 已完成 | 行级 cast 对账表（`--cast-ledger`）三场产出：`artifacts/reports/w1/{lindwurm,m1s,m2s}-casts.jsonl`，守恒逐条成立（5932+11=5943、5932+0=5932；7797+16=7813、7797+0=7797；7575+16=7591、7575+0=7575）；未匹配原因**六档互斥**，`late` 与 `never submitted` 三场全为 0，残差只剩动作表缺口（4/7/6）、队列没轮到（5/0/0）与真实拒绝（2/9/10）；世界补了两车道各一格的 500 ms 动作队列（窗口取自 `CombatScheduler.ActionQueueWindowMs`），配对改落 cast 边，`unmatchedWorld` 三场归零、recall 95.12/96.89/93.02 → **99.81/99.80/99.79 %**、precision 全部 100 %；事件账手算反例 10 条（`EventLedgerCounterexampleTests`）、生命周期手算反例 3 条（`TargetLifecycleCounterexampleTests`）、对账表 16 条（`FidelityCastLedgerTests`）全绿；§10 人工复核已完成：冻结 `jHtGCRBJZQ83MD6X` fight 1，逐 actor 时间轴 + 40 条逐条核对（29 一致 / 8 AoE 双落点 / 3 无伤害事件）+ rank1 全部 335 条与原始 `events.jsonl` 机器对账 0 条不一致；明细见 `artifacts/reports/w1/{w1-report,w1-manual-review}.md` | 双 boss 实例下的 `dot` / `dotAll` 报告口径未回核（本轮只核 cast 账与世界伤害账）；动作表缺口 7551/7553/7554 未修（归 W2）；`dot` 与 `allTargets` 仍不达认证线，本轮未动那两条判据 |
| W2 删除旧策略与统一动作协议 | 未开始 | — | 全部；生产仍有旧 `Select`、恢复择优与 fallback |
| W3 真实帧预算内选方法 | 未开始 | — | 全部 |
| W4 真实终局教师 | 未开始 | — | 全部 |
| W5 模拟对照验收 | 未开始 | — | 全部 |
| W6 部署 | 未开始 | — | 全部 |

## 门禁（`.github/workflows/gate.yml` 九步，本机 `artifacts/gate-run.ps1`）

| 步骤 | exit | 用时 |
|---|---:|---:|
| Facts export | 0 | 0 s |
| Codegen verify | 0 | 0 s |
| KPI read-only | 0 | 4 s |
| Test (ci filter) | 0 | 28 s |
| Fidelity | 0 | 1 s |
| Planner | 0 | 48 s |
| Planner execution loop | 0 | 3 s |
| Benchmark gate | 0 | 96 s |
| Analyzer tests | 0 | 1 s |

本机与 CI 的两处偏差（VSTest testhost 不可用、`%TEMP%` 不可写）记在 `docs/combat-routine-release-baseline.md` 的「本机（开发机）与 CI 的两处已知偏差」。`artifacts/gate-run.ps1` 不替代 CI。

## 保真（棘轮与认证是两件事）

| 副本 | parses | cast | dot 主目标 | dot 全目标 | buff(141) | 棘轮门 | 认证 |
|---|---:|---:|---:|---:|---:|---|---|
| lindwurm | 20 | 99.81% | 100% | 100% | 98.68% | pass | FAIL |
| m1s | 20 | 99.80% | 95.85% | 85.64% | 100% | pass | FAIL |
| m2s | 20 | 99.79% | 83.57% | 73.42% | 98.98% | pass | FAIL |

cast 一列是 W1 补上世界动作队列并按 cast 边配对之后的值（改前 95.12 / 96.89 / 93.02 %），出处 `artifacts/reports/w1/*.json`；`dot` / `allTargets` 本轮一位未动。认证线上的 cast 已过 99 %，`critical-mapping` 与 m1s/m2s 的 `dot-all-targets` 仍 FAIL。

棘轮规则是 `floor(measured - 2.0 pp, 0.1 %)`、clamp `[0.60, 0.99]`、永不超过实测（`config/fidelity-thresholds.json` v7.5）。认证线是 99 / 95 / 95 / 100，三场全 fail，逐项计数见 `artifacts/reports/fidelity-w0/*.json` 的 `certification.items`。

## 性能

`replan high-pressure frames`（`artifacts/CombatRoutineBenchmarks/benchmark-results.md`，warmup 10 000 帧、measurement 100 000 帧）：p95 918 000 ns、p99 1 102 100 ns、max 2 368 300 ns、无方案率 0.07%、`lastStop=Deadline`。

W3 退出线 p99 ≤ 1 ms、max ≤ 2 ms、提前量 ≥ 200 ms：**p99 与 max 都超**。

## 数据

| 事实 | 读数 |
|---|---|
| 清单行 / report / player | 60 / 60 / 53 |
| 排除 | 0 |
| 13 条门 | 10 PASS、`cluster-count-floor` / `encounter-identity` / `environment-completeness` 三条 UNTESTED |
| `datasetHash` | `948262c471ad0ab80cdb3f96fcc7bd3a2ef26f1c970fa731962e4afb400f5a12` |
| 上一版 `datasetHash` | `47799fc0f2d0cf2be4e7653ca7f9697059508ecc000f7d251b1017b50dba8c4e` |

`datasetHash` 变化只来自 `artifacts/fflogs/reference-102/reference-sequences.jsonl` 在 2026-10-31 的重写（684384 → 684381 字节）。20 份逐份与原始缓存内容全等，差异是 `rank` 编号、Unicode 转义与行尾；60 条 row 的身份与时长新旧一致。旧字节流不可复现。

## 两条历史宿主失败

仍红，且 HEAD 同样红，`gate.yml` 的 `--filter` 已排除：

- `AEAssist4.CombatRoutine.Tests.Scheduling.PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety`（`PriorityRequestTests.cs:98`，`Expected: 1 / Actual: 2`）
- `AEAssist4.CombatRoutine.Tests.Scheduling.DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements`（`DetachedSettlementClockTests.cs:156`，`Expected: 117100 / Actual: 139100`）

## 已核实的反证

计划 §3 第 5 条与 gates-review §3 指控 `Top20ScoreCalculator` 有「逐副本跨 fight 污染」与「seed 截断重采样错误」，两条都不成立。`Top20ScoreCalculator.cs:327-328` 在重采样前用 `pairs.Select(pair => pair.Row.ReportGroup).Distinct()` 过滤聚类；`BuildClusters` 按 `Row.ReportGroup` 分组；`SuperiorityPValue` / `ComputeKpis` / `ComputePrecision` 共用同一条 `usedClusters` 与各自独立的 `ScoreRandom` 流；`ComputePrecision` 的 seed 上界是 `fightPairs.Min(pair => pair.Ai.Length)`。⇒ §3.5 不需要「先修才能用」。

## 未关闭的缺口

| id | 状态 | 缺口 |
|---|---|---|
| sealed-test-set | UNTESTED | 60 份全为开发可见，`sealedAvailable=false` |
| data-score-end-to-end | UNTESTED | `artifacts/reports/data/top20-results.jsonl` 不存在 |
| p-effective-ledger | 未实现 | 两侧 `P_raw` / `P_effective` 无生产者 |
| party-weight | 未认证 | `w_party` 默认 0；已进 `settingsHash`，无认证读数 |
| cluster-count-floor | UNTESTED | 最小有效样本数未定 |
| encounter-identity | UNTESTED | reference-101/102 的 `patch` 为 `unknown` |
| environment-completeness | UNTESTED | 缺 `potion-conditions` 与 `target-lifecycles` |
| critical-mapping-denominator | UNTESTED | 分母只覆盖 cast，未含药 / 自动攻击 / 资源与状态事件 |
| index-only-decision-chain | FAIL | 生产仍有旧 `Select`、恢复择优与 fallback |
| action-catalog-graze | FAIL | 7551/7553/7554 在事实表与 `BardDefaults` 里有、`BardActions` 目录里没有，重放结构性跳过（W1 实测，归 W2） |
| dot-window-certification | FAIL | m2s `dot-windows-main-target` 356/426、`dot-all-targets` 638/869 未达 95 %（W1 实测，判据未动） |
| proc-replay | FAIL | 41 缓存审计至少 650 个推测 grant 无 apply/refresh 证据 |
| planner-sampling | FAIL | Quadrature 仍只生成 `floor(n*p)` 单条确定轨迹 |
| high-pressure-max | FAIL | 高压帧 max 2.37 ms 超 2 ms 线 |
