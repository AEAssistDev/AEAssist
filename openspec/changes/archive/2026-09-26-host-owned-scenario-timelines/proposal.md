## Why

时间轴数据的归属搞错了：宿主从 `{ACR目录}/Timelines/{territoryId}/{rotationId}.json` 读，也就是**时间轴 JSON 由 ACR 包自带、随包分发**。但时间轴本该是由专门的编辑器产出的外部数据——它描述的是"这场战斗打到哪儿该干什么"，跟 ACR 的实现是两个独立的关注点。

归属搞错带来三个具体问题：

1. **ACR 被当成了数据容器**。同一个场景想换一套打法，得改 ACR 包、重新编译、重新分发。
2. **识别全靠文件名**。加载器拼的是 `rotationId + ".json"`，文件名必须逐字等于 `RotationId.Value`。拼错只会得到 `NotFound`——不报错、不告警，只是这份时间轴静默地永不生效。demo 包真的踩过：`RotationId` 是 `demo.bard`，文件却叫 `bard.json`，于是从来没有被加载过，也没有任何测试发现。
3. **失败一律静默**。文件写坏、引用写错、schema 版本不对，作者看到的只是"时间轴没生效"。

还有两处走查时确认的缺陷：

- **`action` 条件引用的 catalog 键不在校验白名单里**。写错不报错，运行期在动作表里查不到就当条件为假——表现为"这条 trigger 静默永不触发"。
- **`TimelineRuntime.Publish` 的返回值被丢弃**（`CombatRoutineService.cs` 那一行），运行时拒绝时宿主毫不知情。

## What Changes

### 数据归主工程

时间轴搬到**插件配置目录**下的 `Timelines/{territoryId}/*.json`（回退 `default/`）。ACR 里的 `Timelines/` 目录与 csproj 项一并删除。ACR 侧只剩"注册可被时间轴拉动的把手"——而这六类（named mutation / plan binding / named command / hotkey / priority request template / 时间轴变量）**本来就是那个形状**，无需改动。ACR 完全不知道时间轴存在。

### 时间轴声明自己的 `acrId`

JSON 顶层新增必填字段 `acrId`（值 = `RotationId.Value`，如 `demo.bard`），`schemaVersion` 升到 2。宿主扫场景目录、只读顶层身份字段、按 `acrId` 过滤出候选。**文件名不再参与识别**——上面第 2 条那个坑由构造消失。

### 挑选顺序：场景 → acrId → 用户

同一个场景下同一 `acrId` 可以有多份候选（两套打法）。宿主按显示名排序后取第一份作为默认；用户在 rotation 面板的下拉里可以**临时**换一份。临时选择不落盘，换 rotation 或重载即失效。

### `action` 条件纳入引用校验

`ValidateReferences` 补一条：`action` 条件引用的 `ActionCatalogKey` 必须命中当前 rotation 的 catalog 键。条件是一棵树（`not`/`all`/`any` 带子条件），所以要递归走完整棵树。

### 失败不再静默

非 `Loaded` 的结局打一条 `CoreLogger.Warning`（含结局、诊断、文件路径）；`TimelineRuntime.Publish` 的返回值不再丢弃。数据从包里搬出来之后"作者忘了放"会变成常态，这一条是必须的。

### 行为不变的部分

时间轴的求值语义、条件三值逻辑、容量与溢出策略、trigger 的 repeat/scope 机制、变量作用域——全部不变。变的是"数据从哪儿来"和"谁来挑"。

### 已知未修的一项

`TimelineRuntime` 的 `Encounter`/`Phase` 作用域目前没有实际身份可用：`CombatRoutineService` 传的 identities 里这两个恒为 0，而 JSON 里声明的 `scope.identity` 是任意值，于是 `InvalidateScopes` 每帧都把状态清掉——`Encounter` 作用域的 trigger 实际退化成"条件为真期间每帧触发"。这是个真 bug，但修它要先把四种 scope 的身份语义定义清楚（并牵动 `InvalidateScopes` / `Commit` / `InvalidateVariableScopes` 与读取侧的默认值），属于独立的一块，本次不动，单列出来。
