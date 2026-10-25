## Why

`AEAssist.ACR.Demo` 是给 ACR 作者直接抄的参考包（包内 `AGENTS.md` 第一行就是这么定位的）。但包内 1638 行里有约 500 行是"换职业照抄"的声明机器——帧守卫、plan 序列的构建与推进、四份声明 builder、catalog 条目工厂——它们和诗人业务混在同一批文件里，甚至缠在同一个文件内：

- `Bard/Resolvers/AlwaysResolvers.cs` 全文零诗人内容（两个帧级守卫：无攻击目标停帧、已有提交保留停帧）；
- `Bard/BardPlans.cs` 265 行里约 135 行是"声明式序列 → `PlanDefinition`"的通用机器，真正的诗人内容只有那八段序列；
- `Bard/BardSettings.cs` 与 `Bard/BardRequests.cs` 各带两份私有嵌套 builder（`Ctrl`/`Mut`、`Req`/`Hot`），共约 97 行纯样板；`Ctrl` 还把 `"bard." + key` 这个标签键约定硬编码在一个本该通用的 builder 里；
- `Bard/BardActions.cs` 末尾的 catalog 条目工厂与诗人无关。

要紧的不是行数，而是**这 500 行现在是示范代码**：每个新 ACR 作者都会把它抄一遍。`openspec/changes/archive/2026-07-14-improve-acr-readability` 已经确立过相反的方向——"通用 helper 困在 Demo 的私有代码中，每个 ACR 都要重写" → 上移。那次把 `FrameQuery`/`IntentBuild`/`SettingsExt`/`VirtualKeys` 提走了，但**声明类机器漏下了**。这次补齐。

## What Changes

### 包内分 `Kit/`（通用机器）与 `Bard/`（诗人业务）两层

新增 `src/AEAssist.ACR.Demo/Kit/`（命名空间 `AEAssist.ACR.Demo.Kit`，类型一律 `internal`）：

- `FrameGuards`：Always lane 的 target-guard / plan-guard。诊断键仍是 `Always:target-guard` / `Always:plan-guard`。
- `PlanSequence` + `SequenceStep`：序列 → `PlanDefinition` 的构建与每帧推进；`SequenceStep.Gcd/Ogcd/Number` 是序列项的写法。动作目录在构建时闭包进回调（`IPlanContext` 只有 StepKey/上次结果/重试次数，拿不到目录）。
- `ActionEntries`：`ActionCatalogEntry` 的 Gcd/Ogcd/Potion 工厂；药水那条把 `CanonicalId` 填 0。
- `UiControls` / `SettingMutations` / `PriorityRequests` / `RotationHotkeys`：四份声明 builder。

**分界线是硬的：`Kit/` 里不出现任何 `Bard` 标识符。** 目录名取 `Kit` 而不是 `Authoring`：仓里已经有 `Contracts/Authoring/` 与 `Modules/CombatRoutine/Authoring/` 两个同名目录，含义都是"宿主给作者的表面"，而这个目录的意思是反过来的（包内私有工具），三者同名不同义最容易在 review 里被放过。

### 明确留在 `Bard/` 的东西

- **`BardRule`（规则表读法）整体不搬。** 它的档位门控（`BurstTier` → `BardBurst.Tier`）是诗人自己的概念，规则表读法带着它是合理的；为了搬它而在 `Bard/` 留一层把五个工厂原样转发的薄外壳，是"多一层、要跨两个文件才看明白一条规则为什么没生效"的过度设计。`"bard.trigger."` 前缀与 `Tier == None` 短路快路径原样保留。
- **`BurstTier` / `BardBurst` / `BardReserve` 不搬也不抽象。** 档位这套判断现在长在 ACR 里是因为它暂时只能从"自己的 buff 和冷却"推；权威来源是战斗时间轴。现在把它推成通用接口，等于把这套临时算法冻结下来。
- **`BardAoeShapes` 不搬。** `combat-routine-package-demo` 刚要求"形状常量与形状工厂 SHALL 集中在一处并注明来源与版本复核条件"，拆成常量留 `Bard/`、工厂进 `Kit/` 字面上违反它；且通用的形状值类型属 Contracts `Geometry/`，不该在包内另立一份。
- **`BardState.Observe` 的"只认 Confirmed 证据"骨架与 `BardLifecycle` 不抽。** 各约 20 行，抽出来会得到一个只有单个消费者的抽象层，正是本 spec 里 "introduce no speculative generic abstraction" 禁止的东西。

### 搬移过程中顺手修掉的两处脆弱写法

- `UiControls` / `RotationHotkeys` 的"给最近一条挂条件"原先靠**位置实参**重建整个值（`UiControl` 12 参、`RotationHotkey` 10 参）——契约记录以后加字段会静默错位。改成攒到最后 `Build()` 一次性装回，重建处一律用命名实参。
- `PlanSequence` 原先每帧每步做一次 `Array.FindIndex`（捕获闭包）与 `FirstOrDefault`（扫全部条目）。改成手写 `for`：不分配闭包，找到即返回。

### 行为不变

纯搬移 + 改名 + 上述两处等价改写。resolver 注册键与顺序、plan 步骤键编号（内置序列 `"01.动作名"`、自定义起手 `"01"`）、诊断键、catalog 内容、`RotationUi` 声明全部不变。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `combat-routine-package-demo`：新增"Demo 区分通用声明机器与职业业务"的要求（`Kit/` 与 `Bard/` 的分界与判据）；"Demo production code is concise elegant and readable" 里"不引入投机性通用抽象"补上边界说明，并把已消失的 `AlwaysResolvers.cs` 例子换成 `Kit/FrameGuards.cs`。

## Impact

- 只影响 `AEAssist.ACR.Demo` 包内文件组织。不改对外行为、不改 ABI、不动 Contracts，也不改任何 resolver 决策。
- 作者可见面：本包仍是参考包，但"哪部分该抄、哪部分是这个职业的样子"变成目录可见的。
- 仓里另有一份未归档的 `2026-09-25-host-owned-potion-and-per-skill-aoe-shape`（先落地，是本次搬移的输入）。两份改的是 `combat-routine-package-demo` 里**不同的 requirement**，不冲突。
