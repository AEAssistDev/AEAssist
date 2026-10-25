## MODIFIED Requirements

### Requirement: Rotation capabilities use fluent opt-in composition
Contracts SHALL provide a sealed fluent `Rotation` whose creation is parameterless and returns a builder; resolvers, UI, static or dynamic Plans, Plan bindings, commands, timeline, lifecycle, events, custom UI tabs, and disposal SHALL be optional chain operations; adding a future optional operation SHALL NOT require existing ACR state classes to implement a new interface member. Resolvers SHALL be registered one-per-declaration via `Rotation.Resolver(key, lane, handler)` where each declaration carries its own non-null `ResolverCallback` and the declaration order within a lane IS the call order (no explicit numeric priority); the API SHALL NOT accept a separate declaration list, a single string-switch callback, or a numeric priority field. Commands SHALL be registered one-per-declaration via `Rotation.Command(name, handler)` where each declaration carries its own non-null `NamedCommandCallback`. Each `PlanDefinition` SHALL carry its own `PlanStepCallback`. Custom UI tabs SHALL be registered via `Rotation.CustomUi(params ICustomUiTab[])` where each tab implements `ICustomUiTab` with a non-empty unique `TabNameKey`. The API SHALL be composable enough for one Bard rotation to declare ST/AoE, DoT, songs, gauge spenders, burst, potion, utility, openers, recovery, QT, hotkeys, timeline, custom UI tabs, and timeline behavior without obtaining host services, an alternate submission callback, or a per-capability string-switch dispatcher.

#### Scenario: Minimal rotation
- **WHEN** a package returns `Rotation.Create().Resolver("gcd.filler", ResolverLane.Gcd, filler)` without optional chaining
- **THEN** the host loads only that resolver and does not register optional callbacks or custom UI tabs

#### Scenario: Production Bard rotation
- **WHEN** Demo chains catalog, UI, Plans, commands, hotkeys, timeline, lifecycle, execution-event declarations and a custom debug tab
- **THEN** the host atomically publishes exactly those capabilities under one rotation and one session, every declared resolver/command/plan key has a bound handler, and every custom tab has a unique TabNameKey

### Requirement: Fluent declarations freeze once
The host SHALL deep-copy, freeze, and validate a returned `Rotation` during candidate preparation. Freezing SHALL recursively copy catalogs, resolver declarations (key, lane, exception policy, and bound handler, preserving declaration order), Plan/step declarations, control options, ordered song/custom-opener lists, hotkeys, timeline ASTs, custom UI tab references, and every nested collection into Contracts-owned immutable values. Freezing SHALL reject the complete candidate when: any resolver key, command name, or plan key lacks a non-null handler; mutation after freeze occurs; a single-capability is published twice; a stable key is duplicated; an invalid cross-reference is found (binding→plan, hotkey→binding/command/priority-request-template, timeline action→binding/mutation/variable); a custom UI tab has a null/empty/whitespace `TabNameKey` or a duplicate `TabNameKey`; a package-owned mutable collection is retained; or callback/declaration mismatch occurs.

#### Scenario: Duplicate capability
- **WHEN** a package chains the same single capability twice
- **THEN** candidate preparation fails before snapshot replacement

#### Scenario: Resolver declared without handler
- **WHEN** a registration path allows a resolver key without a bound `ResolverCallback`
- **THEN** freeze throws `InvalidOperationException` and the candidate rolls back

#### Scenario: Author mutates a source list after return
- **WHEN** the package changes its song-order or custom-opener list after returning the Rotation
- **THEN** the frozen candidate remains unchanged and exposes no reference to the package list

#### Scenario: Custom tab with duplicate TabNameKey
- **WHEN** two `ICustomUiTab` implementations both return `"debug"` as their `TabNameKey`
- **THEN** freeze throws `InvalidOperationException` and the candidate rolls back
