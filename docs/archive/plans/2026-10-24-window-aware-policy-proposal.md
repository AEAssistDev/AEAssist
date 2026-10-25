> 归档（非现行）：保留决策与读数出处，不作为当前依据。

# 2026-10-24 窗感知策略改动提案（需用户放行）

> 历史实验记录（非现行）。现行参考：[docs/ai-acr/README.md](../../ai-acr/README.md)；后续计划：[2026-10-24-timeline-aware-planner.md](2026-10-24-timeline-aware-planner.md)。

状态：**待批准，未动代码**。本文件只描述改动与验收，不改 `BardPolicy` / `BardPlanLayer` / 权重。

## 0. 为什么需要放行

`docs/plans/2026-10-23-buff-coverage-and-distillation.md` 的 A0–E 已把"只换权重/只加特征"的路走完：
C1（L2 蒸馏）、D2（v4 标签）、D2b（30 维受限）、ES 探针、E（交互权重扫描）、P5 实测反事实标签——
**没有一条让 Selection 不掉**（最好 −0.2 %），三轴读数仍是 LCS 71.25 / Maintain 0 / rsOgcd 9.27。
E2 的 +8.85 % 窗口缺口是**序列效应**（第 5 槽刷 DoT，让 45 s 快照吃掉整段增伤），线性打分器给不出
"为后面三槽牺牲这一槽"的信用分配，所以权重拟合必然把它学成"整体多刷 DoT"，然后被 Selection 罚。

计划 §11 写明"不改策略逻辑"，因此下一步必须由用户放行。下面两条是最小、可回退的两个选项。

## 1. 选项 ①（推荐）：plan 层加一台"窗内 DoT clip"谓词

`src/AEAssist.ACR.BardAI/Ai/BardPlanLayer.cs` 已有三台谓词机（`Burst` / `DotRefresh` /
`HoldForPartyBuff`），只读现成帧事实，活跃时给意图加一次 `RequestBias`（1.0），默认 `Off`。

新增第四台 `WindowDotClip`：

```
触发条件（全部只读 BardState）：
  RagingRemainingMs > 0                       // 在猛者窗内
  且 RagingRemainingMs <= 2500                 // 窗末最后一发 GCD（按 2500 ms 基准）
  且 两条 DoT 都在（Caustic/Storm > 0）
  且 min(CausticRemainingMs, StormRemainingMs) <= 42500
                                              // 排除"刚刷过"的那一发（刷完是 45 000）
  且 GcdRemainingMs <= 0                       // 这一发 GCD 真的能打
效果：RequestBias(Maintain, 1.0)，并抑制同帧 Burst 的这一次 bias（见下）
```

> 2026-10-24 03:20 修订：第一版写的是"DoT 会在窗后 5 s 内到期"，实测 61 个窗内帧的
> `minDoT − RS` 是 19 400–38 500 ms，条件几乎永不成立（隔离读数与基线逐位相同）。E1 的 clip 是
> **窗末替换 Filler**、用猛者快照覆盖之后 45 s，所以改成"窗末那一发、且 DoT 不是刚刷的"。

- 数据来源：全部是 `BardState` 现有字段，不加跨帧状态、不读世界。
- 为什么不是"每窗都刷"：E1 的 clip 臂是**窗末替换低价值 Filler**，不是提前刷；提前刷会浪费现有 DoT
  的剩余跳数，这正是 E 扫描里 `f18/f19/f21` 掉 Selection 的原因。
- 预期收益：E1 clip = +1.07 % obj / 两窗（40/40 窗正），Maintain 占比从 0 提到 8–12 %。
- 风险：`WindowDotClip` 与 `Burst` 同时活跃时两个 `RequestBias` 叠加（+2.0 到 Burst 与 Maintain 各一份），
  需要先跑一遍"同时活跃的帧数"读数；> 5 % 的帧就要改成互斥。

  **2026-10-24 03:05 实测推断（写进实现前）**：`WindowDotClip` 活跃 ⇒ `RagingRemainingMs > 0` ⇒
  `BurstWindowOpen` 为真 ⇒ `BurstEnter` 含 `|| BurstWindowOpen` 且窗内 `BurstExit` 恒假 ⇒ `Burst` 那台
  **按构造 100 % 同时活跃**。两边各 +1.0 会让相对顺序不变、L1 永远不翻。所以实现改为**互斥**：
  `WindowDotClip` 活跃时抑制 `Burst` 的这一份 bias，只给 `Maintain` +1.0；单测钉住"clip 成立 → Maintain 有、
  Burst 没有"，并统计被抑制的 Burst 帧数。
- 回滚：`BardAiRotationEntry.PlanArbitration` 默认仍是 `Off`；训练器 `--plans=on` 才启用，线上默认不变。

## 2. 选项 ②（备选）：`ResolveGcd` 的窗内序列重排

在窗内（`RagingRemainingMs > 0`）对候选做一次**有界**重排：对每个候选估"打它之后本窗还能打几发 +
它是否让 DoT 快照覆盖整窗"，按估值排序取第一。等价于把 E2 的求解结果嵌进决策。

- 代价：每个窗内 GCD 决策点多做 ≤ 28 次轻量估算（不跑世界、不建 episode），预期 < 0.1 ms/帧；
  但"估未来"需要一套近似，可能与 E2 的真实束搜索差很多，收益不确定。
- 风险：这是真正的策略改动，回滚只能靠开关；验收成本也比 ① 高。
- 除非 ① 的读数明显不够，否则不建议先做 ②。

## 3. 验收（两条选项共用，先写死）

1. `eval --suite=selection --against=src/AEAssist.ACR.BardAI/Ai/weights.json`：
   aggregate **≥ +0.3 %**，且**没有单场回退 > 1 %**。
2. 三轴 `intent-match`（lindwurm / m1s / m2s）：
   - LCS 各 ≥ 冻结基线 −1 pp；
   - `lindwurm` 的 Maintain 占比 **≥ 8 %**（基线 0 %），三轴都不许下降；
   - `rsOgcd` 各不低于冻结基线 −0.5 pp。
3. `window-order --parses=3 --windows=2`：`a`（策略臂）相对基线提升，回收率 `(a′−a)/(c−a)` ≥ 50 %。
4. `dotnet build AEAssist4.sln` 0 error、全量测试 0 失败、`--ai-run` 五阶段 + 倒计时全过。
5. 以上读数写进计划 §15 的新一节（E2 运行时化），只写"达标/未达标"。

## 3.5 实测（2026-10-24 03:35，实现 = `WindowDotClip`，隔离读数）

实现落在 `BardPlanLayer`（第 4 台谓词 + 对 `Burst` 的同帧抑制 + 专属加成强度 `WindowDotClipBias = 4f`，
`RequestBias` 仍是 1.0、旧三台不变）；`BardPolicy.UpdatePlans` 只补 4 行取值；默认 `PlanMode.Off` 不变。

| 读数 | 默认 | 只开新谓词（临时短接旧三台，已还原） |
| --- | --- | --- |
| Selection aggregate | 27 943.44 | **27 963.41（+19.97 / +0.071 %）** |
| free / lindwurm objective | 40 492 / 96 530 | 40 555 / 96 593（各 +63） |
| `lindwurm` LCS | 71.25 % | **73.80 %（+2.55 pp）** |
| `m1s` LCS | 71.37 % | **74.19 %（+2.82 pp）** |
| `m2s` LCS | 62.09 % | **64.84 %（+2.75 pp）** |
| `lindwurm` Maintain 占比 | 0.00 % | 0.00 %（没变） |
| `rsOgcd`（三轴） | 9.27 / 5.62 / 4.43 | 不变 |

读法：

- **LCS 三轴同向 +2.6~2.8 pp**，Selection 也**正**（+0.071 %），但没到 §3 的 +0.3 % 门——它是"方向对、量不够"，
  不是"不能做"。
- Maintain 占比没动：窗末确实翻成了 Maintain 意图，但第二层在 Maintain 下选出来的动作不是 DoT
  （`iron-jaws` 的 action bias 在 Maintain 行里虽然是正号，但被状态特征/其它候选压过），所以"意图"翻了、
  "动作"没翻。LCS 的提升来自窗末那一发换成了更接近解析的 GCD。
- 1.0 的 `RequestBias` 翻不动（实测 `Burst` logit 领先 > 2），所以这台的加成强度单独提到 4.0；旧三台仍是 1.0。

**上线前还差一步**：当前 `PlanMode` 只有 `Off/On/Idle`，`On` 会把旧三台一起打开（它们合计 −2.4 %）。
要把这台单独放出去，需要给 plan 层加一个谓词选择（例如 `BardPlanMode.Clip` 或位掩码），并让
`BardAiRotationEntry.PlanArbitration` 与训练器 `--plans=` 认识它。这一步做完才有资格谈"达标"。

**2026-10-24 03:55 更新：掩码已完成**（`[Flags] BardPlanPredicate`、`BardPlanMode.Clip`、`--plans=clip`；
默认仍 `Off`）。`--plans=clip` 的读数与上面隔离表**逐位一致**（Selection 27 963.41、LCS 73.80/74.19/64.84、
`rsOgcd` 9.27/5.62/4.43），30 条 plan 测试全绿、`--ai-run` 全过。

**继续补 Maintain 的两次尝试都失败**（都按"加权重"处理，仍不改动作层）：

| 尝试 | 结果 |
| --- | --- |
| `ActionBiasIndex(Maintain, IronJaws)` +1 / +2 / +4 | Maintain 到 9.7–10.4 %，但 Selection **−8.3…−8.7 %**（worst −42.6 %）、LCS 65.8–69.7 % |
| 共享交互维 `f21`（DoT 活过窗）× `plans=clip`，值 1/2/4 | Maintain 23 %→52 %，但 LCS 62 %→47 %、Selection −0.5…−4.0 % |

结论：**"让第二层多刷 DoT"用权重做不到**——只要 DoT 刷新频率上去，objective 与 LCS 一起掉。窗末 clip
的收益是"每窗一发"的精确时点，不是"多刷"。到 8 % Maintain 只剩动作层规则（选项 ②）一条路。

## 4. 需要用户回复的一句话
- 允许改 plan 层（选项 ①）：回 **"做 ①"**；
- 允许改动作层（选项 ②）：回 **"做 ②"**；
- 都不允许：回 **"停在诊断"**，目标标记为"诊断完成、未达数值目标"。
