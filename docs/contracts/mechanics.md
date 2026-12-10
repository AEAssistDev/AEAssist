# 机制 Profile 契约（mechanics v3）

`acr/config/profiles/brd-research-7x-l100.json` 是诗人 7.x 满级研究口径的机读清单，用于声明所对应的技能表哈希、生成事实表哈希、标定依据与未确认项。运行时技能表仍是 `BardActionTable.BardDefaults`（`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs`）；profile 只做校验与门禁，不修改任何机制数值。

相关文档：模拟动力学见 [combat-simulation-dynamics](../../openspec/specs/combat-simulation-dynamics/spec.md)，诗人事实表见 [brd-facts-v1.md](../../acr/docs/contracts/brd-facts-v1.md)，保真度读数与门槛见 [brd-fidelity-v1.md](../../acr/docs/contracts/brd-fidelity-v1.md)。

## 类型与文件

| 路径 | 类型 | 职责 |
|---|---|---|
| `acr/tools/AEAssist4.CombatRoutine.Training/Profiles/MechanicsProfileManifest.cs` | `MechanicsProfileManifest` | `Load`/`Parse`、schema v3 与证据校验、`RequireDeployable`（`CurrentSchemaVersion = 3`） |
| `acr/tools/AEAssist4.CombatRoutine.Training/Profiles/MechanicsProfileHash.cs` | `MechanicsProfileHash` | 对动作表计算规范 SHA-256（`MechanicsProfileHash.Compute`） |
| `test/AEAssist4.Simulation/Profiles/ProfileNotCalibratedException.cs` | `ProfileNotCalibratedException` | 解析失败、不可部署或哈希不匹配的唯一异常类型 |
| `test/AEAssist4.Simulation/Profiles/MechanicsEvidence.cs` | `MechanicsEvidence` | 单条依据（`kind` / `reference` / `claim`） |
| `test/AEAssist4.Simulation/Profiles/MechanicsUnresolved.cs` | `MechanicsUnresolved` | 单条未确认机制（`id` / `question` / `currentDefault` / `probe`） |
| `acr/config/profiles/brd-research-7x-l100.json` | 数据 | 诗人 7.x 满级 profile（`deployable=true`、`unresolved=[]`） |
| `acr/tools/AEAssist4.BardAI.Trainer/TrainingWorld.cs` | `TrainingWorld` | 训练器构建世界时统一执行 profile 校验与部署门 |

## JSON 字段

| 字段 | 类型 | 约束 |
|---|---|---|
| `id` | string | 非空稳定标识 |
| `title` | string | 可选，仅人读；存在时必须为字符串 |
| `schemaVersion` | int | 必须等于 `MechanicsProfileManifest.CurrentSchemaVersion`（`3`） |
| `tableHash` | string | 64 位小写十六进制，`MechanicsProfileHash.Compute` 输出 |
| `facts` | object | 必填；含 `factsHash`（调用方传入 `expectedFactsHash` 时严格比对）、`actions`、`statuses` |
| `deployable` | bool | `true` 时 `unresolved` 必须为空；`false` 时 `unresolved` 非空 |
| `evidence[]` | object[] | 至少 1 条；`kind` ∈ `probe\|code\|external\|owner\|log`，`reference` 与 `claim` 非空 |
| `unresolved[]` | object[] | 每条 `id` 唯一；`question`、`currentDefault`（写当前代码实际行为及位置）、`probe`（所需探针或 `none`）非空 |

## 证据等级与部署门

| `kind` | 含义 | 校验约束 |
|---|---|---|
| `probe` | 真机 `WORLD` 探针实测 | `reference` 写日志或提交；可单独满足部署门 |
| `code` | 代码或技能表事实 | `reference` 写 `文件:行号` 或符号 |
| `external` | 外部资料或攻略 | 仅作假设，不能单独支持 `deployable` |
| `owner` | 项目 owner 机制裁决 | `claim` 必须以 `owner:` 开头；须与至少 1 条 `log` 同时存在方可支持 `deployable` |
| `log` | 缓存日志复核 | `reference` 必须含 `n=<整数>` 且 `n ≥ 10` |

部署门公式：

```text
deployable = (unresolved 为空) ∧ ( (≥1 probe) ∨ (≥1 owner ∧ ≥1 log) )
```

`owner` 裁决仅替代 `probe` 的机制证明力，不替代动作重放保真度门禁。

### 当前 profile 的 owner 裁决

| id | 裁决内容 |
|---|---|
| `dot-tick-phase` | 所有 DoT 共用以 `Reset` 为锚的 3 s 全局跳时钟，刷新不重相位。 |
| `cast-end-application` | 效果在提交路径结算；诗人无读条动作，读条结束结算不可观测。 |
| `self-buff-ordering` | 自身 buff 或量谱变化先于同一动作的直伤落地。 |
| `auto-attack-excluded` | 模拟世界与计分均不建模自动攻击。 |
| `song-judgement-count` | 45 s 歌曲判 14 次诗心（43 s 切歌 14 次、34 s 军神 11 次），首次在 3 s，45.0 s 到期不判；时钟归歌曲自身并在 `SetSong` 重置。 |
| `input-queue-depth` | 不模拟客户端输入队列；宿主队列窗 500 ms（`CombatScheduler.ActionQueueWindowMs`），决策至少在 GCD 就绪前 200 ms 备好，目标 300 ms。 |

## 解析校验规则

`MechanicsProfileManifest.Load` / `Parse` 出现任一问题立即抛 `ProfileNotCalibratedException`，不返回部分清单：

- 文件不可读、JSON 非法、根非对象、缺少必填字段或类型错误；
- `schemaVersion != 3`；
- `tableHash` 非 64 位十六进制；
- 调用方传入 `expectedFactsHash` 且与 `facts.factsHash` 不匹配（`TrainingWorld` 传入 `BardJobPack.FactsHashValue`）；
- `evidence` 为空，`kind` 不在枚举内，`owner` 的 `claim` 不以 `owner:` 开头，或 `log` 的 `reference` 缺少 `n ≥ 10`；
- `deployable=true` 但不满足部署门或 `unresolved` 非空；
- `deployable=false` 但 `unresolved` 为空；
- `unresolved` 中存在重复 `id`。

## `tableHash` 算法

`MechanicsProfileHash.Compute(specs)` 对 `IReadOnlyList<SimulatedActionSpec>` 执行规范序列化后取 UTF-8 SHA-256（小写 64 位十六进制）：

1. **排序**：按 `(ActionId, CanonicalId)` 升序排列（动作声明顺序不影响哈希）；动作内部的条件、状态、量谱效果、消耗列表保留声明顺序。
2. **数值规范**：整数按 `InvariantCulture` 格式化；浮点先将 `-0f` 归一为 `+0f`，再按 `BitConverter.SingleToInt32Bits` 写为 8 位十六进制 `X8`；枚举写底层整数；可空 `RecastGroup` 为 `null` 时写 `-1`。
3. **覆盖字段**：`ActionId`、`CanonicalId`、`Kind`、`RecastMs`、`Charges`、`RangeYalms`、`ResourceCost`、`ReplacementInto`、`CastMs`、`AnimationLockMs`、`RecastGroup`、`Level`、`ReplacementMinLevel`、`Potency`、`Preconditions`、`AppliedStatuses`（不含脚本路由标签 `Proc`）、`GaugeEffects`（含条件及 `SuppressRecastAdvance`）、`ConsumedStatuses`、`ConsumeOnlyFirstAvailableStatus`，以及非默认值时的 `AoeConeHalfAngleRadians` 与 `AoeAppliesTargetStatuses`。
4. **不覆盖范围**：模拟世界实现（`Advance` 顺序、快照时机、伤害公式）及辅助表（`BardGaugeRules`、`BardDamageModifiers`、`BardRateModifiers`、`BardPotencyScalings`、`BardLinearPotencyScalings`、`BardHitScalings`）。

修改技能表后须同步重算 `tableHash` 并更新 JSON，由 `MechanicsProfileManifestTests.TheTableHashMatchesTheDeclaredActionTable` 验证。

## `tableHash` 与 `ModelHash` 分工

| 哈希 | 计算处 | 覆盖内容 | 用途 |
|---|---|---|---|
| `tableHash` | `MechanicsProfileHash.Compute` | 动作表规范全字段（SHA-256，64 位 hex） | 校验 profile JSON 与当前动作表一致（部署门） |
| `ModelHash` | `BardModelHash.Compute` | 规划侧动作表 `BardKernelActionTable.Actions` + `GeneratedFacts.Gauge` 全量谱参数 + `PlanEventOrder.KindsInOrder` 结算序（FNV-1a 64 位） | 折入 `PlanStateVersions.ModelVersion`，校验规划模型变更并作废缓存（见 `planner-v1.md`「状态」） |

## 部署门执行

```csharp
manifest.RequireDeployable(MechanicsProfileHash.Compute(BardActionTable.BardDefaults), allowResearch);
```

| 条件 | 结果 |
|---|---|
| `tableHash` 不匹配 | 抛 `ProfileNotCalibratedException`（`allowResearch=true` 亦拒绝） |
| `deployable=true` | 放行 |
| `deployable=false` 且 `allowResearch=true` | 放行（研究模式） |
| `deployable=false` 且 `allowResearch=false` | 抛异常并列出全部 `unresolved.id` |

训练器（`acr/tools/AEAssist4.BardAI.Trainer`）在启动时调用 `TrainingWorld.Configure(options.AllowResearch)` 打印 `mechanics profile: <id> deployable=<bool> unresolved=<n> tableHash=<hash>` 并校验，每次 `TrainingWorld.Create` 再次校验；研究模式开关为 `--allow-research`；校验失败以退出码 `2` 终止。

## 消除未确认项流程

1. 经真机 `WORLD` 探针（见 [world-probe.md](../world-probe.md)）或 `owner` + `log`（`n ≥ 10`）确认语义；
2. 更新模拟世界与测试；
3. 更新 `acr/config/profiles/brd-research-7x-l100.json`：移除对应 `unresolved`、补充 `evidence`、重算 `tableHash` 与 `facts.factsHash`；
4. `unresolved` 清空且满足部署门时置 `deployable=true`，运行基线回归验证。
