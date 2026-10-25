# combat-routine-fluent-rotation Delta Specification

## MODIFIED Requirements

### Requirement: Rotation capabilities use fluent opt-in composition
Contracts SHALL provide a sealed fluent `Rotation` whose creation requires ordered resolver declarations and callback. Action catalog, typed rotation UI, dynamic or static Plans, Plan bindings, priority-request sources, commands, hotkeys, timeline, lifecycle, events, and disposal SHALL be optional chain operations; adding a future optional operation SHALL NOT require existing ACR state classes to implement a new interface member. The API SHALL be composable enough for one Bard rotation to declare ST/AoE, DoT, songs, gauge spenders, burst, potion, utility, openers, recovery, QT, hotkeys, and timeline behavior without obtaining host services or an alternate submission callback.

#### Scenario: Minimal rotation
- **WHEN** a package returns `Rotation.Create(resolvers, resolve)` without optional chaining
- **THEN** the host loads only the resolver and does not register optional callbacks

#### Scenario: Production Bard rotation
- **WHEN** Demo chains its catalog, UI, Plans, commands, hotkeys, timeline, lifecycle, and execution-event declarations
- **THEN** the host atomically publishes exactly those capabilities under one rotation and one session

### Requirement: Fluent declarations freeze once
The host SHALL deep-copy, freeze, and validate a returned `Rotation` during candidate preparation. Freezing SHALL recursively copy catalogs, resolver declarations, Plan/step declarations, control options, ordered song/custom-opener lists, hotkeys, timeline ASTs, and every nested collection into Contracts-owned immutable values. Mutation after freeze, duplicate single-capability publication, duplicate stable key, invalid binding, package-owned mutable collection retention, or callback/declaration mismatch SHALL reject the complete candidate.

#### Scenario: Duplicate capability
- **WHEN** a package chains the same single capability twice
- **THEN** candidate preparation fails before snapshot replacement

#### Scenario: Author mutates a source list after return
- **WHEN** the package changes its song-order or custom-opener list after returning the Rotation
- **THEN** the frozen candidate remains unchanged and exposes no reference to the package list

### Requirement: Author API uses purpose-based names
The package ABI SHALL describe runtime author controls and values with rotation UI, UI control, setting, settings snapshot, action catalog, sequence, request, and binding terms. It SHALL NOT expose `AuthoringDefinition`, `ICombatRoutinePackageRotation`, Core runtime types, renderer objects, host services, mutable queue/slot types, or arbitrary ImGui callbacks.

#### Scenario: Callback reads a setting
- **WHEN** a resolver reads a runtime toggle or ordered song setting
- **THEN** it reads the immutable typed value through `context.Settings`
