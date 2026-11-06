> 回答什么问题 / 读者 / 不回答什么：回答改完怎么构建、怎么跑等价基线、哪些是硬门、常见失败怎么定位；读者是提交前自检的人；不回答读数本身（见 [readings.md](readings.md)）与参数怎么调（见 [tuning.md](tuning.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：A0 的等价基线脚本与四类门在 A 阶段保持语义不变；B 阶段每条改动在此之外再加自己那一条门。`eval` 默认不设门，要门就显式给 `--fail-below`。

# 命令

| 目的 | 命令 |
|---|---|
| 完整构建 | `dotnet build AEAssist4.sln` |
| 只做包类型检查 | `dotnet build src/AEAssist.ACR.BardAI` |
| 行为门（六阶段，含倒计时） | `dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run` |
| 回归读数 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research` |
| B4 提交提前量 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research --lead-time` |
| B6 事件级保真度 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --fight=lindwurm` |
| 死亡恢复矩阵 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery --allow-research --out=artifacts/reports/death-recovery` |
| 等价基线采集 / 对比 | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Tag a0` / `... -Diff -Against a0` |

完整构建而不是只构建包：Loader 不构建 Core，`--ai-run` 依赖 `Output/` 里整套产物就位（根 `AGENTS.md`「构建」）。

# 等价基线

`tools/bard-baseline.ps1` 把默认路径的决策轨迹与关键读数冻结成可 diff 的文件（`tools/bard-baseline.ps1:1-18`）。

| 项 | 内容 | 出处 |
|---|---|---|
| 采集内容 | 18 份 trace：6 个轴（`free` / `burst-locked` / `dot-locked` / `banned` / `lindwurm` / `mix1`）× 3 个起手；1 份 `eval --suite=selection`；1 份 `--ai-run`（可选 `death-recovery` / `ogcd-loss`） | `tools/bard-baseline.ps1:8-11` |
| 轴定义 | `burst-locked` = `free + --lock-burst`；`dot-locked` = `free + --lock-dot`；`banned` = `free + --ban=empyreal-arrow,barrage` | `tools/bard-baseline.ps1:14-15` |
| 归一化 | 绝对路径、weights 路径、行尾空白替换成占位符，避免环境差异造成假 diff | `tools/bard-baseline.ps1:17` |
| case 清单 | `<基线目录>/manifest.json`（缩进 JSON）；diff 按 manifest 重放，不靠文件名猜参数 | `tools/bard-baseline.ps1:18`、`:155-162` |
| 对比结果 | 逐 case 文本比对；不一致写 `*.diff.txt` 并退出码 1 | `tools/bard-baseline.ps1:217-237` |

等价判据（方案 §3.5）：

1. **动作轨迹**：18 组 trace 归一化后 diff；分数按 3 位小数比（浮点重排不应改决策，但可能改末位）。
2. **聚合读数**：`Selection` 逐场 + aggregate，容差 `1e-4`。
3. **行为门**：`--ai-run` 六阶段（含倒计时）、`death-recovery` 全格、`ogcd-loss` 只读探针。

任何一片让轨迹变了，就地回滚，不解释成改进（方案 §3.2）。

# 一条命令各自能证明什么

| 命令 | 能证明 | 不能证明 |
|---|---|---|
| `--ai-run` | 六阶段都还能出手、没有异常；失败抛 `InvalidOperationException`（`AiRunCheck.cs:366`） | 分数不劣（它没有对照） |
| `eval --suite=selection` | 5 场固定选择集的 objective 与逐场读数 | 默认不设门：不给 `--fail-below` 时进程恒返回 0，分数变差也 exit 0 |
| `death-recovery` | 恢复矩阵的全格恢复门（格数见 [recovery.md](recovery.md)）；失败格退出码 1 | 不覆盖非死亡场景 |
| `bard-baseline.ps1 -Diff` | 默认路径的轨迹与读数逐位一致 | 不覆盖 B 阶段的新行为（那要另建基线） |

`--ai-run` 的六个阶段：正常循环、关爆发、关 DoT、禁用清单、热键「临时关爆发」到期恢复、倒计时归零开怪（`AiRunCheck.cs:12-14`）。

# 门禁

| 门 | 判据 | 出处 |
|---|---|---|
| 构建 | `dotnet build AEAssist4.sln` 0 error | 根 `AGENTS.md`「构建」 |
| 单测 | `AEAssist4.CombatRoutine.Tests` + `AEAssist4.Analyzers.Tests` 0 failed | `docs/combat-routine-release-baseline.md` |
| 等价（A 阶段） | 18 组 trace 逐位相同；`Selection` = 基线（±1e-4） | [readings.md](readings.md)、`tools/bard-baseline.ps1` |
| 行为门 | `--ai-run` 六阶段（含倒计时）EXIT=0 | `AiRunCheck.cs:12-14` |
| 恢复门 | 全格通过；失败格 exit 1；格数见 [recovery.md](recovery.md) | `DeathRecoveryMatrix.Run` |
| 结构 | `dotUptime ≥ 95 %`、`songOnBurst ≥ 解析 − 5 pp`、`ControlViolations = 0` | 方案 §6.2 |
| 训练 | 门禁与噪声线见 [tuning.md](tuning.md) | — |
| 文档 | `DocsNets` 五条：引用 / 术语 / 规格语言 / 类型清单 / 目录导航 | `test/AEAssist4.CombatRoutine.Tests/DocsNets/` |

# 常见失败

| 现象 | 原因 | 处理 |
|---|---|---|
| `eval` 打印了更低的分数但 exit 0 | 没给 `--fail-below`（默认不设门，恒返回 0） | 要门就加 `--fail-below=<score>`（分数严格小于它 → exit 1）；要不设门就用 `--against` 配对比较 |
| `eval`/`trace` 不再要求 `--weights` | 旧 388 维权重文件（`Ai/weights.json`，已删除），包内只返回先验 | 直接跑；要换参数给 `--weights=<10 维 BardTuning JSON>`（`train --out` 的产物） |
| `--ai-run` 抛「包没加载」 | `Output/ACR/AEAssist.ACR.BardAI/` 里没有包，或 Simulator 未构建 | 先 `dotnet build AEAssist4.sln`，确认包产物在 `Output/` |
| `--ai-run` 与训练器读数不同 | 训练器铺「开打那一刻」，`--ai-run` 铺「战斗中途」（历史非空 → 起手不触发） | 两边分别对照自己的基线，不互比 |
| `death-recovery` 抛找不到 boss schedule 目录 | `Schedules/` 数据文件缺失 | 先构建训练器；`Schedules/` 是工程数据，不是配置 |
| `bard-baseline.ps1` 报训练器未构建 | 脚本要求 `Output/Tools/BardAI.Trainer/` 已存在 | 先 `dotnet build tools/AEAssist4.BardAI.Trainer` |
| 基线 diff 全是路径差异 | 归一化没生效（换了临时目录 / 改了 weights 参数写法） | 按 manifest 重放；不要手改基线文件 |
| `artifacts/` 里的报告在 git 里找不到 | `artifacts/` 是 gitignored 的本地证据 | 报告路径写进文档时必须带命令与日期 |

# 机器成本

本机 2026-10-25、20 逻辑核（方案 §1.7）：`eval --suite=selection` 5 场 / 888 模拟秒约 4.4 s；一代 24 候选 + 选择集 + ruler 0:40 约 80 s；`train --generations=200` 约 4.4 h（关 ruler ≈ 2.1 h）。B1b 的 oGCD 集合枚举（第一槽多分支、`OgcdOptionSlots=1`）把单次 `Selection` 推到约 **10 s**（预算 ≤ 20 s，方案 §4.3-P1）。
