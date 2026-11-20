> 回答什么问题 / 读者 / 不回答什么：回答「动作 / 状态 / 量谱事实」的**机读形状**——`facts.json` 的字段、每个字段的出处与证据等级、`factsHash` 的规范 JSON 与 SHA-256 规则，以及它落地成包内 `BardJobFacts` / `Generated/Facts.g.cs` 之后与动作表的差异；读者是写数据管道、生成器与重放工程的人。不回答价格、不回答门槛（见 `brd-thresholds-v1.md`）、不回答机制裁决的执行顺序（见 [mechanics.md](../../../docs/contracts/mechanics.md) 与 `ai-acr/evaluation.md`）。

> 状态：**B5 已落地（生成 + 对账，不换表）**。`schema = "brd-facts-v1"`、`version = 1`；`facts.json` 由 `facts-export` 生成，`Facts.g.cs` 由 Codegen 写进诗人职业包；`BardActionTable` 仍是手写的动作表，整表替换留给 X3。字段名以本文件为准。

> 位置：**本文件在 ACR 半边**。它描述的事实住在 `acr/src/AEAssist4.JobPack.Bard/` 与 `acr/src/AEAssist4.JobPack.Machinist/` 两个职业包里，宿主的 `AEAssist4.CombatRoutine.JobFacts` 工程已经不存在；导出（Trainer 的 `facts-export`）与机读生成器（`acr/tools/AEAssist4.JobFacts.Codegen`）也在本半边，所以这是一份 ACR 自己闭环的契约，宿主只从包里读运行时形状。

# 产物与输入根（B5）

| 产物 / 输入 | 路径 |
|---|---|
| `facts.json`（B5 产物） | `artifacts/codegen/facts.json` |
| `prices.json`（B5 产物） | `artifacts/codegen/prices.json` |
| `thresholds-*.json`（A6 已落） | `acr/config/thresholds-*.json`（ACR 半边） |

`Codegen --verify` 默认只看 `artifacts/codegen`；B5 之后必须显式传 `--in=`（或给 Codegen 加多根参数）同时覆盖 `config/` 与 `artifacts/codegen/`，不许让 CI 永远在空输入上打转。门槛文件随 ACR 半边迁到 `acr/config/`，宿主侧不再保留。

# 一句话

事实层回答「游戏怎么算」：每条动作的 id / 复唱 / 充能 / 范围 / 威力 / 状态 id / 前提 / 量谱效果，与状态时长、DoT 跳伤、歌与资源上限。它**只记录事实**，不记录策略偏好；价格与门槛是另外两层。

# 事实源范围（不是全世界的事实）

`facts.json` 是 **动作 / 状态 / 量谱** 的事实源。世界还有六张表**仍归代码**，B5 不搬、facts 不复制：

| 表 | 仍归谁 | 典型内容（漏搬会静默丢掉的值） |
|---|---|---|
| `BardPotencyScalings` | `SimulatedActionSpec.cs` | 完美音调 100/220/360、影噬箭 200/300、返场余音 700/800/1100 |
| `BardLinearPotencyScalings` | 同上 | 绝峰箭 20→140、每 +1 点 +7、100→700 |
| `BardHitScalings` | 同上 | 纷乱箭让下一发单体武器技能打 3 段 |
| `BardDamageModifiers` | 同上 | 猛者 +15 %、光明神 +2 %/层、贤者 +1 %、药水 ×1.10 |
| `BardRateModifiers` | 同上 | 放浪神暴击 +2 %、军神直击 +3 %、战斗之声直击 +20 % |
| `BardGaugeRules` | 同上 | 当前为空；加规则时仍归代码 |

**B5 只搬动作 / 状态 / 量谱这一层**；上表是「B5 不要搬」的明确边界，不是待办。

# 文件与形状

> 下面的行**仅示形状**（`heavy-shot` 的 id / 威力 / 状态按 `SimulatedActionSpec` 的真实行取，其余字段不代表完整真实行）。

```json
{
  "schema": "brd-facts-v1",
  "version": 1,
  "gameVersion": "7.5",
  "factsHash": "0123…（64 位小写十六进制）",
  "actions": [
    {
      "id": 97,
      "canonicalId": 0,
      "key": "heavy-shot",
      "kind": "gcd",
      "potency": 160,
      "recastMs": 2500,
      "charges": 1,
      "rangeYalms": 25,
      "resourceCost": 0,
      "replacementInto": 0,
      "replacementMinLevel": 0,
      "castMs": 0,
      "animationLockMs": 600,
      "recastGroup": 57,
      "level": 1,
      "preconditions": [],
      "appliedStatuses": [
        {
          "statusId": 3861,
          "durationMs": 30000,
          "stacks": 1,
          "canDispel": false,
          "potencyPerTick": 0,
          "tickIntervalMs": 3000,
          "procPermille": 200,
          "side": "self",
          "stacksFromGauge": "none",
          "refreshOnly": false,
          "proc": "hawks-eye",
          "condition": null
        }
      ],
      "gaugeEffects": [],
      "consumedStatuses": []
    }
  ],
  "statuses": [
    {
      "id": 1200,
      "key": "caustic-bite",
      "durationMs": 45000,
      "potencyPerTick": 20,
      "tickIntervalMs": 3000
    }
  ],
  "gauge": {
    "songDurationMs": 45000,
    "songCycleMs": 120000,
    "dotTickMs": 3000,
    "dotDurationMs": 45000,
    "soulVoiceMax": 100,
    "repertoireMax": { "magesBallad": 0, "armysPaeon": 4, "wanderersMinuet": 3 },
    "songProcPerTick": 0.8
  },
  "evidence": [
    { "area": "actions", "kind": "exact(cast)", "reference": "artifacts/fflogs/reference/**", "samples": 20 }
  ]
}
```

# `actions[]`

顺序 = 按 `id` 升序、同 id 再按 `canonicalId` 升序（**声明顺序不影响哈希**）。

| 字段 | 类型 | 含义 | 出处 / 证据 |
|---|---|---|---|
| `id` | uint | 动作 id | 日志 `cast.ability.guid` / 技能表（`exact(cast)`） |
| `canonicalId` | uint | 等级替换后的 canonical id；0 = 自己 | `SimulatedActionSpec.CanonicalId`（`exact(cast)`） |
| `key` | string | 动作键（`BardActions` 的 `Key`，例如 `empyreal-arrow`） | 技能表（`code`） |
| `kind` | string | `gcd` / `ogcd` / `item` / `potion` | `SimulatedActionKind` 的四个值（`code`） |
| `potency` | number | 100 级口径的单发威力；0 = 不造成伤害 | 技能表 / 日志伤害（`exact(cast)`） |
| `recastMs` | number | **单层**基础复唱（不含技能速度 / 诗心加速） | `BardJobFacts.GcdSlotMs` / `SimulatedActionSpec.RecastMs`（`exact(cast)`） |
| `charges` | int | 满充能层数；无充能动作是 1 | `SimulatedActionSpec.Charges`（`exact(cast)`） |
| `rangeYalms` | number | 射程（雅尔姆） | `SimulatedActionSpec.RangeYalms`（`code`） |
| `resourceCost` | uint | 魔力消耗 | `SimulatedActionSpec.ResourceCost`（`code`） |
| `replacementInto` | uint | 单步替换目标 id；0 = 不替换 | `SimulatedActionSpec.ReplacementInto`（`exact(cast)`） |
| `replacementMinLevel` | int | 替换边生效的最低等级；0 = 无条件 | `SimulatedActionSpec.ReplacementMinLevel`（`code`） |
| `castMs` | long | 咏唱时长；瞬发 0 | `SimulatedActionSpec.CastMs`（`exact(cast)`） |
| `animationLockMs` | number | 动画锁 | 真机 `WORLD lock` 探针（`probe`；`docs/world-probe.md`） |
| `recastGroup` | int | 复唱组下标；-1 = 独占一组 | 真机 / 技能表（`code` / `probe`） |
| `level` | int | 学会等级 | 技能表（`code`） |
| `preconditions[]` | object[] | 可用性前提（见下「条件」） | 技能表（`code`） |
| `appliedStatuses[]` | object[] | 成功时挂的状态（见下） | `SimulatedAppliedStatus`（`exact(buff)`） |
| `gaugeEffects[]` | object[] | 成功时的量谱变更（见下） | `SimulatedGaugeEffect`（`exact(gauge)`） |
| `consumedStatuses[]` | uint[] | 成功时从自己身上移除的状态 id | `SimulatedActionSpec.ConsumedStatuses`（`exact(buff)`） |

## `appliedStatuses[]`（每次施加的属性）

| 字段 | 类型 | 含义 |
|---|---|---|
| `statusId` | uint | 状态 id（`SimulatedAppliedStatus.StatusId`） |
| `durationMs` | long | 时长 |
| `stacks` | int | 层数；`stacksFromGauge` 非 `none` 时不用它 |
| `canDispel` | bool | 是否可驱散（`SimulatedAppliedStatus` 从不设置，当前全 false） |
| `potencyPerTick` | number | DoT 每跳威力；0 = 不跳伤害 |
| `tickIntervalMs` | long | DoT 跳伤间隔；只有 `potencyPerTick > 0` 时生效 |
| `procPermille` | int | proc 判定概率（千分比）：0 = 不参与采样、1000 = 必挂、350 = 35 % |
| `side` | string | `target` / `self`（`SimulatedStatusSide`） |
| `stacksFromGauge` | string | `none` 或量谱字段名（词汇见下） |
| `refreshOnly` | bool | 只在状态已挂着时刷新（铁颚式「只续已有」） |
| `proc` | string | `none` / `hawks-eye`（`SimulatedProcKind`） |
| `condition` | object? | 施加条件；null = 无条件 |

**这些是「每次施加」的属性**：同一个状态 id 1200 可以由 `iron-jaws` 以 `refreshOnly=true` 施加、由 `caustic-bite` 以 `refreshOnly=false` 施加；`side` / `proc` / `procPermille` 同理。所以它们只出现在动作的 `appliedStatuses[]` 里。

## `statuses[]`（状态本身的全局表）

| 字段 | 类型 | 含义 |
|---|---|---|
| `id` | uint | 状态 id（与 `appliedStatuses[].statusId` 对应） |
| `key` | string | 稳定键（例如 `caustic-bite`） |
| `durationMs` | long | 基础时长 |
| `potencyPerTick` | number | DoT 每跳威力；0 = 纯 buff/debuff |
| `tickIntervalMs` | long | DoT 跳伤间隔 |

`statuses[]` **不写** `side` / `proc` / `procPermille` / `refreshOnly` / `condition` / `canDispel`——它们是每次施加的事（见上）。状态时长与跳伤只在这里定义一次，动作行不重复写。

## `preconditions[]` / `condition`

| 字段 | 类型 | 含义 |
|---|---|---|
| `kind` | string | `owns-status` / `owns-any-status` / `owns-status-with-stacks` / `gauge-at-least` / `gauge-equals` / `gauge-not-equals` |
| `statusId` | uint | 状态条件用；否则 0 |
| `secondStatusId` | uint | `owns-any-status` 的第二个 id；否则 0 |
| `field` | string | 量谱条件用；否则 `none` |
| `value` | int | 阈值 / 被比较值 / 层数 |

条件词汇与世界的 `SimulatedSkillCondition` / `ConditionMet` 同一份；**不**在 facts 里写表达式树。

## `gaugeEffects[]`（成功时改量谱）

字段对齐 `SimulatedGaugeEffect(Kind, Field, Value, Delta, DurationMs)` + `Condition`：

| 字段 | 类型 | 含义 |
|---|---|---|
| `kind` | string | `set` / `add` / `clear-codas`（`SimulatedGaugeEffectKind`） |
| `field` | string | `active-song` / `soul-voice` / `repertoire` / `song-remaining-ms` / `coda-count` / `none` |
| `value` | int | `set` 用的值；歌用 `BardSong` 枚举值（贤者 1 / 军神 2 / 放浪神 3） |
| `delta` | int | `add` 用的增量（负数是消耗） |
| `durationMs` | long | `set` 的持续时间；0 = 不过期 |
| `condition` | object? | 这条效果自己的条件；null = 无条件 |

`BardDefaults` 里的实际用法（三首战歌 + 四个动作）：

| 动作 | `kind` | `field` | `value` / `delta` | `durationMs` | `condition` |
|---|---|---|---|---|---|
| `mages-ballad` | `set` | `active-song` | 1 | 45000 | null |
| `armys-paeon` | `set` | `active-song` | 2 | 45000 | null |
| `wanderers-minuet` | `set` | `active-song` | 3 | 45000 | null |
| `apex-arrow` | `add` | `soul-voice` | -100 | 0 | null |
| `pitch-perfect` | `add` | `repertoire` | -4 | 0 | null |
| `empyreal-arrow` | `add` | `repertoire` | +1 | 0 | `song-active` |
| `radiant-finale` | `clear-codas` | `none` | 0 | 0 | null |

这些语义进 `factsHash`；B5 生成 `Facts.g.cs` 时按同一张表写。

## `gauge`

| 字段 | 类型 | 含义 | 出处 |
|---|---|---|---|
| `songDurationMs` | long | 一首歌的自然时长（45 000） | `BardJobFacts.SongDurationMs`（`exact(buff)`） |
| `songCycleMs` | long | 歌的 recast（120 000） | `BardJobFacts.SongCycleMs`（`exact(buff)`） |
| `dotTickMs` | long | DoT 全局跳伤间隔（3 000） | `BardJobFacts.DotTickMs`（`exact(gauge)`） |
| `dotDurationMs` | long | 一条 DoT 的时长（45 000） | `BardJobFacts.DotDurationMs`（`exact(buff)`） |
| `soulVoiceMax` | int | 灵魂之声上限（100） | `BardGaugeModel`（`exact(gauge)`） |
| `repertoireMax` | object | 三首歌各自的诗心上限：**贤者 0** / 军神 4 / 放浪神 3 | `BardGaugeModel.MaxRepertoireFor`（`exact(gauge)`） |
| `songProcPerTick` | number | 每 3 秒诗心判定的**概率**（0.8） | `BardGaugeFacts.ProcPermille / 1_000`（`exact(gauge)`）；R1.2 起世界按独立伯努利采样 |

**贤者（MagesBallad）是 0，不是 3**：`BardGaugeModel` 的诗心上限是 `ArmysPaeon => 4 / WanderersMinuet => 3 / _ => 0`，注释明确「贤者不显示层数」；贤者的诗心效果是**即时把碎心箭 / 死亡箭雨那一组复唱减 7 500 ms**，不攒层（见下面「与现有代码的对账」）。

**不写 `dotFullTicks`**：15 是 `dotDurationMs / dotTickMs` 的派生值，不是独立事实；读方自己除。

**不写 `hawksEyeProcPerUse`**：鹰眼概率是动作级的（`heavy-shot` / `quick-nock` 200‰ = 20 %，其余 350‰ = 35 %），由 `appliedStatuses[].procPermille` 表达；gauge 里没有单一标量。

**`procCycleLength` / `procSuccessesPerCycle` 仍在发布，但已不参与裁决**：R1.2 之前世界用「每 5 次给前 4 次」的确定性节拍近似 80 %，这两个字段就是那个网格；现在世界按独立伯努利采样，它们只剩「旧读数」用途。删它们会改 `factsHash` 与所有已发布 profile，所以留到下一次有理由的整体 schema 变更。

# 词汇表（字符串原样参与哈希）

Data 与 Codegen **只读这张表**，不读 `AEAssist4.Simulation` 的枚举：

| 字段 | 合法值 | 含义 |
|---|---|---|
| `kind`（动作） | `gcd` / `ogcd` / `item` / `potion` | 动作类别（`SimulatedActionKind` 四个值） |
| `side` | `target` / `self` | 状态挂到目标还是自己 |
| `proc` | `none` / `hawks-eye` | 哪一类脚本化 proc（`SimulatedProcKind`） |
| `stacksFromGauge` | `none` / `active-song` / `soul-voice` / `repertoire` / `song-remaining-ms` / `coda-count` | 层数从哪个量谱字段取 |
| 条件 `kind` | `owns-status` / `owns-any-status` / `owns-status-with-stacks` / `gauge-at-least` / `gauge-equals` / `gauge-not-equals` | 条件词汇 |
| `gaugeEffects[].field` | `none` / `active-song` / `soul-voice` / `repertoire` / `song-remaining-ms` / `coda-count` | 量谱字段身份 |
| `gaugeEffects[].kind` | `set` / `add` / `clear-codas` | 量谱操作 |

字符串**大小写敏感、原样**参与 `factsHash`；不转换成枚举底层值、不做别名归一（`GCD` 不是合法值）。

# `factsHash`

1. 只覆盖**事实载荷**：`{actions, statuses, gauge}` 三个键（不含 `schema` / `version` / `gameVersion` / `evidence` / `factsHash`）。
2. `actions` 按 `(id, canonicalId)` 升序；`statuses` 按 `id` 升序；`gauge` 按上表 **键序**；数组内部（`preconditions` / `appliedStatuses` / `gaugeEffects` / `consumedStatuses`）按声明顺序参与（顺序可能影响结算，改顺序要重算哈希）。
3. 规范 JSON：无空白、对象键按本文件表序；整数按 `InvariantCulture`；浮点写 IEEE **单精度**位模式的 8 位十六进制（`BitConverter.SingleToInt32Bits` 的 `X8`）；可空 `recastGroup` 写 `-1`；字符串按 JSON 最小转义、**原样**参与（见词汇表）。
4. 对 UTF-8 字节取 SHA-256，小写十六进制，写入顶层 `factsHash`。
5. **改任何事实值 / 字符串 / 顺序都改哈希**；改 `evidence` 或 `gameVersion` 不改。B5 的 `Codegen --verify` 比对的就是这个哈希 + 生成物。

## `factsHash` 与 `tableHash` 不可互推

| | `tableHash`（mechanics） | `factsHash`（本契约） |
|---|---|---|
| 算法 | `MechanicsProfileHash.Compute(BardActionTable.BardDefaults)` | 本文第 1–4 条 |
| 覆盖 | **只覆盖动作表**（不含 `statuses[]` / `gauge`；且未列入 `AppliedStatuses.Proc` 这类字段） | `actions` + `statuses` + `gauge`，含 `proc` / `procPermille` / 量谱效果 |
| 数字 | 单精度位模式、枚举底层值、可空 `recastGroup` 写 -1 | 单精度位模式、**字符串原样**、可空 `recastGroup` 写 -1 |
| 键集 / 键序 | 按 `MechanicsProfileHash` 的固定表 | 按本文件表序 |
| 用途 | 校验 profile 描述的动作表与代码是同一张 | 校验 facts JSON 与生成物同源 |

两者**不可互推、不可复用同一实现**：`tableHash` 变了不能推断 `factsHash` 也变（反之亦然），也不能拿一个的算法去算另一个。

# 证据等级

| 等级 | 含义 | 典型字段 |
|---|---|---|
| `exact(cast)` | 日志 cast 事件直接给出 | `id` / `canonicalId` / `recastMs` / `potency` / `castMs` / `replacementInto` |
| `exact(buff)` | 日志 buff / debuff 事件给出 | 状态 id / 时长 / `refreshOnly` 的既有语义 |
| `exact(gauge)` | 日志量谱事件或客户端字段给出 | 量谱上限 / 歌时长 |
| `log` | 缓存日志复核后的统计值（带样本数） | 待 B3 的 `songProcPerTick` 这类概率 |
| `derived` | 由上面几档推导 | `dotTickMs` 的全局节拍、`dotFullTicks`（派生，不落盘） |

每个 `evidence[]` 行写 `area` / `kind` / `reference`（缓存路径或探针）/ `samples`；**混档的数字不参与比较**（同一字段只能有一个 `kind`）。

## 与 mechanics 证据等级的映射

| facts | mechanics | 说明 |
|---|---|---|
| `exact(cast)` / `exact(buff)` / `exact(gauge)` | `log` | 都来自缓存日志；facts 的 `exact(…)` 是「哪类事件」，mechanics 的 `log` 是「证据种类」 |
| `log` | `log` | **同名不同域**：facts 的 `log` 是统计值的等级，mechanics 的 `log` 是缓存复核证据；不能互相代替 |
| `derived` | `code` / `external` | 推导值至多是代码或外部研究，不能当 `probe` |
| — | `probe` | 真机 `WORLD` 探针；facts 不接受实时探针作为字段值 |
| — | `owner` | owner 裁决是机制决定，不是事实读数 |

# 与现有代码的对账（B5 要修正 / 故意保留）

| 事实 | `BardJobFacts`（`acr/src/AEAssist4.JobPack.Bard/BardJobFacts.cs`） | `SimulatedActionSpec`（`src/AEAssist4.JobPack.Contracts/SimulatedActionSpec.cs`） | 处置 |
|---|---|---|---|
| GCD 基础 2 500 ms | `GcdSlotMs` | `GcdRecastMs = BardJobFacts.GcdSlotMs`，另有 `GcdMsForSkillSpeed` | **故意保留**：facts 只存基础复唱；有效复唱由 C 阶段的技能速度模型算，不写成常量 |
| 歌 45 s / 120 s recast | `SongDurationMs` / `SongCycleMs` | 三首歌用 `BardJobFacts.SongDurationMs` / `SongCycleMs` | **一致**，B5 直接搬 |
| DoT 3 s × 45 s | `DotTickMs` / `DotDurationMs` / `DotFullTicks` | 跳伤间隔 `BardJobFacts.DotTickMs`、时长 `DotDurationMs` | **故意保留**：`DotFullTicks` 是派生值，不进 facts |
| DoT 单跳 20 / 25 | `CausticTickPotency` / `StormTickPotency` | 1200/1201 用这两个常量；低级 124/129 分别写死 15/20 | **B5 要修正**：低级形态的跳伤与状态 id 也要进 `statuses[]`，不能只覆盖满级 |
| 诗心上限 | **没有** | `BardGaugeModel.MaxRepertoireFor`：**贤者 0**、军神 4、放浪神 3；贤者诗心一到即时减碎心箭 / 死亡箭雨复唱 7 500 ms | **B5 要修正**：`gauge.repertoireMax.magesBallad` 必须是 **0**，不是 3 |
| 等级形态 / 替换链 / `RefreshOnly` | **没有** | `ReplacementInto` / `ReplacementMinLevel` / `AppliedStatuses.RefreshOnly` | **B5 要修正**：facts 的 `actions[]` 必须带这些；`BardJobFacts` 看不到等级替换与铁颚「只续已有」 |
| 充能 / 复唱组 / 动画锁 / 范围 / 资源消耗 | **没有** | `Charges` / `RecastGroup` / `AnimationLockMs` / `RangeYalms` / `ResourceCost` | **B5 要修正**：进 `actions[]` |
| 充能上限不按等级 | — | 注释里明确「`--level=50` 会把满级充能报给读帧的 ACR 作者」 | **故意保留到 B7**：facts 照世界当前声明（`derived`），不假装按等级算 |
| 量谱 / proc 概率 | **没有**（只有歌与 DoT 时长） | `BardGaugeModel` 里有 3/4/3、灵魂之声 100、诗心 80%、鹰眼 35% | **B5 要修正**：进 `gauge` 与 `evidence`；`songProcPerTick` 的「每拍一次 vs 每条 DoT 各 80 %」待 B3 |
| 动作键（`BardActions.Key`） | **没有** | `BardActionIdsByKey`（`SimulatedActionSpec.cs` 末尾） | **B5 要修正**：`key` 是 facts 的稳定身份，不能靠反向表 |
| `IronJawsBasePotency` | 100 | 100（`BardJobFacts.IronJawsBasePotency`） | 一致 |
| 低等级毒/风本体威力 | 没有 | 100 / 113 / 110 等各有字面量（100 / 60 / 150 …） | **B5 要修正**：所有等级形态的 `potency` 都进 `actions[]`，不能只留满级 |

**一句话**：`BardJobFacts` 是「满级口径的少量常量」，`SimulatedActionSpec` 是「世界当前在跑的全表」；facts 要成为**动作 / 状态 / 量谱事实源**，执行 B5 时把后者里的等级/替换/状态细节搬进来，同时保留「只存基础值、派生值不进哈希」这两条。

# 不做什么

- 不做价格与门槛：门槛见现行的 `brd-thresholds-v1.md`；价格不在本契约范围内。
- 不记录策略偏好或训练参数：facts 是职业事实，不是可调项。
- 不搬 `BardPotencyScalings` / `BardLinearPotencyScalings` / `BardHitScalings` / `BardDamageModifiers` / `BardRateModifiers` / `BardGaugeRules` 这六张表（见「事实源范围」）。

# 附录：B2 DoT 全局时钟复核报告（`brd-facts-dot-clock-v1`）

`data facts --corpus=artifacts/fflogs --report=artifacts/reports/data/facts-dot-clock.json` 的产物，
用 v2 缓存回答「所有 DoT 是否共用一条全局 3 秒跳伤钟」。只读缓存；不建世界。

## 事件面

| 事件 | 字段 | 用法 |
|---|---|---|
| `applydebuff` / `refreshdebuff` | `sourceID` = 诗人，`targetID` = 目标，`ability.guid = 1_000_000 + statusId` | 开一个新段（刷新切段） |
| `removedebuff` | 同 ability / target | 提前结束当前段 |
| `damage` | 同 ability / source / target，`timestamp` 绝对 | 段内跳伤；`calculateddamage` 不取 |

状态 id：`1001200` = Caustic Bite、`1001201` = Stormbite。跳伤按
`(packetID, timestamp, ability, source, target)` 去重（同一次跳会在 `damage` / `calculateddamage`
各出现一次）；只取 `damage` 已足够，去重是第二道保险。诗人 actor 由 `meta.bardActorId` 给出；
该 actor 在 events 里 0 条 `cast` 时整场跳过并记 `skippedParses[]`，不猜 actor。

## 字段

| 字段 | 含义 |
|---|---|
| `schema` / `version` | `brd-facts-dot-clock-v1` / 1 |
| `corpus` | 命令行传入的语料根（相对路径原样） |
| `parses` / `applications` | 参与分析的 parse 数 / 施加段数 |
| `skippedParses[]` | `{report, fight, reason}` |
| `statuses[]` | `{status, name, applications, ticks}`（1200/1201） |
| `segments[]` | 每次施加：`{report, fight, target, status, startMs, endMs, endedBy, ticks, firstTickDelayMs}`；`endedBy ∈ refresh / removedebuff / fight-end` |
| `tickCountHistogram` | 段跳数 → 段数 |
| `firstTickDelayHistogram` | 首跳延迟 ms → 段数（绝对时间转 `timestamp − meta.startTime`） |
| `uniqueTickTimestamps` | 去重后的 `(target, timestamp)` 数 |
| `sharedTickTimestamps` | 同一 `(target, timestamp)` 上 **≥2 条 DoT** 同时跳的数量 |
| `sharedTickRatio` | `sharedTickTimestamps / uniqueTickTimestamps` |
| `firstTickDelayDistinct` | 首跳延迟的不同取值数 |
| `counterexamples[]` | `{report, fight, target, status, startMs, reason}`；已知 reason：`first-tick-later-than-3000ms`、`more-than-15-ticks` |
| `conclusion` | `global-clock` / `inconclusive`（`per-dot-phase` 保留给未来更强的判据） |
| `conclusionBasis` | 判定依据的文本（含 ratio / distinct / min delay 与规则） |

## 判定规则（写死）

1. `uniqueTickTimestamps` 与 `sharedTickTimestamps` 都按 `(target, timestamp)` 计；同一目标上两条 DoT
   在同一 timestamp 各跳一次才算一个共享时刻。
2. `global-clock` **当且仅当** `sharedTickRatio >= 0.90` **且** `firstTickDelayDistinct >= 2`
   **且** 最小首跳延迟 `<= 2 800 ms`。
3. 否则 `inconclusive`，并在 `conclusionBasis` 与 `counterexamples[]` 里给依据/反例；不把「看起来像」
   写成结论，不为结论改判据。

## 确定性

解析结果按 `(report, fight, target, status, startMs)` 排序；直方图键升序；报告不含墙钟、不含绝对路径
（`corpus` 是命令行原样值，语料内的路径不写进报告）。同一语料两跑逐字节相同。

## B5 生成物与流程（不换表）

`facts-export [--out=artifacts/codegen/facts.json]` 从包里的动作表 `BardActionTable.BardDefaults` 只读导出（`acr/tools/AEAssist4.BardAI.Trainer/Facts/FactsExportCommand.cs:105`）；
`--verify` 与已有 JSON 逐字节比对。Codegen：

```
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
```

`--out` 的默认值就是上面那个路径（`acr/tools/AEAssist4.JobFacts.Codegen/FactsCodegen.cs:18`），所以省略 `--out` 也写进诗人包。`Facts.g.cs` 生成 `namespace AEAssist4.JobPack.Bard` 的 `GeneratedFacts`：11 个 const（与 `BardJobFacts`
同名同值）、`FactsHash`、`Actions[]` / `Statuses[]` / `Gauge`（中性 record，不引用世界）。生成文件头写
来源 schema/version 与 `factsHash`；`--verify` 不一致退出 1，没有输入退出 0。

**X3 边界**：B5 只生成与对账，`BardActionTable` 仍是世界手写源；动作表替换不在本轮。

**B5b gauge 边界（2026-10-26 更正）**：`gauge` 仍出现在 facts JSON / `Facts.g.cs` 里，且**不进 `factsHash`**；
但它**有消费方**——世界经 `BardJobFacts.DotDurationMs = GeneratedFacts.DotDurationMs` 读 DoT 时长
（E1 演练：改 `gauge.dotDurationMs` 45000→42000 会让 DoT 窗口从 68.0 % 掉到 22.0 %，而 `factsHash` 不变）。
因此这是**已知缺口**：哈希覆盖 `statuses[]` 却看不见真正改世界的字段，只改 gauge 会让 `FactsReconciliationTests`
在 45000 vs 42000 上红。修法（下一轮）：让 `factsHash` 覆盖 gauge，或让 statuses 从 gauge 派生、只留一个源。

