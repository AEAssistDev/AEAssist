## ADDED Requirements

### Requirement: Hotkey configuration supports rotation-defined slots
The system SHALL support hotkey configuration entries that are associated with rotation-defined slot keys.

#### Scenario: Rotation-defined slot has saved binding
- **WHEN** a rotation registers a hotkey slot whose key has saved user configuration
- **THEN** the saved enabled state and key binding override the slot defaults

#### Scenario: Rotation-defined slot is removed
- **WHEN** a previously saved hotkey slot key is not registered by the current rotation
- **THEN** the stale saved entry remains in the rotation setting file but is not evaluated by the runtime
