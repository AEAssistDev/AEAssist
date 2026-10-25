## MODIFIED Requirements

### Requirement: Rotation capabilities use fluent opt-in composition
Contracts SHALL provide a sealed fluent `Rotation` whose creation is parameterless and returns a builder; resolvers, UI, static or dynamic Plans, Plan bindings, commands, lifecycle, events, and disposal SHALL be optional chain operations; adding a future optional operation SHALL NOT require existing ACR state classes to implement a new interface member. Resolvers SHALL be registered via `Rotation.Resolver(ResolverLane lane, ResolverCallback handler)` without a manual string key; the declaration order within a lane IS the call order (no explicit numeric priority). The API SHALL NOT accept a resolver key parameter, a separate declaration list, a single string-switch callback, or a numeric priority field. The host SHALL auto-derive a diagnostic name for each resolver from the handler delegate's `Method.Name` when it is a named method (e.g. `"GcdBurst"`), falling back to a lane-qualified ordinal (e.g. `"Gcd:#3"`) for lambdas. Commands SHALL be registered via `Rotation.Command(NamedCommandCallback handler)` without a manual name parameter; the host SHALL auto-derive the diagnostic name the same way. Each `PlanDefinition` SHALL carry its own `PlanStepCallback`. The API SHALL be composable enough for one Bard rotation to declare ST/AoE, DoT, songs, gauge spenders, burst, potion, utility, openers, recovery, QT, and hotkeys without obtaining host services, an alternate submission callback, or a per-capability string-switch dispatcher. Timeline 行为 SHALL NOT 是 `Rotation` 的链式能力：timeline 由 ACR 目录下的 JSON 声明（见 `combat-routine-encounter-timeline`），不在 rotation 里内嵌。

#### Scenario: Minimal rotation
- **WHEN** a package returns `Rotation.Create().Resolver(ResolverLane.Gcd, filler)` without optional chaining
- **THEN** the host loads only that resolver with an auto-derived diagnostic name and does not register optional callbacks

#### Scenario: Resolver diagnostic name derived from method
- **WHEN** a resolver is registered as `rotation.Resolver(ResolverLane.Gcd, GcdBurst)`
- **THEN** the host derives diagnostic name with lane prefix (e.g. `"Gcd:GcdBurst"`) from the handler's `Method.Name`

#### Scenario: Lambda resolver gets ordinal fallback name
- **WHEN** a resolver is registered as `rotation.Resolver(ResolverLane.Gcd, (_, _) => ResolverResult.NoDecision)`
- **THEN** the host derives diagnostic name `"Gcd:#0"` since the lambda's compiler-generated name is not human-readable

### Requirement: Fluent declarations freeze once
The host SHALL deep-copy, freeze, and validate a returned `Rotation` during candidate preparation. Freezing SHALL recursively copy catalogs, resolver declarations (auto-derived key, lane, and bound handler, preserving declaration order), Plan/step declarations, control options, ordered song/custom-opener lists, hotkeys, and every nested collection into Contracts-owned immutable values. Freezing SHALL reject the complete candidate when: any resolver lacks a non-null handler; mutation after freeze occurs; a single-capability is published twice; the same handler delegate is registered twice in the same lane; an invalid cross-reference is found (binding→plan, hotkey→binding/command/priority-request-template); a package-owned mutable collection is retained; or callback/declaration mismatch occurs.

Timeline 的 action 目标引用 SHALL NOT 在 freeze 期校验（freeze 只看 rotation 自己声明的名字集合）；该交叉校验发生在 timeline 从磁盘加载时。

#### Scenario: Duplicate capability
- **WHEN** a package chains the same single capability twice
- **THEN** candidate preparation fails before snapshot replacement

#### Scenario: Same handler registered twice in same lane
- **WHEN** a package calls `rotation.Resolver(ResolverLane.Gcd, GcdBurst)` twice with the same handler
- **THEN** freeze throws `InvalidOperationException` and the candidate rolls back

#### Scenario: Author mutates a source list after return
- **WHEN** the package changes its song-order or custom-opener list after returning the Rotation
- **THEN** the frozen candidate remains unchanged and exposes no reference to the package list

### Requirement: 外部 Timeline 加载与 Rotation 词表交叉校验
外部 timeline 的 action 目标引用 SHALL 在加载期（从 ACR 目录读出 `Timelines/{territoryId}/{rotationId}.json` 或 `Timelines/default/{rotationId}.json` 时）对照当前 rotation 声明的词表校验：`NamedPlanRequestAction` 的目标 SHALL 命中已声明的 Plan binding；`NamedCommandInvocationAction` 的目标 SHALL 命中已声明的 Command；`SettingMutationAction` 的目标 SHALL 命中已声明的 `NamedSettingMutation`；`TimelineVariableMutationAction` 的目标 SHALL 命中同一 publication 声明的 timeline 变量；`HotkeyInvocationAction` 的目标 SHALL 命中 `RotationUi.Hotkeys` key 集合。任一未命中 SHALL 使该次加载以 `InvalidReference` 失败且不发布该 timeline。

`TimelineRuntime.Publish(TimelinePublication, PackageSessionKey)` SHALL 校验 publication 的 owner session key 与传入的当前包会话 key 一致。`TimelineRuntime.Commit` SHALL 处理 `HotkeyInvocationAction` 类型：将其加入 `PendingDispatched`（hotkey dispatch 队列），在下一 Update 的 dispatch 阶段经 `BindingDispatcher` 派发。

#### Scenario: Commit 处理 HotkeyInvocation action
- **WHEN** candidate commit 包含 `HotkeyInvocationAction("hotkey.potion")`
- **THEN** TimelineRuntime 将其加入 pending dispatch 队列，下一 Update 经 BindingDispatcher 派发
