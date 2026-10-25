## ADDED Requirements

### Requirement: CombatRoutine global settings persist runtime state
The system SHALL persist lightweight CombatRoutine runtime settings through the Core configuration mechanism.

#### Scenario: Runtime state is restored on startup
- **WHEN** Core initializes CombatRoutine after a previous save
- **THEN** enabled state, auto-target setting, selected rotation key, and last reload folder are restored from configuration

#### Scenario: Runtime state changes
- **WHEN** the user changes a persisted CombatRoutine setting in the UI
- **THEN** the configuration is updated and saved without requiring a separate settings manager singleton

### Requirement: CombatRoutine configuration remains minimal
The CombatRoutine global configuration SHALL only contain host-level runtime choices and SHALL NOT store per-ACR private settings.

#### Scenario: ACR stores its own setting
- **WHEN** an external ACR needs a job-specific or rotation-specific option
- **THEN** it writes that option under its assigned ACR setting folder instead of the global CombatRoutine configuration

### Requirement: Configuration changes are observable in UI
The CombatRoutine UI SHALL display and edit persisted host-level settings required for runtime verification.

#### Scenario: User edits reload folder
- **WHEN** the user changes the reload folder field
- **THEN** the new value is stored as the last reload folder and is shown again after restart
