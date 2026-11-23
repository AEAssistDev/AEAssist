# FF14 PvE 战斗系统研究：时序、客户端与服务器

> **性质**：外部资料研究，不是本仓的设计说明。证据分级、版本边界与访问失败都按原文保留；
> [C1]–[C7] 与访问日期是本文的快照，不是"当前补丁仍然如此"的断言。
> 资料中的数值与机制只用于提出假设；本仓的权威是真机实测（[`world-probe.md`](world-probe.md)），
> 不是本文。资料与真机冲突时以真机为准。

- 整理与访问日期：2026-10-19。
- 范围：PvE 技能释放及其调度；不研究目标选择、角色移动和躲避。
- 版本：用户实际区服/补丁未确认。官方页面访问时状态与社区资料不同年代并存，不宣称完整覆盖最新补丁。
- 职业实例：`诗人 PvE 资料`。

## 1. 结论摘要

1. GCD、独立 cooldown、cast、animation lock、输入队列和效果应用是不同约束。
2. animation lock 不等于视觉动画长度；伤害数字出现也不是下一动作可用的信号。
3. 客户端表现和本地计时可以先于服务器确认；执行系统要分离已确认、预测和待确认状态。
4. snapshot 与 application 需要分开，不能根据伤害数字时点判断 buff 覆盖。
5. 3 秒周期适用于部分周期效果，不是整个游戏的统一处理周期。
6. 网络相关常量没有完整公开的官方规格，必须按动作和环境标定。

## 2. 证据分级

| 标记 | 含义 | 使用边界 |
|---|---|---|
| 官方 | Job Guide/对应 Patch Notes 的直接陈述 | 可支持技能类别、cast/recast、效果和 trait |
| 社区 | 攻略、技术资料或玩家观测 | 注明年代、未完成内容和适用条件 |
| 工程建议 | 由资料推导的建模或调度方案 | 不是游戏内部实现的官方说明 |
| 待验证 | 来源不足、相互冲突或当前客户端未核实 | 不作为固定机制常量 |

网页标题、导航里的补丁链接以及访问日期，均不足以证明全部正文已经按该补丁更新。

## 3. GCD、oGCD 与读条

### 3.1 基本区别

官方动作类别为 Weaponskill、Spell、Ability 等。GCD/oGCD 是常用战斗术语，并不应仅凭名称推断。

- 常见 GCD：共享 recast 的 Weaponskill/Spell，基础 recast 常见 2.5s。
- 常见 oGCD：Ability，自身独立 cooldown，可以在 GCD recast 期间 weave。
- 不同技能可能存在 fixed recast、共享组及特殊例外，必须逐动作核对。
- Skill/Spell Speed 与 haste 可能改变 cast/recast；充能和独立 cooldown 必须分开建模。

诗人官方表中 Burst Shot、Resonant Arrow、Radiant Encore 为 Weaponskill，recast 2.5s；Empyreal Arrow 为 Ability，recast 15s。[C1]

### 3.2 Weaving

常见节奏为 `GCD → 最多两个 oGCD → 下一个 GCD`。这是常见容量，不是全局硬限制。The Balance 指出诗人在 AP 满层时尽量避免双插。[C2]

可插动作数量受以下因素影响：当前 GCD 长度、haste、该动作的有效 lock、网络/确认滞后、读条与输入接口能力。

**工程建议**：以"不使下一 GCD 产生不值得的延误"为调度目标。不要在职业规则里写死每个 GCD 永远能双插。

## 4. Animation lock

### 4.1 独立于视觉动画

xiv.dev 将 animation lock 描述为递减的内部计时器，服务器响应可覆盖旧计时器，而不是扣除已流逝时间后续接。[C3，社区技术资料]

因此至少区分：

| 字段 | 含义 |
|---|---|
| `animationLockUntil` | 预计何时允许后续动作 |
| `visualAnimation` | 客户端动画表现，不作为执行权威 |
| `effectApplicationAt` | 伤害/状态等何时应用 |

### 4.2 社区数值的使用边界

[C3] 给出多数 GCD 约 0.1s、oGCD/瞬发约 0.5s、移动技能约 0.8s、道具约 2.0s，并在未完成段落提到 0.6s。页面带多个 TODO，措辞不是完整技术规格。

这些数值只用作初步研究线索，**不构成每类技能都遵守同一 lock 的结论**。尤其不能据"道具 2.0s"直接确定某个当前药水的真实 lock。

社区常用 `基础 lock + RTT + 处理滞后` 解释延迟影响，但它不是所有动作/接口的精确公式。实际标定若已经测到有效 lock，不应再次叠加 RTT。

## 5. 输入队列

社区常见说法是约 0.5s 的预输入窗口，并近似单槽；官方资料未提供完整保证，不同动作与接口行为需要验证。

应分开三件事：

1. 策略层可以保存多个未来候选。
2. 执行器可能只提交一个近期动作。
3. 客户端真实 queue 的容量和可撤销性由接口与机制决定。

**工程建议**：适配器显式报告支持的 queue 行为，不把"规划了动作""输入已入队""服务器已接受"当作同一状态。不能假定普通宏与正常技能输入享有相同 queue 能力。

## 6. 客户端与服务器交互模型

下列是工程抽象，不是官方公开协议：

```text
本地输入/排队
→ 客户端预测与表现
→ 提交动作请求
→ 服务器校验
→ 动作确认或拒绝
→ 本地状态与计时校正
→ 效果应用
```

可检查的条件包括 cooldown、资源、状态、目标有效性和可达性。研究范围不控制移动/选目标，但当前外部指定目标无效或超距时仍需停止或报告，不能自行换目标。

### 6.1 状态分层

- **Confirmed**：已经由可靠事件确认的事实。
- **Predicted**：用于提前调度的推算状态，带误差/新鲜度。
- **Pending**：已提交但结果尚未确定的动作。

本地 cooldown 变化可能是预测，是否足以确认成功取决于适配器。伤害事件通常更晚，不适合用作唯一执行确认。

### 6.2 动作生命周期

```text
Proposed → Submitted → Confirmed / Rejected / Unknown
```

效果 application 单独跟踪。不能让一个已确认动作一直占住执行通道，直到伤害落地才允许下一动作；多个效果可以同时在途。

`Unknown` 时先核对可靠动作事件、cooldown、资源和状态，再考虑有条件重试；盲目重发可能重复消费充能或覆盖状态。

## 7. Snapshot 与 application

### 7.1 基本区别

AkhMorning 描述读条结束时的伤害/位置 snapshot，瞬发动作更接近执行时点，并明确 snapshot 与伤害 application 可以分离。[C4，较旧社区资料]

"按键时 snapshot"是简化表述，不意味着客户端键盘时间等于服务器判定时间。准确时点和异常技能需要逐动作验证。

| 阶段 | 决策意义 |
|---|---|
| 开始/执行 | 消耗、cast/recast、部分状态检查 |
| Snapshot | 确定适用的伤害参数或有关状态 |
| Application | 应用伤害、治疗或状态；可以更晚 |

不能把所有 buff、治疗、免死、多段攻击或持续效果统一套用一种 snapshot 规则。

### 7.2 DoT

- 社区资料说明 DoT 在施加时锁定相关 buff/debuff，之后获得的增益不追溯修改已施加 DoT。[C4]
- 诗人 Iron Jaws 明确按重新施加 DoT 处理并重新 snapshot，证据来自 The Balance 当前技能说明，而不是 [C4] 的刷新规则。[C5]
- 概率参数的 snapshot 与逐 tick 重新随机判定是否 crit/DH 可以同时成立。本文尚未完整核实其细节，不能将二者视为互斥。

### 7.3 刷新成本

刷新不应简单等价为"直接扣掉原 DoT 所有剩余跳数"：新旧覆盖时间、tick 相位、新旧快照强度、额外 GCD 的机会成本和目标未来可攻击时间都要比较。

**工程建议**：保存 DoT 来源、到期时间、快照上下文；tick 相位不确定时保存估计区间，不强行给出精确相位。

## 8. 周期与时钟

### 8.1 不存在全游戏统一 3 秒处理周期

[C4] 描述每个 entity 的周期效果 timer，间隔 3s，不同 entity 不同步。其更新记录仅有 2020/2021，标题虽含 7.0，并不能证明正文已全面更新。

可支持的保守结论：DoT 等效果有 3s 周期；不要据此将整个战斗执行每 3s 轮询一次。

诗人歌曲 proc 有自己的歌曲 timer 判定点，不能直接复用目标 DoT phase。[C6]

### 8.2 未采用为硬规格的社区说法

社区讨论有约 24Hz 动作处理、约 3Hz 位置同步等说法，但没有本文可确认的官方完整规格。日志时间戳量化也不能单独证明内部执行频率。

不把这些数值硬编码为引擎真值；位置同步不在本文范围内，需要时独立标定并记录来源。

## 9. 对技能释放系统的建模建议（非游戏事实）

### 9.1 每动作 profile

- 动作 ID、类别、GCD/shared cooldown group。
- cast、recast、charges、resource cost。
- 按等级/trait/补丁定义效果与可用条件。
- 有效 lock 分布、效果 application delay 与置信度。
- buff 生效、snapshot、效果应用分阶段规则。
- Ready 状态依赖及期限。

### 9.2 调度

对候选 oGCD 评估：

```text
预计开始时间 + 有效 lock 保守估计 + 余量
≤ 下一个 GCD 应执行时间
```

这是工程近似，不是客户端协议公式。GCD/oGCD/cast 的 ready 条件各不相同，应使用动作对应的约束集合。

用单调时钟、事件驱动与近期 timer，不依赖动画结束。出现确认、proc、状态变化或外部控制事件时重新规划。

### 9.3 标定与遥测

记录动作、输入/提交/确认/应用时间、前后状态、GCD/lock、失败类型、网络环境和接口来源。按动作与环境估计分布，而非只存一个平均值。访问不到服务器级事件时，如实标注观测上限。

### 9.4 外部控制

- Pause：停止新提交，继续对账；已入队/服务器接受的动作不承诺可撤销。
- Resume：从当前状态重规划，不续播旧动作脚本。
- 爆发 Hold：暂缓开启新窗口，同时允许必要的防溢出/到期消费，具体策略需产品定义。

## 10. 待验证问题

| 问题 | 当前处理 | 后续验证 |
|---|---|---|
| 用户实际区服/补丁 | 未确认 | 由用户提供客户端版本 |
| 输入 queue 的窗口/容量/覆盖/撤销 | 社区近似，不硬编码 | 在授权环境通过适配器测试 |
| 各动作 animation lock | 2026-11-23 真机：19 动作 / 134 发，峰值全域 589~593 ms，**无逐动作差异**；`DefaultAnimationLockMs = 600` 是 0.6 s 建模档位，真机 `MemApiAction` 读 `ActionManager.AnimationLock` ≈590 | 不需要逐动作标定；见 `docs/combat-routine-release-baseline.md` |
| buff 生效与伤害 application delay | 服务器固定 **0.3 s** + 网络延迟（owner 2026-11-23 确认的机制常量）；**S1 换代（2026-11-23）已建模**：`SimulatedCombatWorld.StatusLandDelayMs = 300` 的 `WorldEventKind.StatusLand` 离散事件，use 捕获逐发 cast 资格、落地那刻挂状态/拍快照/起算 45 秒，同包删除 `RefreshOnlyGraceMs = 1_900` 过渡补丁（见 `docs/combat-routine-simulator-fixtures.md`） | 固定项已做成可复现世界常量；网络抖动属不确定量、不进模拟世界。`WORLD status` 探针 `intervalMs=1000` 会引入最多 1 s 采样散布，别拿散布当延迟变化 |
| DoT tick 相位、刷新相位规则 | 保留不确定性 | 当前版本日志/模拟验证 |
| crit/DH 参数快照与逐跳 roll | 不写成已完整核实 | 查理论资料并验证 |
| 服务器内部频率 | 未有官方规格 | 不影响采用事件驱动设计 |

## 11. 来源记录

| ID | 来源 | 明确版本/日期 | 访问状态与支持内容 |
|---|---|---|---|
| C1 | [官方 Bard Job Guide](https://na.finalfantasyxiv.com/jobguide/bard/) | 正文当前版本未明确确认；有 7.5 变更链接 | 2026-10-19 已读：动作类型、recast、技能与 trait |
| C2 | [The Balance Bard Basic Guide](https://www.thebalanceffxiv.com/jobs/ranged/bard/basic-guide/) | Patch 7.4；2025-12-27 | 2026-10-19 已读：weave、AP 满层、关键 GCD |
| C3 | [xiv.dev Animation Lock](https://xiv.dev/game-internals/actions/animation-lock) | 未明示补丁/日期；有 TODO | 2026-10-19 已读：timer、服务器覆盖、社区数值 |
| C4 | [AkhMorning Raiding Fundamentals](https://www.akhmorning.com/resources/raiding-fundamentals/) | changelog 2020-09-08/2021-06-05；标题与更新记录不一致 | 2026-10-19 已读：snapshot/application、3s 周期；旧资料限制 |
| C5 | [The Balance Bard Skills Overview](https://www.thebalanceffxiv.com/jobs/ranged/bard/skills-overview/) | Patch 7.4；2025-12-27 | 2026-10-19 已读：Iron Jaws 重新施加并 snapshot |
| C6 | [The Balance Bard FAQ](https://www.thebalanceffxiv.com/jobs/ranged/bard/faq/) | 本文正文提取未独立确认版本标签 | 2026-10-19 已读：歌曲判定点，不在45/0s |
| C7 | [xivgear sim_types.ts](https://github.com/xiv-gear-planner/gear-planner/blob/main/packages/core/src/sims/sim_types.ts) | 动态 main；未固定 commit | 2026-10-19 已读：模拟器区分 lock/appDelay/snapshot；只作工程参考 |

### 访问失败与证据边界

- WebSearch 返回内部错误，改用公开直链读取；不声称完成了全网搜索。
- Icy Veins 403，未纳入交叉核验。
- FFLogs 帮助页 403，未引用其排名指标定义。
- 子代理报告只是整理材料，关键结论按原始页面复核；未直接复核的推断不升格为官方事实。
