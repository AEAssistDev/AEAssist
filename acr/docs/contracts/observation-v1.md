# 观察契约（observation v1）

`AEAssist.ACR.BardAI` 把一帧翻译成策略要的事实。契约是 `BardObservation` 的公开面：
**只读帧、不保留帧引用**，同一时刻两条 lane 复用一份；字段语义由 `ObservationSchemaVersion` 标识。

## 字段

| 成员 | 类型 | 含义 |
|---|---|---|
| `ObservationSchemaVersion` | `const int = 1` | 观察层字段语义版本；语义变更才加 |
| `State` | `BardState` | 本帧的状态事实（量谱/DoT/buff/proc/威胁/窗口） |
| `View(action)` | `ref readonly BardActionView` | 按动作下标的可用性、期望威力、复唱/充能 |
| `PendingActions` | `int` | 执行历史里仍处于 `Submitted` 的条数（在途）；`Confirmed` 不算 |
| `PendingUnknown` | `bool` | 历史被截断（`ExecutionHistory.CutoffMs > 0`）→ `PendingActions` 只是**下界** |
| `FreshnessMs` | `long` | 距上一帧的采样间隔；`0` = 第一帧或同刻重复求值 |
| `State.PartyBuffActive` | `bool` | 队友给玩家的 +15% 支援窗口此刻是否开着（objective v2） |
| `State.NextPartyBuffMs` | `long` | **还有多久进窗口**（毫秒）；窗口内为 `0`——不是"窗口还剩多久" |

## 不变式

1. **同刻 no-op**：`Refresh` 遇到相同 `Header.SampledAtMs` 直接返回，不重建 `State`、不改 `FreshnessMs`。
2. **时间只来自帧**：包看不到墙钟。`FreshnessMs` 是"上一帧到这一帧"的差，不是帧的年龄；
   帧停摆时它在下一次刷新变大。
3. **`PendingActions` 只数 `Submitted`**：`Confirmed` 已落地，`Rejected`/`TimedOut`/`Cancelled`
   都不是"还没发生"。历史被截断时用 `PendingUnknown` 标出来，**不许**把下界当全量。
4. **`Reset` 清空投影**：`PendingActions=0`、`PendingUnknown=false`、`FreshnessMs=0`；
   与 `ElapsedMs` 的重锚同一条路径（换场/OnEnter）。
5. **不改 `CombatFrame` ABI**：所有观察事实都由帧上已有的 `ExecutionHistory` / `Header` 投影。
6. **支援窗口相位由 `ElapsedMs` 重算**：包看不到世界（`SimulatedPartySpec` 在训练/模拟工程里），
   周期/起止是 `BardObservation` 里重复的一份常量；`BardPartyBuffFeatureTests` 钉住它与
   `SimulatedPartySpec.Default` 逐位相同。语义是"还有多久**进**窗口"，窗口内 `NextPartyBuffMs = 0`。

## 刻意不做的两件事

- **`ProfileHash` 不在观察层**：包只引用 Contracts，看不到 `SimulatedActionSpecs`；
  把哈希硬编码进包会在技能表变化时静默过期。机制 profile 的哈希由轨迹携带
  （`docs/contracts/trajectory-v1.md` 的 `profileHash`），包侧只用 `ObservationSchemaVersion`
  标识字段语义。
- **没有 `BurstMode`**：`BardControl.BurstBlocked` 是"爆发开关关掉"的唯一判据
  （`BardControl.cs:101-113`），语义上就是 `Hold`；再造 `Auto/Hold/Disabled` 会让同一个事实有两个来源。
  没有可观测差异就不加第二套状态。

## 消费者

- 策略：`BardPolicy` 读 `State`/`View`；支援窗口的两个字段仍在 `BardState` 上，但意图/状态特征层不在当前形状里，
  不再进任何权重布局；**生产侧没有可训权重**——策略基因组只存在于离线搜索（`search run --optimizer=discrete|cmaes` 的搜索维），
  包内不装载任何模型。
- 训练器：`EpisodeSuite` 的轨迹从帧侧记录；这两个字段只进诊断快照，不进权重布局。
- 测试：`DecisionObservationTests` 钉上述投影；`PauseLinearizationTests` 钉"暂停只关新提交"。

## 时间轴与目标

观察层有当前目标与最多两个 `focus`：`CurrentTarget` / `FocusTargetA` / `FocusTargetB`（ObjectId、DataId、
角色、存活期、HP%、可选中剩余、DoT 黑名单、预计寿命），以及 `HostileCount` 与每条焦点自己的两条 DoT。
目标寿命由 `TargetLifeEstimator` 估计；DoT 黑名单是硬 mask。切换没有额外代价（旧目标身上的 DoT 继续跳）。
外部时间轴（不可选中/锁行动/免疫窗口与 `FightEndMs`）由 `BardPolicy.Timeline` 单独承载，
不是 `BardObservation` 的字段；生产由 `ICombatTimeline` 经 `BardAiRotationEntry` 赋值，训练器可继续直接喂。
`BardState.TimelineElapsedMs` 是它的时基（战斗开始起算），与观察层的 `ElapsedMs` 分开。
