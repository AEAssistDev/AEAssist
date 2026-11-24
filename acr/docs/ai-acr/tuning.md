> 回答什么问题 / 读者 / 不回答什么：回答现在有哪些可调面、现值是多少、怎么跑评估、什么算过、哪些参数不进策略数据；读者是调参与验收的人；不回答估值公式（见 [valuation.md](valuation.md)）与逐格恢复读数（见 [recovery.md](recovery.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> **本轮没有可训参数集，也没有位策略。** 收益算术是闭式的；策略出口是宿主的 `IPolicyProvider`。策略面是显式数据：`src/AEAssist.ACR.BardAI/Policy/SchedulePlan.cs`（排班项）与同目录的 `BardPolicyParameters.cs`（两个排班容差）；逐项取值与依据见 [policy-values.md](policy-values.md)。

# 策略数据面

| 数据 | 内容 | 消费者 |
|---|---|---|
| `SchedulePlan.SongAxis` | 三首的先后与各自的切歌提前量 | `BardScheduler.TryDue` 到点强制交出下一首；`BlocksSongSwitch` 把其它换歌候选剔出候选域 |
| `SchedulePlan.BurstHead` | 爆发窗头之后第几个 GCD 交哪件开关（猛者 / 战斗之声 / 光明神 / 纷乱箭） | 同上；窗头取时间轴的 `Allowed` 窗，没有时间轴时退回歌轴周期起点 |
| `SchedulePlan.ApexHold` | 绝峰箭的暂缓条件（猛者剩余 / 冷却两个时间门槛） | `BardScheduler.CollectHeldApex` 把绝峰箭剔出候选域 |
| `BardPolicyParameters` | 三个执行面容差（切歌织入余量 `SongCutWeaveLeadMs`、排班项搁置时长 `BurstStepSkipGraceMs`、歌切重问配额 `SongCutRetryMs`）；判定条件由收益算术算，不落常数。PP 攒层是 `Decision/PitchPerfectHoldRule.cs` 的默认开启机制，不是参数 | `BardScheduler`、`BardPolicyOptions`、`BardConstraintSource` |

逐项取值的依据（事实 / 从哪条原则推出）与改动影响面在 [policy-values.md](policy-values.md)。

判据的原始出处与实测值在 `artifacts/analysis/v1-policy-parameters.md` 与 `artifacts/analysis/gates-rationale.md`（判据的原注释）。参数表只有 3 个执行面容差（`BardPolicyParameters`）与 8 个排班项（`SchedulePlan`：3 条歌轴 + 4 件窗头开关 + 1 条绝峰箭暂缓），逐项依据见 [policy-values.md](policy-values.md)：**没有消费者的字段不许存在**。PP 攒层曾是两项默认关闭的措施面 gate（T4.4 否证），S4 起改成 `Decision/PitchPerfectHoldRule.cs` 的默认开启机制并删掉整条开关链，见 [negative-results.md](negative-results.md) 的 T4.4 / S4 节。

# 现在能跑的评估

```powershell
# 单副本重放：无指挥基线臂，报告 schema scenario-v1
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research

# 配对判决：同 parse 上跑两套装配，只换被判定的那一项，报告 schema paired-v1
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research `
  --paired=artifacts/reports/scenario/base.json,artifacts/reports/scenario/cand.json --window=170000

# 五条原则的 KPI 采样与门槛
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research
```

`eval scenario` 走"约束集候选 + 收益选择"，再由排班项把零威力动作（三件开关、纷乱箭、换歌）按时刻强制交出。`R` 由 `ScenarioRunner` 按 top-20 parse 双侧重放报出，口径见 [workflow.md](workflow.md)。

# 没有可调参数集

生产侧不读任何参数文件：策略数据是代码里的两个默认值——`BardPolicyOptions.Schedule`（默认 `SchedulePlan.Default`）与 `BardPolicyOptions.Parameters`（默认 `BardPolicyParameters.Default`）。V2 每轮替换的是这两个默认值，不是代码分支。

- 收益算术是闭式的：`BardRewardModel.DirectRewardOf` + `BardExpectedGain.DotDelta` / `ResourceDelta` / `BardSongValue.Delta`，没有常数可调。
- 候选生成只剩硬判据：`kernel.IsLegal`、约束集、覆盖数；`BardDotRefreshGate` 只留续期收益算术（`FillerGcdPotency = 235`、`RefreshDeadlineMs = 3_000`），"该不该续"由收益回答。
- 用户侧可改的只有设置项：`burst` / `dot` / `opener` / `iron_jaws_safety`（见 `BardAiSettings`），它们是意图与尾部风险，不进策略数据。

# 安全参数不进策略数据

| 参数 | 现值 | 范围 | 为什么不可调 |
|---|---|---:|---|
| `iron_jaws_safety`（`IronJawsSafetyMs`） | 2 000 ms | 用户 0–5 秒，步长 0.5 | 用少量确定性收益换尾部保护：DoT 快断档 / 爆发窗最后一刻快照将掉时，机器 / 网络 / 诗心加速的意外会让「按算术还来得及」变成真机断档；按 Selection 调它会把默认值推向 0 |

- 定义：`BardSafetyPolicy.DefaultIronJawsSafetyMs`、`BardAiSettings` 的 `iron_jaws_safety` 控件（0–5 秒、步长 0.5）；秒数 → 毫秒的夹取在 `BardSafetyPolicy.ClampSafetyMs`。
- 生效方式：**改判**。`BardResolver.ForcedRefresh` 命中时直接把选择换成判据指定的动作并计 `IronJawsOverrides`；候选域里没有它时（禁 DoT / DoT 黑名单）这条自然失效。窗头扣留会让路：安全层这一拍判出强制续期时，扣留对那一件不生效（判据仍只在 `BardSafetyPolicy`，`BardPruneRules` 放行、`BardConstraintSource.LastPruneExemptions` 计数），所以不会出现「安全层要它、它却被扣在域外」。
- 验收：不看 aggregate；看 `death-recovery` 全格、`dotUptime` 下限与断档计数。
- 口径：调大 = 更保守，代价是少量期望伤害。

# 门禁

| 门 | 判据 | 出处 |
|---|---|---|
| 显著性 / 效应量 | 同副本重跑逐位相同，噪声恒为 0；单副本对 20 副本中位的绝对偏差中位 0.54 % / 1.70 % / 1.27 %，20 副本中位的 90 % bootstrap 半宽 0.38 % / 1.34 % / 0.91 %（reference / -101 / -102）。0.3 % 低于这个半宽，只当效应量下限：单集 / 单副本不足 0.3 % 只作诊断，不单独下结论 | 本轮 `eval scenario --copies=20` 标定（**100ms 尺子 G1**；事件驱动尺子 G2 下未重标，这几个半宽只在 G1 内部有效），见 `artifacts/analysis/trace-noise.md` |
| 单副本 R | 配对判决 `eval scenario --paired` 的中位 Δ 与符号同向；非配对的单次中位只作诊断，判决看三集合计的配对 Δ 与逐集劣化 | `eval scenario --paired` 现取 |
| 端到端 | `--ai-run` 六阶段（本轮允许退化） | `test/AEAssist4.Simulator/AiRunCheck.cs` |
| 结构 | `dotUptime ≥ 95 %`、`ControlViolations = 0` | `tools/AEAssist4.BardAI.Trainer/Kpi/Gate/BardKpiGate.cs` |
| 安全层 | `death-recovery` 全格通过；DoT 断档事件 = 0；不看 aggregate | [recovery.md](recovery.md) |
| 分配 | `scenario decisions` 档不超基线与绝对上限（当前 324.81 B/frame、cap 500、no-plan 0.00 %） | `test/AEAssist4.CombatRoutine.Benchmarks` |
| 负结果复核 | 策略取值类必须配对三集 + 符号检验；实现链已删除的条目不可复核，不进清单 | [negative-results.md](negative-results.md) |

# 判定口径

判定只看三集合计、合计符号检验与逐集符号方向，单副本 / 单集读数只作诊断。**判决必须配对**：同一批 parse 上分别跑基线与候选，取逐副本的 `Δ_i = R_cand(i) − R_base(i)`，判决看这些 Δ 的符号一致性与中位；两次独立跑的 level 中位相减不作判决依据。

- **接受**：三集合计为正，且合计符号检验支持（三集各 20 副本的 `Δ` 合并计数，`k` 为负、双侧精确 `p`）；没有任何一集在符号检验上成立地为负；机制能一句话说清（说清才收，说不清先查机制）。几个 bp 的真收益也收。
- **拒绝**：三集合计为负，或某集符号检验成立地为负且无解释。
- **停止迭代**：不是「收益过不了某条线」，而是「允许面内已无机制可讲」。
- **没有固定的 0.3 % 接受 / 拒绝线**。0.3 % 已作废为判决线：它低于 20 副本中位半宽（实测 0.38 % / 1.34 % / 0.91 %，G1），拿它去守「某集劣化」会把真收益和噪声一起挡掉。它只剩一个用途——单集 / 单副本读数不足 0.3 % 时不单独下结论（`DeviationRules.NoiseLinePercent` 的注释就是这么写的）；判决本身用逐副本配对 `Δ` 与符号检验，不用两次 level 中位相减，也不用任何固定百分比闸门。

## 哪些判决必须配对

以 `R` 为判据的判决必须配对：策略取值、排班项、三个容差、候选域的任何增删改，以及重开或撤销一条负结果。理由是单次口径的离散比门槛大一个量级——单副本对 20 副本中位的绝对偏差中位 0.54 % / 1.70 % / 1.27 %（reference / -101 / -102），拿两次 level 中位相减去判几个 bp 的效应，等于在噪声里选方向。

三条硬要求：同一批 parse 上两侧各跑一次（`--paired`）；判决看逐副本 `Δ` 的中位与符号检验，20 副本起（`k` 为负的条数、双侧精确 `p`）；接受条件是三集合计为正且合计符号检验支持、无任一集成立地为负，拒绝是合计为负或某集成立地为负且无解释。固定百分比线（0.3 %）不参与接受 / 拒绝，理由见上一节与「0.3 % 实测怎么读」。

世界与分母类判决不用配对，但仍是判决：`cast-recall` / `cast-precision` / `critical-mapping`、DoT 窗口的目标落点、队友 buff 的起始分布、四口径的分母。它们的尺子是保真报告与 KPI 桶，配对 `R` 测不到这一层；要求同语料、同轴、可逐字节复现。这类判决不许拿 `R` 的比值差顶替自己的尺子，也不许因为「没有配对」就当成没判过。

## 哪些结论升级不了

实现链整体删除的方向重跑不出来，因此不能升级成配对证据，也不能引用旧读数当已复核：权重与参数搜索、终端价值与学习版估值、视界与全周期规划、两层位策略与教师改造、离线最优与前缀重放、执行回路与方案提交、计数与确定时钟、DoT 宽限的因果落地、内核档位威力、前沿堆池化、包 ALC 回收的模型产物链、倒计时与落地延迟、宿主事实与织入容量。

这些条目已经不在 [negative-results.md](negative-results.md) 里，记录留在 git 历史。删除它的理由是「不可证伪、不可复核」，不是「已被推翻」——引用旧判决的人要自己分清这两件事：一条当年用单次比值差否掉的实现，既没有被配对口径证实过，也没有被证伪过。要重开，先把它重新实现，再按上面的配对流程判。

介于两者之间的只有一种：判据删了、消费者还在（例如带资格门的候选域）。这类条目的可复核性是「恢复少量代码即可重测」：恢复的判据只能进评估侧开关，不许进生产；判完仍然成立就保留，被判反就直接改生产并留配对读数。

## 配对判决怎么读

配对把副本之间的方差消掉：同一个 parse 上的两侧共用时长、轴、proc 脚本与排班，Δ 里只剩「被判定的那一项」。所以判决读的是 Δ，不是 level。

```powershell
# 导出一侧的装配快照（排班 + 两个容差 + 候选扣留），不跑重放
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --snapshot-out=artifacts/reports/scenario/base.json

# 配对：同 seed / 同 parse / 同 profile / 同排班，只换被判定的那一项
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research `
  --paired=artifacts/reports/scenario/base.json,artifacts/reports/scenario/cand.json `
  --window=170000 --paired-out=artifacts/reports/scenario/paired.json
```

- `--paired=<基线>,<候选>` 两侧都是装配快照；`--baseline=<快照或 scenario-v1 报告>` 用「当前默认装配」当候选。两侧指纹相同直接退出 2——那说明被判定的那一项其实没换；`--paired-allow-same` 只用于自比验证确定性。
- 每集输出逐 parse 的 Δ（比值与威力各一份；给了 `--window` 再加窗口口径两份），以及 `median / mean / min / max`、符号检验 `k/n` 与双侧精确 p。
- 同一装配自比必须得到精确 0 差、`k = 0/n`（零差记作零，不算正也不算负）。拿不到这个，先查确定性（同副本身份）再读效应。
- 非配对的单次读数只作诊断：它的 20 副本中位 90 % 半宽就是 0.38 % / 1.34 % / 0.91 %，几个 bp 的效应落在里面分不出来。

## 0.3 % 实测怎么读

同参数两次 `eval scenario` 逐位相同（SHA-256 一致），所以「同条件重复运行的测量噪声」精确为 0；不确定性全部来自副本之间（不同 parse、不同 proc seed）。本轮三集各 20 副本的逐副本 `R`：标准差 0.92 % / 3.74 % / 2.28 %，单副本对 20 副本中位的绝对偏差中位 0.54 % / 1.70 % / 1.27 %、p90 1.53 % / 6.42 % / 3.29 %；20 副本中位的 90 % bootstrap 半宽 0.38 % / 1.34 % / 0.91 %，95 % 半宽 0.41 % / 1.66 % / 1.05 %。0.3 % 比三集的 20 副本中位半宽都小（约为最紧一集的 0.8 倍、最松一集的 0.22 倍），因此它不是「20 副本中位半宽」的近似，而是低于测量分辨率的效应量下限。

三集同时同向能把「单集单副本」的符号误判从 50 % 压到 25 %（同向，含正负）或 12.5 %（预先声明为正）；本批三集的符号一致率 0.30–0.50，没有正相关证据，按独立估计。但这是**符号检验**：三集合计的 95 % 半宽约 2.0 %，几个 bp 的合计仍在噪声内；三集合计为正本身只把误判压到约 1/2，逐副本配对 `Δ` 把副本间方差消掉后剩下的靠机制解释，不靠数字。**0.3 % 不作为任何判决线**——它只在 `DeviationRules.NoiseLinePercent` 里当「单集 / 单副本读数不足此值不单独下结论」的效应量下限。

`eval` 默认不是门：分数与违规只打印，进程恒返回 0。给了 `--fail-below=<score>` 才在报完分数之后判门（分数严格小于门限时退出码 1）。真正的硬门是 `--ai-run`（失败抛异常）、`death-recovery`（失败格退出码 1）与基准工程（超阈值非零退出）。

# 机器成本

单副本 `eval scenario` 约 3.3 秒跑完 466 秒战斗（≈140× 实时），260 次决策 ≈12.5 ms/决策。
