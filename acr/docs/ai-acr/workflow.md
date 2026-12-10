# 研发、验收与版本升级工作流

本页定义从职责划分到真机验证与客户端版更的阶段流程（S0–S7）与无歌无 DoT 职业适配规范。

## 阶段总览（S0–S7）

阶段顺序不可颠倒：世界与事实 → 外部事实 → 尺子 → 策略数据 → 验收 → 真机 → 版更。

| 阶段 | 入口 | 出口判据 | 参考文档 |
|---|---|---|---|
| S0 定职责 | 待改判据 | 归属表中恰好一行、恰好一层 | [decision-path.md](decision-path.md) |
| S1 世界与事实 | 职业包量谱/动作/状态 | 世界对账、`FactsReconciliationTests` 全绿；Codegen `--verify` 逐字节一致 | [simulation-add-a-job.md](../../../docs/simulation-add-a-job.md)、[brd-facts-v1.md](../contracts/brd-facts-v1.md) |
| S2 外部事实 | FFLogs v2 缓存 | 数据管道五组测试全绿；清单与计分带 SHA-256；缺失项带 `reason` | [DataPipeline/AGENTS.md](../../tools/AEAssist4.CombatRoutine.DataPipeline/AGENTS.md) |
| S3 尺子 | 场景分区 + 目标 + 门槛 | 同 seed 逐字节一致；`Selection` 基线与 `brd-thresholds-v1` 落盘 | [objective-v4.md](../contracts/objective-v4.md)、[evaluation.md](evaluation.md) |
| S4 策略数据 | `SchedulePlan` / `BardPolicyParameters` | 三集 20 副本配对 `Δ` 与符号检验通过；一句话可解释机制 | [tuning.md](tuning.md)、[policy-values.md](policy-values.md) |
| S5 验收 | 代码/数据变更 | 发布门禁全过；等价基线 `-Diff` 为空 | [verification.md](verification.md)、[combat-routine-release-baseline.md](../combat-routine-release-baseline.md) |
| S6 真机 | Release 构建产物 | 探针与调试 RPC 自洽；木桩测试零帧异常 | [field-testing.md](../../../docs/field-testing.md) |
| S7 版本升级 | 新补丁数据 | facts 哈希链自洽；保真阈值按棘轮重钉；认证无 `UNTESTED` | [brd-fidelity-v1.md](../contracts/brd-fidelity-v1.md) |

## 各阶段核心规矩

- **S0 定职责**：一条判据只归一层。闭式收益不加可训权重；玩家意图/环境事实/协议走约束集硬过滤；`BardSafetyPolicy` 做改判而非加价；零威力防御技不进伤害打分；必需职业机制直接默认启用（如 `PitchPerfectHoldRule`）。
- **S1 世界与连击源**：
  - 职业事实唯一源为 `BardJobFacts` 与 Codegen 生成物 `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`（禁手改）。改动后固定先 `facts-export` 再 `JobFacts.Codegen --generate`，并同步 `acr/config/profiles/brd-research-7x-l100.json` 的 `factsHash`（不匹配时 `TrainingWorld.Configure` 抛 `ProfileNotCalibratedException`）。
  - **真机连击源**：宿主经 `IMemApiAction.ReadCombo()` 逐帧采样 `ActionManager.Instance()->Combo` 发布到 `frame.Player.Combo`，ACR 以此为唯一依据（`null` 表示读数不可用，暂缓依赖连击状态的动作选择）；离线模拟由模拟世界按职业包规则填充同一快照。
  - 宿主公共工程引用保持 `Private="false"`，ACR 输出目录仅保留自身 DLL 与 `.jobpack.dll`。
- **S2 外部事实**：`fflogs-v2-fetch` 为唯一联网步骤（本地凭据 `config/local/fflogs.json`，gitignored，或 `FFLOGS_CLIENT_ID`/`FFLOGS_CLIENT_SECRET`）；离线只读链为 `data ingest` → `data reference` 与 `data axes`/`buffs`/`facts`/`audit`/`score`。`--generated-on=YYYY-MM-DD` 必传；重建参考集按原榜单快照逐份拉取并在 `ingest` 后回填 `durationMs`/`rank`/`aDPS`/`rDPS`。开发集为 `ScenarioConstants.SolvableSets`（`reference`/`reference-101`/`reference-102-dev`），`reference-102` 与 `heldout-*` 封存；参考重放提交率 `< 90%`（`ReferenceSubmissionFloor`）时 `aiRatio` 不可消费。
- **S3/S4 尺子与策略数据**：唯一标量目标为 `ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120_000`（无塑形项）；评估永不扰动；24 条代理 KPI 与 `PolicyAttribution` 全为 `judge = none`，KPI 门仅对 `control-violations > 0` 与 `dot-uptime < 0.95` 判红。`BardAction` 枚举只追加不重排，须同步 `BardActions.SlotCapacity` 与事实表。
- **S5/S6/S7 验收、真机与版更**：
  - 宿主（`AEAssist4.sln`）与 ACR（`acr/AEAssist.ACR.sln`）同配置 `-c Release -p:Platform=x64` 依次构建；改宿主或模拟世界后单独构建并运行 `test/AEAssist4.CombatRoutine.Tests`。本机门禁串跑 `tools/gate/gate-run.ps1 -Subset acr -Tier quick|std|full`（改热路径必跑 `full`）。
  - 真机验证运行 `tools/debug-rpc-preflight.ps1`（无宿主可用 `-SelfTest`），2–3 分钟木桩覆盖正常循环、断歌、切目标、出射程，确认无框架更新异常，并用 `tools/probe-report.ps1` 对照离线轨迹。
  - 版更按「核对规格 → `facts-export` + Codegen + profile 哈希 → 全量测试/`ai-run`/`death-recovery` → 保真阈值棘轮（涨不改、跌取 `floor(实测 − 2.0pp, 0.1%)` 夹 `[0.60, 0.99]`，认证无 `UNTESTED`）→ 重核 xivanalysis 锚点」执行；可用 `tools/version-drill.ps1` 在独立 worktree 预演。

## 新职业与无歌/无 DoT 职业适配

- **公共复用**：直接复用 `AEAssist4.CombatRoutine.Training`（`Host/` 的 `WorldFramePump`、`ReplicaReplay`、`PairedDelta`、仓库根与保真对账）及 `Contracts/Timeline/`；自备职业包（`IJobPack`/`IJobWorld`/`IJobClient`）、入口包、场景/KPI/门槛文件（schema 按职业独立，不复用 `brd-*`）。
- **无歌无 DoT 职业替换点**：任何职业决策均拆为**持续窗口开启**（如机工过热/机器人、舞者起舞）与**存量资源兑现**（如电能/枪管、灵光/羽翼），沿用 S0–S7 全阶段并替换职业专属段：
  1. S0/S4：重切本职业排班表与安全改判点，保留 `IPolicyProvider` 与约束集硬过滤；
  2. S1/S2：按量谱是否随时间自变设 `TimeScope`（`None`/`Timers`），在 `DataPipeline` 建立本职业 `JobProfile`；
  3. S3/S5：`FidelityProfile` 传空 DoT 集（认证 DoT 维走 `NOT-APPLICABLE`）；按目标职业 xivanalysis 模块重建 KPI；用本职业同性质非黑即白安全硬项替换 `dot-uptime >= 0.95`（如过热期未耗热、量谱溢出、舞步中断），不可空置硬项；`ai-run` 对应替换 `dot-off` 阶段。

## 命令速查

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64 --no-build
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64 --no-build
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll ai-run --config=Release
dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -p:Platform=x64 --no-build -- --output artifacts/CombatRoutineBenchmarks
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research --suite=reference --thresholds=acr/config/thresholds-7.5.json
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --all --generated-on=YYYY-MM-DD
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search run --space=acr/config/search-space.json --generated-on=YYYY-MM-DD
powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Diff -Against a0
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1
```
