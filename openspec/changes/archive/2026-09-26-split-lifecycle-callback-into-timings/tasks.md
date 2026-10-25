## 1. 契约：按时机拆开生命周期

- [x] 1.1 `Callback/Contexts.cs` 删 `LifecycleEventKind`、`LifecycleEvent`、`LifecycleCallback`；新增 `LifecycleNoticeCallback(ILifecycleContext)` 与 `LifecycleUpdateCallback(ICombatFrame, ILifecycleContext)`，各配一行简体中文 XML 注释（含"通知期 `ExecutionEpoch` 固定为 0"）。
- [x] 1.2 `Rotation.cs` 的 `_lifecycle` 拆成 `_onEnter` / `_onExit` / `_onUpdate` 三个槽位；`Lifecycle(...)` 换成 `OnEnter` / `OnExit` / `OnUpdate` 三个各自 `SetOnce` 的方法（`OnEnter`/`OnExit` 收 notice、`OnUpdate` 收 update）。
- [x] 1.3 同步 `Freeze()` 的构造参数、`FrozenRotation` 的三个属性，以及两处 `ClearDelegates()`（漏清一个就是 collectible ALC 回收不掉的偶发失败）。

## 2. 宿主：cell 与 kind 拆开

- [x] 2.1 `PackageCallbackKind` 删 `Lifecycle`、`Reset`，新增 `Update`；`TryAcquire` 的 `AllowExit` 例外收窄成 `kind == PackageCallbackKind.Exit`，类头第 4 条职责与 `TryAcquire` 的注释同步。
- [x] 2.2 `PackageRotationProxy`：`InvokeLifecycle(eventKind)` → `InvokeNotice(id, kind, key)`；`OnEnter`/`OnExit` 各转一次；`OnUpdate` 改收 `LifecycleUpdateCallback`。三个 cell 的 key 保持字面量 `"Enter"` / `"Exit"` / `"update"`，并在代码里写明"这是诊断身份、别改成 `nameof`"。
- [x] 2.3 `PackageCallbackMap.Lifecycle` → `Enter` / `Exit` / `Update` 三个可空 cell，加逐字段中文注释。
- [x] 2.4 `RotationManager.RegisterCallbacks` 注册三个 cell（各自判 null），并注明"kind 与 cell 必须一一对应，注册错了不报错、只会静默不派发"。
- [x] 2.5 `IRotationCallbackHost` 删 `OnReset()`；`CombatScheduler.Stop` 不再投递它（保留一行注释说明"这里少了一个 OnReset"，同时保持文件行数不变以免全线锚点漂移）。

## 3. 收掉 Reset 的连带面

- [x] 3.1 `CombatSchedulerTests` 的顺序钉子从 `Enter, Submitted, Cancelled, Reset, Exit, Enter` 改成去掉 `Reset`；删两处 `OnReset` 覆写。
- [x] 3.2 `SimulatorBardScenarioTests` 的 `SingleShotRotation` 删 `OnReset` 空实现。

## 4. Demo

- [x] 4.1 `BardLifecycle` 的 `OnLifecycle(LifecycleEvent, ICombatFrame?, ILifecycleContext)` 拆成 `OnExit(ILifecycleContext)`（清状态）与 `OnUpdate(ICombatFrame, ILifecycleContext)`（同步状态 + 发布事实）；类注释去掉 Enter/Reset，并写明这个包为什么不挂 `OnEnter`。
- [x] 4.2 `BardRotationEntry` 的 `.Lifecycle(lifecycle.OnLifecycle)` 换成 `.OnExit(...)` + `.OnUpdate(...)`。
- [x] 4.3 `BardState.ObserveFrame` 里"职业变化由宿主退出 rotation（Exit → Reset）处理"的注释改成 `OnExit`（`BardState.Reset` 是 demo 自己的状态方法，不改名）。

## 5. ABI 11 → 12

- [x] 5.1 `Identity/PackageIdentity.cs` 升 `AbiMajor = 12`（`AbiMinor` 保持 0）并在上方补 v12 摘要段。
- [x] 5.2 同步写死/断言版本号的地方：`AbiVersionTests.cs`（含方法改名）、`ContractsAbiPhaseOneTests.cs`、`docs/combat-routine-release-baseline.md`（唯一允许写死数字处）、`test/.../AGENTS.md`、`Contracts/AGENTS.md`。
- [x] 5.3 程序集版本 `4.0.0.0` **不动**（与 ABI 号正交，`ContractsAbiPhaseOneTests` 单独断言它）。
- [x] 5.4 `Contracts/AGENTS.md` 的约定 15 重写：原文"`AbiMajor` 只在改动 record struct 布局时升"与本次（删公开类型 + 改方法签名）和 v11 先例都矛盾。

## 6. 测试

- [x] 6.1 `PackageSessionTests` 的 cleanup 测试改用 `PackageCallbackKind.Exit`，并扩展成"Enter/Update 在关闭窗口同样被拒"（原来三类共用一个 kind 时这条闸是宽的）。
- [x] 6.2 新增 `LifecycleCallbackTests`：三个槽位互相独立且可选、同一槽位重复声明当场抛、`ClearDelegates` 清掉三个委托根。
- [x] 6.3 同上文件新增 `LifecycleCallbacksKeepStableInvocationIdentity`：经真 `PackageRotationProxy` 走一遍，钉住 `(Lifecycle,"Enter")` / `(Lifecycle,"Exit")` / `(Update,"update")` 与通知期 epoch 0。
- [x] 6.4 `ContractsAbiPhaseOneTests` 补两个新 delegate 的**参数表**断言（原来只断言返回类型，"通知不收帧、更新收帧"这个拆分本身没有网），以及三个被删类型的 `Assert.Null(GetType(...))` 缺席断言。

## 7. 文档

- [x] 7.1 `docs/acr-guide.html`：13 章改写（三个方法 + 一段可抄的链式示例），并把陈旧的 `BattleUpdate` 统一成 `Update`；ABI 版本说明里的"最近一次主版本升级"改写。
- [x] 7.2 `docs/combat-routine-package-authoring.md` 的 fluent 示例补上生命周期三项（原文完全没提）。
- [x] 7.3 `docs/combat-routine-demo-bard.md` 两处（`Reset/Exit` → `OnExit`、四类事件 → `OnExit`/`OnUpdate`）。
- [x] 7.4 `docs/diagrams/acr-architecture.mmd` 的 Rotation 标签改成分时机的方法名；重新出 `.svg` 并**重新内联进 `docs/acr-architecture.html`**（HTML 里的 SVG 是内联的，只改 mmd 会让读者面对的那一份继续说 Lifecycle）。
- [x] 7.5 `Rotation/AGENTS.md` 的 `PackageRotationProxy` / `PackageInvocationRegistry` / `IRotationCallbackHost` 三条 bullet 按实际行号刷新；`Scheduling/AGENTS.md` 的 `RotationManager.cs:402`；`test/.../AGENTS.md` 加 `LifecycleCallbackTests` bullet 与更新过的锚点。

## 8. 验证

- [x] 8.1 `dotnet build AEAssist4.sln` 与 `dotnet build src/AEAssist.ACR.Demo -c Release`。
- [x] 8.2 `dotnet test test/AEAssist4.CombatRoutine.Tests`（380 passed）。
- [x] 8.3 `openspec validate --all --strict`。
- [x] 8.4 两条 grep 门：ABI 数字只命中 `docs/combat-routine-release-baseline.md`；`LifecycleEventKind|LifecycleEvent|LifecycleCallback|OnReset` 在 `src`/`test`/`docs`/`openspec/specs` 里为空。
- [x] 8.5 发布门禁里的模拟器冒烟（`dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke`）通过：退出码 0 表示 `SimulatorWindow.SmokeSucceeded` 为真，即 Core 启动、Demo 包从 `Output/ACR/` 加载、帧已渲染。

## 顺带修掉的既有缺陷（不在本 change 的规格面内，但同批提交）

- [x] A. `combat-routine-rotation-loading` 的 fault 矩阵声称 `BattleUpdate fault SHALL 禁用该 callback 至 reload`，实现是"只记诊断、每帧继续尝试"；按"以代码为准"在 delta 里改成与实现一致（`PackageRotationProxy.OnUpdate` 的注释与 `CombatSchedulerTests` 的断言都站在实现这一边）。
- [x] B. `Rotation/AGENTS.md` 的 `RotationManager` bullet 锚点存在**既有漂移**（改动前就已偏 4~15 行：`TryCreateCandidate` 标 `:185` 实为 189、`RestoreOrSelectFallbackRotation` 标 `:483` 实为 498）；既然已 grep 出准确值，本条 bullet 一并刷新。
