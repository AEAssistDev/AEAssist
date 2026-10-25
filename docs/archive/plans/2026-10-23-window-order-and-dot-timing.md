> 归档（非现行）：保留决策与读数出处，不作为当前依据。

# 窗内顺序与 DoT 时点（意图读数之后的两个实验）

> 历史实验记录（非现行）。现行参考：[docs/ai-acr/README.md](../../ai-acr/README.md)；后续计划：[2026-10-24-timeline-aware-planner.md](2026-10-24-timeline-aware-planner.md)。

> 目的：把"我们爆发窗内与顶尖 parse 差在哪"从**外观差**变成**值多少钱**。
> **只加读数与实验机制**：不改策略、不改权重、不改布局、不加门、不动模拟器机制。

状态（2026-10-23 02:55）：W0 / W1 / E1 / E2 全部完成。E1 = 杠杆（clip，+1.07 %，40/40 窗）；
E2 = 杠杆（median `r_window` 8.85 %、`r_episode` 0.66 %，6/6 窗）。结论与限制见 §11。

## 0. 触发：49.1 % 这个数被复审推翻

`14aae9b` 的独立复审 FAIL，三条都成立：

1. **窗没有配对。** 只有**解析侧**的猛者强击起点被当成绝对区间 `[start, start+20 000)`
   （`Benchmark/IntentMatch.cs:646-668`），我们自己的窗起点**只被计数**（`:789`）。正确的是
   "在解析第 k 个窗区间里"，不是"我们的第 k 个窗对它的第 k 个窗"。
2. **前缀 ordinal 不是序列对齐。** 窗内中间少一发/多一发，后面每个 k 整体错位
   （`Benchmark/IntentMatch.cs:679-683`），**一发错位就能造出 49.1 %**。
3. **"占比一致，只是位置不同"被自己的数据否掉。** 主读数 636 对上的混淆矩阵
   （`artifacts/reports/intent-match/lindwurm.json` 的 `confusion.cells`
   `[[177,0,113,0],[38,1,31,0],[142,0,134,0],[0,0,0,0]]`）：

| 解析 \ 我们 | Filler | Maintain | Burst | 解析占比 |
| --- | --- | --- | --- | --- |
| Filler 290 | 177 | 0 | 113 | 45.6 % |
| Maintain 70 | 38 | **1** | 31 | 11.0 % |
| Burst 276 | 142 | 0 | 134 | 43.4 % |
| 我们占比 | 56.1 % | **0.2 %** | 43.7 % | 636 对 / 一致 312 = 49.1 % |

`Burst` 占比几乎相同（43.4 / 43.7）这一条成立；**`Maintain` 是 11.0 % 对 0.2 %**——
顶尖 parse 在爆发窗里平均每窗刷一次 DoT，我们 636 对里只刷了 1 次。我们高出的约 10.5 个点
`Filler` 差不多正好是它。

**据此撤回三句话**（上一轮口头结论，不再使用）："窗内顺序是问题、占比只是位置不同"；
"w1..w4 的对齐率是窗对窗"；"97.7 % 对齐率可信"。前两条由复审否掉，第三条可能只是边缘切割，
要等 W0 把每窗偏移报出来才能说。

> **W0 重跑后（§11.1，2026-10-23）**：上面那张表是 ordinal 口径的旧读数。同一解析窗区间的新占比是
> 解析 46.96 / **12.14** / 40.89、我们 54.87 / **0.00** / 45.13；LCS 一致率是 71.1 %（80 窗，
> 头条 39 窗 71.25 %）。`Maintain` 缺口成立并且更大（12.1 % 对 0），`Filler` 的差是 7.9 个点而不是 10.5。

## 1. 已确认的口径（不再讨论）

- **真实游戏的 DoT 是施加时快照**（Owner 2026-10-23 确认）。模拟器同口径：施加那一刻把增伤倍率与
  暴击/直击的发动率、倍率一起拍成快照，之后每跳都用快照（`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:9-11`），
  直伤每次事件重算（`:177-178`），"已挂 DoT 的剩余期望"口径见 `:74-80`。
- 推论（§5、§6 都建立在它上面）：**窗内挂的新 DoT，整条 DoT（约 45 秒）的每一跳都带爆发倍率，
  包括窗结束之后的跳**；窗内刷新既有 DoT，则把剩下那些跳换成新快照（丢掉旧快照的剩余跳）。
- 因此原计划的 **A8（用 v2 逐跳伤害判快照/动态）取消**：游戏事实已由 Owner 定，模拟器实现有 `file:line`。
  本文不再在这方面留实验。

## 2. 窗与口径

沿用 `Benchmark/IntentMatch.cs:558-561`：窗起点 = 猛者强击（guid 101），窗长 20 000 ms，
**两侧各算各的**。W0 之后唯一正确的说法是"在解析第 k 个窗区间里的读数"，
我们自己的窗起点与偏移必须单独报。

**E1/E2 的口径决定（2026-10-23）**：统一 `--opener=none`，实验里的"窗"一律指**我们自己的**猛者窗
（起手 plan 不再介入，窗 1 的每一拍都能被钩子碰到）；解析窗只用于 E1.0 的参照分布与 `c−b` 的序数对照，
起点偏移 ≥ 1250 ms 的窗按 §9.2 单列或不进对照。

FFLogs 参考数据（`artifacts/fflogs/reference/reference-sequences.jsonl`，20 parse）**没有负时刻**：
第一条 GCD 在 312–1 160 ms（均值 767 ms），第一次猛者在 2 626–7 399 ms（均值 6 053 ms）。
真机"倒计时剩 1 秒按 GCD、开打瞬间落地"在记录里表现为 t≈0–1 s 的第一发，而不是一条 t<0 的记录。
我们的 episode 从 0 起、GCD 就绪，第一发在 0：比记录早约 0.8 s，这是一个**常数偏移**（不随窗累加）。
这一段不模拟（§8 不动模拟器），只作为口径写在这里。

**`opener=none` 的可行性已探**：`baseline --schedule=lindwurm --opener=none`（378.4 s）→
`raging-strikes=4`、`battle-voice=4`、`radiant-finale=4`、Burst 意图 2 400 ms，potency 72 180
（同轴 3G100 是 73 190）。窗不是起手 plan 独有的：策略自己会在 4 个 RS 窗口开爆发。

目标值只有一个：`ObjectiveValue = ExpectedDamage + PartyBuffDamage`
（`EpisodeResult.cs:168`）。DoT 分量已在结果行里单列（`EpisodeResult.cs:172` 的 `dot=`）。

## 3. W0：读数修正（进行中）

| # | 问题 | 出处 | 修法 | 验收 |
| --- | --- | --- | --- | --- |
| 1 | 窗不是配对 | `IntentMatch.cs:646-668,789` | 措辞改成"解析窗区间"；另报我们的窗起点与每窗偏移 `ourStart−parseStart` | 表头与 doc 无"窗对窗"字样；JSON 有 `offsets` |
| 2 | 前缀 ordinal 不是对齐 | `IntentMatch.cs:679-683` | 主读数换**窗内意图序列的 LCS**；逐 lag −2..+2 的一致率与 per-window best lag 直方图作诊断；k-th 表降为次读数 | 少中间一发的用例上新主读数不塌、旧口径塌 |
| 3 | 因果说法与数据矛盾 | 混淆矩阵 | 四个意图占比都报在主读数上；次读数子集的占比显式标注 | doc 无"只是位置"字样 |
| 4 | 同长 parse 会重复计我们侧 | `IntentMatch.cs:593-601,824-851` | 我们侧计数按 `RunId` 只累计一次（结构上做，不靠注释） | 两条同 `RunId` 的行，我们侧计数只算一次 |
| 5 | `OurShort` 用的是解析区间 | `IntentMatch.cs:785-789` | 我们侧按**自己的**猛者窗计数；偏移绝对值 ≥ 1250 ms 的窗单列、显式计数、不进头条 | 偏移窗被报出来，不被静默比较 |
| 6 | 定价列的测试不是回归守卫 | `RecordedCastsBasePotency.cs:62-67` | 逐动作对 `SimulatedActionSpecs.BardDefaults` 断言（220/140/700/200/140/200/280） | 改任一值即红 |

## 4. W1：实验机制（两个新钩子）

现有的强制机制只支持**单一动作的绝对时刻**：`ForcedGcd(BardAction, long AtMs)`
（当时的单动作强制入口，已随 Learned 研究命令删除），命中逻辑在 `PolicyRotationHost`（单次 `_forcedChecked`，同批删除）。
§5、§6 都需要它不具备的两件事。

### 4.1 `ForcedGcdPlan`：窗内序号强制

`(windowStartMs, windowEndMs, BardAction?[] slots)`：在 `[start, end)` 里**第 k 个真的提交出去的 GCD**
若 `slots[k]` 非 null，就必须是 `slots[k]`（k 从 0 起）；`null` = 这一槽不约束。长度 = 本窗要数的提交槽数，
耗尽即计划完成。

- 为什么不能用绝对时刻：换了第 3 发，第 4 发的发起时刻就变了；按时刻强制等于按顺序强制加一个不可满足的约束。
- 强制仍然只从**策略自己的候选集**里挑（与 `PolicyRotationHost.cs:179` 的 `TryForceGcd` 同一套 mask），
  候选集里没有 = `ForcedMisses++` 并退回策略原决策；**序号照样前进**（那一发确实交出去了）。
- 提交数少于 `slots.Length` = `PlanShortfall`，如实计数，不当 0。

### 4.2 `BannedGcdWindow`：时段禁用

`(IReadOnlyList<BardAction> actions, long fromMs, long toMs)`：策略的 argmax 命中其中任一动作且时刻落在
区间内时，改交**它的次优候选**；没有次优候选就照原样交，并 `BanUnaffected++`。**forced 槽优先于 ban**。

- 为什么需要：§5 的"把窗外那次刷新挪进窗里"是**两发动作的联动**——只强制窗内那一发，
  窗外那一发还在，就变成"多刷一次"（clip），量的不是同一件事。
- 已知代价与 P5 相同：策略跨帧状态已经记过 argmax，包没有"改记"的接口
  （`PolicyRotationHost.cs:154-156` 已写明），下一帧执行历史会自愈。读数里要提这一句。

### 4.3 验收（W1）

1. **无钩子时逐位相同**：不传两个新参数时 `ObjectiveValue` 与父提交逐位一致（同 seed、同场景）。
2. **确定性**：同计划两跑逐位相同；同窗换顺序时，`grants`（运气脚本）与 scene 一致——
   若运气随顺序变化，§5/§6 的读数各自要加一句口径说明。判定读数走 `TotalExpectedDamage`
   （相位无关），grant 相位不改变它；只有实际伤害读数（`DamageDealt`）会随顺序变，报告里分开。
3. **命中语义**：窗边界（`start` 含、`end` 不含）、第 k 发不可用时的 miss 与序号前进、
   `PlanShortfall`、`slots` 为空或全 null = 无操作、区间重叠 = 构造时抛。
4. **回归**：`ForcedGcd` 单动作行为与父提交逐位等价。

## 5. E1：DoT 时点值多少钱

### 5.1 E1.0 纯读数（先跑，不需要 W1）

从**已有**轨迹与记录算两组分布，不跑任何实验：

- 我们每次 DoT 提交相对最近猛者窗起点的偏移（分桶：`[-8,-6) [-6,-4) [-4,-2) [-2,0) [0,+2) … [ +20,+22)`），
  以及每个窗内 DoT 提交数；
- 解析侧同分布（用记录，`BardIntentClass` 的 Maintain 三条：stormbite / caustic-bite / iron-jaws，
  `Benchmark/BardIntentClass.cs:32-34`）；
- 两侧 DoT 提交总数的比值（分母要显式：如果我们在窗外也不刷，这是另一件事）。

产出：一张偏移直方图 + 一句"我们把 DoT 相对爆发放在哪里"。

**解析侧已先算（只读 `artifacts/fflogs/reference/reference-sequences.jsonl`，2026-10-23）**：
80 个猛者窗里 **71 个恰好有 1 次 DoT 提交**（9 个 0 次，没有 >1）；相对窗起点的偏移集中在
**12–18 s**（71 次里 49 次，0–10 s 只有 13 次）。**71 次里 70 次是 `iron-jaws`**（一发刷两条 DoT，
直接伤害只有 100），`stormbite` / `caustic-bite` 各 23 次、主要在起手。顶尖 parse 不是"窗内随便刷一次"，
是"**临窗末用 Iron Jaws 刷两条**"——45 s 的 DoT 只丢最少的旧跳，成本只有一发 GCD。
71 / 636 ≈ 11.2 % 与 §0 混淆矩阵的 Maintain 11.0 % 独立对上（矩阵虽是 ordinal 口径，这一条不是它的伪影）。

### 5.2 E1.1 反事实（2026-10-23 复审后三臂，同一门限）

三个臂共用：基线 `opener=none`、该 parse 的时长、lindwurm 轴；`start` = 我们自己的猛者起点；
`a` / `t_pre` = 基线 `[start−6 000, start)` 里最后一次 DoT 提交。**opening-dot 窗**（`t_pre` 是全场第一次
DoT 提交、没有"被刷新"的上一条 DoT）不是刷新实验，单列、不进 E1.1 判定。

- **clip（主判）**：不 ban；`slots` 与基线该窗等长，**最后一个 Filler 意图的 GCD 槽** = `a`，其余 null。
  只替换一发低价值 GCD，量"窗内提前重刷"的快照值；partyBuff / uptime 不动。
- **move-natural**：只 ban 三条 Maintain 到窗起点 `[t_pre, start)`，不强制；让策略自己刷。
  量"把窗外刷新搬进窗"的净效果（含策略自己的时机与 uptime）。
- **move-force（对照，不参与判定）**：ban 到末槽 + 强制末槽（§5.2 初版）。ban 会改写策略跨帧状态、
  可能丢掉窗外的 RF/RE，Δ 主要不是 DoT；原值保留作对照。

有效窗：clip / move-force = `PlanShortfall == 0 && ForcedApplied == 1`；move-natural = 窗内有 Maintain 提交
且 `BanUnaffected == 0`。判废原因（`empty-window` / `no-movable-refresh` / `no-filler-slot` /
`no-natural-refresh` / `ban-unaffected` / `shortfall` / `forced-not-applied`）单独计数，不当 0。
报逐窗 `Δ`、`Δ/obj_A`、`Δ/窗内期望伤害`、`ΔExpected`、`ΔPartyBuff`、`ΔDotPotency`、`ΔDotUptime`、miss/shortfall。

### 5.3 判定（现在写死，事后不改）

**杠杆** iff 中位 `Σ_窗 Δ / obj_A ≥ 0.5 %` **且**方向在 ≥ 70 % 的可评估窗上一致。
主判用 **clip**（干净臂：只有一发 GCD 被替换，partyBuff / uptime 不动）；move-natural 只报**真实刷新窗**
（opening-dot 窗不进）；move-force 只作对照、不参与判定。
`Σ_窗 Δ` 用逐窗臂求和：单窗 Δ 被整场的 `obj_A` 摊薄（4 个窗时同一份效应只剩四分之一），
单窗就卡 0.5 % 等于把单位弄错。同时报 `Δ / 窗内期望伤害` 作归一化诊断（分母与 §6.4 是同一个读数）。
未达即"不是杠杆"，如实记录，不许把 0.3 % 以下当结论（口径见 `tools/AEAssist4.BardAI.Trainer/AGENTS.md`
第 5 条：0.3 % 以下的差值不作结论）。

## 6. E2：窗内顺序求解器

### 6.1 束搜索

对我们自己的每个窗：`N` = 我们基线在该窗提交的 GCD 数（**用我们的发数**，比较才公平；解析发数另记一列）。

- 部分解 = 前 j 槽的顺序；评估 = 跑一次完整 episode（`ForcedGcdPlan` 只约束前 j 槽，其余交回策略），
  取 `ObjectiveValue`。**不做截断**：截断会把下游连锁反应丢掉。
- 扩展：对该 rollout 里第 j+1 个决策点取策略自己分数最高的 `C` 个候选作分支。
- 束宽 `B`、候选数 `C` 默认 16 / 4；`B`、`C` 必须由 §6.3 校准过。
- 候选集**必须允许 DoT 动作**（§0 的 `Maintain` 缺口说明窗内动作集合本身就不对）。

### 6.2 解析臂

按序号强制解析在该窗里的 GCD 序列。动作不可用（我们的 catalog/mask 打不出来）= miss，
该窗标 `parse-arm unusable` 并单列，**不当 0**。

### 6.3 校准

`N ≤ 3` 的窗做**穷举**（`C^N ≤ 64`），量出束搜索与穷举的差。`c` 是下界：
正结论可信，负结论只能说"束搜索没找到"。

### 6.4 判定（现在写死）

- 主指标 `r_window = (c − a) / 窗内结算威力`；**中位 ≥ 5 % 且 `c − a > 0` 的窗 ≥ 70 %** ⇒ "窗内顺序是杠杆"。
- 副指标 `r_episode = (c − a) / obj_A`，与历史杠杆（0.1–0.35 %）同尺度。
- 并列报 `c − b`（解析顺序）：`c−b ≈ 0` 且 `c−a` 大 ⇒ 顶尖选手该窗已接近最优、顺序该交给求解器；
  `c−b ≈ c−a ≈ 0` ⇒ 我们窗内在我们自己的模型里已接近最优，**这个方向判死**。

## 7. 预算

一次 episode 实测约 0.07–0.25 秒（`artifacts/counterfactual/final-free/manifest.json`：60 行 / 4.536 s；
`artifacts/counterfactual/p5/manifest.json`：368 行 / 42.55 s）；`free` 场基线 + 60 个决策点 = 4.5 秒。

| 规模 | episode 数 | 墙钟 |
| --- | --- | --- |
| E1.0 | 0（只读已有轨迹/记录） | 秒级 |
| E1.1 一窗 | 2 | 秒级 |
| E1.1 全量（20 解析 × 2 窗） | ~80 | 分钟级 |
| E2 一窗（N=8, B=16, C=4） | ~512 + 基线 | 40–130 秒 |
| E2 首轮：3 解析 × 窗 1–2 = 6 窗 | ~3 100 | **4–13 分钟** |
| E2 全量：20 解析 × 窗 1 | ~10 300 | 12–43 分钟 |

首轮只跑 E2 的 6 窗；`r_window` 明确（不论正负）才扩到全量。

## 8. 不做什么

- 不改策略、权重、`PolicyLayout`、`BardAction`、模拟器机制；不动 `Selection()` 与 `HeldOut`；不加门。
- 不做全候选笛卡尔积（N=8、C=4 ⇒ 4⁸ = 65 536 发）；束搜索 + `N ≤ 3` 穷举校准就是本次上限。
- 不做"求解结果变成运行时查表"——那是 E2 判为杠杆之后的**下一项**任务（蒸馏或 L2 换结构）。
- 不动 A1–A4；A8 已取消（§1）。
- `game-recorded` / `recordedCastsBasePotency` 不进任何判定；`aiRatio` 只用 sim-priced。

## 9. 风险与已定选择

1. **运气脚本会不会随顺序变**：proc 脚本是钉住的，但 W1 必须验（§4.3.2）。若变，`c−a` 里混了运气，
   报告要分开说。
2. **窗内 N 用我们的发数**，解析发数另列；两侧窗起点偏移 ≥ 1250 ms 的窗在 E1/E2 里都要单列。
3. **E1 可能没有行**：如果我们连窗外都不刷 DoT，那说明问题在上游（DoT upkeep 本身），
   报告如实写，E1 判"无对象"而不是"不是杠杆"。
4. **E2 的 `c` 是下界**，见 §6.3。
5. 首轮轴 `--axis=lindwurm`（与旧读数同轴，可比）。
6. **`--opener=none` 换了基线**：E1/E2 的读数描述"策略自己在窗内的行为"，不与生产起手（3G100）的
   旧读数直接比；第一次猛者的时刻由策略决定，与解析窗偏移 ≥ 1250 ms 的窗按 §9.2 单列。

## 10. 执行协议

- 一步一个**实现子 Agent**，随后**主 Agent 复审**并出 PASS/FAIL（不再另起独立复审子 Agent）；
  不打勾不进下一步。
- 实现子 Agent 的交付物：`git diff --stat`、跑过的命令与原始输出、对验收项的逐条自证；
  只改协议里点名的文件，范围外改动一律退回。
- 主 Agent 复审：读 diff（不只看摘要）→ 重跑构建与目标测试 → 逐条核验收 →
  查范围蔓延、契约 ABI、文档与 i18n 同步；FAIL 用编号缺陷退回**同一个**子 Agent。
- 同一时刻只允许一个构建/运行：训练器输出目录被长跑占用时构建会 MSB3027（`artifacts/reports/p0-deterministic-budget.md`）；
  主 Agent 复审跑命令时，实现子 Agent 不得同时在跑。
- 测试优先 `dotnet test test/AEAssist4.CombatRoutine.Tests -p:Platform=x64`；本机 testhost 被沙箱拒时
  才用进程内 runner（`dotnet <testdll> -class <FQN>`），并在交付里写明用了哪种。
- 训练器命令要 `--allow-research`；`--weights` 必须显式给，别让 `CreatePrior()` 顶上。
- 新增顶层类型要同步 `tools/AEAssist4.BardAI.Trainer/AGENTS.md`（≤7168 B）；`Benchmark/` / `Counterfactual/`
  的子目录 AGENTS.md 在 731f65e 已删，新增类型的归属按 `docs/conventions/documentation.md:21` 处理。

## 11. 实测

按 §3 / §5.3 / §6.4 三张判定表各自填一节。**结论只有"杠杆"与"不是杠杆"两种写法**，
不得出现"有一定效果"。

### 11.1 W0（读数修正，2026-10-23）

`intent-match --axis=lindwurm` 重跑，产物 `artifacts/reports/intent-match/lindwurm.json`：

- 主读数 = 窗内意图序列 LCS。**39 / 80 个解析窗进头条**；41 个因我们起点偏移 ≥ 1250 ms 单列
  （偏移绝对值 1 330–6 649 ms），0 个"没有我们窗"。
- 头条 LCS 一致率 **71.25 %**（223 / 313）。把 41 个 offset 窗也算进来是 **71.12 %**（463 / 651）——
  被排除的那半既没有更好也没有更差，头条不是挑出来的。
- 旧 ordinal 口径（覆盖全部 80 窗的 636 发）是 **49.06 %**，现在只作诊断。
- 同一解析窗区间的四意图占比：解析 Filler 46.96 / **Maintain 12.14** / Burst 40.89；
  我们 54.87 / **0.00** / 45.13。§0 的 Maintain 缺口成立，而且是 0 不是 0.2 %。
- 判读：49.1 % 确实是 ordinal 在未对齐窗上的读数；修正后**整体意图一致率是 71 % 量级**，
  真正刺眼的是 DoT 维护——顶尖 parse 12 % 的窗内 GCD 是 DoT 刷新，我们一次都没有
  （解析侧 71 / 80 个窗有刷新，其中 70 次是 `iron-jaws`，见 §5.1）。

### 11.2 E1（DoT 时点，2026-10-23）

**E1.0（20 parse，opener=none，只读基线 trace）**：两侧 DoT 提交总数 237 vs 240（0.99），位置完全不同——
我们 157/237 发在最近猛者窗 ±22 s 之外，80 窗里 60 窗 0 发；解析 71/80 窗恰好 1 发（70 次 `iron-jaws`），
偏移集中在 12–18 s。我们把 DoT 当"每 40 秒的维护"，不是爆发窗的一部分。

**E1.1（每臂 40 窗 = 20 parse × 前两窗；同一门限）**：

| 臂 | median(ΣΔ/obj_A) | 正窗 | 窗 0 / 窗 1 中位 | Δ 分解（均值/窗） | 判定 |
| --- | ---: | ---: | ---: | --- | --- |
| **clip（主判）** | **+1.071 %** | 100 % | +0.543 / +0.528 % | Expected +486；PartyBuff 0；Dot −22.5；Uptime −0.37 % | **杠杆** |
| move-natural | +1.809 % | 100 % | +1.471 / **+0.284 %** | 窗 0：Party +897；窗 1：Expected +304，其余 0 | 不作为杠杆（见下） |
| move-force（对照） | −3.553 % | 50 % | +2.462 / −5.959 % | Party −915、Expected −883/窗 | 不参与判定 |

- **clip 是干净臂**：不 ban，只把窗内最后一个 Filler 换成 `iron-jaws`；两窗各自都过 0.5 % 门，
  `ΔPartyBuff = 0`、`ΔUptime ≈ 0`、`ΔDotPotency` 只 −45 / −22.5（旧跳被 clip 掉的量），增益全在
  `ΔExpected`（快照倍率）。→ **DoT 时点是杠杆**：窗内提前重刷值约 **+0.5 % obj_A/窗**，
  两窗合计 **+1.07 %**，40/40 窗方向一致。
- **move-natural 的 lever 是 opening-dot 窗撑的**：窗 0（我们第一个 RS 在 0.7 s，`t_pre` 是起手 DoT，
  不是刷新）有 +897 partyBuff，来自 ban 改写首 0.6 s GCD 后 RF/BV 的相位变了；真实刷新窗 1 只有
  **+0.284 %**（纯 Expected +304，partyBuff / dot / uptime 全 0），低于 0.5 % 门。按预注册门（含
  opening-dot 窗）它整体是 lever，但**按 §5.2 的刷新口径不是杠杆**：只把窗外那一次搬进窗
  （策略自己在 3.15 s 刷）不够。
- **move-force 的负值不是 DoT**：ban + force 丢掉窗外 RF/RE（Party −915、Expected −883/窗），
  `ΔDotPotency` 只 −267；保留作对照，不进判定。

结论：**DoT 时点是杠杆**——把 DoT 刷新放进爆发窗末段、替换低价值 Filler，值约 +0.5 % obj_A/窗
（两窗 +1.07 %，40/40 正）；"只把窗外刷新搬进窗"不够（+0.28 %/窗）。E2 的候选集必须包含 DoT 动作，
窗内顺序求解要允许它在末段出现。

### 11.3 E2（窗内顺序，2026-10-23）

试跑：3 parse（rank 1–3）× 2 窗，`B=16`、`C=4` + Maintain 注入；**3 705 episodes / 644 s**。

| parse | 窗 | N | M | a | c | c−a | r_window | r_episode | dot 注入 |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 0 | 8 | 7 | 92 847.4 | 93 330.8 | +483.4 | +7.269 % | +0.521 % | 1 |
| 1 | 1 | 8 | 9 | 92 847.4 | 93 476.9 | +629.5 | +9.012 % | +0.678 % | 2 |
| 2 | 0 | 8 | 8 | 93 464.5 | 93 947.9 | +483.4 | +7.269 % | +0.517 % | 1 |
| 2 | 1 | 8 | 9 | 93 464.5 | 94 072.0 | +607.5 | +8.697 % | +0.650 % | 0 |
| 3 | 0 | 8 | 8 | 96 177.7 | 96 896.0 | +718.3 | +10.800 % | +0.747 % | 1 |
| 3 | 1 | 8 | 9 | 96 177.7 | 96 940.9 | +763.2 | +10.926 % | +0.794 % | 1 |

- **判定：杠杆**。6/6 窗有效、`c > a` 全正；median `r_window` = **8.854 %**（门 5 %），正窗 **100 %**
  （门 70 %）；`r_episode` 中位 **0.664 %**，约为历史结构杠杆（0.1–0.35 %）的两倍。
- `c` 是**可达顺序**（下界），所以正结论成立；`calibration: none`——没有 `N ≤ 3` 的窗，未做穷举。
- 最好顺序的形态（窗 0）：slot 5 把 Filler 换成 `stormbite`（原排名 5，DoT 注入），slot 1 也从策略的
  chosen 换成排名 3 的 `stormbite`；即"**晚窗刷新 DoT + 把高价值 GCD 往后挪**"，与 E1 的 clip 结论同向。
- 解析臂 6/6 `parse-arm unusable`（2–3 发动作在我们的候选集里打不出来），`c−b` 无值：只能回答
  "我们窗内还有约 9 % 的窗口伤害可挖"，不能回答"顶尖选手该窗是否已接近最优"。
- 结论：**杠杆**。窗内顺序不是噪声：一个可达顺序把窗口伤害抬约 9 %、整场 +0.66 %。下一步（§8）是把
  求解结果蒸馏或换 L2 结构，不在本计划内。

## 12. 执行前复审（主 Agent，2026-10-23）

> 12.1–12.8 是 02:00 前的执行前快照；W0/W1/E1/E2 的收尾与结果以 §11 为准。12.2 的两行（3、6）与
> 12.6 的 top-C 一行在收尾后已满足，就地标注。

### 12.1 代码状态

`dotnet build test/AEAssist4.CombatRoutine.Tests` 在 `Benchmark/IntentMatch.cs` 报 24 处错，全是报告层
没跟上新的记录形状：`AppendMix` / `MixSummary` / `Ordinals` / `StartMs` / `OurGcds` / `Aligned` /
`Matched` / `AlignedRate` / `OurInWindow` / `ParseGcdsInWindow` / `OurGcdsInWindow`。
`IntentMatchTests.cs` 未随 14aae9b 更新：多处用例断言已删成员；`:403` 把 §3.4 的 bug 钉成期望
（`OurGcds == 6`，按 `RunId` 去重后应为 4）；`:545` 读
`docs/plans/2026-10-23-intent-agreement-metric.md`，该文件已被 731f65e 删除。
`artifacts/reports/intent-match/lindwurm.json` 是 01:06 的旧产物（`primary.rule` 还是 ordinal 对齐），
49.1 % 在新口径下不可复现。

**收尾（2026-10-23 02:00）**：构建 0 error；`IntentMatchTests` 17 tests / 0 failed；全量 1288 tests /
0 failed / 1 环境跳过（`FflogsV2ImporterTests` 的 `Assert.Skip`）；`intent-match` 重跑见 §11.1。

### 12.2 §3 六项对照

| # | 状态 | 证据 |
| --- | --- | --- |
| 1 偏移窗单列 | 已落 | `IntentWindowAlignment.OffsetMs` / `Headline`；JSON 写出仍旧名（红） |
| 2 LCS 主读数 | 已落 | `IntentMatch.Compare` 的 `LongestCommonSubsequence`；报告层与测试未跟完 |
| 3 四个占比上主读数 | 已落 | `OurInParseMix` 与 `ParseMix` 取同一解析窗区间；混淆矩阵明确标为 prefix ordinal 诊断（不再冒充主读数） |
| 4 同 `RunId` 只计一次 | 已落 | `IntentRunTotals` + `Aggregate` 从 `RunTotals` 读；测试期望值仍钉旧 bug（§12.1） |
| 5 `OurShort` 用自己窗 | 已落 | `OurShort => OurGcdsInOwnWindow < ParseGcds` |
| 6 逐动作定价守卫 | 已落 | `IntentMatchTests.TheSevenScaledActionPricesArePinnedAtTheirBaseValues` 钉住 7 个值（220/140/700/200/140/200/280） |

### 12.3 W0 完成门

构建绿 + `IntentMatchTests` 绿（按 LCS/偏移语义重写：`:403` 的期望 6 → 4，`:545` 的已删文档依赖去掉）
+ 重跑 `intent-match --axis=lindwurm` 出新 `lindwurm.json`（含逐窗 `ourStartMs/offsetMs`、LCS、两个分母、
四意图占比）+ §11 填 W0 一段。W0 没收尾不得开 W1。

### 12.4 §4 的三条接缝（W1 按这个实现）

1. **提交计数只能数"世界真的接受了"的那一发**：`BardEpisodeRunner.ObserveSubmissions` 已经在做这件事
   （`SimulatedCombatWorld.Action.cs` 的成功返回段里 `ActionRequests++` 与 `LastSuccessfulActionId` 同时更新，
   失败路径不碰），把 `NoteSubmitted(atMs, isGcd)` 从那里喂给计划即可。`OnExecutionEvent` 也能用，但事件
   只带 `AttemptId`、不带动作/车道（`ExecutionEvent` 只有 `Key`/`State`），要再查帧执行历史，反而更绕。
   **resolve 侧不能代替**：GCD 槽 ready 后可能连续多帧进 `ResolveGcd`，按 resolve 计数会重复；
   且 `ForcedApplied` 现在在返回 intent 时就置真，提交失败不会回调，已经高报。
2. **`slots` 要能表达"只强制第 k 槽"**：`BardAction` 非空，前缀数组表达不了 null。用 `BardAction?[]`
   （`null` = 不约束，长度 = 该窗的提交槽数）：§5.2 的"只强制最后一个窗内槽"与 §6.1 的"前 j 槽"都能表达。
   §4.1 的"第 k 个必须等于 `slots[k]`"与"miss 后序号照样前进"仍冲突，必须写明：
   `PlanShortfall` / `ForcedMisses` 非零时不构成有效强制臂。
3. **首窗被起手 plan 占着**：优先级是 `激活 Plan → Resolver`，plan 出手时 `ResolveGcd` 根本不跑。
   3G100 在猛者之后还有 `burst-shot`、`radiant-encore` 两个 GCD（`BardOpeners.cs:115-119`），所以窗 1 的
   slot 0/1 钩子够不到。**已定（§2）：E1/E2 统一 `--opener=none`**，窗 1 的每一拍都可强制；报告注明
   这是"策略自己的起手"，不与 3G100 的旧读数直接比。

**实现状态（2026-10-23 02:12）**：`ForcedGcdPlan` / `BannedGcdWindow` / `GcdInterventions` 已落，
host 与 runner 接线完成；`ForcedGcdPlanTests` 11/11、`CounterfactualLabelTests` 6/6、全量 1299/0。
`opener=none` 的可行性已探（§2：同轴仍开 4 个 RS 窗）。

### 12.5 E1 的口径（数据已改了两处）

- **禁到窗起点**：`[t_pre−1, t_pre+1)` 只禁一帧（帧距 100 ms）；下一拍（约 2.5 s、仍在窗外）argmax
  大概率还是这发 DoT。改成 `[t_pre, start)`。
- **强制槽要在窗末，不在窗首**：解析侧 71 次窗内刷新里 49 次落在 12–18 s（§5.1），窗首刷新的 clip 最大。
  按窗末槽测，才是在量"快照值多少"，而不是"位置错多少"。
- **分母单位**：单窗 `Δ/obj_A` 被整场摊薄（4 个窗时只剩四分之一），gate 要用 `Σ_窗 Δ / obj_A`（§5.3 已改）。
- 移动刷新必然改 uptime：报告同时给 `ΔDotPotency` 与 `DotUptime`。`ObjectiveValue` 走
  `TotalExpectedDamage`（`BardEpisodeRunner.cs:391`），暴击/直击相位噪声不进读数，§9.1 可以降级。
  可评估窗数、`n/n_eff`、miss / shortfall 单列。

### 12.6 E2 的两处缺口

- §6.4 的分母"窗内结算威力"：**已落**（E1 的 `EpisodeOptions.WatchWindows` +
  `EpisodeResult.WindowExpectedDamage`，`end − start` 的期望伤害差分），E2 直接用。
- top-C 候选观测面：**已落**（`GcdCandidateSnapshot` + `PolicyRotationHost.onGcdCandidates`，分数降序、
  tie 按动作序号；E2 驱动按 `AtMs` 去重，并把当时可用的 Maintain 注入候选集）。

### 12.7 预算（已核）

§7 的"0.07–0.25 秒/episode"与两份 manifest 对得上：`artifacts/counterfactual/final-free/manifest.json`
60 行 / 4.536 s（0.076 s/行），`artifacts/counterfactual/p5/manifest.json` 368 行 / 42.55 s（0.116 s/行）。
按 0.12 s/episode 折算：512/窗 ≈ 61 s，6 窗 ≈ 6 min，20 窗 ≈ 20 min；§7 的表仍是保守估计，不用改判定。

### 12.8 文档口径

§0 / §2 / §3 / §5.1 的 `file:line` 多取自 14aae9b，HEAD 已变（例：§3 表头的 `IntentMatch.cs:646-668`
现在指向 `IntentMatchRow`）。实现时按符号找，不要按行号。新增顶层类型要同步
`tools/AEAssist4.BardAI.Trainer/AGENTS.md`；`Benchmark/` / `Counterfactual/` 的子目录 AGENTS.md 在 731f65e
已删，新增类型的归属按 `docs/conventions/documentation.md:21` 处理。
