## Context

`ExecutionWindow` 由 `CombatScheduler.CalculateWindow`（`CombatScheduler.cs:321-345`）每帧计算，输入是 `CombatRoutineService.RunFrame` 从 MemApi 采样的 `ExecutionHostState`，输出直接进入包侧回调，作者经 `PreferWeave()`（`WeaveExt.cs`）把资格布尔反推回 `WindowPreference`。当前模型与真实战斗节奏的四点偏离（配置容量、缺失的 0.6s 每插预算、序数而非时间的窗口语义、假 GcdCycle）与一个致命缺陷（ConfirmedWeaveCount 无周期锚定导致 oGCD 车道 epoch 内永久关闭）见 proposal。wotou 需求调研 §7/§8 早已明确要求"第一/第二 weave window + GCD 后半窗口"两种语义和"只读 WeaveBudget 物理推导"，当前实现两者都只做了一半。

关键消费面确认（影响破坏范围）：被删除的 `FirstWeaveEligible`/`SecondWeaveEligible` 在 src 中仅 `WeaveExt.PreferWeave`、`CombatScheduler.WindowAllows`、`BardPlans` 映射三处引用；`WindowPreference.FirstWeave/SecondWeave` 另有 `IntentBuild` 的等值比较与测试手工构造。

## Goals / Non-Goals

**Goals:**
- 插槽容量、迟边界、爆发窗全部从 GCD 时间线推导，配置降级为策略上限
- GcdCycle 锚定真实 GCD 边界；确认计数按周期统计（修复 oGCD 车道关闭缺陷）
- 爆发类 buff 的"后半窗口"成为一等语义（`LateWeave`），2.5s GCD 在剩 ~1s 时放行
- 消除 GCD 排队段（≤500ms）与 oGCD 车道的双开重叠带

**Non-Goals:**
- 不改单帧单提交 gate、attempt 状态机、事件关联、预留（reservation）语义、最终验证、plan 模型、priority request 流程
- 不做每动作实测动画锁建模（统一 `WeaveLockBudgetMs` 预算；MemApi 无静态每动作锁数据）
- 不新增用户配置项：`WeaveLockBudgetMs`/`GcdAnimLockEstimateMs` 作为宿主策略常数放 `ExecutionHostState` 默认值（与现有 `LatencyMs`/`SafetyMarginMs` 同模式）
- `WaitUntilNextGcd` 语义不变（数据源从假周期换成真周期）；`PolicyThirdWeave` 语义不变
- 不改 `docs/combat-routine-capacity-and-overflow.md` 的容量 profile（本 change 只涉及执行窗口语义，不涉声明容量）

## Decisions

### Decision 1: GCD 周期用投影结束点回绕检测（`GcdCycleTracker`）

现状 `CombatRoutineService.cs:128` 用 `SampledAtMs / GcdDurationMs`。改为独立小类型（纯状态机，便于单测）：

```csharp
// GCD 周期跟踪：以 GCD 剩余时间投影的结束点回绕推进周期。
public sealed class GcdCycleTracker
{
    private long _lastProjectedEndMs;
    private bool _initialized;
    public long Cycle { get; private set; }
    public long Advance(long nowMs, float gcdRemainingMs, float gcdDurationMs);
}
```

- `projectedEnd = now + remaining`（`remaining <= 0` 或 `duration <= 0` 时 `projectedEnd = now`）
- `projectedEnd > _lastProjectedEndMs + WrapThresholdMs(250)` → `Cycle++`；首次观察只初始化不递增
- 正常推进（结束点前移 ≈ duration）换周期；排队裁剪（前移 < 250ms）与 ±latency 抖动不换周期；战斗外 GCD 归零后再起自然 +1

**备选拒绝**：(a) 墙钟除法（现状）——周期边界与真实 GCD 起点无关，时长变化时漂移；(b) 以 GCD attempt 确认为锚——战斗首个 GCD 无锚、确认有延迟、且看不到非插件发起的 GCD。

### Decision 2: 确认计数按周期统计；`ActionAttempt` 增加 `GcdCycle`

`Submit` 打周期戳（`attempt.GcdCycle = state.GcdCycle`）；`CalculateWindow` 只统计 `attempt.GcdCycle == state.GcdCycle ∧ Confirmed ∧ lane != Gcd`。修复"Confirmed 是终态、`_attempts` 仅容量淘汰 → 计数单调增长 → `remaining = 0` → `CanSubmitOgcd` 本 epoch 内永久关闭"的缺陷。

**备选拒绝**：用 `DeadlineMs − 3000` 反推提交时刻与周期起点比较——隐式、依赖魔法常数，attempt 上显式携带周期身份更直接，且对诊断有用。

### Decision 3: 每插锁预算 + 时间推导容量

`WeaveLockBudgetMs = 600`（"0.6s 时间窗口可以满足一个 ogcd 填充"）。物理可容纳插数从锁清零点起算（动画锁期间插槽窗口尚未开始）：

```text
WeavesThatFit = max(0, ⌊(GcdRemaining − AnimationLock − Latency − Margin) / WeaveLockBudget⌋)
RemainingWeaveCapacity = max(0, min(WeavesThatFit, policyMax) − Confirmed − Submitted)
policyMax = AllowTripleWeave ? max(MaxWeaves, 3) : min(MaxWeaves, 2)
```

语义：第 k 插（0 起）在剩余 `G − A − k·W` 时开始，必须给"自身锁 W + 延迟 + 余量"留出 GCD 结束前的空间。按 gcd 锁 500 / latency 80 / margin 100 / W 600：1.5s → 1，2.0s → 2，2.5s → 2~3（临界 3.03，由策略上限挡回 2），3.0s → 3——1/2/2~3/3 的分布由常数涌现，与 70/20/10 经验一致；W/margin 为宿主可调常数。

`CanSubmitOgcd = !stopped ∧ !casting ∧ AnimationLock ≤ 0 ∧ 无在飞 oGCD 预留 ∧ RemainingWeaveCapacity > 0`。**删除 `safeWeave`**：容量 ≥ 1 已蕴含"该插的锁 + 延迟 + 余量放得下"，单一公式单点真源。附带效果：oGCD 车道要求剩余 ≥ W + latency + margin ≈ 780ms，GCD 车道 ≤ 500ms 开启，180~500ms 双开重叠带自然消解。

**备选拒绝**：按被提交动作的真实动画锁计算（MemApi 无静态数据，需每动作标定，列为 future）。

### Decision 4: 爆发窗（后半窗口）与 `LateWeave`

`GcdAnimLockEstimateMs = 500` 为 GCD 自身后摇估计（宿主策略常数）：

```text
BurstWindowEligible = GcdRemaining ≤ (GcdDuration − GcdAnimLockEstimate) / 2
```

2.5s GCD → 剩 1.0s 开，与需求公式一致。`WindowPreference` 变为封闭四值：`AnySafe`（最早安全插槽）、`LateWeave`（后半窗口）、`PolicyThirdWeave`、`WaitUntilNextGcd`。

- 删除 `FirstWeave`/`SecondWeave`：单帧单提交 + 预留已保证同窗口内多插的顺序，序数偏好没有可表达行为；`AnySafe` 吸收其语义
- `WindowAllows`：`LateWeave → CanSubmitOgcd ∧ BurstWindowEligible`；未开 = 正常等待——resolver 每帧重判天然支持"到点再打"，不跨帧保留 intent（与窗口关闭即正常等待的既有语义一致）
- `ExecutionWindow.LateWeaveEligible = CanSubmitOgcd ∧ BurstWindowEligible`（替代 First/Second 资格位）

**备选拒绝**：(a) 保留 First/Second 名字改时间语义——名字与语义全变，比删除更混乱；(b) 用"上一插确认时刻"推导后半窗口——有状态且对 0 插窗口无定义。

### Decision 5: `ExecutionWindow` v6 记录形状

事实（宿主采样/策略）：`GcdCycle`、`GcdDurationMs`、`GcdRemainingMs`、`GcdQueueOpenMs`、`AnimationLockRemainingMs`、`EstimatedLatencyMs`、`SafetyMarginMs`、`WeaveLockBudgetMs`。

派生（`CalculateWindow` 单点计算）：`WeavesThatFit`、`ConfirmedWeaveCount`、`SubmittedReservations`、`RemainingWeaveCapacity`、`CanSubmitGcd`、`CanSubmitOgcd`、`BurstWindowEligible`、`LateWeaveEligible`、`PolicyThirdWeaveEligible`、`CanWaitUntilNextGcd`。

删除 `FirstWeaveEligible`、`SecondWeaveEligible`。`GcdCycle` 注释语义改为"宿主经回绕检测递增的真实 GCD 周期"（原文档即写"宿主单调递增"，实现向文档收敛）。

### Decision 6: ABI v7.0 → v7.1

`AbiMinor` +1（沿用 2026-07-14 change 的"次版本 +1"惯例；`IsSupportedBy` 按 `Minor <= host.Minor` 放行，无跨 major 校验负担）。仓库内受信任 DLL 模型下直接断裂重编译，迁移文档记录三处 Contracts 变化与作者侧迁移（`WeaveSlot` 映射、`LateWeave` 使用、`PreferWeave` 收敛）。

## Risks / Trade-offs

- **容量常数临界效应**：W=600 时 2.5s GCD 的 `WeavesThatFit = 3.03` 贴着 3——当前被策略上限（2）挡住不影响行为；未来放开三插前宿主需先校准 W/margin。缓解：常数集中在 `ExecutionHostState`，测试矩阵覆盖 1.5/2.0/2.5/3.0s。
- **`GcdAnimLockEstimateMs` 是估计值**：读条/加速下真实后摇波动，爆发窗相位有 ±几十 ms 偏差。爆发窗语义本就是"窗口中段之后"，偏差可接受；future 可用 GCD 确认时刻的实测锁替代估计。
- **回绕检测的异常抖动**：采样异常导致的 <250ms 前移不换周期，`ConfirmedWeaveCount` 可能短暂错一档；预算公式仍按当前时间兜底，影响限于一两个窗口。
- **v7.1 BREAKING**：成本集中在一次仓库内重编译 + 测试更新；无外部 ACR 迁移负担（受信任内部 DLL 模型）。
- **Demo 语义迁移的主观性**：哪些 opener/burst 步骤属于"爆发 buff"由作者判断；本 change 仅给出映射规则与参考迁移（`RagingStrikes`/`RadiantFinale`/`BattleVoice` 类），不改变 demo 的循环逻辑行为。
