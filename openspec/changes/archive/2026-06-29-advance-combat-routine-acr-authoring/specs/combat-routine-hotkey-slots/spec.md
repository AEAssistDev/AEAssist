## ADDED Requirements

### Requirement: Rotations can register named hotkey slots
The system SHALL allow a rotation to register named hotkey slots that map host input to CombatRoutine utility actions.

#### Scenario: Rotation registers hotkey slot
- **WHEN** a rotation registers a hotkey slot with key, display name, action payload, target, and default binding
- **THEN** the slot appears in the selected rotation's hotkey UI and can be enabled or rebound by the user

#### Scenario: Hotkey slot triggers action
- **WHEN** an enabled registered hotkey slot is pressed
- **THEN** CombatRoutine enqueues the configured action through public routine service APIs with source information identifying the hotkey slot

### Requirement: Hotkey slot state persists per rotation
The system SHALL persist user bindings and enabled state for rotation-defined hotkey slots under the rotation's setting folder.

#### Scenario: User edits slot binding
- **WHEN** the user changes a registered hotkey slot binding
- **THEN** the binding is restored when the same rotation identity is loaded again

### Requirement: Hotkey slots expose lightweight diagnostics
The system SHALL track recent activation state for registered hotkey slots without requiring legacy `IHotkeyResolver` UI layers.

#### Scenario: Hotkey slot activates
- **WHEN** a hotkey slot enqueues an action
- **THEN** diagnostics record the slot key, display name, activation time, action id, target, and source name
