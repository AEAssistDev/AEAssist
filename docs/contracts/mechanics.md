> 回答什么问题 / 读者 / 不回答什么：回答机制 profile 的**机读形状**——`schemaVersion`、`tableHash` 算法、证据等级（`probe` / `code` / `external` / `owner` / `log`）与部署门；读者是改 profile、补证据、接研究口径的人。不回答世界怎么跑（见 [combat-simulation-dynamics](../../openspec/specs/combat-simulation-dynamics/spec.md) 与 `test/AEAssist4.Simulation/`）、不回答职业事实表（见 [brd-facts-v1.md](brd-facts-v1.md)）、不回答读数（见 [ai-acr/readings.md](../ai-acr/readings.md)）。

> 版本：**v3 已实装**。`MechanicsProfileManifest.CurrentSchemaVersion = 3`，profile 必带 `facts` 段（`factsHash` 必须等于 `GeneratedFacts.FactsHash`）；`EvidenceKinds` 含 `probe|code|external|owner|log`；`owner` / `log` 的校验（claim 前缀、`n ≥ 10`、部署门）在 `Load`/`Parse` 里。`owner` 只替代 `probe` 的证明力，**不能替代 B6 的保真度**（日志动作重放逐事件对账）。2026-10-26（B7）起唯一 profile `brd-research-7x-l100` 为 **`deployable=true`**：`unresolved=[]`，证据 6 条 `owner` + 3 条 `log`、0 条 `probe`（本机无真机探针）；B6 是「实测 − 2 pp」的棘轮，读数与残差归因见 [brd-fidelity-v1.md](brd-fidelity-v1.md)。

# 机制 profile 契约（mechanics v2）

`test/AEAssist4.Simulation/Profiles/brd-research-7x-l100.json` 是**研究口径的机读摘要**：
它说"这份研究对应哪张技能表、依据是什么、还有哪些机制没确认"。

它**不是运行时真相**：技能表仍然是 `SimulatedActionSpecs.BardDefaults`（`test/AEAssist4.Simulation/SimulatedActionSpec.cs:215`），
世界照表跑；profile 只引用它、记录证据与未确认项，不改任何机制数值。

## 类型与文件

| 路径 | 类型 | 作用 |
|---|---|---|
| `test/AEAssist4.Simulation/Profiles/MechanicsProfileManifest.cs` | `MechanicsProfileManifest` | `Load`/`Parse` + 校验 + `RequireDeployable` |
| `test/AEAssist4.Simulation/Profiles/MechanicsProfileHash.cs` | `MechanicsProfileHash` | 对技能表算规范 SHA-256 |
| `test/AEAssist4.Simulation/Profiles/ProfileNotCalibratedException.cs` | `ProfileNotCalibratedException` | 不可部署/哈希不匹配的唯一失败类型 |
| `test/AEAssist4.Simulation/Profiles/MechanicsEvidence.cs` | `MechanicsEvidence` | 一条依据（`probe`/`code`/`external`/`owner`/`log`） |
| `test/AEAssist4.Simulation/Profiles/MechanicsUnresolved.cs` | `MechanicsUnresolved` | 一条未确认机制 |
| `test/AEAssist4.Simulation/Profiles/brd-research-7x-l100.json` | 数据 | 诗人 7.x 满级研究口径 |

## JSON 字段

| 字段 | 类型 | 约束 |
|---|---|---|
| `id` | string | 非空、稳定；报告的 `profileId` 用它 |
| `title` | string | 可选，仅人读；出现时必须是字符串，内容不参与校验 |
| `schemaVersion` | int | 必须等于 `MechanicsProfileManifest.CurrentSchemaVersion`（当前 3） |
| `tableHash` | string | 64 位十六进制，`MechanicsProfileHash.Compute` 的输出 |
| `facts` | object | 必填；`factsHash` 必须等于 `GeneratedFacts.FactsHash`，另报 `actions` / `statuses` 计数 |
| `deployable` | bool | `true` 时 `unresolved` 必须为空 |
| `evidence[]` | object[] | 至少一条；每条 `kind` ∈ `probe|code|external|owner|log`，`reference`、`claim` 非空 |
| `unresolved[]` | object[] | `deployable=false` 时至少一条；每条 `id` 唯一，`question`/`currentDefault`/`probe` 非空 |

`unresolved.currentDefault` 写**模拟器当前实际在跑什么**（含 `文件:行号`），不写"应该是"。
`unresolved.probe` 写回答它需要的 `WORLD` 行或实验；确实不可探测的写 `none` 并说明原因
（例如 `auto-attack-excluded` 是 owner 的取舍）。

## 证据等级（v2）

| `kind` | 含义 | 约束 |
|---|---|---|
| `probe` | 真机 `WORLD` 探针实测 | `reference` 写日志 / 提交；可单独支持 `deployable` |
| `code` | 代码或技能表里的事实 | `reference` 写 `文件:行号` 或符号 |
| `external` | 外部研究 / 攻略 / 数据站 | 约束力低于 `owner` 与 `probe`，只能当假设 |
| `owner` | 项目 owner 的机制裁决：**约束力高于 `external`，不等于真机实测** | `claim` 必须以 `owner:` 开头；**必须与至少一条 `log` 同时存在**才能支持 `deployable`（已实装校验） |
| `log` | 缓存日志复核（不是实时探针） | `reference` 写缓存路径与样本数（形如 `artifacts/fflogs/...` + `n=20`）；**样本数 `n ≥ 10`**（与 A6 同口径） |

**部署门（v2）**：

```
deployable = (unresolved 为空) ∧ ( ≥1 probe ∨ (≥1 owner ∧ ≥1 log) )
```

`owner` 只在同时存在至少一条 `log` 时支持 `deployable`；`log` 的 `n < 10` 不能当证据。`owner` 不能替代保真度测量。

`owner` / `log` 的校验在 `MechanicsProfileManifest.Parse`：`EvidenceKinds` 加这两个值、`CurrentSchemaVersion = 3`，并校验 claim 前缀、`log` 的样本数与 `facts.factsHash == GeneratedFacts.FactsHash`。

## owner 裁决（当前研究 profile）

| id | 裁决 |
|---|---|
| `dot-tick-phase` | 所有 DoT 共用一个以 Reset 为锚的 3 s 全局跳时钟；刷新不重相位。 |
| `cast-end-application` | 效果在提交路径结算；诗人没有读条动作，因此读条结束结算不可观测。 |
| `self-buff-ordering` | 自身 buff 或量谱变化先于同一动作的直伤落地。 |
| `auto-attack-excluded` | 两侧都不建模自动攻击，也不进入任何计分。 |
| `song-judgement-count` | 45 s 歌曲判 14 次 Repertoire（43 s 切歌 14 次、34 s 军神 11 次），首次在 3 s；45.0 s 到期本身不判；时钟是歌曲自己的 3 s 钟，`SetSong` 重置。 |
| `input-queue-depth` | 不模拟客户端输入队列；宿主队列窗 500 ms（`CombatScheduler.ActionQueueWindowMs`），决策至少在 GCD 就绪前 200 ms 备好，目标 300 ms。 |

## 校验（`Load`/`Parse` 必抛，不返回半份清单）

- JSON 非法、根不是对象、缺字段、类型不对 → `ProfileNotCalibratedException`。
- `schemaVersion` 不匹配 → 抛；**不做兼容猜测**。
- **v2**：`kind=owner` 的 `claim` 不以 `owner:` 开头 → 抛；`kind=log` 的 `reference` 不写样本数（形如 `n=<整数>`）或 `n < 10` → 抛。
- `tableHash` 不是 64 位十六进制 → 抛。
- 没有 `evidence`（字段缺失或空数组）→ 抛。"没有依据的 profile 什么也证明不了"。
- `deployable=true` 但不满足 v2 部署门 `(≥1 probe) ∨ (≥1 owner ∧ ≥1 log)` → 抛。外部资料按定义是假设，不能单独把 profile 抬成可部署。
- `deployable=true` 但 `unresolved` 非空 → 抛。
- `deployable=false` 但 `unresolved` 为空 → 抛（必须说清为什么不能部署）。
- `unresolved` 的 `id` 重复 → 抛。

## tableHash 算法

1. 把技能表按 `ActionId`（同 id 再按 `CanonicalId`）排序——**动作的声明顺序不影响哈希**；
   一条动作**内部**的列表（前提/状态/量谱效果/消耗）按声明顺序参与，改顺序会改哈希（这是有意的：
   顺序可能影响结算，宁可让人重算一次）。
2. 写成固定顺序的 canonical JSON：浮点写 IEEE 位模式（`BitConverter.SingleToInt32Bits` 的 `X8`），
   整数一律按 `InvariantCulture` 格式化（`sv-SE` 的负号是 U+2212，按当前文化写会让同一张表算出两个哈希），
   枚举写底层值，可空复唱组写 `-1`。
3. 覆盖字段：`ActionId`、`CanonicalId`、`Kind`、`RecastMs`、`Charges`、`RangeYalms`、`ResourceCost`、
   `ReplacementInto`、`CastMs`、`AnimationLockMs`、`RecastGroup`、`Level`、`ReplacementMinLevel`、`Potency`，
   以及 `Preconditions`、`AppliedStatuses`（含条件/DoT 威力/节拍/挂载方/`RefreshOnly`）、
   `GaugeEffects`（含条件）、`ConsumedStatuses`。
4. 对 UTF-8 字节取 SHA-256，输出小写十六进制。

**不覆盖**：世界的实现（`Advance` 顺序、快照时机、伤害公式），以及辅助表
（`BardGaugeRules`、`BardDamageModifiers`、`BardRateModifiers`、`BardPotencyScalings`、
`BardLinearPotencyScalings`、`BardHitScalings`）。那些由测试（`SimulatedBardEffectDataTests` 等）
与真机 probe 负责；profile 的 `unresolved` 是它们的已知缺口清单。哈希只回答"profile 描述的
这张动作表还是不是代码里这张表"。

## 两个哈希的分工（不得都自称"机制哈希"）

仓库里有两个各管一件事的哈希，它们的覆盖范围**故意不同**，读任何一处结论前先确认是哪一份：

| 哈希 | 计算处 | 覆盖 | 回答的问题 | 不覆盖 |
|---|---|---|---|---|
| `tableHash` | `MechanicsProfileHash.Compute` | 技能表与生成事实表（上面第 3 条列的全字段） | "这份 profile JSON 描述的动作表，还是不是代码里这张表" | 世界实现、量谱规则、结算顺序 |
| `ModelHash` | `BardModelHash.Compute` | 动作表的规划侧投影 + `GeneratedFacts.Gauge` 全部量谱数值 + `PlanEventOrder.KindsInOrder` 的结算序 | "规划器的机制模型变了吗（于是缓存与旧方案必须作废）" | 世界实现、伤害公式、辅助表 |

两者的关系是**部分重叠、互不替代**：`tableHash` 是 profile 的部署门（JSON 与代码对不对得上），
`ModelHash` 是规划器的缓存键分量（模型换没换）。改动作表通常两个哈希都会变，但**改量谱规则或结算顺序
只会动 `ModelHash`**——那正是 `MechanicsProfileHash` 声明不覆盖的那两类，
也是计划 §6.1「机制事实、动态规则和结算顺序均应进入 model hash」的落点。
`ModelHash` 折叠进 `PlanStateVersions.ModelVersion` 的路径见 `planner-v1.md`「状态」一节。

改技能表（加/删动作、改复唱/等级/威力/前提/状态/量谱效果）之后必须重算并更新 JSON，
否则 `MechanicsProfileManifestTests.TheTableHashMatchesTheDeclaredActionTable` 会红。

## 部署门

```csharp
manifest.RequireDeployable(MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults), allowResearch);
```

| 情况 | 结果 |
|---|---|
| 哈希不匹配 | **抛**，`allowResearch` 也不放行 |
| `deployable=true` | 放行 |
| `deployable=false` + `allowResearch=true` | 放行（研究模式） |
| `deployable=false` + `allowResearch=false` | 抛，消息里列出全部 `unresolved.id` |

训练器（`tools/AEAssist4.BardAI.Trainer`）：

- `TrainingWorld.Configure(options.AllowResearch)` 在 `Program.Main` 启动时调用一次：打印
  `mechanics profile: <id> deployable=<bool> unresolved=<n> tableHash=<hash>`，再核一遍；
- `TrainingWorld.Create` 每次建世界都再核（唯一入口，绕不过去）；
- CLI 开关是 `--allow-research`。当前唯一 profile 自 2026-10-26（B7）起是 `deployable=true`，
  默认路径不再要求它；研究口径的 profile 仍然要求显式带上（测试用合成 profile 钉住这条）；
- 失败一律走 `ProfileNotCalibratedException`（含读不到文件）：训练器打印一行原因并以**退出码 2** 结束，
  不打栈。`--help` 在解析参数之前处理，坏参数同样是退出码 2。

## 未确认项怎么消掉

1. 真机 `WORLD` 探针回答（字段表见 `docs/world-probe.md`）。
2. 按实测改世界/默认值，并补测试钉住新语义。
3. 改 profile：删掉对应 `unresolved`，补一条 `kind=probe` 的 `evidence`（引用日志/提交）；
   没有真机探针时，owner 裁决用 `kind=owner`（`claim` 以 `owner:` 开头）、缓存日志复核用 `kind=log`
   （`reference` 写缓存路径 + 样本数）——两者都不能把 profile 单独抬成 `deployable`。
   重算 `tableHash`。
4. `unresolved` 清空后才允许 `deployable=true`；跑 `--ai-run` 与 `--combat-run` 确认基线不变
   （本机没有窗口 / OpenGL 上下文，`--ai-run` 会卡在 `WORLD tick t=0`：B7 的这一步在有真机的机器上补，
   记录见计划 B7 的状态行）。

**在消掉之前**：不得把未确认项写进测试当"真机语义"，不得据此改默认值。

## 不做什么

- 不引入 Python/PyTorch：这些是纯 C# 值类型 + `System.Text.Json` + `System.Security.Cryptography`。
- 不替代测试：profile 只记录"已知/未知"，行为仍由测试与世界代码钉住。
- 不阻止研究：只是要求显式开关，避免"研究口径被当成生产口径"静默发生。
