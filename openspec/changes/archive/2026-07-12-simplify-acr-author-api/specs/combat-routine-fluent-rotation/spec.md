## ADDED Requirements

### Requirement: Rotation capabilities use fluent opt-in composition
Contracts SHALL provide a sealed fluent `Rotation` whose creation requires resolver declarations and callback. UI, static or dynamic Plans, Plan bindings, commands, timeline, lifecycle, events, and disposal SHALL be optional chain operations; adding a future optional operation SHALL NOT require existing ACR state classes to implement a new interface member.

#### Scenario: Minimal rotation
- **WHEN** a package returns `Rotation.Create(resolvers, resolve)` without optional chaining
- **THEN** the host loads only the resolver and does not register optional callbacks

#### Scenario: Composed rotation
- **WHEN** a package chains UI, Plan, command and event operations
- **THEN** the host atomically publishes exactly those declarations and callbacks

### Requirement: Fluent declarations freeze once
The host SHALL freeze, copy and validate a returned `Rotation` during candidate preparation. Mutation after freeze, duplicate single-capability publication, invalid binding, or callback/declaration mismatch SHALL reject the complete candidate.

#### Scenario: Duplicate capability
- **WHEN** a package chains the same single capability twice
- **THEN** candidate preparation fails before snapshot replacement

### Requirement: Author API uses purpose-based names
The package ABI SHALL describe runtime author controls and values with rotation UI, UI control, setting, settings snapshot and binding terms. It SHALL NOT expose `AuthoringDefinition`, `ICombatRoutinePackageRotation`, Core runtime types, renderer objects or host services.

#### Scenario: Callback reads a setting
- **WHEN** a resolver reads a runtime toggle
- **THEN** it reads the immutable value through `context.Settings`
