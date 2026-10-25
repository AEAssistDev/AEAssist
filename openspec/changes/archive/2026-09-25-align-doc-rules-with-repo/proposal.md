## Why

上一轮把"目录级文档"写成了规格（`module-documentation`），但那条门槛写成了**当且仅当**的硬规则："目录内源文件 ≥ 4 或存在单文件 > 300 行 ⟺ 拥有独立 `AGENTS.md`"。规则落地后按它把整个仓库数了一遍，**两个方向都不成立**：

- **达标却没有独立文档的 8 个目录**：`ACR.Demo/Bard`（11 文件）、`Bard/Resolvers`（13）、`Framework/Browsingway/Ipc`（5）、`CombatRoutine/Strategy`（3 文件但最大 599 行）、`CombatRoutine.Contracts/{Authoring,CombatFrame,Rotation}`、`Simulator/Rendering`（1 文件 352 行）。它们的实际做法是**在最近的祖先 `AGENTS.md` 里各写一节**——`Contracts/AGENTS.md` 就是按 `Identity/`、`Rotation/`、`CombatFrame/`、`Authoring/`、`Hosting/`、`Geometry/` 逐节写的。
- **未达标却有独立文档的 9 个目录**：`Framework/{Async,Di,Extension,Lifecycle,Localization,Log,Windows}`、`AEAssist4.Loader`、`Benchmarks`。这些不是"转发父级内容"的空壳：`Framework/Lifecycle` 只有 1 个 9 行的接口文件，但它是"每帧管线"这个概念的唯一出处；`Framework/Di` 是源生成器三条钩子的落脚点。

也就是说现状真正一致的做法是"**每个目录都在某份 `AGENTS.md` 里被描述到**"，而"是否单独成篇"跟体量只是相关、不是充分必要。把一个为假的 iff 留在规格里，正是上一轮整轮工作想消灭的东西。

同时发现第二条同类问题：`combat-routine-package-demo` 里 `Kit/` 硬边界的可核验 scenario 给了一条**跑起来会命中自己**的命令——`grep -rn "Bard[A-Za-z]" src/AEAssist.ACR.Demo/Kit/`，而 `Kit/AGENTS.md` 就在那个目录里、正文拿 `BardBurst` 当反例举过。

## What Changes

### `module-documentation`：门槛从"当且仅当"降级为经验判据

- **RENAMED**：`独立文档的门槛按体量判定` → `目录必须在某处被描述到`。
- 义务改成：每个含源码的目录 SHALL 在某个 `AGENTS.md` 里有一节（自己一份，或最近祖先里的独立一节），该节 SHALL 点名本节所覆盖目录的顶层类型。
- 体量（递归源文件数 ≥ 4，或单文件 > 300 行）**降级为经验判据**：不达体量的目录可以单独成篇，达体量的目录也可以只由祖先的一节覆盖。两个方向都给出仓库里的真实例子。
- 单独成篇还是并入祖先，判据收敛到单一信号：存在独立文档这件事本身携带的信息量。

### `combat-routine-package-demo`：`Kit/` 边界的校验命令限定到源码

- **MODIFIED** `Demo 区分通用声明机器与职业业务`：`Kit/` 硬边界的校验命令加 `--include=*.cs`。意图不变（边界是给代码定的，`Kit/AGENTS.md` 正文拿 `BardBurst` 当反例是正当的），但命令变成可以直接跑、跑出来真的是零命中。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `module-documentation`：门槛从 iff 降级为经验判据。
- `combat-routine-package-demo`：`Kit/` 边界校验命令限定 `--include=*.cs`。

## Impact

- 只改规格与推导出来的文档口径，**不改代码**。
- 连带需要对齐的文档：仓库根 `AGENTS.md:64`（正文复述了旧门槛）、`Modules/CombatRoutine/AGENTS.md`（"已达/未达独立文档门槛"的措辞，其中 `Strategy/` 那句按旧规则本来就是错的——它 599 行，是达标的）。
- `Framework/Lifecycle` 等 9 个"未达标"目录**不做合并**：它们的内容不是转发，合并只会把父文档变成索引。
