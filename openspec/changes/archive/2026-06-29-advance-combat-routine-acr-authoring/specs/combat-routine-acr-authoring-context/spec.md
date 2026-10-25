## ADDED Requirements

### Requirement: Rotation context exposes authoring services
The system SHALL expose ACR authoring services through `RotationContext` without requiring external rotations to access host internals or global singletons.

#### Scenario: Rotation configures with authoring context
- **WHEN** a rotation entry is configured
- **THEN** its `RotationContext` includes services for runtime data, QT state, hotkey slots, diagnostics, and the existing routine service and setting folder

#### Scenario: Rotation reloads
- **WHEN** a rotation folder is reloaded
- **THEN** the replacement rotation receives fresh authoring service handles scoped to the replacement entry

### Requirement: Runtime data is host-boundary safe
The system SHALL expose read-only runtime data to ACRs through DTOs or public CombatRoutine/MemApi interfaces and SHALL NOT expose Dalamud game objects or FFXIVClientStructs pointers.

#### Scenario: Rotation reads current combat data
- **WHEN** a rotation asks for current runtime data
- **THEN** it receives host-safe values such as combat context, player/job/level summary, target summary, and duty action ids when available

#### Scenario: Runtime data is unavailable
- **WHEN** a MemApi source cannot provide a runtime data field
- **THEN** the runtime data service returns an explicit missing or default value and records a diagnostic instead of throwing during normal rotation execution

### Requirement: Authoring services are rotation-scoped
The system SHALL scope authoring state and registrations to the loaded rotation entry that created them.

#### Scenario: Current rotation exits
- **WHEN** the current rotation exits or unloads
- **THEN** its QT registrations, hotkey slot registrations, and diagnostics subscriptions are cleaned up or marked inactive
