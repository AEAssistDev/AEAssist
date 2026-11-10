> 回答什么问题 / 读者 / 不回答什么：回答「程序收口时还有哪些缺口、每条缺口的证据在哪、关掉它需要做什么」；读者是下一轮接手的人。不回答「为什么某条方向被否决」（见 [negative-results.md](negative-results.md)）、不回答当前读数（见 [readings.md](readings.md)）。

# 未关闭的缺口（2026-10-26 审计）

下表逐条核对各阶段的「退出条件」与实际产物，只列**没有关掉**的东西；已交付的读数见 [readings.md](readings.md)。

## 阻断级

1. **版更流水线不可重放（E1 没跑通）**
   - 现象：演练脚本缺第 10 步 `gate`；`data facts` 只做 DoT 时钟复核、不做事实推导；演练自己的 S6 记录 `eval utility` 退出码 2。
   - 已关掉的一半（2026-11-04）：`data ingest` / `data reference` 不再是桩。`ingest` 把**已下载的** v2 缓存归一成 `<corpus>/<set>/reference-sequences.jsonl`（零网络零凭据，分类只查 `artifacts/codegen/facts.json`，诗人身份按参考集那一行走，可 `--actor=` 覆盖）；`reference` 把序列冻结成 `manifest.json`（`version 2`，记 `factsHash` 与可复算的 `actionTableHash`）。实测在 `artifacts/fflogs` 上重归一 20 份：动作条数、`bardActorId`、`bossActorId` 与旧文件**逐份一致**，六项计数（6006 / 3234 / 2709 / 35 / 28 / 5943）逐项吻合。
   - 为什么仍是阻断级：缺下载正文以外的**编排**——`gate` 汇总器仍未实现，所以「改版本 → 重推数据 → 重跑门槛」还不能一条命令走完；`ingest` 只管"已下载的缓存"，下载器仍是 Trainer 的 `fflogs-v2-fetch`。
   - 关掉需要：实现 `gate` 汇总器，然后用修好的脚本（`549cb24`）重跑一次 7.5→7.6 并把新报告写回 `artifacts/reports/version-drill/`。

## 重要

2. **事实层不是"由数据推导"**：`facts.json` 今天的生产者是 `facts-export`，输入是**手写**的 `SimulatedActionSpecs.BardDefaults`（演练 S1 的证据）。关掉需要把推导与证据等级落地，并与 `factsHash` 对账。
3. **B4 的定稿提前量不达 200 ms**：`artifacts/reports/lead-time/selection.json` 的 `finalLeadStats.p99 = 100 ms`，而门判的是"首次稳定可用"的 `p99 = 2400 ms`。两个量不是一回事；门该判哪个没写死。关掉需要先定口径，再把 `--ai-run` 接上 `LeadTimeAnalyzer`。
4. **代理指标与真实威力脱钩**：23 条代理 KPI 曾把「切歌前打 PP」这类真实威力提升判成 `REGRESSION`（m2s +495 威力、门 `pass=53 regression=2`）。现已全部 `judge = none`（只做归因诊断），训练目标改为每 120 秒原始总威力（[objective-v2.md](../contracts/objective-v2.md)），门只剩 `control-violations` / `dot-uptime` 两条安全硬项。剩余缺口：北极星只有 FFLogs top-20 均值这条绝对线（[objective-v2.md](../contracts/objective-v2.md) §6），还没有把「逐动作威力期望 / 每 120 秒威力」做成可搜索的细粒度判据。Icy Veins 的通用逻辑里 `pp-stacks-at-cast` 已有账（`resource-waste` 的 `pitchPerfectLowRepertoire` 按 0/1/2/3 层分桶，并接回 L1 的 `BardPitchPerfectGate`），`song-tick-loss` 与 `pp-expire` 还没有落成 KPI。
5. **起手落点在两个尺子上都判"越晚越差"，因为队伍模型没有相位耦合**：`--target-burst-gcd` 是 2..16 的连续维度、`--party-shift-ms` 能把队伍两段窗口一起平移，但 7 个相位 × 4 个落点的实测里 `t=0`（不压）在两个尺子上都最好——自己的每 120 秒威力 23153 对 23006（`t=4` −0.6%），含团队收益的 `ExpectedDamage + PartyBuffDamage` 31176 对 30885（−0.9%）。团队那一侧只回补 +1.7% 的 `PartyBuffDamage`，因为队友爆发窗 25 秒而我们三条增伤覆盖 20 秒，"晚一点开"换不到"多盖一段"。要让"不同队伍 → 不同起手"这件事在读数上成立，得先把队伍侧建模成**有自己起手相位的爆发序列**（现在只有 `SimulatedPartySpec` 的固定周期窗），再重做这一维的标定；在那之前它只能当玩家按队伍手动选的配置项。
6. **CI 门禁没在真实 runner 上跑过**：`.github/workflows/gate.yml` 自己写着这一条。所有"过了门"的结论目前都是本机手工读数。
7. **`deployable=true` 比读起来窄**：damage 不判门（canonicalSpread 50.4%）、量谱/诗心没有真机探针、m2s 有 51.2% 的 DoT 窗口被排除在门外（双目标）。它的含义是"没有未决机制问题 + 保真度有可执行下限"，不是"世界复现日志"。
8. **D4 两次全轮读数不同（原因未定，但不是"流水线不确定"）**：−6.912 % / −5.021 %（[readings.md](readings.md) D4）。2026-10-26 的复核在四种配置上（含 MC 500、FVI 10 轮、workers 1/20）各跑 2–3 次，`utilityHash` 全部逐位相同；满轮（27 min/次）没有再跑两次，所以两个历史数仍按一次运行引用。采样参数现在写进 `fit.json` 的 `dataset` 块——两份 fit 那一块不同就不可比。
9. **X4 的死维度（已关闭）**：十维基因组整条删除——`BardTuning`、`BardValuation`、`BardObservation` 的估值表、`GenomeLoader` 的权重读法、`train` 与 `PolicyBundle` 权重组都不在代码中，生产侧没有可调参数集。
10. **X3 未做**：`BardDamageModel` 仍是逐动作 `switch`。前置是"动作类型组合 + Facts 替换"这个替代物，替代物未建，因此推迟。

11. **Boss 不可选中期间的空档**：m2s 两个焦点目标的可选中区间并起来有四段空档（106.9–118.2、162.7–178.3、339.9–392.9、438.2–449.5，合计约 91 秒）。**用户 2026-11-09 口径：这段本来就不该交任何技能**（除非另一个 Boss 可选中，而那种情况就已经是正常战斗），所以这里不再追求"空档里也把歌 / 碎心 / 侧风打出去"——第 30 轮的"没有敌对目标也打开 oGCD 车道"（`1669b463` 的一半）已按这条口径撤回。由此产生的 `idle-aligned` / `idle-free` 差值只在与参考侧**同一段空档对齐**时才有意义；剩余差距（`idle-aligned[armys-paeon]` 1.00 vs 0.92）来自"切点落进空档后被推迟"，那是歌轴切点与时间轴空档的相位问题，不是车道问题。

## 记录在案（不是缺口）

- **等价基线的 `diff-*` 目录是空的**：`tools/bard-baseline.ps1` 只在**不一致时**才写 `<case>.diff.txt` 并以 1 退出；空目录 = 0 项不一致。所以 `artifacts/baselines/diff-x0-after-vs-x0-before/` 这类空目录是"通过"的证据，不是缺证据。
- **D5 / D7 / D8 不做**：以 D4 的 `V` 过门为前提，两轮都没过（[negative-results.md](negative-results.md) §16）。不是遗漏。
- **C3 的训练侧相位撤销**：2026-10-26 起队友 buff 只有世界那一份固定窗（§18），`data buffs` 保留为只读证据。不是缺口。
- **`--ai-run` 六阶段未在真机验证**：本机无窗口/OpenGL。属"没有设备"，不是"没实现"。
- **契约字段没有自动门**：`docs/contracts/brd-*.md` 的字段靠人对照，没有测试断言"代码产出的 JSON ⊇ 契约字段"。新字段/改名仍会静默对不上——列为待办，不是当前缺陷。


