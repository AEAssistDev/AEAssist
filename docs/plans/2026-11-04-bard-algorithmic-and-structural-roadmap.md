# 2026-11-04 规划与演进计划：诗人战斗算法攻坚与工程解耦

> 状态：现行实施计划  
> 启动日期：2026-11-04  
> 前序基线：全仓文档、规范与代码深度 Review 完成，104 个文件规范收口，DocsNets 与 Fidelity 测试 100% 绿灯。

---

## 一、 背景与现状诊断

经过 2026-11-03 的全仓深度审查与精简，项目完成了文档归档、死代码物理剔除、AGENTS.md 体积收敛（全部 $\le 8.5$ KB）、视界常数统一（15 格 / 37,500 ms）以及 DocsNets 规范网测试对齐。

在此坚实基础上，当前系统暴露出以下四个深层次的核心问题，构成本阶段的攻坚目标：

1. **战斗回放门禁读数断言（Regression）**：
   `AEAssist4.CombatRoutine.Tests` 中有 32 条 `gate-regression:` 断言失败（主要分布在 lindwurm、m1s、m2s 三场战斗）。读数表明：
   - 团辅对齐率严重偏低：`own-buff-align-share` 实测仅 56%~65%（参考玩家线 73%~77%）；
   - 爆发期技能拥挤：`burst-window-actions` 实测 9~16 个技能，超出参考上限；
   - 存在过量与提前刷新 DoT：`dot-clip-per-min`（烈毒咬箭）达到 150~175（参考线仅 8.8~10.8）。
2. **底层状态容量极限危机**：
   `PlannerState` 经容量治理后实占 **7,760 字节**，占 95% 安全预算上限（7,782 字节）的 94.73%，**余量仅剩 22 字节**。这导致后续任何特征扩充或新机制内联均无法直接落盘。
3. **离线数据流水线未闭环**：
   `tools/AEAssist4.BardAI.Data` 中 `data ingest` 和 `data reference` 仍为桩实现，版本更新后实战日志到离线训练集和回放环境的数据流不可自动化重放。
4. **超大类的高认知负载**：
   `src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs` 仍有 2,200+ 行，单类承担了状态投影、意图派发、估值桥接等多重职责，制约了后续算法迭代的灵活性。

---

## 二、 阶段目标与交付物

本阶段分为 4 个演进阶段（Phase 1 至 Phase 4）：

```
[Phase 1: 算法核心攻坚与团辅对齐]
   ├── 修复 32 条 gate-regression 读数断言
   ├── 强化 120s 爆发窗口对准逻辑 (own-buff-align-share: 56% -> 75%+)
   └── 重构 DoT 剪切收益判定，压低 dot-clip-per-min (175 -> <15)
           │
           ▼
[Phase 2: 状态容量扩展与特征工程迭代]
   ├── 突破 PlannerState 22 字节余量瓶颈 (压缩位域/重构定点数)
   ├── 落地 165 维特征与 Mlp 权重的可重现训练流
   └── 闭环 tools/AEAssist4.BardAI.Data 中的 ingest/reference 真实数据流水线
           │
           ▼
[Phase 3: 架构深层解耦与巨型类拆分]
   ├── BardPlannerBridge (2,200+ 行) 拆分为 Projector / IntentPort / Estimator
   ├── 彻底移除 PlannerState 内联废弃的 EventQueue 兼容层及相关测试旧断言
   └── 治理 artifacts/ 目录下遗留的大型临时 worktree 缓存
           │
           ▼
[Phase 4: 实机与端到端高保真放行]
   ├── 达成三场基准回放 (lindwurm / m1s / m2s) 的保真四维门禁全绿
   └── 完成最终 Release 构建并输出交付包
```

---

## 三、 详细实施路径

### Phase 1: 算法核心攻坚与团辅对齐（P0）

- **责任范围**：`src/AEAssist.ACR.BardAI/`、`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/`
- **目标读数**：
  - `own-buff-align-share` $\ge 0.74$
  - `dot-clip-per-min caustic-bite` $\le 12.0$
  - `burst-window-actions` 符合各副本参考线（$\le 5$）
  - 32 条 `gate-regression` 降为 0
- **具体工作**：
  1. **爆发期资源蓄积与团辅对齐**：
     - 在 `BardPlanningKernel` 中强化纷乱箭、猛者强击、光明神的同步时钟，前置推算时若离 120s 爆发窗口不足 15s，严禁提前打散核心增伤 oGCD。
     - 限制在爆发窗口内填充过多低价值技能，确保九天连箭、侧身诱导等高收益技能进入增伤区间。
  2. **DoT 判定与刷新窗口重构**：
     - 打通 Valuation 层惩罚项与前向搜索生成层的剪 DoT 判定，将快照收益与剩余时间做严格折现。
     - 消除过早刷新烈毒咬箭与风蚀箭导致的跳数浪费，杜绝无意义的高频刷新。

### Phase 2: 状态容量扩展与数据管道闭环（P1）

- **责任范围**：`src/AEAssist.ACR.Shared/Planning/`、`tools/AEAssist4.BardAI.Data/`
- **目标读数**：
  - `PlannerState` 余量由 22 字节提升至 $\ge 512$ 字节（总字节预算占用 $\le 90\%$）
  - `data ingest` / `data reference` 退出码由 2 变为 0，生成合法中间缓存
- **具体工作**：
  1. **`PlannerState` 紧凑内存重构**：
     - 将多处单字节存储的标志位统一压缩为 bitfield。
     - 时间戳字段（毫秒级）由绝对时间转为基于局部帧基准的 `ushort` 偏移，释放高位冗余空间。
  2. **离线数据管道实装**：
     - 补全 `AEAssist4.BardAI.Data` 中的 `ingest` 与 `reference` 子命令，打通战斗解析、时间轴切分与回放格式转化。
  3. **认证产物门禁跑通**：
     - 实现 `artifacts/planner/cert/` 凭据生成逻辑，打通模型误差认证流水线。

### Phase 3: 架构深层解耦与巨型类拆分（P2）

- **责任范围**：`src/AEAssist.ACR.BardAI/`、`test/AEAssist4.Planner.Tests/`
- **目标**：
  - `BardPlannerBridge.cs` 单文件行数降至 $\le 900$ 行
  - 消除过渡期声明的所有 `[Obsolete]` 桩
- **具体工作**：
  1. **三职责拆分类**：
     - `BardStateProjector.cs`（~900 行）：专职负责游戏内存状态到 PlannerState 的推算与投影；
     - `BardFirstIntentPort.cs`（~280 行）：专职处理首个动作序列的裁决与 IntendedAction 包装；
     - `BardValueEstimator.cs`（~180 行）：专职目标估值与打分适配。
  2. **彻底下线废弃 API**：
     - 更新 `PlannerStatePurityTests` 与 `BardEventScheduleTests`，删除对 `PlanCapacity.EventQueue` 与 `PlanInlineTables.PlanEventKeyTable` 的引用，并在 `src/` 中物理删除二者。

### Phase 4: 实机高保真与发布准备（P3）

- **责任范围**：`test/AEAssist4.BardAI.Fidelity/`、`test/AEAssist4.Simulator/`
- **目标**：
  - lindwurm / m1s / m2s 达到保真规范：技能覆盖率 $\ge 99\%$，DoT 判定 $\ge 95\%$，buff 对齐 $\ge 95\%$
  - 通过 `AEAssist4.Simulator.dll --ai-run` 6 阶段自动化验收
- **具体工作**：
  1. 自动化跑通 `--ai-run` 无头回归。
  2. 验证真实 Dalamud 插件注入（Release x64 构建产物），校验 UI 反射加载与热重载生命周期。

---

## 四、 关键门禁与验收基准

每次迭代提交必须满足以下硬性条件：
1. `dotnet build AEAssist4.sln -c Debug -p:Platform=x64`：0 错误，0 警告；
2. DocsNets 文档网测试：17/17 全部通过；
3. Fidelity 保真度测试：209/209 全部通过；
4. 活树内所有 `AGENTS.md`：单文件 $\le 8.5$ KB，链总和 $\le 35$ KB。
