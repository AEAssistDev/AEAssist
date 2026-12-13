## 1. 需求与事实证据审计

- [x] 1.1 归纳旧轴目标类别并交付能力矩阵，标明旧来源、独立佐证、范围、所需事实/可观测性与置信状态；类别级数据来自既有隐私安全聚合，节点级证据标为未复核。审计脚本只读，合成夹具测试 13/13 通过。交接报告：`artifacts/handoff/legacy-requirements-audit.md`。
- [x] 1.2 交付事件信号可观测性表。结论：生产帧源只发布 RequestAccepted；ActionEffect 有类型但未接入；WeatherId 可观测但当前无 phase trigger；MapEffect/TargetIcon/Tether 无可靠生产来源。记录于 `artifacts/handoff/timeline-observability-audit.md`；未因频次新增契约。

## 2. 机制绑定审计

- [x] 2.1 对 MechanicBinding 完成重复候选、多阶段、同刻候选、插入/删除/改 ID 的只读夹具审计；`phaseId+actionId+occurrence` 是位置线索，event id/hash 不能证明语义稳定。MechanicBindingTests 17/17 通过。
- [x] 2.2 用只读夹具审计报告副本轴更新的唯一候选、消失、多义与无法证明语义连续；原始 encounter hash 前后一致，变体仅写 artifacts。报告：`artifacts/handoff/mechanic-binding-audit.md`。当前 CLI 不自动比较不同版本，已在规格中明确需执行审计时才报告版本差异。
- [x] 2.3 审计结论是不引入无证据支持的持久稳定键或未定义确认流程；规格改为报告无法证明并阻止静默宣称稳定。`openspec validate timeline-semantic-strategy-architecture --type change` 通过。

## 3. 策略执行语义与确定缺陷修复

- [x] 3.1 让确认查询识别 `ExecutionHistory.CutoffMs` 覆盖当前等待窗口的情况，并报告“无法判定”，不把截断误报为成功或普通未确认；验证：`verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.TimelineStrategyScopeTests`，13/13；`verify.ps1 -Scope host -Fast`，1393/1393。
- [x] 3.2 收紧策略文档形状并贯通配套副本轴 phaseGraph 校验。`confirmed` 限制为 scope 内紧跟命令 action；已知配套轴无 phaseGraph 时拒绝 phaseBound。宿主/CLI/部署/合成调用点已接线，正负例通过；M10S MCH/Bard 策略均由真实策略源合成并通过 L1–L5。
- [x] 3.3 L5 从 scope command→confirmed 路径推导期望动作，对未覆盖命令发 Warning；空 mitigationPlan 反例报错。报告 `UndecidableConfirmations` 与 `PhaseBoundScopeExits`，不把未知当失败。TimelineFiveLevelValidationTests 29/29；M10S MCH/Bard L1–L5 均通过。
- [x] 3.4 修复机工士 burst 关闭时 Wildfire 分支仍可能使用 Hypercharge 的策略旁路；增加 BurstDisabled 回归并运行机工类回归及 `eval-acr --job mch --compare --fail-below-baseline`。验证：Machinist 类 220/220 通过；评测 exit 0，failed=0，基线差异均 0.00。
- [x] 3.5 在不更改 TransitionCount 阶段代次判据下新增 `PhaseBoundScopeExits` 诊断，与超时分别计数；覆盖 reentrant 自转移、倒计时开怪、无 phaseGraph 直接发布退化和 phaseBound/timeout 同帧边界。作用域/阶段追踪测试 67/67。倒计时内 deadline 仍计时、无图时解释器退化行为为直接调用边界，正式文档加载由 3.2 校验拒绝。

## 4. M10S 试点与分层验收

- [x] 4.1 检查 M10S MCH/Bard 策略路径；改用玩家 `StatusSnapshot`（MCH Hypercharged 3864、Bard Army’s Paeon 2218）等待职业循环自主动作，不再伪造执行历史。M10StrategyTests 11/11；状态快照由历史施法时刻合成，非历史状态回放或真机观测。
- [x] 4.2 作者 README 已区分 L1–L5、历史回放、覆盖与真机证据；无真机结论标“实战待验证”，缺覆盖分支标“未验收”。
- [x] 4.3 M10S 两策略由真实策略源 compose 后 L1–L5 均通过（0 errors/0 warnings）；MCH eval-acr 基线比较零退化。状态快照输入按施法时间合成，日志未提供状态边沿；尚无真机证据，故仍为“实战待验证”。

## 5. 集成与文档对齐

- [x] 5.1 更新双轴作者文档与 CLI 说明，加入目标分类、证据等级、occurrence 位置语义、未观测信号与离线/真机边界；OpenSpec validate 通过。
- [x] 5.2 审阅规格与实现，未承诺跨版稳定身份算法、未定义确认载体或覆盖阈值；证据不足时报告无法证明，OpenSpec validate 通过。
- [x] 5.3 最终验证：宿主 `-Fast` 1400/1400；ACR `-Fast` 1508/1508；聚焦 Scope 19/19、Validator 25/25、Loader 36/36、M10Strategy 11/11、TimelineFiveLevel 29/29、Machinist 220/220；M10S MCH/Bard L1–L5 均 0 error/0 warning；MCH eval-acr 基线无退化。首次 all-fast 中 ACR 单例因并行锁失败，重跑后 all-green。CRLF 文件触发的 `git diff --check` 尾随空白报告为换行格式噪音，工作树读取/编译与功能测试通过。
