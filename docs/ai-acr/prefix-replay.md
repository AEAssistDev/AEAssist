> 回答什么问题 / 读者 / 不回答什么：回答「`eval ceiling` / `prices` / `utility` 里每个候选都重放整场，前缀能不能省、怎么省、省之前要先钉什么」；读者是要动这条管道的人。不回答「读数是多少」（见 [readings.md](readings.md)）、不回答搜索本身的优化（见 [performance.md](performance.md)）。

> **T4 起这条管道已经不在了。** `eval ceiling` / `eval prices` / `eval utility` 与 `CeilingHarness` 随旧搜索链在 T4 的 W6 删除——两层没有"候选"这个面，也没有"沿基线轨迹强制改判"的对象。本文保留为**历史记录**：它记的是当时为什么不能只快照世界、以及两条被评估过的路线。若将来要给两层做反事实复跑（`CounterfactualRunner` 已经在做逐位翻转），本文的"世界 + 策略 + 泵三份状态"那条分解仍然成立。

# 前缀重放：现状、为什么不能只快照世界、两条可行路线

## 现状

`CeilingHarness.RunForced` 的做法是：沿基线的决策轨迹走到第 k 个决策点，**把整场从 t=0 重放一遍**，在 k 处强制成候选动作，然后跑到战斗结束。前缀（0..k）在所有候选之间完全相同，却被重算了 N 次（N = 该点的候选数，约 20）。

代价（2026-10-26 满轮 `eval utility` 的产物）：`monteCarloWallClockMs` 1 612 178 / 总 1 656 233 ms——**97% 在 MC 续跑**，约 10 000 场重放。状态在战斗里大致均匀分布 ⇒ 前缀约为每次重放的一半 ⇒ 上限大约 **2×**（状态越晚省得越多）。

## 为什么"世界快照"单独不够

重放不是"世界状态的函数"，而是 **世界 + 策略 + 泵/调度器** 三份状态的函数：

| 状态 | 位置 | 为什么影响后续决策 |
|---|---|---|
| 世界 | `SimulatedCombatWorld`（`sealed partial`，84 个可变字段：实体/状态/复唱/量谱/ledger/时间轴游标/队伍账） | 下一次决策的输入本身就是它 |
| 策略 | `BardPolicy`：`BardSessionMemory`（GCD 历史序号、DoT 快照倍率、爆发窗、proc 观测）、`BardRecoveryController`（死亡快照）、`BardTwoLayerResolver`（本帧刷新门与位状态）、`BardDiagnostics`（计数） | 记忆决定"这一帧要不要重刷 DoT / 开不开爆发"，不是帧里能读出来的 |
| 泵/调度器 | `WorldFramePump` + `CombatScheduler` + `CombatFramePublisher`：执行历史、attempt、时钟 | 策略的 `ObserveSubmittedGcds` 读的就是这份历史；时钟决定下一帧的时刻 |

只还原世界、策略停在"刚新建"的状态，得到的决策与重放前缀后的决策不是同一条——静默偏一点，读数就变了。这正是 `CeilingHarness` 的空值自检要防的事：它**每个决策点都强制基线自己的动作重放一遍，要求 trace、decisions、objective 与基线逐位相同**。

## 两条可行路线

### A. 全量快照（世界 + 策略 + 调度器）

在决策点对三者各做一份快照，候选之间 `Restore` 再继续。

- 工作量：世界 84 个字段里 60 多个是定长数组（`Array.Clone` 即可），另有 2 个 `List`、`JobGaugeModel` 与 `StatusRuntime` 需要深拷贝；策略 6 个对象各写一份 `Clone`；调度器/发布器在 Core 里（生产代码），加快照入口要改生产路径。
- 风险：漏一个字段就静默改变读数；快照大小（世界 × 500 状态）与还原的 memcpy 成本要实测。
- 收敛条件：`CeilingHarness` 的空值自检全部 `nullStateMismatches == 0 && nullTraceMismatches == 0 && nullDecisionMismatches == 0`，且 MC 的 Q 行与今天逐位相同。

### B. 前缀决策重放（不碰世界状态）

前缀的决策本来就知道（基线轨迹）。把这些决策**逐帧回放**（GCD + oGCD），前缀就只花世界推进的钱，不花搜索的钱（搜索占一场 episode 的 ~83%，见 [performance.md](performance.md)）。

- 工作量：`DecisionTrace` 已经记录 `HasGcd/LastGcdCandidate` 与 `HasOgcd/LastOgcdCandidate`；需要（1）`PolicyRotationHost` 之外的一条"回放"接缝，让策略跳过当时的决策面直接提交记录的动作，（2）确认跳过决策不会改变 `BardSessionMemory` / 观测的更新（它们由帧与提交驱动，不读决策结果）。
- 收益：前缀从"世界 + 决策"降到"世界 + 记账"，前缀大约省 80%；总时长 ≈ 0.2×前缀 + 后缀，均匀分布下约 **1.6×**。
- 风险：本帧缓存（`BardTwoLayerResolver` 的 `_refreshedAtMs` / `_projectedAtMs`）在 k 点是否被重建——若被读，回放与重放会分叉。

## 先做哪条

**先做 B 的探针**，因为它不碰世界状态、失败也只是"回放不可行"这一个结论；探针就是现有的空值自检：把"前缀重放"换成"前缀回放"，要求 trace / decisions / objective 仍与基线逐位相同。B 通过之后再评估 A（A 的收益上限 2×，但要把 Core 的调度器也纳入快照，维护成本高）。

## 还没钉的前提

1. `DecisionTrace` 的 oGCD 字段是否足以逐帧回放（现在只记最后候选与分数，不记"这一帧没交"与"交了但被替换"的区分）。
2. ~~`BardDecisionLoop` 的搜索缓存是否跨帧有效~~ **已查（2026-10-26）**：`_searchAtMs` 的键是 `BardState.NowMs`，
   `TryBeginRefresh` / `EndRefresh` 每帧一对，`Reset` 与 `ResetSearch` 都清它——搜索缓存**只在本帧有效**，
   跨帧不留结论。所以"前缀帧跳过决策、在 k 点重新决策"不会丢掉上一帧的状态；要证的只剩
   "跳过决策不影响 `RecordLiveState` 与记忆更新"（它们由帧与提交驱动）。
3. `eval ceiling` 的 `D0b` 臂（16 槽强化续跑）与 `prices` 的配对扰动也走 `RunForced`，三条命令共享同一份改造，验收要一起跑。

## 现在能做的事（等上面两条钉住）

在动手之前，把这三条读数当基线抄下来，改造后必须逐位相同：

- ~~`eval utility --fights=free,lindwurm --workers=20`（缩减轮，约 30 s）：`utilityHash` 与 `induced` 逐场增益。~~ **该命令随 D4 在 R4.3 删除**，这条基线不再可取；前缀重放改造要用的对照改看下面两条。
- `eval ceiling --fights=free,lindwurm --workers=16 --generated-on=2026-10-26`：`nullTest` / `D0` / `D0b`。
- `eval --suite=selection --allow-research`：29 092.31（2026-10-30 R1.2 之前是 29 058.59——世界换了 proc 采样，不是尺子换了；改造后仍必须与**当时**的锚点逐位相同，所以先重跑一次把新锚点抄下来）。

## P0-④ 状态注入验证（学习策略）

- 结论：采用方案 (b) 前缀重放，未做快照（方案 a）。理由：`SimulatedCombatWorld` 没有 Clone/Snapshot/Restore，可变字段约 84 个（含 JobGaugeModel、StatusRuntime），加快照必须改 Simulation；(b) 不动 Simulation，且直接检验"同种子同前缀逐位一致"，这是快照续跑成立的前提。
- 实现（tools/AEAssist4.BardAI.Trainer/StateInjection/）：PrefixReplay（截断与切点）、PrefixReplayRun（从零重放 + 逐行探针）、ReplayStateProbe（只读逐行读数：ActiveSong、Repertoire、SoulVoice、TotalDamageDealt、StatusTimeline 条数等）、PrefixReplayIdentity（逐位比较）、PrefixCostCommand（`eval prefix-cost`）。
- 逐位一致性：
  - 测试 test/AEAssist4.BardAI.Fidelity/LearnedStateInjectionTests.cs（3 条）：合成 parse 与真实 reference 首条，每份 6 个切点；同前缀两次，全部读数与结果字段相等；丢弃中断运行后整条重放与基线相等。
  - 真实数据：60 份 parse、600 个切点，同前缀两次不一致 0，前缀对整条历史不一致 0。
- 成本（artifacts/reports/state-injection/prefix-replay-cost.json，已 gitignore）：
  - 每切点前缀：中位 0.98 ms，均值 1.03 ms。
  - 整条重放中位：reference 1.87 ms、reference-101 1.92 ms、reference-102 1.92 ms。
  - K = 5000 个采样点估算：约 5.1 s（单核，实测均值 × K）；约 0.26 s 是单核除以 20 的假设值，未实测并行。
- 边界与注意：
  1. 该成本只计世界推进，不含策略决策（学习策略每帧的前向推理）。它是下界，策略接入后必须重测。
  2. rank 1 的整条首跑为 34.7 ms，明显高于其他 parse（推测为 JIT 预热，未单独验证）；中位数不受其影响。
  3. "中断续跑"测试只证明中断不污染后续运行；状态注入本身（从切点 t 恢复）没有被测，因为世界没有恢复 API。
- 失败项：本轮无失败。
- 未决（推荐默认）：
  1. 策略接入后前缀成本是否可接受：推荐默认，重测 K 点成本，若超过 60 s 再转方案 (a)。
  2. 是否在世界中加只读状态摘要（方案 (a) 增量）：推荐默认不做，等前缀成本超标再议。
