## MODIFIED Requirements

### Requirement: Rotation capabilities use fluent opt-in composition
Contracts SHALL provide a sealed fluent `Rotation` whose creation is parameterless and returns a builder; resolvers, UI, static or dynamic Plans, Plan bindings, commands, lifecycle, events, and disposal SHALL be optional chain operations; adding a future optional operation SHALL NOT require existing ACR state classes to implement a new interface member. **生命周期 SHALL 拆成三个按时机分开的链式操作 `OnEnter` / `OnExit` / `OnUpdate`，各自最多设置一次、互不牵连**：只声明其中一个 SHALL 合法，且每个时机对应一个独立的宿主回调注册单元。Enter/Exit 收不收帧的通知委托，Update 收带帧的委托——同一个委托同时服务多个时机（或要求作者按事件种类分支）的形状 SHALL NOT 出现。Resolvers SHALL be registered via `Rotation.Resolver(ResolverLane lane, ResolverCallback handler)` without a manual string key; the declaration order within a lane IS the call order (no explicit numeric priority). The API SHALL NOT accept a resolver key parameter, a separate declaration list, a single string-switch callback, or a numeric priority field. The host SHALL auto-derive a diagnostic name for each resolver from the handler delegate's `Method.Name` when it is a named method (e.g. `"GcdBurst"`), falling back to a lane-qualified ordinal (e.g. `"Gcd:#3"`) for lambdas. Commands SHALL be registered via `Rotation.Command(NamedCommandCallback handler)` without a manual name parameter; the host SHALL auto-derive the diagnostic name the same way. Each `PlanDefinition` SHALL carry its own `PlanStepCallback`. The API SHALL be composable enough for one Bard rotation to declare ST/AoE, DoT, songs, gauge spenders, burst, potion, utility, openers, recovery, QT, and hotkeys without obtaining host services, an alternate submission callback, or a per-capability string-switch dispatcher. Timeline 行为 SHALL NOT 是 `Rotation` 的链式能力：timeline 由 ACR 目录下的 JSON 声明（见 `combat-routine-encounter-timeline`），不在 rotation 里内嵌。

#### Scenario: Minimal rotation
- **WHEN** a package returns `Rotation.Create().Resolver(ResolverLane.Gcd, filler)` without optional chaining
- **THEN** the host loads only that resolver with an auto-derived diagnostic name and does not register optional callbacks

#### Scenario: Resolver diagnostic name derived from method
- **WHEN** a resolver is registered as `rotation.Resolver(ResolverLane.Gcd, GcdBurst)`
- **THEN** the host derives diagnostic name with lane prefix (e.g. `"Gcd:GcdBurst"`) from the handler's `Method.Name`

#### Scenario: Lambda resolver gets ordinal fallback name
- **WHEN** a resolver is registered as `rotation.Resolver(ResolverLane.Gcd, (_, _) => ResolverResult.NoDecision)`
- **THEN** the host derives diagnostic name `"Gcd:#0"` since the lambda's compiler-generated name is not human-readable

#### Scenario: 三个生命周期时机各自可选且互不牵连
- **WHEN** ACR 只链 `OnUpdate(...)`，完全不声明 `OnEnter` / `OnExit`
- **THEN** 冻结与加载都通过，宿主只为 Update 注册回调单元；反之只声明 `OnExit` 也合法

#### Scenario: 同一时机声明两次
- **WHEN** ACR 对同一个时机链两次（如两次 `OnExit(...)`）
- **THEN** 第二次声明当场抛，不等到 freeze
