## 1. `Kit/` 通用机器（零 `Bard` 标识符）

- [x] 1.1 新增 `Kit/FrameGuards.cs`（从 `Bard/Resolvers/AlwaysResolvers.cs` 搬入并删原文件）；诊断键仍是 `Always:target-guard` / `Always:plan-guard`。
- [x] 1.2 新增 `Kit/SequenceStep.cs`：`SequenceStep` 值 + `Gcd`/`Ogcd`/`Number` 工厂，每个位置参数逐行注释。
- [x] 1.3 新增 `Kit/PlanSequence.cs`：`BuildOpener` / `BuildSequence` / `BuildCustomOpener` / `Advance` / `ExecuteStep`；动作目录由构建时闭包带入；`Execute` 里"药水/道具不等待、不决定失败处理"与"动作可用性仍需检查"两段中文注释逐字保留。
- [x] 1.4 新增 `Kit/ActionEntries.cs`（从 `BardActions` 的三个私有工厂搬入），药水条目的 `CanonicalId == 0` 语义写在类型注释里。
- [x] 1.5 新增 `Kit/UiControls.cs` / `Kit/SettingMutations.cs`（从 `BardSettings` 的 `Ctrl`/`Mut` 搬入）；`UiControls.Start(labelPrefix)` 收标签键前缀。
- [x] 1.6 新增 `Kit/PriorityRequests.cs` / `Kit/RotationHotkeys.cs`（从 `BardRequests` 的 `Req`/`Hot` 搬入）；类型名用 `RotationHotkeys` 而不是 `Hotkeys`——后者是 rotation 里热键列表字段的天然名字，撞上会在字段初始化式里把类型名遮住。
- [x] 1.7 全部类型 `internal`，命名空间 `AEAssist.ACR.Demo.Kit`。

## 2. `Bard/` 侧收拾（只留诗人业务）

- [x] 2.1 `BardActions` 改用 `using static Kit.ActionEntries`，删三个私有工厂。
- [x] 2.2 `BardSettings` 删 `Ctrl`/`Mut` 两个嵌套类，改用 `UiControls.Start("bard")` / `SettingMutations.Start()`。
- [x] 2.3 `BardRequests` 删 `Req`/`Hot` 两个嵌套类，改用 `PriorityRequests.Start()` / `RotationHotkeys.Start()`。
- [x] 2.4 `BardPlans` 删 `Step`/`G`/`O`/`Steps`/`BuildPlan`/`BuildOpener`/`BuildSequence`/`BuildCustomOpener`/`SequencedAdvance`/`CustomAdvance`/`Execute`/`BuildIntent`，只剩八段序列 + `BuildDefinitions` + `Bindings`。
- [x] 2.5 `BardResolverSetup` 改调 `FrameGuards.Register(rotation)`。
- [x] 2.6 `BardRule` / `BardBurst` / `BardReserve` / `BardAoeShapes` / `BardState` / `BardLifecycle` **不动**（见 proposal "明确留在 Bard 的东西"）。

## 3. 顺手的等价改写

- [x] 3.1 `UiControls` / `RotationHotkeys` 的显示条件与启用条件改为 `Build()` 时一次性装回，重建处用命名实参（原先靠 12/10 个位置实参重建，契约加字段会静默错位）。
- [x] 3.2 `PlanSequence` 的步骤查找改手写 `for`（不再给 `Array.FindIndex` 传捕获闭包），条目查找改手写 `for`（不再 `FirstOrDefault` 扫全表）。

## 4. 验证

- [x] 4.1 `dotnet build src/AEAssist.ACR.Demo -c Release`：通过，0 警告 0 错误。
- [x] 4.2 `dotnet build AEAssist4.sln -c Release`：0 错误。
- [x] 4.3 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release`：327 通过 / 0 失败，**测试源码零改动**（改了就说明搬移引入了行为变化）。
- [x] 4.4 `grep -rn "Bard[A-Za-z]" src/AEAssist.ACR.Demo/Kit/` 零命中（仅两处注释里拿诗人举例，无标识符引用）。
- [x] 4.5 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke`：exit=0（用 18:16 重新构建的 ACR DLL 跑的）。

## 5. 规范与文档

- [x] 5.1 本变更的 `specs/combat-routine-package-demo/spec.md` delta（改"可读"那条 + 新增 `Kit/` 分界那条）。
- [x] 5.2 `src/AEAssist.ACR.Demo/AGENTS.md`：结构一节拆成 `Kit/` + `Bard/` 两块，新增约定 11（分界与判据），修掉 `AlwaysResolvers` 与已不存在的 `BardTimeline` 引用。
- [x] 5.3 `docs/combat-routine-demo-bard.md`：结构表补 `Kit/` 各行、删已不存在的 `BardTimeline.cs` 行、`HotkeyKeys` → `VirtualKeys`。
- [x] 5.4 `docs/acr-guide.html` 与 `docs/combat-routine-package-authoring.md` **无需改动**（只引用 `BardPlans` / `BardSettings` / `BardResolverSetup` 等本次不动的名字）。
- [x] 5.5 `openspec validate 2026-09-25-separate-acr-authoring-kit --strict` 通过。
