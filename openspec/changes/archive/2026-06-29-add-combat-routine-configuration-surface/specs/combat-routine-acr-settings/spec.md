## ADDED Requirements

### Requirement: Rotation entries receive a setting folder
The runtime SHALL provide each loaded rotation entry a stable setting folder path scoped to its ACR folder and rotation identity.

#### Scenario: ACR is configured
- **WHEN** `RotationManager` configures an external rotation entry
- **THEN** the entry receives a context containing `ICombatRoutineService` and a writable setting folder path

#### Scenario: ACR folder is reloaded
- **WHEN** an ACR folder is reloaded
- **THEN** the replacement rotation entry receives the same setting folder path for the same rotation identity

### Requirement: Rotation entries can expose minimal settings UI
The runtime SHALL allow a rotation entry to expose an optional minimal settings UI rendered by the CombatRoutine UI.

#### Scenario: Current rotation has settings UI
- **WHEN** the selected rotation exposes a settings UI callback
- **THEN** the CombatRoutine UI renders that settings UI in the rotation section

#### Scenario: Current rotation has no settings UI
- **WHEN** the selected rotation does not expose settings UI
- **THEN** the CombatRoutine UI remains usable and displays no error

### Requirement: ACR settings remain isolated from host internals
External ACRs SHALL use the provided context and public CombatRoutine APIs for settings and scheduling integration.

#### Scenario: ACR needs a scheduler operation
- **WHEN** an ACR setting changes and needs to enqueue or clear runtime state
- **THEN** it calls `ICombatRoutineService` from the provided context instead of accessing scheduler internals
