> **前置**：`2026-10-15-simulator-skill-table-and-levels` 必须先落地。它把技能表变成环境持有的表，并立起条件词汇（`SimulatedSkillCondition`）；本变更的效果是那张表的一列，效果的条件复用那份词汇。
>
> 落地顺序即依赖顺序。每步结束都应能单独编译通过。
>
> 三条硬口径：**线上路径一行不改**（不改 `src/AEAssist4/**` 的生产代码，不改 `src/AEAssist4.CombatRoutine.Contracts/**`）；世界里不出现随机数、墙钟、并行；量谱的每个读数都必须落在契约允许的范围内（越界会被发布器整片判为不可用——准确数值不在 job-gauges spec 里，唯一落点是 `CombatFramePublisher.ValidBardGauge`，`src/AEAssist4/Modules/CombatRoutine/Targeting/CombatFramePublisher.cs:293-296`：SoulVoice ≤ 100、Repertoire ≤ 3、SongRemainingMs ≥ 0）。
>
> 一句话验收：现有测试保持全绿，`--bard-smoke` 与 `--combat-smoke` 退出码 0，`--combat-run` 退出码 0，并且新增断言证明"歌计时到期后歌结束""失败提交不改量谱""无歌时不累积灵声""条件不成立的状态不挂"。

## 1. 状态施加：升成可多条、可带条件的列表

- [x] 1.1 定义 `SimulatedAppliedStatus`（放 `test/AEAssist4.Simulation/`）：`StatusId` / `DurationMs` / `Stacks` / `CanDispel` / 可空 `Condition`（复用前置变更的 `SimulatedSkillCondition`）。技能表条目删掉四个单值 `AppliedStatus*` 字段，换成 `IReadOnlyList<SimulatedAppliedStatus>? AppliedStatuses`（默认 null）。**表里今天没有任何条目用过那四个字段，是替换的最便宜时机**；不动 `Gcd()` / `Ogcd()` / `Item()` 的工厂签名，声明处用 `with { }` 拼。
- [x] 1.2 世界的施加路径改成遍历列表、**逐条先判 `Condition`**（复用世界那个唯一的条件纯函数，不另写一份）：不成立就跳过这一条，动作的其余后果与其余状态照常。`ApplyStatus` 的签名改收 `SimulatedAppliedStatus`。"状态表满了"的失败路径一行不改。
- [x] 1.3 注释写清两个查证到的依据：Iron Jaws 一次刷新**两条** DoT（`GcdDotRules.IronJawsRefreshDue` 要求两条同时在身，`src/AEAssist.ACR.Demo/Bard/Resolvers/GcdDotRules.cs:33-36`）；Blast Arrow Ready 只在灵声达到阈值时才授予（真机口径）。

**验收**：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release --filter "FullyQualifiedName~SimulatedCombatWorld"`——新增用例覆盖"无条件的状态总是挂上""带条件的状态在条件不成立时不挂、动作其余后果照常""一个动作一次挂两条状态（Iron Jaws 的形状）"。

## 2. 量谱效果：声明类型与施加

- [x] 2.1 定义 `SimulatedGaugeEffect`（放 `test/AEAssist4.Simulation/`）：`SetSong(song, durationMs)` / `AddSoulVoice(delta)` / `AddRepertoire(delta)` 三个工厂，外加一个可空的 `Condition`（复用前置变更的 `SimulatedSkillCondition`）。注释写清它是**声明不是规则**——世界照着改，不解释"为什么"。
- [x] 2.2 技能表条目增加 `IReadOnlyList<SimulatedGaugeEffect>? GaugeEffects`，**默认 null 表示不改量谱**（不给没有效果的动作付空列表分配）。不动 `Gcd()` / `Ogcd()` / `Item()` 的工厂签名——声明处用 `with { }` 拼，与 `castMs` / `animationLockMs` 的既定做法一致。
- [x] 2.3 世界加 `ApplyGaugeEffect(effect)`：设置活动歌（同时把歌计时起转、诗心归零）、按增量改灵声、按增量改诗心。**两个 `Add*` 一律钳到契约允许的范围**（数值出处见顶部硬口径），并写注释说明"不钳就会产出被发布器拒绝的值"。
- [x] 2.4 `TryUseAction` 成功路径末尾（紧挨第 1 节的状态施加）施加 `spec.GaugeEffects`。**逐条先判 `effect.Condition`**：不成立就跳过这一条效果，动作的其余后果照常；条件判定复用世界那个纯函数，不另写一份。失败路径一行不改。施加顺序写进注释。

**验收**：同上过滤命令——新增用例覆盖"提交后量谱报出那首歌"+ 剩余时间接近声明时长、"提交未声明/不就绪的动作后量谱逐字段不变"、"灵声接近上限时再加大增量后等于上限且量谱仍可用"。

## 3. 量谱演化：`Advance` 的第六步

- [x] 3.1 `Advance`（`SimulatedCombatWorld.cs:116-125`（那时；落地后在 `:124`），现有六步）增加 `AdvanceGauge(deltaMs)`：有活动歌时剩余时间递减并钳到 0；归零则歌结束（活动歌回"无"、诗心归零）。插在 `AdvanceStatuses` 之后、`AdvanceItemRecasts` 之前（量谱成为第六步，道具复唱顺延为第七），**读时不补算**。
- [x] 3.2 注释写清这一条与第 4 节（累积规则）的分工：**量谱演化只认时间，不认动作**；"每 GCD 攒灵声"是累积规则，触发源是提交。

**验收**：同上过滤命令——新增用例覆盖"推进小于剩余时间后仍是那首歌、剩余减少"、"再推进超过剩余时间后歌回无、诗心归零，而不是剩余为负或仍报那首歌"、"不推进时量谱逐字段不变"。

## 4. 累积规则：条件 + 触发类别 + 效果

- [x] 4.1 定义 `SimulatedGaugeRule`：`Condition`（现只有 `SongActive`：活动歌非空）、`TriggerKind`（复用 `SimulatedActionKind`）、`Effect`（复用 `SimulatedGaugeEffect`）。
- [x] 4.2 世界持有规则表 + `DeclareGaugeRules(...)`；**按 `DeclareRange` 同一口径只在 setup 阶段声明**（注释级约定——`DeclareRange` 今天也没有运行期守卫，别为新 API 发明一个），理由相同：运行中改声明是可复现性的敌人。
- [x] 4.3 `TryUseAction` 成功路径里，**在本动作自身的 `GaugeEffects` 之后**施加匹配的规则。条件用**施加完本动作效果之后**的量谱判定——所以"唱了那首歌的 GCD"本身就能吃到累积。这一条必须写进注释，否则将来改顺序会得到差一拍的怪行为。
- [x] 4.4 世界代码里**不出现任何具体增量数值**——增量与上限都从 `SimulatedGaugeEffect` 带进来。

**验收**：同上过滤命令——新增用例覆盖"有歌时提交 GCD → 灵声按声明量增加"、"无歌时提交 GCD → 灵声不变"、"规则只声明了 GCD，提交 oGCD → 不累积"、"把声明改掉，行为跟着改"。

## 5. 诗人技能效果（内容层）

- [x] 5.1 给技能表里诗人那 40 条补上 `AppliedStatuses` 与 `GaugeEffects`（`SimulatedActionSpecs.BardDefaults`，那时在 `SimulatedActionSpec.cs:146-225`，落地后在 `:147` 起）。**前置变更已经补过 `Level` / `ReplacementMinLevel` / `Preconditions` 一轮**，本任务补的是效果那两列；场景侧不改（`SpecsFor` 已在前置变更里退场）。
- [x] 5.2 **自身 buff**（决策读 `HasOwnedStatus`）：Raging Strikes、Battle Voice、Barrage、Straight Shot、Apex Arrow，以及爆发档位读到的两条 proc。状态 id 逐条对着 `src/AEAssist.ACR.Demo/Bard/BardActions.cs` 的状态常量核，**不要凭印象**。
- [x] 5.3 **目标 DoT**：Caustic Bite / Stormbite / Iron Jaws（一次刷两条）。同样对着常量表核 id 与时长。
- [x] 5.4 **量谱**：三首歌 → `SetSong`（时长 **45 秒**——`BardSongs.MaxSongLengthMs = 45_000`，`src/AEAssist.ACR.Demo/Bard/BardSongs.cs:53`；`OgcdSongRules.cs:36` 的换歌判据按这个上限算窗口，声明别的值会让换歌时机错位）；Apex Arrow → 灵声消耗（真机上 Blast Arrow 不消耗灵声，不给它声明效果）。
- [x] 5.5 **累积规则**：`SongActive + Gcd → AddSoulVoice(N)`、`SongActive + Gcd → AddRepertoire(N)`。数值是**约定值不是游戏数据**（模拟环境里没有 Lumina 表可查，与 `SimulatedActionSpec.cs:121-124` 就 oGCD 复唱时长记的是同一笔账），注释里写明这一点与选取依据（"只影响同一次推演里它会不会第二次攒满，不影响任何规则的正确性"）。

**验收**：同上过滤命令——新增用例覆盖"提交 Straight Shot 后可读到 HawksEye"、"提交 Caustic Bite 后目标身上可读到该 DoT 且剩余时间接近声明值"、"提交 Raging Strikes 后 `HasOwnedStatus(RagingStrikesStatus)` 为真"、"提交 Wanderer's Minuet 后量谱报出该歌"。

## 6. 动作使用账（世界侧观察）

- [x] 6.1 世界记录**按声明的动作 id 计的成功提交次数**，与规格表同下标、同容量（定长数组，不新增会溢出的集合）。与既有的 `ActionRequests` / `LastActionId` / `DeclaredActionCount` 归到同一处注释下。
- [x] 6.2 暴露一个只读查询"某个动作 id 用过几次"与"本场推演里被用过（次数 > 0）的动作 id 有哪些"。注释写清**为什么它在世界不在模拟器**：会随战斗变化的状态归世界，模拟器不得持有战斗态（`test/AEAssist4.Simulator/AGENTS.md` 约定 6）。
- [x] 6.3 `Reset()` 把它清回零，与其余战斗态一致。

**验收**：同上过滤命令——新增用例覆盖"提交三次同一动作后账上是 3"、"`Reset` 后账清空"、"未声明的动作提交失败后账不变"。

## 7. 120 秒驱动器

- [x] 7.1 `Program.cs` 解析 `--combat-run`，并**加进现有的互斥守卫**（`Program.cs:10-13`，那时只挡两个，改成"三者任意两个都不许并存"的通用计数判断）：三种模式都驱动同一个 rotation，同帧交错会跑出一条看着像产品 bug 的红。
- [x] 7.2 新增 `test/AEAssist4.Simulator/CombatRunCheck.cs`，与 `CombatSmokeCheck.cs` 同形状（每帧被调一次、返回 true 表示收工）。
- [x] 7.3 自己的 setup：量谱初值取"无歌、灵声 0、诗心 0"（**不是 `DefaultGauge`**，这样无歌恢复的触发规则会起手）——经世界既有的 `SetGauge` 铺放，无需新增口子；实体/队伍/遭遇沿用 `SingleTarget` 的形状；声明整套诗人默认集 + 累积规则。
- [x] 7.4 主循环：`for (t = 0; t < 120_000; t += 100) { world.Advance(100); framework.TriggerFrame(); }`。**两件事都必须做**：前者让世界演化，后者让循环真的被求值一次。步长取 100ms 的理由（GCD 2500ms、插槽窗口亚秒级）写进注释。
- [x] 7.5 **结构类断言**：跑满 120_000ms 无未捕获异常；GCD 与 oGCD 两条 lane 都成功提交过；歌切换过 ≥ 1 次；灵声到过**循环真实读的阈值**（设置 `soul_voice` 的默认值 80，`BardSettings.cs:53`；世界侧前提是下限 20，断它太弱）；诗心到过非零；被拒的提交里没有"未声明"那一类。
- [x] 7.6 **先跑一遍打印实测值**（GCD 周期数、成功提交数），**再把计数类断言钉成那个精确值**并注明"这是回归基线，改动世界行为时预期会变"。不要在计数断言里写推导值。
- [x] 7.7 失败消息带上观测到的实际值（歌切换了几次、两条 lane 各提交了几个、灵声峰值多少），照 `CombatSmokeCheck.RequireRotation`（`test/AEAssist4.Simulator/CombatSmokeCheck.cs:91-102`）的做法。
- [x] 7.8 把 120 秒推演纳入"同一脚本逐帧全等"的口径（design 第八节的承诺）：在世界测试里新增一条用例——同一个 1200 步 `Advance(100)` 脚本（穿插固定提交序列）跑两遍，逐帧读数与结果全等。照既有的 `TheSameScriptProducesTheSameFramesAndResults`（`SimulatedCombatWorldTests.cs:502-547`）的形状扩；生产管线不进这条用例，管线那头由 `--combat-run` 的计数基线盯。

**验收**：
- `dotnet run --project test/AEAssist4.Simulator -c Release -- --combat-run` → 退出码 0
- 同一次运行的日志里 `Framework update ... threw` 与 `OnUpdateFrame error` 均为 0（日志落在 `Output/<Config>/Simulator/Log/Log-*.log`，`dotnet run` 的 stdout 始终为空）
- 刻意把某条断言改错（例如把歌时长声明成 1ms）→ 该命令退出码非零，且消息里能看出是哪条不变量、实测值是多少
- 7.8 的逐帧全等用例随 `dotnet test` 全绿

## 8. 文档与门禁

- [x] 8.1 `docs/combat-routine-simulator-fixtures.md`：新增 `--combat-run` 到"运行"一节；把"它验证不到什么"那段补上本命令的边界（它跑的是模拟时间不是墙钟、它不模拟鼠标、它只覆盖生产诗人这一条循环）。
- [x] 8.2 `docs/combat-routine-release-baseline.md`：发布门禁加上 `--combat-run`。
- [x] 8.3 `test/AEAssist4.Simulation/AGENTS.md`：状态施加列表（`SimulatedAppliedStatus`）、量谱效果、量谱演化、累积规则的说明，与"世界的代码里不出现具体数值""条件判定只有一处实现"两条边界。
- [x] 8.4 `test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`：新命令、三模式互斥（`--bard-smoke` / `--combat-smoke` / `--combat-run`）、动作使用账为何在世界侧。
- [x] 8.5 仓库根 `AGENTS.md` 若有"三条 smoke"之类的枚举，一并更新。

**验收**：`openspec validate --all --strict` 退出码 0；`dotnet build AEAssist4.sln -c Release` 0 警告 0 错误；`git grep -n "bard-smoke"` 的每一处都提到了 `combat-run` 或明确只讲前两条。

## 9. 全量回归

- [x] 9.1 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿（开工时点实测 **528** 个，运行时口径；这个数只作参照，验收以当次 `dotnet test` 输出的总数为准）。
- [x] 9.2 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke` 退出码 0。
- [x] 9.3 `dotnet run --project test/AEAssist4.Simulator -c Release -- --combat-smoke` 退出码 0。
- [x] 9.4 `SimulatorEnvironmentTests` 的三张表**未受影响**（本变更不碰环境面）。

**验收**：以上四条命令全部退出码 0。

