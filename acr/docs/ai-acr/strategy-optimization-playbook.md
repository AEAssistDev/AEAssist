# AEAssist4 ACR 纯优先级策略优化方法论与工程手册

本手册沉淀自 `AEAssist.ACR.BardAI` 从基线版本迭代至接近 FFLogs Top-20 水准的全流程实战经验，用于指导全仓 23 个生产纯优先级 ACR（统一遵循 `Context + GcdRules + OgcdRules + PriorityChain` 范式，其中 `BardAI` 兼容保留 `Core/`、`Rules/` 目录命名）及外部 ACR（`templates/ExternalAcr/StarterAcr/`）的策略升级、A/B 消融实验与自动化防退化验证。

---

## 一、纯优先级架构铁律（不可妥协约束）

1. **统一四文件范式与零堆分配热路径**：各包按 `<Job>Context.cs`（`readonly ref struct` 单帧只读上下文）、`<Job>GcdRules.cs` / `<Job>OgcdRules.cs`（`static` 无捕获 `PriorityRule<TContext>[]` + `PriorityChain.Evaluate`）、`<Job>Policy.cs`（建帧与单帧缓存）与 `<Job>PackageEntry.cs` 拆分职责；规则统一使用 `"<job>.<lane>.<rule>"` 标识流入 `AcrDebugMonitor<TMetrics>` / `DecisionTraceRing`，高频切片查询走 `FrameSliceMemo`，`Benchmarks` 门禁下决策路径须稳定为 **`0.00 B/frame`**（≤ 64 B/frame 上限）。
2. **严禁引入离线的重型搜参 / 状态树规划内核**：参见 [negative-results.md](negative-results.md)，7KB 帧投影或 CMA-ES 搜参收益远不如明确的高优先级机制护栏。
3. **单一线程与时间隔离**：受 `AEAS0010`/`AEAS0011` 约束，禁止文件/系统时钟读取，一切时间、冷却、位置、目标、团辅与时间轴均从宿主帧快照 / `ICombatTimeline` / 虚拟单调时间读出。
4. **保底安全与设置尊严优于输出贪婪**：
   - `IsBurstEnabled == false`、`IsAoeEnabled == false`、`AutoMitigationEnabled == false`、限时抑制与 `DotBlacklist` 一律硬拦截。
   - 治疗/减伤/驱散/坦克一仇拉怪/防跌落保护/低等级同步（Lv1–100）及单人无团辅测试合约优先于攒资源。
   - 严禁未经对账修改 `AEAssist4.Jobs.*` 公开常数或破坏 `FactsHash`。

---

## 二、高价值宿主与公共 API 工具箱

在规则调优前，应先把状态可见性补齐——许多「打进爆发/高增伤窗」策略之所以做不出来，往往是因为 ACR 还没把以下宿主/公共原语接进来：

| API / 原语 | 所在位置 | 核心能力与策略用法 |
|---|---|---|
| `RaidBuffQuery` | `AEAssist4.ACR.Common` | `ActiveRemainingMs(frame, targetId, excludePlayerSource)` 精确感知**队友团辅与敌方易伤剩余毫秒**（战声/终章/连祷/占卜/桃园/奥秘/神秘环/灼热/星空/夺取/连环计）；`HasPartyBuffer(frame)` 判断队内是否存在团辅队友（避免单人木桩盲目死等）。 |
| `FrameQuery.Action` | `Contracts` | 读取 `CurrentCharges`、`MaximumCharges`、`NextChargeRemainingMs`（距离下次满层剩余时间）、`CooldownRemainingMs`、`CastTimeMs`、`ResolvedId` 与 `NativeAcceptedTargetObjectId`。是做「精确临近满层防溢出（如 ≤ 2.5s–3.5s）」与「充能技能顺延进团辅」的唯一可靠数据源。 |
| `AcrTimelineView` | `AEAssist4.ACR.Common` | 按 `ReferenceEquals` 零分配投影 `ICombatTimeline`：`FightRemainingMs`、`NextDowntimeInMs`、`IsBurstAllowed`、`NextAllowedBurstStartMs`、`CurrentAllowedBurstEndMs`、`IsDotBlacklisted`。让规则具备「终战前倾泻」「停手前止损/读画/转资源」「副本爆发窗服从」前瞻能力。 |
| `TargetQuery` | `AEAssist4.ACR.Common` | 统一目标准入、射程判定、圆/扇形/直线敌人数统计；注意 **2 目标顺劈**与 **3+ 目标群攻**阈值需结合实际威力点（如绘灵白神圣/狂想、战士变身群攻、黑魔/机工双目标溅射）分别判定。 |
| `ActionReadyQuery` / `PartyQuery` | `AEAssist4.ACR.Common` | 统一 `AoeDisabled`、升级替换 ID 解析、队员可到达/黑名单隔离。 |
| `DecisionTraceRing` / `AcrDebugMonitor<TMetrics>` | `AEAssist4.ACR.Common` | 按帧头去重采样指标并以 `"<job>.<lane>.<rule>"` 零分配写入最近命中的 `RuleId`，配合单测与调试面板核对规则压制关系。 |
| `PartyBurstWindow` / `FrameSliceMemo` | `AEAssist4.ACR.Common` | 零分配统一团辅剩余与开窗推算（`PartyBurstWindow.Read`）及单帧切片缓存槽（`FrameSliceMemo<TSlice, TValue>` / `FrameMemo`）。 |
| `TankDungeonEnmity` / `HealerPartySnapshot` / `AoeTargetingHelper` | `AEAssist4.ACR.Common` | 迷宫拉怪与一仇补仇恨、13 字段帧身份缓存小队治疗快照、AoE 几何命中计数与威力评分。 |
| `AcrCommonCommands` / `AcrStandardUiBuilder` | `AEAssist4.ACR.Common` | 标准化 `mit.*` / `util.*` 命令规格与执行原语、流式 `RotationUi` 控件/热键/浮层窗格构建器。 |

---

## 三、经过验证的六大纯优先级增益杠杆

### 1. 临近高增伤爆发窗的「有限攒层 / 攒量谱」（With Near-Cap Guard）
- **适用对象**：多充能高威力能力技（诗人碎心箭、机工双将/将死、战士猛攻/战嚎/狂暴、绘灵生物画/锤、白魔红莲百合预备等）及长冷却大爆发前序量谱（电量/热量/魂声/兽魂/调色板）。
- **核心写法**：
  - 当距离下一波己方爆发或 2 分钟团辅 `<= HoldWindowMs`（通常 `10s ~ 36s` 依冷却和充能回复率而定）且 `HasPartyBuffer || TimelineHasBurstWindows || OwnBurstEnabled` 时，保留非满层充能。
  - **必须带双保险**：
    1. **即将满层溢出兜底**：`charges >= maxCharges || (charges >= maxCharges - 1 && nextChargeRemainingMs <= NearCapMs)` 立即释放，绝不吃亏自然充能（机工/战士可取 1~2 GCD 提前量，约 `2.5s ~ 5s`）。
    2. **机制暴击/刷新阶段放行**：如诗人贤者歌期间 7.5s 刷新碎心箭必须在贤者期自由倾泻，否则丢失概率触发；同理机工高热期间需先清能力技至 `<= 1` 层再打 1.5s 过热弹，防打满溢出。

### 2. 「爆发头待落齐」门（`BurstHeadPending`）与 `TimeToNextBurstMs > 0` 保护
- **反模式教训**：开爆发瞬间先打 1~2 个长动画锁/个人增伤技能，此时队友 2m 团辅（或己方第二段团辅）要 1–2 个 GCD 后才落齐，高威力大招如果抢在爆发头之前打出，会少吃 10%~25% 叠加乘区。
- **工程防呆准则（来自 BardAI 真实踩坑）**：
  - 检测「爆发前倒计时等待」时，**必须同时限定「当前核心爆发未激活」**（例如 `RagingRemainingMs == 0 && TimeToNextBurstMs is > 0 and <= HoldMs`）。否则一旦 `TimeToNextBurstMs` 在爆发激活期返回 `0`，未加 `> 0` 判断的规则会在爆发期内反向死等！
  - 「爆发头未落齐」必须要求爆发的确**刚开启且后续团辅仅剩短冷却**（例如主爆发刚刚激活且后续团辅 CD `<= 5s`），避免在单测手动只铺单状态时误锁高威力技能。

### 3. 临期预备抢救（Urgent Proc / Buff Rescue）
- 将所有限时预备触发（如 `爆裂箭`、`共鸣箭`、`纷乱箭`、`超荷/野火尾`、`天星/锤/彗星`、`神圣视线`）单独拆一条高优先级规则置于大爆发/常规填充之上，当 `RemainingMs is > 0 and <= 4_000~4_500ms` 时优先兑现，消除**多轴战斗停手错位带来的 Proc/Buff 过期零损失（Waste = 0）**。

### 4. 停手与终战前瞻（Timeline Downtime & Fight-End Dump）
借助 `AcrTimelineView` 获取 `FightRemainingMs` 与 `NextDowntimeInMs`：
- **止损跳过**：距离停手 `< 6~9s` 或终战 `< 12s` 时不再补常规 DoT（烈毒/毒菌/瘴气/Dia）、长铺垫 Buff 或长期续航画作。
- **终战/停手前倾泻**：`FightRemainingMs <= 8~12s` 或 `NextDowntimeInMs <= 3~6s` 时打破所有「攒爆发」条件，立刻泄尽所有充能能力技、量谱（绝峰/人偶/超荷/高兽魂/百合/红花）、即时读条收尾高威力技；画作类职业（绘灵）则在不可选中停手期空场补画。

### 5. 起手爆发药与首轮能力技顺位微调（必须以 A/B 实测裁决）
- 爆发药（30s）不必死等所有团辅读完后才喝：对于有前摇或先手己方爆发的职业，把爆发药前移至**己方起手爆发刚开、团辅即将落地（`<= 3s`）的顺插位**，往往能多覆盖关键填充与早一拍收尾技能。
- **注意反直觉边界**：核心短 CD 技能（如 15s 九天连箭、40s 空气锚/钻头、120s 原初的解放）通常**不要为了等团辅而整轮延后**——延后会拖慢整场战斗总使用次数；这类结构必须交给多场景 A/B 跑分裁决，严禁拍脑袋。

### 6. 目标数收益边界精细化（2 目标顺劈 vs 3+ 群怪）
- 不要一刀切用 `>= 3 目标才切 AoE 技`：很多强力威力技/顺劈技能在 **2 目标** 时总威力已反超单体填充（例如绘灵 `Holy in White`、白魔 `Assize`/`Glare IV`/`Misery`、诗人 `Rain of Death`、机工高溅射能力技或毒菌），应按「单目标期望威力 vs 多目标衰减后总威力」显式比较。

---

## 四、可复现的 A/B 消融实验与门禁验收流程

任何策略改动都必须经过「假设 → 单项改动 → 多场景多种子跑分对比 → 合入或回退 → 固化回归测试」闭环：

1. **采集改动前基线（零改动状态下）**：
   ```powershell
   dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
   dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr `
     --job <bard|mch|pct|war|whm> --acr-dir Output/Debug/ACR --seeds 1,2,3 `
     --tag baseline --json artifacts/acr-eval/<job>-baseline.json --markdown artifacts/acr-eval/<job>-baseline.md
   ```
2. **单项消融实验（每次只改 1–2 个机制或阈值）**：
   ```powershell
   dotnet build acr/src/AEAssist.ACR.<Job>AI -c Debug -p:Platform=x64
   dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr `
     --job <job> --acr-dir Output/Debug/ACR --seeds 1,2,3 `
     --tag v1 --json artifacts/acr-eval/<job>-v1.json --markdown artifacts/acr-eval/<job>-v1.md `
     --compare artifacts/acr-eval/<job>-baseline.json --fail-below-baseline
   ```
   - 对比看 **TotalContribution（预期伤害 + 团辅贡献）**、**rPPS**、**SupportWindowShare（团辅窗威力占比）**、**关键技能入爆发/团辅率**、**过充溢出时间（OvercapMs）**、**过期浪费（Waste）** 与 **`FailedActions == 0`**。
   - 若某项改动带来正收益但破坏了低等级、无团辅木桩、治疗/减伤安全或现有 `*CombatRunTests` 契约，必须收敛其作用域（例如仅在有团辅队友或已声明 `BurstWindows` 时启用攒层），不可为了跑分破坏契约。
3. **测试固化与文档同步**：
   - 在 `*PriorityRuleTests` / `*CombatRunTests` 中补充新机制（爆发头等待、充能攒层、临期抢救、停手/终战倾泻）的精确单测。
   - 新增 `<Job>StrategyBenchmarkTests.cs`，以主机夹具目录中的真实轴（`free`、`lindwurm`、`m1s`、`m2s`）设定合理的回归下限。
   - 同步更新 `acr/docs/ai-acr/<job>-baseline.md`。
4. **Release x64 六步发布门禁（合并后必跑）**：
   - `dotnet build AEAssist4.sln -c Release -p:Platform=x64`（0 警告 0 错误）
   - `dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64`（0 警告 0 错误）
   - `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr --job <job> --acr-dir Output/Release/ACR --seeds 1,2,3 --compare artifacts/acr-eval/<job>-baseline.json --fail-below-baseline`
   - `dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor`（全通过 `TestsFailed: 0`）
   - `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --duration-sec=30`（`5/5 passed, 0 failed`）
   - `dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks`（使用默认 10,000 帧预热 / 100,000 帧采样，禁止缩样本导致冷启动常量摊薄触发误报；所有 19 档达标且四职业决策（不含绘灵法师）均 `<= 64 B/frame`）
