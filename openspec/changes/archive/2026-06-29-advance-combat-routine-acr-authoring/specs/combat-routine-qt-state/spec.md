## ADDED Requirements

### Requirement: Rotations can define QT toggles
The system SHALL allow a rotation to define named boolean QT toggles through a rotation-scoped public service.

#### Scenario: Rotation registers QT toggle
- **WHEN** a rotation registers a QT toggle with key, display name, default value, and optional tooltip
- **THEN** the toggle becomes visible in the selected rotation's CombatRoutine UI section

#### Scenario: Resolver reads QT toggle
- **WHEN** a resolver queries a registered QT toggle by key
- **THEN** it receives the current value or the registered default when no persisted value exists

### Requirement: QT state persists per rotation
The system SHALL persist QT values under the rotation's setting folder rather than the global CombatRoutine configuration.

#### Scenario: User changes QT toggle
- **WHEN** the user changes a QT toggle in the CombatRoutine UI
- **THEN** the value is saved under the selected rotation's setting folder

#### Scenario: Rotation reloads
- **WHEN** the same rotation identity is loaded again
- **THEN** previously saved QT values are restored for matching toggle keys

### Requirement: QT state remains minimal
The system SHALL implement only the state and rendering needed for boolean QT toggles in this phase.

#### Scenario: Legacy QT layout metadata is absent
- **WHEN** a rotation only registers key, display name, default value, order, and tooltip
- **THEN** the CombatRoutine UI can render and persist the toggle without requiring legacy style or layout configuration
