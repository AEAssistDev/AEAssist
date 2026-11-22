# 外部时间轴 JSON 格式（schemaVersion 3）

时间轴数据**不在 ACR 包里**，归主工程所有，放在插件配置目录下的 `Timelines/`。这份文档是格式参考——字段名与取值以解析器为准（`src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineJsonReader.cs`），行为语义以 spec 为准（`openspec/specs/combat-routine-trigger-timeline/spec.md`、`combat-routine-encounter-timeline/spec.md`），推进语义以解释器为准（`Timeline/TimelineInterpreter.cs`）。

> **schema 3 是统一文档：`root`（触发器树）与 `schedule`（环境数据）至少一个。** 只有 `schedule` 的文档用一个 0 延迟占位、不派发任何触发器；`schedule` 段的目标/目标寿命/DoT 黑名单/死亡窗口/爆发时段见 `docs/contracts/fight-schedule.md`。旧 schema 2、1 直接拒绝，不做兼容分支（schema 2 的 `schedule.burstWindows` 已搬到应对轴 `responses/<文件名>.json`）。

## 先搞清楚模型：它是一棵会阻塞的树

时间轴是一棵节点树，宿主每帧从根推进一次。**某个节点没做完，它后面的兄弟节点这一帧就不会被看到**——"等敌人读条 → 拉爆发 → 等 8 秒 → 开减伤"就是自上而下一串节点，跟写脚本一样。

只有六种节点：

| 节点 | 语义 |
|---|---|
| `sequence` | 顺序执行子节点，全部走完才算完成 |
| `parallel` | 所有子分支同时推进；`WaitAll`（默认）等全部完成，`FirstWins` 任一完成即整体完成、其余分支作废 |
| `loop` | 子节点整段重复 `times` 次；`times: 0` 表示无限循环 |
| `wait` | **阻塞**直到条件为真 |
| `delay` | 阻塞到进入该节点之后经过指定毫秒（帧时钟） |
| `action` | 批量动作，同一次推进里按声明顺序全部入队 |

**没有 if/else。** 需要分支用 `parallel` + `FirstWins`：每个分支写成 `sequence[wait(条件), ...]`，哪个条件先成立哪个分支赢，按子节点声明顺序定胜负。

**没有"边沿触发"开关。** 需要边沿时写成"先等到它为假、再等到它为真"：

```jsonc
{ "kind": "sequence", "children": [
    { "kind": "wait", "condition": { "kind": "not", "operand": { /* 条件 */ } } },
    { "kind": "wait", "condition": { /* 同一个条件 */ } },
    { "kind": "action", "actions": [ /* ... */ ] }
] }
```

"每次条件为真都做一遍" = 无限循环里等同一个条件：

```jsonc
{ "kind": "loop", "times": 0, "children": [
    { "kind": "wait", "condition": { /* 条件 */ } },
    { "kind": "action", "actions": [ /* ... */ ] }
] }
```

同一个等待节点**每帧最多完成一次**，所以这个形状是"条件成立期间每帧派发一次"，不会同帧反复触发。

**`wait` 与 `delay` 的"一次"边界不同，写循环时要分清楚。** `wait` 是电平触发的闸门：它的"一次推进"就是**一帧**，所以上面那种 `loop times: 0` 的形状每帧恰好一个动作。`delay` 是带时长的阻塞节点：它的"一次推进"是**一轮**，因为"阻塞到进入该节点之后经过指定毫秒"这句话在每一轮都要重新成立。所以：

```jsonc
// 三轮全部在进入的那一帧里跑完：delay(0) 不阻塞任何一帧
{ "kind": "loop", "times": 3, "children": [
    { "kind": "delay", "durationMs": 0 },
    { "kind": "action", "actions": [ /* ... */ ] }
] }
```

```jsonc
// 每轮各等 50ms：第 2 轮从它自己进入 delay 的时刻重新起算，不沿用上一轮的截止时刻
{ "kind": "loop", "times": 3, "children": [
    { "kind": "delay", "durationMs": 50 },
    { "kind": "action", "actions": [ /* ... */ ] }
] }
```

`times: 0` 是例外：无限循环的翻轮不算"进入新的一轮"，所以 `delay` 在里面仍然每帧最多一次（`loop(0)[delay 0, ...]` 每帧一个动作，不会一帧跑到底）。想"每帧做一次"就用 `times: 0` + `wait`，别用 `delay(0)` 兜。

"第 45 秒做某事"就是 `wait` 一个战斗时间条件：

```jsonc
{ "kind": "wait", "condition": { "kind": "encounter", "fact": "CombatElapsedMs", "op": "GreaterOrEqual", "value": 45000 } }
```

## 放在哪、怎么被选中

- 路径：`<插件配置目录>/Timelines/{territoryId}/*.json`；该目录不存在时回退 `Timelines/default/`。
- **文件名不参与识别**：归属完全由顶层 `acrId` 决定，同一个目录里可以放任意多个文件。
- 一个场景下属于同一个 ACR 的多份候选，由 rotation 面板上的下拉临时挑一份（不落盘，换 rotation 或重载即失效）。
- 加载只发生在换 rotation、换场景、或用户改了选择这些边界上，不在每帧热路径里。
- 同一份文档的 `schedule` 由 `CombatRoutineService` 发布成 `ICombatTimeline.Current`；ACR 在下一帧的 resolver 里重建 `BardTimeline`，换轴是下帧生效，不重建 rotation。

## 顶层字段

| 字段 | 必填 | 说明 |
|---|---|---|
| `schemaVersion` | 是 | **必须是 `3`**。写 `1`、写 `2`、或漏写，这个文件都不会被当成候选。 |
| `acrId` | 是 | 这份时间轴适用于哪个 rotation id，如 `"ai.bard"`。必填非空白字符串。 |
| `root` | 条件 | 触发器树的根节点；与 `schedule` 至少一个。只有 `schedule` 时缺省。 |
| `schedule` | 条件 | 环境数据；与 `root` 至少一个。字段见 `docs/contracts/fight-schedule.md`。 |
| `variables` | 否 | 变量声明数组，可以缺省。 |

## 节点对象（按 `kind` 分派）

```jsonc
{ "kind": "sequence", "children": [ /* 至少一个节点 */ ] }
{ "kind": "parallel", "mode": "WaitAll", "children": [ /* ... */ ] }
{ "kind": "loop", "times": 3, "children": [ /* ... */ ] }
{ "kind": "wait", "condition": { /* 条件树 */ } }
{ "kind": "delay", "durationMs": 3000 }
{ "kind": "action", "actions": [ /* 至少一个动作 */ ] }
```

约束：

- `sequence` / `parallel` / `loop` 的 `children` 不能为空。
- `times` 取 `0`（无限）或 `1..1024`。**无限循环的子树里必须至少有一个 `wait` 或 `delay`**，否则一帧内会无限重入，加载期直接拒。
- `durationMs` 取 `0..3600000`。
- 认不出的 `kind` 会让**整份文件**被拒。

## condition（按 `kind` 分派）

| `kind` | 字段 | 备注 |
|---|---|---|
| `constant` | `value`：`False` / `True` / `Unknown` | |
| `not` | `operand`：一个 condition | |
| `all` / `any` | `operands`：condition 数组（不能为空） | |
| `compare` | `fact`、`op`、`value`(int64) | `fact` 取 `SampledAtMs` / `TerritoryId` / `RuntimeSessionId` / `PlayerCurrentHp` / `PlayerMaxHp` |
| `encounter` | `fact`、`op`、`value` | `fact` 取 `InCombat` / `CombatElapsedMs` / `CountdownRemainingMs` / `TerritoryId` / `ContentId` / `IsPvp` / `IsHighEndDuty` / `IsLevelSynced` |
| `jobGauge` | `fact`、`op`、`value`(int64) | `fact` 是**字段名字符串**，交给当前职业包的 `IJobClient.TryReadTimelineField` 解释（`TimelineJsonReader.cs:153`、`TimelineConditionEvaluator.cs:225`）。字段名写错、包没注册、帧里没有量谱——整条判断都是 `Unknown` |
| `bardGauge` | `fact`、`op`、`value` | **兼容别名**，只服务旧文件：`fact` 取 `ActiveSong` / `SongRemainingMs` / `Repertoire` / `SoulVoice` / `CodaCount`，求值时映射成同名字段、走 `jobGauge` 那条包路径（`TimelineJsonReader.cs:151`、`TimelineConditionEvaluator.cs:203`）。新文件一律写 `jobGauge` |
| `action` | `actionKey`、`fact`、`op`、`value` | `actionKey` 必须是当前 rotation action catalog 里的键。`fact` 取 `Available` / `Unlocked` / `Usable` / `CooldownRemainingMs` / `Charges` / `ResolvedId` |
| `sourceStatus` | `statusId`、`targetObjectId`，可选 `sourceObjectId`、`minimumRemainingMs` | 按"谁施加的"过滤时给 `sourceObjectId`；不写就是任意来源。 |
| `target` | `fact`、`op`、`value`，`EntityExists` 另需 `objectId` | `fact` 取 `CurrentTargetExists` / `EntityExists` / `HostileCount` / `PartyCount`。这三条读的是帧里的小队/实体分区：已发布的帧保证采样连贯，**空集合就是"确实为空"**（按 `0` 比）——来源没采到分区时整帧不发布，时间轴那一帧什么都不求值 |
| `event` | `eventKind`，可选 `dataId`、`objectId`、`targetObjectId`、`rejected` | 当前帧的事件批里有没有匹配的**单条**事件。批不完整且没匹配上时是 `Unknown`，不是 `False` |
| `variable` | `name`、`op`、`value`，可选 `valueKind`（默认 `Bool`） | 读**时间轴自己的**变量，名字必须在本文件 `variables` 里声明过 |
| `fact` | `name`、`op`、`value`，可选 `valueKind`（默认 `Bool`） | 读**当前 rotation 声明过、每帧写入的命名事实**（`Rotation.Facts`） |

### `jobGauge` 的字段名由职业包解释

`jobGauge.fact` 不是宿主枚举，而是一个**字符串字段名**：宿主把当前帧的量谱载荷和这个名字一起交给 `JobPackRegistry.ForGauge(payload.Kind)` 找到的包，由包的 `IJobClient.TryReadTimelineField` 回答（`TimelineConditionEvaluator.cs:221`）。所以：

- **加一个职业不用改宿主**：新包的 `TryReadTimelineField` 认哪些名字，时间轴就能写哪些名字。
- **名字写错不是"假"**：包不认这个名字、包没注册、帧里没有量谱，一律 `Unknown`（`TimelineConditionEvaluator.cs:223-227`），`wait` 不会因此通过。
- 诗人包现在认 `ActiveSong` / `SongRemainingMs` / `Repertoire` / `SoulVoice` / `CodaCount`（`acr/src/AEAssist4.JobPack.Bard/BardJobClient.cs:53`），与 `WORLD gauge` 行的列同名；机工包这一面还是过渡桩，所有字段都读不到（`acr/src/AEAssist4.JobPack.Machinist/MachinistJobClient.cs:24`），所以机工的时间轴现在只能用别的条件种类。
- `bardGauge` 是**兼容别名**：宿主保留它的类型与解析（旧文件不能因为改名而失效），求值时把枚举映射成上面这五个字段名、走同一条包路径（`TimelineConditionEvaluator.cs:203`）。新写的文件用 `jobGauge`。

`op` 一律取 `Equal` / `NotEqual` / `Less` / `LessOrEqual` / `Greater` / `GreaterOrEqual`。布尔事实比较时用 `Equal` + `value: 1`（真）或 `0`（假）；`variable`/`fact` 这两种条件的值类型由 `valueKind` 决定，跟实际值的种类对不上时判 `Unknown`（唯一的例外是 `Bool` / `Int64` / `DurationMs` 三者之间按整数比——`true` 当 `1` 用，所以拿 `value: 1` 去等一个 `Bool` 也成立）。

**缺数据一律是 `Unknown`，不是 `False`。** 量谱读不到、事件批不完整、变量没声明过、ACR 还没写过那条事实——都是 `Unknown`，而 `Unknown` 永远不会让一个 `wait` 通过。（"来源没报告某个分区"不属于这一族：那种帧根本不会发布，见上表 `target` 一行。）

## action（按 `kind` 分派）

| `kind` | 字段 | 备注 |
|---|---|---|
| `setting` | `mutationKey` | 必须命中当前 rotation 声明的 named mutation。**这是外部影响 ACR 决策的主路**：写一个偏好，由 ACR 读设置后自己决定下一步。 |
| `command` | `name` | 必须命中已声明的 named command。 |
| `hotkey` | `hotkeyKey` | 必须命中已声明的 hotkey key。派发时**不看**该热键自身的条件与启用状态——时间轴触发视为强制执行。 |
| `variable` | `name`、`value`，可选 `valueKind`（默认 `Bool`） | 写时间轴自己的变量，名字必须在该文件的 `variables` 里声明过。**下一帧才可见。** |

一个动作节点的动作是**一起入队的**：容量在发布时就校验过，运行期不会写一半。

## variables 条目

| 字段 | 必填 | 说明 |
|---|---|---|
| `name` | 是 | 同一份文件内唯一。 |
| `kind` | 是 | `Bool` / `Int64` / `FiniteDouble` / `Utf8String` / `DurationMs`。 |
| `default` | 是 | 形状必须与 `kind` 一致。 |

变量属于**这一次 run**：脱战复位、换轴重载都会让它们回到默认值。没有作用域、也没有 `transient`——树的推进位置本身就是生命周期。

## 加载期引用校验（一处不中，整份拒绝）

| 引用处 | 必须命中 |
|---|---|
| `setting` 的 `mutationKey` | `RotationUi` 声明的 mutation |
| `command` 的 `name` | rotation 声明的 named command |
| `hotkey` 的 `hotkeyKey` | `RotationUi.Hotkeys` 的 key |
| `variable` 动作与条件的 `name` | 该文件自己的 `variables` 列表 |
| `fact` 条件的 `name` | 当前 rotation 用 `Rotation.Facts` 声明的事实 |
| `action` 条件的 `actionKey` | rotation 的 action catalog 键（含 `not`/`all`/`any` 整棵树） |

**没有 `plan` 这一类 action**：plan 的步骤顺序与时机是 ACR 自己的决策结果，外部数据按名字请求它等于绕过 resolver 的优先级判断。外部想影响 plan 激活，只能走 `setting` 写偏好；要"触发一段 ACR 自己的流程"，用 `hotkey` 拉一个绑命令的热键。`{"kind":"plan",...}` 会以"未知 action 类型"在加载期被拒。

## 上限

- 节点总数 ≤ 256，所有节点携带的动作总数 ≤ 256（`TimelineLimits.cs`，对应 `docs/combat-routine-capacity-and-overflow.md` 的 profile 表）。
- 变量声明数 ≤ 32。
- 单帧最多推进 512 个节点——这是防自旋的兜底，正常树远达不到。
- 条件树 ≤ 64 个节点、≤ 8 层（`TimelineConditionEvaluator`）。

## 生命周期（写之前必读）

- **装载即复位**：换 rotation、换场景、换用户选的候选，整棵树和变量都从头开始。
- **战斗相关时才跑**：`frame.Encounter.InCombat` 为真，或倒计时进行中。两个都读不到时按"不相关"处理（保守）。
- **脱战复位**：离开战斗后整棵树复位，下一次进战斗从根重新跑。
- **暂停不重放**：暂停期间不推进；恢复后继续停在原来的位置，暂停期间错过的边沿与事件不会补做。
- **换运行时会话也复位**（换号 / 宿主重启）。
- **命名事实也是这一次 run 的**：上面三条复位路径（装载、脱战、换会话）会让**这一次 run 里报过的值**（`Rotation.Facts`）全部作废——复位之后、ACR 再次报它之前，`fact` 条件读成 `Unknown`（不是假），所以只在自己为真时才报那条事实的 ACR，不会把上一场的 `true` 带进新一场的第一帧。反过来说，**`fact` 条件看的是"这一次 run 报过没有"**，别写"没报过就当成假"的假设。

## 一份完整示例

放在 `<插件配置目录>/Timelines/default/bard-opener.json`（文件名随便，关键是 `acrId`）：

```jsonc
{
  "schemaVersion": 3,
  "acrId": "ai.bard",

  "variables": [
    { "name": "burst.done", "kind": "Bool", "default": false }
  ],

  "root": {
    "kind": "parallel",
    "mode": "WaitAll",
    "children": [
      // 脚本轴：开怪前 15 秒批量设开关，再拉一个真实声明的热键，之后按绝对战斗时间再拉一次
      { "kind": "sequence", "children": [
        { "kind": "wait", "condition": { "kind": "encounter", "fact": "CountdownRemainingMs", "op": "LessOrEqual", "value": 15000 } },
        { "kind": "action", "actions": [
            { "kind": "setting", "mutationKey": "burst.on" },
            { "kind": "setting", "mutationKey": "dots.on" },
            { "kind": "hotkey", "hotkeyKey": "ai.burst.off" } ] },
        { "kind": "wait", "condition": { "kind": "encounter", "fact": "CombatElapsedMs", "op": "GreaterOrEqual", "value": 120000 } },
        { "kind": "action", "actions": [ { "kind": "hotkey", "hotkeyKey": "ai.dot.off" } ] }
      ] },

      // 反应轴：等绝对战斗时间到 60 秒，成立一次就拉一次热键，然后记下自己做过
      { "kind": "loop", "times": 0, "children": [
        { "kind": "wait", "condition": { "kind": "all", "operands": [
            { "kind": "encounter", "fact": "CombatElapsedMs", "op": "GreaterOrEqual", "value": 60000 },
            { "kind": "not", "operand": { "kind": "variable", "name": "burst.done", "op": "Equal", "value": true, "valueKind": "Bool" } } ] } },
        { "kind": "action", "actions": [
            { "kind": "variable", "name": "burst.done", "value": true },
            { "kind": "hotkey", "hotkeyKey": "ai.dot.off" } ] }
      ] }
    ]
  }
}
```

这份示例引用的 `burst.on` / `dots.on` / `ai.burst.off` / `ai.dot.off` 都是 `AEAssist.ACR.BardAI` 真实声明过的名字（mutation 与热键各两条，见 `acr/src/AEAssist.ACR.BardAI/BardAiSettings.cs`）。换别的 rotation 时，这些必须在它的声明名单里存在，否则整份会被拒。

## 出错时怎么查

日志里搜 `Timeline`，一共有三种消息，分别对应三个阶段：

| 消息 | 含义 |
|---|---|
| `... was skipped while listing candidates: <原因>` | 文件连候选都没进去（`schemaVersion` 不是 3、缺 `acrId`、JSON 坏、读不了）。**同一份文件只报一次**。 |
| `... failed to load (<结局>): <诊断>` | 进了候选但加载失败：`InvalidJson`（含认不出的 kind、坏的节点形状）或 `InvalidReference`（诊断里带是哪个引用）。 |
| `... was rejected by the runtime (<原因>): continuing without a timeline.` | 加载没报错，但发布被拒（超容量、结构非法）。宿主当没有时间轴继续跑。 |

`acrId` 指向的是**别的** rotation 时是完全静默的——那是正常用法（同一个目录可能放多份 ACR 的时间轴），不是错误。界面上下拉里没有东西，就是"这个场景下没有属于当前 ACR 的候选"。
