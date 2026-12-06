# 构建、验证命令与门禁

CI 门禁流水线见 [acr/docs/combat-routine-release-baseline.md](../combat-routine-release-baseline.md)。构建顺序为先宿主 `AEAssist4.sln`、后 ACR `acr/AEAssist.ACR.sln`，两侧 `-c`（`Debug`/`Release`）必须一致。

## 常用命令

| 目的 | 命令 |
|---|---|
| 宿主 + ACR 构建 | `dotnet build AEAssist4.sln -c Release -p:Platform=x64; dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64` |
| 仅编译诗人包 | `dotnet build acr/src/AEAssist.ACR.BardAI -c Release -p:Platform=x64` |
| ACR 单元测试 | `dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64 --no-build` |
| 保真测试套件 | `dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64 --no-build` |
| 六阶段无头行为门 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll ai-run --config=Release` |
| 选择集回归读数 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research` |
| 提交提前量诊断 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research --lead-time` |
| 事件级保真报告 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --set=reference --fight=lindwurm --generated-on=YYYY-MM-DD` |
| 死亡恢复矩阵 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery --allow-research --out=artifacts/reports/death-recovery` |
| 每帧分配基准 | `dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -p:Platform=x64 --no-build -- --output artifacts/CombatRoutineBenchmarks` |
| 等价基线采集/对比 | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Tag a0` / `... -Diff -Against a0` |

## 证明边界

| 命令 | 证明范围 | 不证明 |
|---|---|---|
| `ai-run` | 正常、关爆发、关 DoT、禁用清单、热键临时关爆发到期恢复、15s 倒计时开怪六阶段（`Acceptance/AiRunCheck.cs`）全部通过 | 策略相对优劣（仅验最低防退化下限） |
| `eval --suite=selection` | 5 场选择集 `ObjectiveValue` 与观测读数 | 默认恒退 0；需显式 `--fail-below=<score>` 才判门（低于门限退 1） |
| `death-recovery` | 48 格（或 `--matrix=extended` 648 格）五条恢复门；失败格退 1 | 非死亡场景 |
| `bard-baseline.ps1 -Diff` | 默认路径 18 份 trace（6 轴 × 3 起手）+ `selection` 与基线一致（不一致写 `*.diff.txt` 退 1） | 刻意改变策略行为的新路径 |
| `fidelity` | 日志施法/状态重放对账与 `acr/config/fidelity-thresholds.json` 判门（`--report-only` 不判红） | 策略优劣 |

## 退出码与常见排查

退出码：`0` 通过/只读完成；`1` 门禁未达标（`--fail-below`、`--fail-on-regression`、`death-recovery`、`fidelity`、`ai-run`）；`2` 参数非法、未知子命令、数据/profile 缺失或配对指纹相同。

| 现象 | 原因 | 处理 |
|---|---|---|
| `eval` 分数降但退 0 | 未传 `--fail-below` | 加 `--fail-below=<score>`，或走 `eval scenario --paired` |
| `ai-run` 找不到 `ai.bard` | `Output/<Config>/ACR/BardAI/BardAI.dll` 缺失 | 同配置依次构建 `AEAssist4.sln` 与 `acr/AEAssist.ACR.sln` |
| `ai-run` 与 `eval` 读数不等 | `ai-run` 经宿主服务层跑 120s 分段，`eval` 为独立世界跑道 | 各自对照同路径基线，不跨路径比较 |
| `--no-build` 找不到产物 | 缺 `-p:Platform=x64` | 所有 `build`/`test` 显式加 `-p:Platform=x64` |
| `death-recovery` 缺 schedule | `Schedules/` 未复制到输出目录 | 先构建 `acr/tools/AEAssist4.BardAI.Trainer` |
| `fidelity`/`eval` 被拦截 | 研究 profile 需显式放行或缺少日期 | 传 `--allow-research` 与 `--generated-on=YYYY-MM-DD` |
