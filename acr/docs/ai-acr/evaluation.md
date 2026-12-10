# 评测原则、KPI 体系与门禁口径

判据优先级：**五条原则 > xivanalysis 诗人裁定 > 本仓实现**。外部裁定版本锚点为 xivanalysis `dawntrail` 分支提交 `f532855e635bdfb4211cec8128d582dadfdc6a75`（本地校验副本 `artifacts/ref/xivanalysis`，gitignored）；客户端大版本升级时须与 [ffxiv-mechanics-crosscheck.md](../ffxiv-mechanics-crosscheck.md) 同步重核。

指标细节、公式、JSON schema 与阈值消费规则的唯一定义见 [brd-kpi-v1.md](../contracts/brd-kpi-v1.md)、[brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md) 与 [objective-v4.md](../contracts/objective-v4.md)。

## 五条原则与指标族

| # | 原则 | 指标族 | xivanalysis 裁定模块 |
|---|---|---|---|
| 1 | 高威力技能对齐队友与自身爆发窗 | `burst-overlap-gcds`、`burst-window-actions`、`party-align-share`、`own-buff-align-share`、`muse-gcds` | `BuffWindows/BurstWindow.tsx`、`MuseBuffWindow.tsx`、`ArmysMuse.tsx` |
| 2 | 降低独立复唱技能空转 | `idle-free`、`idle-aligned`、`empyreal-drift`、`first-use-offset` | `OGCDDowntime.ts`、`DriftingEa.tsx` |
| 3 | DoT 快照机制与覆盖收益 | `dot-uptime`、`dot-clip-per-min`、`dot-snapshot-net` | `DoTs.tsx` |
| 4 | 机制细节落地 | `refulgent-proc-waste`、`aoe-choice`、`resource-waste`、`wasted-burst-ms` | `RefulgentProcs.tsx`、`MultiHitSkills.ts`、`BurstWindow.tsx` |
| 5 | 外部控制服从 | `control-violations`、`control-blocked-gcds` | `acr/src/AEAssist.ACR.BardAI/Runtime/BardControl.cs` |

## 核心指标口径与测量状态

| 指标 | 定义与口径 | 线上侧 | 参考侧 | 门禁 / 备注 |
|---|---|---|---|---|
| `burst-overlap-gcds` | 猛者 + 战斗之声 + 光明神三 buff 同时在场区间内的 GCD 数（期望 7；军神变体期望 8） | 已测 | 掩码 | 诊断（`judge = none`） |
| `burst-window-actions` | 交叠窗内逐动作期望（纷乱/伶牙/绝峰/爆裂/返场/共鸣/侧风各 1、九天 ≥ 1、碎心/箭雨合计 3；含开场与收尾豁免，伶牙随窗内敌人数 +1） | 已测 | 已测 | 诊断（`judge = none`）；军神 8 GCD 变体未测 |
| `party-align-share` | 高威力 GCD（≥ 600：爆裂箭、共鸣箭、返场余音）在队友支援窗内的**威力加权**占比 | 已测 | 掩码 | 诊断；与自身交叠窗分计 |
| `own-buff-align-share` | 同上，在自身 20s 增伤窗内的威力加权占比 | 已测 | 已测 | 诊断 |
| `idle-free` / `idle-aligned` | `Σ(满层帧 activeDt ÷ 有效复唱) ÷ 有效分钟`；跳过被外部控制屏蔽的动作 | 已测 | 已测（近似） | 诊断；自由技为九天/侧风/碎心箭系，对齐技为猛者/战歌/纷乱/三歌；碎心系因诗心减复唱不跨侧直比 |
| `empyreal-drift` / `first-use-offset` | 九天相对 `上次 + 15s` 超出（> 2s 计，停手 ≥ 15s 后宽容 4s）；首发上限（九天 4s / 战歌光明 7.5s / 猛者 2.5s / 纷乱侧风 12s） | 已测 | 已测 | 诊断线（`judge = none`） |
| `abc-uptime` | 逐帧积分 `Σ activeDt / 有效 GCD 复唱`（不整段排除军神/Muse，不钳位至 100%） | 已测 | 掩码 | 诊断；读数 > 1 为口径或执行信号 |
| `dot-uptime` | 双 DoT 覆盖率（按理论满跳折算；参考侧扣全 boss 不可选中并集） | 已测 | 已测 | **硬门**：`>= 0.95`（`DotBlocked` 场豁免） |
| `dot-clip-per-min` / `dot-snapshot-net` | 提前刷新裁剪均值（秒/分，10/15/20 分档仅作异常探测）；刷新净收益按有效分钟归一 | 已测 | 已测 | 诊断；常规 120s 裁剪 ~15s 不判缺陷 |
| `refulgent-proc-waste` | 鹰眼被覆盖或过期未用次数 | 已测 | 掩码 | 诊断 |
| `aoe-choice` / `resource-waste` | 目标 ≥ 2 时 AoE 选择违规数；绝峰 < 80 SV、PP < 2 诗心、纷乱 proc 未消费次数 | 已测 | 掩码 | 诊断（注：原则门中直接参与候选比较） |
| `wasted-burst-ms` | 爆发开关 buff 落入免疫窗的毫秒数 | 已测 | 掩码 | 诊断 |
| `control-violations` | 违反关爆发 / 关 DoT / 禁用名单的提交次数 | 已测 | 掩码 | **硬门**：必须为 `0` |
| `action-potency` | trace 逐动作基础威力累计（不含 DoT 跳伤、增伤、暴直、AoE 溅射） | 已测 | 已测 | 审计行（`judge = none`） |
| `muse-gcds` / `control-blocked-gcds` | Army's Muse 窗 GCD 数（期望 5）；被控期间本可出手次数 | 未测 | 未测 | 缺状态 1932 / 缺反事实通道 |

关键口径约定：
- **有效复唱来自世界**：带充能或受诗心减复唱的技能，空转分母取世界实时充能与 `recastMs`，不可按静态表反算。
- **有效时间扣停手**：两侧均扣不可选中与锁行动时段，避免机制停手污染空转与目标分母。
- **PP 攒层无外部裁定**：xivanalysis 仅追踪诗心量谱，不检爆发窗 PP；本仓以 `PitchPerfectHoldRule` 作为默认职业机制。

## 相对门槛与 KPI 门（`Kpi/Gate/BardKpiGate.cs`）

- **参考集生成**：`eval kpi-reference` 从 `artifacts/fflogs/reference*` 计算同副本 top-20 均值；`eval kpi-thresholds` 输出 `brd-thresholds-v1`（工作副本 `artifacts/reports/kpi/thresholds-<ver>.json`，版本基线 `acr/config/thresholds-7.5.json`）。样本 `< 10` 标 `insufficient-samples`，缺测/掩码独立编码，不补 0。
- **KPI 门执行**：`eval kpi --allow-research --suite=reference --thresholds=acr/config/thresholds-7.5.json` 默认只读（恒退出 0），仅加 `--fail-on-regression` 时遇回归退出 1。
  - `reference` 族对应 `lindwurm` / `m1s` / `m2s`；合成场景（`free` / `burst-locked` / `dot-locked` / `banned`）标 `no-reference`。
  - 现行 `thresholds-7.5.json` 中 24 条代理 KPI 均设 `judge = none`（全走 `skip`，保留 `r` 与 95% CI 作诊断）。
  - 判红仅由两条与 `judge` 无关的安全硬项触发：`control-violations > 0` 与 `dot-uptime < 0.95`（`DotBlocked` 时跳过）。
  - 偏差台账（`acr/config/kpi-deviation-ledger.json`）仅审计 `judge != none` 行。
- **FFLogs 威力对照**：`acr/config/fflogs-top20.json` 记录三副本各 20 份 parse 经模拟世界重放的原始威力均值与每 120s 威力，用于与 ACT/FFLogs 同口径直比。

## 事件驱动推演与 `stepMs` 语义

离线重放由 `acr/tools/AEAssist4.CombatRoutine.Training/Host/WorldFramePump.cs` 的 `RunEventDriven` 驱动：世界在每个事件停点（事件批、入队出手、倒计时归零）结算后求值一次，`stepMs`（默认 `100ms`）作为宿主的决策栅格上界。

- **事件锚定读数为零延迟**：GCD 就绪、`InputQueueOpen`、DoT 跳伤、buff 到期与计划边界均为停点，`first-use-offset` 与 `own-buff-align-share` 不受栅格采样粒度污染。
- **连续量读数为单侧软阈值**：GCD 剩余、量谱与 DoT 剩余最坏偏晚一格（`<= stepMs`），且只偏晚不提前。
- **跨口径不可混比**：`eval scenario`（默认每集 20 副本）与 `eval kpi`（全集）对应不同副本数与指标口径，报告中须同时标注数据集、副本数与步长。

## 目标函数无塑形原则

训练与优化的唯一标量目标为 `ObjectiveValue`（`EpisodeResult.ObjectiveValue`，契约见 [objective-v4.md](../contracts/objective-v4.md)）：

```text
ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120_000
RatedPotency   = Σ (potency × multiplier × e)
```

五原则指标仅作门禁与诊断归因，不作为惩罚或奖励塑形项写入 `ObjectiveValue`，避免优化器刷代理指标而损害真实输出循环。
