# FFXIV PvE 战斗时序参考（外部资料研究）

> **文档性质与适用版本**：本文整理 FFXIV 7.x PvE 外部资料（访问快照日期：**2026-10-19**），用于提供时序概念与建模假设，不构成游戏官方协议规格。本仓运行与校准权威为真机 `WORLD` 探针实测（[world-probe.md](world-probe.md)）；外部资料与真机冲突时以真机为准。

## 1. 核心时序结论

1. GCD、独立复唱（cooldown）、读条（cast）、动画锁（animation lock）、输入队列与效果应用（application）是相互独立的约束。
2. 动画锁独立于视觉动画长度；伤害数字弹出不代表下一动作可用。
3. 客户端表现与本地计时早于服务器确认；执行层须区分已确认、推算与在途状态。
4. 快照（snapshot）与效果应用（application）分离，不可按伤害数字出现时刻反推 buff 覆盖。
5. 3 秒周期仅适用于部分周期效果（如 DoT），不存在全游戏统一的 3 秒调度周期。
6. 网络与服务器常量无完整官方规格，须结合动作与实测环境标定。

## 2. 证据分级

| 级别 | 来源范围 | 使用边界 |
|---|---|---|
| 官方 | Job Guide / Patch Notes 直接陈述 | 支持技能分类、cast/recast、效果与 trait |
| 社区 | 攻略、技术资料或玩家观测 | 须注明适用版本与限制，仅作假设 |
| 工程建议 | 由资料推导的系统建模方案 | 工程近似，非游戏内部协议 |
| 待验证 | 来源不足或未在当前版本实测 | 不作硬编码机制常量 |

## 3. GCD、oGCD 与 Weave

- 官方动作为 Weaponskill、Spell、Ability 等类别；共享复唱的战技/魔法通常基础 GCD 为 2.5 s（受 Skill/Spell Speed、haste 影响），Ability 走独立冷却或充能，在 GCD 间隙 weave。具体技能的固定复唱、共享复唱组与充能须逐动作核对（例：诗人 Burst Shot / Resonant Arrow / Radiant Encore 为 2.5 s Weaponskill，Empyreal Arrow 为 15 s Ability [C1]）。
- 常规节奏为每拍 GCD 后最多双插 oGCD，但并非硬限制；实际容量受当前 GCD 时长、haste、有效动画锁、网络滞后与读条影响（如诗人在军神加速满层时尽量避免双插 [C2]）。
- **工程建议**：以不产生无意义 GCD 延误为约束条件计算 weave 容量，不硬编码固定双插次数。

## 4. 动画锁（Animation Lock）

- 社区技术资料（xiv.dev [C3]）将动画锁描述为递减计时器，服务器确认响应会覆写客户端计时器而非扣除已流逝时间。
- 至少区分三类时刻：`animationLockUntil`（预计可下一次输入时刻）、`visualAnimation`（仅表现，非执行依据）、`effectApplicationAt`（伤害或状态应用时刻）。
- 社区常见粗略量级（GCD/瞬发约 0.5–0.6 s、部分位移约 0.8 s 等 [C3]）仅作线索，不能直接套用到全部动作或药水。若实测已包含有效锁长，不得再叠加 RTT。

## 5. 输入队列与客户端-服务器状态

社区普遍观测到约 0.5 s、近似单槽的客户端预输入窗口（无官方完整规格，普通宏与常规技能行为不同）。

工程交互抽象：

```text
本地输入/排队 → 客户端预测与表现 → 提交请求 → 服务器校验 → 确认或拒绝 → 本地计时校正 → 效果应用
```

- **状态分层**：`Confirmed`（可靠事件确认）、`Predicted`（带误差/新鲜度的提前推算）、`Pending`（已提交未确认）。
- **动作生命周期**：`Proposed → Submitted → Confirmed / Rejected / Unknown`。效果应用独立跟踪，多个在途效果可并行存在；`Unknown` 须先核对事件、复唱、资源与状态再决定是否重试，避免重复消耗充能。

## 6. Snapshot、Application 与周期时钟

- **三阶段分离**：开始/执行（消耗、cast/recast 与部分前置检查）→ Snapshot（读条结束或瞬发执行时点锁定伤害参数与增益）→ Application（伤害、治疗或状态实际落地，可晚于 snapshot [C4]）。具体异常技能须逐项实测。
- **DoT 语义**：施加时快照相关增益，之后获得的 buff 不追溯已挂 DoT [C4]；诗人 Iron Jaws 按重新施加并重新快照处理 [C5]。刷新成本须综合新旧覆盖时长、tick 相位、快照倍率差、GCD 机会成本与目标剩余寿命。
- **周期时钟**：实体级 DoT 等效果按 3 s 周期结算，但不同实体不同步 [C4]；诗人歌曲 proc 走歌曲独立计时器，不与目标 DoT 相位绑定，且 45 s 到期边界不判定 [C6]。社区关于 24 Hz 动作处理、3 Hz 位置同步等说法无官方规格，不作引擎硬常量。

## 7. 仓库当前建模常量与待验证项

| 项目 | 仓库当前口径 | 说明 |
|---|---|---|
| 动作动画锁 | 模拟世界默认 `600 ms`；真机经 `MemApiAction` 读取 `ActionManager.AnimationLock`（实测 19 动作 / 134 发峰值 589–593 ms，无逐动作差异，2026-11-23） | 详见 [combat-routine-release-baseline.md](combat-routine-release-baseline.md) |
| 状态落地延迟 | `SimulatedCombatWorld.StatusLandDelayMs = 300`（`test/AEAssist4.Simulation/SimulatedCombatWorld.cs`），通过离散 `WorldEventKind.StatusLand` 落地挂状态与拍快照 | 网络抖动不进模拟世界；`WORLD status` 默认 1 s 采样会产生最多 1 s 观测散布 |
| 客户端输入队列 | 模拟世界不建模输入队列；宿主设置默认 `450 ms`（与原生 `CanQueueGcd` 450 ms 前瞻一致）、可调 50–450 ms，调度器 / 模拟世界原始上限 `CombatScheduler.ActionQueueWindowMs` 仍为 500 ms；开启「优化 GCD 偏移」后收缩至 GCD 提前量（0–50 ms）加最近 5 个有效帧间隔的中位数（忽略 >100 ms 单帧卡顿、会话/区域切换复位），且不超过排队窗口 | 具体接口队列容量与覆盖行为仍属待验证 |
| DoT tick 相位 / 暴直快照 | 模拟世界采用全局 3 s 锚定钟且刷新不重相位（见 [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md)） | 暴直参数快照与逐跳 roll 细节保留为外部待核实项 |

## 8. 外部来源记录（2026-10-19 快照）

| ID | 来源 | 标注版本 / 日期 | 支持内容 |
|---|---|---|---|
| C1 | [官方 Bard Job Guide](https://na.finalfantasyxiv.com/jobguide/bard/) | 含 7.5 变更链接 | 动作分类、recast、技能与 trait |
| C2 | [The Balance Bard Basic Guide](https://www.thebalanceffxiv.com/jobs/ranged/bard/basic-guide/) | Patch 7.4（2025-12-27） | weave、军神满层节奏与关键 GCD |
| C3 | [xiv.dev Animation Lock](https://xiv.dev/game-internals/actions/animation-lock) | 未标补丁（含 TODO） | 动画锁计时器与服务器覆盖行为 |
| C4 | [AkhMorning Raiding Fundamentals](https://www.akhmorning.com/resources/raiding-fundamentals/) | 更新日志 2020–2021 | snapshot/application 分离、3 s DoT 周期 |
| C5 | [The Balance Bard Skills Overview](https://www.thebalanceffxiv.com/jobs/ranged/bard/skills-overview/) | Patch 7.4（2025-12-27） | Iron Jaws 重新施加并刷新快照 |
| C6 | [The Balance Bard FAQ](https://www.thebalanceffxiv.com/jobs/ranged/bard/faq/) | 未单独标版本 | 歌曲判定点与到期边界 |
| C7 | [xivgear sim_types.ts](https://github.com/xiv-gear-planner/gear-planner/blob/main/packages/core/src/sims/sim_types.ts) | main 分支 | 工程参考：区分 lock / appDelay / snapshot |
