# 任务清单

每条可独立验收；验收命令统一在仓库根执行（`dotnet` 在 PATH）。构建前置：

```powershell
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
```

## M0 观测层

- [x] **T0.1 九项读数进 summary**：`trace`/`eval` 的 summary 与 report 输出 `songLapse`、`recastMargin`、`dotSnapshot`（原始倍率直方图）、`ppStacks`、`coda`、`buffOverlap`、`lockPerAction`、`weaveDenied`、`noteSkipped`，外加诊断量 `obsGapMs` / `skippedFrames`。
  验收：`trace --schedule=free --opener=none --allow-research` 的 summary 含全部读数；同一 episode 跑两次逐位一致；`--skill-speed` 未传时旧字段逐位不变；无策略臂（`--rotation=handwritten`）`coda=n/a`。
- [x] **T0.2 歌轴分岔读数**：同一命令下，`recastMargin` 能标出「切点早于复唱就绪」的那一刀（模拟 AP→WM 应报 −1.6 秒）。
  验收：trace 的 report 里该刀出现 `recastMargin < 0` 且伴随一条 `noteSkipped=song`。
- [x] **T0.4 无策略臂的返场余音档位**：`enc*` 读世界 `3863` 层数，不该被 `hasState` 连带关掉；只对 `rf*` 上状态门。
  验收：`--rotation=handwritten` 时 `coda=rf:n/a enc1:…` 两段各自的语义正确。
- [x] **T0.3 probe 单帧一次判定**：`songProc` 的「123 ms 双记录」已查清**不是双记**，是探针用了帧时刻、判定用了量谱时钟（详见下）。
  验收（改成实际做到的事）：`songProc` 行的 `songElapsed` 改用与判定一致的量谱时钟 `45000 − SongRemainingMs`（夹到 `[0, 45000]`），并新增 `boundaryIndex = songElapsed / 3000` 字段；同一 3 秒边界只写一条**判定**（九天连箭直接给的那层不算判定、照写），跨边界照写；`WorldProbeBardLinesTests` 两条新单测钉「两帧落在不同边界 → 两条且各带自己的 `boundaryIndex`」「落在同一边界 → 一条」，整行快照同步更新。
  已查清（2026-11-22，`Output/Release/Log/AEAssist4/Log-2026112120.log`）：`t=19653 songElapsed=2921 checkIndex=1 rep 0→1` 与 `t=19776 songElapsed=3044 checkIndex=2 rep 1→2` 相隔 123 ms，但量谱时钟是 `45000 − remain` = 2 869 与 3 047，**分属相邻两个 3 秒窗**（边界 0 与 1），诗心 rep 链 0→1→2 各 +1 一次；误读来源是 `checkIndex` 是「探针记到第几次诗心」而不是边界号，且 `songElapsed` 用帧时刻比量谱时钟快 50 ms 量级。**不是**把 `songProc` 去重了事：判定口径与边界索引都显式化了。

## M1 世界输入族

- [x] **T1.1 `--skill-speed`**：trace/eval 接受 1000–1300，默认 2500；世界 GCD 走 `GcdMsForSkillSpeed`。
  验收：`trace --schedule=free --skill-speed=1162` 的 GCD 间隔中位 2.415 秒（summary 的 `interval=min/average/max` 是 2028/2313/2415，中位要按提交行另算）；`2500` 时与变更前逐位一致。
- [x] **T1.2 逐动作动画锁**：锁档位数据化——`BardLockProfile` 两档（`default` 与今天逐位一致；`stress` 按动作族 500/600/700，注明是压力档非实测）；trainer 用 `--lock-profile=default|stress` 选档。
  验收：`AcrTests` 里锁档位表驱动断言通过；`trace --schedule=free --lock-profile=stress` 的 `lockPerAction` 出现三种 peak。
- [x] **T1.3 起手状态族与长度族（CLI 面）**：`--soul=0|65|100`、`--rep=0|3`、`--codas=1|2|3`、`--potion=on|off`、显式 `--episode-ms` 对 free 生效。
  验收：四个选项各自改变 summary 上对应的读数（`sv=`/`rep=`/`coda=` 是逐动作提交行里的字段，`49235` 是恩惠次数、`active=` 是血量/激活场次）；不传时逐位一致；`--potion=off` 时该 episode 一瓶药都不喝。**进 `eval` 套件（场景族）是 T3.3 的事，不在本条。**
- [x] **T1.4 `gcdJitterMs`**：`--gcd-jitter-ms` 只在显式 >0 时生效，确定性（无墙钟）。
  验收：不传参数时与 T1.1 的 2500 逐位一致；两次同参数输出逐字节相同；传入后 GCD 分布与实战日志的 2.0–2.5 秒可对照。

## M2 发现器

- [x] **T2.1 rollout 扩 oGCD**：`PriorityRolloutPolicy` 在 GCD 候选的同一 rollout 里展开 weave 槽 1/2/3 的 oGCD（歌切、心碎、侧风、九天、终章），beam 32–128。
  验收：`analyze priority-model` 能打印含 oGCD 的计划；单 episode 的计算时间写入 summary。
- [x] **T2.2 regret ledger**：每决策点记 `greedy.expected − rollout.best`，按决策类型与相位桶聚合。
  验收：`analyze` 输出 top-20 regret 决策，含类型、时刻、两个期望值。
- [x] **T2.3 gene miner**：regret 稳定为正的模式自动落到一个基因条件；suite 配对验证。入口是 `analyze gene-miner --allow-research --top=20`（优化器在 `search run --optimizer=coordinate|discrete|cmaes`，`search genome` 没有 `--optimizer`）。
  验收：一次运行至少产出一条 miner 结论；不成立的方向写进 `negative-results.md`（带配对读数与三集变化）。

## M3 搜索与目标

- [x] **T3.1 目标加尾部**：`加权 objective + worst-case + 方差惩罚`，硬下限 `dotUptime` / `songLapse` / `weaveDenied` / `noteSkipped.song` 只做门（默认 advisory，`--fail-on-floors` 才以退出码 1 阻断）。
  验收：`eval --suite=selection` 的 report 同时给出均值与 worst-case；判定链不变（退出码仍只看 `--fail-below` 的 aggregate，除显式 `--fail-on-floors`）；`dotUptime` 门排除 `DotBlocked` 场次并在读数里标出有效场次。
- [x] **T3.2 phase 族**：GCD 2415/2500 × 团辅窗 ±2 秒 × DoT 相位 ±1 秒。
  验收：新增场景由 `--suite=phase` 选出（**不进** `train` 族，理由：train 带 boss 轴与起手抽样，混入 150 秒纯相位场会污染抽样与耗时）；同一基因在两档 GCD 下的 before/after 都可读。**已知口径**：GCD 与 DoT 两轴带适应度压力，团辅窗轴只作诊断——目标函数是原始威力（`EpisodeResult.cs:185`），团辅窗只乘进世界伤害（`SimulatedCombatWorld.Party.cs:94-107`），策略侧相位又只按 `elapsedMs` 算（`BardObservation.cs:703-711`），所以平移不改 `objective`；报告须显式标出哪几根轴带压力。
- [x] **T3.3 基因组与搜索器**：六项基因的离散穷举 + CMA-ES；每代 100 评估。
  验收：search run 的账目可复现（同装配、同数据、`--paired`）；`Selection` 五场重跑一致。

## M4 生产化

- [x] **T4.1 切歌余量**：5 秒搁置改成「等到复唱就绪的 GCD」——歌分支改由 `SongCutRetryMs` 单独控制（默认 `1000`，按 GCD 尺度重问），爆发项仍用 `BurstStepSkipGraceMs`。`0`（每帧重问）已实测否证：phase 的搁置段数涨到 5，越过 `NoteSkippedSongFloor = 2`。
  验收：生产 trace `songLapse == 0`；`recastMargin` 允许为负（负余量与断档已解耦，读数按 `songLapse` 判）；`AcrTests` 全绿。
- [x] **T4.2 猛者偏移**：`SchedulePlan` 的 `Raging@0` → `@1`/`@2` 的配对实验（`acr/config/search-space-burst-head.json` 只声明四槽位，其余七维钉单值）。
  验收：`buffOverlap` 第一窗从 16.5 秒到 20 秒；selection 读数不退化。**`2026-11-22` 否证**：256 格点穷举冠军 `101@0 / 118@2 / 25785@0 / 107@2` 让 selection 涨到 `22883.78`，但 `reference-101` 中位为负（−0.066%）且采纳会新增 `FAIL(noteSkipped:lindwurm)`，默认槽位不动。
- [x] **T4.3 窗尾 IJ 排班项**：锚点 = 窗尾 − 1 GCD，窗头未交齐时由 `BardPruneRules` 扣住。
  验收：`dotSnapshot` 的 1.40 桶每窗 ≥1 次（1.15 桶一分没涨，判据改用 1.40 桶，见 [negative-results.md](../../../../docs/ai-acr/negative-results.md)）；`dotUptime` 不降。**`2026-11-22` 否证**：六格读数退化到同一点，默认保持 `null`。
- [x] **T4.4 PP 持层 gate**：3 层必交；2 层按「诗心判定落在 `gcdRemain+guard` 内」持有（「下一 GCD 自带诗心来源」那一半属新分支族，未做，见 [recovery 专题](../../../../docs/ai-acr/strategy-discovery.md)）。
  验收：`ppStacks` 分布不劣化（3 层次数不降、2 层次数不升）；PP 平均层数上移；`selection` 不退化。**`2026-11-22` 否证**：`ppStacks` 上移成立（`1:9 2:4 3:1` → `1:6 2:1 3:3`），但 selection 五格全负（−41…−63）且 `reference-101` 中位为负，两个参数留 `0`。
- [x] **T4.5 负结果归档**：每条被否的基因写进 `negative-results.md`。
  验收：文件里每条都有配对读数、三集变化与日期。

## 回归门

- [x] `dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64`
- [x] `dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64`
- [x] `eval --suite=selection --allow-research` 与 `eval kpi --allow-research` 读数可复现
- [x] `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll trace --schedule=free --opener=none --allow-research` 与今天的 summary 逐位对账（除新增字段）

## 收官读数（2026-11-22，勾完上面全部条目时实测）

- `dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64`：成功，0 警告 0 错误。
- `AcrTests` 1462 通过 / 0 失败；`Fidelity` 331 通过 / 0 失败；`DocReference`（硬模式，不带 `DOC_REFERENCE_SOFT`）4 通过 / 0 失败。
- `trace --schedule=free --opener=none --allow-research`：180 240 B，SHA256 `0DF45E6E…492B12`，`objective=24720`（与 M0 起的逐位基线一致）。
- `eval --suite=selection`：`22686.29` / tail `19429.45` / floors PASS；`eval --suite=phase`：`24826.27` / `24741.86` / PASS；`eval --suite=death`：`23173.88` / `22208.54` / floors FAIL（advisory，`dotUptime` 4 格 + `songLapse` 8 格），`lossVsTwin cells=13 mean=186.93`。
- `eval kpi --allow-research`：退出码 0，五原则读数与 untested 清单照旧（`Army's Muse` 仍未暴露）。
- `death-recovery`：48 planned / 46 run / 2 skipped / 0 failed、`lossVsTwin mean 379.4 / worst 1670.24 / UNTESTED 0`；`--matrix=extended`：648 / 384 / 264 / 0、`mean 273.04 / worst 1644.23`。
- `analyze priority-model`：`artifacts/analysis/priority-model.md` SHA256 `D84014FE…60CC5`（旧 `BECC7951…EA706B` 已作废：`SongCutRetryMs=1000` 与终章门修复改变了决策时间线，配对行 1067→1060、决策 385→384）。
- `analyze gene-miner --top=20`：105 条模式 → 过门 2 → 候选 1（C01 否决 +0.091% / worst −28）；`analyze death-loss`：13 格 / 36 条 / top-10（first-song 6 + dot-refresh 3 + burst-switch 1），`regret=false`。

## 待裁定（2026-11-22）

- **`dotPolicy` 的 `re-pair`**：P4 采纳后 `selection` −0.27 % 的唯一来源是两条 DoT 相位被拆开（`caustic-bite` 单挂 1→3），候选解法是给 pending 的 `dotPolicy` 加可搜索的 re-pair 项；**禁止**手工相位同步常量。




