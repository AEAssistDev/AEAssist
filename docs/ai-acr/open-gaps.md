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
4. **A7 → D8 闭环断开**：13 条 KPI 回归（2026-11-09 读数：lindwurm 5 / m1s 5 / m2s 3；结构是 8 条 `idle-aligned` 三首歌、2 条 `dot-snapshot-net`、3 条 `burst-window-actions`）没有清理路径；D8 原本需要被 `--prices` / `--utility` 接受的候选，而两层都没过门，且 `--prices` / `--utility` 开关不复存在，所以 D8 现在连"候选来源"都没有；`--fail-on-regression` 从不进 CI。关掉需要给这 17 条逐条建档并按 A7 判据关闭，或明确降级为"只读诊断"。
5. **CI 门禁没在真实 runner 上跑过**：`.github/workflows/gate.yml` 自己写着这一条。所有"过了门"的结论目前都是本机手工读数。
6. **`deployable=true` 比读起来窄**：damage 不判门（canonicalSpread 50.4%）、量谱/诗心没有真机探针、m2s 有 51.2% 的 DoT 窗口被排除在门外（双目标）。它的含义是"没有未决机制问题 + 保真度有可执行下限"，不是"世界复现日志"。
7. **D4 两次全轮读数不同（原因未定，但不是"流水线不确定"）**：−6.912 % / −5.021 %（[readings.md](readings.md) D4）。2026-10-26 的复核在四种配置上（含 MC 500、FVI 10 轮、workers 1/20）各跑 2–3 次，`utilityHash` 全部逐位相同；满轮（27 min/次）没有再跑两次，所以两个历史数仍按一次运行引用。采样参数现在写进 `fit.json` 的 `dataset` 块——两份 fit 那一块不同就不可比。
8. **X4 的死维度**：`BardValuation.DotRefreshWindowMs` 是 10 维基因组之一，但包内没有决策读数消费它（`refs` = 0）。训练空间里 10 % 是死的；接线或删除都需要动基因组长度，属 X4。
9. **X3 未做**：`BardDamageModel` 仍是逐动作 `switch`。前置是"动作类型组合 + Facts 替换"这个替代物，替代物未建，因此推迟。

10. **没有目标时连自施 oGCD 都出不来**：m2s 两个焦点目标的可选中区间并起来有四段空档（106.9–118.2、162.7–178.3、339.9–392.9、438.2–449.5，合计约 91 秒）。这段里歌、碎心、侧风全部停摆，表现为 `idle-aligned[armys-paeon]` 2.05（参考 0.92）、`idle-free[sidewinder]` 0.998（参考 0.53）。三堵墙各自独立：`src/AEAssist.ACR.BardAI/Runtime/BardTwoLayerResolver.cs:281` 的 `TargetSelection.Collect == 0` 直接返回、`src/AEAssist4/Modules/CombatRoutine/Scheduling/ResolverLaneRunner.cs:46` 在 GCD 就绪（`weavesThatFit == 0`）时不排 oGCD 车道、`BardTwoLayerResolver.cs:343` 又因 `RemainingWeaveCapacity <= 0` 拒绝。关掉需要一条「自施 oGCD 的独立提交车道」（判据现成：`BardActionDef.Target == ActionTargetCompatibility.Self`，但宿主调度器看不见这张表），并对歌 / 三条增伤 / 纷乱箭放行；不能只改中间那一层——第 14 轮（`standaloneOgcd`）与第 19 轮（`HasAttackableTarget`）分别只动过一层，两次读数都是「逐位不变」。

## 记录在案（不是缺口）

- **等价基线的 `diff-*` 目录是空的**：`tools/bard-baseline.ps1` 只在**不一致时**才写 `<case>.diff.txt` 并以 1 退出；空目录 = 0 项不一致。所以 `artifacts/baselines/diff-x0-after-vs-x0-before/` 这类空目录是"通过"的证据，不是缺证据。
- **D5 / D7 / D8 不做**：以 D4 的 `V` 过门为前提，两轮都没过（[negative-results.md](negative-results.md) §16）。不是遗漏。
- **C3 的训练侧相位撤销**：2026-10-26 起队友 buff 只有世界那一份固定窗（§18），`data buffs` 保留为只读证据。不是缺口。
- **`--ai-run` 六阶段未在真机验证**：本机无窗口/OpenGL。属"没有设备"，不是"没实现"。
- **契约字段没有自动门**：`docs/contracts/brd-*.md` 的字段靠人对照，没有测试断言"代码产出的 JSON ⊇ 契约字段"。新字段/改名仍会静默对不上——列为待办，不是当前缺陷。


