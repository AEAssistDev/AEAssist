## Why

代码库注释绝大部分已是口语化中文,但仍有少量英文残留,读起来中英混杂、不统一:

1. **英文分节标题 26 处**——如 `// ── Cast Tracking ──`、`// ── Sequence definitions ──`,散落在 `MemApiAction.cs` / `MemApiChat.cs` / `MemApiCombat.cs` / `BardPlans.cs` / `IMemApiAction.cs` / `IMemApiCombat.cs`。
2. **英文句子注释 10 处**——如 `AtomicJsonStore.cs` 的 "Writer failures are state, not unobserved task faults"、`TimelineRuntime.cs`、`RotationUiService.cs`、`CombatRoutineService.cs`、`Messages.cs` 等。
3. **英文文档注释 1 处**——`CoreLogger.cs` 的 `<summary>`。
4. **半英半中 1 处**——`OgcdRuleTable.cs` 的 `// filler。`

此外,约 79 个 public/internal 顶层类型、以及 `CombatRoutine.Contracts`(稳定 ABI)里约 28 个 public 成员缺少中文文档注释,外部 ACR 包作者无法直接从代码理解接口用途。

## What Changes

### 英文注释翻译为口语化中文

- 26 处英文分节标题 → 简洁中文(如 `Cast Tracking` → `施法跟踪`)
- 10 处英文句子注释 → 口语化中文
- 1 处英文 `<summary>` → 中文
- 1 处 `// filler。` → 中文
- 属性用法示例代码注释(`[Service] → AddSingleton<Self>()` 等)保留为代码,不改

### 补全中文文档注释

- 79 个 public/internal 顶层类型补一行类级中文注释
- 对外接口成员补注释,按优先级三档(详见 design.md):
  - Tier 1:`CombatRoutine.Contracts` 全部 public 成员(稳定 ABI,约 28 处)
  - Tier 2:其余项目 public 顶层类型的 public 成员
  - Tier 3:internal 实现类中语义不明显的成员(按需)

### 修正名不副实的英文命名

- 只改名字与实际功能不符、或用了不准确英文词的标识符(类/方法/字段/参数/局部变量)
- 改成更准确的英文名,**不改成中文**;该名字的中文含义写进注释
- 具体清单由代码通读产出(三路 agent 并行扫描 Framework / Core / Contracts·Demo·其他)

### 不触碰(硬边界)

- 标识符**不改成中文**;只修正误导性的英文名为准确英文名
- `CombatRoutine.Contracts` 的 public ABI 表面默认不改名(改名有破坏性),确需改的单独标注走 ABI 版本升级
- 字符串字面量(`AEAS0001` 禁止中文字面量;英文异常/日志文案不改)
- 领域术语(GCD / oGCD / DI / MemApi / weave 等)与标准缩写保持英文

## Capabilities

### New Capabilities

- `code-comment-localization`: 源码注释/文档注释的语言与补全约定(英文注释翻译为口语化中文;领域术语与标识符保留英文;public/internal 类型与对外接口成员具备中文文档注释;注释整理不改变行为)

### Modified Capabilities

- `combat-routine-authoring-helpers`:`FrameQuery.HasStatus` → `FrameQuery.HasOwnedStatus`(纯改名,语义不变)
- `combat-routine-fluent-rotation`:`TimelineRuntime` 内部 `_pendingNamed` → `_pendingDispatched`(内部字段,非 ABI)
- 目标选择 API:`ActionTarget.Hostile` → `ActionTarget.LastSelectedHostile`(纯改名,语义不变)
- 上述两处 ABI 改名随 `AbiMinor` 2 → 3 升级为 ABI v7.3

## Impact

- 注释/文档改动不改逻辑、不改 ABI、不改字符串字面量
- 命名修正只针对误导性英文名 → 准确英文名(非中文);public ABI 表面默认不改,确需改的两处(`HasStatus`/`ActionTarget.Hostile`)已走 ABI 版本升级(v7.2 → v7.3)
- 翻译:约 38 处、10 个文件
- 补文档注释:79 个类型 + 约 28 个 Contracts public 成员(第一批),其余成员分批
- 命名修正:数量由通读产出(预期少量;代码命名整体已较准确)
- 验证:`dotnet build AEAssist4.sln` + `dotnet test` 通过;`AEAS0001` 不新增告警
