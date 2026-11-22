# 诗人策略发现：相位保真、基因组与后悔值挖掘

> 状态：变更提案（未实现）。技术设计见 [design.md](design.md)，任务清单见 [tasks.md](tasks.md)。
> 本变更只落地工具面、场景面与排班数据，不替换贪心决策链、不引入新的决策层。
> 完成后按 `acr/openspec/config.yaml` 的约定删除本目录，只把仍然有效的结论并入 `openspec/specs/` 与 `docs/`。

## 背景与目标

生产与训练共用同一套决策链（候选 → `BardExpectedGain` → `GreedyPolicy` → `SchedulePlan` 强制），差的不是算法而是相位。一次实战木桩与 `trace --schedule=free` 的对照里，同一份排班表走出了两个分支：

- 实战 AP→WM 只差 50 毫秒（晚切 0.69 秒），下一刀 WM→MB 差 0.36 秒被判非法，整条歌轴搁置 5 秒，WM 到期到 MB 落地之间有 1.49 秒无歌、MB 晚 4.3 秒；
- 模拟 AP→WM 差 1.6 秒，同样 5 秒搁置，AP 段 39.3 秒、第二圈爆发整体 +4.5 秒。

`WM 43 + MB 43 + AP 34 = 120` 正好等于每首歌的复唱周期，所以切点按构造压在复唱边界上（`BardScheduler.cs:347`），余量 0–0.7 秒。同一份表在 2.50 秒 GCD（世界常量，`SimulatedActionTiming.cs:15`）与实战 2.41 秒（技能速度 1162）之间必然分岔。

现有训练看不见这类分岔，因为：

1. 场景是手写固定相位（`free` 150 秒、GCD 恒定、队伍固定、初始量谱空），实战点不在集合里；
2. 相位扰动只在 `run --seed` 路径装（`acr/tools/AEAssist4.BardAI.Trainer/Episode/TrainingPerturbation.cs:29,64`），eval/trace/selection 不装，且只改平均值；
3. 目标函数 `TotalPotency / active × 120s`（`evaluation.md:195`）没有歌 uptime、DoT 快照覆盖、Coda、PP 层数；
4. 「训练」只动 7 个旋钮（`negative-results.md:129-135`），结构性策略不在搜索空间；
5. 决策级搜索已经存在但停在分析命令里：`PriorityRolloutPolicy` 只解 GCD 车道、8 步前向（`tools/AEAssist4.BardAI.Trainer/Analysis/PriorityRolloutPolicy.cs:21`），结果不回灌任何策略。

本变更把「用户测出来的相位差」变成「系统自己能看见、能搜、能证明的差」，落点是三样东西：**观测层读数、世界输入族、策略基因组 + 后悔值挖掘**。目标的形态是「系统在没有人工攻略的情况下，靠技能数据与效果自己找出并证明一条策略」，不是「补一个手写规则」。

## 推荐路线

```text
观测层（九项读数）→ 世界输入族（skill-speed / lock / 起手状态 / 长度）
  → 基因组（六项，全部由事实表推出取值域）
  → rollout 扩到 oGCD 车道 → regret ledger → gene miner → 蒸馏
  → 目标函数加尾部（worst-case / 方差 / 硬下限）→ 搜索
  → 验证通过的基因写回 SchedulePlan / gate，被否的写 negative-results.md
```

顺序是有意的：先让相位差在读数里可见，再让它可搜索，最后才让搜索的产物进生产。反过来做，就分不清收益来自「策略更好」还是「世界更真」。

## 范围

1. **观测层**：`trace`/`eval` 的 summary 与 report 增加 `songLapse`、`recastMargin`、`dotSnapshot`（原始倍率直方图）、`ppStacks`、`coda`（无策略状态时 `rf*` 为 `n/a`）、`buffOverlap`、`lockPerAction`、`weaveDenied`、`noteSkipped`，以及诊断量 `obsGapMs` / `skippedFrames`。
2. **世界输入**：`--skill-speed`（默认 2500）、逐动作 `AnimationLockMs`、`gcdJitterMs`、起手状态族、长度族、目标寿命族。
3. **基因组**：`songAxis`、`burstAxis`、`dotPolicy`、`ppPolicy`、`weavePolicy`、`openerPolicy`，数据形态与 `SchedulePlan` + `BardPolicyParameters` 同族。
4. **发现器**：rollout 覆盖 oGCD 车道；regret ledger；gene miner；rollout→学生的蒸馏（学生仍是贪心+排班+gate）。
5. **目标与场景**：加 worst-case、方差惩罚与硬下限；新增 phase / startState / length / targetLife 场景族；`Selection` 五场保持不动。
6. **生产化**：排班项与 gate 的写回（切歌余量、猛者偏移、窗尾 IJ、PP 持层），被否方向进 `negative-results.md`。

## Non-goals

- 不做全周期求解、不做随机树搜索的在线版——那是 `autonomous-planning-acr` 的 E2 范围，本变更只把它的输入保真与读数补上。
- 不引入神经网络、权重件、梯度训练；包内仍没有可训参数集（`tuning.md`）。
- 不替换贪心决策链，不新增「位」式指挥；候选仍由约束集生成。
- 不改伤害模型（威力、DoT 跳伤、快照倍率）与目标函数里「团队伤害 3× 曲线」这三处承重墙（`autonomous-planning-acr` 的 Non-goals 已写明）。
- 不用 KPI 代理指标当优化目标（本仓有实测：优化器会刷代理指标）。
- 不做真实游戏动作、不启动正式训练、不发布客户端。

## 验收口径

- 每个新增读数都能在一条 trace 的 summary 里读到，且在「同一 episode 重跑两次」时逐位一致。
- `--skill-speed=1162` 下 trace 的 GCD 间隔与实战日志的分布（2.0–2.4 秒）可对照；`2500` 下与今天逐位一致（回归不破）。
- 每个基因组在 suite 上给出 before/after 的 `objective` 与 `worst-case`；没有任何一组只报平均值。
- `Selection` 五场的读数在变更前后可复现，且 `eval --suite=selection` 的判定链不变。
- 被否决的基因必须写进 `negative-results.md`，带配对读数与三集变化。

