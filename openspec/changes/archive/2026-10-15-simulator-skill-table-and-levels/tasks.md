> 落地顺序即依赖顺序。每步结束都应能单独编译通过。
>
> 三条硬口径：**线上路径一行不改**（不改 `src/AEAssist4/**` 的生产代码，不改 `src/AEAssist4.CombatRoutine.Contracts/**`）；世界里不出现随机数、墙钟、并行；**等级与前提必须折进既有的 `IsUnlocked` / `IsReady` 语义**，不新增契约字段。
>
> 一句话验收：现有测试全绿，`--bard-smoke` 与 `--combat-smoke` 退出码 0，并且新增断言证明"等级不够 → `Locked`、不在表里 → `NotDeclared`、前提不满足 → 提交被拒且原因指名"。

## 1. 条件词汇（共用件）

- [ ] 1.1 定义 `SimulatedSkillCondition`（放 `test/AEAssist4.Simulation/`）：`SongActive` / `ActiveSongIs(song)` / `OwnsStatus(statusId)` / `GaugeAtLeast(field, value)`。注释写明**词汇只列现在用得到的**，别的职业等它的场景来的时候再加。
- [ ] 1.2 世界的条件判定写成**一个纯函数**，返回"满足 / 不满足 + 是哪一条"。`IsReady` 与 `TryUseAction` 共用它，**不允许两处各判一遍**。
- [ ] 1.3 `GaugeAtLeast` 的 `field` 用一个小的封闭枚举指到量谱的读数（`SoulVoice` / `Repertoire` / `SongRemainingMs`），不要用字符串路径。

**验收**：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release --filter "FullyQualifiedName~SimulatedCombatWorld"`——新增用例逐条覆盖四种条件的满足与不满足，以及"失败时指出的是哪一条"。

## 2. 技能表的字段扩展

- [ ] 2.1 `SimulatedActionSpec`（`test/AEAssist4.Simulation/SimulatedActionSpec.cs:23-56`）增加 `Level`（默认 1）、`ReplacementMinLevel`（默认 0 = 无条件）、`Preconditions`（默认 null）。**不改 `Gcd()` / `Ogcd()` / `Item()` 的签名**——声明处用 `with { }` 拼。
- [ ] 2.2 更新类型与默认值那一带的注释：定性从"场景声明的输入表"改成"环境持有的技能表，等价于真机 Lumina 的 Action 表"。默认值那一带的"判据是只影响会不会第二次就绪"那段要复核是否仍成立（新增的 `Level` 不适用那条，见 design 第七节）。
- [ ] 2.3 复核 `RecastOf` / `PerChargeOf` / `Declare` 等既有函数是否仍只依赖固有属性。

**验收**：`dotnet build AEAssist4.sln -c Release` 0 警告 0 错误；既有世界测试全绿（新字段都有默认值，语义不变）。

## 3. 等级：输入与判定

- [ ] 3.1 `IsUnlocked` 与 `IsLevelEnough`（`SimulatedCombatWorld.cs:563-567`）改成"在表里 && `_player.Level >= spec.Level`"。把 `:565-566` 那段"本变更不为了造一条 false 分支就编一个等级出来"的注释**重写**：等级现在是世界本来就持有的字段，接上它不是编数据。
- [ ] 3.2 `ReadActionEntry` 的 `IsUnlocked: true`（`:1172`）换成同一个判定的结果。
- [ ] 3.3 把 `IsReady`（`:581-586`）的合取加上等级——真机的 `IsReady` 是 `GetActionStatus == 0` 的 catch-all，本来就包含"没学会"。
- [ ] 3.4 **三档可分辨**（spec 里的那张表）：不在表里 → `Availability.Unavailable` + `IsUnlocked` null；在表里等级不够 → `Available` + `IsUnlocked = false`；在表里等级够 → `Available` + `IsUnlocked = true`。
- [ ] 3.5 `--level=N` 解析（`test/AEAssist4.Simulator/Program.cs:8-18`），传进 `SimulatorWindow`，再交给 `BardScenarioController`。
- [ ] 3.6 控制器持有这个覆盖值，**在 `ApplyScenarioToWorld`（`BardScenarioController.cs:94-143`）里每次发一次**——`Reset()` 会把玩家打回默认的 90 级，漏了这一处 `--level=50` 会在切场景之后静默变回 90。

**验收**：同上过滤命令——新增用例覆盖"等级低于要求 → 未解锁 + 各就绪读数为假 + 提交被拒"、"提高到要求等级后 → 可用并可提交"、"不在表里的动作报的是 `NotDeclared` 而不是 `Locked`"。另加一条跑 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke --level=50` 退出码 0。

## 4. 替换按等级解析

- [ ] 4.1 `ResolveActionId`（`SimulatedCombatWorld.cs:1012-1035`）在走每条边之前加一句：`ReplacementMinLevel == 0 || _player.Level >= ReplacementMinLevel`。
- [ ] 4.2 `SetReplacement`（`:999-1007`）把最小等级带进来。
- [ ] 4.3 复核防环那条逻辑（`:1020` 一带）在加了等级门之后仍然成立——等级门只改变"这条边走不走"，不改变链的结构。
- [ ] 4.4 决定并写明 `Demo2` 的 `97 → 16495` 这条边是保持无条件还是改成带等级门（`SimulatedActionSpec.cs:120-122`）。**二选一，在注释里写清选了哪个**。

**验收**：同上过滤命令——新增用例覆盖"低等级下解析停在前一个形态"、"高等级下解析成升级形态"、"升级形态在其学会等级以下报未解锁"。

## 5. 前提门控

- [ ] 5.1 `IsReady` 末尾加前提判定（与 3.3 的等级一起）。
- [ ] 5.2 `TryUseAction` 的校验段（`:654-673`）在通用的 `IsReady` **之前**显式判等级与前提，让 `LastFailureReason` 能指名是哪一条。**不要只靠 `IsReady` 返回 false**——那样拒绝原因会是笼统的"不就绪"。
- [ ] 5.3 失败类别沿用既有的 `ActionUseFailureKind`，不新增枚举值（除契约外的类型可以加字段，但优先复用）。

**验收**：同上过滤命令——新增用例覆盖"前提不满足 → `IsUsable` 为假、提交被拒、失败原因指名该前提"、"前提满足且复唱资源都就绪 → 提交成功"。

## 6. 诗人技能表内容

- [ ] 6.1 给 `SimulatedActionSpecs.BardDefaults`（`SimulatedActionSpec.cs:123-167`）那 40 条补上 `Level` 与 `ReplacementMinLevel`，并新增各自的**前置等级形态**条目（如 97 与 16495 两个都进表）。
- [ ] 6.2 补 `Preconditions`：至少覆盖 Pitch Perfect（需要 Minuet 在身）、Refulgent Arrow / Shadowbite（需要 HawksEye）、Apex Arrow（灵声阈值）、Blast Arrow / Resonant Arrow / Radiant Encore（各自的 ready 状态）。
- [ ] 6.3 **逐条对着 ACR 自己的门核**（`src/AEAssist.ACR.Demo/Bard/Resolvers/` 下各规则）：ACR 已经判过的，声明上去是冗余但安全的；ACR 没判的，**如实记录它会不会让某个场景变红**。
- [ ] 6.4 **把发现单列一节写进本变更的 tasks 完成记录**（见 design 第五节的风险）：凡是"某个前提让既有场景变红"的，写清是哪个场景、哪条规则、是 ACR 的假设还是声明写错了。**不要为了让测试继续绿而把前提删掉。**
- [ ] 6.5 数值按 design 第八节的分档标注来源（多源一致 / 单源 / 约定）。**100 级下整套 catalog 必须全部解锁**（可验）；五条替换链的等级门逐条落到表里；残留的约定项在注释里逐个点名。
- [ ] 6.6 顺手把诗人 oGCD 的复唱从"一律 60 秒"的约定值换成查到的真机值（Raging Strikes / Battle Voice / Barrage 120s、Empyreal Arrow 15s、Bloodletter 与 Rain of Death 15s、Sidewinder 60s、Troubadour 90s、Warden's Paean 45s、Radiant Finale 110s）与充能层数（Bloodletter / Rain of Death / Heartbreak Shot 3 层）。**这会改变 `--bard-smoke` 里依赖"恒 60 秒"的场景结果**，按 7.x 的连带改动一并处理。

**验收**：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release --filter "FullyQualifiedName~Bard"` 全绿；新增一条测试"把等级设成 catalog 支持的最高档，catalog 里每个条目都可用"。

## 7. 世界状态初始化面（铺中间态）

- [ ] 7.1 世界加"让某个**已声明**的动作处于复唱中，并指定已过去量"的 setup 方法。已过去量必须能指定——"打完爆发"与"打完爆发 20 秒后"在"哪些技能就绪"上是相反的答案，区分它们全靠这个数。未声明的动作要**报错而不是静默忽略**。
- [ ] 7.2 世界加"让某个道具处于复唱中，并指定已过去量"的 setup 方法。
- [ ] 7.3 setup 面**只在 setup 阶段可用**，与 `DeclareRange` 同一条理由（运行中改状态不是正规路径）。
- [ ] 7.4 注释写清**铺的是状态不是历史**：铺完之后动作提交序号不变、"最近提交过"类读数不为真。把 design 第六节记的那处差异（去抖类规则读不到历史）一并写进注释。

**验收**：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release --filter "FullyQualifiedName~SimulatedCombatWorld"`——新增用例覆盖"把一个动作铺成复唱中、已过去 N 毫秒 → 各就绪读数与剩余量对得上"、"铺完之后动作序号不变"、"未声明的动作铺不进去（报错）"。

## 8. 场景与测试改造

- [ ] 8.1 `BardScenarioController.SpecsFor` 退场（`BardScenarioController.cs:151-152`）；`ApplyScenarioToWorld`（`:94-143`）不再声明规格。
- [ ] 8.2 **新增"开场爆发之后"场景**：用第 7 组的 setup 面把 Raging Strikes / Battle Voice / Barrage / 药水铺成复唱中、歌铺成已生效、灵声铺成某个读数，作为"循环在起手之后怎么走"的验证环境。
- [ ] 8.3 `SimulatorBardScenarioTests` 里钉住场景枚举顺序与数量的断言（`:16-32`）跟着更新。
- [ ] 8.4 `SimulatorBardScenarioTests` 里钉住"`Demo2` 只声明 heavy-shot"的断言按新职责重写。
- [ ] 8.5 场景不能覆盖技能表——**这一条要有一条测试钉住**（跑完 setup 之后技能表条目数不变）。

**验收**：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿；`dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke` 退出码 0；`--combat-smoke` 退出码 0。

## 9. 文档与门禁

- [ ] 9.1 `docs/combat-routine-simulator-fixtures.md`：**按新职责重写"场景 = 世界 setup + 动作规格声明"那一节（`:9-26`）**——这是仓库里唯一详述该模型的地方。新的定性是"场景 = 世界 setup"，规格归技能表；保留"未声明的动作打不出去，这是设计不是 bug"这一段的**精神**（换成"不在技能表里即不可用"），并新增"等级与前提""铺中间态"两节。**"场景声明什么就有什么"那个调试手法要明确写明已退场**，以及替代它的是什么。
- [ ] 9.2 `test/AEAssist4.Simulation/AGENTS.md`：技能表的定性、`Level`/`ReplacementMinLevel`/`Preconditions` 三个字段、条件词汇、setup 面（铺状态不铺历史）、以及"世界代码里不出现具体等级数值"这条边界。
- [ ] 9.3 `test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`：`--level=N`、场景不再声明规格、技能表由环境持有、新场景。
- [ ] 9.4 仓库根 `AGENTS.md` 与 `docs/README.md` 若枚举了命令或模型，一并更新。

**验收**：`openspec validate --all --strict` 退出码 0；`git grep -n "SpecsFor"` 无残留（除文档里明确讲它退场的段落）。

## 10. 全量回归

- [ ] 10.1 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿。
- [ ] 10.2 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke` 退出码 0。
- [ ] 10.3 `dotnet run --project test/AEAssist4.Simulator -c Release -- --combat-smoke` 退出码 0。
- [ ] 10.4 `SimulatorEnvironmentTests` 的三张表未受影响（本变更不碰环境面）。
- [ ] 10.5 日志里 `Framework update ... threw` 与 `OnUpdateFrame error` 均为 0（`Output/<Config>/Simulator/Log/Log-*.log`）。
- [ ] 10.6 第 6.4 节记下的"前提让既有场景变红"的发现，逐条有结论（改了声明 / 记为 ACR 的发现 / 记为待办），**没有一条是靠删前提消掉的**。

**验收**：以上命令全部退出码 0。
